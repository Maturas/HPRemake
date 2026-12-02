"""hog.py - "WART3.00" .HOG archive reader (HP1 PS2, Philosopher's Stone 2003).

Layout (read by SLES_520.55!0x3025e0, verified on all 75 HOGs):
  0x00 char[8] 'WART3.00'
  0x08 u32 count
  0x0C u32 names_offset      (directory-name table, then file-name table)
  0x10 u32 file_names_size
  0x14 u32 dir_names_size
  0x18 entries[count], 0x18 bytes each:
       +00 u32 data offset
       +04 u32 compressed size (0 = stored)
       +08 u32 uncompressed size
       +0C u32 hash (of the lower-case path; used for the 256-bucket lookup table built at open)
       +10 u32 offset of file name in file-name table
       +14 u32 offset of directory name in dir-name table (0 = "" root)
Compressed data = sequence of blocks: u32 payload_size, payload; each block inflates to at most 0x20000
bytes. Payload is the EA RefPack/QFS LZ bit stream without the 0x10FB header (commands 00-7F 2-byte copy,
80-BF 3-byte copy, C0-DF 4-byte copy, E0-FB literal run, FC-FF final literals).

Module: Hog(path).entries -> [Entry(name, offset, csize, usize, hash)], .read(entry|name)
CLI: ls | census | extract <outdir> | test
"""
import os, struct, sys
from collections import Counter, namedtuple

HEntry = namedtuple('HEntry', 'name offset csize usize hash')


sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from refpack import refpack


def decompress(data, usize):
    out = bytearray(); pos = 0
    while len(out) < usize and pos + 4 <= len(data):
        n, = struct.unpack_from('<I', data, pos); pos += 4
        refpack(data, pos, pos + n, out); pos += n
    if len(out) != usize: raise ValueError('size mismatch %d != %d' % (len(out), usize))
    return bytes(out)


class Hog:
    def __init__(self, path):
        self.path = path
        self.f = open(path, 'rb')
        hd = self.f.read(0x18)
        if hd[:8] != b'WART3.00': raise ValueError('not a WART3.00 HOG: %r' % hd[:8])
        self.count, noff, fsz, dsz = struct.unpack_from('<4I', hd, 8)
        tab = self.f.read(self.count * 0x18)
        self.f.seek(noff); dn = self.f.read(dsz); fn = self.f.read(fsz)
        cs = lambda b, o: b[o:b.index(b'\0', o)].decode('latin1')
        self.entries = []
        for i in range(self.count):
            off, csz, usz, h, fo, do = struct.unpack_from('<6I', tab, i * 0x18)
            self.entries.append(HEntry(cs(dn, do) + cs(fn, fo), off, csz, usz, h))
        self.by_name = {e.name.lower(): e for e in self.entries}

    def raw(self, e):
        self.f.seek(e.offset); return self.f.read(e.csize or e.usize)

    def read(self, e):
        if isinstance(e, str): e = self.by_name[e.lower()]
        d = self.raw(e)
        return decompress(d, e.usize) if e.csize else d


def main(a):
    h = Hog(a[0]); cmd = a[1] if len(a) > 1 else 'ls'
    if cmd == 'ls':
        for e in h.entries: print('%10d %9d %9d %08x %s' % (e.offset, e.csize, e.usize, e.hash, e.name))
    elif cmd == 'census':
        c, b = Counter(), Counter()
        for e in h.entries:
            x = os.path.splitext(e.name)[1].lower(); c[x] += 1; b[x] += e.usize
        print(os.path.basename(a[0]), 'entries', len(h.entries), 'unpacked bytes', sum(b.values()))
        for x, k in c.most_common(): print('  %-8s %6d %12d' % (x, k, b[x]))
    elif cmd in ('extract', 'test'):
        bad = 0
        for e in h.entries:
            try: d = h.read(e)
            except Exception as ex:
                bad += 1; print('FAIL', e.name, ex); continue
            if cmd == 'extract':
                dst = os.path.join(a[2], *e.name.split('/'))
                os.makedirs(os.path.dirname(dst), exist_ok=True)
                with open(dst, 'wb') as w: w.write(d)
        print(os.path.basename(a[0]), len(h.entries), 'entries', bad, 'failures')

if __name__ == '__main__':
    main(sys.argv[1:])
