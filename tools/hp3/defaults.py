"""Dump class default objects (tagged properties after the UClass header) for gameplay classes.

For each class: own defaults and the effective (inherited + overridden) defaults with the class that
set each value. Citation form: Package.Class.default.Property = value

Usage: python -I tools/hp3/defaults.py <HP3 root> <outdir> [Package ...]
Writes <outdir>/<Package>/<Class>.txt and <outdir>/all_defaults.tsv
(effective values; columns: package, class, property, value, defined_in)
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402
import upkg  # noqa: E402

DEFAULT_PKGS = ["KWGame", "HGame", "AmbientCreatures", "GamePlay", "Decorations"]


class DefaultsReader:
    def __init__(self, ps):
        self.ps = ps
        self.cm = hp3lib.ClassModel(ps)
        self.td = hp3lib.TagDecoder(ps, self.cm)
        self.cache = {}

    def own(self, pkg, e):
        key = (pkg.name, e.index)
        if key in self.cache:
            return self.cache[key]
        s = hp3lib.read_struct(self.ps, pkg, e)
        props = self.cm.props(pkg, e)
        r = upkg.Reader(pkg.data, s.defaults_off)
        items = self.td.decode(pkg, r, e.offset + e.size, props)
        res = (s, items, r.p == e.offset + e.size)
        self.cache[key] = res
        return res

    def effective(self, pkg, e):
        """ordered dict key=(prop, index) -> (value, definingclass)"""
        chain = []
        p, c = pkg, e
        guard = 0
        while c is not None and guard < 40:
            chain.append((p, c))
            s = hp3lib.read_struct(self.ps, p, c)
            if not s.super:
                break
            p, c = self.ps.resolve(p, s.super)
            guard += 1
        eff = {}
        for p, c in reversed(chain):
            _s, items, _ok = self.own(p, c)
            # array-valued props replace the whole array in the subclass
            seen_arrays = set()
            for name, aidx, val, typ, sname in items:
                eff[(name, aidx)] = (val, f"{p.name}.{c.name}")
        return eff, chain


def main(argv):
    root, outdir = argv[1], argv[2]
    pkgs = argv[3:] or DEFAULT_PKGS
    ps = hp3lib.PackageSet(root)
    dr = DefaultsReader(ps)
    tsv = open(os.path.join(outdir, "all_defaults.tsv"), "w", encoding="utf-8") if os.makedirs(outdir, exist_ok=True) is None else None
    tsv.write("package\tclass\tproperty\tvalue\tdefined_in\n")
    total = bad = 0
    for pn in pkgs:
        pkg = ps.get(pn)
        od = os.path.join(outdir, pn)
        os.makedirs(od, exist_ok=True)
        for e in pkg.exports:
            if e.class_name != "Class":
                continue
            total += 1
            try:
                s, items, ok = dr.own(pkg, e)
                eff, chain = dr.effective(pkg, e)
            except Exception as ex:
                bad += 1
                open(os.path.join(od, e.name + ".txt"), "w").write(f"ERROR {ex!r}\n")
                continue
            if not ok:
                bad += 1
            lines = [f"// {pn}.{e.name} defaults  chain: " + " <- ".join(f"{p.name}.{c.name}" for p, c in chain),
                     f"// own defaults ({len(items)} tags){'' if ok else '  !! did not end at export end'}"]
            for it in items:
                lines.append("    " + dr.td.fmt_item(it))
            lines.append("")
            lines.append(f"// effective defaults ({len(eff)} values, inherited marked with <-)")
            for (name, aidx), (val, src) in sorted(eff.items(), key=lambda kv: kv[0][0].lower()):
                nm = f"{name}[{aidx}]" if aidx else name
                mark = "" if src == f"{pn}.{e.name}" else f"   <- {src}"
                lines.append(f"    {nm}={val}{mark}")
                tsv.write(f"{pn}\t{e.name}\t{nm}\t{val}\t{src}\n")
            open(os.path.join(od, e.name + ".txt"), "w", encoding="utf-8").write("\n".join(lines) + "\n")
    tsv.close()
    print(f"{total} classes, {bad} with problems")


if __name__ == "__main__":
    main(sys.argv)
