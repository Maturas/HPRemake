"""hpb_gaps.py <file.hpb> - list length-prefixed names not covered by validated script records (decoder debugging)"""
import sys, re, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hpb
d = open(sys.argv[1], 'rb').read(); ss = hpb.scripts(d)
cov = set()
for s in ss: cov.update(range(s['off'], s['end']))
print(len(d), 'bytes', len(ss), 'scripts, covered', len(cov))
n = 0
for m in re.finditer(rb'[\x02-\x60]\x00\x00\x00([A-Za-z_][\x20-\x7e]{1,90})\x00', d):
    if m.start() not in cov and d[m.start()] == len(m.group(1)) + 1:
        n += 1
        if n <= int(sys.argv[2] if len(sys.argv) > 2 else 15): print('uncovered name 0x%x %s' % (m.start(), m.group(1)[:60].decode()))
print('uncovered names', n)
