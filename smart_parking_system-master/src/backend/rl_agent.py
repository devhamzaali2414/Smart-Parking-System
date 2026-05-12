# src/backend/rl_agent.py
import numpy as np
import json
import os
from collections import defaultdict
from typing import List, Tuple, Dict, Optional


class TabularRLAgent:
    """
    Simple tabular Q-learning agent for slot selection.

    State representation:
        Tuple (entry_r, entry_c)

    Action:
        Index of available slot list (0..N-1)

    Q-table structure:
        Q[(entry_r, entry_c)][slot_index] = value
    """

    def __init__(self, lr=0.1, gamma=0.95, eps=0.2):
        self.lr = lr
        self.gamma = gamma
        self.eps = eps
        # nested dict: state -> action_index -> qvalue
        self.Q = defaultdict(lambda: defaultdict(float))

    # Convert entry coordinate into a compact state representation
    def _make_state(self, entry: Tuple[int, int]) -> Tuple[int, int]:
        return (int(entry[0]), int(entry[1]))

    # Choose action using epsilon-greedy
    def select_action(self, entry: Tuple[int, int], available_slots: List[Tuple[int, int]]) -> Optional[int]:
        state = self._make_state(entry)

        if len(available_slots) == 0:
            return None

        # Exploration
        if np.random.rand() < self.eps:
            return int(np.random.randint(len(available_slots)))

        # Exploitation: pick action with highest Q (default 0)
        qvals = self.Q[state]
        best_a = 0
        best_q = float("-inf")

        for a in range(len(available_slots)):
            q = float(qvals.get(a, 0.0))
            if q > best_q:
                best_q = q
                best_a = a

        return int(best_a)

    # Update Q-table using Q-learning formula
    def update(self, entry: Tuple[int, int], action_idx: int, reward: float, next_entry: Tuple[int, int], done: bool):
        s = self._make_state(entry)
        ns = self._make_state(next_entry)

        q_old = float(self.Q[s].get(action_idx, 0.0))

        if done:
            target = reward
        else:
            # estimate next state's best action value
            next_vals = self.Q[ns]
            best_next = max(next_vals.values()) if next_vals else 0.0
            target = reward + self.gamma * best_next

        self.Q[s][action_idx] = q_old + self.lr * (target - q_old)

    # Return top-Q values for explainability
    def get_top_actions(self, entry: Tuple[int, int], available_slots: List[Tuple[int, int]], k: int = 3):
        state = self._make_state(entry)
        qvals = self.Q[state]

        items = []
        for i, slot in enumerate(available_slots):
            q = float(qvals.get(i, 0.0))
            items.append({"slot": slot, "q": q})

        items.sort(key=lambda x: x["q"], reverse=True)
        return items[:k]

    # Save / load model
    def save(self, path: str = "models/rl_model.json"):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        serializable = {}
        for state, actions in self.Q.items():
            # state -> string "(r,c)"
            serializable[str(state)] = {str(a): float(v) for a, v in actions.items()}
        with open(path, "w") as f:
            json.dump(serializable, f)
        return path

    def load(self, path: str = "models/rl_model.json"):
        if not os.path.exists(path):
            # nothing to load
            return
        with open(path, "r") as f:
            raw = json.load(f)
        self.Q = defaultdict(lambda: defaultdict(float))
        for k, v in raw.items():
            # k is like "(r, c)"
            cleaned = k.strip().lstrip("(").rstrip(")").split(",")
            state = (int(cleaned[0]), int(cleaned[1]))
            for action_str, q in v.items():
                self.Q[state][int(action_str)] = float(q)
