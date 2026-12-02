"""Raw token-tree listing of UnrealScript bytecode for chosen functions/states (proof-level view):
each token with its memory offset (jump-target space), disk offset in the package file, and operands.

Usage: python -I tools/hp3/tokens.py <HP3 root> <Package> <Class.Function> [...]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402


def dump(node, d, depth, out):
    if isinstance(node, hp3lib.Node):
        simple = [a for a in node.args if not isinstance(a, (hp3lib.Node, list))]
        label = node.tok
        if node.tok == "Native":
            info = d.natives.get(node.args[0])
            label = f"Native[{node.args[0]}]({info[0] if info else '?'})"
            simple = []
        elif node.tok in ("LocalVariable", "InstanceVariable", "DefaultVariable", "NativeParm", "ObjectConst",
                          "FinalFunction", "StructMember", "DynamicCast", "MetaCast"):
            simple = [f"{d.pkg.obj_path(a)}" if i == 0 else a for i, a in enumerate(simple)]
        out.append(f"{'  ' * depth}mem {node.mo:04X} file {d.pkg.name}@{node.do:#x}  {label} {simple if simple else ''}")
        for a in node.args:
            if isinstance(a, hp3lib.Node):
                dump(a, d, depth + 1, out)
            elif isinstance(a, list):
                for x in a:
                    dump(x, d, depth + 1, out)


def main(argv):
    root, pn = argv[1], argv[2]
    ps = hp3lib.PackageSet(root)
    nat = hp3lib.build_native_table(ps)[0]
    pkg = ps.get(pn)
    for path in argv[3:]:
        e = pkg.by_path.get(path.lower())
        if e is None:
            print("not found", path)
            continue
        s = hp3lib.read_struct(ps, pkg, e, nat)
        print(f"== {pn}.{path}  export #{e.index + 1} @ {pn}@{e.offset:#x} size {e.size}; "
              f"ScriptSize(mem)={s.script_size} disk={getattr(s, 'script_disk_size', '?')} "
              f"iNative={getattr(s, 'iNative', '-')} flags={hp3lib.flagstr(getattr(s, 'fflags', 0), hp3lib.FUNC_FLAG_NAMES)}")
        out = []
        for st in s.stmts:
            dump(st, s.dis, 0, out)
        print("\n".join(out))
        print()


if __name__ == "__main__":
    main(sys.argv)
