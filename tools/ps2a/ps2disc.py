"""ps2disc.py - read-only ISO9660 reader for PS2 disc images (2048-byte sectors), with UDF detection.

Usable as a module:
    from ps2disc import Disc
    d = Disc(path)                 # opens read-only
    d.pvd                          # dict: volume_id, system_id, creation, blocks, ...
    for e in d.walk(): ...         # Entry(path, lba, size, is_dir, date, extents)
    d.read('/SYSTEM.CNF')          # bytes
    f = d.open('/DATA/BIG.DAT')    # seekable file-like view straight into the image (no copy)
    d.extract_all(outdir, skip=lambda e: e.size > 1<<30)
CLI:
    python -I ps2disc.py <iso> ls
    python -I ps2disc.py <iso> info
    python -I ps2disc.py <iso> extract <outdir> [--max-size BYTES]
    python -I ps2disc.py <iso> cat <path> > file

PS2 DVDs are ISO9660 + UDF 1.02 bridge discs; both describe the same extents, so the ISO9660 tree is
authoritative here. UDF presence (NSR02/NSR03 in the volume recognition sequence) is reported by info.
Files larger than 4 GiB-1 use ISO9660 multi-extent records (flag 0x80); they are merged.
"""
import io, os, struct, sys
from collections import namedtuple

SECTOR = 2048
Entry = namedtuple('Entry', 'path lba size is_dir date extents')


class _View(io.RawIOBase):
    """Seekable read-only window (list of (offset,size) extents) over the image file."""
    def __init__(self, fh, extents):
        self.fh, self.ext = fh, extents
        self.size = sum(s for _, s in extents)
        self.pos = 0
    def readable(self): return True
    def seekable(self): return True
    def tell(self): return self.pos
    def seek(self, off, whence=0):
        self.pos = off if whence == 0 else self.pos + off if whence == 1 else self.size + off
        return self.pos
    def read(self, n=-1):
        if n is None or n < 0 or self.pos + n > self.size:
            n = max(0, self.size - self.pos)
        out, pos, base = [], self.pos, 0
        for off, sz in self.ext:
            if n <= 0: break
            if pos < base + sz:
                rel = pos - base
                take = min(n, sz - rel)
                self.fh.seek(off + rel)
                out.append(self.fh.read(take))
                pos += take; n -= take
            base += sz
        self.pos = pos
        return b''.join(out)


class Disc:
    def __init__(self, path):
        self.path = path
        self.fh = open(path, 'rb')
        self.fh.seek(0, 2); self.image_size = self.fh.tell()
        self.pvd = self._read_pvd()
        self._entries = None

    def sector(self, lba, n=1):
        self.fh.seek(lba * SECTOR)
        return self.fh.read(n * SECTOR)

    def _read_pvd(self):
        info = {'udf': False, 'descriptors': []}
        lba = 16
        pvd = None
        while lba < 64:
            s = self.sector(lba)
            ident = s[1:6]
            if ident == b'CD001':
                info['descriptors'].append(('CD001', s[0]))
                if s[0] == 1 and pvd is None: pvd = s
            elif ident in (b'BEA01', b'NSR02', b'NSR03', b'TEA01'):
                info['descriptors'].append((ident.decode(), s[0]))
                if ident.startswith(b'NSR'): info['udf'] = ident.decode()
            else:
                break
            lba += 1
        if pvd is None: raise ValueError('no ISO9660 primary volume descriptor')
        t = lambda b: b.decode('ascii', 'replace').rstrip()
        info.update(system_id=t(pvd[8:40]), volume_id=t(pvd[40:72]),
                    blocks=struct.unpack_from('<I', pvd, 80)[0],
                    block_size=struct.unpack_from('<H', pvd, 128)[0],
                    volume_set=t(pvd[190:318]), publisher=t(pvd[318:446]), preparer=t(pvd[446:574]),
                    application=t(pvd[574:702]), creation=t(pvd[813:829]), modification=t(pvd[830:846]))
        self._root = pvd[156:190]
        return info

    def _dir(self, lba, size, prefix):
        data = self.sector(lba, (size + SECTOR - 1) // SECTOR)
        pos = 0
        pending = None
        while pos < size:
            ln = data[pos]
            if ln == 0:                      # records never straddle sectors
                pos = (pos // SECTOR + 1) * SECTOR
                continue
            r = data[pos:pos + ln]; pos += ln
            xlba, xsize = struct.unpack_from('<I', r, 2)[0], struct.unpack_from('<I', r, 10)[0]
            y, mo, dd, hh, mi, ss = r[18:24]
            flags, nl = r[25], r[32]
            name = r[33:33 + nl]
            if name in (b'\x00', b'\x01'): continue
            name = name.decode('ascii', 'replace')
            if not flags & 2 and ';' in name: name = name.split(';')[0]
            date = '%04d-%02d-%02d %02d:%02d:%02d' % (1900 + y, mo, dd, hh, mi, ss)
            p = prefix + '/' + name
            if pending and pending[0] == p:
                pending[1].append((xlba * SECTOR, xsize))
            else:
                pending = [p, [(xlba * SECTOR, xsize)], xlba, bool(flags & 2), date]
            if flags & 0x80: continue        # more extents follow
            path, ext, l0, isdir, dt = pending; pending = None
            yield Entry(path, l0, sum(s for _, s in ext), isdir, dt, tuple(ext))
            if isdir:
                yield from self._dir(l0, ext[0][1], path)

    def walk(self):
        if self._entries is None:
            lba, size = struct.unpack_from('<I', self._root, 2)[0], struct.unpack_from('<I', self._root, 10)[0]
            self._entries = list(self._dir(lba, size, ''))
        return self._entries

    def files(self):
        return [e for e in self.walk() if not e.is_dir]

    def find(self, path):
        p = path.upper()
        if not p.startswith('/'): p = '/' + p
        for e in self.walk():
            if e.path.upper() == p: return e
        raise FileNotFoundError(path)

    def open(self, path):
        e = path if isinstance(path, Entry) else self.find(path)
        return _View(self.fh, e.extents)

    def read(self, path, offset=0, size=-1):
        v = self.open(path); v.seek(offset); return v.read(size)

    def extract(self, e, outdir, chunk=1 << 24):
        dst = os.path.join(outdir, *e.path.strip('/').split('/'))
        os.makedirs(os.path.dirname(dst) or '.', exist_ok=True)
        if os.path.exists(dst) and os.path.getsize(dst) == e.size: return dst
        v = self.open(e)
        with open(dst, 'wb') as o:
            while True:
                b = v.read(chunk)
                if not b: break
                o.write(b)
        return dst

    def extract_all(self, outdir, skip=None):
        n = 0
        for e in self.files():
            if skip and skip(e): continue
            self.extract(e, outdir); n += 1
        return n


def main(a):
    d = Disc(a[0]); cmd = a[1] if len(a) > 1 else 'ls'
    if cmd == 'info':
        print('image bytes', d.image_size, 'sectors', d.image_size // SECTOR)
        for k, v in d.pvd.items(): print('%-13s %r' % (k, v))
        fs = d.files(); print('files', len(fs), 'dirs', len(d.walk()) - len(fs), 'file bytes', sum(e.size for e in fs))
    elif cmd == 'ls':
        for e in d.walk():
            print('%10d %12d %s %s%s' % (e.lba, e.size, e.date, e.path, '/' if e.is_dir else ''))
    elif cmd == 'extract':
        mx = int(a[a.index('--max-size') + 1]) if '--max-size' in a else None
        n = d.extract_all(a[2], skip=(lambda e: e.size > mx) if mx else None)
        print('extracted', n, 'files')
    elif cmd == 'cat':
        sys.stdout.buffer.write(d.read(a[2]))


if __name__ == '__main__':
    main(sys.argv[1:])
