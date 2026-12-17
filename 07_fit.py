import csv
import json
from importlib import import_module
from pathlib import Path

import numpy as np
import rasterio

from points_io import COORDS, is_skipped, load, save

distort = import_module("05_distort")


def assign_checks(count, seed):
    """id 순서로 3개씩 묶어 하나씩 검사점으로 정한다. 검사점이 영상 전체에 고르게 퍼진다."""
    rng = np.random.default_rng(seed)
    checks = np.zeros(count, dtype=bool)
    for start in range(0, count, 3):
        checks[start + rng.integers(3)] = True
    return checks


def fit_affine(dist, ref, c):
    """왜곡 → 원본 2×3 행렬. 좌표가 크면 이동과 회전이 서로 얽혀 계산이 불안정해지므로 중심을 빼고 푼다."""
    design = np.column_stack([dist - c, np.ones(len(dist))])
    solution = np.linalg.lstsq(design, ref - c, rcond=None)[0]
    linear, shift = solution[:2].T, solution[2]
    return np.column_stack([linear, shift + c - linear @ (c, c)])


def rmse(diff):
    return float(np.sqrt(np.mean(np.sum(diff ** 2, axis=1))))


def compute(rows, truth, seed, c):
    # COORDS 순서대로 (점, 영상, 회차, xy)로 묶는다.
    v = np.array([[float(r[k]) for k in COORDS] for r in rows]).reshape(-1, 2, 2, 2)
    ref, dist = v[:, 0].mean(axis=1), v[:, 1].mean(axis=1)
    checks = assign_checks(len(rows), seed)
    matrix = fit_affine(dist[~checks], ref[~checks], c)  # 검사점은 행렬 계산에 넣지 않는다.
    residual = distort.apply(matrix, dist) - ref
    grid = np.stack(np.meshgrid(np.arange(50, 1000, 100), np.arange(50, 1000, 100)), axis=-1).reshape(-1, 2)
    truth_diff = distort.apply(matrix, distort.apply(truth, grid)) - grid
    table = [("보정 전", int(checks.sum()), rmse(dist[checks] - ref[checks]), "비교 기준"),
             ("보정 후", int(checks.sum()), rmse(residual[checks]), "합격 판정"),
             ("기준점 잔차", int((~checks).sum()), rmse(residual[~checks]), "참고"),
             ("정답과의 차이", len(grid), rmse(truth_diff), "원인 분석")]
    # 두 번 찍은 값의 차이에는 오차가 두 번 들어 있어 √2로 나눠야 한 번 찍을 때의 오차가 된다.
    pick_error = float(np.std(v[:, :, 0] - v[:, :, 1], ddof=1) / np.sqrt(2))
    return matrix, checks, residual, table, pick_error


def write_csv(path, header, rows):
    with open(path, "w", newline="", encoding="utf-8-sig") as f:
        csv.writer(f).writerows([header, *rows])


def main():
    cfg, path = json.loads(Path("config.json").read_text(encoding="utf-8")), Path("points.csv")
    rows = load(path)
    used = [r for r in rows if not is_skipped(r)]
    if any(not r[k] for r in used for k in COORDS) or len(used) < 24 or len(used) % 3:
        raise SystemExit("좌표가 빠졌거나 점의 수가 맞지 않습니다(24개 이상, 3의 배수).")
    truth = np.array(json.loads(Path("data/truth_matrix.json").read_text(encoding="utf-8")))
    matrix, checks, residual, table, pick_error = compute(used, truth, cfg["points"]["seed"], cfg["distort"]["center_px"])

    for row, check in zip(used, checks):
        row["role"] = "check" if check else "gcp"
    save(path, rows)
    write_csv("out/table2_rmse.csv", ["metric", "points", "rmse_px", "rmse_m", "used_for"],
              [[name, n, f"{px:.4f}", f"{px * 30:.2f}", use] for name, n, px, use in table])
    write_csv("out/residuals.csv", ["id", "role", "desc", "dx", "dy", "dist"],
              [[r["id"], r["role"], r["desc"], f"{dx:.4f}", f"{dy:.4f}", f"{np.hypot(dx, dy):.4f}"]
               for r, (dx, dy) in zip(used, residual)])
    with rasterio.open("data/distorted_b5.tif") as src, rasterio.open("data/crop_b5.tif") as crop:
        restored = distort.warp(src.read(1), matrix)
        profile = {**crop.profile, "dtype": "float32", "nodata": np.nan}
    with rasterio.open("data/restored_b5.tif", "w", **profile) as dst:
        dst.write(restored, 1)

    for name, n, px, use in table:
        print(f"{name}: {n}개, {px:.4f}픽셀, {px * 30:.2f}m ({use})")
    print(f"찍기 오차: {pick_error:.4f}픽셀")
    print("합격" if table[1][2] <= cfg["pass_rmse_px"] else "불합격", f"(기준 {cfg['pass_rmse_px']}픽셀)")


if __name__ == "__main__":
    main()
