"""Unpack every asset of every .pkg.
  PLFS (virtual file system entries, heavily duplicated between packages) -> <out>/plfs/<prefix>/<path>, de-duplicated by
        name; a name whose content differs between packages gets extra copies name~N and is counted.
  other types -> <out>/assets/<TYPE>/<pkg path>/<index>_<name>
Usage: python -I unpack_all.py <extracted PACKAGES root> <out>
"""
import sys, os, hashlib, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pkg

def clean(n):
    n = n.replace("\\", "/").replace(":", "_").replace("<", "").replace(">", "/").replace("?", "_").replace("*", "_").replace('"', "_").replace("|", "_")
    while "//" in n: n = n.replace("//", "/")
    return n.strip("/ ") or "_noname"

def main():
    root, out = sys.argv[1], sys.argv[2]
    seen = {}; variants = collections.Counter(); n = collections.Counter()
    log = open(os.path.join(out, "plfs_variants.tsv"), "w") if os.path.isdir(out) or not os.makedirs(out) else None
    for rel, p in pkg.walk(root):
        d = open(p, "rb").read()
        for i, a in enumerate(pkg.assets(d)):
            b = pkg.body(d, a)
            if a.type == "PLFS":
                key = clean(a.name.lower()); h = hashlib.md5(b).digest()
                if key in seen:
                    if h in seen[key]: n["plfs_dup"] += 1; continue
                    seen[key].append(h); variants[key] += 1
                    q = os.path.join(out, "plfs", key + "~%d" % (len(seen[key]) - 1))
                    log.write("%s\t%s\t%d\n" % (key, rel, len(b)))
                else:
                    seen[key] = [h]; q = os.path.join(out, "plfs", key)
                n["plfs_written"] += 1
            else:
                q = os.path.join(out, "assets", a.type.strip(), rel, "%05d_%s" % (i, clean(a.name)[-80:].replace("/", "_")))
                n[a.type] += 1
            os.makedirs(os.path.dirname(q), exist_ok=True)
            open(q, "wb").write(b)
    print(dict(n)); print("plfs names with >1 content:", len(variants), "extra copies:", sum(variants.values()))

if __name__ == "__main__":
    main()
