"""hp2_swz_test.py <file.ssh> - compare candidate un-swizzle schemes for an 8-bit SHPS image by roughness."""
import sys, struct, numpy as np
sys.path.insert(0, __file__.rsplit('hp2_swz_test.py',1)[0])
import hp2_ssh
d=open(sys.argv[1],'rb').read()
off=struct.unpack_from('<I',d,20)[0]
w,h=struct.unpack_from('<2H',d,off+4)
raw=np.frombuffer(d,np.uint8,w*h,off+16)
# palette
for o,t,n in hp2_ssh.records(d,off):
    if t==0x21:
        k=struct.unpack_from('<H',d,o+4)[0]; pal=np.frombuffer(d,np.uint8,k*4,o+16).reshape(k,4)
def rough(idx,p):
    full=np.zeros((256,4),np.uint8); full[:len(p)]=p
    a=full[idx][...,:3].astype(np.int16)
    return float(np.abs(np.diff(a,axis=0)).mean()+np.abs(np.diff(a,axis=1)).mean())
def morton(w,h):
    ys,xs=np.mgrid[0:h,0:w]; m=min(w,h); bits=m.bit_length()-1
    idx=np.zeros((h,w),np.int64)
    for b in range(bits):
        idx|=((xs>>b)&1)<<(2*b); idx|=((ys>>b)&1)<<(2*b+1)
    idx|=((xs|ys)>>bits)<<(2*bits)
    return idx
cands={'linear':raw.reshape(h,w),
       'gs-block':np.frombuffer(hp2_ssh.unswizzle8(raw.tobytes(),w,h),np.uint8).reshape(h,w),
       'morton':raw[morton(w,h)]}
for n,idx in cands.items():
    for pn,p in (('pal',pal),('csm1',hp2_ssh.csm1(pal))):
        print('%-10s %-5s %.2f'%(n,pn,rough(idx,p)))
ys,xs=np.mgrid[0:h,0:w]
block=(ys&~0xf)*w+(xs&~0xf)*2; sel=(((ys+2)>>2)&1)*4; posy=(((ys&~3)>>1)+(ys&1))&7
col=posy*w*2+((xs+sel)&7)*4; byte=((ys>>1)&1)+((xs>>2)&2); perm=(block+col+byte).ravel()
inv=np.zeros(w*h,np.uint8); inv[perm]=raw
for pn,p in (('pal',pal),('csm1',hp2_ssh.csm1(pal))): print('gs-inverse',pn,'%.2f'%rough(inv.reshape(h,w),p))
print('perm is bijection', len(set(perm.tolist()))==w*h)
