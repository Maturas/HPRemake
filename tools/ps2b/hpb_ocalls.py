"""hpb_ocalls.py <file.hpb> <script> <Class,Chain,...> --otidb <db> - list object calls of one script with their
constant arguments, naming OCALL/OCALL_x command indices against a class chain (index = position in the
concatenated command lists of the chain, base class first; verified on _Support_SetupHarry with
Thing,Character,Human,Player: 94 SetCharacterResources (14 args), 97 SetName, 139 LoadSpellCastAnimResource,
249 SetPlayerName)."""
import os, sys, subprocess
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hpb
a = sys.argv[1:]; i = a.index('--otidb'); db = a[i + 1]; del a[i:i + 2]
tool = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'ps2a', 'hp2_otidb.py')
txt = subprocess.run([sys.executable, '-X', 'utf8', '-I', tool, db, 'dump'], capture_output=True, text=True, encoding='utf8').stdout
cls = {}; cur = None
for l in txt.splitlines():
    if l.startswith('== '): cur = l[3:].split(' :')[0].split(' (')[0]; cls[cur] = []
    elif cur and l.startswith('  '): cls[cur].append(l.strip().split(' ', 1)[1])
flat = [(c, x) for c in a[2].split(',') for x in cls[c]]
d = open(a[0], 'rb').read()
for sc in hpb.scripts(d):
    if sc['name'] != a[1]: continue
    st = []; bound = {}; c = sc['consts']
    for k, op, name, args in sc['ins']:
        if name == 'ARGS': bound = {}
        elif name.startswith('PUSH_'): st.append(c[args[1]][1] if args[0] == 1 and args[1] < len(c) else 'var(%d,%d)' % tuple(args))
        elif name in ('FNEG', 'INEG') and st and isinstance(st[-1], (int, float)): st[-1] = -st[-1]
        elif name.startswith('ARG_') and st: bound[args[0]] = st.pop()
        elif name.startswith('OCALL'):
            cn, nm = flat[args[0]] if args[0] < len(flat) else ('?', '#%d' % args[0])
            pn = [q.split(':')[0].strip() for q in nm.split('(', 1)[1].rsplit(')', 1)[0].split(',')] if '(' in nm else []
            print('%04d %s.%s(%s)' % (k, cn, nm.split('(')[0], ', '.join('%s=%r' % (pn[j] if j < len(pn) else j, round(v, 4) if isinstance(v, float) else v) for j, v in sorted(bound.items()))))
            st = []; bound = {}
        elif name.startswith(('CALL', 'SCALL', 'CREATE')): st = []; bound = {}
