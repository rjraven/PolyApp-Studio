"""PolyApp (Unity): make a new clip with NVIDIA MotionBricks between key poses taken from the character's own clips.
usage: python polyapp_mb.py request.json            (the app writes the request and reads the result)

request = {
  "glb": "<character model.glb>",            rest = identity, A-pose (Noa)
  "motions": ["<motions*.json>", ...],        every clip file of the character (Polybox clip format, 22 bones)
  "onnx": "<mmm_v6_soma_fp32.onnx>",          NVIDIA MotionBricks SOMA model (758 MB)
  "out": "<result .json>",                    written as {"fps":30, "bones":[...], "clips": {name: clip}}
  "name": "mb_my_move", "about": "text", "loop": false,
  "segments": [ {"clip": "ual_idle", "from": 0, "to": 0.4, "forward": 0, "side": 0}, ... ],
  "return": true,                             end on the first segment's pose again (MotionBricks makes the way back)
  "transition": "normal"                      short | normal | long
}
The first segment plays as given (it needs at least 4 frames). For every later segment MotionBricks generates the motion
from the end of what came before into the segment's first frames, then the segment plays. forward / side shift a segment
in model metres (to step forward into a punch). Output is sanitized like the Polybox library (twist limits, floor fix).
Prints "PROGRESS i n text" lines and "DONE <out>" or "ERROR <text>".
Licences: model = NVIDIA Open Model Agreement (commercial OK); code Apache-2.0 (github.com/NVlabs/motionbricks)."""
import os, sys, json, time


def main():
    req = json.load(open(sys.argv[1], encoding='utf-8'))
    os.environ['MB_GLB'] = req['glb']
    os.environ['MB_ONNX'] = req['onnx']
    if not os.path.isfile(req['onnx']):
        raise RuntimeError('MotionBricks model not found: ' + req['onnx'])
    here = os.path.dirname(os.path.abspath(__file__))
    sys.path.insert(0, here)
    print('PROGRESS 0 1 loading', flush=True)
    import numpy as np
    import lib, rig, soma
    clips = {}
    for f in req['motions']:
        try:
            d = json.load(open(f, encoding='utf-8'))
        except Exception as e:
            print('note: skipped', f, e, flush=True); continue
        if d.get('bones') != rig.PB:  # only clips in the standard 22-bone order
            print('note: skipped (other bone list)', f, flush=True); continue
        for k, v in d.get('clips', {}).items():
            if v.get('q') and k not in clips: clips[k] = v
    lib.D = {'clips': clips}
    if 'ual_idle' not in clips and 'idle' in clips: clips['ual_idle'] = clips['idle']  # floor reference for sanitize
    low = {k.lower(): k for k in clips}

    def seg_frames(s):
        name = low.get(str(s['clip']).lower())
        if not name: raise RuntimeError('clip not found: ' + str(s['clip']))
        n = lib.nfr(name)
        a = int(round(float(s.get('from', 0)) * 30)); b = s.get('to', -1)
        b = n if b is None or float(b) < 0 else int(round(float(b) * 30)) + 1
        a = max(0, min(a, n - 1)); b = max(a + 1, min(b, n))
        sh = (float(s.get('side', 0)), 0.0, float(s.get('forward', 0)))
        return lib.frames(name, a, b, sh)

    segs = req.get('segments') or []
    if len(segs) < 2: raise RuntimeError('need at least 2 segments (a start pose and a target)')
    tok = {'short': range(8, 10), 'normal': range(8, 12), 'long': range(10, 14)}.get(req.get('transition', 'normal'), range(8, 12))
    start = seg_frames(segs[0])
    while len(start) < 4: start.append(start[-1])
    keys = [seg_frames(s) for s in segs[1:]]
    if req.get('return', False): keys.append(start[:5])
    seq = list(start); total = len(keys)
    for i, seg in enumerate(keys):
        print('PROGRESS', i + 1, total + 1, 'generating', flush=True)
        t0 = time.time()
        g, nt = lib.gen(seq[-4:], seg[:min(4, len(seg))], tok)
        seq += g[1:] + seg[1:]
        print('note: transition', i + 1, 'tokens', nt, 'in', round(time.time() - t0, 1), 's', flush=True)
    if req.get('loop'): seq = lib.smooth_hips_xz(seq)
    seq, lift = lib.sanitize(seq)
    src = lib.SRC + (' - ' + req['about'] if req.get('about') else '')
    clip = lib.to_clip(seq, src, bool(req.get('loop')))
    name = req.get('name') or 'mb_new'
    json.dump({'fps': 30, 'bones': rig.PB, 'clips': {name: clip}}, open(req['out'], 'w', encoding='utf-8'), separators=(',', ':'))
    print('PROGRESS', total + 1, total + 1, 'done', flush=True)
    print('note:', name, len(seq), 'frames', clip['dur'], 's, floor lift', round(lift * 100, 1), 'cm', flush=True)
    print('DONE', req['out'], flush=True)


if __name__ == '__main__':
    try:
        main()
    except Exception as e:
        import traceback; traceback.print_exc()
        print('ERROR', e, flush=True); sys.exit(1)
