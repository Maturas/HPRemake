"""hp2_hex.py <file> [offset] [length] - hex dump helper (16 bytes/line + ASCII)."""
import sys
d=open(sys.argv[1],'rb').read()
o=int(sys.argv[2],0) if len(sys.argv)>2 else 0
n=int(sys.argv[3],0) if len(sys.argv)>3 else 256
print('size',len(d))
for i in range(o,min(len(d),o+n),16):
    b=d[i:i+16]
    print('%06x  %-48s %s'%(i,' '.join('%02x'%x for x in b),''.join(chr(x) if 32<=x<127 else '.' for x in b)))
