"""Shared: load a VRoid .vrm + its converted doll model.glb, put real finger bones back (weights from the VRM)."""
import numpy as np
from scipy.spatial import cKDTree
from glbio import Glb
GIRL_ARM = [('UpperArm', 'LowerArm', (0.076, -0.246, -0.008)), ('LowerArm', 'Hand', (0.056, -0.251, 0.009))]
FING = ['Thumb', 'Index', 'Middle', 'Ring', 'Little']
SEG = ['Proximal', 'Intermediate', 'Distal']
def rot_between(a, b):
    a = a / np.linalg.norm(a); b = b / np.linalg.norm(b)
    v = np.cross(a, b); c = float(a @ b)
    if np.linalg.norm(v) < 1e-9: return np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + K + K @ K / (1 + c)
class Rig:
    def __init__(self, vrm_path, doll_path):
        v = self.v = Glb(vrm_path); d = self.d = Glb(doll_path)
        W, par = v.world(); names = [n.get('name') for n in v.j['nodes']]; idx = {n: i for i, n in enumerate(names)}
        dW, _ = d.world(); dn = self.dn = [n['name'] for n in d.j['nodes']]
        self.dpos = {n: dW[i][:3, 3] for i, n in enumerate(dn)}
        self.M = {}; self.fj = {}     # per side: VRM -> doll rest matrix of the hand; finger joint positions (doll rest)
        for S, side, sx in (('L', 'Left', 1.0), ('R', 'Right', -1.0)):
            M = np.eye(4)
            for a, b, dd in GIRL_ARM:
                pa = (M @ W[idx['J_Bip_%s_%s' % (S, a)]])[:3, 3]; pb = (M @ W[idx['J_Bip_%s_%s' % (S, b)]])[:3, 3]
                R = rot_between(pb - pa, np.array([sx * dd[0], dd[1], dd[2]]))
                T = np.eye(4); T[:3, :3] = R; T[:3, 3] = pa - R @ pa
                M = T @ M
            hp = (M @ W[idx['J_Bip_%s_Hand' % S]])[:3, 3]
            # the doll may have been moved a little as a whole (arm chain re-rooted): line the wrist up exactly
            M[:3, 3] += self.dpos[side + 'Hand'] - hp
            self.M[side] = M
            for f in FING:
                for k in range(3):
                    self.fj[side + f + SEG[k]] = (M @ W[idx['J_Bip_%s_%s%d' % (S, f, k + 1)]])[:3, 3]
        self.W, self.idx, self.names, self.vpar = W, idx, names, par
    def vrm_hand_verts(self):
        """VRM vertices that carry finger / hand weight: doll-rest position, and weights as {doll bone name: w}."""
        v = self.v; out_p, out_w = [], []
        fmap = {}
        for S, side in (('L', 'Left'), ('R', 'Right')):
            fmap[self.idx['J_Bip_%s_Hand' % S]] = side + 'Hand'; fmap[self.idx['J_Bip_%s_LowerArm' % S]] = side + 'LowerArm'
            for f in FING:
                for k in range(3): fmap[self.idx['J_Bip_%s_%s%d' % (S, f, k + 1)]] = side + f + SEG[k]
        def fold(n):
            k = n
            while k not in fmap and k in self.vpar: k = self.vpar[k]
            return fmap.get(k)
        seen = set()
        for node in v.j['nodes']:
            if 'mesh' not in node or 'skin' not in node: continue
            joints = v.j['skins'][node['skin']]['joints']; fj = [fold(n) for n in joints]
            for pr in v.j['meshes'][node['mesh']]['primitives']:
                a = pr['attributes']; key = (a['POSITION'], a['JOINTS_0'])
                if key in seen: continue
                seen.add(key)
                P = v.acc(a['POSITION']).astype(float); J = v.acc(a['JOINTS_0']).astype(int); Wt = v.acc(a['WEIGHTS_0']).astype(float)
                for side in ('Left', 'Right'):
                    isf = np.array([(x is not None and x.startswith(side) and 'LowerArm' not in x and not x.endswith('Hand')) for x in fj])
                    ish = np.array([(x is not None and x.startswith(side)) for x in fj])
                    sel = np.where((Wt * ish[J]).sum(1) > 0.05)[0]
                    if not len(sel): continue
                    Pd = (self.M[side][:3, :3] @ P[sel].T).T + self.M[side][:3, 3]
                    for q, i in enumerate(sel):
                        w = {}
                        for jj, ww in zip(J[i], Wt[i]):
                            if ww > 0 and fj[jj]: w[fj[jj]] = w.get(fj[jj], 0) + ww
                        out_p.append(Pd[q]); out_w.append(w)
        return np.array(out_p), out_w
