"""hog_testall.py <disc_dir> [extract_root name1,name2..] - decompress every entry of every HOG (parallel),
report failures; optionally extract the named HOGs (basename without .HOG) under extract_root/<relpath>/."""
import os, sys, time
from multiprocessing import Pool
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hog import Hog

def work(job):
    path, out = job
    h = Hog(path); bad = []; n = 0
    for e in h.entries:
        try: d = h.read(e)
        except Exception as ex:
            bad.append((e.name, str(ex))); continue
        n += len(d)
        if out:
            dst = os.path.join(out, *e.name.split('/'))
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            with open(dst, 'wb') as w: w.write(d)
    return path, len(h.entries), n, bad

if __name__ == '__main__':
    root = sys.argv[1]
    xroot = sys.argv[2] if len(sys.argv) > 2 else None
    names = set(sys.argv[3].upper().split(',')) if len(sys.argv) > 3 else set()
    jobs = []
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            if f.upper().endswith('.HOG'):
                p = os.path.join(dp, f); b = f[:-4].upper()
                jobs.append((p, os.path.join(xroot, os.path.relpath(dp, root), b) if b in names or 'ALL' in names else None))
    t = time.time(); tot = totb = totbad = 0
    with Pool(6) as pool:
        for path, n, b, bad in pool.imap_unordered(work, jobs):
            tot += n; totb += b; totbad += len(bad)
            print('%-40s %6d entries %11d bytes %d failures' % (os.path.relpath(path, root), n, b, len(bad)), flush=True)
            for x in bad[:5]: print('   FAIL', x)
    print('TOTAL', len(jobs), 'archives', tot, 'entries', totb, 'bytes', totbad, 'failures', '%.0fs' % (time.time() - t))
