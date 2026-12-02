"""hp2_loc.py <strings.loc> [<strings.lup>] [--dump out.txt] - EA 'LOCH' string table.
LOCH: 'LOCH', u32 header size (0x14), u32 0, u32 language count, u32 offset[language] -> LOCL block
LOCL: 'LOCL', u32 block size, u32 0, u32 string count, u32 offset[count] (from LOCL start), strings back to back with no terminator
      (string k ends where string k+1 starts; the last one ends at the block end)
.lup: u32 count, then count * u32 name hashes (ascending) and count * u32 string indices (verified below)."""
import struct, sys
d = open(sys.argv[1], 'rb').read()
assert d[:4] == b'LOCH'
hs, z, nl = struct.unpack_from('<III', d, 4)
print('LOCH header size', hs, 'languages', nl)
for li in range(nl):
    o, = struct.unpack_from('<I', d, 16 + 4 * li)
    assert d[o:o + 4] == b'LOCL'
    size, z, n = struct.unpack_from('<III', d, o + 4)
    offs = struct.unpack_from('<%dI' % n, d, o + 16)
    strs = []
    for k in range(n):
        e = o + (offs[k + 1] if k + 1 < n else size); strs.append(d[o + offs[k]:e])
    hi = sum(1 for s in strs if any(c >= 0x80 for c in s))
    print('language %d: LOCL @0x%x size %d strings %d, empty %d, with bytes >= 0x80: %d, total chars %d, longest %d' % (li, o, size, n, sum(1 for s in strs if not s), hi, sum(map(len, strs)), max(map(len, strs))))
    print('offsets ascending:', all(offs[i] <= offs[i + 1] for i in range(n - 1)), ' first string offset', offs[0], '= 16 + 4*count:', offs[0] == 16 + 4 * n)
    if '--dump' in sys.argv:
        with open(sys.argv[sys.argv.index('--dump') + 1], 'w', encoding='utf8') as w:
            for k, s in enumerate(strs): w.write('%d\t%s\n' % (k, s.decode('latin1').replace('\n', '\n')))
if len(sys.argv) > 2 and not sys.argv[2].startswith('--'):
    l = open(sys.argv[2], 'rb').read(); n, = struct.unpack_from('<I', l, 0)
    print('lup: size', len(l), 'count', n, '(size-4)/count = %.3f' % ((len(l) - 4) / n))
    h = struct.unpack_from('<%dI' % n, l, 4); print('  hashes ascending:', all(h[i] <= h[i + 1] for i in range(n - 1)))
    rest = l[4 + 4 * n:]; print('  remaining bytes', len(rest), rest[:32].hex(' '))
