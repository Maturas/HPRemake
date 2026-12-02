"""Shared helpers for the HP2 asset readers (textures, fonts, sounds).

Thin layer over tools/upkg/upkg.py (not edited): decodes tagged-property VALUES for the simple
types an asset reader needs, and returns the reader position right after the 'None' tag, where
the class-specific native serialisation begins.
"""
from __future__ import annotations

import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "upkg"))
import upkg  # noqa: E402

PKG_TAG = b"\xc1\x83\x2a\x9e"


def is_package(path: str) -> bool:
    try:
        with open(path, "rb") as f:
            return f.read(4) == PKG_TAG
    except OSError:
        return False


def iter_packages(root: str):
    for dp, _dn, fns in os.walk(root):
        for fn in sorted(fns):
            p = os.path.join(dp, fn)
            if is_package(p):
                yield p


def decode_props(pkg: upkg.Package, e: upkg.Export):
    """Return (props, reader). props maps name -> value (array elements as name[i]).
    Values: Byte/Int/Float/Bool/Name/Object(ref int) decoded; Struct Color -> (r,g,b,a);
    other structs/strings -> raw bytes."""
    r = upkg.object_body_start(pkg, e)
    end = e.offset + e.size
    tags = upkg.read_prop_tags(pkg, r, end)
    props = {}
    d = pkg.data
    for t in tags:
        key = t.name if t.array_index == 0 else f"{t.name}[{t.array_index}]"
        o = t.value_offset
        if t.type == "Bool":
            v = t.bool_value
        elif t.type == "Byte":
            v = d[o]
        elif t.type == "Int":
            v = struct.unpack_from("<i", d, o)[0]
        elif t.type == "Float":
            v = struct.unpack_from("<f", d, o)[0]
        elif t.type in ("Object", "Name", "Class"):
            rr = upkg.Reader(d, o)
            idx = rr.index()
            v = pkg.names[idx] if t.type == "Name" else idx
        elif t.type == "Struct" and t.struct_name == "Color" and t.size == 4:
            v = tuple(d[o:o + 4])  # stored B,G,R,A? kept raw order
        else:
            v = bytes(d[o:o + t.size])
        props[key] = v
    return props, r


def safe_name(s: str) -> str:
    return "".join(c if c.isalnum() or c in "._-" else "_" for c in s)


def export_relpath(e: upkg.Export) -> list[str]:
    """Group path parts below the package (Package.Group.Name -> ['Group', 'Name'])."""
    parts = e.path.split(".")
    return [safe_name(p) for p in parts]
