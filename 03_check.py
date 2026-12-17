import csv
import json
from pathlib import Path

import numpy as np
import rasterio

# 코드 결과를 보기 전에 계산기로 구한 밴드 5 반사율이다. 코드에 맞춰 고치지 않는다.
HAND = {"water": 0.016056, "forest": 0.344592, "urban": 0.185252}
TOLERANCE = 0.0001


def read(name):
    with rasterio.open(f"data/{name}.tif") as src:
        return src.read(1)


def write_table(points, dn, rho):
    diffs = []
    with open("out/table1_handcheck.csv", "w", newline="", encoding="utf-8") as f:
        out = csv.writer(f)
        out.writerow(["point", "band", "x", "y", "dn", "hand_rho", "code_rho", "abs_diff"])
        for name, (x, y) in points.items():
            diff = abs(HAND[name] - float(rho[y, x]))
            diffs.append(diff)
            out.writerow([name, 5, x, y, dn[y, x], f"{HAND[name]:.6f}", f"{rho[y, x]:.6f}", f"{diff:.7f}"])
    return diffs


def median_5x5(a, point):
    # 한 픽셀의 잡음에 판정이 흔들리지 않게 주변 5×5의 중앙값으로 비교한다.
    x, y = point
    return float(np.median(a[y - 2:y + 3, x - 2:x + 3]))


def main():
    points = json.loads(Path("check_points.json").read_text(encoding="utf-8"))
    dn4, dn5, rho4, rho5 = (read(n) for n in ("crop_b4", "crop_b5", "toa_b4", "toa_b5"))
    worst = max(write_table(points, dn5, rho5))
    forest5, water5 = median_5x5(rho5, points["forest"]), median_5x5(rho5, points["water"])
    forest4 = median_5x5(rho4, points["forest"])
    zeros = int((dn4 == 0).sum() + (dn5 == 0).sum())
    results = (
        (worst <= TOLERANCE, f"손 계산과 코드의 차이: 최대 {worst:.7f} <= {TOLERANCE}"),
        (forest5 > water5, f"밴드 5 중앙값: 숲 {forest5:.6f} > 물 {water5:.6f}"),
        (forest5 > forest4, f"숲 중앙값: 밴드 5 {forest5:.6f} > 밴드 4 {forest4:.6f}"),
        (zeros == 0, f"DN 0인 픽셀: {zeros}개"),
    )
    for ok, text in results:
        print("통과" if ok else "실패", "|", text)
    if not all(ok for ok, _ in results):
        raise SystemExit(1)


if __name__ == "__main__":
    main()
