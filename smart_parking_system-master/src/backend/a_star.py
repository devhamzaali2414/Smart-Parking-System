# src/backend/a_star.py
import heapq
import time
from math import hypot
from typing import List, Tuple, Dict, Optional

Grid = List[List[int]]
Point = Tuple[int, int]

def heuristic(a: Point, b: Point) -> float:
    # Euclidean distance heuristic
    return hypot(a[0] - b[0], a[1] - b[1])

def neighbors(pos: Point, rows: int, cols: int):
    x, y = pos
    # 4-neighborhood (N, E, S, W). If you want diagonals, add those moves.
    for dx, dy in ((0, 1), (1, 0), (0, -1), (-1, 0)):
        nx, ny = x + dx, y + dy
        if 0 <= nx < rows and 0 <= ny < cols:
            yield (nx, ny)

def reconstruct_path(came_from: Dict[Point, Point], current: Point) -> List[Point]:
    path = [current]
    while current in came_from:
        current = came_from[current]
        path.append(current)
    path.reverse()
    return path

def astar(grid: Grid, start: Point, goal: Point) -> Tuple[List[Point], List[Point], Dict]:
    """
    Run A* on a grid.
    grid: 0 = free, 1 = blocked
    start, goal: (row, col)
    Returns: (path, expanded_nodes_in_order, metrics)
    metrics keys: nodes_expanded, path_length, time_ms
    """
    t0 = time.perf_counter()

    if not grid:
        return [], [], {"nodes_expanded": 0, "path_length": 0, "time_ms": 0.0}

    rows = len(grid)
    cols = len(grid[0])

    # Basic bounds check
    sx, sy = start
    gx, gy = goal
    if not (0 <= sx < rows and 0 <= sy < cols and 0 <= gx < rows and 0 <= gy < cols):
        raise ValueError("start or goal out of bounds")

    if grid[sx][sy] == 1 or grid[gx][gy] == 1:
        # start or goal blocked
        return [], [], {"nodes_expanded": 0, "path_length": 0, "time_ms": (time.perf_counter() - t0) * 1000}

    open_heap = []
    # heap items: (f_score, g_score, (r,c))
    heapq.heappush(open_heap, (heuristic(start, goal), 0, start))

    came_from: Dict[Point, Point] = {}
    g_score: Dict[Point, float] = {start: 0.0}
    expanded: List[Point] = []
    visited = set()

    while open_heap:
        f, g, current = heapq.heappop(open_heap)
        if current in visited:
            continue
        visited.add(current)
        expanded.append(current)

        if current == goal:
            path = reconstruct_path(came_from, current)
            time_ms = (time.perf_counter() - t0) * 1000.0
            metrics = {"nodes_expanded": len(expanded), "path_length": len(path), "time_ms": time_ms}
            return path, expanded, metrics

        for nb in neighbors(current, rows, cols):
            nx, ny = nb
            if grid[nx][ny] == 1:  # obstacle
                continue

            tentative_g = g_score[current] + 1  # uniform cost per move
            if tentative_g < g_score.get(nb, float("inf")):
                came_from[nb] = current
                g_score[nb] = tentative_g
                f_score = tentative_g + heuristic(nb, goal)
                heapq.heappush(open_heap, (f_score, tentative_g, nb))

    # no path
    time_ms = (time.perf_counter() - t0) * 1000.0
    metrics = {"nodes_expanded": len(expanded), "path_length": 0, "time_ms": time_ms}
    return [], expanded, metrics
