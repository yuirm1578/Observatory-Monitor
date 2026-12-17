import json
from pathlib import Path

import rasterio
from rasterio.windows import Window

DATA = Path("data")


def find_band(band):
    # Windows는 대소문자를 구분하지 않아 *_B4.TIF로 찾으면 결과 파일 crop_b4.tif까지 걸린다.
    files = list(DATA.glob(f"LC*_L1TP_*_B{band}.TIF"))
    if len(files) != 1:
        raise SystemExit(f"B{band} 파일이 1개여야 하는데 {len(files)}개입니다.")
    return files[0]


def crop_window(src, cfg):
    n = cfg["crop_size_px"]
    cx, cy = cfg["crop_center_utm"]
    t = src.transform
    # 중심 좌표가 화소 경계에 맞지 않는다. 보간하면 DN이 바뀌므로 시작 위치를 가장 가까운 화소로 맞춘다.
    col = round((cx - n / 2 * t.a - t.c) / t.a)
    row = round((cy - n / 2 * t.e - t.f) / t.e)
    # rasterio는 창이 영상 밖으로 나가도 오류 없이 잘린 크기로 읽으므로 먼저 막는다.
    if col < 0 or row < 0 or col + n > src.width or row + n > src.height:
        raise SystemExit("자를 영역이 영상 밖으로 나갑니다.")
    return Window(col, row, n, n)


def crop(src, window, out_path):
    dn = src.read(1, window=window)
    with rasterio.open(out_path, "w", driver="GTiff", width=window.width, height=window.height,
                       count=1, dtype="uint16", crs=src.crs,
                       transform=src.window_transform(window)) as dst:
        dst.write(dn, 1)
    return dn


def main():
    cfg = json.loads(Path("config.json").read_text(encoding="utf-8"))
    assert cfg["crop_align"] == "round_top_left_to_nearest_pixel"
    with rasterio.open(find_band(4)) as b4, rasterio.open(find_band(5)) as b5:
        # 두 밴드의 격자가 다르면 같은 x, y가 다른 땅을 가리키게 된다.
        if b4.crs.to_string() != cfg["crs"] or b4.crs != b5.crs:
            raise SystemExit("좌표계가 다릅니다.")
        if b4.shape != b5.shape or b4.transform != b5.transform:
            raise SystemExit("두 밴드의 크기나 위치가 다릅니다.")

        window = crop_window(b4, cfg)
        print(f"시작 위치: 열 {window.col_off}, 행 {window.row_off}")
        for band, src in ((4, b4), (5, b5)):
            dn = crop(src, window, DATA / f"crop_b{band}.tif")
            print(f"B{band}: {dn.shape}, {dn.dtype}, 최소 {dn.min()}, 최대 {dn.max()}, "
                  f"DN 0 {(dn == 0).sum()}개, 65535 {(dn == 65535).sum()}개")
            if (dn == 0).any():
                raise SystemExit("DN 0인 픽셀이 있습니다.")


if __name__ == "__main__":
    main()
