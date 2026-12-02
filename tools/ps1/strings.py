"""strings with offsets. python -I strings.py <file> [minlen] [base_hex: address of file offset 0]"""
import re, sys
d = open(sys.argv[1], 'rb').read()
n = int(sys.argv[2]) if len(sys.argv) > 2 else 5
base = int(sys.argv[3], 16) if len(sys.argv) > 3 else 0
for m in re.finditer(rb'[\x20-\x7e\t]{%d,}' % n, d):
    print('%08X %s' % (m.start() + base, m.group().decode('ascii')))
