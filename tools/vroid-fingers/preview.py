import sys, numpy as np, matplotlib; matplotlib.use('Agg')
import matplotlib.pyplot as plt
from mpl_toolkits.mplot3d.art3d import Poly3DCollection
from build import prepare
from rig import FING, SEG
# usage: python preview.py <model.vrm> <doll model.glb (BEFORE fingers)> [Left|Right] [shape,shape] [out.png]
r, d, jn, newn, jidx, hands, skin, rep = prepare(sys.argv[1], sys.argv[2]); sys.argv = sys.argv[2:]
side = sys.argv[1] if len(sys.argv) > 1 else 'Left'; H = hands[side]; shapes, gn = H.shapes()
Pp, J, W, T = skin[0]; names = list(jidx)
ok = np.array([n.startswith(side) and ('Hand' in n or 'LowerArm' in n or any(f in n for f in FING)) for n in names]); sel = np.where(((W * ok[J]).sum(1) > 0.5) & (Pp[:, 1] < H.W[1] + 0.06))[0]; mp = -np.ones(len(Pp), int); mp[sel] = np.arange(len(sel))
Ts = T[(mp[T] >= 0).all(1)]; Ts = mp[Ts]
def skinned(pose):
    G, pts = H.fk(pose); out = np.zeros((len(sel), 3))
    for c in range(4):
        for b in np.unique(J[sel, c]):
            m = (J[sel, c] == b) & (W[sel, c] > 0); nm = names[b]
            if not m.any(): continue
            p = Pp[sel][m]
            if nm.startswith(side) and nm[len(side):] in G: Rb, o = G[nm[len(side):]]; rest = r.fj[nm]; p = (Rb @ (p - rest).T).T + o
            out[m] += p * W[sel][m, c:c + 1]
    return out
views = [('front', (0, 0, -1)), ('thumb side', None), ('palm', None), ('back of hand', None), ('from fingertips', None)]
order = sys.argv[2].split(',') if len(sys.argv) > 2 else list(shapes)
fig = plt.figure(figsize=(4 * 4, 4 * len(order)))
for row, nm in enumerate(order):
    V = skinned(shapes[nm]); cen = H.fj['Middle'][0]
    ob = H.across + H.n * 0.8 + H.d['Middle'] * 0.5; ob2 = H.across - H.n * 0.9 + H.d['Middle'] * 0.3
    dirs = [H.across, H.n, ob, ob2]; labs = ['from thumb side', 'looking at palm', '3/4 thumb + palm', '3/4 thumb + back']
    for col, (vd, lab) in enumerate(zip(dirs, labs)):
        axp = fig.add_subplot(len(order), 4, row * 4 + col + 1)
        up = -H.d['Middle']
        z = vd / np.linalg.norm(vd); x = np.cross(up, z); x /= np.linalg.norm(x); y = np.cross(z, x)
        Q = (V - cen); X = Q @ x; Y = Q @ y; Z = Q @ z
        tri = Ts[np.argsort(Z[Ts].mean(1))]
        nr = np.cross(V[tri[:, 1]] - V[tri[:, 0]], V[tri[:, 2]] - V[tri[:, 0]]); nr /= (np.linalg.norm(nr, axis=1, keepdims=True) + 1e-12)
        sh = 0.55 + 0.45 * np.abs(nr @ z)
        polys = np.stack([np.stack([X[tri[:, k]], Y[tri[:, k]]], 1) for k in range(3)], 1)
        from matplotlib.collections import PolyCollection
        axp.add_collection(PolyCollection(polys, facecolors=np.outer(sh, [1.0, 0.82, 0.72]), edgecolors='none'))
        if nm in gn:
            c, a, n = gn[nm]; rad = {'grip': 0.016, 'cup': 0.034, 'hook': 0.007}.get(nm, 0.004)
            th = np.linspace(0, 6.3, 40); e1 = n; e2 = np.cross(a, n)
            for u in (-0.09, 0.09) if abs(a @ z) > 0.9 else (-0.09, -0.045, 0, 0.045, 0.09):
                ring = c + a * u + rad * (np.outer(np.cos(th), e1) + np.outer(np.sin(th), e2)) - cen
                axp.plot(ring @ x, ring @ y, color='tab:blue', lw=1)
        axp.set_xlim(-0.075, 0.075); axp.set_ylim(-0.085, 0.065); axp.set_aspect('equal'); axp.axis('off'); axp.set_title('%s - %s' % (nm, lab), fontsize=9)
print(H.log)
plt.tight_layout(); plt.savefig(sys.argv[3] if len(sys.argv) > 3 else 'prev.png', dpi=70)
