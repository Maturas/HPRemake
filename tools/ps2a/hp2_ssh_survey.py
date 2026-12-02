"""hp2_ssh_survey.py <dir> - walk every .ssh (EA SHPS) under <dir>, tally record types / flags / chain shapes."""
import os, struct, sys
from collections import Counter
types=Counter(); chains=Counter(); flags=Counter(); nimg=Counter(); ex={}
for r,_,fs in os.walk(sys.argv[1]):
    for f in fs:
        if not f.lower().endswith('.ssh'): continue
        p=os.path.join(r,f); d=open(p,'rb').read()
        if d[:4]!=b'SHPS': types['BADMAGIC']+=1; continue
        size,cnt=struct.unpack_from('<II',d,4); ver=d[12:16]
        nimg[(cnt,ver)]+=1
        for i in range(cnt):
            name=d[16+i*8:20+i*8]; off,=struct.unpack_from('<I',d,20+i*8)
            ch=[]
            while True:
                t=d[off]; nxt=struct.unpack_from('<I',d,off)[0]>>8
                w,h,cx,cy,fx,fy=struct.unpack_from('<6H',d,off+4)
                types[t]+=1; ch.append('%02x'%t)
                if t<0x20 or t in (0x40,0x41,0x42,0x43,0x44,0x45,0x82,0x83,0x85): flags[(t,fx>>12,fy>>12)]+=1
                ex.setdefault((t,fx>>12,fy>>12),(p,off,w,h,nxt))
                if nxt==0: break
                off+=nxt
            chains[' '.join(ch)]+=1
print('files/count/ver',nimg); print('types',sorted(types.items())); print('chains',chains.most_common(40)); print('flags',sorted(flags.items()))
for k,v in sorted(ex.items()): print(k,v)
