import json, struct, os, numpy as np
from scipy.spatial.transform import Rotation as R
from soma import J, P, PAR, generate, heading
# ---------- SOMA skeleton offsets (measured from the model's own output, parent-local) ----------
def soma_offsets_from(res):
    allo = []
    for r in res:
        p = np.zeros((30,3)); p[0] = r['root5'][:3]; p[1:] = r['jp']
        rm = r['rots_model']
        allo.append([rm[P[i]].inv().apply(p[i]-p[P[i]]) if i > 0 else np.zeros(3) for i in range(30)])
    return np.array(allo).mean(0)
def soma_fk(rots, hip, OFF):
    pos = np.zeros((30,3)); pos[0] = hip
    for i in range(1,30): pos[i] = pos[P[i]] + rots[P[i]].apply(OFF[i])
    return pos
# ---------- Pinky (Polybox humanoid) ----------
PB = ['Hips','Spine','Chest','UpperChest','Neck','Head','LeftShoulder','LeftUpperArm','LeftLowerArm','LeftHand','LeftUpperLeg','LeftLowerLeg','LeftFoot','LeftToes','RightShoulder','RightUpperArm','RightLowerArm','RightHand','RightUpperLeg','RightLowerLeg','RightFoot','RightToes']
def load_pinky(path):
    b = open(path,'rb').read(); L = struct.unpack('<I', b[12:16])[0]; j = json.loads(b[20:20+L]); N = j['nodes']
    par = {c:i for i,n in enumerate(N) for c in n.get('children',[])}; byn = {n.get('name'):i for i,n in enumerate(N)}
    names = PB + ['LeftMiddleProximal','RightMiddleProximal']
    T = {n: np.array(N[byn[n]].get('translation',[0,0,0]), float) for n in names}
    pp = {n: N[par[byn[n]]].get('name') for n in names}
    return T, pp
PINKY_T, PINKY_PAR = load_pinky(os.environ['MB_GLB'])  # any Polybox humanoid (identity rest, A-pose): Pinky, Noa, Mimi
PORDER = PB + ['LeftMiddleProximal','RightMiddleProximal']
def pinky_world(q_local, hip):
    """q_local: dict bone->Rotation local (rest identity). returns world rot dict, pos dict (glb model units)"""
    W, Pz = {}, {}
    for b in PORDER:
        p = PINKY_PAR[b]; ql = q_local.get(b, R.identity())
        if b == 'Hips': W[b] = ql; Pz[b] = hip
        else: W[b] = W[p] * ql; Pz[b] = Pz[p] + W[p].apply(PINKY_T[b])
    return W, Pz
MAP = {'Hips':'Hips','Spine':'Spine1','Chest':'Spine2','UpperChest':'Chest','Neck':'Neck1','Head':'Head'}
for s in ('Left','Right'):
    MAP.update({s+'Shoulder':s+'Shoulder', s+'UpperArm':s+'Arm', s+'LowerArm':s+'ForeArm', s+'Hand':s+'Hand', s+'UpperLeg':s+'Leg', s+'LowerLeg':s+'Shin', s+'Foot':s+'Foot', s+'Toes':s+'ToeBase'})
PCHILD = {'Spine':'Chest','Chest':'UpperChest','UpperChest':'Neck','Neck':'Head'}
SCHILD = {'Spine1':'Spine2','Spine2':'Chest','Chest':'Neck1','Neck1':'Neck2','Neck2':'Head'}
for s in ('Left','Right'):
    PCHILD.update({s+'Shoulder':s+'UpperArm', s+'UpperArm':s+'LowerArm', s+'LowerArm':s+'Hand', s+'Hand':s+'MiddleProximal', s+'UpperLeg':s+'LowerLeg', s+'LowerLeg':s+'Foot'})
    SCHILD.update({s+'Shoulder':s+'Arm', s+'Arm':s+'ForeArm', s+'ForeArm':s+'Hand', s+'Hand':s+'HandMiddleEnd', s+'Leg':s+'Shin', s+'Shin':s+'Foot'})
def tdir(name):
    if 'Left' in name and any(k in name for k in ('Shoulder','Arm','Hand')): return np.array([1.,0,0])
    if 'Right' in name and any(k in name for k in ('Shoulder','Arm','Hand')): return np.array([-1.,0,0])
    if any(k in name for k in ('Leg','Shin','LowerLeg','UpperLeg')): return np.array([0,-1.,0])
    return np.array([0,1.,0])
def swing(a, b):
    a = a/np.linalg.norm(a); b = b/np.linalg.norm(b); ax = np.cross(a, b); s = np.linalg.norm(ax); c = np.dot(a, b)
    return R.from_rotvec(ax/s*np.arctan2(s, c)) if s > 1e-9 else R.identity()
def face_z(Wd, fwd_heading):
    """remove heading so the pose faces +Z"""
    return R.from_rotvec([0, -fwd_heading, 0])
def to_T(order, parent, W, dirfn, childmap, tdirfn):
    """W: dict name->world Rotation; dirfn(name, Wcur) -> current world bone dir. Swing bones (parent->child) to T directions, keeping locals of children."""
    loc = {n: (W[parent[n]].inv()*W[n] if parent[n] else W[n]) for n in order}
    Wn = {}
    for n in order:
        Wn[n] = (Wn[parent[n]]*loc[n]) if parent[n] else W[n]
        if n in childmap:
            d = dirfn(n, Wn); Wn[n] = swing(d, tdirfn(n)) * Wn[n]
    return Wn
# ---------- calibration ----------
import pickle, os
SOFF = np.load(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'soma_off.npy'))
SPAR = {j: PAR[j] for j in J}
def _soma_T():
    d = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'soma_idle.json')))  # PolyApp copy: JSON instead of pickle
    d['pos'] = np.array(d['pos'], float)
    rots = [R.from_quat(q) for q in d['rots']]; pos = d['pos']
    h = heading(pos); Y = R.from_rotvec([0, -h, 0])
    W = {J[i]: Y*rots[i] for i in range(30)}
    dirfn = lambda n, Wc: Wc[n].apply(SOFF[J.index(SCHILD[n])])
    return to_T(J, SPAR, W, dirfn, SCHILD, tdir)
def _pinky_T():
    W = {b: R.identity() for b in PORDER}
    def dirfn(n, Wc): return Wc[n].apply(PINKY_T[PCHILD[n]])
    return to_T(PORDER, {b: (PINKY_PAR[b] if b != 'Hips' else None) for b in PORDER}, W, dirfn, PCHILD, tdir)
ST = _soma_T(); PT = _pinky_T()
K = {pb: PT[pb].inv() * ST[sb] for pb, sb in MAP.items()}
SCALE = 0.95 / float(PINKY_T['Hips'][1])   # SOMA hip height / this character's rest hip height (glb units; Pinky .856)
PINKY_HIP0 = PINKY_T['Hips']
def pinky_to_soma(qloc, hip):
    Wp, Pp = pinky_world(qloc, hip)
    Ws = {}
    inv = {v: k for k, v in MAP.items()}
    for j in J:
        if j in inv: Ws[j] = Wp[inv[j]] * K[inv[j]]
        else: Ws[j] = Ws[SPAR[j]] * (ST[SPAR[j]].inv() * ST[j])
    rots = [Ws[j] for j in J]
    pos = soma_fk(rots, np.asarray(hip) * SCALE, SOFF)
    return {'rots': rots, 'pos': pos}
def soma_to_pinky(rots, hip):
    Wp = {pb: rots[J.index(sb)] * K[pb].inv() for pb, sb in MAP.items()}
    q = {}
    for b in PB:
        p = PINKY_PAR[b] if b != 'Hips' else None
        q[b] = (Wp[p].inv() * Wp[b]) if p else Wp[b]
    return q, np.asarray(hip) / SCALE
def clip_frame(clip, f):
    row = clip['q'][f]; q = {b: R.from_quat(row[i*4:i*4+4]) for i, b in enumerate(PB)}
    h = clip['hips'][f] if clip.get('hips') else [0,0,0]
    return q, PINKY_HIP0 + np.array(h)
