"""Folder/extension breakdown of the BIG listings produced by big.py list."""
import sys, collections, os
for fn in sys.argv[1:]:
    c = collections.Counter(); s = collections.Counter()
    for l in open(fn).read().split("\n")[1:]:
        if not l: continue
        n, o, z, m = l.split("\t"); d = n.replace("\\", "/")
        k = (os.path.dirname(d), os.path.splitext(d)[1]); c[k] += 1; s[k] += int(z)
    print("==", fn)
    for k in sorted(c): print("  %-40s %-6s %5d %12d" % (k[0], k[1], c[k], s[k]))
