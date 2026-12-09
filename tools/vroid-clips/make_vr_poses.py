"""Hand-keyed FULL-BODY pose clips for VRoid dolls (lying, falling, flying, a hit on the legs). Usage:
   python make_vr_poses.py <girlbase motions.json> <motions-vr.json to add to (made by make_vr_clips.py)> [<doll model.glb>]
With the doll's model.glb the heights are scaled to that doll (its hips height / 0.883): needed for any doll that is not
the size of vroid_e (Pinky: hips 1.27 m).
Poses are written as joint turns from the rest pose (radians, the doll's own axes: +X = her left, +Y = up, +Z = the way
she faces; a positive X turn bends forward / nods / points the toes, positive Y turns to her left, positive Z tilts to her
right). Keys are eased (slow in, slow out) and a breathing / drifting layer keeps a held pose alive. No motion capture."""
import sys, json, numpy as np
from scipy.spatial.transform import Rotation as R
base_path, out_path = sys.argv[1:3]
HIP = 0.883                                    # standing hips height of the doll (m); vroid_e
if len(sys.argv) > 3:
    import struct
    _f = open(sys.argv[3], 'rb'); _f.read(12); _n, _ = struct.unpack('<II', _f.read(8)); _g = json.loads(_f.read(_n))
    HIP = float([x for x in _g['nodes'] if x.get('name') == 'Hips'][0]['translation'][1])
SC = HIP / 0.883
BONES = json.load(open(base_path))['bones']; BI = {b: i for i, b in enumerate(BONES)}
out = json.load(open(out_path)); CL = out['clips']
def E(x=0, y=0, z=0): return R.from_euler('XYZ', [x, y, z])
def pose(hips=(0, 0, 0), off=(0, 0, 0), **b):
    """hips = turn of the whole body (x, y, z); off = hips offset from standing (m); b = bone -> (x, y, z)."""
    p = {'Hips': E(*hips), '_off': np.array(off, float) * SC}
    for k, v in b.items(): p[k] = E(*v)
    return p
def lr(name, l, r=None):
    """the same turn on the left and the right bone (x kept, y and z mirrored) unless r is given."""
    r = (l[0], -l[1], -l[2]) if r is None else r
    return {'Left' + name: l, 'Right' + name: r}
def ease(u): return u * u * (3 - 2 * u)
def build(name, frames, loop, keys, live=None, note=''):
    """keys: [(frame, pose)], first at 0. loop: the last key should equal the first. live(f, t) -> {bone: (x,y,z)} added on top."""
    Q = np.zeros((frames, len(BONES), 4)); H = np.zeros((frames, 3))
    for f in range(frames):
        i = max(k for k in range(len(keys)) if keys[k][0] <= f); j = min(i + 1, len(keys) - 1)
        f0, a = keys[i]; f1, c = keys[j]; u = ease((f - f0) / (f1 - f0)) if f1 > f0 else 0.0
        add = live(f, f / 30.0) if live else {}
        for b in BONES:
            ra = a.get(b, R.identity()); rc = c.get(b, R.identity())
            q = ra * R.from_rotvec((ra.inv() * rc).as_rotvec() * u)
            if b in add: q = q * E(*add[b])
            Q[f, BI[b]] = q.as_quat()
        H[f] = a['_off'] + (c['_off'] - a['_off']) * u + (np.array(add.get('_off', (0, 0, 0)), float))
    CL[name] = {'dur': round((frames if loop else frames - 1) / 30.0, 4), 'loop': loop, 'stride': 0,
                'q': [[round(float(v), 4) for v in fr.reshape(-1)] for fr in Q], 'hips': [[round(float(v), 4) for v in h] for h in H],
                'source': 'hand-keyed full-body pose clip for VRoid dolls (make_vr_poses.py) - ' + note}
    print(name, frames, 'frames, loop', loop)
HIP = 0.883                                    # the poses below are written for this hips height; pose() scales them by SC
s = np.sin; tau = 2 * np.pi
def breathe(amp=0.02, extra=None):
    def live(f, t):
        d = {'Chest': (-amp * (0.5 + 0.5 * s(tau * t / 4.0)), 0, 0), 'UpperChest': (-amp * 0.6 * (0.5 + 0.5 * s(tau * t / 4.0 - 0.4)), 0, 0),
             'Head': (0.01 * s(tau * t / 8.0), 0.015 * s(tau * t / 8.0 + 1), 0)}
        if extra: d.update(extra(f, t))
        return d
    return live

# ---- lying on the back: flat, legs a little apart, arms a little out, toes relaxed (loop 8 s)
LB = pose(hips=(-np.pi / 2, 0, 0), off=(0, -HIP + 0.10, 0), **lr('UpperLeg', (-0.05, 0, 0.07)), **lr('Foot', (0.45, 0, 0)), **lr('LowerLeg', (0.05, 0, 0)),
          **lr('UpperArm', (0.10, 0, 0.16)), **lr('LowerArm', (-0.15, 0, 0)), Neck=(0.05, 0, 0), Head=(0.03, 0, 0))
build('vr_lie_back', 240, True, [(0, LB), (239, LB)], breathe(0.03, lambda f, t: {'LeftFoot': (0.03 * s(tau * t / 8), 0, 0), 'RightHand': (0.04 * s(tau * t / 8 + 2), 0, 0)}),
      'lying on the back, breathing')
# ---- lying on the right side: knees drawn up, lower arm forward as a pillow line, upper hand on the floor in front (loop 8 s)
LS = pose(hips=(0, 0, np.pi / 2), off=(0, -HIP + 0.15, 0), Spine=(0.10, 0, 0), Chest=(0.08, 0, 0), Neck=(0.05, 0, 0.10), Head=(0.05, 0, 0.12),
          LeftUpperLeg=(-0.85, 0, -0.05), LeftLowerLeg=(1.15, 0, 0), RightUpperLeg=(-0.45, 0, 0.0), RightLowerLeg=(0.75, 0, 0), **lr('Foot', (0.35, 0, 0)),
          LeftUpperArm=(-0.95, 0, -0.95), LeftLowerArm=(-0.75, 0, 0), RightUpperArm=(-1.35, 0, 0.25), RightLowerArm=(-0.55, 0, 0))
build('vr_lie_side', 240, True, [(0, LS), (239, LS)], breathe(0.025, lambda f, t: {'LeftLowerArm': (0.02 * s(tau * t / 8), 0, 0)}), 'lying on her right side, knees drawn up')
# ---- lying on the chest: propped a little on the forearms, chin up, shins flat, toes pointed (loop 8 s)
# (prone: her front is the floor. The upper arms point DOWN to the floor from the raised shoulders, the forearms lie on it.)
LC = pose(hips=(np.pi / 2, 0, 0), off=(0, -HIP + 0.105, 0), Spine=(-0.26, 0, 0), Chest=(-0.20, 0, 0), UpperChest=(-0.14, 0, 0), Neck=(-0.32, 0, 0), Head=(-0.36, 0, 0),
          **lr('UpperLeg', (-0.06, 0, 0.06)), **lr('LowerLeg', (-0.10, 0, 0)), **lr('Foot', (0.95, 0, 0)),
          **lr('UpperArm', (-1.05, 0, 0.10)), **lr('LowerArm', (-1.50, 0, 0)))
build('vr_lie_chest', 240, True, [(0, LC), (239, LC)],
      breathe(0.02, lambda f, t: {'LeftLowerLeg': (0.25 * max(0.0, s(tau * t / 8)) ** 2, 0, 0), 'RightLowerLeg': (0.25 * max(0.0, s(tau * t / 8 + np.pi)) ** 2, 0, 0)}),
      'lying on the chest, propped on the forearms, one shin lifts lazily')
# ---- falling, panic: upright, leaning back a little, arms flailing over the head, knees together pedalling (loop 0.8 s)
def fp(a, b):   # a = arm phase, b = leg phase (-1..1)
    return pose(hips=(-0.28 + 0.07 * a, 0.08 * b, 0.05 * a), Spine=(-0.08, 0, 0), Chest=(-0.06, 0, 0), Neck=(0.12, 0, 0), Head=(0.10, 0, 0),
                LeftUpperArm=(-2.1 - 0.45 * a, 0, 0.75 + 0.25 * a), RightUpperArm=(-2.1 + 0.45 * a, 0, -0.75 + 0.25 * a), LeftLowerArm=(-0.5 + 0.35 * a, 0, 0), RightLowerArm=(-0.5 - 0.35 * a, 0, 0),
                LeftUpperLeg=(-0.30 - 0.28 * b, 0, 0.05), RightUpperLeg=(-0.30 + 0.28 * b, 0, -0.05), LeftLowerLeg=(0.75 + 0.45 * b, 0, 0), RightLowerLeg=(0.75 - 0.45 * b, 0, 0), **lr('Foot', (0.3, 0, 0)))
build('vr_fall_panic', 24, True, [(0, fp(1, 0)), (6, fp(0, 1)), (12, fp(-1, 0)), (18, fp(0, -1)), (24, fp(1, 0))], None, 'falling in a panic: flailing')
# ---- falling, chill: leaning back a little, legs long, one knee bent, hands behind the head, hands behind the head, slow rock (loop 6 s). Upright on
# The thighs stay low on purpose: with raised thighs a short skirt leaves them bare from the side.
FC = pose(hips=(-0.30, 0, 0), Spine=(-0.04, 0, 0), Neck=(0.05, 0, 0), Head=(0.04, 0, 0),
          **lr('UpperArm', (-0.35, 0, 2.25)), **lr('LowerArm', (-2.2, 0, 0)),
          LeftUpperLeg=(-0.22, 0, -0.06), LeftLowerLeg=(0.30, 0, 0), RightUpperLeg=(-0.42, 0, 0.05), RightLowerLeg=(0.95, 0, 0), **lr('Foot', (0.55, 0, 0)))
build('vr_fall_chill', 180, True, [(0, FC), (179, FC)],
      breathe(0.02, lambda f, t: {'Hips': (0.06 * s(tau * t / 6), 0, 0.05 * s(tau * t / 3)), 'Head': (0.02 * s(tau * t / 6), 0.25 * s(tau * t / 6), 0)}), 'falling relaxed: leaning back, one knee bent, hands behind the head')
# ---- flying: body pitched forward, right arm ahead, left arm back, legs trailing, chin up (loop 4 s)
FL = pose(hips=(1.20, 0, 0), Spine=(-0.10, 0, 0), Chest=(-0.10, 0, 0), UpperChest=(-0.08, 0, 0), Neck=(-0.42, 0, 0), Head=(-0.45, 0, 0),
          RightUpperArm=(-2.75, 0, 0.12), RightLowerArm=(-0.12, 0, 0), LeftUpperArm=(0.35, 0, 0.12), LeftLowerArm=(-0.25, 0, 0),
          LeftUpperLeg=(0.12, 0, 0.03), RightUpperLeg=(-0.12, 0, -0.03), LeftLowerLeg=(0.10, 0, 0), RightLowerLeg=(0.45, 0, 0), **lr('Foot', (0.9, 0, 0)))
build('vr_fly', 120, True, [(0, FL), (119, FL)],
      lambda f, t: {'_off': (0, 0.035 * s(tau * t / 4), 0), 'Hips': (0.04 * s(tau * t / 4 + 1), 0, 0.05 * s(tau * t / 2)), 'LeftLowerLeg': (0.08 * s(tau * t / 2), 0, 0),
                    'RightLowerLeg': (0.08 * s(tau * t / 2 + 2), 0, 0), 'LeftUpperArm': (0.05 * s(tau * t / 2 + 1), 0, 0)}, 'flying forward, one arm ahead')
# ---- hit on the legs (the right shin is struck from the front): the leg is knocked back, she drops onto it, arms fly out, recovers (1.5 s)
ST = pose()
H1 = pose(hips=(0.22, -0.10, 0.06), off=(0.02, -0.10, -0.05), Spine=(0.15, 0, 0), Neck=(-0.15, 0, 0), Head=(-0.10, 0, 0),
          RightUpperLeg=(0.22, 0, 0), RightLowerLeg=(0.50, 0, 0), LeftUpperLeg=(-0.65, 0, 0), LeftLowerLeg=(0.80, 0, 0), LeftFoot=(-0.25, 0, 0),
          LeftUpperArm=(-0.6, 0, 0.75), RightUpperArm=(-0.4, 0, -0.85), **lr('LowerArm', (-0.5, 0, 0)))
H2 = pose(hips=(0.18, -0.05, 0.03), off=(0.01, -0.06, -0.03), Spine=(0.10, 0, 0),
          RightUpperLeg=(0.15, 0, 0), RightLowerLeg=(0.45, 0, 0), LeftUpperLeg=(-0.45, 0, 0), LeftLowerLeg=(0.50, 0, 0), LeftFoot=(-0.1, 0, 0),
          LeftUpperArm=(-0.25, 0, 0.35), RightUpperArm=(-0.2, 0, -0.4), **lr('LowerArm', (-0.3, 0, 0)))
build('vr_hit_legs', 46, False, [(0, ST), (4, H1), (14, H1), (26, H2), (45, ST)], None, 'hit on the right shin: the leg is knocked back, stumble, recover')
# ---- low kick (for the one who hits): chamber the right knee, snap the shin out at shin height, back (0.9 s; the foot lands at frame 9)
G0 = pose(**lr('UpperArm', (-0.5, 0, 0.1)), **lr('LowerArm', (-1.7, 0, 0)))
K1 = pose(hips=(-0.05, 0.30, 0), off=(0.03, -0.03, 0), RightUpperLeg=(-1.0, 0, 0), RightLowerLeg=(1.6, 0, 0), LeftLowerLeg=(0.15, 0, 0), LeftUpperLeg=(-0.08, 0, 0),
          **lr('UpperArm', (-0.6, 0, 0.15)), **lr('LowerArm', (-1.8, 0, 0)))
K2 = pose(hips=(-0.18, 0.35, 0), off=(0.03, -0.03, 0), RightUpperLeg=(-0.62, 0, 0), RightLowerLeg=(0.12, 0, 0), RightFoot=(0.5, 0, 0), LeftLowerLeg=(0.15, 0, 0), LeftUpperLeg=(0.10, 0, 0),
          LeftUpperArm=(-0.7, 0, 0.2), RightUpperArm=(0.3, 0, -0.5), **lr('LowerArm', (-1.4, 0, 0)))
build('vr_low_kick', 28, False, [(0, pose()), (5, K1), (9, K2), (12, K2), (17, K1), (27, pose())], None, 'low kick with the right shin / foot at shin height (the one who hits)')
json.dump(out, open(out_path, 'w'), separators=(',', ':'))
