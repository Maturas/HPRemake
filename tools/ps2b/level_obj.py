"""level_obj.py <SGEO dir> <out.obj> - HP3 PS2 level geometry: every SGEO asset of one package (one vizcell)
is a u32 size + PS2 VIF1 stream of the same draw batches as the HPML models (UNPACK V3-32 positions, S-8
strip flags, V2-16 UV, ...). Reuses tools/ps2a/hp2_hpm.py (read-only import) for the batch walker."""
import os, sys
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(os.path.dirname(here), 'ps2a'))
import hp2_hpm
src, out = sys.argv[1], sys.argv[2]
nv = nt = nb = nf = 0; base = 1; nocover = 0
with open(out, 'w') as w:
    for f in sorted(os.listdir(src)):
        d = open(os.path.join(src, f), 'rb').read(); nf += 1
        bs = hp2_hpm.batches(d, len(d))
        w.write('g %s\n' % f[:80])
        for b in bs:
            for x, y, z in b['pos']: w.write('v %.4f %.4f %.4f\n' % (x, y, z))
            for a, c, e in hp2_hpm.tris(b):
                w.write('f %d %d %d\n' % (base + a, base + c, base + e)); nt += 1
            nocover += b['flags'] is None
            base += b['n']; nv += b['n']; nb += 1
print('assets', nf, 'batches', nb, 'vertices', nv, 'triangles', nt, 'batches without strip flags', nocover)
