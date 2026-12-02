"""hp2_snd_probe.py <file.mus> [n] - list the first n EA stream blocks (SCHl/SCCl/SCDl/SCLl/SCEl) of a .mus."""
import struct, sys
d = open(sys.argv[1], 'rb').read(); n = int(sys.argv[2]) if len(sys.argv) > 2 else 30
p = 0; k = 0
while p < len(d) and k < n:
    tag = d[p:p + 4]; size, = struct.unpack_from('<I', d, p + 4)
    if tag[:2] != b'SC' or size < 8:
        q = d.find(b'SCHl', p + 1); print('%08x  pad/garbage %r -> next SCHl %08x' % (p, tag, q)); 
        if q < 0: break
        p = q; continue
    print('%08x %s size %6x  %s' % (p, tag.decode(), size, d[p + 8:p + 28].hex(' ')))
    p += size; k += 1
