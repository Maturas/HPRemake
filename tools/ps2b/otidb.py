"""Parse <ScriptBinaries>GeneratedData\\BinaryOTIDB.bin (script type database: enums, then further tables).
Usage: python -I otidb.py <binaryotidb.bin> <out.txt>
Strings are {u32 length incl. NUL, bytes}. Section 1: u32 enum count; per enum {str name, u32 a, u32 nvalues, nvalues x str}.
What follows is dumped generically (see output) and interpreted in the report.
"""
import struct, sys

class R:
    def __init__(s, d): s.d = d; s.o = 0
    def u32(s):
        v = struct.unpack_from("<I", s.d, s.o)[0]; s.o += 4; return v
    def i32(s):
        v = struct.unpack_from("<i", s.d, s.o)[0]; s.o += 4; return v
    def f32(s):
        v = struct.unpack_from("<f", s.d, s.o)[0]; s.o += 4; return v
    def str(s):
        n = s.u32(); v = s.d[s.o:s.o + n]; s.o += n
        return v.rstrip(b"\0").decode("latin1")
    def peekstr(s):
        n = struct.unpack_from("<I", s.d, s.o)[0]
        if 0 < n < 200 and s.o + 4 + n <= len(s.d):
            b = s.d[s.o + 4:s.o + 4 + n]
            if b[-1] == 0 and all(32 <= c < 127 for c in b[:-1]) and n > 1: return True
        return False

def main():
    d = open(sys.argv[1], "rb").read(); r = R(d); out = open(sys.argv[2], "w")
    n = r.u32(); out.write("# %d enums\n" % n)
    for i in range(n):
        name = r.str(); a = r.u32(); nv = r.u32()
        vals = [r.str() for _ in range(nv)]
        out.write("enum %d %s (a=%d) %d values: %s\n" % (i, name, a, nv, ", ".join(vals)))
    out.write("# enums end at 0x%X of 0x%X\n" % (r.o, len(d)))
    # generic dump of the rest: strings where they look like strings, else u32
    line = []
    while r.o + 4 <= len(d):
        if r.peekstr():
            if line: out.write("  " + " ".join(line) + "\n"); line = []
            o = r.o; out.write("@%X str %s\n" % (o, r.str()))
        else:
            line.append("%d" % r.i32())
            if len(line) >= 24: out.write("  " + " ".join(line) + "\n"); line = []
    if line: out.write("  " + " ".join(line) + "\n")

main()
