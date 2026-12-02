"""UE2 (v129) StaticMesh reader -> report + OBJ export.

Layout verified on HP3_*.usx (UT2004-style):
  tagged props (Materials array, ...)
  UPrimitive: FBox BoundingBox (6 f32 + u8), FSphere BoundingSphere (4 f32)
  Sections: TArray<FStaticMeshSection{i32 IsStrip, u16 FirstIndex, u16 MinVertexIndex, u16 MaxVertexIndex,
                                      u16 NumTriangles, u16 NumPrimitives}>
  FBox BoundingBox
  VertexStream: TArray<{FVector Position, FVector Normal}> + i32 Revision
  ColorStream:  TArray<FColor> + i32 Revision
  AlphaStream:  TArray<FColor> + i32 Revision
  UVStreams:    TArray<{TArray<{f32 U, f32 V}>, i32 CoordinateIndex, i32 Revision}>
  IndexBuffer:  TArray<u16> + i32 Revision
  WireframeIndexBuffer: TArray<u16> + i32 Revision
  (collision model / kDOP / raw triangles follow; not needed for rendering)

Usage: python -I tools/hp3/staticmesh.py <HP3 root> <outdir> [--obj N]   (N = OBJ files per package, default 3)
"""
import os
import struct
import sys
import collections

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402
import upkg  # noqa: E402


def tarray(r, elem):
    n = r.index()
    return [elem(r) for _ in range(n)]


def read_staticmesh(pkg, e, td=None):
    r = hp3lib.obj_header(pkg, e)
    tags = upkg.read_prop_tags(pkg, r, e.offset + e.size)
    m = {"tags": [t.name for t in tags]}
    box = lambda r: (struct.unpack("<6f", r.bytes(24)), r.u8())  # noqa: E731
    m["bbox"] = box(r)
    m["sphere"] = struct.unpack("<4f", r.bytes(16))
    m["sections"] = tarray(r, lambda r: (r.i32(),) + struct.unpack("<5H", r.bytes(10)))
    m["bbox2"] = box(r)
    nv = r.index()
    m["verts"] = [struct.unpack_from("<6f", r.d, r.p + 24 * i) for i in range(nv)]
    r.p += 24 * nv
    m["vrev"] = r.i32()
    nc = r.index()
    m["colors"] = nc
    r.p += 4 * nc
    r.i32()
    na = r.index()
    m["alphas"] = na
    r.p += 4 * na
    r.i32()
    uvs = []
    for _ in range(r.index()):
        n = r.index()
        uv = [struct.unpack_from("<2f", r.d, r.p + 8 * i) for i in range(n)]
        r.p += 8 * n
        ci, rev = r.i32(), r.i32()
        uvs.append((uv, ci))
    m["uvs"] = uvs
    ni = r.index()
    m["indices"] = list(struct.unpack_from(f"<{ni}H", r.d, r.p))
    r.p += 2 * ni
    r.i32()
    nw = r.index()
    m["wire"] = nw
    r.p += 2 * nw
    r.i32()
    m["rest_offset"] = r.p - e.offset
    m["rest_bytes"] = e.offset + e.size - r.p
    # material refs from the 'Materials' tag (array of struct {Material, EnableCollision...}), best effort
    return m


def write_obj(m, path, name):
    with open(path, "w") as f:
        f.write(f"# {name}\n")
        for v in m["verts"]:
            f.write(f"v {v[0]:.4f} {v[2]:.4f} {v[1]:.4f}\n")  # UE Z-up -> Y-up
        if m["uvs"]:
            for u, v in m["uvs"][0][0]:
                f.write(f"vt {u:.5f} {1 - v:.5f}\n")
        for v in m["verts"]:
            f.write(f"vn {v[3]:.4f} {v[5]:.4f} {v[4]:.4f}\n")
        idx = m["indices"]
        for si, s in enumerate(m["sections"]):
            isstrip, first, vmin, vmax, ntri, nprim = s
            f.write(f"g section{si}\n")
            for t in range(nprim):
                a, b, c = idx[first + 3 * t:first + 3 * t + 3]
                f.write(f"f {a + 1}/{a + 1}/{a + 1} {c + 1}/{c + 1}/{c + 1} {b + 1}/{b + 1}/{b + 1}\n")


def main(argv):
    root, outdir = argv[1], argv[2]
    nobj = int(argv[argv.index("--obj") + 1]) if "--obj" in argv else 3
    ps = hp3lib.PackageSet(root)
    os.makedirs(outdir, exist_ok=True)
    files = []
    for sd in ("StaticMeshes", "maps", "system", "Animations"):
        d = os.path.join(root, sd)
        files += [os.path.join(d, f) for f in sorted(os.listdir(d))
                  if os.path.splitext(f)[1].lower() in (".usx", ".unr", ".u", ".ukx")]
    rep = open(os.path.join(outdir, "staticmesh_report.tsv"), "w", encoding="utf-8")
    rep.write("package\tmesh\tverts\ttris\tsections\tuvsets\tcolors\tstatus\trest_bytes\n")
    stats = collections.Counter()
    for fpath in files:
        pn = os.path.splitext(os.path.basename(fpath))[0]
        pkg = ps.get(pn) or ps.load_path(fpath)
        written = 0
        for e in pkg.exports:
            if e.class_name != "StaticMesh":
                continue
            try:
                m = read_staticmesh(pkg, e)
                ntri = sum(s[5] for s in m["sections"])
                ok = all(s[1] + 3 * s[5] <= len(m["indices"]) for s in m["sections"]) and \
                    all(i < len(m["verts"]) for i in m["indices"])
                st = "ok" if ok else "index-range-mismatch"
                rep.write(f"{pn}\t{e.path}\t{len(m['verts'])}\t{ntri}\t{len(m['sections'])}\t{len(m['uvs'])}\t"
                          f"{m['colors']}\t{st}\t{m['rest_bytes']}\n")
                stats[st] += 1
                if ok and written < nobj:
                    od = os.path.join(outdir, pn)
                    os.makedirs(od, exist_ok=True)
                    write_obj(m, os.path.join(od, e.path.replace(".", "_") + ".obj"), e.path)
                    written += 1
            except Exception as ex:
                rep.write(f"{pn}\t{e.path}\t\t\t\t\t\terror {ex}\t\n")
                stats["error"] += 1
        if pn.lower() not in ("core", "engine", "hgame", "kwgame"):
            ps.cache.pop(pn.lower(), None)
    rep.close()
    print(dict(stats))


if __name__ == "__main__":
    main(sys.argv)
