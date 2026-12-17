import json
from importlib import import_module
from pathlib import Path

import matplotlib.pyplot as plt
import numpy as np
import rasterio

toa = import_module("02_toa")  # 파일 이름이 숫자로 시작해 import 문으로는 부를 수 없다.

# A4 요약에 폭 176mm로 들어가면 약 0.69배로 줄어든다. 줄어든 뒤에도 7pt를 넘게 정했다.
plt.rcParams.update({"font.size": 10.5, "axes.titlesize": 12})


def draw_panels(fig, grid, points, panels):
    for i, (image, title, label, low, high) in enumerate(panels):
        ax = fig.add_subplot(grid[0, i])
        shown = ax.imshow(image, cmap="gray", vmin=low, vmax=high)
        ax.set(title=title, xlabel="x (column)", ylabel="y (row)", xticks=range(0, 1000, 250), yticks=range(0, 1000, 250))
        if i:  # 세 칸의 세로축이 같으므로 왼쪽 칸에만 적고 영상을 크게 쓴다.
            ax.set_ylabel("")
            ax.tick_params(labelleft=False)
        fig.colorbar(shown, cax=ax.inset_axes([1.04, 0, 0.05, 1]), label=label, extend="both")
        for n, (x, y) in enumerate(points.values(), 1):
            ax.plot(x, y, "o", ms=7, mfc="none", mec="red", mew=1.5)
            ax.annotate(str(n), (x, y), xytext=(5, 4), textcoords="offset points",
                        color="yellow", fontsize=13, weight="bold")


def draw_table(ax, points, dn, rho_prime, rho):
    rows = [[f"{n} {name}", f"({x}, {y})", str(dn[y, x]), f"{rho_prime[y, x]:.6f}", f"{rho[y, x]:.6f}"]
            for n, (name, (x, y)) in enumerate(points.items(), 1)]
    ax.axis("off")
    table = ax.table(rows, colLabels=["Point", "(x, y)", "DN", "ρ′", "ρ"],
                     loc="center", cellLoc="center", colWidths=[0.14] * 5)
    table.auto_set_font_size(False)
    table.set_fontsize(11)
    table.scale(1, 1.35)


def main():
    points = json.loads(Path("check_points.json").read_text(encoding="utf-8"))
    with rasterio.open("data/crop_b5.tif") as src:
        dn = src.read(1)
    mtl = toa.read_mtl()
    mult, add = toa.coefficients(mtl, 5)
    rho_prime, rho = toa.to_toa(dn, mult, add, float(mtl["SUN_ELEVATION"]))

    # 보정 전후를 같은 밝기 범위로 그려야 차이가 보인다. DN 범위는 ρ′ 범위를 DN으로 되돌린 값이다.
    vmax = float(np.percentile(rho, 99))
    panels = (
        (dn, "Band 5 DN", "DN", -add / mult, (vmax - add) / mult),
        (rho_prime, "Before sun-elevation\ncorrection (ρ′)", "ρ′ (unitless)", 0, vmax),
        (rho, "TOA reflectance (ρ)", "ρ (unitless)", 0, vmax),
    )
    fig = plt.figure(figsize=(10, 4.4), layout="constrained")
    grid = fig.add_gridspec(2, 3, height_ratios=[3.6, 1], wspace=0.06)
    draw_panels(fig, grid, points, panels)
    draw_table(fig.add_subplot(grid[1, :]), points, dn, rho_prime, rho)
    fig.savefig("out/fig1_toa.png", dpi=200)


if __name__ == "__main__":
    main()
