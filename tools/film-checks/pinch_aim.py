"""pinch_aim.py - where a pinched prop's far end goes (spoon bowl, pen tip, brush), from the hand's own bones.

Measure the five points at the exact film time with polyapp_app_call:
  /touch?a=<cast>&ap=RightHand&b=<cast>&bp=RightMiddleProximal&from=T&to=T        -> hand, mid
  /touch?a=<cast>&ap=RightIndexProximal&b=<cast>&bp=RightLittleProximal&from=T&to=T -> idx, lit
  /touch?a=<cast>&ap=RightHold_pinch&b=<cast>&bp=Head&from=T&to=T                  -> pinch (a_pos), head (b_pos)
usage:  python pinch_aim.py "hx,hy,hz" "mx,my,mz" "ix,iy,iz" "lx,ly,lz" "px,py,pz" [length_m=0.095]
Prints the hand axes and, for a grid of hold "aim": [yaw, pitch] values, the far direction, its pitch and the far end's
world point. Pick the aim that puts the far end where it must be (lips, bowl, paper), then move the reach target by the
difference. Hold aims may only change ON A CUT (a change inside a shot turns the prop in the hand).
Engine rule: far = along (wrist -> middle knuckle) turned "aim"[0] deg toward the thumb, then "aim"[1] deg out of the back of
the hand (+) or into the palm (-).
"""
import math, sys


def v(s): return [float(x) for x in s.split(",")]
def sub(a, b): return [a[i] - b[i] for i in range(3)]
def add(a, b): return [a[i] + b[i] for i in range(3)]
def mul(a, k): return [x * k for x in a]
def dot(a, b): return sum(a[i] * b[i] for i in range(3))
def cross(a, b): return [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]]
def nrm(a): l = math.sqrt(dot(a, a)); return [x / l for x in a]
def rot(vv, n, deg):
    t = math.radians(deg); n = nrm(n)
    return add(add(mul(vv, math.cos(t)), mul(cross(n, vv), math.sin(t))), mul(n, dot(n, vv) * (1 - math.cos(t))))


hand, mid, idx, lit, pinch = [v(s) for s in sys.argv[1:6]]
L = float(sys.argv[6]) if len(sys.argv) > 6 else 0.095
along = nrm(sub(mid, hand)); ac = sub(idx, lit); ac = nrm(sub(ac, mul(along, dot(ac, along)))); pn = nrm(cross(along, ac))
print("along", [round(x, 2) for x in along], "pitch", round(math.degrees(math.asin(along[1])), 1))
print("across", [round(x, 2) for x in ac], " palm normal", [round(x, 2) for x in pn])
for yaw in [0, 20, 40, 60]:
    for pitch in [-60, -40, -20, 0, 20]:
        far = rot(along, pn, yaw); far = rot(far, cross(pn, far), pitch)
        end = add(pinch, mul(far, L))
        print(f"aim[{yaw},{pitch}] far {[round(x, 2) for x in far]} pitch {round(math.degrees(math.asin(far[1])))} end {[round(x, 3) for x in end]}")
