"""HP1 (KnowWonder UE1, package v76/lic 0) SkeletalMesh / Animation / LodMesh / Mesh reader.

Layouts were taken from the native serializers in HP1\\System\\Engine.dll (see
work\\hp1\\meshes\\FORMAT_SkeletalMesh.txt for the field-by-field spec and RVAs):
  USkeletalMesh::Serialize  Engine.dll!0x11a480
  ULodMesh::Serialize       Engine.dll!0x5da70
  UMesh::Serialize          Engine.dll!0xb7930
  UAnimation::Serialize     Engine.dll!0x119fa0
  FAnimVec::Quat            Engine.dll!0x119dd0   (48-bit quaternion decode)
  FAnimVec::Vector          Engine.dll!0x103c20   (48-bit vector decode)

CLI:
  python -I skelmesh.py census  <HP1 root> <out.csv>
  python -I skelmesh.py dump    <pkg> <export>            # JSON summary to stdout
  python -I skelmesh.py export  <pkg> <mesh> [<anim>] <outdir>   # OBJ + skeleton JSON + anim JSON
  python -I skelmesh.py batch   <HP1 root> <outdir>       # decode every mesh/anim export
  python -I skelmesh.py render  <pkg> <mesh> <out.png> [<anim> <seq> <frame>]
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import csv
import glob
import json
import math
import os
import struct
import sys
import traceback

sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
import upkg  # noqa: E402

MESH_CLASSES = ("SkeletalMesh", "Animation", "LodMesh", "Mesh")


# ----------------------------------------------------------------------------- helpers
class R(upkg.Reader):
    """upkg.Reader + a few struct helpers. All offsets are absolute file offsets."""

    def __init__(self, pkg, pos):
        super().__init__(pkg.data, pos)
        self.pkg = pkg

    def name(self):
        return self.pkg.name_at(self)

    def obj(self):
        ref = self.index()
        return self.pkg.obj_path(ref) if ref else None

    def vec(self):
        v = struct.unpack_from("<3f", self.d, self.p)
        self.p += 12
        return list(v)

    def quat(self):
        v = struct.unpack_from("<4f", self.d, self.p)
        self.p += 16
        return list(v)

    def box(self):
        mn, mx = self.vec(), self.vec()
        return {"min": mn, "max": mx, "valid": self.u8()}

    def sphere(self):  # FSphere / FPlane (X,Y,Z,W), ver > 61
        v = list(struct.unpack_from("<4f", self.d, self.p))
        self.p += 16
        return v

    def tarray(self, fn):
        n = self.index()
        return [fn() for _ in range(n)]

    def lazy(self, fn):
        """TLazyArray (ver>61): INT absolute end-offset, then TArray."""
        skip = self.i32()
        start = self.p
        arr = self.tarray(fn)
        if self.p != skip:
            raise ValueError(f"lazy array end mismatch @{start}: at {self.p}, skip says {skip}")
        return arr


# ----------------------------------------------------------------------------- UPrimitive / UMesh
def read_primitive(r: R, out):
    out["BoundingBox"] = r.box()
    out["BoundingSphere"] = r.sphere()


def read_umesh(r: R, out):
    read_primitive(r, out)
    out["_off_Verts"] = r.p
    out["Verts"] = r.lazy(r.u32)               # FMeshVert packed X11 Y11 Z10
    out["_off_Tris"] = r.p
    out["Tris"] = r.lazy(lambda: (r.u16(), r.u16(), r.u16(), r.u8(), r.u8(), r.u8(), r.u8(),
                                   r.u8(), r.u8(), r.u32(), r.i32()))  # FMeshTri (UT layout; unused here)
    out["_off_AnimSeqs"] = r.p
    out["AnimSeqs"] = r.tarray(lambda: read_animseq(r))
    out["Connects"] = r.lazy(lambda: (r.i32(), r.i32()))
    out["BoundingBox2"] = r.box()
    out["BoundingSphere2"] = r.sphere()
    out["VertLinks"] = r.lazy(r.i32)
    out["_off_Textures"] = r.p
    out["Textures"] = r.tarray(r.obj)
    out["_off_BoundingBoxes"] = r.p
    out["BoundingBoxes"] = r.tarray(r.box)
    out["BoundingSpheres"] = r.tarray(r.sphere)
    out["_off_FrameVerts"] = r.p
    out["FrameVerts"] = r.i32()
    out["AnimFrames"] = r.i32()
    out["ANDFlags"] = r.u32()
    out["ORFlags"] = r.u32()
    out["Scale"] = r.vec()
    out["Origin"] = r.vec()
    out["RotOrigin"] = [r.i32(), r.i32(), r.i32()]  # FRotator pitch,yaw,roll (65536 = 360 deg)
    out["CurPoly"] = r.i32()
    out["CurVertex"] = r.i32()
    if r.pkg.version >= 66:
        out["TextureLOD"] = r.tarray(r.f32)


def read_animseq(r: R):
    s = {"Name": r.name(), "Group": r.name(), "StartFrame": r.i32(), "NumFrames": r.i32()}
    s["Notifys"] = r.tarray(lambda: {"Time": r.f32(), "Function": r.name()})
    s["Rate"] = r.f32()
    return s


def read_lodmesh(r: R, out):
    read_umesh(r, out)
    out["_off_LodMesh"] = r.p
    out["CollapsePointThus"] = r.tarray(r.u16)
    out["FaceLevel"] = r.tarray(r.u16)
    out["_off_Faces"] = r.p
    out["Faces"] = r.tarray(lambda: (r.u16(), r.u16(), r.u16(), r.u16()))   # iWedge[3], MaterialIndex
    out["CollapseWedgeThus"] = r.tarray(r.u16)
    out["_off_Wedges"] = r.p
    out["Wedges"] = r.tarray(lambda: (r.u16(), r.u8(), r.u8()))               # iVertex, U, V (bytes)
    out["Materials"] = r.tarray(lambda: (r.u32(), r.i32()))                  # PolyFlags, TextureIndex
    out["SpecialFaces"] = r.tarray(lambda: (r.u16(), r.u16(), r.u16(), r.u16()))
    out["_off_ModelVerts"] = r.p
    for k in ("ModelVerts", "SpecialVerts"):
        out[k] = r.i32()
    for k in ("MeshScaleMax", "LODHysteresis", "LODStrength"):
        out[k] = r.f32()
    out["LODMinVerts"] = r.i32()
    for k in ("LODMorph", "LODZDisplace"):
        out[k] = r.f32()
    out["RemapAnimVerts"] = r.tarray(r.u16)
    out["OldFrameVerts"] = r.i32()


def read_skeletalmesh(r: R, out):
    read_lodmesh(r, out)
    out["_off_SkeletalMesh"] = r.p
    out["ExtWedges"] = r.tarray(lambda: (r.u16(), r.u16(), r.f32(), r.f32()))  # iVertex, Flags, U, V
    out["_off_Points"] = r.p
    out["Points"] = r.tarray(r.vec)
    out["_off_RefSkeleton"] = r.p

    def bone():
        b = {"Name": r.name(), "Flags": r.u32(), "Orientation": r.quat(), "Position": r.vec(),
             "Length": r.f32(), "Size": [r.f32(), r.f32(), r.f32()],
             "NumChildren": r.i32(), "ParentIndex": r.i32()}
        return b
    out["RefSkeleton"] = r.tarray(bone)
    out["_off_BoneWeightIdx"] = r.p
    out["BoneWeightIdx"] = r.tarray(lambda: (r.u16(), r.u16(), r.u16(), r.u16()))  # WeightIndex, Number, DetailA, DetailB
    out["_off_BoneWeights"] = r.p
    out["BoneWeights"] = r.tarray(lambda: (r.u16(), r.u16()))                 # PointIndex, BoneWeight (/65535)
    out["_off_LocalPoints"] = r.p
    out["LocalPoints"] = r.tarray(r.vec)
    out["SkeletalDepth"] = r.i32()
    out["DefaultAnimation"] = r.obj()
    out["WeaponBoneIndex"] = r.i32()
    out["WeaponAdjust"] = {"Origin": r.vec(), "XAxis": r.vec(), "YAxis": r.vec(), "ZAxis": r.vec()}


# ----------------------------------------------------------------------------- UAnimation
QSCALE = 4.79383634228725e-05      # Engine.dll .rdata 0x104dba2c  = (pi/2)/32767
VSCALE = 3.0518509447574615e-05    # Engine.dll .rdata 0x1047b3e8  = 1/32767


def animvec_quat(a, b, c):
    """FAnimVec::Quat (Engine.dll!0x119dd0): x=sin(s*QSCALE) etc, W=sqrt(max(0,1-x2-y2-z2))."""
    x, y, z = math.sin(a * QSCALE), math.sin(b * QSCALE), math.sin(c * QSCALE)
    w2 = 1.0 - x * x - y * y - z * z
    return [x, y, z, math.sqrt(w2) if w2 > 0 else 0.0]


def animvec_vector(a, b, c, scale):
    """FAnimVec::Vector(float) (Engine.dll!0x103c20): v = s * scale/32767."""
    k = scale * VSCALE
    return [a * k, b * k, c * k]


def read_animation(r: R, out):
    out["_off_RefBones"] = r.p
    out["RefBones"] = r.tarray(lambda: {"Name": r.name(), "Flags": r.u32(), "ParentIndex": r.i32()})
    out["_off_Moves"] = r.p

    def track():
        return {"Flags": r.u32(), "NumQuat": r.index(), "NumPos": r.index(), "NumTime": r.index(),
                "Unk1C": r.u32(), "Unk20": r.u32()}

    def move():
        m = {"RootSpeed3D": r.vec(), "TrackTime": r.f32(), "StartBone": r.i32(), "Flags": r.u32()}
        m["BoneIndices"] = r.tarray(r.i32)
        m["AnimTracks"] = r.tarray(track)
        return m
    out["Moves"] = r.tarray(move)
    out["_off_AnimSeqs"] = r.p
    out["AnimSeqs"] = r.tarray(lambda: read_animseq(r))
    out["_off_QuatPool"] = r.p
    nq = r.index()
    out["QuatPool"] = struct.unpack_from(f"<{nq * 3}h", r.d, r.p)
    r.p += nq * 6
    out["_off_PosPool"] = r.p
    npos = r.index()
    out["PosPool"] = struct.unpack_from(f"<{npos * 3}h", r.d, r.p)
    r.p += npos * 6
    out["_off_TimePool"] = r.p
    nt = r.index()
    out["TimePool"] = r.d[r.p:r.p + nt]
    r.p += nt


def f32_of(u):
    return struct.unpack("<f", struct.pack("<I", u))[0]


def anim_tracks(anim):
    """Slice the pools per move/track exactly like the post-load fix-up at Engine.dll!0x11a032."""
    qi = pi = ti = 0
    qp, pp, tp = anim["QuatPool"], anim["PosPool"], anim["TimePool"]
    res = []
    for m in anim["Moves"]:
        mt = []
        for t in m["AnimTracks"]:
            q = [animvec_quat(*qp[3 * k:3 * k + 3]) for k in range(qi, qi + t["NumQuat"])]
            pscale = f32_of(t["Unk1C"])
            p = [animvec_vector(*pp[3 * k:3 * k + 3], pscale) for k in range(pi, pi + t["NumPos"])]
            tm = list(tp[ti:ti + t["NumTime"]])
            qi += t["NumQuat"]
            pi += t["NumPos"]
            ti += t["NumTime"]
            mt.append({"Flags": t["Flags"], "KeyQuat": q, "KeyPos": p, "KeyTime": tm,
                       "PosScale": pscale, "TimeScale": f32_of(t["Unk20"])})
        res.append(mt)
    used = (qi, pi, ti)
    return res, used


# ----------------------------------------------------------------------------- top-level
def read_object(pkg, e):
    out = {"package": os.path.basename(pkg.path), "export": e.index + 1, "class": e.class_name,
           "name": e.name, "offset": e.offset, "size": e.size}
    r0 = upkg.object_body_start(pkg, e)
    r = R(pkg, r0.p)
    tags = upkg.read_prop_tags(pkg, r, e.offset + e.size)
    out["props"] = [{"name": t.name, "type": t.type, "size": t.size, "off": t.value_offset} for t in tags]
    out["_off_native"] = r.p
    fn = {"SkeletalMesh": read_skeletalmesh, "LodMesh": read_lodmesh, "Mesh": read_umesh,
          "Animation": read_animation}[e.class_name]
    fn(r, out)
    out["_end"] = r.p
    out["_leftover"] = e.offset + e.size - r.p
    return out


def summarize(o):
    s = {}
    for k, v in o.items():
        if k in ("QuatPool", "PosPool", "TimePool"):
            s[k] = f"<{len(v) // (3 if k != 'TimePool' else 1)} entries>"
        elif isinstance(v, (list, tuple)) and len(v) > 6 and k not in ("AnimSeqs", "RefSkeleton", "RefBones"):
            s[k] = {"count": len(v), "first": v[:3]}
        elif k == "Moves":
            s[k] = {"count": len(v), "first": v[:1]}
        else:
            s[k] = v
    return s


# ----------------------------------------------------------------------------- math
def qmul(a, b):
    ax, ay, az, aw = a
    bx, by, bz, bw = b
    return [aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz]


def qconj(q):
    return [-q[0], -q[1], -q[2], q[3]]


def qrot(q, v):
    p = qmul(qmul(q, [v[0], v[1], v[2], 0.0]), qconj(q))
    return p[:3]


def bone_globals(bones_local, parents, conj=True):
    """Compose local (quat,pos) into model space.
    Stored orientations (RefSkeleton and animation keys alike) are the CONJUGATE of the local rotation for
    EVERY bone, root included (verified: LocalPoints->Points reproduces only with the root conjugated too,
    e.g. HPModels.u skdevilplant2Mesh err 0.0 vs 660 units). G_i = G_parent * conj(q_i);
    T_i = T_parent + rotate(G_parent, p_i)."""
    G = []
    for i, (q, p) in enumerate(bones_local):
        par = parents[i]
        lq = qconj(q) if conj else q
        if i == 0 or par == i or par < 0:
            G.append((lq, list(p)))
            continue
        pq, pp = G[par]
        gp = [a + b for a, b in zip(pp, qrot(pq, p))]
        gq = qmul(pq, lq)
        G.append((gq, gp))
    return G


def skin_points(mesh, G):
    """UT-style skinning: P = sum_k w_k * (Q_b * LocalPoints[k] * Q_b^-1 + T_b) over the influences of each point.
    LocalPoints are stored per influence (same order as BoneWeights); w = BoneWeight/65535.
    Reproduces Points from the RefSkeleton bind pose to < 1e-4 units (see spec)."""
    pts = mesh["Points"]
    out = [[0.0, 0.0, 0.0] for _ in pts]
    for bi, (widx, num, _a, _b) in enumerate(mesh["BoneWeightIdx"]):
        q, t = G[bi]
        for k in range(widx, widx + num):
            pi_, w = mesh["BoneWeights"][k]
            w /= 65535.0
            g = qrot(q, mesh["LocalPoints"][k])
            o = out[pi_]
            o[0] += w * (g[0] + t[0])
            o[1] += w * (g[1] + t[1])
            o[2] += w * (g[2] + t[2])
    return out


def bind_globals(mesh):
    parents = [b["ParentIndex"] for b in mesh["RefSkeleton"]]
    return bone_globals([(b["Orientation"], b["Position"]) for b in mesh["RefSkeleton"]], parents)


# ----------------------------------------------------------------------------- export
def unpack_meshvert(v):
    """UE1 FMeshVert bitfield (MSVC LSB-first): X:11 | Y:11 | Z:10, two's complement."""
    x, y, z = v & 0x7FF, (v >> 11) & 0x7FF, (v >> 22) & 0x3FF
    return [x - 2048 if x & 0x400 else x, y - 2048 if y & 0x400 else y, z - 1024 if z & 0x200 else z]


def lod_frame_verts(mesh, frame):
    n = mesh["FrameVerts"]
    return [unpack_meshvert(v) for v in mesh["Verts"][frame * n:(frame + 1) * n]]


def wedge_list(mesh):
    """(iVertex, U, V) per wedge. HP1 meshes leave ExtWedges empty and keep UVs as BYTE pairs in the
    ULodMesh Wedges array; U,V = byte/256 (UE1 texture-space convention, uncertain: could be /255)."""
    if mesh.get("ExtWedges"):
        return [(w[0], w[2], w[3]) for w in mesh["ExtWedges"]]
    return [(w[0], w[1] / 256.0, w[2] / 256.0) for w in mesh["Wedges"]]


def write_obj(mesh, path, verts=None):
    verts = verts or mesh["Points"]
    wl = wedge_list(mesh)
    tex = mesh.get("Textures", [])
    mats = mesh.get("Materials", [])
    with open(path, "w", newline="\n") as f:
        f.write(f"# {mesh['package']} {mesh['name']} (raw stored mesh space: Z up, +X = facing; right-handed as authored - the engine NEGATES Y and subtracts Origin at render, see FORMAT_SkeletalMesh.txt)\n")
        for v in verts:
            f.write(f"v {v[0]:.5f} {v[1]:.5f} {v[2]:.5f}\n")
        for w in wl:
            f.write(f"vt {w[1]:.6f} {1.0 - w[2]:.6f}\n")
        by_mat = {}
        for fi, fc in enumerate(mesh["Faces"]):
            by_mat.setdefault(fc[3], []).append(fc)
        for mi, faces in sorted(by_mat.items()):
            tname = None
            if mi < len(mats):
                ti = mats[mi][1]
                tname = tex[ti] if 0 <= ti < len(tex) else None
            f.write(f"g mat{mi}\nusemtl {tname or 'mat%d' % mi}\n")
            for fc in faces:
                a, b, c = (wl[fc[k]][0] + 1 for k in range(3))
                f.write(f"f {a}/{fc[0] + 1} {b}/{fc[1] + 1} {c}/{fc[2] + 1}\n")


def skeleton_json(mesh):
    return [{"index": i, "name": b["Name"], "parent": b["ParentIndex"], "flags": b["Flags"],
             "num_children": b["NumChildren"], "quat_xyzw": b["Orientation"], "pos": b["Position"],
             "length": b["Length"], "size": b["Size"]} for i, b in enumerate(mesh["RefSkeleton"])]


def anim_json(anim):
    tracks, used = anim_tracks(anim)
    seqs = []
    for i, s in enumerate(anim["AnimSeqs"]):
        m = anim["Moves"][i] if i < len(anim["Moves"]) else None
        d = dict(s)
        if m is not None:
            d.update({"TrackTime": m["TrackTime"], "RootSpeed3D": m["RootSpeed3D"], "StartBone": m["StartBone"],
                      "MoveFlags": m["Flags"], "BoneIndices": m["BoneIndices"], "Tracks": tracks[i]})
        seqs.append(d)
    return {"package": anim["package"], "name": anim["name"],
            "RefBones": anim["RefBones"], "Sequences": seqs,
            "pool_usage": {"quat": [used[0], len(anim["QuatPool"]) // 3],
                           "pos": [used[1], len(anim["PosPool"]) // 3],
                           "time": [used[2], len(anim["TimePool"])]}}


def export(pkg, mesh_name, anim_name, outdir):
    os.makedirs(outdir, exist_ok=True)
    e = pkg.find(mesh_name)
    mesh = read_object(pkg, e)
    base = os.path.join(outdir, mesh["name"])
    write_obj(mesh, base + ".obj")
    with open(base + ".skeleton.json", "w") as f:
        json.dump({"name": mesh["name"], "Scale": mesh["Scale"], "Origin": mesh["Origin"],
                   "RotOrigin": mesh["RotOrigin"], "BoundingBox": mesh["BoundingBox"],
                   "BoundingSphere": mesh["BoundingSphere"], "Textures": mesh["Textures"],
                   "Materials": mesh["Materials"], "DefaultAnimation": mesh["DefaultAnimation"],
                   "WeaponBoneIndex": mesh["WeaponBoneIndex"], "WeaponAdjust": mesh["WeaponAdjust"],
                   "SkeletalDepth": mesh["SkeletalDepth"],
                   "bones": skeleton_json(mesh),
                   "weights": [{"bone": bi, "point": p, "w": w / 65535.0}
                               for bi, (wi, n, _a, _b) in enumerate(mesh["BoneWeightIdx"])
                               for (p, w) in mesh["BoneWeights"][wi:wi + n]]}, f, indent=1)
    anim = None
    if anim_name:
        ae = pkg.find(anim_name)
        anim = read_object(pkg, ae)
        with open(os.path.join(outdir, anim["name"] + ".anim.json"), "w") as f:
            json.dump(anim_json(anim), f)
    return mesh, anim


# ----------------------------------------------------------------------------- census / batch
def iter_packages(root):
    for f in sorted(glob.glob(os.path.join(root, "**", "*.*"), recursive=True)):
        if os.path.splitext(f)[1].lower() in (".u", ".unr", ".utx", ".uax", ".umx"):
            yield f


def census(root, out_csv):
    rows = []
    for f in iter_packages(root):
        try:
            p = upkg.load(f)
        except Exception:
            continue
        for e in p.exports:
            if e.class_name in MESH_CLASSES:
                rows.append([os.path.relpath(f, root), e.index + 1, e.class_name, e.name, e.size, e.offset])
    with open(out_csv, "w", newline="") as fo:
        w = csv.writer(fo)
        w.writerow(["package", "export", "class", "name", "size", "offset"])
        w.writerows(rows)
    agg = {}
    for r_ in rows:
        a = agg.setdefault((r_[0], r_[2]), [0, 0])
        a[0] += 1
        a[1] += r_[4]
    for (pk, cl), (n, b) in sorted(agg.items()):
        print(f"{pk:28s} {cl:14s} {n:5d} {b:10d}")
    return rows


def batch(root, outdir):
    os.makedirs(outdir, exist_ok=True)
    ok = fail = 0
    log = []
    seqrows = []
    for f in iter_packages(root):
        try:
            p = upkg.load(f)
        except Exception:
            continue
        objs = [e for e in p.exports if e.class_name in MESH_CLASSES and e.size > 0]
        if not objs:
            continue
        pdir = os.path.join(outdir, os.path.splitext(os.path.basename(f))[0])
        os.makedirs(pdir, exist_ok=True)
        for e in objs:
            try:
                o = read_object(p, e)
                if o["_leftover"] != 0:
                    raise ValueError(f"leftover {o['_leftover']} bytes")
                info = ""
                if e.class_name == "SkeletalMesh":
                    write_obj(o, os.path.join(pdir, e.name + ".obj"))
                    with open(os.path.join(pdir, e.name + ".skeleton.json"), "w") as fo:
                        json.dump({"bones": skeleton_json(o), "Scale": o["Scale"], "Origin": o["Origin"],
                                   "RotOrigin": o["RotOrigin"], "Textures": o["Textures"],
                                   "DefaultAnimation": o["DefaultAnimation"]}, fo, indent=1)
                    info = f"pts={len(o['Points'])} wedges={len(o['Wedges'])}/{len(o['ExtWedges'])} faces={len(o['Faces'])} bones={len(o['RefSkeleton'])}"
                elif e.class_name == "Animation":
                    aj = anim_json(o)
                    pu = aj["pool_usage"]
                    if any(a != b for a, b in pu.values()):
                        raise ValueError(f"pool usage mismatch {pu}")
                    with open(os.path.join(pdir, e.name + ".anim.json"), "w") as fo:
                        json.dump(aj, fo)
                    for si, sq in enumerate(o["AnimSeqs"]):
                        mv = o["Moves"][si]
                        seqrows.append([os.path.basename(f), e.name, sq["Name"], sq["Group"], sq["NumFrames"], sq["Rate"],
                                        f"{mv['TrackTime']:.4f}", len(mv["BoneIndices"]),
                                        sum(len(t["KeyQuat"]) for t in aj["Sequences"][si]["Tracks"]),
                                        ";".join(f"{n['Time']:g}:{n['Function']}" for n in sq["Notifys"])])
                    info = f"seqs={len(o['AnimSeqs'])} moves={len(o['Moves'])} bones={len(o['RefBones'])}"
                else:
                    write_obj(o, os.path.join(pdir, e.name + ".frame0.obj"), lod_frame_verts(o, 0))
                    with open(os.path.join(pdir, e.name + ".frames.json"), "w") as fo:
                        json.dump({"Scale": o["Scale"], "Origin": o["Origin"], "RotOrigin": o["RotOrigin"],
                                   "AnimSeqs": o["AnimSeqs"], "Textures": o["Textures"],
                                   "frames": [lod_frame_verts(o, k) for k in range(o["AnimFrames"])]}, fo)
                    fb = lod_frame_verts(o, 0)
                    info = f"frame0 bbox {[min(v[i] for v in fb) for i in range(3)]}..{[max(v[i] for v in fb) for i in range(3)]} "                            f"vs BoundingBox {[round(x) for x in o['BoundingBox']['min']]}..{[round(x) for x in o['BoundingBox']['max']]} "
                    info += f"verts={len(o['Verts'])} frames={o['AnimFrames']} framev={o['FrameVerts']} faces={len(o['Faces'])}"
                ok += 1
                log.append(f"OK   {os.path.basename(f)} {e.class_name} {e.name} {info}")
            except Exception as ex:
                fail += 1
                log.append(f"FAIL {os.path.basename(f)} {e.class_name} {e.name}: {ex}")
    with open(os.path.join(outdir, "sequences.csv"), "w", newline="") as fo:
        w = csv.writer(fo)
        w.writerow(["package", "animation", "sequence", "group", "frames", "rate", "track_time_s", "tracks",
                    "quat_keys", "notifies(time_fraction:function)"])
        w.writerows(seqrows)
    with open(os.path.join(outdir, "batch_log.txt"), "w") as fo:
        fo.write("\n".join(log) + f"\n\nOK {ok}  FAIL {fail}\n")
    print(f"OK {ok}  FAIL {fail}")


# ----------------------------------------------------------------------------- render
def qslerp(a, b, t):
    d = sum(x * y for x, y in zip(a, b))
    if d < 0:
        b, d = [-x for x in b], -d
    if d > 0.9995:
        r = [x + (y - x) * t for x, y in zip(a, b)]
    else:
        th = math.acos(d)
        s0, s1 = math.sin((1 - t) * th) / math.sin(th), math.sin(t * th) / math.sin(th)
        r = [s0 * x + s1 * y for x, y in zip(a, b)]
    n = math.sqrt(sum(x * x for x in r)) or 1.0
    return [x / n for x in r]


def sample_track(t, frame):
    """KeyTime bytes are per-key frame DELTAS (first = 0); absolute key time (s) = cumsum * TimeScale.
    Returns (quat or None, pos or None) at a fractional frame, slerp/lerp between neighbouring keys."""
    times, acc = [], 0
    for dt in t["KeyTime"]:
        acc += dt
        times.append(acc)

    def at(keys):
        if not keys:
            return None
        if len(keys) == 1:
            return keys[0]
        n = min(len(keys), len(times))
        if frame <= times[0]:
            return keys[0]
        for j in range(1, n):
            if frame <= times[j]:
                f = (frame - times[j - 1]) / max(times[j] - times[j - 1], 1e-9)
                return (keys[j - 1], keys[j], f)
        return keys[n - 1]
    q = at(t["KeyQuat"])
    if isinstance(q, tuple):
        q = qslerp(q[0], q[1], q[2])
    p = at(t["KeyPos"])
    if isinstance(p, tuple):
        p = [x + (y - x) * p[2] for x, y in zip(p[0], p[1])]
    return q, p


def pose_from_anim(mesh, anim, seq_name, frame, tracks=None):
    """Local (quat,pos) per mesh bone at a fractional frame of a sequence. Mesh bones are matched to
    animation RefBones by name (as AActor::LinkSkelAnim does - uncertain, by name vs index)."""
    tracks = tracks or anim_tracks(anim)[0]
    si = [i for i, s in enumerate(anim["AnimSeqs"]) if s["Name"].lower() == seq_name.lower()][0]
    mv = anim["Moves"][si]
    ref_names = [b["Name"].lower() for b in anim["RefBones"]]
    mesh_idx = {b["Name"].lower(): i for i, b in enumerate(mesh["RefSkeleton"])}
    local = [(b["Orientation"], b["Position"]) for b in mesh["RefSkeleton"]]
    # Empty BoneIndices (seen on 1-bone prop animations) -> track i drives RefBones[i] (uncertain, inferred).
    bone_list = mv["BoneIndices"] or list(range(len(mv["AnimTracks"])))
    for ti, bidx in enumerate(bone_list):
        mb = mesh_idx.get(ref_names[bidx]) if bidx < len(ref_names) else None
        if mb is None:
            continue
        q, p = sample_track(tracks[si][ti], frame)
        local[mb] = (q or local[mb][0], p or local[mb][1])
    return local


def render(mesh, path, verts=None, bones=None):
    from PIL import Image, ImageDraw
    verts = verts or mesh["Points"]
    W, H = 900, 600
    img = Image.new("RGB", (W, H), (255, 255, 255))
    d = ImageDraw.Draw(img)
    xs = [v[0] for v in verts]
    ys = [v[1] for v in verts]
    zs = [v[2] for v in verts]
    span = max(max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)) or 1
    s = (H - 40) / span
    # three views: front (Y,Z), side (X,Z), top (X,Y)
    views = [(1, 2, 0), (0, 2, 300), (0, 1, 600)]
    wl = wedge_list(mesh)
    for a, b, ox in views:
        ca = (min(v[a] for v in verts) + max(v[a] for v in verts)) / 2
        cb = (min(v[b] for v in verts) + max(v[b] for v in verts)) / 2

        def P(v):
            return (ox + 150 + (v[a] - ca) * s * 0.5, H / 2 - (v[b] - cb) * s * 0.9)
        for fc in mesh["Faces"]:
            pts = [P(verts[wl[fc[k]][0]]) for k in range(3)]
            d.polygon(pts, outline=(120, 120, 160))
        if bones and "RefSkeleton" in mesh:
            for i, (q, p) in enumerate(bones):
                par = mesh["RefSkeleton"][i]["ParentIndex"]
                if i and par != i:
                    d.line([P(bones[par][1]), P(p)], fill=(220, 0, 0), width=2)
    img.save(path)


# ----------------------------------------------------------------------------- CLI
def main(argv):
    if len(argv) < 2:
        print(__doc__)
        return 1
    cmd = argv[1]
    if cmd == "census":
        census(argv[2], argv[3])
    elif cmd == "dump":
        p = upkg.load(argv[2])
        o = read_object(p, p.find(argv[3]))
        print(json.dumps(summarize(o), indent=1, default=str))
    elif cmd == "export":
        p = upkg.load(argv[2])
        anim = argv[4] if len(argv) > 5 else None
        export(p, argv[3], anim, argv[-1])
    elif cmd == "batch":
        batch(argv[2], argv[3])
    elif cmd == "render":
        p = upkg.load(argv[2])
        mesh = read_object(p, p.find(argv[3]))
        if mesh["class"] != "SkeletalMesh":
            render(mesh, argv[4], lod_frame_verts(mesh, int(argv[5]) if len(argv) > 5 else 0))
        elif len(argv) > 5:
            anim = read_object(p, p.find(argv[5]))
            parents = [b["ParentIndex"] for b in mesh["RefSkeleton"]]
            pose = bone_globals(pose_from_anim(mesh, anim, argv[6], float(argv[7])), parents)
            render(mesh, argv[4], skin_points(mesh, pose), pose)
        else:
            bind = bind_globals(mesh)
            render(mesh, argv[4], skin_points(mesh, bind), bind)
    else:
        print(__doc__)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
