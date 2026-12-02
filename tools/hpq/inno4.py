"""Minimal Inno Setup 4.0.x reader (non-solid, zlib chunks) for the HPQ PC installer (SETUP.EXE, 'Inno Setup Setup Data (4.0.5)').
Loader table 'rDlPtS05' at EOF-40: {TotalSize, OffsetEXE, CompSizeEXE, UncompSizeEXE, CRCEXE, Offset0, Offset1}.
Offset0: 64-byte ID, then two blocks {u32 crc, u32 csize, u32 usize, csize bytes in 4096-byte pieces each preceded by u32 crc} (zlib):
  block 0 = header + entries (file entries carry dest name, components, MinVersion 10 B, OnlyBelow 10 B, i32 location index)
  block 1 = 57-byte location entries {u32 firstSlice, u32 lastSlice, i64 start, u32 ?, i64 origSize, i64 compSize, u32 crc32, FILETIME, u32 verMS, u32 verLS, u8 flags}
Each file = 'zlb\x1a' + zlib stream at Offset1 + start. CRC32 checked.
Usage: python -I inno4.py <SETUP.EXE> <outdir>      (writes files under outdir, plus inno_files.tsv)
"""
import struct, zlib, sys, os, re
exe, out = sys.argv[1:3]
d = open(exe, 'rb').read()
t = d.rfind(b'rDlPtS')
_, _, _, _, _, off0, off1 = struct.unpack_from('<7I', d, t + 12)
off = off0 + 64; blocks = []
for k in range(2):
    crc, csize, usize = struct.unpack_from('<3I', d, off); off += 12
    raw = b''; left = csize
    while left > 0:
        n = min(4096, left); raw += d[off + 4:off + 4 + n]; off += 4 + n; left -= n
    blocks.append(zlib.decompress(raw))
hdr, loc = blocks
pat = b'\x00\x00\x00\x04\x00\x00\x00\x04'   # MinVersion Win 4.0 / NT 4.0
names = {}; rows = []
for m in re.finditer(rb'\{app\}\x5c[\x20-\x7e]+', hdr):
    p = hdr.find(pat, m.end())
    li = struct.unpack_from('<i', hdr, p + 20)[0]
    comp = re.search(rb'(engfiles,rusfiles|engfiles|rusfiles)', hdr[m.end():p])
    n = m.group().decode()[6:]
    rows.append('%d\t%s\t%s' % (li, n, comp.group().decode() if comp else ''))
    if comp and li >= 0: names.setdefault(li, n)
bad = 0; nloc = len(loc) // 57
for i in range(nloc):
    r = loc[i * 57:(i + 1) * 57]
    start = struct.unpack_from('<q', r, 8)[0]; osz, csz = struct.unpack_from('<qq', r, 20); crc = struct.unpack_from('<I', r, 36)[0]
    assert d[off1 + start:off1 + start + 4] == b'zlb\x1a', i
    data = zlib.decompress(d[off1 + start + 4:off1 + start + 4 + csz])
    if len(data) != osz or zlib.crc32(data) & 0xffffffff != crc: bad += 1
    p = os.path.join(out, *names.get(i, '_loc%03d.bin' % i).split(chr(92)))
    os.makedirs(os.path.dirname(p), exist_ok=True); open(p, 'wb').write(data)
open(os.path.join(out, 'inno_files.tsv'), 'w').write('\n'.join(rows))
print(nloc, 'files,', bad, 'CRC/size failures')
