"""Targeted x86 disassembly of an exported (or RVA-addressed) function in a PE DLL, with import-call
and export-name annotation. For narrow questions only (no Ghidra available).

Usage: python -I tools/hp3/pedis.py <dll> <exportname-substring | 0xRVA> [maxbytes=600]
"""
import sys

import capstone
import pefile


def main(argv):
    path, target = argv[1], argv[2]
    maxb = int(argv[3]) if len(argv) > 3 else 600
    pe = pefile.PE(path)
    base = pe.OPTIONAL_HEADER.ImageBase
    exports = {}
    for s in pe.DIRECTORY_ENTRY_EXPORT.symbols if hasattr(pe, "DIRECTORY_ENTRY_EXPORT") else []:
        if s.name:
            exports[s.address] = s.name.decode("latin-1")
    imports = {}
    for d in getattr(pe, "DIRECTORY_ENTRY_IMPORT", []):
        for i in d.imports:
            imports[i.address] = f"{d.dll.decode()}!{i.name.decode('latin-1') if i.name else i.ordinal}"
    if target.startswith("0x"):
        rva = int(target, 16)
        name = exports.get(rva, target)
    else:
        cands = [(a, n) for a, n in exports.items() if target in n]
        if not cands:
            print("no export matches")
            return 1
        for a, n in cands[:10]:
            print(f"match {n} @ rva {a:#x}")
        rva, name = cands[0]
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
    img = pe.get_memory_mapped_image()
    # follow incremental-link thunks (jmp rel32)
    for _ in range(4):
        ins = next(md.disasm(img[rva:rva + 16], base + rva), None)
        if ins is not None and ins.mnemonic == "jmp" and ins.op_str.startswith("0x"):
            print(f"; thunk {rva:#x} -> {int(ins.op_str, 16) - base:#x}")
            rva = int(ins.op_str, 16) - base
        else:
            break
    data = img[rva:rva + maxb]
    print(f"; {path}!{rva:#x} {name}")
    for ins in md.disasm(data, base + rva):
        ann = ""
        for tok in ins.op_str.replace("[", " ").replace("]", " ").replace(",", " ").split():
            if tok.startswith("0x"):
                v = int(tok, 16)
                if v in imports:
                    ann = imports[v]
                elif v - base in exports:
                    ann = exports[v - base]
        print(f"{ins.address - base:08x}: {ins.mnemonic:6s} {ins.op_str:40s} {('; ' + ann) if ann else ''}")
        if ins.mnemonic == "ret" or ins.mnemonic == "int3":
            break
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
