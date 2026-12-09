import json, struct, numpy as np
CT = {5120: 'b', 5121: 'B', 5122: 'h', 5123: 'H', 5125: 'I', 5126: 'f'}
NC = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}
class Glb:
    def __init__(self, path):
        d = open(path, 'rb').read()
        jl = struct.unpack_from('<I', d, 12)[0]
        self.j = json.loads(d[20:20 + jl])
        o = 20 + jl
        bl = struct.unpack_from('<I', d, o)[0]
        self.bin = bytearray(d[o + 8:o + 8 + bl])
    def acc(self, i):
        a = self.j['accessors'][i]; bv = self.j['bufferViews'][a['bufferView']]
        n = NC[a['type']]; dt = np.dtype('<' + CT[a['componentType']])
        off = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        st = bv.get('byteStride', 0)
        if st and st != dt.itemsize * n:
            raw = np.frombuffer(self.bin, np.uint8, st * a['count'], off).reshape(a['count'], st)[:, :dt.itemsize * n]
            return np.frombuffer(raw.tobytes(), dt).reshape(a['count'], n).copy()
        return np.frombuffer(self.bin, dt, a['count'] * n, off).reshape(a['count'], n).copy()
    def put(self, i, arr):
        a = self.j['accessors'][i]; bv = self.j['bufferViews'][a['bufferView']]
        dt = np.dtype('<' + CT[a['componentType']]); off = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        b = np.asarray(arr, dt).tobytes(); assert not bv.get('byteStride')
        self.bin[off:off + len(b)] = b
    def add(self, arr, ct, typ):
        dt = np.dtype('<' + CT[ct]); b = np.asarray(arr, dt).tobytes()
        while len(self.bin) % 4: self.bin.append(0)
        self.j['bufferViews'].append({'buffer': 0, 'byteOffset': len(self.bin), 'byteLength': len(b)})
        self.bin += b
        self.j['accessors'].append({'bufferView': len(self.j['bufferViews']) - 1, 'componentType': ct, 'count': len(arr), 'type': typ})
        return len(self.j['accessors']) - 1
    def world(self):
        ns = self.j['nodes']; par = {}
        for i, n in enumerate(ns):
            for c in n.get('children', []): par[c] = i
        def loc(n):
            if 'matrix' in n: return np.array(n['matrix'], float).reshape(4, 4).T
            m = np.eye(4)
            if 'rotation' in n:
                x, y, z, w = n['rotation']
                m[:3, :3] = [[1-2*(y*y+z*z), 2*(x*y-z*w), 2*(x*z+y*w)], [2*(x*y+z*w), 1-2*(x*x+z*z), 2*(y*z-x*w)], [2*(x*z-y*w), 2*(y*z+x*w), 1-2*(x*x+y*y)]]
            if 'scale' in n: m[:3, :3] = m[:3, :3] * np.array(n['scale'])
            if 'translation' in n: m[:3, 3] = n['translation']
            return m
        W = [None] * len(ns)
        def w(i):
            if W[i] is None: W[i] = (w(par[i]) @ loc(ns[i])) if i in par else loc(ns[i])
            return W[i]
        for i in range(len(ns)): w(i)
        return W, par
    def write(self, path):
        while len(self.bin) % 4: self.bin.append(0)
        self.j['buffers'] = [{'byteLength': len(self.bin)}]
        js = json.dumps(self.j, separators=(',', ':')).encode()
        while len(js) % 4: js += b' '
        with open(path, 'wb') as f:
            f.write(struct.pack('<III', 0x46546C67, 2, 28 + len(js) + len(self.bin)))
            f.write(struct.pack('<II', len(js), 0x4E4F534A)); f.write(js)
            f.write(struct.pack('<II', len(self.bin), 0x004E4942)); f.write(self.bin)
