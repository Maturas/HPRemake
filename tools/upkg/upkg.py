"""Minimal Unreal Engine 1/2 package reader shared by the HP1/HP2/HP3 analyses.

Covers what every package version used by the three games has in common (v61..v129):
header, name table, import table, export table, object references, compact indices,
and a property-tag walker. Format-specific object readers (textures, meshes, sounds,
levels, script bytecode) live in per-game or per-format modules that import this one.

Usage:
    python -I tools/upkg/upkg.py info     <file.u>
    python -I tools/upkg/upkg.py exports  <file.u> [ClassFilter]
    python -I tools/upkg/upkg.py imports  <file.u>
    python -I tools/upkg/upkg.py names    <file.u>
    python -I tools/upkg/upkg.py classes  <file.u>          # export count per class
    python -I tools/upkg/upkg.py scripttext <file.u> <outdir>  # dump embedded .uc source, if present
    python -I tools/upkg/upkg.py raw      <file.u> <ExportPath> <outfile>
"""
from __future__ import annotations

import os
import struct
import sys
from dataclasses import dataclass, field

PACKAGE_TAG = 0x9E2A83C1


class Reader:
    def __init__(self, data: bytes, pos: int = 0):
        self.d = data
        self.p = pos

    def u8(self) -> int:
        v = self.d[self.p]
        self.p += 1
        return v

    def u16(self) -> int:
        v = struct.unpack_from("<H", self.d, self.p)[0]
        self.p += 2
        return v

    def i32(self) -> int:
        v = struct.unpack_from("<i", self.d, self.p)[0]
        self.p += 4
        return v

    def u32(self) -> int:
        v = struct.unpack_from("<I", self.d, self.p)[0]
        self.p += 4
        return v

    def f32(self) -> float:
        v = struct.unpack_from("<f", self.d, self.p)[0]
        self.p += 4
        return v

    def bytes(self, n: int) -> bytes:
        v = self.d[self.p:self.p + n]
        self.p += n
        return v

    def index(self) -> int:
        """Unreal compact index (FCompactIndex)."""
        b0 = self.u8()
        neg = b0 & 0x80
        v = b0 & 0x3F
        if b0 & 0x40:
            shift = 6
            while True:
                b = self.u8()
                v |= (b & 0x7F) << shift
                shift += 7
                if not (b & 0x80) or shift > 27:
                    break
        return -v if neg else v

    def fstring(self) -> str:
        n = self.index()
        if n == 0:
            return ""
        if n < 0:  # UTF-16
            raw = self.bytes(-n * 2)
            return raw.decode("utf-16-le", "replace").rstrip("\x00")
        raw = self.bytes(n)
        return raw.decode("latin-1").rstrip("\x00")


@dataclass
class Import:
    class_package: str
    class_name: str
    package: int
    name: str


@dataclass
class Export:
    index: int  # 0-based
    class_ref: int
    super_ref: int
    package: int
    name: str
    flags: int
    size: int
    offset: int
    class_name: str = ""
    path: str = ""


@dataclass
class Package:
    path: str
    data: bytes
    version: int = 0
    licensee: int = 0
    flags: int = 0
    names: list = field(default_factory=list)
    name_flags: list = field(default_factory=list)
    imports: list = field(default_factory=list)
    exports: list = field(default_factory=list)
    guid: bytes = b""

    # ---- object references -------------------------------------------------
    def obj_name(self, ref: int) -> str:
        if ref > 0:
            return self.exports[ref - 1].name
        if ref < 0:
            return self.imports[-ref - 1].name
        return "None"

    def obj_path(self, ref: int) -> str:
        parts = []
        guard = 0
        while ref != 0 and guard < 64:
            if ref > 0:
                e = self.exports[ref - 1]
                parts.append(e.name)
                ref = e.package
            else:
                i = self.imports[-ref - 1]
                parts.append(i.name)
                ref = i.package
            guard += 1
        return ".".join(reversed(parts))

    def class_of(self, e: Export) -> str:
        if e.class_ref == 0:
            return "Class"
        return self.obj_name(e.class_ref)

    def find(self, path: str) -> Export | None:
        low = path.lower()
        for e in self.exports:
            if e.path.lower() == low or e.name.lower() == low:
                return e
        return None

    def export_data(self, e: Export) -> bytes:
        return self.data[e.offset:e.offset + e.size]

    def name_at(self, r: Reader) -> str:
        idx = r.index()
        n = self.names[idx] if 0 <= idx < len(self.names) else f"<badname {idx}>"
        return n


def load(path: str) -> Package:
    with open(path, "rb") as f:
        data = f.read()
    pkg = Package(path=path, data=data)
    r = Reader(data)
    tag = r.u32()
    if tag != PACKAGE_TAG:
        raise ValueError(f"{path}: not an Unreal package (tag {tag:#x})")
    pkg.version = r.u16()
    pkg.licensee = r.u16()
    pkg.flags = r.u32()
    name_count, name_off = r.i32(), r.i32()
    export_count, export_off = r.i32(), r.i32()
    import_count, import_off = r.i32(), r.i32()
    if pkg.version >= 68:
        pkg.guid = r.bytes(16)

    # names
    r.p = name_off
    for _ in range(name_count):
        if pkg.version >= 64:
            s = r.fstring()
        else:
            start = r.p
            while data[r.p] != 0:
                r.p += 1
            s = data[start:r.p].decode("latin-1")
            r.p += 1
        pkg.names.append(s)
        pkg.name_flags.append(r.u32())

    # imports
    r.p = import_off
    for _ in range(import_count):
        cp = pkg.names[r.index()]
        cn = pkg.names[r.index()]
        pk = r.i32()
        nm = pkg.names[r.index()]
        pkg.imports.append(Import(cp, cn, pk, nm))

    # exports
    r.p = export_off
    for i in range(export_count):
        cls = r.index()
        sup = r.index()
        pk = r.i32()
        nm = pkg.names[r.index()]
        fl = r.u32()
        size = r.index()
        off = r.index() if size > 0 else 0
        pkg.exports.append(Export(i, cls, sup, pk, nm, fl, size, off))

    for e in pkg.exports:
        e.class_name = pkg.class_of(e)
        e.path = pkg.obj_path(e.index + 1)
    return pkg


# ---- property tags ------------------------------------------------------------
PROP_TYPES = {
    1: "Byte", 2: "Int", 3: "Bool", 4: "Float", 5: "Object", 6: "Name", 7: "String",
    8: "Class", 9: "Array", 10: "Struct", 11: "Vector", 12: "Rotator", 13: "Str",
    14: "Map", 15: "FixedArray",
}


@dataclass
class PropTag:
    name: str
    type: str
    size: int
    array_index: int
    bool_value: bool | None
    struct_name: str | None
    value_offset: int


def read_prop_tags(pkg: Package, r: Reader, limit: int) -> list[PropTag]:
    """Walk tagged properties until 'None'. Values are left raw (offset+size) for callers."""
    tags = []
    while r.p < limit:
        name = pkg.name_at(r)
        if name == "None":
            break
        info = r.u8()
        ptype = info & 0x0F
        size_code = (info >> 4) & 0x07
        is_array = bool(info & 0x80)
        struct_name = None
        if ptype == 10:
            struct_name = pkg.name_at(r)
        size = {0: 1, 1: 2, 2: 4, 3: 12, 4: 16}.get(size_code)
        if size is None:
            size = r.u8() if size_code == 5 else r.u16() if size_code == 6 else r.i32()
        array_index = 0
        bool_value = None
        if ptype == 3:
            bool_value = is_array
        elif is_array:
            b = r.u8()
            if b & 0x80 == 0:
                array_index = b
            elif b & 0xC0 == 0x80:
                array_index = ((b & 0x7F) << 8) | r.u8()
            else:
                array_index = ((b & 0x3F) << 24) | (r.u8() << 16) | (r.u8() << 8) | r.u8()
        tags.append(PropTag(name, PROP_TYPES.get(ptype, f"?{ptype}"), size, array_index,
                            bool_value, struct_name, r.p))
        r.p += size if ptype != 3 else 0
    return tags


RF_HAS_STACK = 0x02000000


def object_body_start(pkg: Package, e: Export) -> Reader:
    """Reader positioned after the UObject header (state frame), i.e. at the property tags."""
    r = Reader(pkg.data, e.offset)
    if e.flags & RF_HAS_STACK:
        # FStateFrame: Node, StateNode, ProbeMask (QWORD), LatentAction (INT), Offset if Node.
        # Uncertain for licensee builds; verify per game against a known actor.
        node = r.index()
        r.index()
        r.bytes(8)
        r.i32()
        if node != 0:
            r.index()
    return r


def read_textbuffer(pkg: Package, e: Export) -> str:
    r = object_body_start(pkg, e)
    end = e.offset + e.size
    read_prop_tags(pkg, r, end)
    r.i32()  # Pos
    r.i32()  # Top
    return r.fstring()


# ---- CLI ------------------------------------------------------------------------
def _cmd_info(pkg: Package):
    print(f"file      {pkg.path}")
    print(f"version   {pkg.version}  licensee {pkg.licensee}  flags {pkg.flags:#010x}")
    print(f"names     {len(pkg.names)}")
    print(f"imports   {len(pkg.imports)}")
    print(f"exports   {len(pkg.exports)}")
    deps = sorted({i.name for i in pkg.imports if i.package == 0})
    print(f"depends   {', '.join(deps)}")


def _cmd_classes(pkg: Package):
    counts: dict[str, int] = {}
    for e in pkg.exports:
        counts[e.class_name] = counts.get(e.class_name, 0) + 1
    for k, v in sorted(counts.items(), key=lambda kv: -kv[1]):
        print(f"{v:7d}  {k}")


def _cmd_scripttext(pkg: Package, outdir: str):
    os.makedirs(outdir, exist_ok=True)
    n = 0
    fails = 0
    for e in pkg.exports:
        if e.class_name != "TextBuffer" or e.size <= 0:
            continue
        try:
            text = read_textbuffer(pkg, e)
        except Exception as ex:  # report, keep going
            fails += 1
            print(f"FAIL {e.path}: {ex}", file=sys.stderr)
            continue
        if not text.strip():
            continue
        owner = pkg.obj_name(e.package) if e.package else e.name
        fn = os.path.join(outdir, f"{owner}.uc" if e.name == "ScriptText" else f"{owner}.{e.name}.txt")
        with open(fn, "w", encoding="utf-8", newline="\n") as f:
            f.write(text.replace("\r\n", "\n"))
        n += 1
    print(f"{n} script texts written to {outdir} ({fails} failures)")


def main(argv):
    if len(argv) < 3:
        print(__doc__)
        return 1
    cmd, path = argv[1], argv[2]
    pkg = load(path)
    if cmd == "info":
        _cmd_info(pkg)
    elif cmd == "names":
        for i, n in enumerate(pkg.names):
            print(i, n)
    elif cmd == "imports":
        for i, imp in enumerate(pkg.imports):
            print(f"{-i - 1:6d} {imp.class_package}.{imp.class_name:20s} {pkg.obj_path(-i - 1)}")
    elif cmd == "exports":
        flt = argv[3].lower() if len(argv) > 3 else None
        for e in pkg.exports:
            if flt and e.class_name.lower() != flt:
                continue
            print(f"{e.index + 1:6d} {e.class_name:20s} {e.path:60s} size={e.size} off={e.offset} flags={e.flags:#x}")
    elif cmd == "classes":
        _cmd_classes(pkg)
    elif cmd == "scripttext":
        _cmd_scripttext(pkg, argv[3])
    elif cmd == "raw":
        e = pkg.find(argv[3])
        if not e:
            print("not found")
            return 1
        with open(argv[4], "wb") as f:
            f.write(pkg.export_data(e))
        print(f"{e.size} bytes")
    else:
        print(__doc__)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
