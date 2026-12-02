"""HP3 (UE2, package version 129, licensee 0) object readers built on tools/upkg/upkg.py.

Covers: cross-package reference resolution, UObject header, UField/UStruct/UFunction/UState/UClass,
UProperty definitions, UnrealScript bytecode walker/disassembler (UE2 token set), and a typed
tagged-property decoder (class defaults, map actors, any object).

Everything here was checked against the real HP3 files (see docs/analysis/HP3.md for the byte evidence).
"""
from __future__ import annotations

import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "upkg"))
import upkg  # noqa: E402
from upkg import Reader  # noqa: E402

RF_HasStack = 0x02000000
SUBDIRS = ["system", "textures", "StaticMeshes", "Animations", "sounds", "maps", "music"]
EXTS = [".u", ".utx", ".usx", ".ukx", ".uax", ".unr", ".umx"]

CPF_Net = 0x20
FUNC_Net = 0x40
FUNC_Native = 0x400
FUNC_Operator = 0x1000
FUNC_PreOperator = 0x2000
FUNC_Iterator = 0x4
FUNC_Latent = 0x8
FUNC_Final = 0x1
FUNC_Event = 0x800
FUNC_Static = 0x2000 * 0 + 0x2000  # placeholder, real flags printed raw

FUNC_FLAG_NAMES = [
    (0x1, "final"), (0x2, "defined"), (0x4, "iterator"), (0x8, "latent"), (0x10, "preoperator"),
    (0x20, "singular"), (0x40, "net"), (0x80, "netreliable"), (0x100, "simulated"), (0x200, "exec"),
    (0x400, "native"), (0x800, "event"), (0x1000, "operator"), (0x2000, "static"), (0x4000, "nonet?"),
    (0x8000, "const?"), (0x20000, "public"), (0x40000, "private"), (0x80000, "protected"),
    (0x100000, "delegate"),
]
CLASS_FLAG_NAMES = [
    (0x1, "abstract"), (0x2, "compiled"), (0x4, "config"), (0x8, "transient"), (0x10, "parsed"),
    (0x20, "localized"), (0x40, "safereplace"), (0x80, "runtimestatic"), (0x100, "noexport"),
    (0x200, "placeable"), (0x400, "perobjectconfig"), (0x800, "nativereplication"),
    (0x1000, "editinlinenew"), (0x2000, "collapsecategories"), (0x4000, "exportstructs"),
]
PROP_FLAG_NAMES = [
    (0x1, "edit"), (0x2, "const"), (0x4, "input"), (0x8, "exportobject"), (0x10, "optional"),
    (0x20, "net"), (0x40, "editconstarray"), (0x80, "parm"), (0x100, "outparm"), (0x200, "skipparm"),
    (0x400, "returnparm"), (0x800, "coerce"), (0x1000, "native"), (0x2000, "transient"),
    (0x4000, "config"), (0x8000, "localized"), (0x10000, "travel"), (0x20000, "editconst"),
    (0x40000, "globalconfig"), (0x100000, "onlydefault?"), (0x200000, "needctorlink"),
    (0x400000, "editinline"), (0x800000, "edfindable"), (0x1000000, "editinlineuse"),
    (0x2000000, "deprecated"), (0x4000000, "editinlinenotify"),
]


def flagstr(v, table):
    out = [n for b, n in table if v & b]
    rest = v & ~sum(b for b, _ in table)
    if rest:
        out.append(f"{rest:#x}")
    return " ".join(out)


# ------------------------------------------------------------------------------------------------
class PackageSet:
    """Loads packages by name from the HP3 install tree, caches them, resolves imports."""

    def __init__(self, root: str):
        self.root = root
        self.cache: dict[str, upkg.Package] = {}
        self.index: dict[str, str] = {}
        for sd in SUBDIRS:
            d = os.path.join(root, sd)
            if not os.path.isdir(d):
                continue
            for f in os.listdir(d):
                b, ext = os.path.splitext(f)
                if ext.lower() in EXTS:
                    self.index.setdefault(b.lower(), os.path.join(d, f))

    def get(self, name: str) -> upkg.Package | None:
        k = name.lower()
        if k in self.cache:
            return self.cache[k]
        p = self.index.get(k)
        if not p:
            self.cache[k] = None
            return None
        pkg = upkg.load(p)
        pkg.name = os.path.splitext(os.path.basename(p))[0]
        self._index_exports(pkg)
        self.cache[k] = pkg
        return pkg

    def load_path(self, path: str) -> upkg.Package:
        pkg = upkg.load(path)
        pkg.name = os.path.splitext(os.path.basename(path))[0]
        self._index_exports(pkg)
        self.cache.setdefault(pkg.name.lower(), pkg)
        return pkg

    @staticmethod
    def _index_exports(pkg):
        pkg.by_path = {}
        for e in pkg.exports:
            pkg.by_path.setdefault(e.path.lower(), e)

    def resolve(self, pkg, ref: int):
        """-> (pkg, Export) for an export or import reference; (None, None) if unresolvable."""
        if ref > 0:
            return pkg, pkg.exports[ref - 1]
        if ref == 0:
            return None, None
        path = pkg.obj_path(ref)
        parts = path.split(".")
        target = self.get(parts[0])
        if target is None:
            return None, None
        e = target.by_path.get(".".join(parts[1:]).lower())
        return (target, e) if e else (None, None)

    def find_class(self, name: str, prefer=()):
        for pn in list(prefer) + ["HGame", "KWGame", "Engine", "Core", "GamePlay", "GUI", "AmbientCreatures",
                                  "Decorations", "UWindow", "UDebugMenu", "Fire", "Editor"]:
            p = self.get(pn)
            if p is None:
                continue
            e = p.by_path.get(name.lower())
            if e is not None and e.class_name == "Class":
                return p, e
        return None, None


def obj_header(pkg, e) -> Reader:
    """Reader positioned after the UObject state frame (if any)."""
    r = Reader(pkg.data, e.offset)
    if e.flags & RF_HasStack:
        node = r.index()
        r.index()            # StateNode
        r.bytes(8)           # ProbeMask
        r.i32()              # LatentAction
        if node != 0:
            r.index()        # Offset
    return r


# ------------------------------------------------------------------------------------------------
# Bytecode
TOK = {
    0x00: "LocalVariable", 0x01: "InstanceVariable", 0x02: "DefaultVariable", 0x04: "Return", 0x05: "Switch",
    0x06: "Jump", 0x07: "JumpIfNot", 0x08: "Stop", 0x09: "Assert", 0x0A: "Case", 0x0B: "Nothing",
    0x0C: "LabelTable", 0x0D: "GotoLabel", 0x0E: "EatString", 0x0F: "Let", 0x10: "DynArrayElement",
    0x11: "New", 0x12: "ClassContext", 0x13: "MetaCast", 0x14: "LetBool", 0x16: "EndFunctionParms",
    0x17: "Self", 0x18: "Skip", 0x19: "Context", 0x1A: "ArrayElement", 0x1B: "VirtualFunction",
    0x1C: "FinalFunction", 0x1D: "IntConst", 0x1E: "FloatConst", 0x1F: "StringConst", 0x20: "ObjectConst",
    0x21: "NameConst", 0x22: "RotationConst", 0x23: "VectorConst", 0x24: "ByteConst", 0x25: "IntZero",
    0x26: "IntOne", 0x27: "True", 0x28: "False", 0x29: "NativeParm", 0x2A: "NoObject", 0x2C: "IntConstByte",
    0x2D: "BoolVariable", 0x2E: "DynamicCast", 0x2F: "Iterator", 0x30: "IteratorPop", 0x31: "IteratorNext",
    0x32: "StructCmpEq", 0x33: "StructCmpNe", 0x34: "UnicodeStringConst", 0x36: "StructMember",
    0x37: "DynArrayLength", 0x38: "GlobalFunction", 0x39: "PrimitiveCast", 0x40: "DynArrayInsert",
    0x41: "DynArrayRemove", 0x42: "DebugInfo", 0x43: "DelegateFunction", 0x44: "DelegateProperty",
    0x45: "LetDelegate",
}
CASTS = {
    0x39: "RotatorToVector", 0x3A: "ByteToInt", 0x3B: "ByteToBool", 0x3C: "ByteToFloat", 0x3D: "IntToByte",
    0x3E: "IntToBool", 0x3F: "IntToFloat", 0x40: "BoolToByte", 0x41: "BoolToInt", 0x42: "BoolToFloat",
    0x43: "FloatToByte", 0x44: "FloatToInt", 0x45: "FloatToBool", 0x46: "ObjectToInt?", 0x47: "ObjectToBool",
    0x48: "NameToBool", 0x49: "StringToByte", 0x4A: "StringToInt", 0x4B: "StringToBool", 0x4C: "StringToFloat",
    0x4D: "StringToVector", 0x4E: "StringToRotator", 0x4F: "VectorToBool", 0x50: "VectorToRotator",
    0x51: "RotatorToBool", 0x52: "ByteToString", 0x53: "IntToString", 0x54: "BoolToString",
    0x55: "FloatToString", 0x56: "ObjectToString", 0x57: "NameToString", 0x58: "VectorToString",
    0x59: "RotatorToString",
}
CAST_TYPE = {"Byte": "byte", "Int": "int", "Bool": "bool", "Float": "float", "String": "string",
             "Vector": "vector", "Rotator": "rotator", "Name": "name", "Object": "object"}


class BytecodeError(Exception):
    pass


class Node:
    __slots__ = ("mo", "do", "tok", "args", "end_mo")

    def __init__(self, mo, do, tok, args):
        self.mo, self.do, self.tok, self.args = mo, do, tok, args
        self.end_mo = None


class Disasm:
    """Walks UE2 bytecode as serialized on disk (object/name refs are compact indices) while
    tracking the in-memory offset (4-byte refs) that jump targets use."""

    def __init__(self, ps: PackageSet, pkg, natives: dict | None = None):
        self.ps, self.pkg = ps, pkg
        self.natives = natives or {}
        self.stats = {}

    def run(self, data: bytes, start: int, script_size: int):
        self.r = Reader(data, start)
        self.mo = 0
        stmts = []
        while self.mo < script_size:
            n = self.expr()
            n.end_mo = self.mo
            stmts.append(n)
        if self.mo != script_size:
            raise BytecodeError(f"memory offset overran: {self.mo} != {script_size}")
        return stmts, self.r.p

    # primitive readers that advance both disk and memory offsets
    def _u8(self):
        self.mo += 1
        return self.r.u8()

    def _u16(self):
        self.mo += 2
        return self.r.u16()

    def _i32(self):
        self.mo += 4
        return self.r.i32()

    def _f32(self):
        self.mo += 4
        return self.r.f32()

    def _obj(self):
        self.mo += 4
        return self.r.index()

    def _name(self):
        self.mo += 4
        i = self.r.index()
        return self.pkg.names[i] if 0 <= i < len(self.pkg.names) else f"<name{i}>"

    def params(self):
        out = []
        while True:
            if self.r.d[self.r.p] == 0x16:
                self._u8()
                return out
            out.append(self.expr())

    def expr(self) -> Node:
        mo, do = self.mo, self.r.p
        t = self._u8()
        self.stats[t] = self.stats.get(t, 0) + 1
        A = []
        if t >= 0x70 or 0x60 <= t < 0x70:
            idx = t if t >= 0x70 else ((t - 0x60) << 8) | self._u8()
            A = [idx, self.params()]
            return Node(mo, do, "Native", A)
        name = TOK.get(t)
        if name is None:
            raise BytecodeError(f"unknown token {t:#04x} at mem {mo:#x} disk {do:#x}")
        if t in (0x00, 0x01, 0x02, 0x29):
            A = [self._obj()]
        elif t in (0x04, 0x0D, 0x0E, 0x2D, 0x37):
            A = [self.expr()]
        elif t == 0x05:
            A = [self._u8(), self.expr()]
        elif t == 0x06:
            A = [self._u16()]
        elif t == 0x07:
            A = [self._u16(), self.expr()]
        elif t == 0x09:
            A = [self._u16(), self.expr()]
        elif t == 0x0A:
            off = self._u16()
            A = [off, self.expr() if off != 0xFFFF else None]
        elif t in (0x08, 0x0B, 0x16, 0x17, 0x25, 0x26, 0x27, 0x28, 0x2A, 0x30, 0x31):
            A = []
        elif t == 0x0C:
            labels = []
            while True:
                nm = self._name()
                off = self._i32()
                if nm == "None":
                    break
                labels.append((nm, off))
            A = [labels]
        elif t in (0x0F, 0x14, 0x10, 0x1A, 0x45):
            A = [self.expr(), self.expr()]
        elif t == 0x11:
            A = [self.expr(), self.expr(), self.expr(), self.expr()]
        elif t in (0x12, 0x19):
            a = self.expr()
            skip = self._u16()
            sz = self._u8()
            A = [a, skip, sz, self.expr()]
        elif t in (0x13, 0x2E):
            A = [self._obj(), self.expr()]
        elif t == 0x18:
            A = [self._u16(), self.expr()]
        elif t == 0x1B or t == 0x38:
            A = [self._name(), self.params()]
        elif t == 0x1C:
            A = [self._obj(), self.params()]
        elif t == 0x1D:
            A = [self._i32()]
        elif t == 0x1E:
            A = [self._f32()]
        elif t == 0x1F:
            s = bytearray()
            while True:
                b = self._u8()
                if b == 0:
                    break
                s.append(b)
            A = [s.decode("latin-1")]
        elif t == 0x34:
            s = bytearray()
            while True:
                c = self._u16()
                if c == 0:
                    break
                s += struct.pack("<H", c)
            A = [s.decode("utf-16-le")]
        elif t == 0x20:
            A = [self._obj()]
        elif t == 0x21:
            A = [self._name()]
        elif t == 0x22:
            A = [self._i32(), self._i32(), self._i32()]
        elif t == 0x23:
            A = [self._f32(), self._f32(), self._f32()]
        elif t in (0x24, 0x2C):
            A = [self._u8()]
        elif t == 0x2F:
            A = [self.expr(), self._u16()]
        elif t in (0x32, 0x33):
            A = [self._obj(), self.expr(), self.expr()]
        elif t == 0x36:
            A = [self._obj(), self.expr()]
        elif t == 0x39:
            A = [self._u8(), self.expr()]
        elif t in (0x40, 0x41):
            A = [self.expr(), self.expr(), self.expr()]
        elif t == 0x42:
            # DebugInfo (not expected in shipping code): version, line, pos, opcode
            A = [self._i32(), self._i32(), self._i32(), self._u8()]
        elif t == 0x43:
            # DelegateFunction: delegate property ref + function name + params
            A = [self._obj(), self._name(), self.params()]
        elif t == 0x44:
            A = [self._name()]
        return Node(mo, do, name, A)

    # ---------------- printing ----------------
    def oname(self, ref):
        return self.pkg.obj_name(ref) if ref else "None"

    def fmt(self, n: Node) -> str:
        t, A = n.tok, n.args
        if t in ("LocalVariable", "InstanceVariable", "NativeParm"):
            return self.oname(A[0])
        if t == "DefaultVariable":
            return "Default." + self.oname(A[0])
        if t == "Return":
            return "return " + self.fmt(A[0]) if A[0].tok != "Nothing" else "return"
        if t == "Switch":
            return f"switch ({self.fmt(A[1])})"
        if t == "Jump":
            return f"goto @{A[0]:04X}"
        if t == "JumpIfNot":
            c = self.fmt(A[1])
            return f"if (!{c}) goto @{A[0]:04X}" if c.startswith("(") and c.endswith(")") and _balanced(c[1:-1])                 else f"if (!({c})) goto @{A[0]:04X}"
        if t == "Assert":
            return f"assert({self.fmt(A[1])})  // line {A[0]}"
        if t == "Case":
            return "default:" if A[0] == 0xFFFF else f"case {self.fmt(A[1])}:  // next @{A[0]:04X}"
        if t == "Nothing":
            return ""
        if t == "Stop":
            return "stop"
        if t == "LabelTable":
            return "labels " + ", ".join(f"{a}=@{b:04X}" for a, b in A[0])
        if t == "GotoLabel":
            return f"goto {self.fmt(A[0])}"
        if t == "EatString":
            return self.fmt(A[0])
        if t in ("Let", "LetBool", "LetDelegate"):
            return f"{self.fmt(A[0])} = {self.fmt(A[1])}"
        if t in ("DynArrayElement", "ArrayElement"):
            return f"{self.fmt(A[1])}[{self.fmt(A[0])}]"
        if t == "New":
            args = ", ".join(self.fmt(x) for x in A[:3])
            return f"new({args}) {self.fmt(A[3])}"
        if t == "ClassContext":
            return f"{self.fmt(A[0])}.static.{self.fmt(A[3])}"
        if t == "Context":
            return f"{self.fmt(A[0])}.{self.fmt(A[3])}"
        if t in ("MetaCast", "DynamicCast"):
            return f"{self.oname(A[0])}({self.fmt(A[1])})" if t == "DynamicCast" else \
                f"class<{self.oname(A[0])}>({self.fmt(A[1])})"
        if t == "Self":
            return "self"
        if t == "Skip":
            return self.fmt(A[1])
        if t in ("VirtualFunction", "GlobalFunction"):
            pre = "global." if t == "GlobalFunction" else ""
            return f"{pre}{A[0]}({', '.join(self.fmt(x) for x in A[1])})"
        if t == "FinalFunction":
            p2, e2 = self.ps.resolve(self.pkg, A[0])
            nm = self.oname(A[0])
            own = self.pkg.obj_path(A[0]).split(".")
            q = f"{own[-2]}.{nm}" if len(own) >= 2 else nm
            if nm.lower() == getattr(self, "cur_func", "").lower() and len(own) >= 2:
                q = f"super({own[-2]}).{nm}"
            return f"{q}({', '.join(self.fmt(x) for x in A[1])})"
        if t == "Native":
            idx, ps = A
            info = self.natives.get(idx)
            if info:
                nm, fr, prec, flags = info
                args = [self.fmt(x) for x in ps]
                if flags & 0x1000 and len(args) == 2:
                    return f"({args[0]} {fr} {args[1]})"
                if flags & 0x1000 and len(args) == 1:
                    return f"({fr}{args[0]})" if flags & 0x10 else f"({args[0]}{fr})"
                return f"{nm.split('.')[-1]}({', '.join(args)})"
            return f"native{idx}({', '.join(self.fmt(x) for x in ps)})"
        if t == "IntConst" or t in ("ByteConst", "IntConstByte"):
            return str(A[0])
        if t == "FloatConst":
            return f32s(A[0])
        if t in ("StringConst", "UnicodeStringConst"):
            return '"' + A[0].replace('"', '\\"') + '"'
        if t == "ObjectConst":
            return f"{self.pkg.obj_path(A[0])}"
        if t == "NameConst":
            return f"'{A[0]}'"
        if t == "RotationConst":
            return f"rot({A[0]},{A[1]},{A[2]})"
        if t == "VectorConst":
            return f"vect({A[0]:g},{A[1]:g},{A[2]:g})"
        if t == "IntZero":
            return "0"
        if t == "IntOne":
            return "1"
        if t == "True":
            return "true"
        if t == "False":
            return "false"
        if t == "NoObject":
            return "None"
        if t == "BoolVariable":
            return self.fmt(A[0])
        if t == "Iterator":
            return f"foreach {self.fmt(A[0])}  // end @{A[1]:04X}"
        if t == "IteratorPop":
            return "iterator_pop"
        if t == "IteratorNext":
            return "iterator_next"
        if t in ("StructCmpEq", "StructCmpNe"):
            op = "==" if t == "StructCmpEq" else "!="
            return f"({self.fmt(A[1])} {op} {self.fmt(A[2])})"
        if t == "StructMember":
            return f"{self.fmt(A[1])}.{self.oname(A[0])}"
        if t == "DynArrayLength":
            return f"{self.fmt(A[0])}.Length"
        if t == "PrimitiveCast":
            cn = CASTS.get(A[0], f"cast{A[0]:#x}")
            to = cn.split("To")[-1] if "To" in cn else cn
            return f"{CAST_TYPE.get(to, to)}({self.fmt(A[1])})"
        if t == "DynArrayInsert":
            return f"{self.fmt(A[0])}.Insert({self.fmt(A[1])}, {self.fmt(A[2])})"
        if t == "DynArrayRemove":
            return f"{self.fmt(A[0])}.Remove({self.fmt(A[1])}, {self.fmt(A[2])})"
        if t == "DelegateFunction":
            return f"{self.oname(A[0])}[{A[1]}]({', '.join(self.fmt(x) for x in A[2])})"
        if t == "DelegateProperty":
            return f"delegate'{A[0]}'"
        return f"<{t} {A}>"


# ------------------------------------------------------------------------------------------------
def f32s(v):
    """shortest decimal that round-trips as float32"""
    import numpy as np
    return str(np.float32(v))


def _balanced(s):
    d = 0
    for ch in s:
        if ch == "(":
            d += 1
        elif ch == ")":
            d -= 1
            if d < 0:
                return False
    return d == 0


class StructInfo:
    pass


def read_struct(ps, pkg, e, natives=None, disasm=True):
    """Parse a Struct/Function/State/Class export (UE2 v129 layout, verified on HGame.u)."""
    r = Reader(pkg.data, e.offset)
    s = StructInfo()
    s.kind = e.class_name if e.class_name != "Class" else "Class"
    if e.class_name != "Class":
        r = obj_header(pkg, e)
        upkg.read_prop_tags(pkg, r, e.offset + e.size)  # normally just 'None'
    s.super = r.index()
    s.next = r.index()
    s.scripttext = r.index()
    s.children = r.index()
    s.friendly = pkg.name_at(r)
    s.cpptext = r.index()
    s.line = r.i32()
    s.textpos = r.i32()
    s.script_size = r.i32()
    s.script_disk_start = r.p
    s.stmts = []
    s.disasm_error = None
    d = Disasm(ps, pkg, natives)
    d.cur_func = e.name
    s.dis = d
    try:
        s.stmts, endp = d.run(pkg.data, r.p, s.script_size)
        r.p = endp
    except (BytecodeError, IndexError, struct.error) as ex:
        s.disasm_error = str(ex)
        return s
    s.script_disk_size = r.p - s.script_disk_start
    if e.class_name == "Function":
        s.iNative = r.u16()
        s.prec = r.u8()
        s.fflags = r.u32()
        s.repoffset = r.u16() if s.fflags & FUNC_Net else None
    if e.class_name in ("State", "Class"):
        s.probe = r.bytes(8)
        s.ignore = r.bytes(8)
        s.labeltable = r.u16()
        s.stateflags = r.u32()
    if e.class_name == "Class":
        s.cflags = r.u32()
        s.guid = r.bytes(16)
        n = r.index()
        s.deps = [(r.index(), r.u32(), r.u32()) for _ in range(n)]
        n = r.index()
        s.pkgimports = [r.index() for _ in range(n)]
        s.within = r.index()
        s.config = pkg.name_at(r)
        n = r.index()
        s.hidecats = [pkg.name_at(r) for _ in range(n)]
        s.defaults_off = r.p
    s.end = r.p
    return s


def children(ps, pkg, first):
    """Iterate a Children/Next linked list -> exports (same package)."""
    ref = first
    guard = 0
    while ref > 0 and guard < 5000:
        e = pkg.exports[ref - 1]
        yield e
        r = obj_header(pkg, e)
        upkg.read_prop_tags(pkg, r, e.offset + e.size)
        r.index()          # SuperField
        ref = r.index()    # Next
        guard += 1


class PropDef:
    __slots__ = ("name", "type", "arraydim", "flags", "category", "extra", "owner")


def read_propdef(pkg, e) -> PropDef:
    r = obj_header(pkg, e)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    p = PropDef()
    p.name = e.name
    p.type = e.class_name
    r.index()
    r.index()
    p.arraydim = r.i32()
    p.flags = r.u32()
    p.category = pkg.name_at(r)
    if p.flags & CPF_Net:
        r.u16()
    p.extra = []
    p.owner = pkg
    t = p.type
    if t in ("ByteProperty", "ObjectProperty", "StructProperty", "ArrayProperty", "DelegateProperty"):
        p.extra = [r.index()]
    elif t == "ClassProperty":
        p.extra = [r.index(), r.index()]
    elif t == "FixedArrayProperty":
        p.extra = [r.index(), r.i32()]
    elif t == "MapProperty":
        p.extra = [r.index(), r.index()]
    return p


# ------------------------------------------------------------------------------------------------
# Tagged property decoding
NATIVE_STRUCTS = {
    "vector": ("fff", ("X", "Y", "Z")),
    "rotator": ("iii", ("Pitch", "Yaw", "Roll")),
    "color": ("BBBB", ("B", "G", "R", "A")),   # order verified below in docs (HP3.md)
    "plane": ("ffff", ("X", "Y", "Z", "W")),
    "range": ("ff", ("Min", "Max")),
    "rangevector": ("ffffff", ("X.Min", "X.Max", "Y.Min", "Y.Max", "Z.Min", "Z.Max")),
    "scale": ("fffBxxx", ("Scale.X", "Scale.Y", "Scale.Z", "SheerRate", "SheerAxis")),
    "pointregion": ("iiB", ("Zone", "iLeaf", "ZoneNumber")),
    "box": ("ffffffB", ("Min.X", "Min.Y", "Min.Z", "Max.X", "Max.Y", "Max.Z", "IsValid")),
    "guid": ("IIII", ("A", "B", "C", "D")),
}


class ClassModel:
    """Property definitions of a class including its supers (cross-package)."""

    def __init__(self, ps: PackageSet):
        self.ps = ps
        self.cache = {}

    def props(self, pkg, e) -> dict:
        key = (pkg.name, e.index)
        if key in self.cache:
            return self.cache[key]
        out = {}
        self.cache[key] = out
        try:
            s = read_struct(self.ps, pkg, e, disasm=False)
        except Exception:
            return out
        if s.super:
            sp, se = self.ps.resolve(pkg, s.super)
            if se is not None:
                out.update(self.props(sp, se))
        for c in children(self.ps, pkg, s.children):
            if c.class_name.endswith("Property"):
                try:
                    out[c.name.lower()] = read_propdef(pkg, c)
                except Exception:
                    pass
        return out

    def struct_props_ordered(self, pkg, e):
        """Ordered member list of a struct (super members first)."""
        try:
            s = read_struct(self.ps, pkg, e, disasm=False)
        except Exception:
            return []
        out = []
        if s.super:
            sp, se = self.ps.resolve(pkg, s.super)
            if se is not None:
                out += self.struct_props_ordered(sp, se)
        for c in children(self.ps, pkg, s.children):
            if c.class_name.endswith("Property"):
                out.append(read_propdef(pkg, c))
        return out


class TagDecoder:
    def __init__(self, ps: PackageSet, cm: ClassModel):
        self.ps, self.cm = ps, cm
        self.issues = {}

    def objref(self, pkg, ref):
        if ref == 0:
            return "None"
        path = pkg.obj_path(ref)
        if ref < 0:
            imp = pkg.imports[-ref - 1]
            return f"{imp.class_name}'{path}'"
        return f"{pkg.exports[ref - 1].class_name}'{path}'"

    def decode(self, pkg, r: Reader, end: int, propmap: dict | None):
        """-> list of (name, arrayindex, valuestring, type)."""
        out = []
        while r.p < end:
            name = pkg.name_at(r)
            if name == "None":
                break
            info = r.u8()
            ptype = info & 0x0F
            sc = (info >> 4) & 7
            isarr = bool(info & 0x80)
            sname = pkg.name_at(r) if ptype == 10 else None
            size = {0: 1, 1: 2, 2: 4, 3: 12, 4: 16}.get(sc)
            if size is None:
                size = r.u8() if sc == 5 else r.u16() if sc == 6 else r.i32()
            aidx = 0
            if isarr and ptype != 3:
                b = r.u8()
                if b & 0x80 == 0:
                    aidx = b
                elif b & 0xC0 == 0x80:
                    aidx = ((b & 0x7F) << 8) | r.u8()
                else:
                    aidx = ((b & 0x3F) << 24) | (r.u8() << 16) | (r.u8() << 8) | r.u8()
            vstart = r.p
            pd = propmap.get(name.lower()) if propmap else None
            try:
                val = self.value(pkg, ptype, size, sname, isarr, r, pd)
            except Exception as ex:
                val = f"<decode error {ex}> raw={pkg.data[vstart:vstart + min(size, 64)].hex()}"
            r.p = vstart + (size if ptype != 3 else 0)
            out.append((name, aidx, val, upkg.PROP_TYPES.get(ptype, str(ptype)), sname))
        return out

    def value(self, pkg, ptype, size, sname, isarr, r, pd):
        if ptype == 1:
            v = r.u8() if size == 1 else r.i32()
            if pd is not None and pd.extra and pd.extra[0]:
                en = self.enum_name(pd.owner, pd.extra[0], v)
                if en:
                    return en
            return str(v)
        if ptype == 2:
            return str(r.i32())
        if ptype == 3:
            return "True" if isarr else "False"
        if ptype == 4:
            return f"{r.f32():.6g}"
        if ptype in (5, 8):
            return self.objref(pkg, r.index())
        if ptype == 6:
            return pkg.name_at(r)
        if ptype in (7, 13):
            return '"' + r.fstring().replace('"', '\\"') + '"'
        if ptype == 11:
            return "(X=%g,Y=%g,Z=%g)" % struct.unpack_from("<fff", r.d, r.p)
        if ptype == 12:
            return "(Pitch=%d,Yaw=%d,Roll=%d)" % struct.unpack_from("<iii", r.d, r.p)
        if ptype == 10:
            return self.struct_value(pkg, sname, size, r, pd)
        if ptype == 9:
            return self.array_value(pkg, size, r, pd)
        return f"raw:{r.d[r.p:r.p + size].hex()}"

    def enum_name(self, pkg, ref, v):
        p2, e2 = self.ps.resolve(pkg, ref)
        if e2 is None or e2.class_name != "Enum":
            return None
        rr = obj_header(p2, e2)
        upkg.read_prop_tags(p2, rr, e2.offset + e2.size)
        rr.index()
        rr.index()
        n = rr.index()
        names = [p2.name_at(rr) for _ in range(n)]
        return names[v] if v < len(names) else None

    def struct_value(self, pkg, sname, size, r, pd, end=None):
        k = (sname or "").lower()
        start = r.p
        if k in NATIVE_STRUCTS:
            fmt, names = NATIVE_STRUCTS[k]
            need = struct.calcsize("<" + fmt)
            if size == need or size == 0:
                vals = struct.unpack_from("<" + fmt, r.d, r.p)
                r.p += need
                return "(" + ",".join(f"{n}={v:g}" if isinstance(v, float) else f"{n}={v}"
                                      for n, v in zip(names, vals)) + ")"
        # non-native struct: UE2 v129 serializes struct values as nested tagged properties
        # (verified: the first bytes are a valid name index + tag info). Fall back to hex.
        sdef = self.find_struct(pkg, sname, pd)
        submap = None
        if sdef is not None:
            submap = {p.name.lower(): p for p in self.cm.struct_props_ordered(*sdef)}
        try:
            items = self.decode(pkg, r, start + size, submap)
            if r.p <= start + size:
                return "(" + ",".join(self.fmt_item(i) for i in items) + ")"
        except Exception:
            pass
        r.p = start
        return f"raw<{sname}>:{r.d[start:start + size].hex()}"

    @staticmethod
    def fmt_item(it):
        name, aidx, val, _t, _s = it
        return f"{name}[{aidx}]={val}" if aidx else f"{name}={val}"

    def find_struct(self, pkg, sname, pd):
        if pd is not None and pd.type == "StructProperty" and pd.extra:
            p2, e2 = self.ps.resolve(pd.owner, pd.extra[0])
            if e2 is not None:
                return p2, e2
        for pn in ("Core", "Engine", "KWGame", "HGame", "GUI"):
            p = self.ps.get(pn)
            if p is None:
                continue
            for e in p.exports:
                if e.class_name == "Struct" and e.name.lower() == (sname or "").lower():
                    return p, e
        return None

    def array_value(self, pkg, size, r, pd):
        start = r.p
        n = r.index()
        inner = None
        if pd is not None and pd.type == "ArrayProperty" and pd.extra:
            p2, e2 = self.ps.resolve(pd.owner, pd.extra[0])
            if e2 is not None:
                try:
                    inner = read_propdef(p2, e2)
                except Exception:
                    inner = None
        if inner is None or n == 0:
            return f"[{n}] raw:{r.d[start:start + size].hex()}" if n else "()"
        vals = []
        end = start + size
        t = inner.type
        for _ in range(n):
            if r.p >= end:
                break
            if t == "IntProperty":
                vals.append(str(r.i32()))
            elif t == "FloatProperty":
                vals.append(f"{r.f32():.6g}")
            elif t == "ByteProperty":
                v = r.u8()
                en = self.enum_name(inner.owner, inner.extra[0], v) if inner.extra and inner.extra[0] else None
                vals.append(en or str(v))
            elif t == "BoolProperty":
                vals.append(str(bool(r.u8())))
            elif t in ("ObjectProperty", "ClassProperty"):
                vals.append(self.objref(pkg, r.index()))
            elif t == "NameProperty":
                vals.append(pkg.name_at(r))
            elif t == "StrProperty":
                vals.append('"' + r.fstring() + '"')
            elif t == "StructProperty":
                sp, se = self.ps.resolve(inner.owner, inner.extra[0])
                sn = se.name if se is not None else "?"
                k = sn.lower()
                if k in NATIVE_STRUCTS:
                    fmt, names = NATIVE_STRUCTS[k]
                    need = struct.calcsize("<" + fmt)
                    vv = struct.unpack_from("<" + fmt, r.d, r.p)
                    r.p += need
                    vals.append("(" + ",".join(f"{a}={b:g}" if isinstance(b, float) else f"{a}={b}"
                                               for a, b in zip(names, vv)) + ")")
                else:
                    submap = {p.name.lower(): p for p in self.cm.struct_props_ordered(sp, se)} if se else None
                    items = self.decode(pkg, r, end, submap)
                    vals.append("(" + ",".join(self.fmt_item(i) for i in items) + ")")
            else:
                return f"[{n}] raw:{r.d[start:start + size].hex()}"
        return "(" + ",".join(vals) + ")"


# ------------------------------------------------------------------------------------------------
def build_native_table(ps: PackageSet, pkgnames=("Core", "Engine", "KWGame", "HGame", "GUI", "GamePlay",
                                                  "UWindow", "Fire", "Editor", "AmbientCreatures", "UDebugMenu",
                                                  "Decorations")):
    """iNative -> (qualified name, friendly name, precedence, flags), from Function exports."""
    tab = {}
    decl = []
    for pn in pkgnames:
        p = ps.get(pn)
        if p is None:
            continue
        for e in p.exports:
            if e.class_name != "Function":
                continue
            try:
                s = read_struct(ps, p, e, disasm=False) if False else _fn_tail(ps, p, e)
            except Exception:
                continue
            if s is None:
                continue
            inat, prec, fl, friendly = s
            if inat:
                tab.setdefault(inat, (f"{e.path}", friendly, prec, fl))
            if fl & FUNC_Native:
                decl.append((pn, e.path, inat, fl))
    return tab, decl


def _fn_tail(ps, p, e):
    s = read_struct(ps, p, e)
    if s.disasm_error:
        return None
    return s.iNative, s.prec, s.fflags, s.friendly
