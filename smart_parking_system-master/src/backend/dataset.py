# src/backend/dataset.py
import numpy as np
import random
import time
from typing import Tuple, List, Dict

from a_star import astar as run_astar
from rl_agent import TabularRLAgent
from fuzzy import compute_zone_crowdiness
import ml_model


# ---------------------------
# Demo dataset builder
# ---------------------------
def build_demo_dataset(n_samples: int = 200) -> Dict:
    """
    Simple synthetic dataset (not ML training). Just for demo.
    """
    samples = []
    for _ in range(n_samples):
        entry = (random.randint(0, 5), random.randint(0, 5))
        slot = (random.randint(0, 5), random.randint(0, 5))
        dist = abs(entry[0] - slot[0]) + abs(entry[1] - slot[1])
        samples.append({"entry": entry, "slot": slot, "dist": dist})

    time.sleep(0.05)
    return {"samples": n_samples, "note": "synthetic demo dataset created"}


# ---------------------------
# Environment & RL training
# ---------------------------
class ParkingEnv:
    """
    Simple simulation environment for RL training.
    Grid values:
      0 = free
      1 = blocked (occupied/obstacle)
    """

    def __init__(self, base_grid: List[List[int]]):
        self.base_grid = np.array(base_grid, dtype=int)
        self.rows, self.cols = self.base_grid.shape

    def random_entry(self) -> Tuple[int, int]:
        side = random.randint(0, 3)
        if side == 0:
            return (0, random.randint(0, self.cols - 1))
        if side == 1:
            return (random.randint(0, self.rows - 1), self.cols - 1)
        if side == 2:
            return (self.rows - 1, random.randint(0, self.cols - 1))
        return (random.randint(0, self.rows - 1), 0)

    def get_available_slots(self, grid: np.ndarray) -> List[Tuple[int, int]]:
        slots = []
        for r in range(self.rows):
            for c in range(self.cols):
                if grid[r, c] == 0:
                    slots.append((r, c))
        return slots

    def compute_reward(self, entry: Tuple[int, int], dest: Tuple[int, int], grid: np.ndarray) -> Tuple[float, int]:
        try:
            path, expanded, metrics = run_astar(grid.tolist(), entry, dest)
        except Exception:
            return -50.0, -1

        if not path:
            return -50.0, -1

        length = len(path)
        return float(100 - length), int(length)

    def run_episode(self, agent: TabularRLAgent) -> Dict:
        grid = self.base_grid.copy()
        entry = self.random_entry()
        slots = self.get_available_slots(grid)

        if not slots:
            return {"reward": -100.0, "success": False}

        action_idx = agent.select_action(entry, slots)

        if action_idx is None or action_idx < 0 or action_idx >= len(slots):
            action_idx = random.randint(0, len(slots) - 1)

        chosen_slot = slots[action_idx]
        reward, path_len = self.compute_reward(entry, chosen_slot, grid)

        done = True
        agent.update(entry, action_idx, reward, entry, done)

        return {
            "reward": float(reward),
            "success": reward > 0,
            "entry": entry,
            "chosen": chosen_slot,
            "path_len": path_len,
        }


def train_agent(episodes: int = 1000, verbose: bool = False):
    """
    Train RL agent in ParkingEnv.
    Saves to models/rl_model.json via rl_agent.py
    """
    base_grid = [
        [0, 0, 0, 1, 0, 0],
        [0, 1, 0, 1, 0, 0],
        [0, 0, 0, 0, 0, 0],
        [1, 1, 0, 1, 0, 0],
        [0, 0, 0, 0, 0, 1],
        [0, 0, 1, 0, 0, 0],
    ]

    env = ParkingEnv(base_grid)
    agent = TabularRLAgent()
    rewards = []

    for ep in range(1, episodes + 1):
        res = env.run_episode(agent)
        rewards.append(res["reward"])

        if verbose and (ep % max(1, episodes // 10) == 0):
            recent_avg = float(np.mean(rewards[-max(1, episodes // 10):]))
            print(f"[train] ep {ep}/{episodes} recent_avg={recent_avg:.2f}")

    agent.save()
    return agent, rewards


# ---------------------------
# ML training data builder (NEW)
# ---------------------------
def build_ml_training_data(n_samples: int = 800) -> Dict:
    """
    Build supervised ML dataset for slot ranking.

    Features (same as ml_model.build_feature_vector):
      [path_length, occupied_ratio, fuzzy_low, fuzzy_med, fuzzy_high, slot_row_norm, slot_col_norm]

    Label:
      1 = good slot, 0 = bad slot
    """
    base_grid = [
        [0, 0, 0, 1, 0, 0],
        [0, 1, 0, 1, 0, 0],
        [0, 0, 0, 0, 0, 0],
        [1, 1, 0, 1, 0, 0],
        [0, 0, 0, 0, 0, 1],
        [0, 0, 1, 0, 0, 0],
    ]

    rows = len(base_grid)
    cols = len(base_grid[0])
    total_slots = rows * cols

    X, y = [], []
    tries = 0

    while len(y) < n_samples and tries < n_samples * 5:
        tries += 1

        entry = (random.randint(0, rows - 1), random.randint(0, cols - 1))
        slot = (random.randint(0, rows - 1), random.randint(0, cols - 1))

        path, expanded, metrics = run_astar(base_grid, entry, slot)
        if not path:
            continue

        path_length = float(len(path))

        # simulate random crowd level
        free_slots = random.randint(0, total_slots)
        occupied_slots = total_slots - free_slots

        fuzzy_result = compute_zone_crowdiness(
            occupied_slots=occupied_slots,
            total_slots=total_slots,
            return_memberships=True
        )
        members = fuzzy_result["members"]
        crowd_score = float(fuzzy_result["score"])

        fv = ml_model.build_feature_vector(
            path_length=path_length,
            occupied_slots=occupied_slots,
            total_slots=total_slots,
            fuzzy_members=members,
            slot=slot,
            grid_shape=(rows, cols),
        )

        # Label rule (simple + explainable)
        good = (path_length <= 8.0) and (crowd_score <= 0.6)

        X.append(fv.tolist())
        y.append(1 if good else 0)

    return {"X": X, "y": y, "samples": len(y)}
