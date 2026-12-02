"""Dump UnrealScript classes from a stripped package as readable pseudo-source:
class header, variables, functions/states with token-level disassembly (memory offsets as jump
targets), and decoded defaultproperties.

Usage:
  python -I tools/hp3/classdump.py <HP3 root> <outdir> <Package> [Class ...]
     (no class list = every class in the package; one .uc.txt per class)
  python -I tools/hp3/classdump.py <HP3 root> - <Package> <Class>.<Function>   (print one function)
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402
import upkg  # noqa: E402

_NATIVES = None


def natives(ps):
    global _NATIVES
    if _NATIVES is None:
        _NATIVES = hp3lib.build_native_table(ps)[0]
    return _NATIVES


def typestr(ps, pd):
    t = pd.type
    def nm(ref, owner=pd.owner):
        return owner.obj_name(ref) if ref else "?"
    if t == "ByteProperty":
        return nm(pd.extra[0]) if pd.extra and pd.extra[0] else "byte"
    if t == "ObjectProperty":
        return nm(pd.extra[0])
    if t == "ClassProperty":
        return f"class<{nm(pd.extra[1])}>"
    if t == "StructProperty":
        return nm(pd.extra[0])
    if t == "ArrayProperty":
        p2, e2 = ps.resolve(pd.owner, pd.extra[0])
        if e2 is not None:
            return f"array<{typestr(ps, hp3lib.read_propdef(p2, e2))}>"
        return "array<?>"
    if t == "DelegateProperty":
        return f"delegate<{nm(pd.extra[0])}>"
    return {"IntProperty": "int", "FloatProperty": "float", "BoolProperty": "bool", "NameProperty": "name",
            "StrProperty": "string", "StringProperty": "string"}.get(t, t)


def dump_code(ps, pkg, e, s, indent="    "):
    out = []
    if s.disasm_error:
        out.append(f"{indent}// DISASM ERROR: {s.disasm_error}")
        return out
    d = s.dis
    for st in s.stmts:
        txt = d.fmt(st)
        if st.tok == "Nothing" and not txt:
            txt = "nop"
        out.append(f"{indent}/*{st.mo:04X}*/ {txt};")
    return out


def dump_function(ps, pkg, e, indent=""):
    s = hp3lib.read_struct(ps, pkg, e, natives(ps))
    params, locals_ = [], []
    ret = None
    for c in hp3lib.children(ps, pkg, s.children):
        if not c.class_name.endswith("Property"):
            continue
        pd = hp3lib.read_propdef(pkg, c)
        ts = typestr(ps, pd)
        if pd.flags & 0x400:
            ret = ts
        elif pd.flags & 0x80:
            mods = ("optional " if pd.flags & 0x10 else "") + ("out " if pd.flags & 0x100 else "") + \
                   ("coerce " if pd.flags & 0x800 else "")
            params.append(f"{mods}{ts} {pd.name}")
        else:
            locals_.append(f"{ts} {pd.name}" + (f"[{pd.arraydim}]" if pd.arraydim > 1 else ""))
    fl = getattr(s, "fflags", 0)
    mods = hp3lib.flagstr(fl, hp3lib.FUNC_FLAG_NAMES).replace("defined", "").replace("public", "").split()
    kind = "event" if fl & 0x800 else ("operator" if fl & 0x1000 else "function")
    mods = [m for m in mods if m not in ("event", "operator")]
    nat = f"({s.iNative})" if getattr(s, "iNative", 0) else ""
    sup = f"  // overrides {pkg.obj_path(s.super)}" if s.super else ""
    out = [f"{indent}{' '.join(mods)} {kind}{nat} {(ret + ' ') if ret else ''}{e.name}({', '.join(params)}){sup}".replace("  ", " ").strip()]
    out[0] = indent + out[0].lstrip()
    out.append(indent + "{")
    for l in locals_:
        out.append(f"{indent}    local {l};")
    out += dump_code(ps, pkg, e, s, indent + "    ")
    out.append(indent + "}")
    return out


def dump_class(ps, pkg, e, cm, td):
    s = hp3lib.read_struct(ps, pkg, e, natives(ps))
    out = []
    sup = pkg.obj_path(s.super) if s.super else "(none)"
    out.append(f"// {pkg.name}.{e.name}  (export #{e.index + 1}, {e.size} bytes @ {pkg.name}@{e.offset:#x})")
    out.append(f"class {e.name} extends {sup}")
    out.append(f"    // flags: {hp3lib.flagstr(s.cflags, hp3lib.CLASS_FLAG_NAMES)}"
               f"; within {pkg.obj_path(s.within) if s.within else 'Object'}; config({s.config})"
               + (f"; hidecategories({','.join(s.hidecats)})" if s.hidecats else ""))
    out.append(";")
    if s.disasm_error:
        out.append(f"// CLASS SCRIPT ERROR: {s.disasm_error}")
    elif s.stmts:
        out.append("// replication condition bytecode:")
        out += dump_code(ps, pkg, e, s, "//   ")
    members = list(hp3lib.children(ps, pkg, s.children))
    out.append("")
    for c in members:
        if c.class_name in ("Const",):
            r = hp3lib.obj_header(pkg, c)
            upkg.read_prop_tags(pkg, r, c.offset + c.size)
            r.index(); r.index()
            out.append(f"const {c.name} = {r.fstring()};")
        elif c.class_name == "Enum":
            r = hp3lib.obj_header(pkg, c)
            upkg.read_prop_tags(pkg, r, c.offset + c.size)
            r.index(); r.index()
            n = r.index()
            vals = [pkg.name_at(r) for _ in range(n)]
            out.append(f"enum {c.name} {{ {', '.join(vals)} }};")
        elif c.class_name == "Struct":
            ss = hp3lib.read_struct(ps, pkg, c)
            mem = []
            for m in hp3lib.children(ps, pkg, ss.children):
                if m.class_name.endswith("Property"):
                    pd = hp3lib.read_propdef(pkg, m)
                    mem.append(f"    var {typestr(ps, pd)} {pd.name};")
            out.append(f"struct {c.name} {{")
            out += mem
            out.append("};")
    for c in members:
        if c.class_name.endswith("Property"):
            pd = hp3lib.read_propdef(pkg, c)
            mods = [m for m in hp3lib.flagstr(pd.flags, hp3lib.PROP_FLAG_NAMES).split()
                    if m in ("config", "globalconfig", "localized", "transient", "travel", "const", "native",
                             "editconst", "editinline", "net", "input", "deprecated")]
            cat = f"({pd.category})" if pd.flags & 1 and pd.category != "None" else ("()" if pd.flags & 1 else "")
            dim = f"[{pd.arraydim}]" if pd.arraydim > 1 else ""
            out.append(f"var{cat} {' '.join(mods)} {typestr(ps, pd)} {pd.name}{dim};".replace("  ", " "))
    out.append("")
    for c in members:
        if c.class_name == "Function":
            out += dump_function(ps, pkg, c)
            out.append("")
    for c in members:
        if c.class_name == "State":
            ss = hp3lib.read_struct(ps, pkg, c, natives(ps))
            sup = f" extends {pkg.obj_name(ss.super)}" if ss.super else ""
            out.append(f"state {c.name}{sup}  // stateflags {getattr(ss, 'stateflags', 0):#x}")
            out.append("{")
            for f in hp3lib.children(ps, pkg, ss.children):
                if f.class_name == "Function":
                    out += dump_function(ps, pkg, f, "    ")
            if ss.stmts:
                out.append("    // state code:")
                out += dump_code(ps, pkg, c, ss, "    ")
            out.append("}")
            out.append("")
    # defaults
    out.append("defaultproperties")
    out.append("{")
    if not s.disasm_error:
        props = cm.props(pkg, e)
        r = upkg.Reader(pkg.data, s.defaults_off)
        try:
            items = td.decode(pkg, r, e.offset + e.size, props)
            for it in items:
                out.append("    " + td.fmt_item(it))
            if r.p != e.offset + e.size:
                out.append(f"    // NOTE: defaults ended at +{r.p - e.offset} of {e.size}")
        except Exception as ex:
            out.append(f"    // DEFAULTS DECODE ERROR {ex}")
    out.append("}")
    return out


def main(argv):
    root, outdir, pkgname = argv[1], argv[2], argv[3]
    ps = hp3lib.PackageSet(root)
    pkg = ps.get(pkgname)
    cm = hp3lib.ClassModel(ps)
    td = hp3lib.TagDecoder(ps, cm)
    sel = argv[4:]
    if outdir == "-":
        for path in sel:
            e = pkg.by_path.get(path.lower())
            if e is None:
                print("not found", path)
                continue
            if e.class_name == "Class":
                print("\n".join(dump_class(ps, pkg, e, cm, td)))
            else:
                print("\n".join(dump_function(ps, pkg, e)))
        return
    os.makedirs(outdir, exist_ok=True)
    n = errs = 0
    for e in pkg.exports:
        if e.class_name != "Class":
            continue
        if sel and e.name not in sel:
            continue
        try:
            lines = dump_class(ps, pkg, e, cm, td)
        except Exception as ex:
            errs += 1
            lines = [f"// DUMP FAILED: {ex!r}"]
        with open(os.path.join(outdir, f"{e.name}.uc.txt"), "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        n += 1
    print(f"{pkgname}: {n} classes dumped to {outdir} ({errs} errors)")


if __name__ == "__main__":
    main(sys.argv)
