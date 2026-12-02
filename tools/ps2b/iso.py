"""Minimal ISO9660 reader (PS2 DVD images: 2048-byte sectors, ISO9660 bridge + UDF).
Reads the ISO9660 tree (PS2 boots from it); also reports UDF descriptors presence.
Usage: python -I iso.py <iso> list [out.tsv] | extract <outdir> [maxsize] | cat <path> <out>
"""
import struct, sys, os

SECT = 2048

class Entry:
    __slots__ = ("path", "lba", "size", "isdir", "date")
    def __init__(s, path, lba, size, isdir, date):
        s.path, s.lba, s.size, s.isdir, s.date = path, lba, size, isdir, date

class Iso:
    def __init__(self, fn):
        self.f = open(fn, "rb")
        self.f.seek(0, 2); self.total = self.f.tell()
        pvd = self.read(16 * SECT, SECT)
        assert pvd[1:6] == b"CD001", "no ISO9660 PVD"
        self.pvd = pvd
        self.system_id = pvd[8:40].decode("latin1").strip()
        self.volume_id = pvd[40:72].decode("latin1").strip()
        self.vol_blocks = struct.unpack_from("<I", pvd, 80)[0]
        self.volset_id = pvd[190:318].decode("latin1").strip()
        self.publisher = pvd[318:446].decode("latin1").strip()
        self.preparer = pvd[446:574].decode("latin1").strip()
        self.application = pvd[574:702].decode("latin1").strip()
        self.created = pvd[813:830].decode("latin1")
        self.modified = pvd[830:847].decode("latin1")
        self.root = self._rec(pvd, 156, "")
        self._entries = None

    def read(self, off, n):
        self.f.seek(off); return self.f.read(n)

    def _rec(self, buf, o, parent):
        ln = buf[o]
        lba, size = struct.unpack_from("<I4xI", buf, o + 2)
        d = buf[o + 18:o + 25]
        date = "%04d-%02d-%02d %02d:%02d:%02d" % (1900 + d[0], d[1], d[2], d[3], d[4], d[5])
        flags = buf[o + 25]
        nl = buf[o + 32]
        name = buf[o + 33:o + 33 + nl]
        if name in (b"\0", b"\1"): nm = "." if name == b"\0" else ".."
        else: nm = name.decode("latin1").split(";")[0]
        return Entry((parent + "/" + nm) if parent != "" or nm not in (".", "..") else nm, lba, size, bool(flags & 2), date)

    def _walk(self, d, out):
        buf = self.read(d.lba * SECT, d.size)
        o = 0
        while o < len(buf):
            ln = buf[o]
            if ln == 0:
                o = (o // SECT + 1) * SECT; continue
            e = self._rec(buf, o, d.path if d.path != "." else "")
            o += ln
            nm = e.path.rsplit("/", 1)[-1]
            if nm in (".", ".."): continue
            out.append(e)
            if e.isdir: self._walk(e, out)

    def entries(self):
        if self._entries is None:
            out = []; self.root.path = ""
            self._walk(self.root, out); self._entries = out
        return self._entries

    def find(self, path):
        p = path.upper().lstrip("/")
        for e in self.entries():
            if e.path.upper().lstrip("/") == p: return e
        raise KeyError(path)

    def data(self, e, off=0, n=None):
        if isinstance(e, str): e = self.find(e)
        if n is None: n = e.size - off
        return self.read(e.lba * SECT + off, max(0, min(n, e.size - off)))

    def udf_info(self):
        info = []
        for s in range(16, 64):
            b = self.read(s * SECT, 8)
            if b[1:6] in (b"BEA01", b"NSR02", b"NSR03", b"TEA01", b"CD001"):
                info.append((s, b[1:6].decode()))
        avdp = self.read(256 * SECT, 16)
        info.append((256, "AVDP tag=%d" % struct.unpack_from("<H", avdp, 0)[0]))
        return info

def main():
    iso = Iso(sys.argv[1]); cmd = sys.argv[2]
    if cmd == "list":
        out = open(sys.argv[3], "w") if len(sys.argv) > 3 else sys.stdout
        print("# system=%r volume=%r blocks=%d (%d bytes; file %d) created=%s modified=%s" % (iso.system_id, iso.volume_id, iso.vol_blocks, iso.vol_blocks * SECT, iso.total, iso.created, iso.modified), file=out)
        print("# volset=%r publisher=%r preparer=%r app=%r" % (iso.volset_id, iso.publisher, iso.preparer, iso.application), file=out)
        print("# descriptors:", iso.udf_info(), file=out)
        print("path\tlba\toffset\tsize\tdate\tmagic", file=out)
        for e in iso.entries():
            mg = "" if e.isdir else iso.data(e, 0, 16).hex()
            print("%s%s\t%d\t0x%X\t%d\t%s\t%s" % (e.path, "/" if e.isdir else "", e.lba, e.lba * SECT, e.size, e.date, mg), file=out)
    elif cmd == "extract":
        od = sys.argv[3]; mx = int(sys.argv[4]) if len(sys.argv) > 4 else 1 << 62
        for e in iso.entries():
            p = os.path.join(od, e.path.lstrip("/"))
            if e.isdir: os.makedirs(p, exist_ok=True); continue
            if e.size > mx: print("skip (size)", e.path, e.size); continue
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with open(p, "wb") as o:
                left = e.size; pos = e.lba * SECT
                while left:
                    c = iso.read(pos, min(left, 1 << 24)); o.write(c); pos += len(c); left -= len(c)
    elif cmd == "cat":
        open(sys.argv[4], "wb").write(iso.data(sys.argv[3]))

if __name__ == "__main__":
    main()
