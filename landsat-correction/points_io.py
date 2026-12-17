"""points.csv 읽기와 저장, 칸 나누기, 찍는 순서. 06_pick.py와 07_fit.py가 함께 쓴다."""
import csv
import os
import warnings

import numpy as np
from rasterio.errors import NotGeoreferencedWarning

warnings.filterwarnings("ignore", category=NotGeoreferencedWarning)  # 왜곡 영상에는 일부러 좌표계를 넣지 않았다.

COORDS = [f"{image}_{axis}{turn}" for image in ("ref", "dist") for turn in (1, 2) for axis in "xy"]
FIELDS = ["id", "role", "desc"] + COORDS
SKIP = "[건너뜀]"


def load(path):
    if not path.exists():
        return [dict.fromkeys(FIELDS, "") | {"id": str(i)} for i in range(1, 31)]
    with open(path, newline="", encoding="utf-8-sig") as f:
        return list(csv.DictReader(f))


def save(path, rows, on_locked=None):
    # 쓰는 도중에 꺼져도 앞서 찍은 점이 남게 새 파일에 쓴 뒤 바꾼다.
    tmp = path.with_suffix(".tmp")
    with open(tmp, "w", newline="", encoding="utf-8-sig") as f:
        out = csv.DictWriter(f, FIELDS)
        out.writeheader()
        out.writerows(rows)
    while True:
        try:
            return os.replace(tmp, path)
        except PermissionError:  # 엑셀로 열어 두면 바꿀 수 없다.
            if on_locked is None:
                raise
            on_locked(path.name)


def is_skipped(row):
    return row["desc"].startswith(SKIP)


def cell(p, pid):
    """칸의 왼쪽, 위, 폭, 높이. 정수가 픽셀 중심이라 칸의 경계는 0.5만큼 앞에 있다."""
    inner = 1000 - 2 * p["margin_px"]
    w, h = inner / p["grid_cols"], inner / p["grid_rows"]
    row, col = divmod(pid - 1, p["grid_cols"])
    return p["margin_px"] + col * w - 0.5, p["margin_px"] + row * h - 0.5, w, h


def make_tasks(seed):
    first = [(image, 1, i) for image in ("ref", "dist") for i in range(1, 31)]
    order = np.random.default_rng(seed).permutation(np.arange(1, 31))  # 다시 켜도 같은 순서여야 이어진다.
    return first + [(image, 2, int(i)) for i in order for image in ("ref", "dist")]


def next_task(tasks, rows):
    return next((t for t in tasks if not is_skipped(rows[t[2] - 1]) and not rows[t[2] - 1][f"{t[0]}_x{t[1]}"]), None)


def previous_task(tasks, rows):
    task = next_task(tasks, rows)
    before = tasks[:tasks.index(task)] if task else tasks
    return next((t for t in reversed(before) if not is_skipped(rows[t[2] - 1])), None)


def clear(path, ids):
    """서로 다른 지점을 찍은 점이나 건너뛴 칸만 1·2회차를 모두 비워 다시 찍게 한다."""
    rows = load(path)
    for pid in ids:
        rows[pid - 1].update(dict.fromkeys(COORDS, ""))
        if is_skipped(rows[pid - 1]):
            rows[pid - 1]["desc"] = ""
    save(path, rows)
