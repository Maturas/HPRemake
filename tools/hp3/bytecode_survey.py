"""Walk the bytecode of every Function/State/Class in every script package and report
parse success, token histogram, unknown tokens, and native function usage.

Usage: python -I tools/hp3/bytecode_survey.py <repo>/HP3 <repo>/work/hp3/bytecode
Writes: survey.txt, natives.tsv (iNative table), native_decls.tsv (functions flagged native, by package)
"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import os
import sys
import collections

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402

SCRIPT_PKGS = ["Core", "Engine", "Editor", "Fire", "GamePlay", "GUI", "UWindow", "UDebugMenu", "AmbientCreatures",
               "Decorations", "KWGame", "HGame"]


def main(root, outdir):
    os.makedirs(outdir, exist_ok=True)
    ps = hp3lib.PackageSet(root)
    natives, decls = hp3lib.build_native_table(ps)
    with open(os.path.join(outdir, "natives.tsv"), "w", encoding="utf-8") as f:
        f.write("iNative\tfunction\tfriendly\tprecedence\tflags\n")
        for k in sorted(natives):
            n, fr, pr, fl = natives[k]
            f.write(f"{k}\t{n}\t{fr}\t{pr}\t{hp3lib.flagstr(fl, hp3lib.FUNC_FLAG_NAMES)}\n")
    with open(os.path.join(outdir, "native_decls.tsv"), "w", encoding="utf-8") as f:
        f.write("package\tfunction\tiNative\tflags\n")
        for pn, path, inat, fl in decls:
            f.write(f"{pn}\t{path}\t{inat}\t{hp3lib.flagstr(fl, hp3lib.FUNC_FLAG_NAMES)}\n")
    lines = []
    tot_tok = collections.Counter()
    nat_use = collections.Counter()
    for pn in SCRIPT_PKGS:
        p = ps.get(pn)
        ok = fail = 0
        mem = disk = 0
        fails = []
        for e in p.exports:
            if e.class_name not in ("Function", "State", "Class"):
                continue
            s = hp3lib.read_struct(ps, p, e, natives)
            if s.disasm_error:
                fail += 1
                fails.append(f"    {e.path}: {s.disasm_error}")
                continue
            # the parse must end exactly at the export end for functions/states
            if e.class_name in ("Function", "State") and s.end != e.offset + e.size:
                fail += 1
                fails.append(f"    {e.path}: end mismatch {s.end - e.offset} vs {e.size}")
                continue
            ok += 1
            mem += s.script_size
            disk += s.script_disk_size
            for k, v in s.dis.stats.items():
                tot_tok[k] += v

            def walk(n):
                if isinstance(n, hp3lib.Node):
                    if n.tok == "Native":
                        nat_use[n.args[0]] += 1
                    for a in n.args:
                        walk(a)
                elif isinstance(n, list):
                    for a in n:
                        walk(a)
            for st in s.stmts:
                walk(st)
        lines.append(f"{pn:18s} structs ok={ok} fail={fail} script mem={mem} disk={disk}")
        lines += fails[:20]
    lines.append("")
    lines.append("token histogram (all packages):")
    for k, v in sorted(tot_tok.items()):
        nm = hp3lib.TOK.get(k, "native" if k >= 0x60 else "?")
        lines.append(f"  {k:#04x} {nm:20s} {v}")
    lines.append("")
    lines.append(f"distinct native indices used: {len(nat_use)}; unresolved: "
                 f"{sorted(k for k in nat_use if k not in natives)}")
    open(os.path.join(outdir, "survey.txt"), "w", encoding="utf-8").write("\n".join(lines) + "\n")
    print("\n".join(lines[:40]))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
