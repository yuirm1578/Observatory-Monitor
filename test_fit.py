"""07_fit.py 시험. 합성 좌표와 임의의 행렬만 쓰고 실제 points.csv와 정답 행렬은 읽지 않는다."""
from importlib import import_module

import cv2
import numpy as np

from points_io import COORDS

distort, fit = import_module("05_distort"), import_module("07_fit")
TRUTH = np.array([[1.01, 0.03, -20.0], [-0.02, 0.98, 11.0]])  # 실제 왜곡과 무관한 값
C = 499.5


def make_rows(noise=0.0):
    rng = np.random.default_rng(1)
    ref = rng.uniform(50, 950, (30, 2))
    dist = distort.apply(TRUTH, ref)
    values = np.stack([ref, ref, dist, dist], axis=1) + rng.normal(0, noise, (30, 4, 2))
    return [dict(zip(COORDS, map(repr, map(float, v.ravel())))) for v in values]


def test_exact_points():
    matrix, checks, _, table, _ = fit.compute(make_rows(), TRUTH, 42, C)
    assert checks.sum() == 10 and all(checks[i:i + 3].sum() == 1 for i in range(0, 30, 3))
    assert table[1][2] < 1e-6 and table[2][2] < 1e-6 and table[3][2] < 1e-6, table
    assert table[0][2] > 1
    assert np.allclose(matrix, cv2.invertAffineTransform(TRUTH), atol=1e-8)


def test_checks_not_used():
    rows = make_rows()
    before, checks, *_ = fit.compute(rows, TRUTH, 42, C)
    for i in np.flatnonzero(checks):
        rows[i]["dist_x1"] = repr(float(rows[i]["dist_x1"]) + 500)
    after, _, _, table, _ = fit.compute(rows, TRUTH, 42, C)
    assert np.array_equal(before, after) and table[1][2] > 100


def test_pick_error():
    errors = [fit.compute(make_rows(noise), TRUTH, 42, C)[4] for noise in (0.5, 0.7)]
    assert abs(errors[0] - 0.5) < 0.1 and abs(errors[1] - 0.7) < 0.14, errors


def test_restored_image():
    image = cv2.GaussianBlur(np.random.default_rng(2).random((1000, 1000), dtype="float32"), (0, 0), 3)
    matrix = fit.compute(make_rows(), TRUTH, 42, C)[0]
    restored = distort.warp(distort.warp(image, TRUTH), matrix)
    assert distort.correlation(image, restored) > 0.99  # 방향이 반대면 크게 떨어진다.


if __name__ == "__main__":
    for test in (test_exact_points, test_checks_not_used, test_pick_error, test_restored_image):
        test()
        print("통과", test.__name__)
