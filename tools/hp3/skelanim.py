"""UE2 MeshAnimation (.ukx) reader: reference bones, motion chunks (compressed quaternion/position
tracks), and animation sequences (name, frames, rate, groups, notifies). Also a SkeletalMesh
header probe (LodMesh base fields + RefSkeleton search).

MeshAnimation layout (verified: parse ends exactly at the export end for every MeshAnimation):
  tagged props ('None')
  i32 Version
  TArray<FNamedBone{FName Name; u32 Flags; i32 ParentIndex}> RefBones
  TArray<MotionChunk{FVector RootSpeed3D; f32 TrackTime; i32 StartBone; u32 Flags;
                     TArray<i32> BoneIndices;
                     TArray<AnalogTrack{u32 Flags; TArray<FQuat> KeyQuat; TArray<FVector> KeyPos;
                                        TArray<f32> KeyTime}> AnimTracks;
                     AnalogTrack RootTrack}> Moves
  TArray<FMeshAnimSeq{FName Name; TArray<FName> Groups; i32 StartFrame; i32 NumFrames;
                      TArray<{f32 Time; FName Function; UObject* NotifyObject}> Notifys; f32 Rate}> AnimSeqs

Usage: python -I tools/hp3/skelanim.py <HP3 root> <outdir>
"""
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402
import upkg  # noqa: E402


def read_track(r):
    flags = r.u32()
    nq = r.index()
    q = struct.unpack_from(f"<{4 * nq}f", r.d, r.p)
    r.p += 16 * nq
    npos = r.index()
    p = struct.unpack_from(f"<{3 * npos}f", r.d, r.p)
    r.p += 12 * npos
    nt = r.index()
    t = struct.unpack_from(f"<{nt}f", r.d, r.p)
    r.p += 4 * nt
    return flags, nq, npos, nt, q, p, t


def read_meshanim(pkg, e):
    r = hp3lib.obj_header(pkg, e)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    a = {"version": r.i32()}
    a["bones"] = [(pkg.name_at(r), r.u32(), r.i32()) for _ in range(r.index())]
    moves = []
    for _ in range(r.index()):
        root_speed = struct.unpack("<3f", r.bytes(12))
        track_time = r.f32()
        start_bone = r.i32()
        flags = r.u32()
        bidx = [r.i32() for _ in range(r.index())]
        tracks = [read_track(r) for _ in range(r.index())]
        root = read_track(r)
        extra = r.u8()  # KW/v129 extra byte per MotionChunk (not in UT2004); value recorded
        moves.append(dict(root_speed=root_speed, track_time=track_time, start_bone=start_bone, flags=flags,
                          bone_indices=bidx, tracks=tracks, root=root, extra=extra))
    a["moves"] = moves
    seqs = []
    for _ in range(r.index()):
        kw_lead = r.f32()  # HP3 addition: leading f32 per sequence (0.5 / 0.0 seen); meaning uncertain
        name = pkg.name_at(r)
        groups = [pkg.name_at(r) for _ in range(r.index())]
        start, nfr = r.i32(), r.i32()
        notifys = []
        for _ in range(r.index()):
            t = r.f32()
            fn = pkg.name_at(r)
            obj = r.index()
            notifys.append((t, fn, pkg.obj_path(obj) if obj else "None"))
        rate = r.f32()
        seqs.append(dict(kw_lead=kw_lead, name=name, groups=groups, start=start, frames=nfr, notifys=notifys, rate=rate))
    a["seqs"] = seqs
    a["end_ok"] = r.p == e.offset + e.size
    a["leftover"] = e.offset + e.size - r.p
    return a


def main(argv):
    root, outdir = argv[1], argv[2]
    os.makedirs(outdir, exist_ok=True)
    ps = hp3lib.PackageSet(root)
    summ = open(os.path.join(outdir, "meshanim_report.tsv"), "w", encoding="utf-8")
    summ.write("package\tanimation\tversion\tbones\tmoves\tsequences\tkeys_total\tparse_end_ok\n")
    adir = os.path.join(root, "Animations")
    for f in sorted(os.listdir(adir)):
        pn = os.path.splitext(f)[0]
        pkg = ps.get(pn)
        for e in pkg.exports:
            if e.class_name != "MeshAnimation":
                continue
            try:
                a = read_meshanim(pkg, e)
            except Exception as ex:
                summ.write(f"{pn}\t{e.path}\terror {ex}\n")
                continue
            keys = sum(t[1] for m in a["moves"] for t in m["tracks"])
            summ.write(f"{pn}\t{e.path}\t{a['version']}\t{len(a['bones'])}\t{len(a['moves'])}\t{len(a['seqs'])}\t"
                       f"{keys}\t{a['end_ok']}\n")
            od = os.path.join(outdir, pn)
            os.makedirs(od, exist_ok=True)
            with open(os.path.join(od, e.name + ".anims.txt"), "w", encoding="utf-8") as fo:
                fo.write(f"# {pn}.{e.name} version={a['version']} bones={len(a['bones'])}\n# bones:\n")
                for i, (bn, fl, par) in enumerate(a["bones"]):
                    fo.write(f"  {i:3d} {bn} parent={par} flags={fl:#x}\n")
                fo.write("# sequences: name frames rate(fps) duration_s groups notifies\n")
                for s, m in zip(a["seqs"], a["moves"] + [None] * len(a["seqs"])):
                    dur = s["frames"] / s["rate"] if s["rate"] else 0
                    nk = max((t[1] for t in m["tracks"]), default=0) if m else 0
                    fo.write(f"  {s['name']:32s} frames={s['frames']:4d} rate={s['rate']:.3g} dur={dur:.3f}s "
                             f"groups={','.join(s['groups'])} maxkeys={nk} lead={s['kw_lead']:g} "
                             f"notifies={'; '.join(f'{t:.3f}:{fn}:{ob}' for t, fn, ob in s['notifys'])}\n")
        ps.cache.pop(pn.lower(), None)
    summ.close()
    print(open(os.path.join(outdir, "meshanim_report.tsv")).read())


if __name__ == "__main__":
    main(sys.argv)


# ------------------------------------------------------------------------------------------------
# SkeletalMesh (UE2 ULodMesh + USkeletalMesh head). Probe: parse up to and including the
# attachment arrays, which is enough for the bind-pose skeleton. Field order follows the UE2
# (UT2004-era) layout; each step is sanity-checked against the data.
def _arr(r, size):
    n = r.index()
    start = r.p
    r.p += n * size
    return n, start


def read_skelmesh_head(pkg, e):
    r = hp3lib.obj_header(pkg, e)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    m = {}
    m["bbox"] = struct.unpack("<6f", r.bytes(24)), r.u8()
    m["sphere"] = struct.unpack("<4f", r.bytes(16))
    m["lod_version"] = r.i32()
    m["vertex_count"] = r.i32()
    m["verts"] = _arr(r, 4)[0]
    m["textures"] = [pkg.obj_path(r.index()) for _ in range(r.index())]
    m["mesh_scale"] = struct.unpack("<3f", r.bytes(12))
    m["mesh_origin"] = struct.unpack("<3f", r.bytes(12))
    m["rot_origin"] = struct.unpack("<3i", r.bytes(12))
    m["face_level"] = _arr(r, 2)[0]
    m["faces"] = _arr(r, 8)[0]
    m["collapse_wedge_thus"] = _arr(r, 2)[0]
    m["lod_wedges"] = _arr(r, 10)[0]
    m["lod_materials"] = _arr(r, 8)[0]
    m["lod_params"] = struct.unpack("<3fi2f", r.bytes(24))
    if m["lod_version"] >= 3:
        has_imp = r.i32()
        sprite = r.index()
        r.bytes(12 + 12 + 12)    # ImpScale, ImpLocation, ImpRotation
        r.bytes(16)              # ImpSpaceMode, ImpDrawMode, ImpLightMode + one more i32 (4 ints; verified)
        m["impostor"] = has_imp
    if m["lod_version"] >= 4:
        m["skin_tess"] = r.f32()
    m["points2"] = _arr(r, 12)[0]
    bones = []
    for _ in range(r.index()):
        name = pkg.name_at(r)
        flags = r.u32()
        q = struct.unpack("<4f", r.bytes(16))
        pos = struct.unpack("<3f", r.bytes(12))
        length, xs, ys, zs = struct.unpack("<4f", r.bytes(16))
        nchild, parent = r.i32(), r.i32()
        bones.append((name, parent, q, pos))
    m["ref_skeleton"] = bones
    anim = r.index()
    m["animation"] = pkg.obj_path(anim) if anim else "None"
    m["skeletal_depth"] = r.i32()
    m["weight_indices"] = _arr(r, 8)[0]
    m["bone_influences"] = _arr(r, 4)[0]
    m["attach_aliases"] = [pkg.name_at(r) for _ in range(r.index())]
    m["attach_bones"] = [pkg.name_at(r) for _ in range(r.index())]
    m["attach_coords"] = _arr(r, 48)[0]
    m["head_end"] = r.p - e.offset
    m["size"] = e.size
    return m


def skelmesh_report(root, out):
    ps = hp3lib.PackageSet(root)
    with open(out, "w", encoding="utf-8") as fo:
        fo.write("package\tmesh\tlod_version\tvertex_count\tlod_wedges\tlod_faces\ttextures\tbones\tanimation\t"
                 "attach\tstatus\n")
        adir = os.path.join(root, "Animations")
        for f in sorted(os.listdir(adir)):
            pn = os.path.splitext(f)[0]
            pkg = ps.get(pn)
            for e in pkg.exports:
                if e.class_name != "SkeletalMesh":
                    continue
                try:
                    m = read_skelmesh_head(pkg, e)
                    ok = 0 < len(m["ref_skeleton"]) < 400 and all(-1 <= b[1] < len(m["ref_skeleton"])
                                                                   for b in m["ref_skeleton"])
                    fo.write(f"{pn}\t{e.path}\t{m['lod_version']}\t{m['vertex_count']}\t{m['lod_wedges']}\t"
                             f"{m['faces']}\t{len(m['textures'])}\t{len(m['ref_skeleton'])}\t{m['animation']}\t"
                             f"{','.join(m['attach_aliases'])}\t{'head-ok' if ok else 'suspect'} "
                             f"(+{m['head_end']}/{m['size']})\n")
                except Exception as ex:
                    fo.write(f"{pn}\t{e.path}\t\t\t\t\t\t\t\t\terror {ex}\n")
            ps.cache.pop(pn.lower(), None)
