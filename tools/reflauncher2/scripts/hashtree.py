# Hash every file below a directory (relative path + MD5), to show a read-only data folder is unchanged by a run.
# LOCAL RESEARCH TOOL. Usage: python -I tools\reflauncher2\scripts\hashtree.py <dir> <out.txt>
import hashlib, os, sys

root, out = sys.argv[1], sys.argv[2]
lines = []
for d, _, files in os.walk(root):
    for f in files:
        p = os.path.join(d, f)
        h = hashlib.md5()
        with open(p, "rb") as fh:
            for b in iter(lambda: fh.read(1 << 20), b""):
                h.update(b)
        lines.append(f"{h.hexdigest()}  {os.path.relpath(p, root).replace(os.sep, '/')}")
lines.sort(key=lambda s: s[34:].lower())
os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
open(out, "w", encoding="utf-8", newline="\n").write("\n".join(lines) + "\n")
print(f"{len(lines)} files -> {out}")
