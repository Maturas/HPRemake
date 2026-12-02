"""ELF32 header / program / section / symbol dump + strings. Usage: python -I elfinfo.py <elf> <outprefix>"""
import struct, sys, re

def main():
    fn, outp = sys.argv[1], sys.argv[2]
    d = open(fn, "rb").read()
    out = open(outp + "_elf.txt", "w")
    P = lambda *a: print(*a, file=out)
    (typ, mach, ver, entry, phoff, shoff, flags, ehsize, phentsize, phnum, shentsize, shnum, shstrndx) = struct.unpack_from("<HHIIIIIHHHHHH", d, 16)
    P("file size %d  class=%d data=%d type=%d machine=%d entry=0x%08X flags=0x%08X phnum=%d shnum=%d" % (len(d), d[4], d[5], typ, mach, entry, flags, phnum, shnum))
    for i in range(phnum):
        t, off, va, pa, fs, ms, fl, al = struct.unpack_from("<8I", d, phoff + i * phentsize)
        P("PH%d type=%d off=0x%X vaddr=0x%08X filesz=0x%X memsz=0x%X flags=%d align=0x%X" % (i, t, off, va, fs, ms, fl, al))
    secs = []
    for i in range(shnum):
        secs.append(struct.unpack_from("<10I", d, shoff + i * shentsize))
    strtab = secs[shstrndx][4] if shnum else 0
    def nm(o, base):
        z = d.index(b"\0", base + o); return d[base + o:z].decode("latin1")
    symtab = None
    for i, s in enumerate(secs):
        name = nm(s[0], strtab)
        P("SH%d %-18s type=%d flags=0x%X addr=0x%08X off=0x%X size=0x%X link=%d" % (i, name, s[1], s[2], s[3], s[4], s[5], s[6]))
        if s[1] == 2: symtab = s
    if symtab:
        so = open(outp + "_symbols.tsv", "w")
        stroff = secs[symtab[6]][4]
        n = symtab[5] // 16; cnt = {}
        for i in range(n):
            st_name, st_value, st_size, st_info, st_other, st_shndx = struct.unpack_from("<IIIBBH", d, symtab[4] + i * 16)
            t = st_info & 15; cnt[t] = cnt.get(t, 0) + 1
            so.write("%08X\t%d\t%d\t%d\t%d\t%s\n" % (st_value, st_size, t, st_info >> 4, st_shndx, nm(st_name, stroff)))
        P("symbols: %d by type %s" % (n, cnt))
    else:
        P("no .symtab")
    st = open(outp + "_strings.txt", "w", encoding="latin1")
    for m in re.finditer(rb"[\x20-\x7e\t]{5,}", d):
        st.write("%08X\t%s\n" % (m.start(), m.group().decode("latin1")))

main()
