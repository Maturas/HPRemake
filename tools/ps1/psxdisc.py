"""Raw-sector ISO9660 / CD-XA reader for PS1 disc images (2352-byte sectors, Mode 2).

Usage:
  python -I psxdisc.py list  <image.bin>
  python -I psxdisc.py extract <image.bin> <outdir>

Form 1 files are extracted as 2048-byte user data. Files whose XA attribute marks them as
Mode 2 Form 2 / interleaved (STR, XA) are extracted as raw 2336-byte sectors (subheader + data,
i.e. sector bytes 16..2352) so the subheaders (file/channel/submode/coding) survive.
A listing (tree.tsv: path, lba, size, xa_attr, kind, sectors) is written next to the tree.
"""
import os, struct, sys

SECTOR = 2352


class Disc:
    def __init__(self, path):
        self.f = open(path, 'rb')
        self.size = os.path.getsize(path)
        self.nsec = self.size // SECTOR
        self.pvd = self.user(16)
        assert self.pvd[1:6] == b'CD001', 'no ISO9660 PVD'

    def raw(self, lba):
        self.f.seek(lba * SECTOR)
        return self.f.read(SECTOR)

    def user(self, lba, n=1):
        """n Form-1 sectors of 2048 bytes user data."""
        out = bytearray()
        self.f.seek(lba * SECTOR)
        for _ in range(n):
            s = self.f.read(SECTOR)
            out += s[24:24 + 2048]
        return bytes(out)

    def subheader(self, lba):
        s = self.raw(lba)
        return s[16:20]  # file, channel, submode, coding

    def volume(self):
        p = self.pvd
        return {
            'system_id': p[8:40].decode('ascii', 'replace').strip(),
            'volume_id': p[40:72].decode('ascii', 'replace').strip(),
            'volume_space': struct.unpack_from('<I', p, 80)[0],
            'volume_set': p[190:318].decode('ascii', 'replace').strip(),
            'publisher': p[318:446].decode('ascii', 'replace').strip(),
            'preparer': p[446:574].decode('ascii', 'replace').strip(),
            'application': p[574:702].decode('ascii', 'replace').strip(),
            'created': p[813:830].decode('ascii', 'replace'),
            'modified': p[830:847].decode('ascii', 'replace'),
        }

    def readdir(self, lba, size):
        data = self.user(lba, (size + 2047) // 2048)
        pos = 0
        while pos < size:
            ln = data[pos]
            if ln == 0:
                pos = (pos // 2048 + 1) * 2048
                continue
            rec = data[pos:pos + ln]
            pos += ln
            ext_lba, ext_size = struct.unpack_from('<I4xI', rec, 2)
            date = rec[18:25]
            flags = rec[25]
            nlen = rec[32]
            name = rec[33:33 + nlen]
            su = 33 + nlen + (1 - nlen % 2)
            xa = None
            sysuse = rec[su:]
            if len(sysuse) >= 14 and sysuse[6:8] == b'XA':
                xa = struct.unpack_from('>H', sysuse, 4)[0]
            if name in (b'\x00', b'\x01'):
                continue
            nm = name.decode('ascii', 'replace').split(';')[0]
            yield {'name': nm, 'lba': ext_lba, 'size': ext_size, 'dir': bool(flags & 2), 'xa': xa,
                   'date': '%04d-%02d-%02d %02d:%02d:%02d' % (1900 + date[0], date[1], date[2], date[3], date[4], date[5])}

    def walk(self):
        root = self.pvd[156:190]
        lba, size = struct.unpack_from('<I4xI', root, 2)
        stack = [('', lba, size)]
        while stack:
            path, lba, size = stack.pop()
            for e in self.readdir(lba, size):
                p = path + '/' + e['name']
                e['path'] = p
                if e['dir']:
                    stack.append((p, e['lba'], e['size']))
                yield e

    def kind(self, e):
        """'form1' or 'xa' (mode2 form2 / interleaved / CDDA-flag)."""
        xa = e['xa'] or 0
        if xa & 0x1000 or xa & 0x2000 or xa & 0x4000:  # form2, interleaved, cdda
            return 'xa'
        # check first sector submode anyway
        if e['size'] and not e['dir']:
            sh = self.subheader(e['lba'])
            if sh[2] & 0x20:
                return 'xa'
        return 'form1'

    def nsectors(self, e):
        return (e['size'] + 2047) // 2048

    def read_file(self, e):
        if self.kind(e) == 'xa':
            n = self.nsectors(e)
            out = bytearray()
            self.f.seek(e['lba'] * SECTOR)
            for _ in range(n):
                out += self.f.read(SECTOR)[16:]
            return bytes(out)
        return self.user(e['lba'], self.nsectors(e))[:e['size']]

    def find(self, path):
        for e in self.walk():
            if e['path'].upper() == path.upper():
                return e


def main():
    cmd, img = sys.argv[1], sys.argv[2]
    d = Disc(img)
    if cmd == 'list':
        print(d.volume(), d.nsec, 'sectors')
        for e in sorted(d.walk(), key=lambda e: e['lba']):
            print('%-40s lba=%7d size=%10d xa=%s %s %s' % (e['path'] + ('/' if e['dir'] else ''), e['lba'], e['size'],
                  '%04X' % e['xa'] if e['xa'] is not None else '-', d.kind(e) if not e['dir'] else 'dir', e['date']))
    elif cmd == 'extract':
        out = sys.argv[3]
        os.makedirs(out, exist_ok=True)
        rows = []
        for e in sorted(d.walk(), key=lambda e: e['lba']):
            dst = os.path.join(out, e['path'].lstrip('/'))
            if e['dir']:
                os.makedirs(dst, exist_ok=True)
                continue
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            k = d.kind(e)
            with open(dst, 'wb') as f:
                if k == 'xa':
                    d.f.seek(e['lba'] * SECTOR)
                    for _ in range(d.nsectors(e)):
                        f.write(d.f.read(SECTOR)[16:])
                else:
                    f.write(d.read_file(e))
            rows.append('%s\t%d\t%d\t%s\t%s\t%d\t%s' % (e['path'], e['lba'], e['size'],
                        '%04X' % e['xa'] if e['xa'] is not None else '', k, d.nsectors(e), e['date']))
        with open(os.path.join(out, '..', 'tree.tsv'), 'w') as f:
            f.write('path\tlba\tsize\txa\tkind\tsectors\tdate\n' + '\n'.join(rows) + '\n')
        print(len(rows), 'files')


if __name__ == '__main__':
    main()
