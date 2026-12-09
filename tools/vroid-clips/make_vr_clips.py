"""Hand-keyed, pose-to-pose clips for VRoid dolls (PolyApp clip format). Usage:
   python make_vr_clips.py <doll model.glb> <girlbase motions.json> <out motions-vr.json>
Every clip = the doll's own idle (breathing keeps living) + keyed poses on arms / spine / head that are HELD and
SNAPPED between (2-3 frames), not smoothly interpolated. Arm poses come from IK on THIS doll's skeleton (wrist target +
elbow hint, metres, glTF space: +X = her left, +Y up, +Z = the way she faces)."""
import sys, json, struct
import numpy as np
from scipy.spatial.transform import Rotation as R, Slerp
from scipy.optimize import least_squares

glb, base_path, out_path = sys.argv[1:4]
f = open(glb, 'rb'); f.read(12); n, _ = struct.unpack('<II', f.read(8)); G = json.loads(f.read(n))
base = json.load(open(base_path))
BONES = base['bones']; BI = {b: i for i, b in enumerate(BONES)}
par, off = {}, {}
node = {nd.get('name'): i for i, nd in enumerate(G['nodes'])}
pidx = {}
for i, nd in enumerate(G['nodes']):
    for c in nd.get('children', []): pidx[c] = i
for b in BONES:
    i = node[b]; p = G['nodes'][pidx[i]]['name']
    par[b] = p if p in BI else None
    off[b] = np.array(G['nodes'][i].get('translation', [0, 0, 0]), float)

idle = base['clips']['idle']
IQ = np.array(idle['q'], float).reshape(len(idle['q']), len(BONES), 4)      # frames x bones x (x,y,z,w)
IH = np.array(idle['hips'], float)
NI = len(IQ)

def chain(b):
    c = []
    while b: c.append(b); b = par[b]
    return c[::-1]

def fk(q, b):
    """world rotation + position of bone b for a pose q (bones x 4)."""
    Rw = R.identity(); p = np.zeros(3)
    for x in chain(b):
        p = p + Rw.apply(off[x]); Rw = Rw * R.from_quat(q[BI[x]])
    return Rw, p

def mirror_q(q): return np.array([q[0], -q[1], -q[2], q[3]])

REF = IQ[0].copy()
# every hand / elbow target below is written for vroid_e (hips 0.883 m): scaled to THIS doll's size
SC = float(np.array(G['nodes'][node['Hips']].get('translation', [0, 0.883, 0]))[1]) / 0.883
def solve_arm(side, wrist, elbow, fingers, palm):
    """IK for one arm on the reference idle pose. Returns (upper q, lower q, hand q) local."""
    S = side; up, lo, ha = S + 'UpperArm', S + 'LowerArm', S + 'Hand'
    Rp, pp = fk(REF, S + 'Shoulder'); ps = pp + Rp.apply(off[up])
    wrist = np.array(wrist, float) * SC; elbow = np.array(elbow, float) * SC
    def pos(x):
        Ru = Rp * R.from_rotvec(x[:3]); pe = ps + Ru.apply(off[lo])
        Rl = Ru * R.from_rotvec(x[3:]); pw = pe + Rl.apply(off[ha])
        return Ru, Rl, pe, pw
    def cost(x):
        _, _, pe, pw = pos(x)
        return np.concatenate([(pw - wrist) * 30, (pe - elbow) * 4, x * 0.02])
    best = None
    for seed in range(8):
        x0 = np.random.RandomState(seed).uniform(-1.2, 1.2, 6)
        r = least_squares(cost, x0)
        if best is None or r.cost < best.cost: best = r
    Ru, Rl, pe, pw = pos(best.x)
    miss = np.linalg.norm(pw - wrist)
    # hand: rest finger direction / palm normal -> wanted world directions
    sx = 1 if S == 'Left' else -1
    f0 = off[ha] / np.linalg.norm(off[ha]); p0 = np.array([-sx, 0, 0.0]); p0 = p0 - f0 * p0.dot(f0); p0 /= np.linalg.norm(p0)
    fw = np.array(fingers, float); fw /= np.linalg.norm(fw); pw_ = np.array(palm, float); pw_ = pw_ - fw * pw_.dot(fw); pw_ /= np.linalg.norm(pw_)
    A = np.stack([f0, p0, np.cross(f0, p0)], 1); B = np.stack([fw, pw_, np.cross(fw, pw_)], 1)
    Rh_world = R.from_matrix(B @ A.T)
    qh = (Rl.inv() * Rh_world).as_quat()
    return (Rp.inv() * Ru).as_quat(), (Ru.inv() * Rl).as_quat(), qh, miss

def arm_pose(side, wrist, elbow, fingers, palm):
    qu, ql, qh, miss = solve_arm(side, wrist, elbow, fingers, palm)
    ax = off[side + 'Hand'] / np.linalg.norm(off[side + 'Hand']); tw = np.degrees(2 * np.arctan2(abs(np.dot(qh[:3], ax)), abs(qh[3])))
    print(f'  ik {side:5s} wrist {wrist} miss {miss * 100:.1f} cm, wrist twist {tw:.0f} deg')
    return {side + 'UpperArm': qu, side + 'LowerArm': ql, side + 'Hand': qh}

def both(wrist, elbow, fingers, palm, dy=0.0):
    """Right arm as given (x < 0 = her right) + the mirrored left arm (dy = left wrist higher / lower)."""
    p = arm_pose('Right', wrist, elbow, fingers, palm)
    m = lambda v: [-v[0], v[1], v[2]]
    lw = m(wrist); lw[1] += dy
    p.update(arm_pose('Left', lw, m(elbow), m(fingers), m(palm)))
    return p

def eul(x=0, y=0, z=0): return R.from_euler('XYZ', [x, y, z]).as_quat()   # x fwd(+)/back, y turn to her left(+), z tilt to her right(+)

class Track:
    """keys: (frame, value). Held until the next key; the change INTO a key takes `snap` frames and overshoots a little."""
    def __init__(self): self.keys = []
    def key(self, f, v, snap=3, over=0.12): self.keys.append((int(f), v, snap, over)); return self
    def at(self, f, ident):
        cur = ident
        for i, (kf, v, snap, over) in enumerate(self.keys):
            if f < kf - snap: break
            if f >= kf: cur = v; continue
            u = (f - (kf - snap) + 1) / (snap + 1.0)
            u = 1 - (1 - u) ** 3 + over * np.sin(np.pi * u) * u          # fast out, a touch past the pose, settle
            prev = self.keys[i - 1][1] if i > 0 else ident
            return prev, v, u
        return cur, cur, 0.0

def blend_q(a, b, u):
    if u <= 0: return a
    ra, rb = R.from_quat(a), R.from_quat(b)
    return (ra * R.from_rotvec((ra.inv() * rb).as_rotvec() * u)).as_quat()     # u may pass 1 (overshoot)

def build(name, frames, loop, arm_tracks, add_tracks, hip_track=None, idle_from=0):
    """arm_tracks: bone -> Track of absolute local quats (None value = back to the idle's own arm).
       add_tracks: bone -> Track of extra rotations on top of the idle (spine, chest, neck, head, shoulders)."""
    Q = np.zeros((frames, len(BONES), 4)); H = np.zeros((frames, 3))
    for f in range(frames):
        q = IQ[(idle_from + f) % NI].copy(); H[f] = IH[(idle_from + f) % NI]
        for b, tr in arm_tracks.items():
            own = q[BI[b]].copy()
            a, c, u = tr.at(f, None)
            held = c is not None
            a = own if a is None else a; c = own if c is None else c
            q[BI[b]] = blend_q(a, c, u)
            if held and 'UpperArm' in b:      # moving hold: under 1 degree, slow, different per side (never a frozen arm)
                ph = 0.0 if 'Left' in b else 1.9; tt = f / 30.0
                dr = R.from_rotvec([0.012 * np.sin(1.7 * tt + ph), 0.0, 0.010 * np.sin(1.1 * tt + ph * 1.7)])
                q[BI[b]] = (R.from_quat(q[BI[b]]) * dr).as_quat()
        for b, tr in add_tracks.items():
            a, c, u = tr.at(f, np.array([0, 0, 0, 1.0]))
            q[BI[b]] = (R.from_quat(blend_q(a, c, u)) * R.from_quat(q[BI[b]])).as_quat()
        if hip_track:
            a, c, u = hip_track.at(f, np.zeros(3)); H[f] += (a + (c - a) * min(u, 1.15)) * SC
        Q[f] = q
    CL[name] = {'dur': round((frames if loop else frames - 1) / 30.0, 4), 'loop': loop,
                'q': [[round(float(v), 4) for v in fr.reshape(-1)] for fr in Q], 'hips': [[round(float(v), 4) for v in h] for h in H],
                'source': 'hand-keyed pose-to-pose clip for VRoid dolls (make_vr_clips.py, 2026-11-20)'}
    print(f'{name}: {frames} frames, loop {loop}')

def arms(track_map, f, pose, snap=3, over=0.12):
    for b in ARM: track_map.setdefault(b, Track())
    # the parts of an arm do not arrive on the same frame: forearm 1 frame after the upper arm, hand 2 frames after
    # ("successive breaking of joints": a pose where everything stops together reads as stiff)
    for b in ARM:
        lag = 0 if 'UpperArm' in b else 1 if 'LowerArm' in b else 2
        if pose is None: track_map[b].key(f + lag, None, snap, 0.0)
        elif b in pose: track_map[b].key(f + lag, pose[b], snap, over)

ARM = [s + p for s in ('Left', 'Right') for p in ('UpperArm', 'LowerArm', 'Hand')]
CL = {}

# ---------------- poses (her right = -X) ----------------
print('wave poses')
EL = [-0.215, 1.12, 0.035]
W_up = arm_pose('Right', [-0.265, 1.31, 0.12], EL, [-0.15, 1, 0.05], [0, 0, 1])
W_in = arm_pose('Right', [-0.195, 1.325, 0.12], EL, [0.22, 1, 0.05], [0, 0, 1])
W_out = arm_pose('Right', [-0.335, 1.285, 0.12], EL, [-0.5, 1, 0.05], [0, 0, 1])
W_ant = arm_pose('Right', [-0.20, 0.86, 0.03], [-0.21, 1.05, -0.07], [-0.2, -1, 0.1], [1, 0, 0])
print('chest poses')
CH = both([-0.06, 1.15, 0.205], [-0.21, 1.03, 0.03], [0.75, 0.55, -0.1], [0, 0, -1], dy=-0.03)   # lower and further out than the first version: the body guard lifted those hands to the mouth
print('side poses (arms resting at the sides: every clip STARTS and ENDS here, never in the idle clip\'s own A-pose)')
SIDE = both([-0.215, 0.855, 0.02], [-0.225, 1.05, -0.045], [-0.03, -1, 0.1], [1, 0, 0])
SIDE_R = {k: v for k, v in SIDE.items() if k.startswith('Right')}; SIDE_L = {k: v for k, v in SIDE.items() if k.startswith('Left')}
print('demure poses')
DM = both([-0.03, 0.93, 0.16], [-0.215, 1.07, -0.02], [0.55, -0.8, 0.12], [0.7, 0, -1], dy=0.012)   # palms half toward each other: wrist twist under 45 deg

# ---------------- vr_wave: dip, snap up, four small waves from the elbow, settle, down ----------------
A, D = {}, {}
arms(A, 0, SIDE, snap=0, over=0)
arms(A, 4, W_ant, snap=4, over=0)
arms(A, 9, W_up, snap=3, over=0.18)
f = 16
for i in range(4):
    arms(A, f, W_in, snap=2, over=0.1); arms(A, f + 6, W_out, snap=2, over=0.1); f += 12
arms(A, f, W_up, snap=2, over=0.05)
arms(A, f + 16, SIDE_R, snap=7, over=0)
end = f + 22
D['Head'] = Track().key(4, eul(0.05, 0, 0), 4, 0).key(9, eul(-0.04, -0.05, 0.16), 3).key(end - 6, eul(), 6, 0)
D['Chest'] = Track().key(4, eul(0.03, 0, 0), 4, 0).key(9, eul(-0.03, -0.04, 0.06), 3).key(end - 6, eul(), 6, 0)
D['RightShoulder'] = Track().key(9, eul(0, 0, 0.14), 3).key(end - 6, eul(), 6, 0)
hip = Track().key(4, np.array([0, -0.012, 0]), 4, 0).key(9, np.array([0.0, 0.008, 0]), 3).key(14, np.zeros(3), 4, 0)
build('vr_wave', end + 1, False, A, D, hip)

# ---------------- vr_surprise: both hands snap to the chest, body jolts back and up, held, eases out ----------------
A, D = {}, {}
arms(A, 0, SIDE, snap=0, over=0)
arms(A, 4, CH, snap=3, over=0.2)
arms(A, 40, SIDE, snap=7, over=0)   # down EARLY and held: the app's blend back to the idle then starts from arms already at the sides
D['Spine'] = Track().key(4, eul(-0.10, 0, 0), 3, 0.25).key(16, eul(-0.05, 0, 0), 6, 0).key(52, eul(), 8, 0)
D['Chest'] = Track().key(4, eul(-0.08, 0, 0), 3, 0.25).key(16, eul(-0.04, 0, 0), 6, 0).key(52, eul(), 8, 0)
D['Head'] = Track().key(4, eul(-0.10, 0, 0), 3, 0.3).key(16, eul(0.03, 0, 0.05), 6, 0).key(52, eul(), 8, 0)
D['LeftShoulder'] = Track().key(4, eul(0, 0, -0.2), 3, 0.2).key(16, eul(0, 0, -0.1), 6, 0).key(52, eul(), 8, 0)
D['RightShoulder'] = Track().key(4, eul(0, 0, 0.2), 3, 0.2).key(16, eul(0, 0, 0.1), 6, 0).key(52, eul(), 8, 0)
hip = Track().key(4, np.array([0, 0.03, -0.02]), 3, 0.3).key(10, np.array([0, 0, -0.01]), 5, 0).key(52, np.zeros(3), 8, 0)
build('vr_surprise', 62, False, A, D, hip)

# ---------------- vr_idle_demure: the idle with both hands held together in front (loop) ----------------
A = {}
arms(A, 0, DM, snap=0, over=0)
build('vr_idle_demure', NI, True, A, {})

json.dump({'fps': 30, 'bones': BONES, 'clips': CL,
           'notes': 'Hand-keyed pose-to-pose clips for VRoid dolls. Made by tools/vroid-clips/make_vr_clips.py from this doll\'s own skeleton and idle. Not motion capture.'},
          open(out_path, 'w'), separators=(',', ':'))
print('wrote', out_path)
