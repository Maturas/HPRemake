"""hp2_vif.py - PS2 VIF code stream walker (used by hp2_hpm.py).

walk(d, p, end) yields (offset, cmd, num, imm, payload_offset, payload_len, text). UNPACK payloads are 4-byte
aligned. Module function unpack(d, off, vn, vl, num, usn) -> numpy array (num, vn+1) of the raw values.
CLI: hp2_vif.py <file> <start> <end>   dump the stream.
"""
import struct, sys
import numpy as np

NAMES = {0x00: 'NOP', 0x01: 'STCYCL', 0x02: 'OFFSET', 0x03: 'BASE', 0x04: 'ITOP', 0x05: 'STMOD', 0x06: 'MSKPATH3',
         0x07: 'MARK', 0x10: 'FLUSHE', 0x11: 'FLUSH', 0x13: 'FLUSHA', 0x14: 'MSCAL', 0x15: 'MSCALF', 0x17: 'MSCNT',
         0x20: 'STMASK', 0x30: 'STROW', 0x31: 'STCOL', 0x4A: 'MPG', 0x50: 'DIRECT', 0x51: 'DIRECTHL'}
FMT = {(0, 0): 'S-32', (0, 1): 'S-16', (0, 2): 'S-8', (1, 0): 'V2-32', (1, 1): 'V2-16', (1, 2): 'V2-8',
       (2, 0): 'V3-32', (2, 1): 'V3-16', (2, 2): 'V3-8', (3, 0): 'V4-32', (3, 1): 'V4-16', (3, 2): 'V4-8', (3, 3): 'V4-5'}


def walk(d, p, end):
    while p + 4 <= end:
        w, = struct.unpack_from('<I', d, p)
        imm = w & 0xffff; num = (w >> 16) & 0xff; cmd = (w >> 24) & 0x7f
        o = p; p += 4; pay = p; ln = 0
        if cmd & 0x60 == 0x60:
            vn = (cmd >> 2) & 3; vl = cmd & 3; m = (cmd >> 4) & 1
            n = num or 256
            if (vn, vl) == (3, 3): ln = n * 2
            else: ln = n * (vn + 1) * (4 >> vl)
            ln = (ln + 3) & ~3
            txt = 'UNPACK %s%s num %d addr 0x%03x%s%s' % (FMT.get((vn, vl), '?'), ' masked' if m else '', n, imm & 0x3ff,
                                                       ' +TOPS' if imm & 0x8000 else '', ' unsigned' if imm & 0x4000 else '')
        elif cmd == 0x20: ln = 4; txt = 'STMASK %08x' % struct.unpack_from('<I', d, p)[0]
        elif cmd in (0x30, 0x31): ln = 16; txt = '%s %s' % (NAMES[cmd], d[p:p + 16].hex(' '))
        elif cmd == 0x4A: ln = (num or 256) * 8; txt = 'MPG %d' % num
        elif cmd in (0x50, 0x51): ln = (imm or 65536) * 16; txt = '%s %d qw' % (NAMES[cmd], imm)
        elif cmd in NAMES: txt = '%s imm 0x%04x num %d' % (NAMES[cmd], imm, num)
        else: txt = 'UNKNOWN cmd 0x%02x' % cmd
        yield o, cmd, num, imm, pay, ln, txt
        if 'UNKNOWN' in txt: return
        p += ln


def unpack(d, off, vn, vl, num, usn=False):
    comp = vn + 1
    if (vn, vl) == (3, 3):
        v = np.frombuffer(d, '<u2', num, off)
        return np.stack([v & 31, (v >> 5) & 31, (v >> 10) & 31, v >> 15], 1)
    dt = {0: '<u4' if usn else '<i4', 1: '<u2' if usn else '<i2', 2: 'u1' if usn else 'i1'}[vl]
    return np.frombuffer(d, dt, num * comp, off).reshape(num, comp)


if __name__ == '__main__':
    d = open(sys.argv[1], 'rb').read()
    for o, cmd, num, imm, pay, ln, txt in walk(d, int(sys.argv[2], 0), int(sys.argv[3], 0) if len(sys.argv) > 3 else len(d)):
        print('%06x  %s' % (o, txt))
