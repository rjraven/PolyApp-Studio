"""Makes PolyApp's planet textures (equirectangular, lon 0 at the centre, north up) into Assets/StreamingAssets/Worlds:
  earth_day.jpg  RGB day colours (land biomes + ocean)
  earth_aux.png  R = clouds, G = city lights, B = ocean mask (1 = water)
  moon_albedo.jpg, moon_normal.png (tangent space: R east, G north, B up)
Run: python3 make_planets.py [W]   (default W = 2048). Pure numpy/scipy/matplotlib, no downloads."""
import os, sys, math
import numpy as np
from scipy import ndimage
from matplotlib.path import Path
from PIL import Image
sys.path.insert(0, os.path.dirname(__file__))
from continents import LAND, WATER, ICE, DESERTS, FORESTS, CITIES

W = int(sys.argv[1]) if len(sys.argv) > 1 else 2048
H = W // 2
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "StreamingAssets", "Worlds")
os.makedirs(OUT, exist_ok=True)

lon = (np.arange(W) + .5) / W * 360 - 180
lat = 90 - (np.arange(H) + .5) / H * 180
LON, LAT = np.meshgrid(lon, lat)
rl, rb = np.radians(LON), np.radians(LAT)
X, Y, Z = np.cos(rb) * np.sin(rl), np.sin(rb), np.cos(rb) * np.cos(rl)

rng = np.random.default_rng(7)
PERM = rng.permutation(256)
PERM = np.concatenate([PERM, PERM])
VAL = rng.random(256)

def vnoise(x, y, z):
    xi, yi, zi = np.floor(x).astype(np.int64), np.floor(y).astype(np.int64), np.floor(z).astype(np.int64)
    xf, yf, zf = x - xi, y - yi, z - zi
    u, v, w = xf * xf * (3 - 2 * xf), yf * yf * (3 - 2 * yf), zf * zf * (3 - 2 * zf)
    xi &= 255; yi &= 255; zi &= 255
    def h(a, b, c): return VAL[PERM[PERM[PERM[(xi + a) & 255] + ((yi + b) & 255)] + ((zi + c) & 255)]]
    x00 = h(0,0,0) * (1-u) + h(1,0,0) * u; x10 = h(0,1,0) * (1-u) + h(1,1,0) * u
    x01 = h(0,0,1) * (1-u) + h(1,0,1) * u; x11 = h(0,1,1) * (1-u) + h(1,1,1) * u
    return ((x00 * (1-v) + x10 * v) * (1-w) + (x01 * (1-v) + x11 * v) * w) * 2 - 1

def fbm(x, y, z, f, oct, gain=.5, off=0.0):
    s = np.zeros_like(x); a = 1.0; n = 0.0
    for o in range(oct):
        s += a * vnoise(x * f + off + o * 17.1, y * f + off * .7 + o * 3.3, z * f - off + o * 9.7); n += a; a *= gain; f *= 2.03
    return s / n

def poly_mask(polys):
    m = np.zeros((H, W), bool)
    pts = np.stack([LON.ravel(), LAT.ravel()], 1)
    for p in polys:
        arr = np.array(p, float)
        bb = (LON >= arr[:,0].min() - .5) & (LON <= arr[:,0].max() + .5) & (LAT >= arr[:,1].min() - .5) & (LAT <= arr[:,1].max() + .5)
        idx = np.nonzero(bb.ravel())[0]
        if len(idx) == 0: continue
        inside = Path(arr).contains_points(pts[idx])
        m.ravel()[idx[inside]] = True
    return m

def blobs(lst):
    r = np.zeros((H, W))
    for (cx, cy, rx, ry, s) in lst:
        dx = (LON - cx + 180) % 360 - 180
        r = np.maximum(r, s * np.exp(-((dx / rx) ** 2 + ((LAT - cy) / ry) ** 2)))
    return r

def save_rgb(a, name, q=92):
    Image.fromarray(np.clip(a * 255 + .5, 0, 255).astype(np.uint8)).save(os.path.join(OUT, name), quality=q)

def srgb(c): return np.array(c, float) / 255.0

# ---------------------------------------------------------------- Earth
print("earth: masks"); sys.stdout.flush()
land0 = poly_mask(LAND.values()).astype(float)
land0[poly_mask(WATER.values())] = 0
ice0 = poly_mask([LAND[k] for k in ICE]).astype(float)
px = 360.0 / W
soft = ndimage.gaussian_filter(land0, sigma=W / 2048 * 3.0, mode="wrap")
detail = fbm(X, Y, Z, 9.0, 6) * .30 + fbm(X, Y, Z, 40.0, 3) * .10
lv = soft + detail * (.55 + .45 * (1 - np.abs(soft - .5) * 2))
land = np.clip((lv - .5) / 0.012 + .5, 0, 1)  # ~1 px antialiased coast
dist_sea = ndimage.gaussian_filter(land, sigma=W / 2048 * 10, mode="wrap")  # near-coast factor (shallow water, coastal cities)

print("earth: colours"); sys.stdout.flush()
n1 = fbm(X, Y, Z, 6.0, 5, off=3.1); n2 = fbm(X, Y, Z, 22.0, 4, off=8.2)
ridge = 1 - np.abs(fbm(X, Y, Z, 11.0, 5, off=5.5)); ridge = ridge ** 6
alat = np.abs(LAT)
desert = np.clip(blobs(DESERTS) * (1.1 + n1 * .8) - .25, 0, 1)
forest = np.clip(blobs(FORESTS) * (1.0 + n1 * .6) - .1, 0, 1)
boreal = np.clip((alat - 50) / 10, 0, 1) * np.clip((70 - alat) / 6, 0, 1)
tundra = np.clip((alat - 62) / 8, 0, 1)
snow = np.clip((alat - 68 + n1 * 6) / 5, 0, 1)
c_temp = srgb((86, 104, 52)) * (1 + n2[..., None] * .25)
c_sav = srgb((142, 132, 82))
c_des = srgb((214, 178, 126)) * (1 + n2[..., None] * .12)
c_red = srgb((190, 120, 72))
c_for = srgb((34, 66, 30))
c_bor = srgb((44, 62, 42))
c_tun = srgb((112, 104, 84))
c_ice = srgb((238, 243, 248))
dry = np.clip(.5 + n1 * 1.4, 0, 1)
col = c_temp * (1 - dry[..., None] * .55) + c_sav * dry[..., None] * .55
col = col * (1 - forest[..., None]) + c_for * forest[..., None]
col = col * (1 - boreal[..., None]) + c_bor * boreal[..., None]
cdes = c_des * (1 - np.clip(n2, 0, 1)[..., None] * .8) + c_red * np.clip(n2, 0, 1)[..., None] * .8
col = col * (1 - desert[..., None]) + cdes * desert[..., None]
col = col * (1 - tundra[..., None]) + c_tun * tundra[..., None]
col = col * (1 - ridge[..., None] * .35) + srgb((120, 110, 98)) * ridge[..., None] * .35  # mountain ridges
col = col * (1 - snow[..., None]) + c_ice * snow[..., None]
ice = np.maximum(ice0 * land, snow * land * 0)
col = col * (1 - ice0[..., None]) + c_ice * (1 - np.abs(n2[..., None]) * .08) * ice0[..., None]
deep = srgb((8, 22, 58)); mid = srgb((14, 44, 92)); shallow = srgb((28, 98, 128))
shelf = np.clip(dist_sea * 2.2 - .1, 0, 1) ** 1.5
oc = deep * (1 - shelf[..., None]) + shallow * shelf[..., None]
oc = oc * (1 - .25 * np.clip(fbm(X, Y, Z, 4, 3, off=11) , 0, 1)[..., None]) + mid * .0
day = col * land[..., None] + oc * (1 - land[..., None])
save_rgb(day, "earth_day.jpg")

print("earth: clouds + lights"); sys.stdout.flush()
# clouds: domain-warped fbm with latitude bands (ITCZ, mid-latitude storm tracks), thin over deserts
wx = fbm(X, Y, Z, 3.0, 4, off=21.0); wy = fbm(X, Y, Z, 3.0, 4, off=33.0)
cl = fbm(X + wx * .35, Y + wy * .35, Z - wx * .25, 5.0, 7, gain=.55, off=44.0)
band = .10 * np.exp(-((LAT - 6) / 7) ** 2) + .16 * np.exp(-((alat - 52) / 12) ** 2) - .08 * np.exp(-((alat - 25) / 8) ** 2)
cov = cl + band - desert * land * .18
clouds = np.clip((cov - .02) / .30, 0, 1) ** 1.3
streak = np.clip(fbm(X * 3, Y * 12, Z * 3, 6.0, 4, off=55) * 2.2, 0, 1) * np.clip((alat - 35) / 10, 0, 1) * .35
clouds = np.clip(clouds + streak * (cov > -.05), 0, 1)
pop = blobs(CITIES) * (1 - ice0) * (1 - desert * .85)
pop = np.maximum(pop, np.clip(dist_sea * 1.6 - .4, 0, 1) * .35 * (1 - ice0) * (1 - desert))
spark = np.clip(fbm(X, Y, Z, 160.0, 2, off=66) * 3.2 + .1, 0, 1) * np.clip(fbm(X, Y, Z, 45.0, 3, off=77) * 2.5 + .5, 0, 1)
lights = np.clip(pop * spark * 1.7 * land - .04, 0, 1)
aux = np.stack([clouds, lights, 1 - land], -1)
Image.fromarray(np.clip(aux * 255 + .5, 0, 255).astype(np.uint8)).save(os.path.join(OUT, "earth_aux.png"))

# ---------------------------------------------------------------- Moon
print("moon"); sys.stdout.flush()
MARIA = [(-16,33,15,11),(17,28,8,8),(31,8.5,10,7),(59,17,6,5),(51,-8,7,8),(-17,-21,10,8),(-57,20,26,22),(-39,-24,5,5),(0,56,30,5),
 (35,-15,5,5),(-30,-5,12,8),(5,0,6,4)]
mar = np.zeros((H, W))
for (cx, cy, rx, ry) in MARIA:
    dx = (LON - cx + 180) % 360 - 180
    mar = np.maximum(mar, np.exp(-((dx / rx) ** 2 + ((LAT - cy) / ry) ** 2) ** 1.5))
mar = np.clip(mar * (1 + fbm(X, Y, Z, 8, 4, off=88) * .9) - .15, 0, 1)
hgt = fbm(X, Y, Z, 4, 6, off=99) * .015 - mar * .01
alb = .62 + fbm(X, Y, Z, 30, 4, off=111) * .07 - mar * .30 + fbm(X, Y, Z, 6, 3, off=5) * .04
ray = np.zeros((H, W))
crng = np.random.default_rng(11)
N = 2600 if W >= 2048 else 1600
rad = np.clip(.004 / crng.random(N) ** .55, .003, .16)  # angular radius (radians), power law
crs = list(zip(crng.uniform(-180, 180, N), np.degrees(np.arcsin(crng.uniform(-1, 1, N))), rad))
crs += [(-11, -43, .07), (-20, 10, .06), (-38, 8, .035), (47, -34, .05)]  # Tycho, Copernicus, Kepler, Langrenus-ish
for (clon, clat, r) in crs:
    lat0 = clat; rdeg = math.degrees(r) * 1.6
    y0, y1 = max(0, int((90 - lat0 - rdeg) / 180 * H)), min(H, int((90 - lat0 + rdeg) / 180 * H) + 2)
    if y1 <= y0: continue
    cosl = max(.05, math.cos(math.radians(min(85, abs(lat0) + rdeg))))
    dl = rdeg / cosl
    if dl >= 180: xs = np.arange(W)
    else:
        x0, x1 = int((clon - dl + 180) / 360 * W), int((clon + dl + 180) / 360 * W) + 2
        xs = np.arange(x0, x1) % W
    cx, cy, cz = math.cos(math.radians(clat)) * math.sin(math.radians(clon)), math.sin(math.radians(clat)), math.cos(math.radians(clat)) * math.cos(math.radians(clon))
    sx, sy, sz = X[y0:y1][:, xs], Y[y0:y1][:, xs], Z[y0:y1][:, xs]
    d = np.arccos(np.clip(sx * cx + sy * cy + sz * cz, -1, 1)) / r
    bowl = np.where(d < 1, (d * d - 1) * .55, 0)
    rim = np.exp(-((d - 1) / .22) ** 2) * .22
    eject = np.where(d > 1, np.exp(-(d - 1) * 2.2) * .08, 0)
    peak = np.where(r > .03, np.exp(-(d / .18) ** 2) * .18, 0)
    dh = (bowl + rim + eject + peak) * r * .9
    sub = hgt[y0:y1][:, xs]; hgt[y0:y1, xs] = sub + dh
    fresh = 1.0 if r > .03 and crng.random() < .25 else crng.random() * .5
    da = np.where(d < 1.15, .05 * fresh, 0) + np.exp(-((d - 1) / .3) ** 2) * .06 * fresh
    alb[y0:y1, xs] = alb[y0:y1][:, xs] + da
    if (clon, clat, r) in crs[-4:]:
        # bright ray systems for the young craters
        ang = np.arctan2(sy - cy, sx * math.cos(math.radians(clon)) - sz * math.sin(math.radians(clon)) + 1e-9)
        rays = np.clip(np.sin(ang * 23 + 1.3) * np.sin(ang * 11) , 0, 1) ** 3
        ray[y0:y1, xs] = np.maximum(ray[y0:y1][:, xs], rays * np.exp(-np.maximum(d - 1, 0) * .5) * (d > .9) * .35)
alb = np.clip(alb + ray, 0, 1)
moon_rgb = np.stack([alb * 1.0, alb * .985, alb * .955], -1)
save_rgb(moon_rgb, "moon_albedo.jpg")
# normal from height (tangent: east = +x, north = +y)
dlon = 2 * math.pi / W; dlat = math.pi / H
gx = (np.roll(hgt, -1, 1) - np.roll(hgt, 1, 1)) / (2 * dlon * np.maximum(np.cos(rb), .05))
gy = (np.roll(hgt, 1, 0) - np.roll(hgt, -1, 0)) / (2 * dlat)
gy[0, :] = gy[1, :]; gy[-1, :] = gy[-2, :]
k = 6.0
nx, ny, nz = -gx * k, -gy * k, np.ones_like(gx)
L = np.sqrt(nx * nx + ny * ny + nz * nz)
nrm = np.stack([nx / L * .5 + .5, ny / L * .5 + .5, nz / L * .5 + .5], -1)
Image.fromarray(np.clip(nrm * 255 + .5, 0, 255).astype(np.uint8)).save(os.path.join(OUT, "moon_normal.png"))
print("done", W, H)
