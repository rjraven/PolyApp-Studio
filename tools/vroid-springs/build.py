"""VRoid doll: put the SPRING CHAINS back (skirt, hair, animal ears, tail) as real bones.
usage: build.py <the doll's .vrm> <doll model.glb (after vroid-fingers)> <out model.glb>
vroid_doll.py folds every VRoid spring chain into the body, so skirt / hair / ears were rigid (a sitting doll's skirt stuck
out like a board). This adds the chains back as bones named Sec_... / Opt_... (the VRM names without "J_"), with the VRM's
own skin weights (found per vertex by position, in the doll's rest pose). The app's SecChains.cs moves them (gravity,
collision with legs / seat / floor, follow-through). Bust bones and the leg-accessory chains (CoatSkirt) stay folded.
The tool stops if the .vrm does not match the doll."""
import sys, os, re, json, numpy as np
from scipy.spatial import cKDTree
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from glbio import Glb
GIRL_DIRS = [('UpperArm', 'LowerArm', (0.076, -0.246, -0.008)), ('LowerArm', 'Hand', (0.056, -0.251, 0.009)),
             ('UpperLeg', 'LowerLeg', (-0.015, -0.475, 0.002)), ('LowerLeg', 'Foot', (0.005, -0.397, -0.056)), ('Foot', 'ToeBase', (0.0, -0.056, 0.064))]
ORDER = ['Hips', 'Spine', 'Chest', 'UpperChest', 'Neck', 'Head',
         'LeftShoulder', 'LeftUpperArm', 'LeftLowerArm', 'LeftHand', 'RightShoulder', 'RightUpperArm', 'RightLowerArm', 'RightHand',
         'LeftUpperLeg', 'LeftLowerLeg', 'LeftFoot', 'LeftToes', 'RightUpperLeg', 'RightLowerLeg', 'RightFoot', 'RightToes']
def canon(n):
    if not n or not n.startswith('J_Bip_'): return None
    side, part = n[6], n[8:]; part = {'ToeBase': 'Toes'}.get(part, part)
    nm = part if side == 'C' else ('Left' if side == 'L' else 'Right') + part
    return nm if nm in ORDER else None
def rot_between(a, b):
    a = a / np.linalg.norm(a); b = b / np.linalg.norm(b); v = np.cross(a, b); c = float(a @ b)
    if np.linalg.norm(v) < 1e-9: return np.eye(3)
    K = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]]); return np.eye(3) + K + K @ K / (1 + c)
def keep(n):
    if not n: return False
    if 'Bust' in n or 'CoatSkirt' in n: return False
    return n.startswith('J_Sec_') or n.startswith('J_Opt_')
def main(vrm, doll, out):
    v = Glb(vrm); d = Glb(doll); W, par = v.world(); names = [n.get('name', '') for n in v.j['nodes']]; idx = {n: i for i, n in enumerate(names)}
    pose = [np.eye(4) for _ in names]
    def subtree(root):
        o = []
        for i in range(len(names)):
            k = i
            while True:
                if k == root: o.append(i); break
                if k not in par: break
                k = par[k]
        return o
    for side, sx in (('L', 1.0), ('R', -1.0)):
        for a, b, dd in GIRL_DIRS:
            ia, ib = idx['J_Bip_%s_%s' % (side, a)], idx['J_Bip_%s_%s' % (side, b)]
            pa, pb = (pose[ia] @ W[ia])[:3, 3], (pose[ib] @ W[ib])[:3, 3]
            R = rot_between(pb - pa, np.array([sx * dd[0], dd[1], dd[2]])); M = np.eye(4); M[:3, :3] = R; M[:3, 3] = pa - R @ pa
            for i in subtree(ia): pose[i] = M @ pose[i]
    kept = [i for i, n in enumerate(names) if keep(n)]
    if not kept: raise SystemExit('this .vrm has no spring chains (J_Sec_ / J_Opt_)')
    def fold(i):
        k = i
        while canon(names[k]) is None and not keep(names[k]) and k in par: k = par[k]
        return k
    # ---- VRM vertices in the doll's rest pose, with weights on kept chains + folded body bones
    P_all, W_all = [], []
    seen = set()
    for node in v.j['nodes']:
        if 'mesh' not in node or 'skin' not in node: continue
        sk = v.j['skins'][node['skin']]; joints = sk['joints']
        ibm = v.acc(sk['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float)
        A = np.array([pose[n] @ W[n] @ ibm[k] for k, n in enumerate(joints)])
        fj = [fold(n) for n in joints]; isk = np.array([keep(names[f]) for f in fj])
        for pr in v.j['meshes'][node['mesh']]['primitives']:
            a = pr['attributes']; key = (a['POSITION'], a['JOINTS_0'])
            if key in seen: continue
            seen.add(key)
            P = v.acc(a['POSITION']).astype(float); J = v.acc(a['JOINTS_0']).astype(int); Wt = v.acc(a['WEIGHTS_0']).astype(float)
            # hair meshes: every vertex gets the VRM weights (the converter's own hair sway weights are replaced as a whole)
            sel = np.arange(len(P)) if 'Hair' in node.get('name', '') else np.where((Wt * isk[J]).sum(1) > 0.02)[0]
            if not len(sel): continue
            Ph = np.c_[P[sel], np.ones(len(sel))]; Pd = np.zeros((len(sel), 3))
            for c in range(4): Pd += Wt[sel, c:c + 1] * np.einsum('nij,nj->ni', A[J[sel, c]], Ph)[:, :3]
            Pd /= Wt[sel].sum(1, keepdims=True)
            for q, i in enumerate(sel):
                w = {}
                for jj, ww in zip(J[i], Wt[i]):
                    if ww > 0: w[fj[jj]] = w.get(fj[jj], 0) + ww
                P_all.append(Pd[q]); W_all.append(w)
    P_all = np.array(P_all); tree = cKDTree(P_all)
    # ---- new nodes
    dn = [n['name'] for n in d.j['nodes']]; ni = {n: i for i, n in enumerate(dn)}; dW, _ = d.world()
    if any(n.startswith('Sec_') for n in dn): raise SystemExit('this model.glb already has spring chains')
    nodes = d.j['nodes']; sk = d.j['skins'][0]; jn = [dn[i] for i in sk['joints']]; jidx = {n: i for i, n in enumerate(jn)}
    pos = {}; newname = {}
    for i in kept:
        newname[i] = names[i][2:]; pos[i] = (pose[i] @ W[i])[:3, 3]
    def dparent(i):   # doll node index of the parent, its rest position
        p = par[i]
        if p in newname: return ni[newname[p]], pos[p]
        c = canon(names[fold(p)]) or 'Hips'; return ni[c], dW[ni[c]][:3, 3]
    for i in kept:    # VRM node order is parent-first
        nodes.append({'name': newname[i]}); ni[newname[i]] = len(nodes) - 1
    for i in kept:
        pi, pp = dparent(i); nodes[ni[newname[i]]]['translation'] = [float(x) for x in pos[i] - pp]
        nodes[pi].setdefault('children', []).append(ni[newname[i]])
    ibm = d.acc(sk['inverseBindMatrices']); extra = []
    for i in kept:
        m = np.eye(4, dtype=np.float32); m[3, :3] = -pos[i]; extra.append(m.reshape(16)); sk['joints'].append(ni[newname[i]]); jidx[newname[i]] = len(jidx)
    sk['inverseBindMatrices'] = d.add(np.vstack([ibm, np.array(extra)]).astype(np.float32), 5126, 'MAT4')
    # ---- re-weight
    rep = []; total = 0
    prims = d.j['meshes'][0]['primitives']
    def is_ink(pr): return d.j['materials'][pr['material']]['name'].startswith('VRInk') if 'material' in pr else False
    for pr in prims:
        # an ink outline shell (inverted hull, material VRInk*) is NOT re-weighted from the nearest VRM vertex: it sits ~1 mm outside
        # its part, so a hair vertex 1.4 mm away captured shell vertices the part itself kept (Alicia: two top-shell vertices on
        # hair bones = a dark red wedge stretched between her hair and her back). Shells copy their part's weights below.
        if is_ink(pr): continue
        a = pr['attributes']; J = d.acc(a['JOINTS_0']).astype(int); Wt = d.acc(a['WEIGHTS_0']).astype(float); Pp = d.acc(a['POSITION']).astype(float)
        dist, ix = tree.query(Pp); sel = np.where(dist < 0.0015)[0]
        # only HAIR parts take hair-chain weights: a skin / face / brow / mask vertex that happens to lie within 1.5 mm of a hair
        # vertex is not hair (Alicia: 3 back + 17 face vertices, Pinky: 80 mask vertices followed the hair springs)
        if 'HAIR' not in d.j['materials'][pr['material']]['name'].upper():
            sel = np.array([i for i in sel if not any('Hair' in names[k] for k in W_all[ix[i]])], dtype=int)
        if J.max() >= 256 or len(jidx) > 255:
            pass
        for i in sel:
            w = W_all[ix[i]]; it = sorted(w.items(), key=lambda x: -x[1])[:4]; s = sum(x[1] for x in it)
            J[i] = 0; Wt[i] = 0
            for c, (k, x) in enumerate(it):
                nm = newname[k] if k in newname else (canon(names[k]) or 'Hips'); J[i, c] = jidx[nm]; Wt[i, c] = x / s
        if len(sel):
            acc = d.j['accessors'][a['JOINTS_0']]
            if acc['componentType'] == 5121 and len(jidx) > 255:      # more than 255 joints: store joint numbers as 16 bit
                a['JOINTS_0'] = d.add(J.astype(np.uint16), 5123, 'VEC4')
            else: d.put(a['JOINTS_0'], J)
            d.put(a['WEIGHTS_0'], Wt)
        total += len(sel); rep.append((d.j['materials'][pr['material']]['name'], len(Pp), len(sel)))
    if total == 0: raise SystemExit('NO vertex matched this .vrm - wrong .vrm for this doll? (check its recipe.json)')
    # every ink shell takes the skin weights of the part it outlines (same vertex count and order, ~1 mm offset), so the outline
    # deforms exactly with its surface
    for pr in prims:
        if not is_ink(pr): continue
        a = pr['attributes']; Pp = d.acc(a['POSITION']).astype(float); best = None
        for q in prims:
            if is_ink(q) or len(d.acc(q['attributes']['POSITION'])) != len(Pp): continue
            off = float(np.median(np.linalg.norm(d.acc(q['attributes']['POSITION']).astype(float) - Pp, axis=1)))
            if off < 0.002 and (best is None or off < best[1]): best = (q, off)
        if best is None: print('  ink shell', d.j['materials'][pr['material']]['name'], 'has no part (weights left as they were)'); continue
        qa = best[0]['attributes']
        a['JOINTS_0'] = d.add(d.acc(qa['JOINTS_0']).astype(np.uint16), 5123, 'VEC4')
        d.put(a['WEIGHTS_0'], d.acc(qa['WEIGHTS_0']).astype(float))
        rep.append((d.j['materials'][pr['material']]['name'] + ' <- ' + d.j['materials'][best[0]['material']]['name'], len(Pp), 'weights of its part'))
    d.j['asset'].setdefault('extras', {})['springs'] = 'spring chains (skirt, hair, ears, tail) added by tools/vroid-springs/build.py'
    d.write(out)
    cats = {}
    for i in kept: k = re.sub(r'\d+(_end)?(_\d+)?$', '', newname[i]); cats[k] = cats.get(k, 0) + 1
    print('wrote', out, '| new bones', len(kept), cats, '| joints', len(jidx)); print('material, verts, re-weighted:'); [print('  ', r) for r in rep]
if __name__ == '__main__': main(*sys.argv[1:4])
