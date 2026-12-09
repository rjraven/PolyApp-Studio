"""MotionBricks clip library builder for any Polybox humanoid (Pinky, Noa, Mimi).
Set MB_GLB (character model) and MB_UAL (that character's motions-ual.json) before importing.
Key poses come from Quaternius UAL clips (CC0) or edits of them (head turns / arm directions only: never feet);
NVIDIA MotionBricks generates the motion between them (SOMA ONNX). Endpoint-corrected so keys are hit exactly."""
import os, sys, json, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rig, soma
from scipy.spatial.transform import Rotation as R
D = {'clips': {}}  # PolyApp: polyapp_mb.py fills lib.D with every clip of the character

def pf(clip, f, shift=(0, 0, 0)):
    c = D['clips'][clip]; f = int(np.clip(f, 0, len(c['q']) - 1)); q, h = rig.clip_frame(c, f); return dict(q), h + np.array(shift, float) / rig.SCALE * 0 + np.array(shift, float)

def frames(clip, a, b, shift=(0, 0, 0), step=1):
    return [pf(clip, f, shift) for f in range(a, b, step)]

def nfr(clip): return len(D['clips'][clip]['q'])

def bone_dir(q, h, bone):
    W, P = rig.pinky_world(q, h); c = rig.PCHILD[bone]; return (P[c] - P[bone]) / np.linalg.norm(P[c] - P[bone])

def set_dir(fr, bone, world_dir, amount=1.0):
    """swing one bone so it points along world_dir (children keep their local rotations)"""
    q, h = fr; q = dict(q); W, P = rig.pinky_world(q, h); c = rig.PCHILD[bone]
    cur = P[c] - P[bone]; cur /= np.linalg.norm(cur); tgt = np.asarray(world_dir, float); tgt /= np.linalg.norm(tgt)
    sw = rig.swing(cur, tgt); sw = R.from_rotvec(sw.as_rotvec() * amount)
    par = rig.PINKY_PAR[bone]; Wp = W[par]
    q[bone] = Wp.inv() * sw * W[bone]
    return (q, h)

def turn(fr, bone, yaw=0, pitch=0, roll=0):
    """extra local-ish rotation (world axes of the character: yaw around up, pitch around right, roll around forward)"""
    q, h = fr; q = dict(q); W, P = rig.pinky_world(q, h); par = rig.PINKY_PAR[bone]
    d = R.from_euler('yxz', [yaw, pitch, roll]); q[bone] = W[par].inv() * d * W[bone]; return (q, h)

def gen(ctx, tgt, tokens=range(8, 12)):
    res, nt = soma.generate([rig.pinky_to_soma(*x) for x in ctx] + [rig.pinky_to_soma(*x) for x in tgt], len(tgt), tokens=tokens)
    out = [rig.soma_to_pinky(r['rots'], r['hip']) for r in res]
    a0, b0 = ctx[-1], tgt[0]; n = len(out)
    sd = {b: (a0[0][b] * out[0][0][b].inv()) for b in rig.PB}; ed = {b: (b0[0][b] * out[-1][0][b].inv()) for b in rig.PB}
    sh = a0[1] - out[0][1]; eh = b0[1] - out[-1][1]; fixed = []
    for i, (q, h) in enumerate(out):
        w = i / max(1, n - 1); w = w * w * (3 - 2 * w); q2 = {}
        for b in rig.PB: q2[b] = R.from_rotvec(sd[b].as_rotvec() * (1 - w)) * R.from_rotvec(ed[b].as_rotvec() * w) * q[b]
        fixed.append((q2, h + sh * (1 - w) + eh * w))
    return fixed, nt

def hold(fr, n): return [fr] * n

def chain(start, keys, tokens=range(8, 12)):
    """start: list of >= 4 frames. keys: list of (list-of-frames) segments; MotionBricks makes each transition into the segment's
    first 1-4 frames, then the segment plays as given. Returns the whole frame list."""
    seq = list(start)
    for seg in keys:
        tgt = seg[:min(4, len(seg))]
        g, nt = gen(seq[-4:], tgt, tokens)
        seq += g[1:] + seg[1:]
    return seq

def smooth_hips_xz(seq):
    """loop clips: hips end where they start (x/z), spread linearly"""
    h0, h1 = seq[0][1], seq[-1][1]; n = len(seq); out = []
    for i, (q, h) in enumerate(seq):
        d = (h1 - h0) * (i / max(1, n - 1)); out.append((q, h - np.array([d[0], 0, d[2]])))
    return out

def to_clip(seq, src, loop=False):
    h0 = rig.PINKY_HIP0; Q = []; H = []
    for q, h in seq:
        row = []
        for b in rig.PB:
            v = q[b].as_quat()
            row.extend(np.round(v, 5).tolist())
        Q.append(row); H.append(np.round(h - h0, 4).tolist())
    H = np.array(H); H[:, 0] -= H[0, 0]; H[:, 2] -= H[0, 2]
    return {'dur': round((len(seq) - 1) / 30, 4), 'loop': loop, 'q': Q, 'hips': H.tolist(), 'place': None, 'source': src}

SRC = 'NVIDIA MotionBricks (generated on CPU, NVIDIA Open Model Agreement) between Quaternius UAL key poses (CC0)'

# ---------------- SANITIZER (added after pose_check on the first library) ----------------
# Twist limits around each bone's own axis (deg, vs the identity rest = bind). Excess twist is handed to the child bone
# (child keeps its exact world rotation, so feet stay planted and hands keep their direction); a bone without a listed
# child just drops it. Twist is unwrapped over time first so a 179 -> -179 flip is not a jump.
TW_LIM = {'LeftUpperArm': 80, 'RightUpperArm': 80, 'LeftLowerArm': 45, 'RightLowerArm': 45, 'LeftHand': 40, 'RightHand': 40,
          'LeftLowerLeg': 12, 'RightLowerLeg': 12}
TW_PASS = {'LeftLowerArm': 'LeftHand', 'RightLowerArm': 'RightHand', 'LeftLowerLeg': 'LeftFoot', 'RightLowerLeg': 'RightFoot'}
def _axis(b):
    v = rig.PINKY_T[rig.PCHILD[b]]; return v / np.linalg.norm(v)
def _twist(q, a):
    x = q.as_quat(); p = np.dot(x[:3], a); return 2 * np.arctan2(p, x[3])
def _soft(x, lim):  # smooth clamp (no hard corner)
    k = .8 * lim
    if abs(x) <= k: return x
    s = np.sign(x); e = abs(x) - k; m = lim - k; return s * (k + m * np.tanh(e / m))
def untwist(seq):
    seq = [(dict(q), h) for q, h in seq]
    for b in ['LeftUpperArm', 'RightUpperArm', 'LeftLowerLeg', 'RightLowerLeg', 'LeftLowerArm', 'RightLowerArm', 'LeftHand', 'RightHand']:
        a = _axis(b); lim = np.radians(TW_LIM[b])
        tw = np.unwrap([_twist(q[b], a) for q, h in seq])
        tw -= 2 * np.pi * np.round(np.median(tw) / (2 * np.pi))
        for (q, h), t in zip(seq, tw):
            d = _soft(t, lim) - t
            if abs(d) < 1e-6: continue
            fix = R.from_rotvec(a * d); old = q[b]; q[b] = old * fix          # remove twist in the bone's local axis
            c = TW_PASS.get(b)
            if c: q[c] = fix.inv() * q[c]                                       # child world unchanged
    return seq
def floor_fix(seq, smooth=6):
    """lift hips so no foot/toe goes below its rest height (rest = standing on the floor); never lowers"""
    q0, h0 = pf('ual_idle', 0); W0, P0 = rig.pinky_world(q0, h0)   # reference = UAL idle standing on the floor
    lift = []
    for q, h in seq:
        W, P = rig.pinky_world(q, h)
        need = max(P0[j][1] - P[j][1] for j in ('LeftFoot', 'RightFoot', 'LeftToes', 'RightToes'))
        lift.append(max(0., need))
    lift = np.array(lift)
    if lift.max() < 1e-4: return seq, 0.
    k = np.ones(2 * smooth + 1); lp = np.convolve(np.pad(lift, smooth, mode='edge'), k / k.sum(), 'valid')
    # running max over the smoothing window so the smoothed curve still covers every peak
    lm = np.array([lift[max(0, i - smooth):i + smooth + 1].max() for i in range(len(lift))])
    lp = np.convolve(np.pad(lm, smooth, mode='edge'), k / k.sum(), 'valid'); lp = np.maximum(lp, lift)
    return [(q, h + np.array([0, lp[i], 0])) for i, (q, h) in enumerate(seq)], float(lift.max())
def sanitize(seq):
    seq = untwist(seq); seq, lf = floor_fix(seq); return seq, lf
