"""Frame-by-frame KEYED SHOT clips for VRoid dolls (PolyApp clip format): one clip made for one moment of one scene.
   python make_shot_clips.py <doll model.glb> <girlbase motions.json> <out motions-shots.json>

Why: library clips + additive offsets ("play wave at 4.0") is directing, not animating (owner 2026-11-24, after an
Anna Anon reference). Here every beat of the shot is keyed by hand on the doll's own skeleton at 30 fps, the way an
animator blocks a shot: anticipation -> extreme -> overshoot -> settle, parts arriving a frame or two apart
(hips -> chest -> neck -> head, shoulder -> elbow -> wrist), spacing chosen per move (snap / ease / slow-in), and
moving holds (breath + anger tremble) so a held pose never freezes.
The app still adds hair / skirt physics, the face (mood, blush), the look target (head yaw), hand shapes, the camera.
Conventions (same as make_vr_clips.py): glTF space, +X = her left, +Y up, +Z = the way she faces.
eul(x, y, z): x = bend forward (+), y = turn to her LEFT (+), z = tilt to her RIGHT (+).
Arm targets are written for vroid_e (hips 0.883 m) and scaled to the doll (SC). Reach: shoulder joint at
(-0.080, 1.2025, -0.011), arm 0.370 m in those units - a wrist further than ~0.36 m from it is out of reach (IK miss)."""
import sys, json, struct
import numpy as np
from scipy.spatial.transform import Rotation as R
from scipy.optimize import least_squares

glb, base_path, out_path = sys.argv[1:4]
f = open(glb, 'rb'); f.read(12); n, _ = struct.unpack('<II', f.read(8)); G = json.loads(f.read(n))
base = json.load(open(base_path))
BONES = base['bones']; BI = {b: i for i, b in enumerate(BONES)}
node = {nd.get('name'): i for i, nd in enumerate(G['nodes'])}
pidx = {}
for i, nd in enumerate(G['nodes']):
    for c in nd.get('children', []): pidx[c] = i
par, off = {}, {}
for b in BONES:
    i = node[b]; p = G['nodes'][pidx[i]]['name'] if i in pidx else None
    par[b] = p if p in BI else None
    off[b] = np.array(G['nodes'][i].get('translation', [0, 0, 0]), float)
idle = base['clips']['idle']
IQ = np.array(idle['q'], float).reshape(len(idle['q']), len(BONES), 4)
IH = np.array(idle['hips'], float); NI = len(IQ)
REF = IQ[0].copy()
SC = float(off['Hips'][1]) / 0.883

def chain(b):
    c = []
    while b: c.append(b); b = par[b]
    return c[::-1]
def fk(q, b):
    Rw = R.identity(); p = np.zeros(3)
    for x in chain(b):
        p = p + Rw.apply(off[x]); Rw = Rw * R.from_quat(q[BI[x]])
    return Rw, p

def solve_arm(S, wrist, elbow, fingers, palm):
    up, lo, ha = S + 'UpperArm', S + 'LowerArm', S + 'Hand'
    Rp, pp = fk(REF, S + 'Shoulder'); ps = pp + Rp.apply(off[up])
    wrist = np.array(wrist, float) * SC; elbow = np.array(elbow, float) * SC
    def pos(x):
        Ru = Rp * R.from_rotvec(x[:3]); pe = ps + Ru.apply(off[lo])
        Rl = Ru * R.from_rotvec(x[3:]); pw = pe + Rl.apply(off[ha]); return Ru, Rl, pe, pw
    def cost(x):
        _, _, pe, pw = pos(x); return np.concatenate([(pw - wrist) * 30, (pe - elbow) * 4, x * 0.02])
    best = None
    for seed in range(8):
        r = least_squares(cost, np.random.RandomState(seed).uniform(-1.2, 1.2, 6))
        if best is None or r.cost < best.cost: best = r
    Ru, Rl, pe, pw = pos(best.x)
    sx = 1 if S == 'Left' else -1
    f0 = off[ha] / np.linalg.norm(off[ha]); p0 = np.array([-sx, 0, 0.0]); p0 = p0 - f0 * p0.dot(f0); p0 /= np.linalg.norm(p0)
    fw = np.array(fingers, float); fw /= np.linalg.norm(fw); pw_ = np.array(palm, float); pw_ = pw_ - fw * pw_.dot(fw); pw_ /= np.linalg.norm(pw_)
    A = np.stack([f0, p0, np.cross(f0, p0)], 1); B = np.stack([fw, pw_, np.cross(fw, pw_)], 1)
    qh = (Rl.inv() * R.from_matrix(B @ A.T)).as_quat()
    print(f'  ik {S:5s} wrist {wrist / SC} miss {np.linalg.norm(pw - wrist) * 100:.1f} cm')
    return {up: (Rp.inv() * Ru).as_quat(), lo: (Ru.inv() * Rl).as_quat(), ha: qh}

def both(wrist, elbow, fingers, palm, dy=0.0):
    p = solve_arm('Right', wrist, elbow, fingers, palm)
    m = lambda v: [-v[0], v[1], v[2]]
    lw = m(wrist); lw[1] += dy
    p.update(solve_arm('Left', lw, m(elbow), m(fingers), m(palm))); return p

def eul(x=0, y=0, z=0): return R.from_euler('XYZ', [x, y, z]).as_quat()
I4 = np.array([0, 0, 0, 1.0])

# ---- spacing: how the in-betweens are spread between two keys (u 0..1 -> 0..1, may pass 1 = overshoot) ----
def sp_ease(u): return u * u * (3 - 2 * u)                       # slow out, slow in
def sp_snap(u): return 1 - (1 - u) ** 3                           # fast out, cushioned in
def sp_slowin(u): return 1 - (1 - u) ** 2
def sp_accel(u): return u ** 2                                     # into an impact
def sp_over(amount):                                               # fast out, past the pose, back
    return lambda u: 1 - (1 - u) ** 3 + amount * np.sin(np.pi * u) * u
SPACING = {'ease': sp_ease, 'snap': sp_snap, 'slowin': sp_slowin, 'accel': sp_accel}

class Track:
    """A channel with keys (frame, value, spacing INTO this key). Values: quaternion (rotation) or 3-vector (hips)."""
    def __init__(self, first): self.keys = [(0, first, 'ease')]
    def key(self, fr, v, spacing='ease'): self.keys.append((fr, v, spacing)); self.keys.sort(key=lambda k: k[0]); return self
    def at(self, fr):
        ks = self.keys
        if fr <= ks[0][0]: return ks[0][1], ks[0][1], 0.0
        for i in range(1, len(ks)):
            if fr <= ks[i][0]:
                f0, a, _ = ks[i - 1]; f1, c, s = ks[i]
                u = (fr - f0) / max(1e-6, f1 - f0)
                fn = s if callable(s) else SPACING[s]
                return a, c, fn(u)
        return ks[-1][1], ks[-1][1], 0.0

def slerp_u(a, c, u):
    ra, rc = R.from_quat(a), R.from_quat(c)
    return (ra * R.from_rotvec((ra.inv() * rc).as_rotvec() * u)).as_quat()

CL = {}
def build(name, frames, arm_tr, add_tr, hip_tr, live=None, idle_from=0, note=''):
    Q = np.zeros((frames, len(BONES), 4)); H = np.zeros((frames, 3))
    for fr in range(frames):
        q = IQ[(idle_from + fr) % NI].copy(); H[fr] = IH[(idle_from + fr) % NI]
        lv = live(fr, fr / 30.0) if live else {}
        for b, tr in arm_tr.items():
            a, c, u = tr.at(fr); q[BI[b]] = slerp_u(a, c, u)
        for b, tr in add_tr.items():
            a, c, u = tr.at(fr); add = R.from_quat(slerp_u(a, c, u))
            if b in lv: add = add * R.from_euler('XYZ', lv[b])
            q[BI[b]] = (add * R.from_quat(q[BI[b]])).as_quat()
        for b, e in lv.items():
            if b not in add_tr and b in BI: q[BI[b]] = (R.from_euler('XYZ', e) * R.from_quat(q[BI[b]])).as_quat()
        a, c, u = hip_tr.at(fr); H[fr] += (a + (c - a) * u) * SC
        Q[fr] = q
    CL[name] = {'dur': round((frames - 1) / 30.0, 4), 'loop': False, 'stride': 0,
                'q': [[round(float(v), 4) for v in x.reshape(-1)] for x in Q], 'hips': [[round(float(v), 4) for v in h] for h in H],
                'source': 'frame-by-frame keyed shot clip (make_shot_clips.py, 2026-11-24) - ' + note}
    print(f'{name}: {frames} frames ({(frames - 1) / 30:.2f} s)')

ARM = [s + p for s in ('Left', 'Right') for p in ('UpperArm', 'LowerArm', 'Hand')]
def arm_keys(tracks, fr, pose, spacing='ease', lag=(0, 1, 2)):
    """successive breaking of joints: forearm lag[1] frames after the upper arm, hand lag[2] frames after."""
    for b in ARM:
        if b not in pose: continue
        l = lag[0] if 'UpperArm' in b else lag[1] if 'LowerArm' in b else lag[2]
        tracks[b].key(fr + l, pose[b], spacing)

# =====================================================================================================================
# SHOT 1: V19 beat 7, Alicia "I was NOT! ...Idiot."  Clip frame 0 = script 20.70 s. The director's own 0.3 s turn
# (facing 45 -> 90) runs at 20.85-21.15 = frames 4.5-13.5; this clip adds everything an animator would key on top:
#   f0-4    anticipation: she curls in (chest forward, shoulders up, knees give, fists rise a little = wind-up)
#   f4-9    the whip: chest LEADS the hips toward him, head comes last (look target), arms drag behind
#   f9-12   "I was": she uncurls UP and AT him - chest up/forward, chin thrust, shoulders down and back, fists shot down
#   f12     stomp accent: the body drops 1.6 cm (no foot moves), fists pressed down
#   f17-21  "NOT!": second, bigger accent - head jab forward, shoulders punch up then down, hips dip
#   f21-40  moving hold: heavy breathing (2 Hz chest), anger tremble in shoulders / fists (under 1 deg)
#   f40-44  "...": breath in, head dips (anticipation of the toss)
#   f44-50  "Idiot.": head TOSS up and away, chest turns away from him, one shoulder up (a "hmph")
#   f50-66  held toss with a slow drift; f66-80 everything eases back toward neutral for her turn at 23.4 s
# =====================================================================================================================
print('poses')
SIDE = both([-0.215, 0.855, 0.02], [-0.225, 1.05, -0.045], [-0.03, -1, 0.1], [1, 0, 0])
WIND = both([-0.185, 0.93, 0.07], [-0.23, 1.06, -0.03], [0.1, -1, 0.25], [1, 0, 0.2])            # fists up a little, elbows bent
FISTS = both([-0.195, 0.872, -0.095], [-0.140, 1.035, -0.055], [-0.05, -1, -0.25], [1, 0, 0])      # arms straight, fists pressed down and BACK (behind the hip line)
PRESS = both([-0.200, 0.885, -0.125], [-0.142, 1.040, -0.070], [-0.05, -1, -0.35], [1, 0, 0])      # further back on NOT
RELAX = both([-0.212, 0.868, -0.02], [-0.20, 1.045, -0.05], [-0.06, -1, 0.0], [1, 0, 0])          # fists still, arms softer

arm = {b: Track(SIDE[b]) for b in ARM}
arm_keys(arm, 4, WIND, 'ease')
arm_keys(arm, 10, FISTS, sp_over(0.15), lag=(0, 1, 2))
arm_keys(arm, 18, PRESS, 'accel', lag=(0, 0, 1))
arm_keys(arm, 22, FISTS, 'ease')
arm_keys(arm, 46, RELAX, 'ease')
arm_keys(arm, 74, SIDE, 'ease', lag=(0, 2, 4))

T = lambda: Track(I4)
add = {k: T() for k in ('Hips', 'Spine', 'Chest', 'UpperChest', 'Neck', 'Head', 'LeftShoulder', 'RightShoulder')}
# anticipation (curl in)
add['Spine'].key(4, eul(0.04, 0, 0), 'ease')
add['Chest'].key(4, eul(0.06, 0, 0), 'ease')
add['Head'].key(4, eul(0.10, 0, 0), 'ease')
add['LeftShoulder'].key(4, eul(0, 0, -0.10), 'ease'); add['RightShoulder'].key(4, eul(0, 0, 0.10), 'ease')
# whip: chest leads toward him (she turns to her RIGHT = -y), hips follow (the director turns the body)
add['Hips'].key(5, eul(0, -0.05, 0), 'snap').key(9, eul(0, 0.03, 0), 'ease').key(14, eul(0, 0, 0), 'ease')
add['Spine'].key(7, eul(0.0, -0.08, 0), 'snap').key(11, eul(-0.03, 0.04, 0), 'snap')
add['Chest'].key(7, eul(-0.02, -0.12, 0), 'snap').key(12, eul(-0.06, 0.05, 0), sp_over(0.2))
add['UpperChest'].key(8, eul(0, -0.06, 0), 'snap').key(13, eul(-0.04, 0.03, 0), 'snap')
# "I was": uncurl UP at him. chest -x = lift (lean back from the curl), then forward lean-in on top
add['Spine'].key(14, eul(0.07, 0, 0), 'ease')
add['Chest'].key(15, eul(0.10, 0, 0), 'ease')          # leaning IN at him
add['UpperChest'].key(15, eul(-0.01, 0, 0), 'ease')    # chest stays proud
add['Neck'].key(11, eul(0.10, 0, 0), 'snap')            # neck forward ...
add['Head'].key(9, eul(0.02, 0, 0), 'snap').key(12, eul(-0.10, 0, 0), sp_over(0.25))   # ... chin up = thrust
add['LeftShoulder'].key(10, eul(0, 0.05, 0.09), 'snap'); add['RightShoulder'].key(10, eul(0, -0.05, -0.09), 'snap')  # down + back
# "NOT!": second accent, bigger
add['Head'].key(17, eul(-0.14, 0, 0), 'ease').key(19, eul(0.04, 0, 0), 'accel').key(23, eul(-0.08, 0, 0), sp_over(0.2))
add['Neck'].key(17, eul(0.06, 0, 0), 'ease').key(19, eul(0.16, 0, 0), 'accel').key(24, eul(0.10, 0, 0), 'ease')
add['Chest'].key(17, eul(0.07, 0, 0), 'ease').key(19, eul(0.15, 0, 0), 'accel').key(24, eul(0.10, 0, 0), 'ease')
add['LeftShoulder'].key(17, eul(0, 0.03, -0.10), 'snap').key(19, eul(0, 0.06, 0.13), 'accel').key(24, eul(0, 0.05, 0.09), 'ease')
add['RightShoulder'].key(17, eul(0, -0.03, 0.10), 'snap').key(19, eul(0, -0.06, -0.13), 'accel').key(24, eul(0, -0.05, -0.09), 'ease')
# hold until "...": keys copy the last pose
for b, v in (('Head', eul(-0.08, 0, 0)), ('Neck', eul(0.10, 0, 0)), ('Chest', eul(0.10, 0, 0)), ('Spine', eul(0.07, 0, 0)),
             ('UpperChest', eul(-0.01, 0, 0)), ('LeftShoulder', eul(0, 0.05, 0.09)), ('RightShoulder', eul(0, -0.05, -0.09))):
    add[b].key(40, v, 'ease')
# "...": breath in, head dips
add['Head'].key(44, eul(0.04, 0, 0.02), 'ease'); add['Neck'].key(44, eul(0.06, 0, 0), 'ease')
add['UpperChest'].key(44, eul(-0.06, 0, 0), 'ease')
add['LeftShoulder'].key(44, eul(0, 0.02, -0.06), 'ease'); add['RightShoulder'].key(44, eul(0, -0.02, 0.06), 'ease')
# "Idiot.": TOSS. head up + tilted, chest turns away from him (to her LEFT = +y), her right shoulder pops up ("hmph")
add['Head'].key(49, eul(-0.24, 0.14, -0.20), sp_over(0.22))
add['Neck'].key(48, eul(-0.02, 0.08, -0.04), 'snap')
add['Chest'].key(47, eul(0.0, 0.15, 0.03), 'snap'); add['UpperChest'].key(48, eul(-0.04, 0.05, 0), 'snap')
add['Spine'].key(46, eul(0.0, 0.05, 0), 'snap')
add['RightShoulder'].key(48, eul(0, -0.02, 0.12), sp_over(0.2)).key(56, eul(0, -0.02, 0.04), 'ease')
add['LeftShoulder'].key(48, eul(0, 0.03, 0.04), 'snap')
# held toss, slow drift (never frozen)
add['Head'].key(64, eul(-0.20, 0.16, -0.16), 'ease'); add['Chest'].key(64, eul(0.01, 0.15, 0.03), 'ease')
# back toward neutral for the turn at 23.4 s (= f81)
for b in add: add[b].key(80, I4, 'ease')

hips = Track(np.zeros(3))
hips.key(4, np.array([0, -0.012, -0.004]), 'ease')       # knees give (anticipation)
hips.key(9, np.array([0, 0.006, 0.006]), 'snap')         # up through the whip
hips.key(12, np.array([0, -0.016, 0.004]), 'accel')      # stomp: the drop lands
hips.key(16, np.array([0, -0.006, 0.004]), 'snap')
hips.key(19, np.array([0, -0.014, 0.008]), 'accel')      # NOT!
hips.key(25, np.array([0, -0.006, 0.006]), 'ease')
hips.key(44, np.array([0, -0.002, 0.004]), 'ease')       # breath in (rises)
hips.key(48, np.array([0, -0.008, 0.0]), 'snap')         # toss settles
hips.key(80, np.zeros(3), 'ease')

# soft knees for the whole shot: the girlbase idle on this doll locks the knees 11 deg the WRONG way (pose check; the same
# happens in vr_idle_demure). Thigh forward, shin back, foot back = the knee bends ~14 deg, the sole stays flat.
for b, v in (('LeftUpperLeg', eul(-0.12, 0, 0)), ('RightUpperLeg', eul(-0.12, 0, 0)), ('LeftLowerLeg', eul(0.25, 0, 0)),
             ('RightLowerLeg', eul(0.25, 0, 0)), ('LeftFoot', eul(-0.13, 0, 0)), ('RightFoot', eul(-0.13, 0, 0))):
    add[b] = Track(v)
hips.keys = [(k[0], k[1] + np.array([0, -0.006, 0]), k[2]) for k in hips.keys]   # what the bent knees cost

s, tau = np.sin, 2 * np.pi
def live(fr, t):
    """moving holds: heavy breath while angry (2 Hz, fading out), a fine anger tremble in the shoulders (7 Hz, under 1 deg)."""
    angry = np.clip((fr - 12) / 6, 0, 1) * np.clip((46 - fr) / 6, 0, 1)
    br = 0.022 * angry * s(tau * 2.0 * t) + 0.008 * (1 - angry) * s(tau * 0.5 * t)
    tr = 0.012 * angry * s(tau * 7.0 * t) * s(tau * 1.3 * t + 0.5)
    return {'UpperChest': (-br, 0, 0), 'Chest': (-0.4 * br, 0, 0), 'LeftShoulder': (0, 0, tr), 'RightShoulder': (0, 0, tr * 0.8),
            'Head': (0.3 * br, 0.004 * s(tau * 0.7 * t), 0)}

build('shot_v19_alicia_not', 81, arm, add, hips, live, note='V19 beat 7, Alicia "I was NOT! ...Idiot." (starts at script 20.70 s)')

json.dump({'fps': 30, 'bones': BONES, 'clips': CL,
           'notes': 'Frame-by-frame keyed SHOT clips (one clip = one moment of one scene), made by make_shot_clips.py from this doll\'s own skeleton and the girlbase idle. Not motion capture, not a library clip.'},
          open(out_path, 'w'), separators=(',', ':'))
print('wrote', out_path)
