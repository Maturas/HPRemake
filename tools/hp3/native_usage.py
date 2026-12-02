"""Which native functions (Core/Engine/KWGame/GUI) are called from the game script packages (HGame, KWGame)?
Indexed natives come from native tokens; non-indexed natives from Final/Virtual/Global calls that resolve to a
function flagged FUNC_Native. Output: <out.tsv> (function, iNative, calls) .

Usage: python -I tools/hp3/native_usage.py <HP3 root> <out.tsv> [Packages...]
"""
import os
import sys
import collections

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402


def main(argv):
    root, out = argv[1], argv[2]
    pkgs = argv[3:] or ["HGame", "KWGame"]
    ps = hp3lib.PackageSet(root)
    nat, decls = hp3lib.build_native_table(ps)
    native_by_name = collections.defaultdict(set)
    for pn, path, inat, fl in decls:
        native_by_name[path.split(".")[-1].lower()].add(f"{pn}.{path}")
    use = collections.Counter()
    for pn in pkgs:
        p = ps.get(pn)
        for e in p.exports:
            if e.class_name not in ("Function", "State"):
                continue
            s = hp3lib.read_struct(ps, p, e, nat)

            def walk(n):
                if isinstance(n, hp3lib.Node):
                    if n.tok == "Native":
                        info = nat.get(n.args[0])
                        use[(info[0] if info else f"native{n.args[0]}", n.args[0])] += 1
                    elif n.tok == "FinalFunction":
                        p2, e2 = ps.resolve(p, n.args[0])
                        if e2 is not None:
                            s2 = hp3lib.read_struct(ps, p2, e2)
                            if getattr(s2, "fflags", 0) & hp3lib.FUNC_Native:
                                use[(f"{p2.name}.{e2.path}", s2.iNative)] += 1
                    elif n.tok in ("VirtualFunction", "GlobalFunction"):
                        for q in native_by_name.get(n.args[0].lower(), ()):
                            use[(q + " (virtual, by name)", 0)] += 1
                    for a in n.args:
                        walk(a)
                elif isinstance(n, list):
                    for a in n:
                        walk(a)
            for st in s.stmts:
                walk(st)
    with open(out, "w", encoding="utf-8") as f:
        f.write("function\tiNative\tcalls\n")
        for (fn, idx), c in sorted(use.items(), key=lambda kv: -kv[1]):
            f.write(f"{fn}\t{idx}\t{c}\n")
    print(len(use), "distinct native functions used")


if __name__ == "__main__":
    main(sys.argv)
