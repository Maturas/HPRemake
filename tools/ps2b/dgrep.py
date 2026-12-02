"""Search the per-function decompile folder. Usage:
  python -I dgrep.py <decompdir> count <regex> [top]     files ranked by number of matching lines
  python -I dgrep.py <decompdir> lines <regex> [max]     matching lines (file: line)
  python -I dgrep.py <decompdir> cover                   function count / byte coverage from index.tsv
"""
import sys, os, re

def main():
    d, cmd = sys.argv[1], sys.argv[2]
    if cmd == "cover":
        n = 0; tot = 0
        for l in open(os.path.join(d, "index.tsv")).read().split("\n")[1:]:
            if l: n += 1; tot += int(l.split("\t")[3])
        print("functions", n, "bytes in function bodies", tot); return
    rx = re.compile(sys.argv[3]); lim = int(sys.argv[4]) if len(sys.argv) > 4 else 30
    res = []
    for f in sorted(os.listdir(d)):
        if not f.endswith(".c"): continue
        try: txt = open(os.path.join(d, f), encoding="utf8", errors="replace").read()
        except OSError: continue
        if cmd == "count":
            c = sum(1 for l in txt.split("\n") if rx.search(l))
            if c: res.append((c, f))
        else:
            for i, l in enumerate(txt.split("\n")):
                if rx.search(l):
                    print("%s:%d: %s" % (f, i + 1, l.strip()[:200])); lim -= 1
                    if lim <= 0: return
    if cmd == "count":
        for c, f in sorted(res, reverse=True)[:lim]: print(c, f)

main()
