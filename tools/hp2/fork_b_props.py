"""Tagged-property value decoder (UE1 v61-v79) used by HP2 levels/content scripts.

Wraps tools/upkg read_prop_tags (which leaves values raw) and turns values into Python
objects. Known struct layouts are decoded by struct name; anything else is returned as hex.
Candidate for consolidation into the shared upkg library.
"""
from __future__ import annotations

import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "upkg"))
import upkg  # noqa: E402

STRUCTS = {
    "Vector": ("<3f", 12),
    "Rotator": ("<3i", 12),
    "Color": ("<4B", 4),
    "Plane": ("<4f", 16),
    "Scale": ("<3fiB", 17),  # Scale vector, SheerRate, SheerAxis
}


def decode_value(pkg: upkg.Package, t: upkg.PropTag):
    d = pkg.data
    o = t.value_offset
    if t.type == "Bool":
        return bool(t.bool_value)
    if t.type == "Byte":
        return d[o] if t.size == 1 else d[o:o + t.size].hex()
    if t.type == "Int":
        return struct.unpack_from("<i", d, o)[0]
    if t.type == "Float":
        return round(struct.unpack_from("<f", d, o)[0], 4)
    if t.type in ("Object", "Class"):
        r = upkg.Reader(d, o)
        return pkg.obj_path(r.index())
    if t.type == "Name":
        r = upkg.Reader(d, o)
        return pkg.name_at(r)
    if t.type in ("Str", "String"):
        r = upkg.Reader(d, o)
        try:
            return r.fstring()
        except Exception:
            return d[o:o + t.size].split(b"\0")[0].decode("latin-1")
    if t.type == "Struct":
        if t.struct_name in STRUCTS:
            fmt, sz = STRUCTS[t.struct_name]
            if t.size == sz:
                v = struct.unpack_from(fmt, d, o)
                return tuple(round(x, 3) if isinstance(x, float) else x for x in v)
        if t.struct_name == "PointRegion" and t.size >= 6:
            r = upkg.Reader(d, o)
            zone = pkg.obj_path(r.index())
            leaf = r.i32()
            zn = r.u8()
            return (zone, leaf, zn)
        return f"{t.struct_name}:{d[o:o + t.size].hex()}"
    return d[o:o + t.size].hex()


def read_props(pkg: upkg.Package, e: upkg.Export) -> tuple[dict, int]:
    """Returns ({name or name[i]: value}, body_end_offset)."""
    r = upkg.object_body_start(pkg, e)
    tags = upkg.read_prop_tags(pkg, r, e.offset + e.size)
    out = {}
    for t in tags:
        key = t.name if t.array_index == 0 and t.type != "Bool" else f"{t.name}[{t.array_index}]"
        if t.type == "Bool":
            key = t.name
        try:
            out[key] = decode_value(pkg, t)
        except Exception as ex:  # keep going, record the failure
            out[key] = f"<decode error {ex}>"
    return out, r.p
