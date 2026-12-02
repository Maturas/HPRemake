"""HP3 PS2 .pkg / .pkga container reader (EA UK 'PKG' chunk stream, RefPack-compressed bodies).

Record stream: 4cc tag, u32 LE record length (includes the 8-byte header), body.
  PKGV  label string
  PKGH  u32 asset 4cc (stored as chars), u32 uncompressed size, name\0 (padded to 4)
  PKGC  RefPack-compressed body of the preceding PKGH     (0x15FB + u32 BE uncompressed size)
  PKGD  raw (uncompressed) body of the preceding PKGH: u32 size?, ...
  PKGE  end
Usage:
  python -I pkg.py census <root-of-extracted-PACKAGES> <out.tsv>      per-asset rows + type census on stdout
  python -I pkg.py unpack <root> <outdir> [type,type,...]              write assets as <outdir>/<TYPE>/<pkgrel>/<name>
"""
import struct, sys, os, collections

def refpack(src, o=0):
    flags = src[o]; assert src[o + 1] == 0xFB, "not refpack %02x%02x" % (src[o], src[o + 1])
    o += 2
    if flags & 0x01:  # compressed size present (not seen in this variant, kept for completeness)
        pass
    big = bool(flags & 0x80) or bool(flags & 0x04)
    if big:
        size = struct.unpack_from(">I", src, o)[0]; o += 4
    else:
        size = (src[o] << 16) | (src[o + 1] << 8) | src[o + 2]; o += 3
    out = bytearray()
    n = len(src)
    while o < n:
        c = src[o]
        if c < 0x80:
            b1 = src[o + 1]; o += 2
            lit = c & 3; cnt = ((c & 0x1C) >> 2) + 3; off = ((c & 0x60) << 3) + b1 + 1
        elif c < 0xC0:
            b1, b2 = src[o + 1], src[o + 2]; o += 3
            lit = b1 >> 6; cnt = (c & 0x3F) + 4; off = ((b1 & 0x3F) << 8) + b2 + 1
        elif c < 0xE0:
            b1, b2, b3 = src[o + 1], src[o + 2], src[o + 3]; o += 4
            lit = c & 3; cnt = ((c & 0x0C) << 6) + b3 + 5; off = ((c & 0x10) << 12) + (b1 << 8) + b2 + 1
        elif c < 0xFC:
            lit = ((c & 0x1F) + 1) * 4; o += 1
            out += src[o:o + lit]; o += lit
            continue
        else:
            lit = c & 3; o += 1
            out += src[o:o + lit]; o += lit
            break
        out += src[o:o + lit]; o += lit
        s = len(out) - off
        if off >= cnt:
            out += out[s:s + cnt]
        else:
            for i in range(cnt): out.append(out[s + i])
    return bytes(out), size

class Asset:
    __slots__ = ("type", "size", "name", "kind", "body_off", "body_len", "hdr_off")

def records(d):
    o = 0
    while o + 8 <= len(d):
        tag = d[o:o + 4]; ln = struct.unpack_from("<I", d, o + 4)[0]
        if ln < 8 or not tag.startswith(b"PKG"):
            raise ValueError("bad record %r at 0x%X" % (tag, o))
        yield tag.decode(), o, ln
        o += ln

def assets(d):
    """Yield assets; an asset's body may be split over several PKGC chunks (16376 bytes unpacked each)."""
    cur = None
    for tag, o, ln in records(d):
        if tag in ("PKGH", "PKGE", "PKGV"):
            if cur is not None and cur.kind: yield cur
            cur = None
        if tag == "PKGH":
            cur = Asset(); cur.hdr_off = o
            cur.type = d[o + 8:o + 12].decode("latin1"); cur.size = struct.unpack_from("<I", d, o + 12)[0]
            cur.name = d[o + 16:o + ln].split(b"\0")[0].decode("latin1")
            cur.kind = None; cur.body_off = []; cur.body_len = 0
        elif tag in ("PKGC", "PKGD"):
            cur.kind = tag; cur.body_off.append((o + 8, ln - 8)); cur.body_len += ln - 8
        elif tag == "PKGE":
            return
    if cur is not None and cur.kind: yield cur

def labels(d):
    for tag, o, ln in records(d):
        if tag == "PKGV": yield d[o + 8:o + ln].split(b"\0")[0].decode("latin1")

def body(d, a):
    out = bytearray()
    for off, ln in a.body_off:
        raw = d[off:off + ln]
        if a.kind == "PKGC": out += refpack(raw)[0]
        else: out += raw
    return bytes(out)

def walk(root):
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            if f.lower().endswith((".pkg", ".pkga")):
                p = os.path.join(dp, f)
                yield os.path.relpath(p, root).replace("\\", "/"), p

def main():
    cmd, root = sys.argv[1], sys.argv[2]
    if cmd == "census":
        out = open(sys.argv[3], "w")
        out.write("pkg\ttype\tname\tkind\tstored\tsize\thdr_off\tmagic\n")
        cnt = collections.Counter(); sz = collections.Counter(); st = collections.Counter(); bad = 0; npk = 0
        for rel, p in walk(root):
            d = open(p, "rb").read(); npk += 1
            try:
                for a in assets(d):
                    try:
                        b = body(d, a)
                    except Exception as e:
                        bad += 1; b = b""
                    k = (os.path.splitext(rel)[1], a.type, a.kind)
                    cnt[k] += 1; sz[k] += len(b); st[k] += a.body_len
                    if a.kind == "PKGC" and len(b) != a.size: bad += 1
                    out.write("%s\t%s\t%s\t%s\t%d\t%d\t0x%X\t%s\n" % (rel, a.type, a.name, a.kind, a.body_len, len(b), a.hdr_off, b[:16].hex()))
            except ValueError as e:
                print("ERR", rel, e); bad += 1
        print("packages", npk, "errors/size mismatches", bad)
        for k in sorted(cnt): print("%-6s %-5s %-5s %7d assets %12d stored %12d unpacked" % (k[0], k[1], k[2], cnt[k], st[k], sz[k]))
    elif cmd == "unpack":
        od = sys.argv[3]; types = set(sys.argv[4].split(",")) if len(sys.argv) > 4 else None
        n = 0
        for rel, p in walk(root):
            d = open(p, "rb").read()
            for a in assets(d):
                if types and a.type not in types: continue
                nm = a.name.replace("\\", "/").replace(":", "_").strip("/") or "_noname"
                q = os.path.join(od, a.type.strip(), rel, nm)
                os.makedirs(os.path.dirname(q), exist_ok=True)
                open(q, "wb").write(body(d, a)); n += 1
        print("wrote", n)

if __name__ == "__main__":
    main()
