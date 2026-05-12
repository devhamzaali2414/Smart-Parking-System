# src/backend/app.py

from fastapi import FastAPI, HTTPException
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel
from typing import List, Tuple, Dict, Optional
import math
import time
import traceback
import numpy as np

import dataset
import rl_agent
import ml_model

from a_star import astar as run_astar
from fuzzy import compute_zone_crowdiness


app = FastAPI(
    title="Smart Parking Backend (dev)",
    docs_url="/docs",
    redoc_url="/redoc",
    openapi_url="/openapi.json",
)

app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

# RL
rl = rl_agent.TabularRLAgent()
rl.load()

# ML
ml_ranker = ml_model.SlotRanker()
ml_ranker.load()


# ------------------------------
# Models
# ------------------------------
class GridRequest(BaseModel):
    grid: List[List[int]]
    start: Tuple[int, int]
    goal: Tuple[int, int]


class AStarResponse(BaseModel):
    path: List[Tuple[int, int]]
    expanded: List[Tuple[int, int]]
    metrics: Dict


class SimulateArrivalRequest(BaseModel):
    grid: List[List[int]]
    entry: Tuple[int, int]
    timestamp: str
    available_slots: List[Tuple[int, int]]
    state_features: Dict = {}


class SimulateArrivalResponse(BaseModel):
    chosen_slot: Tuple[int, int]
    path: List[Tuple[int, int]]
    explainability: Dict
    metrics: Dict


class TrainRequest(BaseModel):
    episodes: Optional[int] = 500
    verbose: Optional[bool] = False


class TrainMLRequest(BaseModel):
    samples: Optional[int] = 800
    verbose: Optional[bool] = False


# ------------------------------
# Helpers
# ------------------------------
def euclid(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def _grid_shape(grid: List[List[int]]) -> Tuple[int, int]:
    rows = len(grid)
    cols = len(grid[0]) if rows else 0
    return rows, cols


@app.post("/astar", response_model=AStarResponse)
async def astar_endpoint(request: GridRequest):
    try:
        path, expanded, metrics = run_astar(
            request.grid,
            tuple(request.start),
            tuple(request.goal),
        )
        return {"path": path or [], "expanded": expanded or [], "metrics": metrics or {}}
    except Exception as e:
        traceback.print_exc()
        raise HTTPException(status_code=500, detail=str(e))


@app.post("/simulate/arrival", response_model=SimulateArrivalResponse)
async def simulate_arrival(request: SimulateArrivalRequest):
    grid = request.grid
    entry = tuple(request.entry)
    available_slots = [tuple(s) for s in request.available_slots]

    t0 = time.perf_counter()

    if not available_slots:
        return {
            "chosen_slot": (-1, -1),
            "path": [],
            "explainability": {"reason": "no_available_slots"},
            "metrics": {"compute_time_ms": (time.perf_counter() - t0) * 1000.0},
        }

    rows, cols = _grid_shape(grid)
    total_slots = rows * cols

    # ✅ Match UI logic: free = 0, anything else = not free
    free_slots = sum(cell == 0 for row in grid for cell in row)
    occupied_slots = total_slots - free_slots

    fuzzy_result = compute_zone_crowdiness(
        occupied_slots=occupied_slots,
        total_slots=total_slots,
        return_memberships=True
    )
    fuzzy_members = fuzzy_result.get("members", {"low": 0.0, "med": 0.0, "high": 0.0})
    fuzzy_score = float(fuzzy_result.get("score", 0.0))

    # ------------------------------
    # SLOT SELECTION: ML -> RL -> Greedy
    # ------------------------------
    decision_source = "Greedy"
    chosen = None
    action_idx = None

    ml_top = []
    ml_used = False

    if ml_ranker.is_loaded():
        feats = []
        meta = []

        for slot in available_slots:
            approx_path_len = euclid(entry, slot)  # cheap proxy
            fv = ml_model.build_feature_vector(
                path_length=approx_path_len,
                occupied_slots=occupied_slots,
                total_slots=total_slots,
                fuzzy_members=fuzzy_members,
                slot=slot,
                grid_shape=(rows, cols),
            )
            feats.append(fv)
            meta.append(slot)

        X = np.stack(feats, axis=0) if feats else np.zeros((0, 7), dtype=np.float32)
        probs = ml_ranker.predict_proba(X) if len(feats) else np.array([], dtype=np.float32)

        if len(probs) > 0:
            best_i = int(np.argmax(probs))
            chosen = meta[best_i]
            decision_source = "ML"
            ml_used = True

            idxs = np.argsort(-probs)[:3]
            for i in idxs:
                ml_top.append({"slot": meta[int(i)], "p_good": float(probs[int(i)])})

    if chosen is None:
        action_idx = rl.select_action(entry, available_slots)
        if action_idx is not None:
            chosen = available_slots[action_idx]
            decision_source = "RL"
        else:
            chosen = min(available_slots, key=lambda s: euclid(s, entry))
            decision_source = "Greedy"
            action_idx = None

    # ------------------------------
    # A* path
    # ------------------------------
    try:
        path, expanded, metrics_astar = run_astar(grid, entry, chosen)
    except Exception as e:
        traceback.print_exc()
        raise HTTPException(status_code=500, detail=str(e))

    rl_top_actions = rl.get_top_actions(entry, available_slots, k=3)

    explain = {
        "why": [
            {
                "source": "A*",
                "detail": {
                    "path_length": metrics_astar.get("path_length", 0),
                    "nodes_expanded": metrics_astar.get("nodes_expanded", 0),
                },
            },
            {
                "source": "Fuzzy",
                "detail": {
                    "occupied_slots": occupied_slots,
                    "total_slots": total_slots,
                    "crowdiness_score": fuzzy_score,
                    "members": fuzzy_members,
                },
            },
            {
                "source": "RL",
                "detail": {
                    "decision": decision_source,
                    "chosen_action_index": action_idx,
                    "top_actions": rl_top_actions,
                },
            },
            {
                "source": "ML",
                "detail": {
                    "status": "used" if ml_used else "not_used",
                    "top_slots": ml_top,
                    "model_loaded": ml_ranker.is_loaded(),
                },
            },
        ],
        "final_decision": decision_source,

        # UI keys
        "a_star": {
            "path_length": metrics_astar.get("path_length", 0),
            "nodes_expanded": metrics_astar.get("nodes_expanded", 0),
        },
        "fuzzy": {
            "members": fuzzy_members,
            "score": fuzzy_score,
        },
        "rl": {
            "decision": decision_source,
            "chosen_action_index": action_idx,
            "top_actions": rl_top_actions,
        },
        "ml": {
            "status": "used" if ml_used else "not_used",
            "top_slots": ml_top,
            "model_loaded": ml_ranker.is_loaded(),
        },
    }

    metrics = {"compute_time_ms": (time.perf_counter() - t0) * 1000.0}
    metrics.update(metrics_astar or {})

    return {
        "chosen_slot": chosen,
        "path": path or [],
        "explainability": explain,
        "metrics": metrics,
    }


@app.post("/load_dataset")
async def load_dataset():
    try:
        info = dataset.build_demo_dataset()
        return {"status": "ok", "message": "dataset loaded", "samples": info.get("samples", 0)}
    except Exception as e:
        traceback.print_exc()
        raise HTTPException(status_code=500, detail=str(e))


@app.post("/train")
async def train(req: TrainRequest):
    try:
        t0 = time.time()
        agent, rewards = dataset.train_agent(episodes=req.episodes, verbose=req.verbose)

        global rl
        rl = agent
        rl.save()

        duration = time.time() - t0
        avg_reward = float(sum(rewards) / len(rewards)) if rewards else 0.0
        best_reward = float(max(rewards)) if rewards else 0.0

        return {
            "status": "done",
            "episodes": req.episodes,
            "duration_s": round(duration, 3),
            "avg_reward": avg_reward,
            "best_reward": best_reward,
        }
    except Exception as e:
        traceback.print_exc()
        raise HTTPException(status_code=500, detail=str(e))


@app.post("/train_ml")
async def train_ml(req: TrainMLRequest):
    """
    Train supervised ML slot ranker and save to models/slot_ranker.joblib
    """
    try:
        t0 = time.time()

        data = dataset.build_ml_training_data(n_samples=req.samples)
        X = np.array(data["X"], dtype=np.float32)
        y = np.array(data["y"], dtype=np.int32)

        ml_ranker.fit(X, y)
        ml_ranker.save()

        duration = time.time() - t0
        pos = int(y.sum())
        total = int(len(y))

        return {
            "status": "done",
            "samples": total,
            "positive_labels": pos,
            "duration_s": round(duration, 3),
            "saved_to": "models/slot_ranker.joblib",
        }

    except Exception as e:
        traceback.print_exc()
        raise HTTPException(status_code=500, detail=str(e))
