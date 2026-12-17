import json
import sys
from pathlib import Path

import matplotlib.pyplot as plt
import numpy as np
import rasterio
from rasterio.warp import transform

HALF = 20  # 확대 그림의 반쪽 폭(픽셀)


def lat_lon(src, x, y):
    # xy()는 픽셀의 모서리가 아니라 중심 좌표를 준다. 지도에서 확인할 때는 중심이 맞다.
    east, north = src.xy(y, x)
    lon, lat = transform(src.crs, "EPSG:4326", [east], [north])
    return lat[0], lon[0]


def main():
    points = json.loads(Path("check_points.json").read_text(encoding="utf-8"))
    with rasterio.open("data/crop_b5.tif") as src:
        dn = src.read(1)
        places = {name: lat_lon(src, x, y) for name, (x, y) in points.items()}
    # 밝은 지붕 몇 개에 밝기 범위가 끌려가지 않게 양 끝 1%를 뺀다.
    show = dict(cmap="gray", vmin=np.percentile(dn, 1), vmax=np.percentile(dn, 99))

    fig = plt.figure(figsize=(12, 8.2), layout="constrained")
    grid = fig.add_gridspec(3, 2, width_ratios=[3, 1])
    main_ax = fig.add_subplot(grid[:, 0])
    main_ax.imshow(dn, **show)
    main_ax.set(title="Band 5 DN, cropped scene", xlabel="x (column)", ylabel="y (row)")

    for i, (name, (x, y)) in enumerate(points.items(), 1):
        main_ax.plot(x, y, "o", ms=12, mfc="none", mec="red", mew=2)
        main_ax.annotate(str(i), (x, y), xytext=(10, 8), textcoords="offset points",
                         color="yellow", fontsize=15, weight="bold")
        ax = fig.add_subplot(grid[i - 1, 1])
        ax.imshow(dn, **show)
        ax.set(xlim=(x - HALF, x + HALF), ylim=(y + HALF, y - HALF), title=f"{i} {name} (box: 5x5 px)")
        ax.add_patch(plt.Rectangle((x - 2.5, y - 2.5), 5, 5, fill=False, ec="red", lw=1.5))

        box = dn[y - 2:y + 3, x - 2:x + 3]
        lat, lon = places[name]
        print(f"{i} {name}: x {x}, y {y}, {lat:.5f}, {lon:.5f}, DN {dn[y, x]}, 5x5 {box.min()}~{box.max()}")

    fig.savefig("out/preview_points.png", dpi=120)
    if "--no-window" not in sys.argv:
        plt.show()


if __name__ == "__main__":
    main()
