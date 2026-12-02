"""Decode class default objects (CDO) of every class in HP1 System\\*.u and write them as text/JSON.

UE1 stores, at the end of each Class export, the class defaults as TAGGED properties that differ from the
superclass defaults (delta).  Struct values inside tags are binary (SerializeBin: member by member in field
order); arrays are compact count + elements.  This tool builds a cross-package registry of classes, structs,
enums and properties (via ue1obj.read_object) so it can decode every value, then writes:
  OUT/defaults/<Package>/<Class>.txt   own (delta) defaults, and effective merged defaults
  OUT/defaults/all_defaults.json       {Class: {"package", "super", "own": {...}, "effective": {...}}}
  OUT/defaults/decode_report.txt       counts / failures

Also exposes: Registry (import it to decode property tags of level actors etc.)

Usage: python -I tools/hp1/defaults.py [HP1_ROOT] [OUT_DIR]
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import glob
import json
import os
import struct
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ue1obj  # noqa: E402
import upkg  # noqa: E402
from upkg import Reader  # noqa: E402

PROPCLASS_TO_TYPE = {"ByteProperty": "Byte", "IntProperty": "Int", "BoolProperty": "Bool", "FloatProperty": "Float",
                     "ObjectProperty": "Object", "NameProperty": "Name", "StrProperty": "Str",
                     "ClassProperty": "Class", "ArrayProperty": "Array", "StructProperty": "Struct",
                     "StringProperty": "String"}


class Prop:
    __slots__ = ("name", "kind", "array_dim", "flags", "category", "enum", "struct", "inner", "owner", "pclass")

    def __repr__(self):
        return f"<{self.kind} {self.owner}.{self.name}[{self.array_dim}]>"


class Registry:
    def __init__(self, root: str):
        self.root = root
        self.pkgs = {}
        self.classes = {}      # lower name -> dict(pkg, export, super_name, props(list), obj)
        self.structs = {}      # lower name -> dict(props list, super)
        self.enums = {}        # lower name -> list of names
        self.scoped_structs = {}   # (owner class lower, struct lower) -> entry (struct names are not unique)
        files = sorted(glob.glob(os.path.join(root, "System", "*.u")))
        for f in files:
            pkg = upkg.load(f)
            pn = os.path.splitext(os.path.basename(f))[0]
            self.pkgs[pn] = pkg
            for e in pkg.exports:
                if e.class_name in ("Class", "Struct"):
                    o = ue1obj.read_object(pkg, e)
                    sup = pkg.obj_name(o.super) if o.super else ""
                    props = self._props(pkg, o.children, e.name)
                    entry = dict(pkg=pn, export=e, super=sup, props=props, obj=o, name=e.name)
                    if e.class_name == "Class":
                        self.classes.setdefault(e.name.lower(), entry)
                    else:
                        owner = pkg.obj_name(e.package) if e.package else ""
                        entry["owner"] = owner
                        self.structs.setdefault(e.name.lower(), entry)
                        self.scoped_structs[(owner.lower(), e.name.lower())] = entry
                elif e.class_name == "Enum":
                    o = ue1obj.read_object(pkg, e)
                    self.enums.setdefault(e.name.lower(), o.values)

    def _props(self, pkg, child, owner):
        out = []
        guard = 0
        while child and guard < 5000:
            guard += 1
            ce = pkg.exports[child - 1]
            o = ue1obj.read_object(pkg, ce)
            if ce.class_name.endswith("Property"):
                p = Prop()
                p.name = ce.name
                p.kind = PROPCLASS_TO_TYPE.get(ce.class_name, ce.class_name)
                p.array_dim = o.array_dim
                p.flags = o.flags
                p.category = o.category
                p.owner = owner
                p.enum = pkg.obj_name(o.enum) if o.enum else None
                p.struct = pkg.obj_name(o.struct) if o.struct else None
                p.pclass = pkg.obj_name(o.prop_class) if o.prop_class else None
                p.inner = None
                if o.inner:
                    ie = pkg.exports[o.inner - 1]
                    io = ue1obj.read_object(pkg, ie)
                    ip = Prop()
                    ip.name = ie.name
                    ip.kind = PROPCLASS_TO_TYPE.get(ie.class_name, ie.class_name)
                    ip.array_dim = 1
                    ip.flags = io.flags
                    ip.category = ""
                    ip.owner = owner
                    ip.enum = pkg.obj_name(io.enum) if io.enum else None
                    ip.struct = pkg.obj_name(io.struct) if io.struct else None
                    ip.pclass = None
                    ip.inner = None
                    p.inner = ip
                out.append(p)
            child = o.next
        return out

    # ---- lookups --------------------------------------------------------------------------------------
    def class_chain(self, name):
        chain = []
        c = self.classes.get(name.lower())
        while c is not None:
            chain.append(c)
            c = self.classes.get(c["super"].lower()) if c["super"] else None
        return chain   # most derived first

    def find_prop(self, cls_name, prop_name):
        pl = prop_name.lower()
        for c in self.class_chain(cls_name):
            for p in c["props"]:
                if p.name.lower() == pl:
                    return p
        return None

    def find_struct(self, sname, scope_cls=None):
        sl = (sname or "").lower()
        if scope_cls:
            for c in self.class_chain(scope_cls):
                s = self.scoped_structs.get((c["name"].lower(), sl))
                if s is not None:
                    return s
        return self.structs.get(sl)

    def struct_fields(self, sname, scope_cls=None):
        """Field list in serialisation order (own fields then super-struct fields, each in Children order)."""
        s = self.find_struct(sname, scope_cls)
        if s is None:
            return None
        fields = list(s["props"])
        if s["super"]:
            sup = self.struct_fields(s["super"], s.get("owner"))
            if sup:
                fields += sup
        return fields

    # ---- value decoding -------------------------------------------------------------------------------
    def obj_ref(self, pkg, ref):
        if ref == 0:
            return "None"
        try:
            if ref < 0:
                imp = pkg.imports[-ref - 1]
                return f"{imp.class_name}'{pkg.obj_path(ref)}'"
            e = pkg.exports[ref - 1]
            return f"{e.class_name}'{pkg.obj_path(ref)}'"
        except IndexError:
            return f"<badref {ref}>"

    def read_scalar(self, pkg, r: Reader, p: Prop):
        k = p.kind
        if k == "Byte":
            v = r.u8()
            if p.enum:
                vals = self.enums.get(p.enum.lower())
                if vals and v < len(vals):
                    return vals[v]
            return v
        if k == "Int":
            return r.i32()
        if k == "Float":
            return round(r.f32(), 6)
        if k == "Bool":
            return bool(r.u8())
        if k in ("Object", "Class"):
            return self.obj_ref(pkg, r.index())
        if k == "Name":
            return pkg.name_at(r)
        if k == "Str":
            return r.fstring()
        if k == "Struct":
            return self.read_struct_bin(pkg, r, p.struct, p.owner)
        if k == "Array":
            n = r.index()
            return [self.read_scalar(pkg, r, p.inner) for _ in range(n)]
        raise ValueError(f"unsupported kind {k}")

    def read_struct_bin(self, pkg, r: Reader, sname, scope_cls=None):
        fields = self.struct_fields(sname, scope_cls)
        if fields is None:
            raise ValueError(f"unknown struct {sname}")
        out = {}
        for f in fields:
            if f.array_dim > 1:
                out[f.name] = [self.read_scalar(pkg, r, f) for _ in range(f.array_dim)]
            else:
                out[f.name] = self.read_scalar(pkg, r, f)
        return out

    def decode_tags(self, pkg, tags, cls_name, raw_ok=True):
        """tags: list of upkg.PropTag (values raw at value_offset). Returns list of (name, index, value, err)."""
        out = []
        for t in tags:
            p = self.find_prop(cls_name, t.name) if cls_name else None
            err = None
            if t.type == "Bool":
                val = t.bool_value
            else:
                r = Reader(pkg.data, t.value_offset)
                try:
                    if t.type == "Struct":
                        val = self.read_struct_bin(pkg, r, t.struct_name, p.owner if p else cls_name)
                    elif t.type == "Array":
                        if p is None or p.inner is None:
                            raise ValueError("no array property info")
                        n = r.index()
                        val = [self.read_scalar(pkg, r, p.inner) for _ in range(n)]
                    else:
                        q = p
                        if q is None:
                            q = Prop()
                            q.kind, q.enum, q.struct, q.inner = t.type, None, None, None
                        val = self.read_scalar(pkg, r, q)
                    if r.p != t.value_offset + t.size:
                        err = f"size mismatch: read {r.p - t.value_offset} of {t.size}"
                        if raw_ok:
                            val = {"_raw": pkg.data[t.value_offset:t.value_offset + t.size].hex(), "_partial": val}
                except Exception as ex:
                    err = str(ex)
                    val = {"_raw": pkg.data[t.value_offset:t.value_offset + t.size].hex()}
            out.append((t.name, t.array_index, val, err))
        return out


def fmt(v):
    if isinstance(v, float):
        return repr(v)
    if isinstance(v, dict):
        return "(" + ",".join(f"{k}={fmt(x)}" for k, x in v.items()) + ")"
    if isinstance(v, list):
        return "[" + ", ".join(fmt(x) for x in v) + "]"
    if isinstance(v, str):
        return v if ("'" in v or v.replace("_", "").isalnum()) else json.dumps(v)
    return str(v)


def main():
    root = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
    reg = Registry(root)
    odir = os.path.join(out, "defaults")
    os.makedirs(odir, exist_ok=True)
    allj = {}
    nprops = nerr = 0
    errs = []
    own = {}
    for key, c in reg.classes.items():
        pkg = reg.pkgs[c["pkg"]]
        dec = reg.decode_tags(pkg, c["obj"].defaults, c["name"])
        own[key] = dec
        for name, idx, val, err in dec:
            nprops += 1
            if err:
                nerr += 1
                errs.append(f"{c['pkg']}.{c['name']}.{name}[{idx}]: {err}")
    for key, c in reg.classes.items():
        eff = {}
        src = {}
        for cc in reversed(reg.class_chain(c["name"])):
            for name, idx, val, err in own[cc["name"].lower()]:
                k = name if idx == 0 else f"{name}[{idx}]"
                eff[k] = val
                src[k] = cc["name"]
        d = dict(package=c["pkg"], super=c["super"],
                 own={(n if i == 0 else f"{n}[{i}]"): v for n, i, v, e in own[key]},
                 effective=eff, source=src)
        allj[c["name"]] = d
        pdir = os.path.join(odir, c["pkg"])
        os.makedirs(pdir, exist_ok=True)
        with open(os.path.join(pdir, c["name"] + ".txt"), "w", encoding="utf-8") as f:
            chain = " <- ".join(x["name"] + "[" + x["pkg"] + "]" for x in reg.class_chain(c["name"]))
            f.write(f"// {c['pkg']}.{c['name']}   chain: {chain}\n")
            f.write(f"// defaults_offset in {c['pkg']}.u: {c['obj'].defaults_offset}\n")
            f.write("// ---- own (delta vs. superclass) defaults: Package.Class.default.Property = value\n")
            for n, i, v, e in own[key]:
                f.write(f"{n}{'' if i == 0 else f'[{i}]'} = {fmt(v)}{'   // ERR ' + e if e else ''}\n")
            f.write("// ---- effective defaults (merged down the class chain; '<- Class' = where set)\n")
            for k in sorted(eff, key=str.lower):
                f.write(f"{k} = {fmt(eff[k])}   <- {src[k]}\n")
    with open(os.path.join(odir, "all_defaults.json"), "w", encoding="utf-8") as f:
        json.dump(allj, f, indent=1, default=str)
    with open(os.path.join(odir, "decode_report.txt"), "w", encoding="utf-8") as f:
        f.write(f"classes {len(reg.classes)} structs {len(reg.structs)} enums {len(reg.enums)}\n")
        f.write(f"default property tags decoded: {nprops}, with errors: {nerr}\n")
        f.write("\n".join(errs) + "\n")
    print(f"classes {len(reg.classes)} structs {len(reg.structs)} enums {len(reg.enums)} tags {nprops} errors {nerr}")
    for e in errs[:30]:
        print(" ", e)


if __name__ == "__main__":
    main()
