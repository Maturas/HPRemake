"""R5900 (PS2 EE) helper for Ghidra's stock MIPS64 language, which has no R5900 instruction set.

  python -I r5900.py survey <elf> <out.tsv>        linear sweep of .text/.vutext-less code: count EE-only instructions
  python -I r5900.py patch  <elf> <out.elf> <side.tsv>
        writes a copy of the ELF in which every EE-only instruction is replaced so that Ghidra's MIPS64 decoder keeps
        flowing: 3-operand mult/multu -> MIPS32 'mul rd,rs,rt' (same low 32 bits); lq/sq (128-bit load/store) ->
        ld/sd of the low 64 bits at the same address; sqrt.s (EE: source in ft) -> standard
        sqrt.s fd,fs; everything else EE-only -> nop.
        side.tsv lists address, original word, R5900 mnemonic and the action, so nothing is silently lost.
  python -I r5900.py annotate <side.tsv> <decompdir>
        appends to each decompiled function file the list of patched instructions that fall inside it.
  python -I r5900.py dis <elf> <addr> <count>      raw listing (capstone for the standard part, own names for EE-only)
"""
import struct, sys, os, bisect, collections

R = "zero at v0 v1 a0 a1 a2 a3 t0 t1 t2 t3 t4 t5 t6 t7 s0 s1 s2 s3 s4 s5 s6 s7 t8 t9 k0 k1 gp sp fp ra".split()
MMI0 = {0: "paddw", 1: "psubw", 2: "pcgtw", 3: "pmaxw", 4: "paddh", 5: "psubh", 6: "pcgth", 7: "pmaxh", 8: "paddb", 9: "psubb", 10: "pcgtb", 16: "paddsw", 17: "psubsw", 18: "pextlw", 19: "ppacw", 20: "paddsh", 21: "psubsh", 22: "pextlh", 23: "ppach", 24: "paddsb", 25: "psubsb", 26: "pextlb", 27: "ppacb", 30: "pext5", 31: "ppac5"}
MMI1 = {1: "pabsw", 2: "pceqw", 3: "pminw", 4: "padsbh", 5: "pabsh", 6: "pceqh", 7: "pminh", 10: "pceqb", 16: "padduw", 17: "psubuw", 18: "pextuw", 20: "padduh", 21: "psubuh", 22: "pextuh", 24: "paddub", 25: "psubub", 26: "pextub", 27: "qfsrv"}
MMI2 = {0: "pmaddw", 2: "psllvw", 3: "psrlvw", 4: "pmsubw", 8: "pmfhi", 9: "pmflo", 10: "pinth", 12: "pmultw", 13: "pdivw", 14: "pcpyld", 16: "pmaddh", 17: "phmadh", 18: "pand", 19: "pxor", 20: "pmsubh", 21: "phmsbh", 26: "pexeh", 27: "prevh", 28: "pmulth", 29: "pdivbw", 30: "pexew", 31: "prot3w"}
MMI3 = {0: "pmadduw", 3: "psravw", 8: "pmthi", 9: "pmtlo", 10: "pinteh", 12: "pmultuw", 13: "pdivuw", 14: "pcpyud", 18: "por", 19: "pnor", 26: "pexch", 27: "pcpyh", 30: "pexcw"}
MMI = {0: "madd", 1: "maddu", 4: "plzcw", 16: "mfhi1", 17: "mthi1", 18: "mflo1", 19: "mtlo1", 24: "mult1", 25: "multu1", 26: "div1", 27: "divu1", 32: "madd1", 33: "maddu1", 48: "pmfhl", 49: "pmthl", 52: "psllh", 54: "psrlh", 55: "psrah", 60: "psllw", 62: "psrlw", 63: "psraw"}
FPS = {0x16: "rsqrt.s", 0x18: "adda.s", 0x19: "suba.s", 0x1A: "mula.s", 0x1C: "madd.s", 0x1D: "msub.s", 0x1E: "madda.s", 0x1F: "msuba.s", 0x28: "max.s", 0x29: "min.s"}
VU1 = {0x1c: "vmulq", 0x1d: "vmaxi", 0x1e: "vmuli", 0x1f: "vminii", 0x20: "vaddq", 0x21: "vmaddq", 0x22: "vaddi", 0x23: "vmaddi", 0x24: "vsubq", 0x25: "vmsubq", 0x26: "vsubi", 0x27: "vmsubi", 0x28: "vadd", 0x29: "vmadd", 0x2a: "vmul", 0x2b: "vmax", 0x2c: "vsub", 0x2d: "vmsub", 0x2e: "vopmsub", 0x2f: "vmini", 0x30: "viadd", 0x31: "visub", 0x32: "viaddi", 0x34: "viand", 0x35: "vior", 0x38: "vcallms", 0x39: "vcallmsr"}
for i, n in enumerate(("vaddbc", "vsubbc", "vmaddbc", "vmsubbc", "vmaxbc", "vminibc", "vmulbc")):
    for j in range(4): VU1[i * 4 + j] = n + "xyzw"[j]
VU2 = {0x10: "vitof0", 0x11: "vitof4", 0x12: "vitof12", 0x13: "vitof15", 0x14: "vftoi0", 0x15: "vftoi4", 0x16: "vftoi12", 0x17: "vftoi15", 0x1c: "vmulaq", 0x1d: "vabs", 0x1e: "vmulai", 0x1f: "vclip", 0x20: "vaddaq", 0x21: "vmaddaq", 0x22: "vaddai", 0x23: "vmaddai", 0x24: "vsubaq", 0x25: "vmsubaq", 0x26: "vsubai", 0x27: "vmsubai", 0x28: "vadda", 0x29: "vmadda", 0x2a: "vmula", 0x2c: "vsuba", 0x2d: "vmsuba", 0x2e: "vopmula", 0x2f: "vnop", 0x30: "vmove", 0x31: "vmr32", 0x34: "vlqi", 0x35: "vsqi", 0x36: "vlqd", 0x37: "vsqd", 0x38: "vdiv", 0x39: "vsqrt", 0x3a: "vrsqrt", 0x3b: "vwaitq", 0x3c: "vmtir", 0x3d: "vmfir", 0x3e: "vilwr", 0x3f: "viswr", 0x40: "vrnext", 0x41: "vrget", 0x42: "vrinit", 0x43: "vrxor"}
for i, n in ((0, "vaddabc"), (1, "vsubabc"), (2, "vmaddabc"), (3, "vmsubabc"), (6, "vmulabc")):
    for j in range(4): VU2[i * 4 + j] = n + "xyzw"[j]

def ee_only(w):
    """Return (mnemonic text, action) for an EE-only encoding, else None. action: 'nop' or 'mul'."""
    op = w >> 26; rs = (w >> 21) & 31; rt = (w >> 16) & 31; rd = (w >> 11) & 31; sa = (w >> 6) & 31; fn = w & 63
    imm = w & 0xFFFF; simm = imm - 0x10000 if imm & 0x8000 else imm
    if op == 0:
        if fn in (0x18, 0x19) and rd != 0 and sa == 0:
            return "%s %s,%s,%s" % ("mult" if fn == 0x18 else "multu", R[rd], R[rs], R[rt]), "mul"
        if fn == 0x28: return "mfsa %s" % R[rd], "nop"
        if fn == 0x29: return "mtsa %s" % R[rs], "nop"
        return None
    if op == 1 and rt in (0x18, 0x19): return "%s %s,%d" % ("mtsab" if rt == 0x18 else "mtsah", R[rs], simm), "nop"
    if op == 0x1C:
        if fn == 8: n = MMI0.get(sa)
        elif fn == 0x28: n = MMI1.get(sa)
        elif fn == 9: n = MMI2.get(sa)
        elif fn == 0x29: n = MMI3.get(sa)
        else: n = MMI.get(fn)
        return "%s %s,%s,%s" % (n or "mmi?%02x.%02x" % (fn, sa), R[rd], R[rs], R[rt]), "nop"
    if op == 0x1E: return "lq %s,%d(%s)" % (R[rt], simm, R[rs]), "ld"
    if op == 0x1F: return "sq %s,%d(%s)" % (R[rt], simm, R[rs]), "sd"
    if op == 0x36: return "lqc2 vf%d,%d(%s)" % (rt, simm, R[rs]), "nop"
    if op == 0x3E: return "sqc2 vf%d,%d(%s)" % (rt, simm, R[rs]), "nop"
    if op == 0x12:
        if w & 0x02000000:
            if fn >= 0x3C:
                n = VU2.get((((w >> 6) & 0x1F) << 2) | (fn & 3))
            else: n = VU1.get(fn)
            dest = "".join(c for i, c in enumerate("xyzw") if w & (0x01000000 >> i))
            return "%s.%s vf%d,vf%d,vf%d" % (n or "vu?%02x" % fn, dest, sa, rd, rt), "nop"
        n = {1: "qmfc2", 2: "cfc2", 5: "qmtc2", 6: "ctc2", 8: "bc2"}.get(rs, "cop2?%d" % rs)
        return "%s %s,vf/vi%d" % (n, R[rt], rd), "nop"
    if op == 0x11 and rs == 0x10 and fn in FPS:
        return "%s f%d,f%d,f%d" % (FPS[fn], sa, rd, rt), "nop"
    if op == 0x11 and rs == 0x10 and fn == 4 and rt != 0:
        return "sqrt.s f%d,f%d" % (sa, rt), "sqrt"
    if op == 0x10 and w in (0x42000038, 0x42000039): return ("ei" if w & 1 == 0 else "di"), "nop"
    return None

class Elf:
    def __init__(self, fn):
        self.d = bytearray(open(fn, "rb").read()); d = self.d
        shoff, = struct.unpack_from("<I", d, 32); shentsize, shnum, shstrndx = struct.unpack_from("<HHH", d, 46)
        secs = [struct.unpack_from("<10I", d, shoff + i * shentsize) for i in range(shnum)]
        st = secs[shstrndx][4]
        self.secs = {}
        for s in secs:
            z = d.index(b"\0", st + s[0]); self.secs[d[st + s[0]:z].decode()] = (s[3], s[4], s[5])
    def text(self): return self.secs[".text"]
    def off(self, addr):
        for a, o, n in self.secs.values():
            if a and a <= addr < a + n: return o + addr - a
        raise KeyError(hex(addr))

def main():
    cmd = sys.argv[1]
    if cmd in ("survey", "patch"):
        e = Elf(sys.argv[2]); a, o, n = e.text()
        cnt = collections.Counter(); rows = []
        for i in range(0, n & ~3, 4):
            w, = struct.unpack_from("<I", e.d, o + i)
            r = ee_only(w)
            if r:
                cnt[r[0].split()[0].split(".")[0] if not r[0].startswith("v") else "vu0-macro"] += 1
                rows.append((a + i, w, r[0], r[1]))
                if cmd == "patch":
                    if r[1] == "mul":
                        nw = 0x70000002 | (w & 0x03FFF800)
                    elif r[1] == "sqrt": nw = (w & 0xFFE007FF) | (((w >> 16) & 31) << 11)
                    elif r[1] == "ld": nw = 0xDC000000 | (w & 0x03FFFFFF)
                    elif r[1] == "sd": nw = 0xFC000000 | (w & 0x03FFFFFF)
                    else: nw = 0
                    struct.pack_into("<I", e.d, o + i, nw)
        out = open(sys.argv[4] if cmd == "patch" else sys.argv[3], "w")
        out.write("address\tword\tmnemonic\taction\n")
        for r in rows: out.write("%08X\t%08X\t%s\t%s\n" % r)
        if cmd == "patch": open(sys.argv[3], "wb").write(e.d)
        print(".text words %d, EE-only %d (%.2f%%)" % (n // 4, len(rows), 100.0 * len(rows) / (n // 4)))
        for k, v in cnt.most_common(): print("  %-10s %d" % (k, v))
    elif cmd == "annotate":
        side = []
        for l in open(sys.argv[2]).read().split("\n")[1:]:
            if l:
                p = l.split("\t"); side.append((int(p[0], 16), p[2], p[3]))
        addrs = [s[0] for s in side]; dd = sys.argv[3]; nfn = 0
        for l in open(os.path.join(dd, "index.tsv")).read().split("\n")[1:]:
            if not l: continue
            p = l.split("\t"); start = int(p[1], 16); size = int(p[3]); fn = p[5]
            if not fn: continue
            i = bisect.bisect_left(addrs, start); j = bisect.bisect_left(addrs, start + size)
            if j > i:
                with open(os.path.join(dd, fn), "a", encoding="utf8") as f:
                    f.write("\n// ---- R5900-only instructions replaced before decompiling (see r5900.py) ----\n")
                    for s in side[i:j]: f.write("// %08X  %-40s -> %s\n" % s)
                nfn += 1
        print("annotated", nfn, "functions")
    elif cmd == "dis":
        import capstone
        e = Elf(sys.argv[2]); addr = int(sys.argv[3], 16); cnt = int(sys.argv[4])
        md = capstone.Cs(capstone.CS_ARCH_MIPS, capstone.CS_MODE_MIPS64 | capstone.CS_MODE_LITTLE_ENDIAN)
        o = e.off(addr)
        for i in range(cnt):
            w, = struct.unpack_from("<I", e.d, o + i * 4); r = ee_only(w)
            if r: txt = r[0] + "    ; EE"
            else:
                ins = list(md.disasm(bytes(e.d[o + i * 4:o + i * 4 + 4]), addr + i * 4))
                txt = (ins[0].mnemonic + " " + ins[0].op_str) if ins else ".word"
            print("%08X  %08X  %s" % (addr + i * 4, w, txt))

if __name__ == "__main__":
    main()
