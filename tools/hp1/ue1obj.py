"""UE1 (HP1, package v76) script-object readers built on tools/upkg/upkg.py.

Verified on HP1 bytes (see docs/analysis/HP1.md section 4):
  * Class exports have NO leading tagged-property block; Struct/Function/State/Property/Const exports DO
    (a single 'None' name index).
  * UField:    SuperField(ci) Next(ci)
  * UConst:    UField + FString Value
  * UEnum:     UField + TArray<FName>
  * UProperty: UField + ArrayDim(i32) PropertyFlags(u32) Category(name) [RepOffset(u16) if CPF_Net 0x20]
               + Byte:Enum(ci) Object:PropertyClass(ci) Class:+MetaClass(ci) Struct:Struct(ci) Array:Inner(ci)
               (Fixed/Map not used in HP1)
  * UStruct:   UField + ScriptText(ci) Children(ci) FriendlyName(name) Line(i32) TextPos(i32) ScriptSize(i32)
               + bytecode (tokens serialised one by one; object/name refs are compact indices on disk,
               4 bytes in memory; ScriptSize is the in-memory size)
  * UFunction: UStruct + iNative(u16) OperPrecedence(u8) FunctionFlags(u32) [RepOffset(u16) if FUNC_Net 0x40]
  * UState:    UStruct + ProbeMask(u64) IgnoreMask(u64) LabelTableOffset(u16) StateFlags(u32)
  * UClass:    UState + ClassFlags(u32) ClassGuid(16) Dependencies(TArray{Class ci, Deep u32, CRC u32})
               PackageImports(TArray<name ci>) ClassWithin(ci) ClassConfigName(name) + default properties
               (tagged, terminated by 'None')
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import struct
import sys

sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
import upkg  # noqa: E402
from upkg import Reader  # noqa: E402

CPF_NET = 0x20
FUNC_NET = 0x40

# ---------------------------------------------------------------------------------------------------------
# Bytecode walker (UE1 / UT-style token set).  Returns the token histogram so we can prove there are no
# unknown (custom) tokens.  mem counts the in-memory size (obj/name = 4 bytes).
# ---------------------------------------------------------------------------------------------------------
class ScriptWalker:
    def __init__(self, pkg: upkg.Package, r: Reader):
        self.pkg = pkg
        self.r = r
        self.mem = 0
        self.hist = {}

    def b(self):
        self.mem += 1
        return self.r.u8()

    def w(self):
        self.mem += 2
        return self.r.u16()

    def i(self):
        self.mem += 4
        return self.r.i32()

    def obj(self):
        self.mem += 4
        return self.r.index()

    def name(self):
        self.mem += 4
        return self.r.index()

    def params(self):
        while True:
            if self.peek() == 0x16:
                self.b()
                return
            self.expr()

    def peek(self):
        return self.r.d[self.r.p]

    def expr(self):
        t = self.b()
        self.hist[t] = self.hist.get(t, 0) + 1
        if t >= 0x70:            # native function call
            self.params()
        elif t >= 0x60:          # extended native
            self.b()
            self.params()
        elif t in (0x00, 0x01, 0x02, 0x29, 0x20):   # Local/Instance/DefaultVariable, NativeParm, ObjectConst
            self.obj()
        elif t == 0x04:          # Return
            self.expr()
        elif t == 0x05:          # Switch
            self.b()
            self.expr()
        elif t == 0x06:          # Jump
            self.w()
        elif t == 0x07:          # JumpIfNot
            self.w()
            self.expr()
        elif t in (0x08, 0x0B, 0x16, 0x17, 0x25, 0x26, 0x27, 0x28, 0x2A, 0x30, 0x31):
            pass
        elif t == 0x09:          # Assert
            self.w()
            self.expr()
        elif t == 0x0A:          # Case
            off = self.w()
            if off != 0xFFFF:
                self.expr()
        elif t == 0x0C:          # LabelTable
            while True:
                n = self.name()
                self.i()
                if self.pkg.names[n] == "None":
                    break
        elif t == 0x0D:          # GotoLabel
            self.expr()
        elif t == 0x0E:          # EatString (HP1: expr only, no skip word; verified PlayerPawn.SShot)
            self.expr()
        elif t in (0x0F, 0x14, 0x10, 0x1A):   # Let, LetBool, DynArrayElement, ArrayElement
            self.expr()
            self.expr()
        elif t == 0x11:          # New
            for _ in range(4):
                self.expr()
        elif t in (0x12, 0x19):  # ClassContext, Context
            self.expr()
            self.w()
            self.b()
            self.expr()
        elif t in (0x13, 0x2E):  # MetaCast, DynamicCast
            self.obj()
            self.expr()
        elif t == 0x18:          # Skip
            self.w()
            self.expr()
        elif t in (0x1B, 0x38):  # VirtualFunction, GlobalFunction
            self.name()
            self.params()
        elif t == 0x1C:          # FinalFunction
            self.obj()
            self.params()
        elif t == 0x1D:
            self.i()
        elif t == 0x1E:
            self.i()
        elif t == 0x1F:          # StringConst (zero terminated)
            while self.b() != 0:
                pass
        elif t == 0x21:
            self.name()
        elif t == 0x22 or t == 0x23:
            self.i(); self.i(); self.i()
        elif t in (0x24, 0x2C):
            self.b()
        elif t == 0x37:          # dynamic array length, int(Array) (1 use: HPParticle SpellLearnFX.DrawSpell)
            self.expr()
        elif t == 0x2D:          # BoolVariable
            self.expr()
        elif t == 0x2F:          # Iterator
            self.expr()
            self.w()
        elif t in (0x32, 0x33):  # StructCmpEq/Ne
            self.obj()
            self.expr()
            self.expr()
        elif t == 0x36:          # StructMember
            self.obj()
            self.expr()
        elif 0x39 <= t < 0x60:   # primitive conversions
            self.expr()
        else:
            raise ValueError(f"unknown token {t:#x} at {self.r.p - 1:#x}")

    def run(self, size: int):
        while self.mem < size:
            self.expr()
        if self.mem != size:
            raise ValueError(f"script size mismatch mem={self.mem} expected={size}")


# ---------------------------------------------------------------------------------------------------------
class ObjInfo(dict):
    __getattr__ = dict.get


def read_field_header(pkg, e, r, tagged=True):
    if tagged:
        upkg.read_prop_tags(pkg, r, e.offset + e.size)   # expect just None
    o = ObjInfo()
    o.super = r.index()
    o.next = r.index()
    return o


def read_struct(pkg, e, r, o, hist=None):
    o.script_text = r.index()
    o.children = r.index()
    o.friendly_name = pkg.names[r.index()]
    o.line = r.i32()
    o.text_pos = r.i32()
    o.script_size = r.i32()
    o.script_disk_start = r.p
    w = ScriptWalker(pkg, r)
    w.run(o.script_size)
    o.script_disk_size = r.p - o.script_disk_start
    if hist is not None:
        for k, v in w.hist.items():
            hist[k] = hist.get(k, 0) + v
    return o


def read_object(pkg: upkg.Package, e: upkg.Export, hist=None) -> ObjInfo:
    """Parse a script object export. Raises if the bytes do not end exactly at the export end."""
    r = Reader(pkg.data, e.offset)
    end = e.offset + e.size
    cn = e.class_name
    o = None
    if cn == "Class":
        o = read_field_header(pkg, e, r, tagged=False)
        read_struct(pkg, e, r, o, hist)
        o.probe_mask = r.bytes(8)
        o.ignore_mask = r.bytes(8)
        o.label_table = r.u16()
        o.state_flags = r.u32()
        o.class_flags = r.u32()
        o.guid = r.bytes(16).hex()
        n = r.index()
        o.deps = [(r.index(), r.u32(), r.u32()) for _ in range(n)]
        n = r.index()
        o.pkg_imports = [pkg.names[r.index()] for _ in range(n)]
        o.within = r.index()
        o.config_name = pkg.names[r.index()]
        o.defaults_offset = r.p
        o.defaults = upkg.read_prop_tags(pkg, r, end)
        # read_prop_tags stops after None
    elif cn in ("Function",):
        o = read_field_header(pkg, e, r)
        read_struct(pkg, e, r, o, hist)
        o.inative = r.u16()
        o.oper_precedence = r.u8()
        o.function_flags = r.u32()
        if o.function_flags & FUNC_NET:
            o.rep_offset = r.u16()
    elif cn == "State":
        o = read_field_header(pkg, e, r)
        read_struct(pkg, e, r, o, hist)
        o.probe_mask = r.bytes(8)
        o.ignore_mask = r.bytes(8)
        o.label_table = r.u16()
        o.state_flags = r.u32()
    elif cn == "Struct":
        o = read_field_header(pkg, e, r)
        read_struct(pkg, e, r, o, hist)
    elif cn == "Const":
        o = read_field_header(pkg, e, r)
        o.value = r.fstring()
    elif cn == "Enum":
        o = read_field_header(pkg, e, r)
        n = r.index()
        o.values = [pkg.names[r.index()] for _ in range(n)]
    elif cn.endswith("Property"):
        o = read_field_header(pkg, e, r)
        o.array_dim = r.i32()
        o.flags = r.u32()
        o.category = pkg.names[r.index()]
        if o.flags & CPF_NET:
            o.rep_offset = r.u16()
        if cn == "ByteProperty":
            o.enum = r.index()
        elif cn == "ObjectProperty":
            o.prop_class = r.index()
        elif cn == "ClassProperty":
            o.prop_class = r.index()
            o.meta_class = r.index()
        elif cn == "StructProperty":
            o.struct = r.index()
        elif cn == "ArrayProperty":
            o.inner = r.index()
        elif cn == "FixedArrayProperty":
            o.inner = r.index()
            o.count = r.i32()
        elif cn == "MapProperty":
            o.key = r.index()
            o.value = r.index()
    else:
        raise ValueError(f"not a script object class: {cn}")
    o.kind = cn
    o.name = e.name
    o.end_ok = (r.p == end)
    o.leftover = end - r.p
    if r.p != end:
        raise ValueError(f"{e.path} ({cn}): parse ended at {r.p - e.offset} of {e.size}")
    return o
