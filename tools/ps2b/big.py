"""EA BIG (BIGF/BIG4) archive reader, reading in place inside the ISO.
Usage: python -I big.py <iso> list <outdir>           -> one TSV per BIG + summary
       python -I big.py <iso> extract <BIGPATH> <outdir> [name-substring]
"""
import struct, sys, os, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from iso import Iso

class Big:
    def __init__(self, iso, path):
        self.iso = iso; self.e = iso.find(path); self.path = path
        h = iso.data(self.e, 0, 16)
        self.magic = h[:4].decode()
        assert self.magic in ("BIGF", "BIG4"), self.magic
        self.size_le = struct.unpack_from("<I", h, 4)[0]
        self.count, self.hdrsize = struct.unpack_from(">II", h, 8)
        buf = iso.data(self.e, 0, self.hdrsize + 64)
        o = 16; self.files = []
        for i in range(self.count):
            off, size = struct.unpack_from(">II", buf, o); o += 8
            z = buf.index(b"\0", o); name = buf[o:z].decode("latin1"); o = z + 1
            self.files.append((name, off, size))
        self.dir_end = o
    def read(self, ent, off=0, n=None):
        name, o, size = ent
        if n is None: n = size - off
        return self.iso.data(self.e, o + off, min(n, size - off))
    def find(self, name):
        for f in self.files:
            if f[0].lower() == name.lower(): return f
        raise KeyError(name)

def main():
    iso = Iso(sys.argv[1]); cmd = sys.argv[2]
    if cmd == "list":
        od = sys.argv[3]; os.makedirs(od, exist_ok=True)
        summ = open(os.path.join(od, "big_summary.txt"), "w")
        for e in iso.entries():
            if not e.path.upper().endswith(".BIG"): continue
            b = Big(iso, e.path)
            ext = collections.Counter(); exts = collections.Counter()
            with open(os.path.join(od, e.path.strip("/").replace("/", "_") + ".tsv"), "w") as o:
                o.write("name\toffset\tsize\tmagic\n")
                for f in b.files:
                    x = os.path.splitext(f[0])[1].lower(); ext[x] += 1; exts[x] += f[2]
                    o.write("%s\t0x%X\t%d\t%s\n" % (f[0], f[1], f[2], b.read(f, 0, 16).hex()))
            print("%s magic=%s size_le=%d (file %d) count=%d hdr=%d dir_end=%d" % (e.path, b.magic, b.size_le, e.size, b.count, b.hdrsize, b.dir_end), file=summ)
            for x, c in ext.most_common(): print("   %-8s %6d files %12d bytes" % (x, c, exts[x]), file=summ)
    elif cmd == "extract":
        b = Big(iso, sys.argv[3]); od = sys.argv[4]; sub = sys.argv[5].lower() if len(sys.argv) > 5 else ""
        n = 0
        for f in b.files:
            if sub and sub not in f[0].lower(): continue
            p = os.path.join(od, f[0].replace("\\", "/")); os.makedirs(os.path.dirname(p) or ".", exist_ok=True)
            with open(p, "wb") as o:
                left = f[2]; pos = 0
                while left:
                    c = b.read(f, pos, min(left, 1 << 24)); o.write(c); pos += len(c); left -= len(c)
            n += 1
        print("extracted", n)

if __name__ == "__main__":
    main()
