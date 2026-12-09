"""Hand shapes for a VRoid doll, worked out from that doll's OWN finger bones and hand mesh (so every VRoid model gets
shapes that fit its hand). Shapes: relaxed, open, fist + three holding grips:
  grip = power grip round a thin shaft (sword hilt, stick, staff)      [refs: cylindrical / power grasp]
  cup  = wide grip round a cup / glass / bottle                         [cylindrical grasp, wide]
  hook = fingers 2-5 hooked, thumb resting (carrying a bag by its handle) [hook grasp]
Each grip also gives the place and direction of the held thing in the hand (grip nodes)."""
import numpy as np
from scipy.optimize import least_squares
from rig import FING, SEG
def nrm(v): return v / (np.linalg.norm(v) + 1e-12)
def aa(axis, deg):
    a = nrm(axis); t = np.radians(deg); K = np.array([[0, -a[2], a[1]], [a[2], 0, -a[0]], [-a[1], a[0], 0]])
    return np.eye(3) + np.sin(t) * K + (1 - np.cos(t)) * K @ K
def rv(v):
    t = np.linalg.norm(v)
    return np.eye(3) if t < 1e-9 else aa(v / t, np.degrees(t))
def quat(R):
    t = np.trace(R)
    if t > 0:
        s = np.sqrt(t + 1) * 2; q = [(R[2, 1] - R[1, 2]) / s, (R[0, 2] - R[2, 0]) / s, (R[1, 0] - R[0, 1]) / s, s / 4]
    else:
        i = int(np.argmax(np.diag(R))); j, k = (i + 1) % 3, (i + 2) % 3
        s = np.sqrt(1 + R[i, i] - R[j, j] - R[k, k]) * 2; q = [0, 0, 0, 0]
        q[i] = s / 4; q[j] = (R[j, i] + R[i, j]) / s; q[k] = (R[k, i] + R[i, k]) / s; q[3] = (R[k, j] - R[j, k]) / s
    q = np.array(q); return q / np.linalg.norm(q) * (1 if q[3] >= 0 else -1)
def seg_dist(p, a, b):
    ab = b - a; u = np.clip(((p - a) @ ab) / (ab @ ab), 0, 1); return np.linalg.norm(p - (a + u * ab))

class Hand:
    def __init__(self, side, wrist, fj, tips, thick):
        """fj: {finger: [3 joint positions]}, tips: {finger: tip}, thick: {finger: half thickness}, all in the doll rest pose."""
        self.side, self.W, self.fj, self.tips, self.th = side, wrist, fj, tips, thick
        self.d = {f: nrm(fj[f][1] - fj[f][0]) for f in FING}
        self.across = nrm(fj['Index'][0] - fj['Little'][0])            # little -> index (thumb side)
        n = nrm(np.cross(self.d['Middle'], self.across))
        self.n = n if n[0] * wrist[0] < 0 else -n                       # palm faces the body in the rest pose
        self.across = nrm(self.across - self.n * (self.across @ self.n))
        self.h = {f: nrm(np.cross(self.d[f], self.n)) for f in FING[1:]}  # curl axis: + turns the finger toward the palm
        dt = self.d['Thumb']; ht = nrm(self.n - dt * (self.n @ dt))
        if np.cross(ht, dt) @ (-self.across) < 0: ht = -ht
        self.h['Thumb'] = ht                                            # thumb bend axis: + closes it across the palm
        self.palm_t = thick['Palm']
    # ---- forward kinematics: R per bone (world, rest = identity), joint positions
    def fk(self, pose):
        """pose: {finger: [R0, R1, R2] local 3x3}. Returns ({bone: (R, origin)}, {finger: [p0, p1, p2, tip]})."""
        G, pts = {}, {}
        for f in FING:
            j = self.fj[f]; R = np.eye(3); p = j[0].copy(); P = [p.copy()]
            for k in range(3):
                R = R @ pose[f][k]; G[f + SEG[k]] = (R.copy(), P[k].copy())
                nxt = j[k + 1] if k < 2 else self.tips[f]
                P.append(P[k] + R @ (nxt - j[k]))
            pts[f] = P
        return G, pts
    def curl(self, f, a1, a2, a3, spread=0.0):
        h = self.h[f]; R0 = aa(h, a1)
        if spread: R0 = aa(self.n, spread) @ R0
        return [R0, aa(h, a2), aa(h, a3)]
    def thumb(self, v, a2, a3):
        return [rv(np.asarray(v, float)), aa(self.h['Thumb'], a2), aa(self.h['Thumb'], a3)]
    # ---- finger wrap round a cylinder (2D, in the finger's own curl plane)
    def wrap(self, f, r, a1=None, ratio=0.7):
        j = self.fj[f]; L = [np.linalg.norm(j[1] - j[0]), np.linalg.norm(j[2] - j[1]), np.linalg.norm(self.tips[f] - j[2])]
        tf = self.th[f]; R = r + tf
        def pts(a):
            p = [np.zeros(2)]; t = 0
            for k in range(3):
                t += a[k]; p.append(p[-1] + L[k] * np.array([np.cos(t), np.sin(t)]))
            return p
        cy = r + self.palm_t
        def res(x):
            a = np.radians(x[:3]); c = np.array([x[3] / 100, cy]); p = pts(a)
            e = [seg_dist(c, p[k], p[k + 1]) - R for k in range(3)]
            e.append(0.002 * (x[2] - ratio * x[1]))
            return np.array(e) * 100
        best = None; lo, hi = (-2.5, 0.8) if r < 0.025 else (-1.0, 3.5)
        for x0 in ([75, 90, 55, -0.5], [60, 80, 50, 0.0], [35, 45, 28, 1.5], [45, 55, 35, 1.0], [85, 95, 60, -1.0]):
            x0[3] = min(max(x0[3], lo + 0.01), hi - 0.01)
            s = least_squares(res, x0, bounds=([5, 5, 5, lo], [92, 110, 80, hi]))
            if best is None or s.cost < best.cost: best = s
        s = best
        return s.x[:3], np.array([s.x[3] / 100, cy]), float(np.abs(res(s.x)[:3]).max() / 100)
    def to3d(self, f, c2):
        return self.fj[f][0] + self.d[f] * c2[0] + self.n * c2[1]

    def fit_thumb(self, pose, target, x0=(0, 0, 0, 20, 20)):
        """target(pts_thumb, G) -> residual list. Solves the thumb (3 free turns at its base + 2 bends)."""
        def res(x):
            p = dict(pose); p['Thumb'] = self.thumb(x[:3], x[3], x[4]); G, pts = self.fk(p)
            return np.concatenate([target(pts), 0.15 * np.asarray(x[:3]), [0.05 * (x[4] - 0.8 * x[3]) / 30]])
        rng = np.random.RandomState(3); best = None
        starts = [np.array(x0, float)] + [np.concatenate([rng.uniform(-1, 1, 3), rng.uniform(0, 50, 2)]) for _ in range(14)]
        for st in starts:
            s = least_squares(res, st, bounds=([-1.3, -1.3, -1.3, -10, -10], [1.3, 1.3, 1.3, 60, 75]))
            if best is None or s.cost < best.cost: best = s
        s = best; self.log.append(('thumb', [round(float(v), 2) for v in s.x], round(float(s.cost), 4), [round(float(v), 2) for v in target(self.fk({**pose, 'Thumb': self.thumb(s.x[:3], s.x[3], s.x[4])})[1])]))
        return self.thumb(s.x[:3], s.x[3], s.x[4]), s.x
    # ---- the shapes
    def shapes(self):
        out, nodes = {}, {}; self.log = []
        ax = self.across; tt = self.th['Thumb']
        def cyl_grip(r, name, extra=0, wide=False):
            pose = {}; cs = []
            for f in FING[1:]:
                a, c2, err = self.wrap(f, r); self.log.append((name, f, [round(float(v)) for v in a], round(err * 1000, 1)))
                bias = {'Index': -4, 'Middle': 0, 'Ring': 2, 'Little': 5}[f]
                pose[f] = self.curl(f, a[0] + bias * 0.4 + extra, a[1] + bias + extra + (0 if wide else 3), a[2] + bias * 0.5 + (0 if wide else 3))
                cs.append(self.to3d(f, c2))
            c = np.mean(cs, 0); c = c - ax * ((c - (self.fj['Middle'][0] + self.fj['Ring'][0]) / 2) @ ax)
            lim = (self.fj['Index'][0] - c) @ ax + self.th['Index'] + tt      # the thumb stays beside the index finger
            G0, P0 = self.fk({**pose, 'Thumb': self.thumb((0, 0, 0), 0, 0)}); tfi = self.th['Index']
            ia = (P0['Index'][1] - c) @ ax
            def tg(pts):
                P = pts['Thumb']; e = []
                rad = lambda q: np.linalg.norm((q - c) - ax * ((q - c) @ ax))
                for u in (0.0, 0.5, 1.0):
                    q = P[2] + (P[3] - P[2]) * u; e.append(min(0, rad(q) - (r + tt)) * 300)         # never inside the shaft
                    for k in (1, 2):                                                               # never inside the index finger
                        e.append(min(0, seg_dist(q, P0['Index'][k], P0['Index'][k + 1]) - (tfi + tt) * 0.9) * 300)
                e.append((nrm(P[3] - P[2]) @ ax) * 3)                                              # the thumb goes ROUND the shaft, not along it
                if wide:   # cup: thumb pad on the cup, opposite the fingers
                    e.append((rad(P[3]) - (r + tt)) * 100); e.append((rad(P[2]) - (r + tt + 0.002)) * 60); e.append((((P[3] - c) @ ax) - ia) * 30)
                else:      # thin shaft: the thumb goes round the WRIST side of the shaft and its pad closes on the far side,
                           # next to the index finger tip (hammer grip)
                    dm = self.d['Middle']; u3 = nrm(self.n * 0.95 - dm * 0.3); u2 = nrm(-dm * 0.8 + self.n * 0.6)
                    t3 = c + ax * (ia + (tfi + tt) * 0.5) + u3 * (r + tt)
                    e.extend((P[3] - t3) * 100)
                    q = P[2] - c; qr = q - ax * (q @ ax); e.append((np.linalg.norm(qr) - (r + tt + 0.002)) * 60); e.append((1 - nrm(qr) @ u2) * 2)
                return np.array(e)
            pose['Thumb'], x = self.fit_thumb(pose, tg, x0=(0, 0, 0, 25, 30))
            out[name] = pose; nodes[name] = (c, ax, self.n)
        cyl_grip(0.016, 'grip'); cyl_grip(0.034, 'cup', wide=True)
        # hook: bag handle (a 1.2 cm bar) in the crook of fingers 2-5, thumb resting beside the index finger
        r = 0.007; pose = {}; cs = []
        for f in FING[1:]:
            j = self.fj[f]; L1 = np.linalg.norm(j[1] - j[0]); a1 = 18.0; a2 = 96.0; Rr = r + self.th[f]
            # bar centre: Rr from the first and the second finger bone, inside the crook
            p1 = L1 * np.array([np.cos(np.radians(a1)), np.sin(np.radians(a1))]); t1 = np.radians(a1); t2 = np.radians(a1 + a2)
            n1 = np.array([-np.sin(t1), np.cos(t1)]); n2 = np.array([-np.sin(t2), np.cos(t2)])
            A = np.array([n1, n2]); b = np.array([Rr, n2 @ p1 + Rr]); c2 = np.linalg.solve(A, b)
            bias = {'Index': -3, 'Middle': 0, 'Ring': 1, 'Little': 3}[f]
            pose[f] = self.curl(f, a1 + bias * 0.3, a2 + bias, 58 + bias)
            cs.append(self.to3d(f, c2))
        c = np.mean(cs, 0); c = c - ax * ((c - (self.fj['Middle'][0] + self.fj['Ring'][0]) / 2) @ ax)
        pose['Thumb'] = self.thumb(self.h['Thumb'] * np.radians(14) + self.d['Middle'] * 0, 12, 16)
        out['hook'] = pose; nodes['hook'] = (c, ax, self.n)
        # carry: a flat thing (book, folder, clipboard, phone) carried at the side: it lies against the palm and its bottom
        # edge rests on the fingers, bent like a shelf at the middle joint
        pose = {}; cs = []
        for f in FING[1:]:
            pose[f] = self.curl(f, 6, 84, 10)
            G, P = self.fk({**{g: self.curl(g, 0, 0, 0) for g in FING}, f: pose[f]})
            cs.append(P[f][1] - self.d[f] * self.th[f] + self.n * self.th[f] * 0.6)
        c = np.mean(cs, 0); c = c - ax * ((c - (self.fj['Middle'][0] + self.fj['Ring'][0]) / 2) @ ax)
        pose['Thumb'] = self.thumb(self.h['Thumb'] * np.radians(10), 8, 10)
        out['carry'] = pose; nodes['carry'] = (c, ax, self.n)
        # tray: a flat thing lying ON the open palm (phone, book being read): fingers nearly straight under it
        out['tray'] = {'Index': self.curl('Index', 8, 12, 8), 'Middle': self.curl('Middle', 9, 13, 8), 'Ring': self.curl('Ring', 10, 14, 9),
                       'Little': self.curl('Little', 12, 16, 10), 'Thumb': self.thumb(-self.h['Thumb'] * np.radians(6), 4, 6)}
        mp = (self.fj['Middle'][0] + self.fj['Ring'][0]) / 2
        nodes['tray'] = (self.W + (mp - self.W) * 0.8 + self.n * self.palm_t, ax, self.n)
        # pinch: pen / coin between the thumb pad and the index + middle finger tips, other fingers curled away
        pose = {'Index': self.curl('Index', 48, 52, 28), 'Middle': self.curl('Middle', 54, 56, 30), 'Ring': self.curl('Ring', 70, 86, 50), 'Little': self.curl('Little', 74, 88, 52)}
        G, P0 = self.fk({**pose, 'Thumb': self.thumb((0, 0, 0), 0, 0)}); gap = 0.004
        tip_i = P0['Index'][3]
        def tgp(pts):
            P = pts['Thumb']; v = P[3] - tip_i; e = [(np.linalg.norm(v) - (self.th['Index'] + tt + gap)) * 100]
            e.append(max(0, -(v @ ax)) * 100)                                     # the thumb stays on its own side
            e.append((v @ self.d['Index']) * 30)                                  # pads face each other
            for u in (0.0, 0.5):
                q = P[2] + (P[3] - P[2]) * u
                for k in (0, 1, 2): e.append(min(0, seg_dist(q, P0['Index'][k], P0['Index'][k + 1]) - (self.th['Index'] + tt) * 0.9) * 200)
            return np.array(e)
        pose['Thumb'], x = self.fit_thumb(pose, tgp, x0=(0, 0, 0, 20, 20))
        G, P1 = self.fk(pose); pin = (P1['Thumb'][3] + tip_i) / 2
        web = self.fj['Index'][0] + ax * (self.th['Index'] + 0.004) - self.n * 0.004     # the pen's upper part rests beside the index knuckle
        out['pinch'] = pose; nodes['pinch'] = (pin, ax, self.n); nodes['pinchback'] = (web, ax, self.n)
        # shake: the hand closed round another hand (a flat thing about 4.5 cm through), thumb pad down on its back
        cyl_grip(0.022, 'shake', wide=True)
        # point: index finger straight, the others curled, thumb resting on the middle finger
        pose = {'Index': self.curl('Index', 4, 6, 4), 'Middle': self.curl('Middle', 82, 98, 62), 'Ring': self.curl('Ring', 84, 100, 64), 'Little': self.curl('Little', 86, 100, 66)}
        G, P0 = self.fk({**pose, 'Thumb': self.thumb((0, 0, 0), 0, 0)}); tfm = self.th['Middle']
        def tgq(pts):
            P = pts['Thumb']; e = []
            for u in (0.3, 1.0):
                q = P[2] + (P[3] - P[2]) * u; e.append((seg_dist(q, P0['Middle'][1], P0['Middle'][2]) - (tfm + tt)) * 100)
            e.append(np.linalg.norm(P[3] - (P0['Middle'][1] * 0.5 + P0['Middle'][2] * 0.5) - nrm(P0['Middle'][1] - self.fj['Middle'][0]) * (tfm + tt)) * 30)
            for u in (0.0, 0.5, 1.0):
                q = P[2] + (P[3] - P[2]) * u
                e.append(min(0, seg_dist(q, P0['Index'][0], P0['Index'][1]) - (self.th['Index'] + tt) * 0.9) * 200)
            return np.array(e)
        pose['Thumb'], x = self.fit_thumb(pose, tgq, x0=(0, 0, 0, 30, 40))
        out['point'] = pose
        # relaxed / open / fist
        out['relaxed'] = {'Index': self.curl('Index', 12, 22, 12), 'Middle': self.curl('Middle', 17, 28, 15), 'Ring': self.curl('Ring', 22, 32, 17),
                          'Little': self.curl('Little', 27, 34, 18), 'Thumb': self.thumb(self.h['Thumb'] * np.radians(8), 8, 10)}
        out['open'] = {'Index': self.curl('Index', 2, 4, 2, 3), 'Middle': self.curl('Middle', 3, 4, 2), 'Ring': self.curl('Ring', 3, 5, 2, -3),
                       'Little': self.curl('Little', 4, 6, 3, -7), 'Thumb': self.thumb(-self.h['Thumb'] * np.radians(10), 0, 0)}
        pose = {f: self.curl(f, 84 + b, 100, 68) for f, b in (('Index', -2), ('Middle', 0), ('Ring', 1), ('Little', 2))}
        G, P0 = self.fk({**pose, 'Thumb': self.thumb((0, 0, 0), 0, 0)})
        tf = self.th['Index']
        def tgf(pts):
            P = pts['Thumb']; e = []
            for u in (0.3, 1.0):
                q = P[2] + (P[3] - P[2]) * u
                e.append((seg_dist(q, P0['Index'][1], P0['Index'][2]) - (tf + tt)) * 100)
            e.append(np.linalg.norm(P[3] - (P0['Middle'][1] * 0.6 + P0['Middle'][2] * 0.4) - nrm(P0['Middle'][1] - self.fj['Middle'][0]) * (tf + tt)) * 30)
            return np.array(e)
        pose['Thumb'], x = self.fit_thumb(pose, tgf, x0=(0, 0, 0, 30, 40))
        out['fist'] = pose
        return out, nodes
