import csv
from pathlib import Path

import matplotlib.pyplot as plt
import numpy as np
import rasterio

LEFT, TOP, SIZE = 400, 200, 200  # 강과 다리가 함께 보이는 곳을 원본만 보고 정했다.
BAR_PX = 1000 / 30
# A4 요약에 높이 82mm로 들어가면 약 0.7배로 줄어든다. 줄어든 뒤에도 7pt 안팎이 되게 정했다.
plt.rcParams.update({"font.size": 10.5})


def read(name):
    with rasterio.open(f"data/{name}_b5.tif") as src:
        return src.read(1)[TOP:TOP + SIZE, LEFT:LEFT + SIZE]


def read_rmse():
    with open("out/table2_rmse.csv", encoding="utf-8-sig", newline="") as f:
        return {r["metric"]: f"{float(r['rmse_px']):.2f} px ({float(r['rmse_m']):.1f} m)" for r in csv.DictReader(f)}


def overlay(original, compared, low, high):
    """원본을 빨강, 비교 영상을 초록과 파랑(청록)에 넣는다. 두 영상이 같으면 회색이 된다."""
    stack = np.stack([original, compared, compared], axis=-1)
    return np.clip((stack - low) / (high - low), 0, 1)


def draw_scale(ax):
    x, y = LEFT + SIZE - 12 - BAR_PX, TOP + SIZE - 12
    ax.add_patch(plt.Rectangle((x - 6, y - 17), BAR_PX + 12, 23, fc="black", ec="none", alpha=0.75))
    ax.plot([x, x + BAR_PX], [y, y], color="white", lw=4, solid_capstyle="butt")
    ax.text(x + BAR_PX / 2, y - 3.5, "1 km", color="white", ha="center", va="bottom", fontsize=11)


def main():
    original, rmse = read("toa"), read_rmse()
    images = [read("distorted"), read("restored")]
    if any(np.isnan(image).any() for image in (original, *images)):
        raise SystemExit("고른 범위에 값이 없는 픽셀이 있습니다.")
    low, high = np.percentile(original, [1, 99])  # 두 칸이 같은 밝기 범위를 쓴다.

    fig, axes = plt.subplots(1, 2, figsize=(9.6, 4.6), layout="constrained")
    for ax, image, title, metric in zip(axes, images, ("Before correction", "After affine correction"), ("보정 전", "보정 후")):
        ax.imshow(overlay(original, image, low, high), interpolation="nearest",
                  extent=(LEFT - 0.5, LEFT + SIZE - 0.5, TOP + SIZE - 0.5, TOP - 0.5))
        ax.set_autoscale_on(False)
        ax.set_title(f"{title}\nCheck-point RMSE: {rmse[metric]}", fontsize=12)
        ax.set(xlabel="x (column)", ylabel="y (row)", xticks=range(LEFT, LEFT + SIZE, 50), yticks=range(TOP, TOP + SIZE, 50))
        ax.label_outer()
        draw_scale(ax)
    # 강은 어두워서 그 영상의 색이 빠지고 상대 영상의 색으로 보인다. 적어 두지 않으면 거꾸로 읽게 된다.
    fig.supxlabel("Band 5 TOA reflectance. Red channel: original. Cyan channel: distorted (left) or corrected (right). Gray or black: match.\n"
                  "The river is dark, so its color is reversed: cyan river = original position, red river = distorted position.", fontsize=10)
    fig.savefig("out/fig2_geo.png", dpi=200)


if __name__ == "__main__":
    main()
