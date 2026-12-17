import json
import warnings
from pathlib import Path

import cv2
import numpy as np
import rasterio
from rasterio.errors import NotGeoreferencedWarning

warnings.filterwarnings("ignore", category=NotGeoreferencedWarning)  # 왜곡 영상에는 일부러 좌표계를 넣지 않는다.

EDGE = 50  # 왜곡하면 가장자리가 잘려 나가므로 비교에서 뺀다.


def distort_matrix(d):
    """원본 (x, y)를 왜곡 (x′, y′)로 보내는 2×3 행렬."""
    c, angle = d["center_px"], np.deg2rad(d["rotation_deg"])
    cos, sin = np.cos(angle), np.sin(angle)
    return np.array([[cos, -sin, c - cos * c + sin * c + d["shift_x_px"]],
                     [sin, cos, c - sin * c - cos * c + d["shift_y_px"]]])


def warp(image, matrix):
    # warpAffine은 입력 → 출력 행렬을 받아 안에서 역행렬을 구한다. WARP_INVERSE_MAP을 쓰면 방향이 뒤집힌다.
    h, w = image.shape
    return cv2.warpAffine(image, matrix, (w, h), flags=cv2.INTER_LINEAR,
                          borderMode=cv2.BORDER_CONSTANT, borderValue=float("nan"))


def apply(matrix, xy):
    return np.asarray(xy, dtype="float64") @ matrix[:, :2].T + matrix[:, 2]


def check_center(matrix, d):
    c = d["center_px"]
    return np.allclose(apply(matrix, (c, c)), (c + d["shift_x_px"], c + d["shift_y_px"]), atol=1e-9)


def check_dots(matrix):
    for x, y in ((500, 500), (100, 100), (900, 120), (130, 880), (870, 860)):
        dot = np.zeros((1000, 1000), dtype="float32")
        dot[y - 2:y + 3, x - 2:x + 3] = 1
        moved = np.nan_to_num(warp(dot, matrix))
        rows, cols = np.nonzero(moved)
        center = np.average(np.column_stack([cols, rows]), axis=0, weights=moved[rows, cols])
        if np.abs(center - apply(matrix, (x, y))).max() > 0.05:
            return False
    return True


def correlation(a, b):
    a, b = (v[EDGE:-EDGE, EDGE:-EDGE].ravel() for v in (a, b))
    ok = np.isfinite(a) & np.isfinite(b)
    return np.corrcoef(a[ok], b[ok])[0, 1]


def main():
    d = json.loads(Path("config.json").read_text(encoding="utf-8"))["distort"]
    with rasterio.open("data/toa_b5.tif") as src:
        ref = src.read(1)
    matrix = distort_matrix(d)
    distorted = warp(ref, matrix)
    before = correlation(ref, distorted)
    after = correlation(ref, warp(distorted, cv2.invertAffineTransform(matrix)))

    # 좌표를 찍기 전이므로 행렬이나 이동량은 출력하지 않는다.
    print("중심 이동:", "통과" if check_center(matrix, d) else "실패")
    print("점 무게중심:", "통과" if check_dots(matrix) else "실패")
    print("되돌린 영상:", "통과" if after >= 0.99 and after > before + 0.1 else "실패",
          f"(상관계수 왜곡 상태 {before:.4f}, 되돌린 뒤 {after:.4f})")

    # 좌표계와 transform은 넣지 않는다. 왜곡한 뒤에는 원본의 좌표 정보가 맞지 않는다.
    with rasterio.open("data/distorted_b5.tif", "w", driver="GTiff", width=1000, height=1000,
                       count=1, dtype="float32", nodata=np.nan) as dst:
        dst.write(distorted, 1)
    Path("data/truth_matrix.json").write_text(json.dumps(matrix.tolist()), encoding="utf-8")


if __name__ == "__main__":
    main()
