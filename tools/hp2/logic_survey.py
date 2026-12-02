"""Survey of HP2 game logic from bytecode: native usage, single-player assumptions, frame-rate,
screen-layout and save/config hooks. Built on uscript.py.

python -I tools/hp2/logic_survey.py <system_dir> <outdir>
Writes natives_all.csv, native_usage.csv, iterators.csv, survey.txt
"""
from __future__ import annotations

import collections
import csv
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
import uscript  # noqa: E402
import pefile  # noqa: E402

GAME_PKGS = ["hgame", "HPParticle", "UWindow"]


def all_fields(world, pkgname, kinds=("Function", "State", "Class")):
    p = world.pkg(pkgname)
    for e in p.exports:
        if e.class_name in kinds:
            yield world.field(p, e)


def main(argv):
    sysdir, outdir = argv[1], argv[2]
    os.makedirs(outdir, exist_ok=True)
    w = uscript.World([sysdir])

    # 1. every native function (numbered or name-bound) declared in script packages
    natives = []
    for pk in ["Core", "Engine", "Fire", "UWindow", "hgame", "HPParticle"]:
        for f in all_fields(w, pk, ("Function",)):
            if f.func_flags & 0x400:
                natives.append(f)
    exports = {}
    for dll in ["Core.dll", "Engine.dll", "Fire.dll", "Window.dll", "Render.dll"]:
        pe = pefile.PE(os.path.join(sysdir, dll))
        for s in pe.DIRECTORY_ENTRY_EXPORT.symbols:
            if s.name and s.name.startswith(b"?exec"):
                n = s.name.decode()
                fn, cls = n[5:].split("@")[0], n.split("@")[1]
                exports[(cls[1:], fn.lower())] = (dll, s.address)
    with open(os.path.join(outdir, "natives_all.csv"), "w", newline="") as fh:
        wr = csv.writer(fh)
        wr.writerow(["function", "iNative", "flags", "impl_dll", "impl_rva"])
        missing = 0
        for f in natives:
            parts = f.path.split(".")
            cls = parts[1]
            key = (cls, f.name.lower())
            impl = exports.get(key)
            if impl is None:
                missing += 1
            wr.writerow([f.path, f.native, " ".join(uscript.flag_names(f.func_flags, uscript.FUNC_FLAGS)),
                         impl[0] if impl else "", f"{impl[1]:#x}" if impl else ""])

    # 2. native usage by game scripts
    nat_by_idx = w.natives()
    nat_by_path = {f.path: f for f in natives}
    usage = collections.Counter()
    iter_classes = collections.Counter()
    iter_sites = []
    harry_refs = collections.Counter()
    strings = collections.Counter()
    survey = collections.Counter()
    for pk in GAME_PKGS:
        p = w.pkg(pk)
        for f in all_fields(w, pk):
            for t in uscript.walk(f.tokens or []):
                op = t.op
                if isinstance(op, tuple):
                    nf = nat_by_idx.get(op[1])
                    usage[nf.path if nf else f"native{op[1]}"] += 1
                elif op in (0x1B, 0x1C, 0x39):
                    if op == 0x1C:
                        tf = w.field_ref(p, t.args[0][1])
                        if tf is not None and tf.path in nat_by_path:
                            usage[tf.path] += 1
                    else:
                        nm = t.args[0][1]
                        for nf in natives:
                            if nf.name == nm and nf.native == 0:
                                usage[nf.path] += 1
                                break
                if op == 0x2F:  # Iterator
                    call = t.args[0]
                    nm = None
                    if isinstance(call.op, tuple):
                        nf = nat_by_idx.get(call.op[1])
                        nm = nf.name if nf else str(call.op)
                    cls = None
                    for a in call.args[1:2]:
                        if isinstance(a, uscript.Tok) and a.op == 0x20:
                            cls = p.obj_name(a.args[0][1])
                    iter_classes[(nm, cls)] += 1
                    iter_sites.append((f.path, nm, cls))
                if op == 0x20:
                    o = p.obj_name(t.args[0][1])
                    if o.lower() in ("harry", "broomharry", "flyingcarharry"):
                        harry_refs[f.path.split(".")[1]] += 1
                if op in (0x01, 0x00):
                    nm = p.obj_name(t.args[0][1])
                    if nm in ("PlayerHarry", "DeltaTime", "TimeSeconds", "ClipX", "ClipY", "SizeX", "SizeY",
                              "OrgX", "OrgY", "TimeDilation", "Player", "PlayerOwner"):
                        survey[f"var {nm}"] += 1
                if op == 0x1F:
                    s = t.args[0]
                    strings[s] += 1
                if op in (0x1D, 0x1E) and t.args[0] in (640, 480, 640.0, 480.0, 800, 600):
                    survey[f"const {t.args[0]}"] += 1
    with open(os.path.join(outdir, "native_usage.csv"), "w", newline="") as fh:
        wr = csv.writer(fh)
        wr.writerow(["native", "calls_from_" + "+".join(GAME_PKGS)])
        for k, v in usage.most_common():
            wr.writerow([k, v])
    with open(os.path.join(outdir, "iterators.csv"), "w", newline="") as fh:
        wr = csv.writer(fh)
        wr.writerow(["function", "iterator", "class"])
        wr.writerows(iter_sites)
    with open(os.path.join(outdir, "survey.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"native functions declared: {len(natives)} (without an exec* export in Core/Engine/Fire/"
                 f"Window/Render: {missing})\n")
        fh.write(f"distinct natives used by {GAME_PKGS}: {len(usage)}\n\n")
        fh.write("iterators (iterator, class arg): count\n")
        for (nm, cls), v in iter_classes.most_common():
            fh.write(f"  {nm} {cls}: {v}\n")
        fh.write("\nclasses referencing class'harry'/BroomHarry/FlyingCarHarry literals (count):\n")
        for k, v in harry_refs.most_common():
            fh.write(f"  {k}: {v}\n")
        fh.write("\nvariable / constant usage counts:\n")
        for k, v in sorted(survey.items()):
            fh.write(f"  {k}: {v}\n")
        fh.write("\nConsoleCommand-like / notable string constants (top 80):\n")
        for s, v in strings.most_common(80):
            fh.write(f"  {v:5d} {s!r}\n")
    print(f"{len(natives)} natives ({missing} without exec export), {len(usage)} used; "
          f"{sum(iter_classes.values())} iterator sites")


if __name__ == "__main__":
    main(sys.argv)
