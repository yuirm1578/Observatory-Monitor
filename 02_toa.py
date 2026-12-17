from pathlib import Path

import numpy as np
import rasterio

DATA = Path("data")


def read_mtl():
    files = list(DATA.glob("*_MTL.txt"))
    if len(files) != 1:
        raise SystemExit(f"MTL 파일이 1개여야 하는데 {len(files)}개입니다.")
    values = {}
    for line in files[0].read_text(encoding="utf-8").splitlines():
        if " = " in line:
            key, value = line.strip().split(" = ", 1)
            values[key] = value.strip('"')
    return values


def coefficients(mtl, band):
    # 이름이 비슷한 RADIANCE 항목이 섞이지 않게 전체 이름으로만 읽는다.
    return float(mtl[f"REFLECTANCE_MULT_BAND_{band}"]), float(mtl[f"REFLECTANCE_ADD_BAND_{band}"])


def to_toa(dn, mult, add, sun_elevation_deg):
    """보정 전 값(ρ′)과 태양 고도로 보정한 TOA 반사율(ρ)을 함께 돌려준다."""
    # uint16인 채로 계산하면 정수 범위를 넘거나 소수가 잘릴 수 있어 먼저 실수로 바꾼다.
    dn = dn.astype("float32")
    dn[dn == 0] = np.nan  # DN 0은 관측값이 아니라 빈 픽셀 표시다.
    rho_prime = mult * dn + add
    # sin 값이 float64라서 나눗셈 결과도 float64가 된다. 저장 형식에 맞게 되돌린다.
    rho = rho_prime / np.sin(np.deg2rad(sun_elevation_deg))
    return rho_prime.astype("float32"), rho.astype("float32")


def self_check():
    # 답을 아는 예시로 먼저 확인해야 실제 영상에서 틀렸을 때 식과 입력 중 어디가 문제인지 나눌 수 있다.
    _, rho = to_toa(np.array([10000, 0], dtype="uint16"), 0.00002, -0.1, 45.0)
    assert abs(rho[0] - 0.141421) < 1e-6 and np.isnan(rho[1]), rho
    print(f"예시 검산 통과: DN 10000, 45도 -> {rho[0]:.6f}")


def main():
    self_check()
    mtl = read_mtl()
    sun = float(mtl["SUN_ELEVATION"])
    print(f"태양 고도 {sun}도, 1/sin = {1 / np.sin(np.deg2rad(sun)):.4f}")
    for band in (4, 5):
        mult, add = coefficients(mtl, band)
        with rasterio.open(DATA / f"crop_b{band}.tif") as src:
            _, rho = to_toa(src.read(1), mult, add, sun)
            profile = {**src.profile, "dtype": "float32", "nodata": np.nan}
        with rasterio.open(DATA / f"toa_b{band}.tif", "w", **profile) as dst:
            dst.write(rho, 1)
        # 범위를 벗어난 값은 자르지 않는다. 자르면 이상이 있어도 보이지 않는다.
        print(f"B{band}: M {mult}, A {add}, {rho.dtype}, NaN {np.isnan(rho).sum()}개, "
              f"0 미만 {(rho < 0).sum()}개, 1 초과 {(rho > 1).sum()}개, "
              f"최소 {np.nanmin(rho):.6f}, 최대 {np.nanmax(rho):.6f}")


if __name__ == "__main__":
    main()
