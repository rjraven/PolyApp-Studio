"""make_angles.py - multi-angle check copies of a PolyApp film (any film, any series).

Writes one copy of the film per angle with the SAME timeline (bodies, holds, props, lines) and only the cameras replaced by
debug cameras aimed at each hand-on-prop moment. The copies are NOT the film: never judge their framing or exposure, only
contact (hand on prop, prop in mouth, fingers on a rim, feet on a floor). A top camera may sit inside a head: ignore it.

usage:
  python make_angles.py <film.json> <moments.json> <out_folder> [angles]
    angles: comma list from front,right,left,top,back (default front,right,left,top)

moments.json (film times, one entry per moment you need to see from every side):
  [
    {"t0": 0.0,  "t1": 2.1,  "what": "hook: tub on her flat hand", "target": [-2.40, 1.50, -1.52], "facing": [0, 1], "dist": 0.42},
    {"t0": 50.7, "t1": 52.3, "what": "she eats",                   "target": [-2.53, 1.53, -1.62], "facing": [0, 1], "dist": 0.40}
  ]
  target = the world point to look at (the prop / the hand), facing = the holder's facing direction on the floor [x, z]
  (the way their chest points), dist = metres from the target. Windows may not overlap; between them the copy keeps the
  last debug camera.

Open a copy:  polyapp_app_call /open?path=<project-relative path, URL-encoded>. ALWAYS re-open the film afterwards and check
/status shows the expected "voiced" count.
"""
import json, math, os, sys

ANGLES = {
    # direction from the target to the camera, in the holder's frame: (sideways, up, along facing)
    "front": (0.0, 0.15, 1.0),
    "back": (0.0, 0.45, -1.0),
    "right": (1.0, 0.20, 0.0),
    "left": (-1.0, 0.20, 0.0),
    "top": (0.08, 1.0, 0.12),
}


def main():
    film, moments, out = sys.argv[1], sys.argv[2], sys.argv[3]
    angles = sys.argv[4].split(",") if len(sys.argv) > 4 else ["front", "right", "left", "top"]
    src = json.load(open(film, encoding="utf-8"))
    M = json.load(open(moments, encoding="utf-8"))
    os.makedirs(out, exist_ok=True)
    base = [e for e in src["timeline"] if e.get("do") != "camera"]
    for a in angles:
        sx, up, fw = ANGLES[a]
        T = list(base)
        for m in M:
            fx, fz = m.get("facing", [0, 1]); n = math.hypot(fx, fz) or 1.0; fx, fz = fx / n, fz / n
            rx, rz = fz, -fx                                   # the holder's right on the floor (Unity: +x right of +z)
            d = [sx * rx + fw * fx, up, sx * rz + fw * fz]
            k = math.sqrt(sum(v * v for v in d)); d = [v / k for v in d]
            tg = m["target"]; dist = m.get("dist", 0.42)
            pos = [round(tg[i] + d[i] * dist, 3) for i in range(3)]
            T.append({"t": m["t0"], "do": "camera", "free": True, "exact": True, "pos": pos, "look": tg,
                      "fov": m.get("fov", 40), "drift": False})
        T.sort(key=lambda e: e["t"])
        copy = dict(src); copy["timeline"] = T; copy["title"] = "_angles " + a + " (check copy, not the film)"
        copy.pop("captions", None)
        path = os.path.join(out, "_ang_" + a + ".json")
        json.dump(copy, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
        print(a, len(T), "->", path)


if __name__ == "__main__":
    main()
