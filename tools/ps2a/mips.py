"""mips.py - small PS2 ELF helpers on top of capstone (MIPS64 LE; EE-specific MMI/VU0 ops show as bad).

  python -I mips.py <elf> dis <vaddr> [count]         disassemble
  python -I mips.py <elf> xref <vaddr>                find lui/addiu|ori|load pairs and jal targets = vaddr
  python -I mips.py <elf> str <text>                  find string, print vaddr(s)
  python -I mips.py <elf> func <vaddr>                disassemble back to previous 'jr ra' and forward to next
  python -I mips.py <elf> words <vaddr> [count]       dump u32 words (with float view)
Module: Elf(path).read(vaddr,n), .v2o, .o2v, .xrefs(vaddr), .dis(vaddr,count)
"""
import struct, sys
import capstone

class Elf:
    def __init__(self, path):
        self.d = open(path, 'rb').read()
        d = self.d
        phoff, = struct.unpack_from('<I', d, 28)
        phentsz, phnum = struct.unpack_from('<HH', d, 42)
        self.segs = []
        for i in range(phnum):
            t, off, va, pa, fsz, msz, fl, al = struct.unpack_from('<8I', d, phoff + i * phentsz)
            if t == 1: self.segs.append((va, off, fsz, msz))
        self.entry, = struct.unpack_from('<I', d, 24)
        shoff, = struct.unpack_from('<I', d, 32)
        shentsz, shnum, shstr = struct.unpack_from('<HHH', d, 46)
        self.secs = {}
        if shnum:
            raw = [struct.unpack_from('<10I', d, shoff + i * shentsz) for i in range(shnum)]
            so = raw[shstr][4]
            for s in raw:
                nm = d[so + s[0]:d.index(b'\0', so + s[0])].decode()
                self.secs[nm] = (s[3], s[4], s[5])
        self.md = capstone.Cs(capstone.CS_ARCH_MIPS, capstone.CS_MODE_MIPS64 | capstone.CS_MODE_LITTLE_ENDIAN)
        self._xi = None

    def v2o(self, va):
        for v, o, fs, ms in self.segs:
            if v <= va < v + fs: return o + va - v
        raise ValueError('vaddr %x not in file' % va)

    def o2v(self, off):
        for v, o, fs, ms in self.segs:
            if o <= off < o + fs: return v + off - o
        raise ValueError(off)

    def read(self, va, n): o = self.v2o(va); return self.d[o:o + n]
    def u32(self, va): return struct.unpack_from('<I', self.d, self.v2o(va))[0]
    def f32(self, va): return struct.unpack_from('<f', self.d, self.v2o(va))[0]
    def cstr(self, va):
        o = self.v2o(va); return self.d[o:self.d.index(b'\0', o)].decode('latin1')

    def text(self):
        va, off, sz = self.secs['.text']; return va, off, sz

    def dis(self, va, count=40):
        out = []
        o = self.v2o(va)
        for i in range(count):
            w = self.d[o + 4 * i:o + 4 * i + 4]
            ins = list(self.md.disasm(w, va + 4 * i))
            if ins: out.append('%08x  %-8s %s' % (va + 4 * i, ins[0].mnemonic, ins[0].op_str))
            else: out.append('%08x  .word    0x%08x' % (va + 4 * i, struct.unpack('<I', w)[0]))
        return out

    def _index(self):
        """One pass over .text: map of materialised address -> [instruction vaddr], jal targets."""
        if self._xi is not None: return self._xi
        va, off, sz = self.text()
        ws = struct.unpack_from('<%dI' % (sz // 4), self.d, off)
        refs, calls = {}, {}
        hi = [None] * 32            # last lui value per register
        gp = None
        for i, w in enumerate(ws):
            op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31; imm = w & 0xffff
            simm = imm - 0x10000 if imm & 0x8000 else imm
            pc = va + 4 * i
            if op == 0x0f:                       # lui
                hi[rt] = imm << 16
            elif op in (0x09, 0x19) and hi[rs] is not None:      # addiu / daddiu
                refs.setdefault((hi[rs] + simm) & 0xffffffff, []).append(pc)
                if rt != rs: pass
                else: hi[rt] = None
            elif op == 0x0d and hi[rs] is not None:              # ori
                refs.setdefault(hi[rs] | imm, []).append(pc)
            elif op in (0x20, 0x21, 0x23, 0x24, 0x25, 0x27, 0x28, 0x29, 0x2b, 0x31, 0x39, 0x37, 0x3f, 0x1e, 0x1f) and hi[rs] is not None:
                refs.setdefault((hi[rs] + simm) & 0xffffffff, []).append(pc)
            elif op == 3:                        # jal
                calls.setdefault(((pc + 4) & 0xf0000000) | ((w & 0x3ffffff) << 2), []).append(pc)
            elif op == 2:
                calls.setdefault(((pc + 4) & 0xf0000000) | ((w & 0x3ffffff) << 2), []).append(pc)
        self._xi = (refs, calls)
        return self._xi

    def xrefs(self, va):
        refs, calls = self._index()
        return sorted(set(refs.get(va, []) + calls.get(va, [])))

    def find(self, text):
        b = text.encode('latin1'); out = []; p = self.d.find(b)
        while p >= 0:
            try: out.append(self.o2v(p))
            except ValueError: pass
            p = self.d.find(b, p + 1)
        return out

    def func_bounds(self, va):
        tv, toff, tsz = self.text()
        a = va & ~3
        while a > tv:
            w = self.u32(a - 8)
            if w == 0x03e00008: break       # jr ra two words before => previous function ended
            a -= 4
        b = va & ~3
        while b < tv + tsz and self.u32(b) != 0x03e00008: b += 4
        return a, b + 8


def main(a):
    e = Elf(a[0]); cmd = a[1]
    n = lambda s: int(s, 0)
    if cmd == 'dis':
        print('\n'.join(e.dis(n(a[2]), n(a[3]) if len(a) > 3 else 40)))
    elif cmd == 'xref':
        for x in e.xrefs(n(a[2])): print('%08x' % x)
    elif cmd == 'str':
        for v in e.find(a[2]): print('%08x %s -> xrefs %s' % (v, e.cstr(v)[:60], ' '.join('%08x' % x for x in e.xrefs(v))))
    elif cmd == 'func':
        s, t = e.func_bounds(n(a[2]))
        print('\n'.join(e.dis(s, (t - s) // 4)))
    elif cmd == 'words':
        v = n(a[2])
        for i in range(n(a[3]) if len(a) > 3 else 16):
            w = e.u32(v + 4 * i)
            print('%08x  %08x  %g' % (v + 4 * i, w, struct.unpack('<f', struct.pack('<I', w))[0]))

if __name__ == '__main__':
    main(sys.argv[1:])
