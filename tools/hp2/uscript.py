"""UnrealScript structure reader, bytecode disassembler and class-default decoder for HP2 (v79).

Builds on tools/upkg/upkg.py (shared, not edited). Everything here was verified against the HP2
packages: every Struct/Function/State/Class script in every .u parses to exactly its ScriptSize
and the class data ends exactly where the class default properties begin (see `selftest`).

On-disk layouts (UE1 v64+, HP2 v79 licensee 0 -- identical to stock UT-era UE1 for these):
  every UField export: [FStateFrame if RF_HasStack] [tagged props, only for non-Class objects]
  UField     : SuperField(obj) Next(obj)
  UConst     : Value(FString)
  UEnum      : Names(TArray<FName>)
  UProperty  : ArrayDim(i32) PropertyFlags(u32) Category(name) [RepOffset(u16) if CPF_Net]
               + Byte:Enum(obj) Object:PropertyClass(obj) Class:PropertyClass+MetaClass
                 Struct:Struct(obj) Array:Inner(obj) Map:Key,Value(obj) FixedArray:Inner,Count
  UStruct    : ScriptText(obj) Children(obj) FriendlyName(name) Line(i32) TextPos(i32)
               ScriptSize(i32 = size IN MEMORY) + bytecode (object/name refs stored as compact
               indices on disk but counted as 4 bytes in ScriptSize, so the token stream must be
               parsed to find its on-disk end)
  UFunction  : iNative(u16) OperPrecedence(u8) FunctionFlags(u32) [RepOffset(u16) if FUNC_Net]
  UState     : ProbeMask(u64) IgnoreMask(u64) LabelTableOffset(u16) StateFlags(u32)
  UClass     : ClassFlags(u32) ClassGuid(16) Dependencies(TArray<{Class obj, Deep i32, CRC i32}>)
               PackageImports(TArray<name>) ClassWithin(obj) ClassConfigName(name)
               then the class default object as tagged properties (until None)

Usage:
  python -I uscript.py selftest <dir_with_u_files>            # parse every script, report
  python -I uscript.py tree     <dir> <Package> <out.txt>       # class tree with states/functions
  python -I uscript.py dis      <dir> <Package> <Class.Func> [...]   # disassemble functions
  python -I uscript.py disall   <dir> <Package> <outdir>        # disassemble everything
  python -I uscript.py defaults <dir> <Package> <outdir> [Class ...]  # class defaults as text/json
  python -I uscript.py natives  <dir> <outfile>                 # native function table
  python -I uscript.py tokens   <dir> <outfile>                 # token histogram over all packages
"""
from __future__ import annotations

import collections
import json
import os
import struct
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "upkg"))
import upkg  # noqa: E402

RF_HAS_STACK = 0x02000000
CPF_NET = 0x20
FUNC_NET = 0x40
FUNC_FLAGS = {0x1: "Final", 0x2: "Defined", 0x4: "Iterator", 0x8: "Latent", 0x10: "PreOperator",
              0x20: "Singular", 0x40: "Net", 0x80: "NetReliable", 0x100: "Simulated", 0x200: "Exec",
              0x400: "Native", 0x800: "Event", 0x1000: "Operator", 0x2000: "Static", 0x4000: "NoExport",
              0x8000: "Const", 0x10000: "Invariant"}
CLASS_FLAGS = {0x1: "Abstract", 0x2: "Compiled", 0x4: "Config", 0x8: "Transient", 0x10: "Parsed",
               0x20: "Localized", 0x40: "SafeReplace", 0x80: "RuntimeStatic", 0x100: "NoExport",
               0x200: "NoUserCreate", 0x400: "PerObjectConfig", 0x800: "NativeReplication"}
STATE_FLAGS = {0x1: "Editable", 0x2: "Auto", 0x4: "Simulated"}
PROP_FLAGS = {0x1: "Edit", 0x2: "Const", 0x4: "Input", 0x8: "ExportObject", 0x10: "OptionalParm",
              0x20: "Net", 0x40: "ConstRef", 0x80: "Parm", 0x100: "OutParm", 0x200: "SkipParm",
              0x400: "ReturnParm", 0x800: "CoerceParm", 0x1000: "Native", 0x2000: "Transient",
              0x4000: "Config", 0x8000: "Localized", 0x10000: "Travel", 0x20000: "EditConst",
              0x40000: "GlobalConfig", 0x100000: "OnDemand", 0x200000: "New", 0x400000: "NeedCtorLink"}


def flag_names(v: int, table: dict) -> list[str]:
    out = [n for b, n in table.items() if v & b]
    rest = v & ~sum(table)
    if rest:
        out.append(f"{rest:#x}")
    return out


# ------------------------------------------------------------------------------------------------
# Package world: loads packages by name and resolves imports
# ------------------------------------------------------------------------------------------------
class World:
    def __init__(self, dirs: list[str]):
        self.files = {}
        for d in dirs:
            for root, _dn, fns in os.walk(d):
                for fn in fns:
                    base, ext = os.path.splitext(fn)
                    if ext.lower() in (".u", ".utx", ".uax", ".unr", ".umx"):
                        self.files.setdefault(base.lower(), os.path.join(root, fn))
        self.pkgs: dict[str, upkg.Package] = {}
        self.fields: dict[tuple, "Field"] = {}
        self._natives = None

    def pkg(self, name: str) -> upkg.Package | None:
        k = name.lower()
        if k not in self.pkgs:
            path = self.files.get(k)
            self.pkgs[k] = upkg.load(path) if path else None
            if self.pkgs[k] is not None:
                p = self.pkgs[k]
                p.short = os.path.splitext(os.path.basename(path))[0]
                p.by_path = {}
                for e in p.exports:
                    p.by_path.setdefault(e.path.lower(), e)
        return self.pkgs[k]

    def resolve(self, pkg: upkg.Package, ref: int):
        """-> (pkg, Export) or (None, path-string) if unresolvable."""
        if ref > 0:
            return pkg, pkg.exports[ref - 1]
        if ref == 0:
            return None, None
        path = pkg.obj_path(ref)
        parts = path.split(".")
        target = self.pkg(parts[0])
        if target is None:
            return None, path
        e = target.by_path.get(".".join(parts[1:]).lower())
        if e is None:
            return None, path
        return target, e

    def field(self, pkg: upkg.Package, e: upkg.Export) -> "Field":
        key = (id(pkg), e.index)
        if key not in self.fields:
            self.fields[key] = parse_field(self, pkg, e)
        return self.fields[key]

    def field_ref(self, pkg, ref):
        p, e = self.resolve(pkg, ref)
        if p is None or e is None:
            return None
        return self.field(p, e)

    def natives(self) -> dict[int, "Field"]:
        """iNative -> UFunction, over every loaded script package (Core, Engine, ...)."""
        if self._natives is None:
            self._natives = {}
            for name in ("Core", "Engine", "Editor", "Fire", "UWindow", "UnrealShare", "HPParticle",
                         "HProps", "HPModels", "HPSounds", "hgame"):
                p = self.pkg(name)
                if not p:
                    continue
                for e in p.exports:
                    if e.class_name == "Function":
                        f = self.field(p, e)
                        if f.native:
                            self._natives.setdefault(f.native, f)
        return self._natives


# ------------------------------------------------------------------------------------------------
# Field objects
# ------------------------------------------------------------------------------------------------
class Field:
    def __init__(self, pkg, e):
        self.pkg = pkg
        self.export = e
        self.kind = e.class_name
        self.name = e.name
        self.path = f"{getattr(pkg, 'short', '?')}.{e.path}"
        self.super_ref = 0
        self.next_ref = 0
        self.children_ref = 0
        self.script = b""
        self.script_size = 0
        self.script_disk_start = 0
        self.script_disk_end = 0
        self.native = 0
        self.oper_prec = 0
        self.func_flags = 0
        self.probe_mask = 0
        self.ignore_mask = 0
        self.label_table = 0xFFFF
        self.state_flags = 0
        self.class_flags = 0
        self.class_within = 0
        self.config_name = ""
        self.defaults_offset = 0
        self.end_offset = 0
        self.prop_flags = 0
        self.array_dim = 1
        self.category = ""
        self.inner_refs: list[int] = []
        self.value = None
        self.enum_names: list[str] = []
        self.tokens = None  # parsed bytecode
        self.error = None

    def __repr__(self):
        return f"<{self.kind} {self.path}>"


def parse_field(world: World, pkg: upkg.Package, e: upkg.Export) -> Field:
    f = Field(pkg, e)
    r = upkg.Reader(pkg.data, e.offset)
    end = e.offset + e.size
    if e.flags & RF_HAS_STACK:
        node = r.index()
        r.index()
        r.bytes(8)
        r.i32()
        if node:
            r.index()
    if e.class_name != "Class":
        upkg.read_prop_tags(pkg, r, end)
    f.super_ref = r.index()
    f.next_ref = r.index()
    k = e.class_name
    if k == "Const":
        f.value = r.fstring()
    elif k == "Enum":
        n = r.index()
        f.enum_names = [pkg.name_at(r) for _ in range(n)]
    elif k.endswith("Property"):
        f.array_dim = r.i32()
        f.prop_flags = r.u32()
        f.category = pkg.name_at(r)
        if f.prop_flags & CPF_NET:
            r.u16()
        if k in ("ByteProperty", "ObjectProperty", "StructProperty", "ArrayProperty"):
            f.inner_refs = [r.index()]
        elif k in ("ClassProperty", "MapProperty"):
            f.inner_refs = [r.index(), r.index()]
        elif k == "FixedArrayProperty":
            f.inner_refs = [r.index(), r.i32()]
    elif k in ("Struct", "Function", "State", "Class"):
        r.index()  # ScriptText
        f.children_ref = r.index()
        r.index()  # FriendlyName
        r.i32()  # Line
        r.i32()  # TextPos
        f.script_size = r.i32()
        f.script_disk_start = r.p
        try:
            f.tokens = parse_script(pkg, r, f.script_size)
        except Exception as ex:  # keep the error for the selftest
            f.error = f"bytecode: {ex}"
            f.end_offset = r.p
            return f
        f.script_disk_end = r.p
        f.script = pkg.data[f.script_disk_start:f.script_disk_end]
        if k == "Function":
            f.native = r.u16()
            f.oper_prec = r.u8()
            f.func_flags = r.u32()
            if f.func_flags & FUNC_NET:
                r.u16()
        elif k in ("State", "Class"):
            f.probe_mask = struct.unpack_from("<Q", pkg.data, r.p)[0]
            f.ignore_mask = struct.unpack_from("<Q", pkg.data, r.p + 8)[0]
            r.p += 16
            f.label_table = r.u16()
            f.state_flags = r.u32()
            if k == "Class":
                f.class_flags = r.u32()
                r.bytes(16)
                ndep = r.index()
                for _ in range(ndep):
                    r.index()
                    r.i32()
                    r.i32()
                nimp = r.index()
                for _ in range(nimp):
                    r.index()
                f.class_within = r.index()
                f.config_name = pkg.name_at(r)
                f.defaults_offset = r.p
    f.end_offset = r.p
    return f


# ------------------------------------------------------------------------------------------------
# Bytecode
# ------------------------------------------------------------------------------------------------
CONVERSIONS = {
    # HP2 table, established by type inference over every script in the game (operand variable
    # types vs. native parameter types, see doc section 4). 0x3A..0x46 sit ONE slot higher than
    # the commonly documented UE1 v69 table (RotatorToVector 0x39 ... FloatToBool 0x45) because
    # GlobalFunction is 0x39 here; 0x47..0x59 match the stock table; 0x5A StringToName is extra.
    0x3A: "RotatorToVector", 0x3B: "ByteToInt", 0x3C: "ByteToBool", 0x3D: "ByteToFloat",
    0x3E: "IntToByte", 0x3F: "IntToBool", 0x40: "IntToFloat", 0x41: "BoolToByte", 0x42: "BoolToInt",
    0x43: "BoolToFloat", 0x44: "FloatToByte", 0x45: "FloatToInt", 0x46: "FloatToBool",
    0x47: "ObjectToBool", 0x48: "NameToBool", 0x49: "StringToByte",
    0x4A: "StringToInt", 0x4B: "StringToBool", 0x4C: "StringToFloat", 0x4D: "StringToVector",
    0x4E: "StringToRotator", 0x4F: "VectorToBool", 0x50: "VectorToRotator", 0x51: "RotatorToBool",
    0x52: "ByteToString", 0x53: "IntToString", 0x54: "BoolToString", 0x55: "FloatToString",
    0x56: "ObjectToString", 0x57: "NameToString", 0x58: "VectorToString", 0x59: "RotatorToString",
    0x5A: "StringToName",
}
TOKEN_NAMES = {
    0x00: "LocalVariable", 0x01: "InstanceVariable", 0x02: "DefaultVariable", 0x04: "Return",
    0x05: "Switch", 0x06: "Jump", 0x07: "JumpIfNot", 0x08: "Stop", 0x09: "Assert", 0x0A: "Case",
    0x0B: "Nothing", 0x0C: "LabelTable", 0x0D: "GotoLabel", 0x0E: "EatString", 0x0F: "Let",
    0x10: "DynArrayElement", 0x11: "New", 0x12: "ClassContext", 0x13: "MetaCast", 0x14: "LetBool",
    0x16: "EndFunctionParms", 0x17: "Self", 0x18: "Skip", 0x19: "Context", 0x1A: "ArrayElement",
    0x1B: "VirtualFunction", 0x1C: "FinalFunction", 0x1D: "IntConst", 0x1E: "FloatConst",
    0x1F: "StringConst", 0x20: "ObjectConst", 0x21: "NameConst", 0x22: "RotationConst",
    0x23: "VectorConst", 0x24: "ByteConst", 0x25: "IntZero", 0x26: "IntOne", 0x27: "True",
    0x28: "False", 0x29: "NativeParm", 0x2A: "NoObject", 0x2C: "IntConstByte", 0x2D: "BoolVariable",
    0x2E: "DynamicCast", 0x2F: "Iterator", 0x30: "IteratorPop", 0x31: "IteratorNext",
    0x37: "DynArrayLength", 0x32: "StructCmpEq", 0x33: "StructCmpNe", 0x34: "UnicodeStringConst", 0x36: "StructMember",
    0x39: "GlobalFunction",
}
TOKEN_NAMES.update(CONVERSIONS)


class Tok:
    __slots__ = ("op", "mem", "disk", "args", "name")

    def __init__(self, op, mem, disk, name):
        self.op = op
        self.mem = mem      # offset in memory (what jumps/labels refer to)
        self.disk = disk    # absolute file offset
        self.args = []
        self.name = name


class ScriptParser:
    """Recursive token reader. `mem` tracks the in-memory script offset (obj/name refs = 4 bytes)."""

    def __init__(self, pkg: upkg.Package, r: upkg.Reader):
        self.pkg = pkg
        self.r = r
        self.mem = 0
        self.histogram = collections.Counter()

    def u8(self):
        self.mem += 1
        return self.r.u8()

    def u16(self):
        self.mem += 2
        return self.r.u16()

    def i32(self):
        self.mem += 4
        return self.r.i32()

    def f32(self):
        self.mem += 4
        return self.r.f32()

    def obj(self):
        self.mem += 4
        return ("obj", self.r.index())

    def name(self):
        self.mem += 4
        return ("name", self.pkg.name_at(self.r))

    def expr(self) -> Tok:
        disk = self.r.p
        mem = self.mem
        op = self.u8()
        self.histogram[op if op < 0x70 else "native"] += 1
        t = Tok(op, mem, disk, TOKEN_NAMES.get(op, ""))
        a = t.args
        if op in (0x00, 0x01, 0x02, 0x29, 0x20):  # Local/Instance/Default var, NativeParm, ObjectConst
            a.append(self.obj())
        elif op in (0x04, 0x0D, 0x0E, 0x2D, 0x37):  # Return, GotoLabel, EatString, BoolVariable, DynArrayLength
            a.append(self.expr())
        elif op == 0x05:  # Switch
            a.append(self.u8())
            a.append(self.expr())
        elif op == 0x06:  # Jump
            a.append(self.u16())
        elif op == 0x07:  # JumpIfNot
            a.append(self.u16())
            a.append(self.expr())
        elif op in (0x08, 0x0B, 0x16, 0x17, 0x25, 0x26, 0x27, 0x28, 0x2A, 0x30, 0x31):
            pass
        elif op == 0x09:  # Assert
            a.append(self.u16())
            a.append(self.expr())
        elif op == 0x0A:  # Case
            nxt = self.u16()
            a.append(nxt)
            if nxt != 0xFFFF:
                a.append(self.expr())
        elif op == 0x0C:  # LabelTable
            while True:
                nm = self.name()
                off = self.i32()
                a.append((nm[1], off))
                if nm[1] == "None":
                    break
        elif op in (0x0F, 0x10, 0x14, 0x1A):  # Let, DynArrayElement, LetBool, ArrayElement
            a.append(self.expr())
            a.append(self.expr())
        elif op == 0x11:  # New
            for _ in range(4):
                a.append(self.expr())
        elif op in (0x12, 0x19):  # ClassContext, Context
            a.append(self.expr())
            a.append(self.u16())
            a.append(self.u8())
            a.append(self.expr())
        elif op in (0x13, 0x2E):  # MetaCast, DynamicCast
            a.append(self.obj())
            a.append(self.expr())
        elif op == 0x18:  # Skip
            a.append(self.u16())
            a.append(self.expr())
        elif op in (0x1B, 0x39):  # VirtualFunction, GlobalFunction (HP2: 0x39, see doc)
            a.append(self.name())
            self.params(a)
        elif op == 0x1C:  # FinalFunction
            a.append(self.obj())
            self.params(a)
        elif op == 0x1D:
            a.append(self.i32())
        elif op == 0x1E:
            a.append(self.f32())
        elif op == 0x1F:  # StringConst (zero-terminated, 8-bit)
            start = self.r.p
            while self.r.d[self.r.p] != 0:
                self.r.p += 1
            s = self.r.d[start:self.r.p].decode("latin-1")
            self.r.p += 1
            self.mem += len(s) + 1
            a.append(s)
        elif op == 0x34:  # UnicodeStringConst
            start = self.r.p
            while self.r.d[self.r.p:self.r.p + 2] != b"\0\0":
                self.r.p += 2
            s = self.r.d[start:self.r.p].decode("utf-16-le")
            self.r.p += 2
            self.mem += len(s) * 2 + 2
            a.append(s)
        elif op == 0x21:
            a.append(self.name())
        elif op == 0x22:
            a.extend([self.i32(), self.i32(), self.i32()])
        elif op == 0x23:
            a.extend([self.f32(), self.f32(), self.f32()])
        elif op in (0x24, 0x2C):
            a.append(self.u8())
        elif op == 0x2F:  # Iterator
            a.append(self.expr())
            a.append(self.u16())
        elif op in (0x32, 0x33):  # StructCmpEq/Ne
            a.append(self.obj())
            a.append(self.expr())
            a.append(self.expr())
        elif op == 0x36:  # StructMember
            a.append(self.obj())
            a.append(self.expr())
        elif op in CONVERSIONS:
            a.append(self.expr())
        elif 0x60 <= op < 0x70:  # extended native
            idx = ((op - 0x60) << 8) | self.u8()
            t.name = f"native{idx}"
            t.args.append(idx)
            self.params(a)
            t.op = ("native", idx)
        elif op >= 0x70:
            t.name = f"native{op}"
            t.args.append(op)
            self.params(a)
            t.op = ("native", op)
        else:
            raise ValueError(f"unknown token {op:#04x} at disk {disk:#x} mem {mem}")
        return t

    def params(self, a):
        while True:
            p = self.expr()
            if p.op == 0x16:
                break
            a.append(p)


def parse_script(pkg, r, script_size):
    sp = ScriptParser(pkg, r)
    toks = []
    while sp.mem < script_size:
        toks.append(sp.expr())
    if sp.mem != script_size:
        raise ValueError(f"script size mismatch: parsed {sp.mem} != {script_size}")
    parse_script.last_hist = sp.histogram
    return toks


parse_script.last_hist = collections.Counter()


# ------------------------------------------------------------------------------------------------
# Pretty printer (expression-level, no control-flow structuring)
# ------------------------------------------------------------------------------------------------
BINARY_OPS = None


class Printer:
    def __init__(self, world: World, fn: Field):
        self.w = world
        self.fn = fn
        self.pkg = fn.pkg
        self.natives = world.natives()

    def objname(self, ref):
        return self.pkg.obj_name(ref[1]) if ref[1] else "None"

    def objpath(self, ref):
        return self.pkg.obj_path(ref[1]) if ref[1] else "None"

    def native_call(self, idx, args):
        f = self.natives.get(idx)
        if f is None:
            return f"native{idx}({', '.join(args)})"
        nm = f.name
        if f.func_flags & 0x1000:  # operator
            # friendly name is stored in the function's FriendlyName; name of the export is e.g. Add_IntInt
            sym = OPERATOR_SYMBOLS.get(nm.split("_")[0], nm)
            if f.func_flags & 0x10 or len(args) == 1:  # pre operator
                if f.oper_prec == 0 and len(args) == 1 and not (f.func_flags & 0x10):
                    return f"({args[0]}{sym})"
                return f"{sym}{args[0]}" if len(args) == 1 else f"{sym}({', '.join(args)})"
            if len(args) == 2:
                return f"({args[0]} {sym} {args[1]})"
        return f"{nm}({', '.join(args)})"

    def e(self, t: Tok) -> str:
        op = t.op
        a = t.args
        if isinstance(op, tuple):
            return self.native_call(op[1], [self.e(x) for x in a[1:]])
        if op in (0x00, 0x01, 0x29):
            return self.objname(a[0])
        if op == 0x02:
            return f"Default.{self.objname(a[0])}"
        if op == 0x04:
            return f"return {self.e(a[0])}" if a[0].op != 0x0B else "return"
        if op == 0x05:
            return f"switch ({self.e(a[1])})"
        if op == 0x06:
            return f"goto L{a[0]:04X}"
        if op == 0x07:
            return f"if (!({self.e(a[1])})) goto L{a[0]:04X}"
        if op == 0x08:
            return "stop"
        if op == 0x09:
            return f"assert({self.e(a[1])})  // line {a[0]}"
        if op == 0x0A:
            return "default:" if a[0] == 0xFFFF else f"case {self.e(a[1])}:  // next L{a[0]:04X}"
        if op == 0x0B:
            return ""
        if op == 0x0C:
            return "labels " + ", ".join(f"{n}=L{o:04X}" for n, o in a if n != "None")
        if op == 0x0D:
            return f"goto {self.e(a[0])}"
        if op == 0x0E:
            return self.e(a[0])
        if op in (0x0F, 0x14):
            return f"{self.e(a[0])} = {self.e(a[1])}"
        if op in (0x10, 0x1A):  # operands: index expression first, then the array
            return f"{self.e(a[1])}[{self.e(a[0])}]"
        if op == 0x11:
            parts = [self.e(x) for x in a]
            return f"new({parts[0]}, {parts[1]}, {parts[2]}) {parts[3]}"
        if op == 0x12:
            return f"{self.e(a[0])}.static.{self.e(a[3])}"
        if op == 0x19:
            return f"{self.e(a[0])}.{self.e(a[3])}"
        if op == 0x13:
            return f"class<{self.objname(a[0])}>({self.e(a[1])})"
        if op == 0x2E:
            return f"{self.objname(a[0])}({self.e(a[1])})"
        if op == 0x17:
            return "self"
        if op == 0x18:
            return self.e(a[1])
        if op == 0x1B:
            return f"{a[0][1]}({', '.join(self.e(x) for x in a[1:])})"
        if op == 0x39:
            return f"global.{a[0][1]}({', '.join(self.e(x) for x in a[1:])})"
        if op == 0x1C:
            fp, fe = self.w.resolve(self.pkg, a[0][1])
            nm = fe.name if fe is not None and not isinstance(fe, str) else self.objname(a[0])
            outer = ""
            if fe is not None and not isinstance(fe, str) and fp is not None:
                cls = fp.obj_name(fe.package)
                # a final call to a same-named function of another class is a super call
                if fe.name.lower() == self.fn.name.lower() and                         self.pkg.obj_name(self.fn.export.package) != cls:
                    outer = "super(" + cls + ")."
            return f"{outer}{nm}({', '.join(self.e(x) for x in a[1:])})"
        if op == 0x1D:
            return str(a[0])
        if op == 0x1E:
            return f"{a[0]:g}"
        if op in (0x1F, 0x34):
            return json.dumps(a[0])
        if op == 0x20:
            return f"Object'{self.objpath(a[0])}'"
        if op == 0x21:
            return f"'{a[0][1]}'"
        if op == 0x22:
            return f"rot({a[0]},{a[1]},{a[2]})"
        if op == 0x23:
            return f"vect({a[0]:g},{a[1]:g},{a[2]:g})"
        if op in (0x24, 0x2C):
            return str(a[0])
        if op == 0x25:
            return "0"
        if op == 0x26:
            return "1"
        if op == 0x27:
            return "true"
        if op == 0x28:
            return "false"
        if op == 0x2A:
            return "None"
        if op == 0x2D:
            return self.e(a[0])
        if op == 0x2F:
            return f"foreach {self.e(a[0])}  // end L{a[1]:04X}"
        if op == 0x30:
            return "iterator pop"
        if op == 0x31:
            return "iterator next"
        if op in (0x32, 0x33):
            return f"({self.e(a[1])} {'==' if op == 0x32 else '!='} {self.e(a[2])})"
        if op == 0x36:
            return f"{self.e(a[1])}.{self.objname(a[0])}"
        if op == 0x37:
            return f"{self.e(a[0])}.Length"
        if op in CONVERSIONS:
            return f"{CONVERSIONS[op].split('To')[1]}({self.e(a[0])})"
        return f"<{op:#x}>"

    def listing(self) -> list[str]:
        out = []
        for t in self.fn.tokens or []:
            s = self.e(t)
            if s:
                out.append(f"L{t.mem:04X}  {s}")
        return out


OPERATOR_SYMBOLS = {
    "Add": "+", "Subtract": "-", "Multiply": "*", "Divide": "/", "Percent": "%", "Less": "<",
    "Greater": ">", "LessEqual": "<=", "GreaterEqual": ">=", "EqualEqual": "==", "NotEqual": "!=",
    "ComplementEqual": "~=", "AndAnd": "&&", "OrOr": "||", "XorXor": "^^", "And": "&", "Or": "|",
    "Xor": "^", "Not": "!", "Complement": "~", "Subtract_Pre": "-", "AddAdd": "++",
    "SubtractSubtract": "--", "AddEqual": "+=", "SubtractEqual": "-=", "MultiplyEqual": "*=",
    "DivideEqual": "/=", "LessLess": "<<", "GreaterGreater": ">>", "GreaterGreaterGreater": ">>>",
    "MultiplyMultiply": "**", "Concat": "$", "At": "@", "Dot": "Dot", "Cross": "Cross",
    "ConcatEqual": "$=", "AtEqual": "@=", "Negate": "-",
}


# ------------------------------------------------------------------------------------------------
# Class helpers
# ------------------------------------------------------------------------------------------------
def children(world: World, f: Field) -> list[Field]:
    out = []
    ref = f.children_ref
    p = f.pkg
    guard = 0
    while ref and guard < 100000:
        c = world.field_ref(p, ref)
        if c is None:
            break
        out.append(c)
        p = c.pkg
        ref = c.next_ref
        guard += 1
    return out


def super_chain(world: World, f: Field) -> list[Field]:
    out = [f]
    cur = f
    while cur.super_ref:
        nxt = world.field_ref(cur.pkg, cur.super_ref)
        if nxt is None:
            break
        out.append(nxt)
        cur = nxt
    return out


def class_properties(world: World, cls: Field) -> dict[str, Field]:
    props = {}
    for c in reversed(super_chain(world, cls)):
        for ch in children(world, c):
            if ch.kind.endswith("Property"):
                props[ch.name.lower()] = ch
    return props


# ------------------------------------------------------------------------------------------------
# Default-property decoding (schema driven)
# ------------------------------------------------------------------------------------------------
def read_struct_bin(world, pkg, r, struct_field: Field, depth=0):
    """UE1 StructProperty values are serialised binary (SerializeBin): every member in order."""
    out = {}
    for s in reversed(super_chain(world, struct_field)):
        for m in children(world, s):
            if not m.kind.endswith("Property"):
                continue
            vals = [read_bin_value(world, pkg, r, m, depth + 1) for _ in range(max(1, m.array_dim))]
            out[m.name] = vals[0] if m.array_dim <= 1 else vals
    return out


def read_bin_value(world, pkg, r, prop: Field, depth=0):
    k = prop.kind
    if k == "ByteProperty":
        v = r.u8()
        en = world.field_ref(prop.pkg, prop.inner_refs[0]) if prop.inner_refs and prop.inner_refs[0] else None
        return en.enum_names[v] if en and v < len(en.enum_names) else v
    if k == "IntProperty":
        return r.i32()
    if k == "BoolProperty":
        return bool(r.u8())
    if k == "FloatProperty":
        return round(r.f32(), 6)
    if k in ("ObjectProperty", "ClassProperty"):
        ref = r.index()
        return pkg.obj_path(ref) if ref else None
    if k == "NameProperty":
        return pkg.name_at(r)
    if k == "StrProperty":
        return r.fstring()
    if k == "StringProperty":
        n = prop.inner_refs[0] if prop.inner_refs else 0
        return r.fstring()
    if k == "StructProperty":
        st = world.field_ref(prop.pkg, prop.inner_refs[0])
        return read_struct_bin(world, pkg, r, st, depth)
    if k == "ArrayProperty":
        n = r.index()
        inner = world.field_ref(prop.pkg, prop.inner_refs[0])
        return [read_bin_value(world, pkg, r, inner, depth + 1) for _ in range(n)]
    raise ValueError(f"cannot decode {k}")


def decode_tagged(world: World, pkg: upkg.Package, start: int, end: int, cls: Field):
    """Decode tagged properties at [start,end) of `pkg` using `cls` (a Class Field) as schema."""
    props = class_properties(world, cls)
    r = upkg.Reader(pkg.data, start)
    out = []
    while r.p < end:
        name = pkg.name_at(r)
        if name == "None":
            break
        info = r.u8()
        ptype = info & 0x0F
        size_code = (info >> 4) & 7
        is_array = bool(info & 0x80)
        struct_name = pkg.name_at(r) if ptype == 10 else None
        size = {0: 1, 1: 2, 2: 4, 3: 12, 4: 16}.get(size_code)
        if size is None:
            size = r.u8() if size_code == 5 else r.u16() if size_code == 6 else r.i32()
        idx = 0
        if ptype != 3 and is_array:
            b = r.u8()
            if b & 0x80 == 0:
                idx = b
            elif b & 0xC0 == 0x80:
                idx = ((b & 0x7F) << 8) | r.u8()
            else:
                idx = ((b & 0x3F) << 24) | (r.u8() << 16) | (r.u8() << 8) | r.u8()
        vstart = r.p
        prop = props.get(name.lower())
        val = None
        err = None
        if ptype == 3:
            val = is_array
        else:
            try:
                rr = upkg.Reader(pkg.data, vstart)
                if prop is not None:
                    val = read_bin_value(world, pkg, rr, prop)
                else:
                    val = generic_tag_value(pkg, rr, ptype, size)
                if rr.p != vstart + size:
                    err = f"consumed {rr.p - vstart} of {size}"
            except Exception as ex:
                err = str(ex)
                val = pkg.data[vstart:vstart + size].hex()
            r.p = vstart + size
        out.append({"name": name, "index": idx, "type": upkg.PROP_TYPES.get(ptype, ptype),
                    "struct": struct_name, "value": val, "offset": vstart, "error": err,
                    "declared_in": (prop.path.rsplit(".", 1)[0] if prop else None)})
    return out, r.p


def generic_tag_value(pkg, r, ptype, size):
    if ptype == 1:
        return r.u8()
    if ptype == 2:
        return r.i32()
    if ptype == 4:
        return round(r.f32(), 6)
    if ptype in (5, 8):
        ref = r.index()
        return pkg.obj_path(ref) if ref else None
    if ptype == 6:
        return pkg.name_at(r)
    if ptype == 13:
        return r.fstring()
    v = pkg.data[r.p:r.p + size].hex()
    r.p += size
    return v


# ------------------------------------------------------------------------------------------------
# CLI
# ------------------------------------------------------------------------------------------------
def cmd_selftest(world: World, names):
    hist = collections.Counter()
    tot = collections.Counter()
    for name in names:
        p = world.pkg(name)
        if not p:
            continue
        ok = bad = 0
        nbytes = 0
        for e in p.exports:
            if e.class_name not in ("Struct", "Function", "State", "Class", "Const", "Enum") and \
                    not e.class_name.endswith("Property"):
                continue
            f = world.field(p, e)
            if f.error:
                bad += 1
                if bad <= 5:
                    print(f"  FAIL {f.path}: {f.error}")
                continue
            # structural check: non-class fields must end exactly at the export end
            if e.class_name != "Class" and f.end_offset != e.offset + e.size:
                bad += 1
                if bad <= 5:
                    print(f"  FAIL {f.path}: ended at +{f.end_offset - e.offset} of {e.size}")
                continue
            if e.class_name == "Class":
                # the defaults must parse as tagged properties ending exactly at the export end
                try:
                    _, endp = decode_tagged(world, p, f.defaults_offset, e.offset + e.size, f)
                    if endp != e.offset + e.size:
                        raise ValueError(f"defaults end at +{endp - e.offset} of {e.size}")
                except Exception as ex:
                    bad += 1
                    if bad <= 5:
                        print(f"  FAIL defaults {f.path}: {ex}")
                    continue
            ok += 1
            nbytes += f.script_size
            for t in f.tokens or []:
                pass
        # histogram over all tokens (recount)
        for e in p.exports:
            if e.class_name in ("Function", "State", "Class", "Struct"):
                f = world.field(p, e)
                for t in walk(f.tokens or []):
                    k = t.op if not isinstance(t.op, tuple) else "native"
                    hist[k] += 1
        tot["ok"] += ok
        tot["bad"] += bad
        print(f"{name:12s} fields ok {ok:6d}  failed {bad:4d}  script bytes(mem) {nbytes}")
    print(f"TOTAL ok {tot['ok']} failed {tot['bad']}")
    return hist


def walk(toks):
    for t in toks:
        yield t
        for a in t.args:
            if isinstance(a, Tok):
                yield from walk([a])


ALL_SCRIPT_PKGS = ["Core", "Engine", "Editor", "Fire", "UWindow", "UnrealShare", "HPParticle", "HProps",
                   "HPModels", "HPSounds", "hgame"]


def cmd_tree(world: World, pkgname: str, out: str):
    p = world.pkg(pkgname)
    classes = [world.field(p, e) for e in p.exports if e.class_name == "Class"]
    by_super = collections.defaultdict(list)
    names = {}
    for c in classes:
        sup = p.obj_path(c.super_ref) if c.super_ref else ""
        by_super[sup.split(".")[-1]].append(c)
        names[c.name] = c
    lines = []
    roots = sorted({k for k in by_super if k not in names}, key=str.lower)

    def emit(c: Field, depth: int):
        ch = children(world, c)
        funcs = [x for x in ch if x.kind == "Function"]
        states = [x for x in ch if x.kind == "State"]
        nprops = sum(1 for x in ch if x.kind.endswith("Property"))
        natives = [x.name for x in funcs if x.func_flags & 0x400]
        lines.append(f"{'  ' * depth}{c.name}  [{' '.join(flag_names(c.class_flags, CLASS_FLAGS))}]"
                     f" props={nprops} funcs={len(funcs)} states={len(states)}"
                     + (f" config={c.config_name}" if c.config_name and c.config_name != "None" else "")
                     + (f" NATIVE: {', '.join(natives)}" if natives else ""))
        if states:
            lines.append(f"{'  ' * depth}    states: " + ", ".join(
                s.name + ("(auto)" if s.state_flags & 2 else "") for s in states))
        for sub in sorted(by_super.get(c.name, []), key=lambda x: x.name.lower()):
            emit(sub, depth + 1)

    for root in roots:
        lines.append(f"{root}  (external)")
        for c in sorted(by_super[root], key=lambda x: x.name.lower()):
            emit(c, 1)
    with open(out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print(f"{len(classes)} classes -> {out}")


def disassemble(world: World, f: Field) -> list[str]:
    hdr = [f"// {f.path}  kind={f.kind} script={f.script_size}B(mem) {len(f.script)}B(disk) "
           f"@{f.pkg.short}@{f.script_disk_start:#x}"]
    if f.kind == "Function":
        hdr.append(f"// flags=[{' '.join(flag_names(f.func_flags, FUNC_FLAGS))}] native={f.native} "
                   f"prec={f.oper_prec}")
        params = [c for c in children(world, f) if c.kind.endswith("Property")]
        hdr.append("// locals/params: " + ", ".join(
            f"{c.kind.replace('Property', '')} {c.name}"
            + ("(parm)" if c.prop_flags & 0x80 else "") + ("(out)" if c.prop_flags & 0x100 else "")
            + ("(ret)" if c.prop_flags & 0x400 else "") + ("(opt)" if c.prop_flags & 0x10 else "")
            for c in params))
    pr = Printer(world, f)
    return hdr + pr.listing()


def find_field(world, p, path):
    low = path.lower()
    for e in p.exports:
        if e.path.lower() == low and e.class_name in ("Function", "State", "Class", "Struct"):
            return world.field(p, e)
    return None


_EFFECTIVE: dict = {}


def effective_defaults(world: World, cls: Field) -> dict:
    """Class defaults with inheritance applied. UE1 stores in each class only the properties that
    differ from its super class's defaults, so the effective value is the last one found walking
    Object -> ... -> cls. Returns {prop[idx]: (value, path of the class that set it)}.
    Note: properties never set anywhere are zero/empty/false (not listed)."""
    key = cls.path
    if key in _EFFECTIVE:
        return _EFFECTIVE[key]
    out = {}
    if cls.super_ref:
        sup = world.field_ref(cls.pkg, cls.super_ref)
        if sup is not None and sup.kind == "Class":
            out.update(effective_defaults(world, sup))
    e = cls.export
    if cls.defaults_offset:
        vals, _ = decode_tagged(world, cls.pkg, cls.defaults_offset, e.offset + e.size, cls)
        for v in vals:
            k = v["name"] + (f"[{v['index']}]" if v["index"] else "")
            out[k] = (v["value"], cls.path)
    _EFFECTIVE[key] = out
    return out


def cmd_defaults(world: World, pkgname: str, outdir: str, only: list[str]):
    p = world.pkg(pkgname)
    os.makedirs(outdir, exist_ok=True)
    allrows = {}
    fails = 0
    count = 0
    for e in p.exports:
        if e.class_name != "Class":
            continue
        if only and e.name.lower() not in {o.lower() for o in only}:
            continue
        f = world.field(p, e)
        vals, _ = decode_tagged(world, p, f.defaults_offset, e.offset + e.size, f)
        count += 1
        sup = p.obj_path(f.super_ref) if f.super_ref else ""
        lines = [f"// {pkgname}.{e.name} extends {sup}   defaults @ {p.short}@{f.defaults_offset:#x}"]
        rows = []
        for v in vals:
            key = v["name"] + (f"[{v['index']}]" if v["index"] else "")
            if v["error"]:
                fails += 1
            lines.append(f"{key} = {json.dumps(v['value'], ensure_ascii=False)}"
                         + (f"   // {v['declared_in']}" if v["declared_in"] else "   // (undeclared)")
                         + (f"  ERROR {v['error']}" if v["error"] else ""))
            rows.append({"prop": key, "value": v["value"], "declared_in": v["declared_in"],
                         "offset": v["offset"], "error": v["error"]})
        allrows[e.name] = {"super": sup, "defaults_offset": f.defaults_offset, "props": rows}
        eff = effective_defaults(world, f)
        lines.append("")
        lines.append("// ---- effective defaults (inheritance applied; 'from' = class that set it) ----")
        for k in sorted(eff, key=str.lower):
            val, src = eff[k]
            lines.append(f"{k} = {json.dumps(val, ensure_ascii=False)}   // from {src}")
        with open(os.path.join(outdir, f"{e.name}.txt"), "w", encoding="utf-8") as fh:
            fh.write("\n".join(lines) + "\n")
    with open(os.path.join(outdir, f"_{pkgname}_defaults.json"), "w", encoding="utf-8") as fh:
        json.dump(allrows, fh, indent=1, ensure_ascii=False)
    print(f"{count} classes, {fails} property decode errors -> {outdir}")


def main(argv):
    if len(argv) < 3:
        print(__doc__)
        return 1
    cmd, root = argv[1], argv[2]
    world = World([root])
    if cmd == "selftest":
        hist = cmd_selftest(world, argv[3:] or ALL_SCRIPT_PKGS)
        print("token histogram:")
        for k, v in sorted(hist.items(), key=lambda kv: (-kv[1])):
            nm = TOKEN_NAMES.get(k, k) if not isinstance(k, str) else k
            print(f"  {k if isinstance(k, str) else hex(k):>8s} {nm:20s} {v}")
    elif cmd == "tree":
        cmd_tree(world, argv[3], argv[4])
    elif cmd == "dis":
        p = world.pkg(argv[3])
        for path in argv[4:]:
            f = find_field(world, p, path)
            if not f:
                print(f"{path}: not found")
                continue
            print("\n".join(disassemble(world, f)))
            print()
    elif cmd == "disall":
        p = world.pkg(argv[3])
        outdir = argv[4]
        os.makedirs(outdir, exist_ok=True)
        per_class = collections.defaultdict(list)
        for e in p.exports:
            if e.class_name in ("Function", "State") or (e.class_name == "Class"):
                f = world.field(p, e)
                if not f.tokens:
                    continue
                cls = e.path.split(".")[0]
                per_class[cls].append("\n".join(disassemble(world, f)))
        for cls, blocks in per_class.items():
            with open(os.path.join(outdir, f"{cls}.txt"), "w", encoding="utf-8") as fh:
                fh.write("\n\n".join(blocks) + "\n")
        print(f"{len(per_class)} classes disassembled -> {outdir}")
    elif cmd == "defaults":
        cmd_defaults(world, argv[3], argv[4], argv[5:])
    elif cmd == "natives":
        nat = world.natives()
        with open(argv[3], "w", encoding="utf-8") as fh:
            for k in sorted(nat):
                f = nat[k]
                fh.write(f"{k:5d} {f.path:60s} [{' '.join(flag_names(f.func_flags, FUNC_FLAGS))}]\n")
        # native (non-numbered) functions per package
        print(f"{len(nat)} numbered natives -> {argv[3]}")
    else:
        print(__doc__)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
