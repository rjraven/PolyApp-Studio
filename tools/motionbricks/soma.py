import numpy as np, onnxruntime as ort, json
from scipy.spatial.transform import Rotation as R
J = ["Hips","Spine1","Spine2","Chest","Neck1","Neck2","Head","Jaw","LeftEye","RightEye","LeftShoulder","LeftArm","LeftForeArm","LeftHand","LeftHandThumbEnd","LeftHandMiddleEnd","RightShoulder","RightArm","RightForeArm","RightHand","RightHandThumbEnd","RightHandMiddleEnd","LeftLeg","LeftShin","LeftFoot","LeftToeBase","RightLeg","RightShin","RightFoot","RightToeBase"]
PAR = {"Hips":None,"Spine1":"Hips","Spine2":"Spine1","Chest":"Spine2","Neck1":"Chest","Neck2":"Neck1","Head":"Neck2","Jaw":"Head","LeftEye":"Head","RightEye":"Head",
 "LeftShoulder":"Chest","LeftArm":"LeftShoulder","LeftForeArm":"LeftArm","LeftHand":"LeftForeArm","LeftHandThumbEnd":"LeftHand","LeftHandMiddleEnd":"LeftHand",
 "RightShoulder":"Chest","RightArm":"RightShoulder","RightForeArm":"RightArm","RightHand":"RightForeArm","RightHandThumbEnd":"RightHand","RightHandMiddleEnd":"RightHand",
 "LeftLeg":"Hips","LeftShin":"LeftLeg","LeftFoot":"LeftShin","LeftToeBase":"LeftFoot","RightLeg":"Hips","RightShin":"RightLeg","RightFoot":"RightShin","RightToeBase":"RightFoot"}
P = [J.index(PAR[j]) if PAR[j] else -1 for j in J]
_sess = None
def sess():
    global _sess
    if _sess is None: _sess = ort.InferenceSession(__import__('os').environ['MB_ONNX'], providers=['CPUExecutionProvider'])  # PolyApp: model path from MB_ONNX
    return _sess
def fk(rots, hip, OFF):
    """rots: (30,) Rotation world; hip (3,) -> positions (30,3)"""
    pos = np.zeros((30,3)); pos[0] = hip
    for i in range(1,30): pos[i] = pos[P[i]] + rots[P[i]].apply(OFF[i])
    return pos
def heading(pos):
    rr, ll = pos[J.index('RightLeg')], pos[J.index('LeftLeg')]
    a = np.array([rr[0]-ll[0], 0, rr[2]-ll[2]]); a /= np.linalg.norm(a)
    f = np.cross([0,1,0], a); return np.arctan2(f[0], f[2])
def generate(frames, ntarget, tokens=range(8,15), heading_align=(1.0,0.0)):
    """frames: list of 4+ntarget dicts {rots: list of 30 Rotation (world), pos: (30,3) world}. Returns list of (rots, pos) world frames (boundary removed, endpoint-corrected not applied)."""
    W = [(f['rots'], f['pos']) for f in frames]
    while len(W) < 8: W.append(W[-1])
    hp = W[3][1][0]; cur = heading(W[3][1]); des = np.arctan2(*heading_align)
    A = R.from_rotvec([0, cur - des, 0]); Ap = np.array([hp[0], 0, hp[2]])
    al = lambda p: A.inv().apply(p - Ap)
    G = np.zeros((1,8,5),np.float32); L = np.zeros((1,8,4),np.float32); LP = np.zeros((1,8,267),np.float32)
    for f in range(8):
        nf = f if f == 3 else min(f+1, 7)
        rots, pos = W[f]; _, npos = W[nf]
        ch = al(pos[0]); nh = al(npos[0]); hc = heading(al(pos)); hn = heading(al(npos))
        hd = np.arctan2(np.sin(hn-hc), np.cos(hn-hc))
        G[0,f] = [ch[0], ch[1], ch[2], np.cos(hc), np.sin(hc)]
        L[0,f] = [hd*30, (nh[0]-ch[0])*30, (nh[2]-ch[2])*30, ch[1]]
        root = np.array([ch[0], 0, ch[2]]); ap = al(pos)
        for j in range(30):
            if j > 0: LP[0,f,(j-1)*3:(j-1)*3+3] = ap[j] - root
            m = (A.inv() * rots[j]).as_matrix(); LP[0,f,87+j*6:87+j*6+6] = np.concatenate([m[:,0], m[:,1]])
    n = 4 + ntarget
    hasG = np.array([[1 if i < n else 0 for i in range(8)]], np.int32); hasL = hasG.copy(); hasL[0,3] = 0; hasL[0,n-1] = 0
    allowed = np.array([[1 if (6+i) in tokens else 0 for i in range(11)]], np.int32)
    out = sess().run(None, {'global_root_values':G,'has_global_root_values':hasG,'local_root_values':L,'has_local_root_values':hasL,'local_poses':LP,'has_local_poses':hasG.copy(),'allowed_pred_num_tokens':allowed})
    M, nt = out[0][0], int(out[1][0]); raw = nt*4; res = []
    def r6(v):
        x = v[:3]/np.linalg.norm(v[:3]); z = np.cross(x, v[3:6]); z /= np.linalg.norm(z); y = np.cross(z, x)
        return R.from_matrix(np.stack([x,y,z],1))
    for fr in range(3, raw-3):
        v = M[fr]; hipp = A.apply(v[0:3]) + Ap
        rots = [A * r6(v[92+j*6:98+j*6]) for j in range(30)]
        jp = v[5:92].reshape(29,3)
        res.append({'rots': rots, 'hip': hipp, 'jp': jp, 'root5': v[0:5].copy(), 'contacts': v[-4:].copy()})
    return res, nt
