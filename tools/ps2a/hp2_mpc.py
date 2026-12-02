"""hp2_mpc.py <file.mpc> [out.m2v] - EA .mpc movie: chunk list ('MPCh' header chunk, then data chunks: char[4] tag,
u32 LE size incl. the 8-byte chunk header), MPEG video sequence header (size, frame-rate code), picture count
(00 00 01 00 start codes) and duration; optionally writes the de-chunked video elementary stream."""
import struct, sys
from collections import Counter
d = open(sys.argv[1], 'rb').read()
p = 0; aud = None; asmp = 0; abytes = 0; tags = Counter(); es = bytearray(); first = []
while p + 8 <= len(d):
    tag = d[p:p + 4]; size, = struct.unpack_from('<I', d, p + 4)
    if size < 8 or not tag.isalnum(): print('stop at %x tag %r size %x' % (p, tag, size)); break
    tags[tag.decode()] += 1
    if len(first) < 6: first.append((hex(p), tag.decode(), size, d[p + 8:p + 20].hex(' ')))
    if tag == b'MPCh': es += d[p + 8:p + size]
    elif tag == b'SCHl': aud = d[p + 8:p + size]
    elif tag == b'SCDl': asmp += struct.unpack_from('<I', d, p + 8)[0]; abytes += size - 20
    p += size
print('size', len(d), 'chunks', dict(tags)); [print('  ', f) for f in first]
i = es.find(b'\x00\x00\x01\xb3')
w = (es[i + 4] << 4) | (es[i + 5] >> 4); h = ((es[i + 5] & 15) << 8) | es[i + 6]; fr = es[i + 7] & 15; ar = es[i + 7] >> 4
rate = {1: 23.976, 2: 24, 3: 25, 4: 29.97, 5: 30, 6: 50, 7: 59.94, 8: 60}.get(fr)
pics = es.count(b'\x00\x00\x01\x00'); seqs = es.count(b'\x00\x00\x01\xb3'); gops = es.count(b'\x00\x00\x01\xb8')
mpeg2 = b'\x00\x00\x01\xb5' in es
audio = any(es.count(bytes([0, 0, 1, c])) for c in range(0xc0, 0xe0)), es.count(b'\x00\x00\x01\xba')
print('video %dx%d aspect code %d frame-rate code %d (%s fps) MPEG-%d  pictures %d  seq hdrs %d  GOPs %d  duration %.2f s' % (w, h, ar, fr, rate, 2 if mpeg2 else 1, pics, seqs, gops, pics / rate))
print('interleaved EA SCHl audio:', 'none' if aud is None else 'PT header %s, %d samples in SCDl blocks (%.2f s at 22050 Hz), %d payload bytes' % (aud.hex(' '), asmp, asmp / 22050, abytes))
if len(sys.argv) > 2: open(sys.argv[2], 'wb').write(es)
