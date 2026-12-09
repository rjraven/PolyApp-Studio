# usage: python fkcheck.py <doll model.glb> <motions-vr.json> <clip> [clip ...]  -> joint heights (m) of frame 0 of each clip
import json, struct, sys, numpy as np
from scipy.spatial.transform import Rotation as R
G=None
f=open(sys.argv[1],'rb'); f.read(12); n,_=struct.unpack('<II',f.read(8)); G=json.loads(f.read(n))
nodes=G['nodes']; par={}
for i,x in enumerate(nodes):
    for c in x.get('children',[]): par[c]=i
ni={x['name']:i for i,x in enumerate(nodes)}
M=json.load(open(sys.argv[2])); B=M['bones']
def fk(clip, fr):
    c=M['clips'][clip]; q=np.array(c['q'][fr]).reshape(-1,4); h=np.array(c['hips'][fr])
    out={}
    def w(b):
        if b in out: return out[b]
        i=ni[b]; off=np.array(nodes[i].get('translation',[0,0,0]),float); rot=R.from_quat(q[B.index(b)]) if b in B else R.identity()
        p=nodes[par[i]]['name'] if i in par else None
        if b=='Hips': out[b]=(rot, off+h)
        elif p in ni and (p in B or p=='Hips'): Rp,pp=w(p); out[b]=(Rp*rot, pp+Rp.apply(off))
        else: out[b]=(rot,off)
        return out[b]
    for b in B: w(b)
    for b in ('LeftHand','RightHand','LeftToes','RightToes'):
        pass
    return {b:np.round(out[b][1],3) for b in B}
for clip in sys.argv[3:]:
    p=fk(clip,0); print(clip); print('  ', {k:tuple(v) for k,v in p.items() if k in ('Hips','Head','Neck','LeftUpperArm','LeftLowerArm','LeftHand','RightHand','LeftLowerLeg','LeftFoot','LeftToes','RightFoot','RightLowerLeg','UpperChest')})
    print('   min y', min(v[1] for v in p.values()), [k for k,v in p.items() if v[1]<0.03])
