"""UModel (BSP) and ULevel header reader for HP2 maps (v79). Verified to end exactly at the
export end on every map (see levels.py report).

ULevel (after tagged props): i32 DbNum, i32 DbMax, DbNum x compact actor refs;
  FURL {FString Protocol, Host, Map, Portal; TArray<FString> Op; i32 Port; i32 Valid};
  compact Model ref; ... (ReachSpecs etc. not parsed)

UModel (after tagged props):
  FBox BoundingBox (25B), FSphere BoundingSphere (16B)
  TArray<FVector> Vectors, TArray<FVector> Points
  TArray<FBspNode> Nodes: FPlane(16) u64 ZoneMask u8 NodeFlags, 7 x compact (iVertPool,iSurf,
      iBack,iFront,iPlane,iCollisionBound,iRenderBound), u8 iZone[2], u8 NumVertices, i32 iLeaf[2]
  TArray<FBspSurf> Surfs: compact Texture, u32 PolyFlags, 6 x compact (pBase,vNormal,vTextureU,
      vTextureV,iLightMap,iBrushPoly), i16 PanU, i16 PanV, compact Actor
  TArray<FVert> Verts: compact pVertex, compact iSide
  i32 NumSharedSides, i32 NumZones, NumZones x {compact ZoneActor, u64 Connectivity, u64 Visibility}
  compact Polys
  TArray<FLightMapIndex> LightMap: i32 DataOffset, FVector Pan, compact UClamp, compact VClamp,
      f32 UScale, f32 VScale, i32 iLightActors
  TArray<u8> LightBits, TArray<FBox> Bounds, TArray<i32> LeafHulls,
  TArray<FLeaf> Leaves: 3 x compact (iZone,iPermeating,iVolumetric), u64 VisibleZones
  TArray<AActor*> Lights, i32 RootOutside, i32 Linked
"""
from __future__ import annotations

import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "upkg"))
import upkg  # noqa: E402


def read_level(pkg: upkg.Package, e: upkg.Export) -> dict:
    r = upkg.object_body_start(pkg, e)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    n, mx = r.i32(), r.i32()
    actors = [r.index() for _ in range(n)]
    url = [r.fstring() for _ in range(4)]
    ops = [r.fstring() for _ in range(r.index())]
    port, valid = r.i32(), r.i32()
    model = r.index()
    return {"actors": actors, "dbmax": mx, "url": url, "url_ops": ops, "port": port, "valid": valid,
            "model": model}


def read_model(pkg: upkg.Package, e: upkg.Export) -> dict:
    r = upkg.object_body_start(pkg, e)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    o = {}
    r.p += 25 + 16
    for k in ("vectors", "points"):
        n = r.index()
        r.p += 12 * n
        o[k] = n
    n = r.index()
    o["nodes"] = n
    for _ in range(n):
        r.p += 25
        for _ in range(7):
            r.index()
        r.p += 11
    n = r.index()
    o["surfs"] = n
    lm = 0
    for _ in range(n):
        r.index()
        r.u32()
        for k in range(6):
            v = r.index()
            if k == 4 and v != -1:
                lm += 1
        r.p += 4
        r.index()
    o["surfs_with_lightmap"] = lm
    n = r.index()
    o["verts"] = n
    for _ in range(n):
        r.index()
        r.index()
    o["sharedsides"] = r.i32()
    nz = r.i32()
    o["zones"] = nz
    for _ in range(nz):
        r.index()
        r.p += 16
    o["polys"] = pkg.obj_path(r.index())
    n = r.index()
    o["lightmaps"] = n
    for _ in range(n):
        r.p += 16
        r.index()
        r.index()
        r.p += 12
    n = r.index()
    o["lightbits_bytes"] = n
    r.p += n
    n = r.index()
    o["bounds"] = n
    r.p += 25 * n
    n = r.index()
    o["leafhulls"] = n
    r.p += 4 * n
    n = r.index()
    o["leaves"] = n
    for _ in range(n):
        r.index()
        r.index()
        r.index()
        r.p += 8
    n = r.index()
    o["lights"] = n
    for _ in range(n):
        r.index()
    o["rootoutside"], o["linked"] = r.i32(), r.i32()
    o["_ok"] = r.p == e.offset + e.size
    o["_left"] = e.offset + e.size - r.p
    return o
