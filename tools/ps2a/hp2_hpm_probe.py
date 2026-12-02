"""hp2_hpm_probe.py <file.hpm> - print HPML header words, the packet chain in the geometry area, VIF command histogram."""
import struct, sys, os
from collections import Counter
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp2_vif
d = open(sys.argv[1], 'rb').read()
print('size', len(d), 'hdr', struct.unpack_from('<4sHHHHI', d, 0))
end = struct.unpack_from('<I', d, 12)[0]
p = 0x10; k = 0; hist = Counter(); addrs = Counter(); ids = Counter()
while p < end:
    qwc, flags, addr = struct.unpack_from('<HHI', d, p)
    ids[(flags, addr != 0)] += 1
    if k < 6: print('  packet @%06x qwc %04x flags %04x addr %08x' % (p, qwc, flags, addr))
    if qwc == 0: print('  zero qwc @%x' % p); break
    for o, cmd, num, imm, pay, ln, txt in hp2_vif.walk(d, p + 8, p + qwc * 16):
        key = txt.split(' num')[0] if txt.startswith('UNPACK') else txt.split(' ')[0]
        hist[key] += 1
        if txt.startswith('UNPACK'): addrs[(key, 'usn' if imm & 0x4000 else 'sgn')] += 1
        if 'UNKNOWN' in txt: print('   UNKNOWN at %x: %s' % (o, txt))
    p += qwc * 16; k += 1
print('packets', k, 'end', hex(p), 'expected', hex(end), ids)
for h, v in hist.most_common(): print('   %6d %s' % (v, h))
print(addrs)
