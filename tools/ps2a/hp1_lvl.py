"""hp1_lvl.py - census of the HP1 PS2 .lvl text files (object templates + level scripts) in every HOG.

.lvl grammar (text, CRLF): `level { name({x}) acount(n) pcount(n) scount(n) tcount(n) bcount(n) ocount(n)
  attribute({Name}, Const|Amend, number|string|vector|range, values...)  script { scriptname({X}) acount lcount
  SubGroupName({}) line({...})... }  trigger {...}  bound {...}  path {...}  object { objectname({}) Levelname({}) ... } }`
Script lines: `Fn(arg, ...)`, `if a == b then` / `else` / `endif`, `x = expr`, `//` comments. Compiled at load by
SLES_520.55!0x25f658 into (u16 fn index, u16 argc, string args); run by 0x289988.
CLI: hp1_lvl.py <disc-root> <scriptfns.txt> <out.txt>
"""
import hashlib, os, re, sys
from collections import Counter, defaultdict
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hog import Hog

LINE = re.compile(r'^\s*line\(\{(.*)\}\)\s*$')
CALL = re.compile(r'^\s*([A-Za-z_][A-Za-z0-9_]*)\s*\(')


def main(a):
    root, fns, out = a
    declared = {m.lower() for m in re.findall(r'(?im)^\s*name\(\s*([^)\s]+)\s*\)', open(fns, encoding='latin1').read())}
    seen = set(); uses = Counter(); kw = Counter(); otype = defaultdict(set); tot = Counter(); trig = Counter()
    per_hog = {}
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            if not f.upper().endswith('.HOG'): continue
            rel = os.path.relpath(os.path.join(dp, f), root).replace('\\', '/'); h = Hog(os.path.join(dp, f))
            n = 0
            for e in h.entries:
                if not e.name.lower().endswith('.lvl'): continue
                d = h.read(e); k = hashlib.sha1(d).digest(); n += 1
                if k in seen: continue
                seen.add(k); t = d.decode('latin1')
                tot['files'] += 1; tot['bytes'] += len(d)
                tot['scripts'] += len(re.findall(r'(?im)^\s*script\s*$', t))
                tot['objects'] += len(re.findall(r'(?im)^\s*object\s*$', t))
                tot['triggers'] += len(re.findall(r'(?im)^\s*trigger\s*$', t))
                tot['bounds'] += len(re.findall(r'(?im)^\s*bound\s*$', t))
                tot['paths'] += len(re.findall(r'(?im)^\s*path\s*$', t))
                for tn in re.findall(r'(?im)triggername\(\{([^}]*)\}', t): trig[tn.lower()] += 1
                m = re.search(r'(?i)attribute\(\{ObjectType\},\s*\w+,\s*number,\s*([-0-9.]+)', t)
                if m: otype[int(float(m.group(1)))].add(os.path.basename(e.name)[:-4].lower())
                for ln in t.splitlines():
                    mm = LINE.match(ln)
                    if not mm: continue
                    s = mm.group(1).strip()
                    if not s or s.startswith('//'): continue
                    tot['code lines'] += 1
                    w = s.split()[0].lower()
                    if w in ('if', 'else', 'endif'): kw[w] += 1; continue
                    c = CALL.match(s)
                    if c: uses[c.group(1).lower()] += 1
                    elif '=' in s: kw['assignment'] += 1
                    else: kw['other'] += 1
            per_hog[rel] = n
    with open(out, 'w') as w:
        w.write('unique .lvl files %(files)d (%(bytes)d bytes); scripts %(scripts)d, code lines %(code lines)d, '
                'objects %(objects)d, triggers %(triggers)d, bounds %(bounds)d, paths %(paths)d\n' % tot)
        w.write('keywords: %s\n' % dict(kw))
        w.write('declared functions (scriptfns.txt) %d; used %d; used-but-undeclared %s\n' % (
            len(declared), len(uses), sorted(set(uses) - declared)))
        w.write('declared-but-unused: %d\n' % len(declared - set(uses)))
        w.write('\ntop calls:\n' + ''.join('  %6d %s\n' % (v, k) for k, v in uses.most_common(80)))
        w.write('\ntrigger types used in .lvl:\n' + ''.join('  %6d %s\n' % (v, k) for k, v in trig.most_common()))
        w.write('\nObjectType -> templates (%d types):\n' % len(otype))
        for k in sorted(otype): w.write('  %3d %s\n' % (k, ', '.join(sorted(otype[k])[:12]) + (' ...(%d)' % len(otype[k]) if len(otype[k]) > 12 else '')))
        w.write('\n.lvl entries per HOG:\n' + ''.join('  %5d %s\n' % (v, k) for k, v in per_hog.items()))
    print(open(out).read()[:1500])

if __name__ == '__main__':
    main(sys.argv[1:])
