"""elfinfo.py <elf> - PS2 ELF headers: segments, sections, symbol table presence/count."""
import struct, sys
d = open(sys.argv[1], 'rb').read()
(typ, mach, ver, entry, phoff, shoff, flags, ehsz, phentsz, phnum, shentsz, shnum, shstr) = struct.unpack_from('<HHIIIIIHHHHHH', d, 16)
print('size', len(d), 'type', typ, 'machine', mach, 'entry 0x%x' % entry, 'flags 0x%x' % flags, 'phnum', phnum, 'shnum', shnum)
for i in range(phnum):
    t, off, va, pa, fsz, msz, fl, al = struct.unpack_from('<8I', d, phoff + i * phentsz)
    print('  PH type %x off 0x%x vaddr 0x%x filesz 0x%x memsz 0x%x flags %x' % (t, off, va, fsz, msz, fl))
secs = []
for i in range(shnum):
    secs.append(struct.unpack_from('<10I', d, shoff + i * shentsz))
if shnum:
    stro = secs[shstr][4]
    for i, s in enumerate(secs):
        nm = d[stro + s[0]:d.index(b'\0', stro + s[0])].decode()
        print('  SH %2d %-16s type %x addr 0x%08x off 0x%x size 0x%x' % (i, nm, s[1], s[3], s[4], s[5]))
        if s[1] == 2:
            print('     symtab entries', s[5] // 16)
