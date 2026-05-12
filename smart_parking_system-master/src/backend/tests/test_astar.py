# src/backend/tests/test_astar.py
import os
import sys
# ensure backend module on path when running tests from src/backend
sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), "..")))

from a_star import astar

def test_astar_simple():
    grid = [
        [0,0,0,0,0],
        [0,1,1,1,0],
        [0,0,0,1,0],
        [0,1,0,0,0],
        [0,0,0,0,0]
    ]
    start = (0,0)
    goal = (4,4)
    path, expanded, metrics = astar(grid, start, goal)
    assert isinstance(path, list)
    assert isinstance(expanded, list)
    assert metrics["nodes_expanded"] > 0
    assert metrics["path_length"] >= 1
    assert path[0] == start
    assert path[-1] == goal
