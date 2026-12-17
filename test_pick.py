"""06_pick.py 시험. 임시 폴더만 쓰므로 실제 points.csv는 건드리지 않는다."""
import json
import tempfile
from importlib import import_module
from pathlib import Path

import matplotlib.pyplot as plt
import numpy as np
from matplotlib.backend_bases import KeyEvent, MouseEvent

from points_io import COORDS, cell, clear, load, make_tasks, next_task

pick = import_module("06_pick")
CFG = json.loads(Path("config.json").read_text(encoding="utf-8"))["points"]
pick.simpledialog.askstring = lambda title, text, **kw: "시험 지점"


def press(s, x, y):
    px, py = s.main.transData.transform((x, y))
    s.canvas_event = MouseEvent("button_press_event", s.fig.canvas, px, py, button=1)
    s.fig.canvas.callbacks.process("button_press_event", s.canvas_event)


def key(s, name):
    s.fig.canvas.callbacks.process("key_press_event", KeyEvent("key_press_event", s.fig.canvas, name))


def pick_point(s, x, y):
    press(s, x, y)  # 넓은 화면
    press(s, x, y)  # 확대 화면


def drawn_dot(s):
    """화면에 실제로 그려진 밝은 점의 무게중심을 영상 좌표로 되돌린다. extent가 틀리면 여기서 어긋난다."""
    s.fig.canvas.draw()
    gray = np.asarray(s.fig.canvas.buffer_rgba())[:, :, :3].min(axis=2).astype(float)
    box = s.main.get_window_extent()
    inside = np.zeros_like(gray, dtype=bool)
    inside[int(gray.shape[0] - box.y1) + 3:int(gray.shape[0] - box.y0) - 3, int(box.x0) + 3:int(box.x1) - 3] = True
    rows, cols = np.nonzero((gray > 250) & inside)
    return s.main.transData.inverted().transform((cols.mean() + 0.5, gray.shape[0] - rows.mean() - 0.5))


def dots(points):
    image = np.full((1000, 1000), 0.1, dtype="float32")
    image[:20] = 1  # 밝기 범위(1~99%)의 위쪽 끝. 확대 화면에는 들어오지 않는 줄이라 흰 점은 하나만 남는다.
    for x, y in points:
        image[y, x] = 5
    return image


def test_position(folder):
    spots = {1: (57, 61), 13: (500, 430), 30: (941, 938)}  # 왼쪽 위, 중앙, 오른쪽 아래
    s = pick.open_picker(dots(spots.values()), dots(spots.values()), CFG, folder / "a.csv")
    for pid in range(1, 31):
        left, top, w, h = cell(CFG, pid)
        x, y = spots.get(pid, (left + w / 2, top + h / 2))
        press(s, x, y)
        if pid in spots:
            assert np.abs(drawn_dot(s) - (x, y)).max() < 0.1, (pid, drawn_dot(s))
        press(s, x, y)
    rows = load(folder / "a.csv")
    for pid, (x, y) in spots.items():
        assert abs(float(rows[pid - 1]["ref_x1"]) - x) < 0.01 and abs(float(rows[pid - 1]["ref_y1"]) - y) < 0.01
    assert pick.current(s) == ("dist", 1, 1)
    plt.close(s.fig)


def test_resume_undo_skip(folder):
    path, image = folder / "b.csv", dots([])
    s = pick.open_picker(image, image, CFG, path)
    press(s, 300, 100)
    assert s.zoom is None and not path.exists()  # 1번 칸 밖은 받지 않는다.
    pick_point(s, 100.25, 100.5)
    pick_point(s, 300, 100)
    key(s, "u")
    assert load(path)[1]["ref_x1"] == "" and load(path)[0]["ref_x1"] == "100.250"
    key(s, "n")
    assert load(path)[1]["desc"].startswith("[건너뜀] 시험 지점") and pick.current(s) == ("ref", 1, 3)
    plt.close(s.fig)

    s = pick.open_picker(image, image, CFG, path)  # 껐다 켜도 이어진다.
    assert pick.current(s) == ("ref", 1, 3)
    press(s, 500, 100)
    key(s, "u")
    assert s.zoom is None and load(path)[0]["ref_x1"] == "100.250"  # 확대 화면의 u는 저장된 점을 지우지 않는다.
    key(s, "u")
    assert pick.current(s) == ("ref", 1, 1)  # 다시 켠 뒤의 u는 건너뛴 2번이 아니라 1번 점을 지운다.
    pick.messagebox.askokcancel = lambda *a, **kw: False
    key(s, "q")
    assert plt.fignum_exists(s.fig.number)  # 남은 점이 있으면 확인을 받고, 취소하면 닫지 않는다.
    while (task := pick.current(s)):
        left, top, w, h = cell(CFG, task[2])
        pick_point(s, left + w / 2, top + h / 2)
    rows = load(path)
    assert sum(all(r[c] for c in COORDS) for r in rows) == 29 and not any(r["role"] for r in rows)
    key(s, "q")
    assert not plt.fignum_exists(s.fig.number)

    clear(path, [2])  # --redo 2: 건너뛴 칸을 되살리고 다른 점은 그대로 둔다.
    again = load(path)
    assert next_task(make_tasks(CFG["seed"]), again) == ("ref", 1, 2) and again[1]["desc"] == ""
    assert [r for r in again if r["id"] != "2"] == [r for r in rows if r["id"] != "2"]


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as tmp:
        for test in (test_position, test_resume_undo_skip):
            test(Path(tmp))
            print("통과", test.__name__)
