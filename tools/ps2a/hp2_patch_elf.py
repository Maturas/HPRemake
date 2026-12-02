"""hp2_patch_elf.py <elf in> <elf out> - make a Ghidra-friendly COPY of a PS2 ELF: inside .text every R5900
'sq rt,off(base)' (opcode 0x1f) becomes 'sd' (0x3f) and every 'lq' (0x1e) becomes 'ld' (0x37). The stock
MIPS64 Ghidra language has no sq/lq, so every function whose prologue saves registers with sq is truncated
at its first instruction; with the patch the prologue/epilogue decode and the body is decompiled. The copy is
for static analysis only (register save width is irrelevant to the decompilation)."""
import struct, sys
d = bytearray(open(sys.argv[1], 'rb').read())
shoff, = struct.unpack_from('<I', d, 32); shentsz, shnum, shstr = struct.unpack_from('<HHH', d, 46)
n = {0x1f: 0, 0x1e: 0}
for i in range(shnum):
    name, typ, flags, addr, off, size = struct.unpack_from('<6I', d, shoff + i * shentsz)
    if typ == 1 and flags & 4 and addr == 0x100000:           # .text only (not .vutext)
        for p in range(off, off + size, 4):
            w, = struct.unpack_from('<I', d, p); op = w >> 26
            if op == 0x1f: struct.pack_into('<I', d, p, (w & 0x03ffffff) | (0x3f << 26)); n[op] += 1
            elif op == 0x1e: struct.pack_into('<I', d, p, (w & 0x03ffffff) | (0x37 << 26)); n[op] += 1
open(sys.argv[2], 'wb').write(d)
print('patched sq->sd %d, lq->ld %d' % (n[0x1f], n[0x1e]))
