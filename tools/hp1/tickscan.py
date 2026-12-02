"""List game-package Tick/PlayerTick overrides that never read their DeltaTime parameter (frame-rate
dependence review list). Usage: python -I tools/hp1/tickscan.py  -> work/hp1/tick_no_delta.txt"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import re,glob,os
GAME="HPBase HarryPotter HPMenu HPModels HPParticle HPPuzzle HPSounds HPDialog HProps DProps Hog1 Hog2 Hub2 Hub3 Hub4 Hub5 Tut1 Tut2 Tut3".split()
tot=nodelta=0; ex=[]
for p in GAME:
    for f in glob.glob(f'{HPREMAKE_ROOT}/work/hp1/src/{p}/*.uc'):
        t=open(f,encoding='utf-8').read()
        for m in re.finditer(r'(?im)^[ \t]*(?:simulated\s+)?(?:event|function)\s+(Tick|PlayerTick)\s*\(\s*float\s+(\w+)\s*\)',t):
            # body: from first { after match to matching }
            i=t.index('{',m.end()); d=0; j=i
            while True:
                if t[j]=='{': d+=1
                elif t[j]=='}':
                    d-=1
                    if d==0: break
                j+=1
            body=t[i:j]; tot+=1
            body2=re.sub(r'(?i)super\.\w*tick\s*\([^)]*\)|global\.\w*tick\s*\([^)]*\)','',body)
            if not re.search(r'\b'+m.group(2)+r'\b',body2):
                nodelta+=1; ex.append(f'{p}.{os.path.basename(f)[:-3]}.{m.group(1)}')
print('tick functions',tot,'not using delta (excluding super/global forward):',nodelta)
print(ex[:60])
open(os.path.join(HPREMAKE_ROOT, 'work/hp1/tick_no_delta.txt'),'w').write('tick functions %d, not using delta %d' % (tot, nodelta) + chr(10) + chr(10).join(ex) + chr(10))
