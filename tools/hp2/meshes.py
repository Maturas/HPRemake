"""HP2 mesh/animation reader: USkeletalMesh, UAnimation (KnowWonder compressed keys), ULodMesh.

Layouts (verified byte-exact on every export: the parser must end exactly at export end):

  USkeletalMesh (v79, class Engine.SkeletalMesh; follows UT-436 style ULodMesh -> USkeletalMesh)
    [tagged properties, usually just 'None']
    UPrimitive: FBox BoundingBox (6f + u8 valid = 25B), FSphere BoundingSphere (4f)
    UMesh: TLazyArray Verts, TLazyArray Tris (i32 skip-pos + index count; empty for skeletal),
           TArray<FMeshAnimSeq> AnimSeqs, TLazyArray Connects, FBox, FSphere,
           TLazyArray VertLinks, TArray<UTexture*> Textures, TArray<FBox> BoundingBoxes,
           TArray<FSphere> BoundingSpheres, i32 FrameVerts, i32 AnimFrames, u32 AndFlags,
           u32 OrFlags, FVector Scale, FVector Origin, FRotator RotOrigin, i32 CurPoly,
           i32 CurVertex, TArray<f32> TextureLOD
    ULodMesh: TArray<u16> CollapsePointThus, TArray<u16> FaceLevel,
           TArray<FMeshFace{u16 iWedge[3], u16 MaterialIndex}> Faces, TArray<u16> CollapseWedgeThus,
           TArray<FMeshWedge{u16 iVertex, u8 U, u8 V}> Wedges,
           TArray<FMeshMaterial{u32 PolyFlags, i32 TextureIndex}> Materials,
           TArray<FMeshFace> SpecialFaces, i32 ModelVerts, i32 SpecialVerts, f32 MeshScaleMax,
           f32 LODHysteresis, f32 LODStrength, i32 LODMinVerts, f32 LODMorph, f32 LODZDisplace,
           TArray<u16> RemapAnimVerts, i32 OldFrameVerts
    USkeletalMesh: TArray<FMeshExtWedge{u16 iVertex,u16 Flags,f32 U,f32 V}> ExtWedges,
           TArray<FVector> Points, TArray<FMeshBone> RefSkeleton,
           TArray<FBoneInfIndex{u16 WeightIndex,u16 Number,u16 DetailA,u16 DetailB}> BoneWeightIdx,
           TArray<FBoneInfluence{u16 PointIndex,u16 BoneWeight(/65535)}> BoneWeights,
           TArray<FVector> LocalPoints, i32 SkeletalDepth, UAnimation* DefaultAnimation,
           i32 WeaponBoneIndex, FCoords WeaponAdjust (4 x FVector)
      FMeshBone = FName Name, u32 Flags, FQuat Orientation(xyzw), FVector Position, f32 Length,
                  f32 XSize, YSize, ZSize, i32 NumChildren, i32 ParentIndex

  UAnimation (class Engine.Animation) - KnowWonder-specific key compression:
    [tagged props]
    TArray<FNamedBone{FName Name, u32 Flags, i32 ParentIndex}> RefBones
    TArray<MotionChunk> Moves; MotionChunk = FVector RootSpeed3D, f32 TrackTime, i32 StartBone,
        u32 Flags, TArray<i32> BoneIndices, TArray<TrackHdr> AnimTracks   (NO RootTrack)
      TrackHdr = u32 Flags, idx nQuat, idx nPos, idx nTime, f32 PosScale, f32 TimeScale
    TArray<FMeshAnimSeq{FName Name, FName Group, i32 StartFrame, i32 NumFrames,
                        TArray<{f32 Time, FName Function}> Notifys, f32 Rate}> AnimSeqs
    Key pools, consumed track by track in Moves order:
      idx nQ, nQ x (i16 x,y,z): component = sin(raw/32767 * pi/2); w = +sqrt(1-x^2-y^2-z^2)
      idx nP, nP x (i16 x,y,z): component = raw/32767 * PosScale
      idx nT, nT x u8: frame deltas; time(k) = sum(bytes[0..k]) * TimeScale  (TimeScale=1/30)

  ULodMesh (UnrealShare.u '8Ball3rd' only): UMesh part with real lazy Verts (packed u32
    X:11 Y:11 Z:10) and Tris, then ULodMesh fields as above.

python -I tools/hp2/meshes.py census <out_dir> <pkg> [pkg ...]
python -I tools/hp2/meshes.py export <out_dir> <pkg> <SkeletalMeshName> [AnimationName]
"""
from __future__ import annotations

import csv
import json
import math
import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "upkg"))
import upkg  # noqa: E402


class R(upkg.Reader):
    def vec(self):
        v = struct.unpack_from("<3f", self.d, self.p)
        self.p += 12
        return v

    def box(self):
        v = struct.unpack_from("<6fB", self.d, self.p)
        self.p += 25
        return v

    def sphere(self):
        v = struct.unpack_from("<4f", self.d, self.p)
        self.p += 16
        return v

    def arr(self, fmt):
        n = self.index()
        sz = struct.calcsize("<" + fmt)
        out = [struct.unpack_from("<" + fmt, self.d, self.p + i * sz) for i in range(n)]
        self.p += n * sz
        return out

    def lazy(self, fmt):
        _skip = self.i32()
        return self.arr(fmt)


def body(pkg, e) -> R:
    r = R(pkg.data, upkg.object_body_start(pkg, e).p)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    return r


def read_anim_seqs(pkg, r):
    seqs = []
    for _ in range(r.index()):
        name = pkg.names[r.index()]
        group = pkg.names[r.index()]
        start, nframes = r.i32(), r.i32()
        notifys = [(r.f32(), pkg.names[r.index()]) for _ in range(r.index())]
        rate = r.f32()
        seqs.append({"name": name, "group": group, "start": start, "frames": nframes,
                     "notifys": notifys, "rate": rate})
    return seqs


def read_umesh(pkg, r, lod_verts=False):
    m = {}
    m["bbox"] = r.box()
    m["bsphere"] = r.sphere()
    m["verts"] = r.lazy("I")
    m["tris"] = r.lazy("3H6BIi")
    m["animseqs_mesh"] = read_anim_seqs(pkg, r)
    m["connects"] = r.lazy("ii")
    r.box()
    r.sphere()
    m["vertlinks"] = r.lazy("i")
    m["textures"] = [pkg.obj_path(r.index()) for _ in range(r.index())]
    m["bboxes"] = r.arr("6fB")
    m["bspheres"] = r.arr("4f")
    m["frameverts"], m["animframes"] = r.i32(), r.i32()
    m["andflags"], m["orflags"] = r.u32(), r.u32()
    m["scale"], m["origin"] = r.vec(), r.vec()
    m["rotorigin"] = struct.unpack_from("<3i", r.d, r.p)
    r.p += 12
    m["curpoly"], m["curvertex"] = r.i32(), r.i32()
    m["texturelod"] = [r.f32() for _ in range(r.index())]
    return m


def read_lodmesh(pkg, r, m):
    m["collapsepointthus"] = r.arr("H")
    m["facelevel"] = r.arr("H")
    m["faces"] = r.arr("4H")
    m["collapsewedgethus"] = r.arr("H")
    m["wedges"] = r.arr("HBB")
    m["materials"] = r.arr("Ii")
    m["specialfaces"] = r.arr("4H")
    (m["modelverts"], m["specialverts"], m["meshscalemax"], m["lodhysteresis"], m["lodstrength"],
     m["lodminverts"], m["lodmorph"], m["lodzdisplace"]) = struct.unpack_from("<iifffiff", r.d, r.p)
    r.p += 32
    m["remapanimverts"] = r.arr("H")
    m["oldframeverts"] = r.i32()
    return m


def read_skeletal(pkg, e):
    r = body(pkg, e)
    m = read_umesh(pkg, r)
    read_lodmesh(pkg, r, m)
    m["extwedges"] = r.arr("HHff")
    m["points"] = r.arr("3f")
    bones = []
    for _ in range(r.index()):
        name = pkg.names[r.index()]
        flags = r.u32()
        q = struct.unpack_from("<4f", r.d, r.p)
        r.p += 16
        pos = r.vec()
        length, xs, ys, zs = struct.unpack_from("<4f", r.d, r.p)
        r.p += 16
        nch, parent = r.i32(), r.i32()
        bones.append({"name": name, "flags": flags, "quat": q, "pos": pos, "length": length,
                      "size": (xs, ys, zs), "children": nch, "parent": parent})
    m["bones"] = bones
    m["boneweightidx"] = r.arr("4H")
    m["boneweights"] = r.arr("2H")
    m["localpoints"] = r.arr("3f")
    m["skeletaldepth"] = r.i32()
    m["defaultanimation"] = pkg.obj_path(r.index())
    m["weaponboneindex"] = r.i32()
    m["weaponadjust"] = struct.unpack_from("<12f", r.d, r.p)
    r.p += 48
    m["_end"] = r.p
    m["_ok"] = r.p == e.offset + e.size
    return m


def read_lod(pkg, e):
    r = body(pkg, e)
    m = read_umesh(pkg, r)
    read_lodmesh(pkg, r, m)
    m["_end"] = r.p
    m["_ok"] = r.p == e.offset + e.size
    return m


def qdecode(raw):
    xyz = [math.sin(v / 32767.0 * math.pi / 2) for v in raw]
    w2 = 1.0 - sum(c * c for c in xyz)
    return (*xyz, math.sqrt(w2) if w2 > 0 else 0.0)


def read_animation(pkg, e, decode_keys=True):
    r = body(pkg, e)
    a = {"refbones": [], "moves": []}
    for _ in range(r.index()):
        a["refbones"].append({"name": pkg.names[r.index()], "flags": r.u32(), "parent": r.i32()})
    for _ in range(r.index()):
        mv = {"rootspeed": r.vec(), "tracktime": r.f32(), "startbone": r.i32(), "flags": r.u32()}
        mv["boneindices"] = [r.i32() for _ in range(r.index())]
        mv["tracks"] = []
        for _ in range(r.index()):
            mv["tracks"].append({"flags": r.u32(), "nq": r.index(), "np": r.index(), "nt": r.index(),
                                 "posscale": r.f32(), "timescale": r.f32()})
        a["moves"].append(mv)
    a["seqs"] = read_anim_seqs(pkg, r)
    nq = r.index()
    qraw = [struct.unpack_from("<3h", r.d, r.p + 6 * i) for i in range(nq)]
    r.p += 6 * nq
    npos = r.index()
    praw = [struct.unpack_from("<3h", r.d, r.p + 6 * i) for i in range(npos)]
    r.p += 6 * npos
    nt = r.index()
    traw = list(r.d[r.p:r.p + nt])
    r.p += nt
    a["pool_sizes"] = (nq, npos, nt)
    want = [sum(t[k] for mv in a["moves"] for t in mv["tracks"]) for k in ("nq", "np", "nt")]
    a["_pools_match"] = want == [nq, npos, nt]
    a["_end"] = r.p
    a["_ok"] = r.p == e.offset + e.size and a["_pools_match"]
    if decode_keys:
        qi = pi = ti = 0
        for mv in a["moves"]:
            for t in mv["tracks"]:
                t["quats"] = [qdecode(q) for q in qraw[qi:qi + t["nq"]]]
                t["pos"] = [tuple(c / 32767.0 * t["posscale"] for c in p) for p in praw[pi:pi + t["np"]]]
                acc, times = 0, []
                for b in traw[ti:ti + t["nt"]]:
                    acc += b
                    times.append(acc * t["timescale"])
                t["times"] = times
                qi, pi, ti = qi + t["nq"], pi + t["np"], ti + t["nt"]
    return a


# ---- commands --------------------------------------------------------------------------------
def census(outdir, pkgs):
    os.makedirs(outdir, exist_ok=True)
    rows = []
    for path in pkgs:
        pkg = upkg.load(path)
        for e in pkg.exports:
            cn = e.class_name
            if cn not in ("SkeletalMesh", "Animation", "LodMesh", "Mesh"):
                continue
            row = {"package": os.path.basename(path), "name": e.name, "class": cn, "size": e.size}
            try:
                if cn == "SkeletalMesh":
                    m = read_skeletal(pkg, e)
                    row.update(ok=m["_ok"], points=len(m["points"]), wedges=len(m["wedges"]),
                               extwedges=len(m["extwedges"]), faces=len(m["faces"]), bones=len(m["bones"]),
                               weights=len(m["boneweights"]), materials=len(m["materials"]),
                               textures=" ".join(m["textures"]), defanim=m["defaultanimation"])
                elif cn == "Animation":
                    a = read_animation(pkg, e, decode_keys=False)
                    row.update(ok=a["_ok"], bones=len(a["refbones"]), moves=len(a["moves"]),
                               seqs=len(a["seqs"]), keys="/".join(map(str, a["pool_sizes"])),
                               seqnames=" ".join(s["name"] for s in a["seqs"]))
                else:
                    m = read_lod(pkg, e)
                    row.update(ok=m["_ok"], points=len(m["verts"]), faces=len(m["faces"]),
                               wedges=len(m["wedges"]), textures=" ".join(m["textures"]))
            except Exception as ex:
                row.update(ok=False, error=f"{type(ex).__name__}: {ex}")
            rows.append(row)
    keys = []
    for r_ in rows:
        for k in r_:
            if k not in keys:
                keys.append(k)
    with open(os.path.join(outdir, "mesh_census.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, keys)
        w.writeheader()
        w.writerows(rows)
    by = {}
    for r_ in rows:
        k = (r_["package"], r_["class"])
        by.setdefault(k, [0, 0])
        by[k][0] += 1
        by[k][1] += 1 if r_.get("ok") else 0
    for (p, c), (n, ok) in sorted(by.items()):
        print(f"{p:16s} {c:14s} {n:4d} decoded-exact {ok}")
    for r_ in rows:
        if not r_.get("ok"):
            print("FAIL", r_["package"], r_["name"], r_.get("error", "did not end at export end"))


def export(outdir, path, mesh_name, anim_name=None):
    os.makedirs(outdir, exist_ok=True)
    pkg = upkg.load(path)
    e = pkg.find(mesh_name)
    m = read_skeletal(pkg, e)
    # OBJ: Points are reference-pose model-space vertices; Wedges give per-corner UV (bytes/255)
    with open(os.path.join(outdir, f"{mesh_name}.obj"), "w") as f:
        f.write(f"# {mesh_name} from {os.path.basename(path)}; UE units, Z up\n")
        for x, y, z in m["points"]:
            f.write(f"v {x:.5f} {y:.5f} {z:.5f}\n")
        for _iv, u, v in m["wedges"]:
            f.write(f"vt {u / 255.0:.5f} {1 - v / 255.0:.5f}\n")
        cur = None
        for a, b, c, mat in m["faces"]:
            if mat != cur:
                f.write(f"usemtl mat{mat}\n")
                cur = mat
            wa, wb, wc = m["wedges"][a], m["wedges"][b], m["wedges"][c]
            f.write(f"f {wa[0] + 1}/{a + 1} {wb[0] + 1}/{b + 1} {wc[0] + 1}/{c + 1}\n")
    weights = []
    for bi, (wi, num, _da, _db) in enumerate(m["boneweightidx"]):
        for k in range(num):
            pidx, bw = m["boneweights"][wi + k]
            weights.append({"bone": bi, "point": pidx, "weight": bw / 65535.0})
    js = {k: v for k, v in m.items() if k in ("bbox", "textures", "materials", "bones", "skeletaldepth",
                                              "defaultanimation", "weaponboneindex", "meshscalemax",
                                              "scale", "origin", "rotorigin", "_ok")}
    js["counts"] = {"points": len(m["points"]), "wedges": len(m["wedges"]), "faces": len(m["faces"]),
                    "weights": len(weights), "localpoints": len(m["localpoints"])}
    js["weights"] = weights
    with open(os.path.join(outdir, f"{mesh_name}.json"), "w") as f:
        json.dump(js, f, indent=1)
    print(f"{mesh_name}: ok={m['_ok']} points={len(m['points'])} faces={len(m['faces'])} "
          f"bones={len(m['bones'])} weights={len(weights)} textures={m['textures']}")
    if anim_name:
        ea = pkg.find(anim_name)
        a = read_animation(pkg, ea)
        with open(os.path.join(outdir, f"{anim_name}.json"), "w") as f:
            json.dump(a, f)
        print(f"{anim_name}: ok={a['_ok']} bones={len(a['refbones'])} moves={len(a['moves'])} "
              f"seqs={len(a['seqs'])} pools={a['pool_sizes']}")
        for s, mv in list(zip(a["seqs"], a["moves"]))[:5]:
            t = mv["tracks"][0]
            print(f"  seq {s['name']} frames={s['frames']} rate={s['rate']} tracktime={mv['tracktime']:.3f} "
                  f"tracks={len(mv['tracks'])} track0 keys q/p/t={t['nq']}/{t['np']}/{t['nt']} "
                  f"last time={t['times'][-1] if t['times'] else None}")


def main(argv):
    if len(argv) < 4:
        print(__doc__)
        return 1
    if argv[1] == "census":
        census(argv[2], argv[3:])
    elif argv[1] == "export":
        export(argv[2], argv[3], argv[4], argv[5] if len(argv) > 5 else None)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
