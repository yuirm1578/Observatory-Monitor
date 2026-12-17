import sys
import cv2
import matplotlib
import numpy as np
import rasterio
from rasterio.io import MemoryFile
from rasterio.transform import from_origin

print("Python    ", sys.version.split()[0])
print("numpy     ", np.__version__)
print("opencv    ", cv2.__version__)
print("rasterio  ", rasterio.__version__)
print("matplotlib", matplotlib.__version__, "/", matplotlib.get_backend())

# GeoTIFF 쓰기와 읽기, 좌표계 확인
a = np.arange(100, dtype="uint16").reshape(10, 10)
with MemoryFile() as m:
    with m.open(driver="GTiff", width=10, height=10, count=1, dtype="uint16",
                crs="EPSG:32652", transform=from_origin(358316, 4029475, 30, 30)) as d:
        d.write(a, 1)
    with m.open() as d:
        assert (d.read(1) == a).all() and d.crs.to_epsg() == 32652

# 영상 이동 확인: x로 +2
M = np.float32([[1, 0, 2], [0, 1, 0]])
w = cv2.warpAffine(a.astype("float32"), M, (10, 10))
assert w[0, 2] == a[0, 0]
# 좌표 찍기에 필요한 창 표시 확인
import matplotlib.pyplot as plt
plt.imshow(w)
plt.title("close this window")
plt.show()
print("OK")
