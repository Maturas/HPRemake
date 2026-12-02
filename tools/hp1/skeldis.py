"""Tiny disassembly helper used for the SkeletalMesh/Animation serializer evidence.

  python -I skeldis.py <dll> <export-name | 0xRVA> [max_insns] [noret]
  python -I skeldis.py <dll> --exports <regex>
Follows incremental-link `jmp` thunks, annotates calls with export names and imported symbols.
"""
import re
import sys

import capstone
import pefile


def main(argv):
    pe = pefile.PE(argv[1])
    base = pe.OPTIONAL_HEADER.ImageBase
    img = pe.get_memory_mapped_image()
    exp = {s.address: (s.name or b"").decode() for s in pe.DIRECTORY_ENTRY_EXPORT.symbols}
    if argv[2] == "--exports":
        for a, n in sorted(exp.items(), key=lambda kv: kv[1]):
            if re.search(argv[3], n):
                print(hex(a), n)
        return
    imp = {}
    for d in pe.DIRECTORY_ENTRY_IMPORT:
        for i in d.imports:
            imp[i.address - base] = d.dll.decode() + "!" + (i.name.decode() if i.name else str(i.ordinal))

    def resolve(rva):
        for _ in range(3):
            b = img[rva:rva + 5]
            if len(b) == 5 and b[0] == 0xE9:
                rva = rva + 5 + int.from_bytes(b[1:5], "little", signed=True)
            else:
                break
        return rva
    res = {}
    for a, n in exp.items():
        res.setdefault(resolve(a), n)
    t = argv[2]
    rva = int(t, 16) if t.startswith("0x") else [a for a, n in exp.items() if n == t][0]
    rva = resolve(rva)
    n = int(argv[3]) if len(argv) > 3 else 200
    noret = len(argv) > 4
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
    print("rva", hex(rva), res.get(rva))
    for ins in md.disasm(bytes(img[rva:rva + n * 8]), base + rva):
        s = f"{ins.address - base:08x}: {ins.mnemonic} {ins.op_str}"
        if ins.mnemonic in ("call", "jmp") and ins.op_str.startswith("0x"):
            tr = resolve(int(ins.op_str, 16) - base)
            s += f"   ; -> {tr:x} {res.get(tr)}"
        m = re.search(r"\[0x([0-9a-f]+)\]", ins.op_str)
        if m and int(m.group(1), 16) - base in imp:
            s += "  ; " + imp[int(m.group(1), 16) - base]
        print(s)
        n -= 1
        if n <= 0 or (ins.mnemonic == "ret" and not noret):
            break


if __name__ == "__main__":
    main(sys.argv)
