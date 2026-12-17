import json
import sys
import tkinter as tk
from pathlib import Path
from tkinter import messagebox, simpledialog
from types import SimpleNamespace

import matplotlib.pyplot as plt
import numpy as np
import rasterio

from points_io import SKIP, cell, clear, is_skipped, load, make_tasks, next_task, previous_task, save

# 도구 막대는 커서 좌표를 보여 준다. 숫자를 맞춰 찍으면 눈으로 찍은 오차를 잴 수 없어 없앤다.
plt.rcParams.update({"backend": "TkAgg", "font.family": "Malgun Gothic", "axes.unicode_minus": False, "toolbar": "None"})
WIDE, ZOOM = 240, 64
KEYS = {"u": "u", "ㅕ": "u", "n": "n", "ㅜ": "n", "q": "q", "ㅂ": "q"}  # 한글 입력 상태에서도 듣게 한다.
HELP = ("좋은 지점: 강과 다리가 만나는 모서리, 저수지 모서리,\n댐 끝, 큰 도로 교차로\n\n"
        "피할 지점: 강의 완만한 곡선, 숲 경계, 작은 골목,\n구름과 구름 그림자\n\n"
        "u  방금 찍은 점 다시 찍기 (확대 화면에서는 뒤로)\nn  이 칸 건너뛰기\nq  저장하고 종료")


def current(s):
    return next_task(s.tasks, s.rows)


def store(s):
    save(s.path, s.rows, lambda name: messagebox.showwarning("저장하지 못했습니다", f"{name}를 닫고 확인을 누르세요."))


def ask(s, title, text, initial=""):
    answer = simpledialog.askstring(title, text, initialvalue=initial, parent=s.window)
    s.canvas.focus_set()
    return (answer or "").strip()


def show(s, left, image, center, size, title):
    ax = s.fig.add_axes([left / 1124, 20 / 620, 512 / 1124, 512 / 620])
    x0, y0 = (int(np.clip(round(v) - size // 2, 0, 1000 - size)) for v in center)
    ax.imshow(s.images[image][y0:y0 + size, x0:x0 + size], cmap="gray", vmin=s.low, vmax=s.high,
              interpolation="nearest", extent=(x0 - 0.5, x0 + size - 0.5, y0 + size - 0.5, y0 - 0.5))
    ax.set(xticks=[], yticks=[], title=title)
    ax.set_autoscale_on(False)
    return ax


def draw(s):
    s.fig.clear()
    s.main, task = None, current(s)
    left = [t for t in s.tasks if not is_skipped(s.rows[t[2] - 1])]
    if task is None:
        s.fig.suptitle(f"{len(left) // 4}개 지점을 모두 찍었습니다. q를 누르고 '찍기 끝'이라고 알려 주세요.", y=0.5)
        return s.fig.canvas.draw_idle()
    image, turn, pid = task
    row, (x, y, w, h) = s.rows[pid - 1], cell(s.p, pid)
    center, size = (s.zoom, ZOOM) if s.zoom else ((x + w / 2, y + h / 2), WIDE)
    s.main = show(s, 30, image, center, size, "원본" if image == "ref" else "왜곡 영상")
    if image == "ref":
        if not s.zoom:
            s.main.add_patch(plt.Rectangle((x, y), w, h, fill=False, ec="yellow", lw=1))
        s.fig.text(600 / 1124, 0.6, HELP, fontsize=11, va="center", linespacing=1.5)
    else:
        px, py = float(row[f"ref_x{turn}"]), float(row[f"ref_y{turn}"])
        side = show(s, 582, "ref", (px, py) if s.zoom else center, size, f"원본에서 찍은 위치 ({turn}회차)")
        side.plot(px, py, "+", color="red", ms=16, mew=1)
    done = sum(bool(s.rows[t[2] - 1][f"{t[0]}_x{t[1]}"]) for t in left)
    step, s.note = s.note or ("정확한 위치를 클릭하세요" if s.zoom else "대략의 위치를 클릭하세요"), ""
    s.fig.suptitle(f"{done + 1}/{len(left)} · {'원본' if image == 'ref' else '왜곡'} {turn}회차 · {pid}번 칸 · "
                   f"{row['desc'] or '지점을 고르세요'}\n{step}", fontsize=12)
    s.fig.canvas.draw_idle()


def click(s, event):
    # 더블클릭의 두 번째 신호가 확대 화면의 클릭으로 잘못 저장되는 것을 막는다.
    if s.main is None or event.inaxes is not s.main or event.button != 1 or event.dblclick:
        return
    image, turn, pid = current(s)
    row, (x, y, w, h) = s.rows[pid - 1], cell(s.p, pid)
    choosing = image == "ref" and turn == 1
    if choosing and not (x <= event.xdata <= x + w and y <= event.ydata <= y + h):
        s.note = "노란 칸 안에서 고르세요"
    elif s.zoom is None:
        s.zoom = tuple(v + s.rng.integers(-8, 9) for v in (event.xdata, event.ydata))
    else:
        desc = ask(s, "지점 설명", "다시 찾을 수 있게 적으세요 (예: 다리 북쪽 끝의 왼쪽 모서리)", row["desc"]) if choosing else row["desc"]
        if not desc:
            return
        s.history.append([dict(r) for r in s.rows])
        row.update({"desc": desc, f"{image}_x{turn}": f"{event.xdata:.3f}", f"{image}_y{turn}": f"{event.ydata:.3f}"})
        s.zoom = None
        store(s)
    draw(s)


def undo(s):
    if s.history:
        s.rows = s.history.pop()
    elif task := previous_task(s.tasks, s.rows):  # 다시 켠 뒤에는 되돌릴 기록이 없어 순서상 바로 앞의 점을 지운다.
        s.rows[task[2] - 1].update({f"{task[0]}_x{task[1]}": "", f"{task[0]}_y{task[1]}": ""})
    store(s)


def command(s, key):
    if key == "q":  # 찍을 때마다 저장하므로 따로 저장할 것은 없다. 남은 점이 있는데 실수로 닫는 것만 막는다.
        if current(s) is None or messagebox.askokcancel("아직 남았습니다", "찍을 점이 남았습니다. 그래도 닫을까요?", parent=s.window):
            plt.close(s.fig)
        return
    if key == "u" and s.zoom is None:
        undo(s)
    elif key == "n" and (task := current(s)):
        reason = ask(s, "건너뛰기", f"{task[2]}번 칸을 건너뛰는 이유")
        if not reason:
            return
        s.history.append([dict(r) for r in s.rows])
        s.rows[task[2] - 1]["desc"] = f"{SKIP} {reason} | {s.rows[task[2] - 1]['desc']}"
        store(s)
    s.zoom = None
    draw(s)


def open_picker(ref, dist, points_cfg, path):
    fig = plt.figure("좌표 찍기", figsize=(11.24, 6.2), dpi=100)
    fig.canvas.mpl_disconnect(fig.canvas.manager.key_press_handler_id)  # matplotlib의 q 같은 단축키를 끈다.
    s = SimpleNamespace(images={"ref": ref, "dist": dist}, p=points_cfg, path=path, rows=load(path), fig=fig,
                        tasks=make_tasks(points_cfg["seed"]), zoom=None, note="", history=[], main=None,
                        rng=np.random.default_rng(), window=fig.canvas.manager.window, canvas=fig.canvas.get_tk_widget(),
                        low=np.percentile(ref, 1), high=np.percentile(ref, 99))  # 두 영상이 같은 밝기 범위를 쓴다.
    bar = tk.Frame(s.window)
    bar.pack(side="bottom", fill="x")
    for key, text in (("u", "다시 찍기 (u)"), ("n", "건너뛰기 (n)"), ("q", "저장하고 종료 (q)")):
        tk.Button(bar, text=text, takefocus=0, command=lambda k=key: command(s, k)).pack(side="left", padx=6, pady=4)
    s.window.resizable(False, False)
    s.window.protocol("WM_DELETE_WINDOW", lambda: command(s, "q"))  # 창의 X 단추도 같은 확인을 거친다.
    fig.canvas.mpl_connect("button_press_event", lambda e: click(s, e))
    fig.canvas.mpl_connect("key_press_event", lambda e: e.key in KEYS and command(s, KEYS[e.key]))
    draw(s)
    return s


def main():
    path = Path("points.csv")
    if sys.argv[1:2] == ["--redo"]:  # 예: --redo 7 12
        clear(path, map(int, sys.argv[2:]))
    images = [rasterio.open(f"data/{name}_b5.tif").read(1) for name in ("toa", "distorted")]
    open_picker(*images, json.loads(Path("config.json").read_text(encoding="utf-8"))["points"], path)
    plt.show()


if __name__ == "__main__":
    main()
