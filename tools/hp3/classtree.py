"""Class tree of the script packages (cross-package), with function/state counts and flags.

Usage: python -I tools/hp3/classtree.py <HP3 root> <out.txt> [Packages...]
Writes a tree rooted at Core.Object restricted to classes from the given packages (and their ancestors),
plus a TSV next to it (<out>.tsv): package, class, super, functions, states, flags, placeable.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402

DEFAULT = ["Core", "Engine", "GamePlay", "KWGame", "HGame", "AmbientCreatures", "Decorations", "GUI"]


def main(argv):
    root, out = argv[1], argv[2]
    pkgs = argv[3:] or DEFAULT
    ps = hp3lib.PackageSet(root)
    info = {}
    kids = {}
    for pn in pkgs:
        p = ps.get(pn)
        for e in p.exports:
            if e.class_name != "Class":
                continue
            s = hp3lib.read_struct(ps, p, e)
            sup = p.obj_name(s.super) if s.super else None
            nf = ns = 0
            nstatefn = 0
            for c in hp3lib.children(ps, p, s.children):
                if c.class_name == "Function":
                    nf += 1
                elif c.class_name == "State":
                    ns += 1
                    ss = hp3lib.read_struct(ps, p, c)
                    nstatefn += sum(1 for x in hp3lib.children(ps, p, ss.children) if x.class_name == "Function")
            info[e.name.lower()] = (p.name, e.name, sup, nf, ns, nstatefn, s.cflags)
            kids.setdefault((sup or "").lower(), []).append(e.name.lower())
    lines = []

    def rec(k, depth):
        for c in sorted(kids.get(k, []), key=str.lower):
            pn, nm, sup, nf, ns, nsf, fl = info[c]
            tag = []
            if fl & 0x200:
                tag.append("placeable")
            if fl & 0x1:
                tag.append("abstract")
            lines.append(f"{'  ' * depth}{nm} [{pn}] fn={nf} states={ns}(+{nsf} fn) {' '.join(tag)}")
            rec(c, depth + 1)
    # roots = classes whose super is not in info
    roots = sorted({(i[2] or "").lower() for i in info.values() if (i[2] or "").lower() not in info})
    for r in roots:
        lines.append(f"{r or '(no super)'}  <external>")
        rec(r, 1)
    open(out, "w", encoding="utf-8").write("\n".join(lines) + "\n")
    with open(os.path.splitext(out)[0] + ".tsv", "w", encoding="utf-8") as f:
        f.write("package\tclass\tsuper\tfunctions\tstates\tstate_functions\tclassflags\n")
        for v in sorted(info.values()):
            f.write("\t".join(str(x) for x in v[:6]) + f"\t{hp3lib.flagstr(v[6], hp3lib.CLASS_FLAG_NAMES)}\n")
    print(f"{len(info)} classes")


if __name__ == "__main__":
    main(sys.argv)
