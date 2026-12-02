"""Dump embedded UnrealScript source (ScriptText TextBuffers) of every HP1 package that holds classes,
and build a class index / tree.

Usage: python -I tools/hp1/srcdump.py [HP1_ROOT] [OUT_DIR]
Writes OUT_DIR/src/<Package>/<Class>.uc, OUT_DIR/classes.csv, OUT_DIR/class_tree.txt,
OUT_DIR/native_functions.csv, OUT_DIR/srcdump_summary.txt
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import collections
import csv
import glob
import os
import re
import sys

sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
import upkg  # noqa: E402

ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")

STOCK_PACKAGES = {"Core", "Engine", "Editor", "Fire", "IpDrv", "IpServer", "UWeb", "UWindow", "UBrowser",
                  "UnrealShare"}

RE_CLASSDECL = re.compile(r"^\s*class\s+(\w+)\s+(?:extends|expands)\s+([\w.]+)([^;]*);", re.I | re.M)
RE_NATIVEFN = re.compile(
    r"^[ \t]*((?:(?:static|final|simulated|singular|private|protected|latent|iterator|exec|native(?:\(\d+\))?|"
    r"event|function|operator\(\d+\)|preoperator|postoperator|intrinsic(?:\(\d+\))?)\s+)+)([\w<>]+\s+)?(\w+)\s*\(",
    re.M)


def strip_comments(s: str) -> str:
    s = re.sub(r"/\*.*?\*/", lambda m: " " * len(m.group(0)), s, flags=re.S)
    s = re.sub(r"//[^\n]*", "", s)
    return s


def main():
    files = sorted(glob.glob(os.path.join(ROOT, "System", "*.u")) + glob.glob(os.path.join(ROOT, "Maps", "*.unr"))
                   + glob.glob(os.path.join(ROOT, "Textures", "*.utx")))
    rows = []
    natives = []
    summary = []
    tot_text = tot_cls = 0
    no_text_all = []
    for path in files:
        pkg = upkg.load(path)
        pname = os.path.splitext(os.path.basename(path))[0]
        classes = [e for e in pkg.exports if e.class_name == "Class"]
        if not classes:
            continue
        outdir = os.path.join(OUT, "src", pname if not path.lower().endswith(".utx") else pname + "_utx")
        os.makedirs(outdir, exist_ok=True)
        texts = {}
        fails = 0
        for e in pkg.exports:
            if e.class_name != "TextBuffer" or e.size <= 0:
                continue
            try:
                t = upkg.read_textbuffer(pkg, e)
            except Exception as ex:
                fails += 1
                print("FAIL", path, e.path, ex)
                continue
            owner = pkg.obj_name(e.package)
            texts[owner] = t
            fn = os.path.join(outdir, f"{owner}.uc" if e.name == "ScriptText" else f"{owner}.{e.name}.txt")
            with open(fn, "w", encoding="utf-8", newline="\n") as f:
                f.write(t.replace("\r\n", "\n"))
        # children per class
        funcs = collections.defaultdict(list)
        states = collections.defaultdict(list)
        for e in pkg.exports:
            if e.class_name in ("Function", "State") and e.package:
                # outer chain: Class or Class.State
                outer = pkg.exports[e.package - 1]
                cls = outer if outer.class_name == "Class" else (
                    pkg.exports[outer.package - 1] if outer.package > 0 else outer)
                (funcs if e.class_name == "Function" else states)[cls.name].append(
                    e.name if outer.class_name == "Class" else f"{outer.name}.{e.name}")
        no_text = []
        for c in classes:
            sup = pkg.obj_name(c.super_ref) if c.super_ref else ""
            t = texts.get(c.name)
            decl_mods = ""
            if t:
                m = RE_CLASSDECL.search(strip_comments(t))
                if m:
                    decl_mods = " ".join(m.group(3).split())
                # native functions from source
                st = strip_comments(t)
                for m in RE_NATIVEFN.finditer(st):
                    mods = m.group(1)
                    if re.search(r"\b(native|intrinsic)\b", mods, re.I):
                        idx = re.search(r"(?:native|intrinsic)\((\d+)\)", mods, re.I)
                        natives.append([pname, c.name, m.group(3), idx.group(1) if idx else "",
                                        " ".join(mods.split()), pname not in STOCK_PACKAGES])
            else:
                no_text.append(c.name)
            nlines = t.count("\n") + 1 if t else 0
            rows.append([pname, c.name, sup, decl_mods, len(states[c.name]), len(funcs[c.name]), nlines,
                         bool(t), " ".join(sorted(s for s in states[c.name] if "." not in s))])
        tot_text += len(texts)
        tot_cls += len(classes)
        no_text_all += [(pname, n) for n in no_text]
        summary.append(f"{os.path.relpath(path, ROOT):28s} classes={len(classes):4d} texts={len(texts):4d} "
                       f"fails={fails} no_text={len(no_text)} {' '.join(no_text)}")
    with open(os.path.join(OUT, "classes.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["package", "class", "super", "class_modifiers", "n_states", "n_functions", "src_lines",
                    "has_text", "states"])
        w.writerows(rows)
    with open(os.path.join(OUT, "native_functions.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["package", "class", "function", "native_index", "modifiers", "game_specific_package"])
        w.writerows(natives)

    # class tree (across packages; the HP1 runtime class set is the union of System\*.u)
    by_name = {}
    children = collections.defaultdict(list)
    for r in rows:
        if r[0].endswith("_utx"):
            continue
        by_name.setdefault(r[1], r)
    for name, r in by_name.items():
        children[r[2]].append(name)
    roots = sorted(n for n, r in by_name.items() if r[2] not in by_name)
    lines = []

    def walk(n, depth):
        r = by_name[n]
        tag = "" if r[0] in STOCK_PACKAGES else "  *"
        lines.append(f"{'  ' * depth}{n} [{r[0]}] st={r[4]} fn={r[5]}{tag}")
        for ch in sorted(children.get(n, []), key=str.lower):
            walk(ch, depth + 1)

    for rt in roots:
        lines.append(f"(super {by_name[rt][2] or '-'})")
        walk(rt, 1)
    with open(os.path.join(OUT, "class_tree.txt"), "w", encoding="utf-8") as fh:
        fh.write("Class tree of all HP1 System\\*.u packages. '*' = class in a non-Epic (KnowWonder) package.\n")
        fh.write("\n".join(lines) + "\n")
    with open(os.path.join(OUT, "srcdump_summary.txt"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(summary) + "\n")
        fh.write(f"\nTOTAL classes={tot_cls} script texts={tot_text} classes without text={len(no_text_all)}\n")
        fh.write(f"native function declarations: {len(natives)} "
                 f"(in game packages: {sum(1 for n in natives if n[5])})\n")
    print("\n".join(summary))
    print(f"TOTAL classes={tot_cls} texts={tot_text} no_text={len(no_text_all)} natives={len(natives)}")


if __name__ == "__main__":
    main()
