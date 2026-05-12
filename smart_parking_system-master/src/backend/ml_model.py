# src/backend/ml_model.py
import os
import joblib
import numpy as np
from typing import Dict, Tuple

BASE_DIR = os.path.dirname(os.path.abspath(__file__))
MODEL_PATH = os.path.join(BASE_DIR, "models", "slot_ranker.joblib")


def build_feature_vector(
    path_length: float,
    occupied_slots: int,
    total_slots: int,
    fuzzy_members: Dict[str, float],
    slot: Tuple[int, int],
    grid_shape: Tuple[int, int],
):
    rows, cols = grid_shape
    r, c = slot

    occupied_ratio = (occupied_slots / total_slots) if total_slots else 0.0

    # normalize slot position to [0,1]
    slot_row_norm = (r / (rows - 1)) if rows > 1 else 0.0
    slot_col_norm = (c / (cols - 1)) if cols > 1 else 0.0

    low = float(fuzzy_members.get("low", 0.0))
    med = float(fuzzy_members.get("med", 0.0))
    high = float(fuzzy_members.get("high", 0.0))

    return np.array([
        float(path_length),
        float(occupied_ratio),
        low,
        med,
        high,
        float(slot_row_norm),
        float(slot_col_norm),
    ], dtype=np.float32)


class SlotRanker:
    """
    Supervised ML model to rank parking slots.
    Predicts P(good_slot) for each candidate.
    """
    def __init__(self):
        self.model = None

    def is_loaded(self) -> bool:
        return self.model is not None

    def load(self, path: str = MODEL_PATH):
        if os.path.exists(path):
            self.model = joblib.load(path)

    def save(self, path: str = MODEL_PATH):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        joblib.dump(self.model, path)

    def fit(self, X: np.ndarray, y: np.ndarray):
        from sklearn.ensemble import RandomForestClassifier

        clf = RandomForestClassifier(
            n_estimators=200,
            random_state=42,
            class_weight="balanced",
        )
        clf.fit(X, y)
        self.model = clf

    def predict_proba(self, X: np.ndarray) -> np.ndarray:
        if self.model is None or X.size == 0:
            return np.zeros((X.shape[0],), dtype=np.float32)

        proba = self.model.predict_proba(X)
        return proba[:, 1].astype(np.float32)
