"""hpb_fail.py <dir> - for every length-prefixed name followed by a plausible code block that does not validate,
report where decoding fails (opcode + following words). Histogram of failing opcodes."""
import sys, re, os, struct
from collections import Counter
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hpb
H = Counter(); ex = {}
for r, _, fs in os.walk(sys.argv[1]):
    for f in sorted(fs):
        if not f.endswith('.hpb'): continue
        d = open(os.path.join(r, f), 'rb').read(); ss = hpb.scripts(d); cov = set()
        for s in ss: cov.update(range(s['off'], s['end']))
        for m in re.finditer(rb'[\x02-\x60]\x00\x00\x00([A-Za-z_][\x21-\x7e]{1,90})\x00', d):
            p = m.start()
            if p in cov or d[p] != len(m.group(1)) + 1: continue
            q = m.end(); nw, = struct.unpack_from('<I', d, q); q += 4
            if not 0 < nw < 50000 or q + 2 * nw > len(d): continue
            code = struct.unpack_from('<%dH' % nw, d, q); i = 0; why = None
            while i < nw:
                op = code[i]
                if op not in hpb.OPS: why = ('unknown', op); break
                i += 1 + hpb.OPS[op][1]
            if why is None: why = ('overrun' if i > nw else 'pool', code[-1] if i > nw else -1)
            H[why] += 1
            if why not in ex: ex[why] = (f, hex(p), m.group(1)[:40], i, code[max(0, i - 8):i + 6])
for k, v in H.most_common(25): print(k, v, ex[k])
