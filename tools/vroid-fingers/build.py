import sys, json, os, numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from rig import *
from hands import Hand, quat, nrm
def prepare(vrm, doll):
    r = Rig(vrm, doll); d = r.d
    jn = [r.dn[i] for i in d.j['skins'][0]['joints']]
    P, Wt = r.vrm_hand_verts(); tree = cKDTree(P)
    prims = d.j['meshes'][0]['primitives']; hi = [jn.index('LeftHand'), jn.index('RightHand')]
    newn = [s + f + k for s in ('Left', 'Right') for f in FING for k in SEG]
    jidx = {n: i for i, n in enumerate(jn)}
    for n in newn: jidx[n] = len(jidx)
    # exact line-up: median offset doll <- VRM on the body skin
    a = prims[0]['attributes']; J = d.acc(a['JOINTS_0']); W = d.acc(a['WEIGHTS_0']); Pp = d.acc(a['POSITION'])
    sel = np.where(sum((W * (J == h)).sum(1) for h in hi) > 0.5)[0]; dist, ix = tree.query(Pp[sel]); off = np.median(Pp[sel] - P[ix], 0)
    P = P + off; tree = cKDTree(P)
    for k in r.fj: r.fj[k] = r.fj[k] + off
    rep = []; skin = {}
    for pi, pr in enumerate(prims):
        a = pr['attributes']; J = d.acc(a['JOINTS_0']).astype(int); W = d.acc(a['WEIGHTS_0']).astype(float); Pp = d.acc(a['POSITION']).astype(float)
        sel = np.where(sum((W * (J == h)).sum(1) for h in hi) > 0.01)[0]
        if not len(sel): continue
        dist, ix = tree.query(Pp[sel]); n = 0
        for q, i in enumerate(sel):
            if dist[q] > 0.004: continue
            w = Wt[ix[q]]
            if not any(('Hand' not in k and 'LowerArm' not in k) for k in w): continue
            it = sorted(w.items(), key=lambda x: -x[1])[:4]; s = sum(x[1] for x in it)
            J[i] = 0; W[i] = 0
            for c, (k, x) in enumerate(it): J[i, c] = jidx[k]; W[i, c] = x / s
            n += 1
        d.put(a['JOINTS_0'], J); d.put(a['WEIGHTS_0'], W)
        rep.append((d.j['materials'][pr['material']]['name'], len(sel), n, round(float(dist.max()) * 1000, 2)))
        skin[pi] = (Pp, J, W, d.acc(pr['indices']).reshape(-1, 3))
    if not rep or max(x[2] for x in rep) == 0: raise SystemExit('NO hand vertex matched this .vrm - wrong .vrm for this doll? (check its recipe.json)')
    # forearm twist joints (VRoid has none): the forearm skin is shared out along the bone over three joints (elbow end,
    # middle, wrist end) so the app can spread a hand turn along the forearm instead of wringing the wrist
    twist = {}
    for side in ('Left', 'Right'):
        e0, w0 = r.dpos[side + 'LowerArm'], r.dpos[side + 'Hand']
        for k, u in enumerate((0.0, 0.5, 0.97)):
            n = '%sLowerArmTwist%d' % (side, k); r.fj[n] = e0 + (w0 - e0) * u; twist[n] = side + 'LowerArm'; jidx[n] = len(jidx); newn.append(n)
    for pi, pr in enumerate(prims):
        a = pr['attributes']; J = d.acc(a['JOINTS_0']).astype(int); W = d.acc(a['WEIGHTS_0']).astype(float); Pp = d.acc(a['POSITION']).astype(float); ch = False
        for side in ('Left', 'Right'):
            lb = jidx[side + 'LowerArm']; e0, w0 = r.dpos[side + 'LowerArm'], r.dpos[side + 'Hand']; ax = w0 - e0; L = np.linalg.norm(ax); ax = ax / L
            sel = np.where(((J == lb) & (W > 0)).any(1))[0]
            for i in sel:
                wd = {}
                for jj, ww in zip(J[i], W[i]):
                    if ww > 0: wd[jj] = wd.get(jj, 0) + ww
                wl = wd.pop(lb); u = float(np.clip(((Pp[i] - e0) @ ax) / L, 0, 1))
                for k, h in enumerate((max(0.0, 1 - 2 * u), 1 - abs(2 * u - 1), max(0.0, 2 * u - 1))):
                    if h > 1e-4: wd[jidx['%sLowerArmTwist%d' % (side, k)]] = wl * h
                it = sorted(wd.items(), key=lambda x: -x[1])[:4]; sm = sum(x[1] for x in it)
                J[i] = 0; W[i] = 0
                for c, (k, x) in enumerate(it): J[i, c] = k; W[i, c] = x / sm
                ch = True
        if ch:
            d.put(a['JOINTS_0'], J); d.put(a['WEIGHTS_0'], W)
            if pi in skin: skin[pi] = (Pp, J, W, skin[pi][3])
    # hands: tips + thickness measured on the body skin
    Pp, J, W, T = skin[0]; hands = {}
    for side in ('Left', 'Right'):
        fj = {f: [r.fj[side + f + k] for k in SEG] for f in FING}; tips, th = {}, {}
        for f in FING:
            b = jidx[side + f + 'Distal']; m = ((W * (J == b)).sum(1) > 0.5); dd = nrm(fj[f][2] - fj[f][1]); pr_ = (Pp[m] - fj[f][2]) @ dd
            tips[f] = fj[f][2] + dd * (np.percentile(pr_, 98) - 0.003)
            b = jidx[side + f + 'Intermediate']; m = ((W * (J == b)).sum(1) > 0.8); q = Pp[m] - fj[f][1]; d1 = nrm(fj[f][2] - fj[f][1])
            th[f] = float(np.median(np.linalg.norm(q - np.outer(q @ d1, d1), axis=1)))
        H = Hand(side, r.dpos[side + 'Hand'], fj, tips, {**th, 'Palm': 0.0})
        m = ((W * (J == jidx[side + 'Hand'])).sum(1) > 0.8); q = Pp[m] - fj['Middle'][0]; along = q @ H.d['Middle']
        mm = (along < -0.01) & (along > -0.04); H.palm_t = float(np.percentile(q[mm] @ H.n, 90))
        hands[side] = H
    r.twist = twist
    return r, d, jn, newn, jidx, hands, skin, rep
if __name__ == '__main__':
    vrm, doll, out = sys.argv[1:4]
    r, d, jn, newn, jidx, hands, skin, rep = prepare(vrm, doll)
    print('re-weighted (material, hand verts, moved to fingers, worst match mm):', *rep, sep='\n  ')
    for s, H in hands.items(): print(s, 'finger half-thickness mm', {k: round(v * 1000, 1) for k, v in H.th.items()}, 'palm', round(H.palm_t * 1000, 1))
    nodes = d.j['nodes']; ni = {n['name']: i for i, n in enumerate(nodes)}
    pos = dict(r.dpos); pos.update(r.fj)
    for n in newn:
        side = 'Left' if n.startswith('Left') else 'Right'
        if n in r.twist: par = r.twist[n]
        else:
            k = [s for s in SEG if n.endswith(s)][0]
            par = side + 'Hand' if k == 'Proximal' else n[:-len(k)] + SEG[SEG.index(k) - 1]
        nodes.append({'name': n, 'translation': [float(x) for x in pos[n] - pos[par]]}); ni[n] = len(nodes) - 1
        nodes[ni[par]].setdefault('children', []).append(ni[n])
    sk = d.j['skins'][0]; ibm = d.acc(sk['inverseBindMatrices']); extra = []
    for n in newn:
        m = np.eye(4, dtype=np.float32); m[3, :3] = -pos[n]; extra.append(m.reshape(16)); sk['joints'].append(ni[n])
    sk['inverseBindMatrices'] = d.add(np.vstack([ibm, np.array(extra)]).astype(np.float32), 5126, 'MAT4')
    tacc = d.add(np.array([[0.0]], np.float32), 5126, 'SCALAR'); d.j['accessors'][tacc].update({'min': [0.0], 'max': [0.0]})
    anims = {}; info = {}
    for side, H in hands.items():
        shapes, gn = H.shapes()
        for nm, pose in shapes.items():
            for f in FING:
                for k in range(3): anims.setdefault(nm, []).append((ni[side + f + SEG[k]], quat(pose[f][k])))
        def leaf(name, p):
            nodes.append({'name': name, 'translation': [float(v) for v in p - pos[side + 'Hand']]})
            nodes[ni[side + 'Hand']].setdefault('children', []).append(len(nodes) - 1)
        # grip points (plain child nodes of the hand, no turn of their own): where the middle of a held shaft / cup / bag
        # handle sits. HoldAxis / HoldPalm = the hand + 10 cm along the shaft (toward the thumb side) / out of the palm.
        for nm, (c, ax, n) in gn.items():
            leaf('%sHold_%s' % (side, nm), c); info['%sHold_%s' % (side, nm)] = [round(float(v), 4) for v in c - pos[side + 'Hand']]
        leaf(side + 'HoldAxis', pos[side + 'Hand'] + H.across * 0.1); leaf(side + 'HoldPalm', pos[side + 'Hand'] + H.n * 0.1)
    d.j['animations'] = []
    for nm, ch in anims.items():
        samp, chan = [], []
        for node, q in ch:
            samp.append({'input': tacc, 'output': d.add(np.array([q], np.float32), 5126, 'VEC4'), 'interpolation': 'STEP'})
            chan.append({'sampler': len(samp) - 1, 'target': {'node': node, 'path': 'rotation'}})
        d.j['animations'].append({'name': 'Hands_' + nm, 'samplers': samp, 'channels': chan})
    d.j['asset'].setdefault('extras', {})['fingers'] = 'real finger bones + hand shapes added by tools/vroid-fingers/build.py'
    d.write(out); print('wrote', out, len(nodes), 'nodes', [a['name'] for a in d.j['animations']]); print(json.dumps(info))
