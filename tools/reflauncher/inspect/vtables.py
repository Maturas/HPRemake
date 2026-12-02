"""Dump exported vftables of a UE1 DLL: python -I tools/reflauncher/inspect/vtables.py <dll> [name-regex]

For each exported `??_7Class@@6B...@` symbol, walk consecutive dwords while they point into an executable
section, follow incremental-link thunks (E9 rel32), and name each slot by the export whose (thunk-followed)
address matches, or `_purecall`/`<unnamed>`. Prints slot index, byte offset, target RVA and name.
"""
import re, sys, pefile
sys.stdout.reconfigure(encoding="utf-8", errors="replace")
pe = pefile.PE(sys.argv[1]); base = pe.OPTIONAL_HEADER.ImageBase
rx = re.compile(sys.argv[2]) if len(sys.argv) > 2 else None
code = [(s.VirtualAddress, s.VirtualAddress + s.Misc_VirtualSize) for s in pe.sections if s.Characteristics & 0x20000000]
def is_code(rva): return any(a <= rva < b for a, b in code)
def follow(rva):
    for _ in range(4):
        if not is_code(rva): break
        b = pe.get_data(rva, 5)
        if b[0] == 0xE9: rva = (rva + 5 + int.from_bytes(b[1:], "little", signed=True)) & 0xffffffff
        else: break
    return rva
names = {}
exports = [(s.address, s.name.decode()) for s in pe.DIRECTORY_ENTRY_EXPORT.symbols if s.name]
for a, n in exports:
    names.setdefault(follow(a), []).append(n)
# _purecall: the import thunk from MSVCRT; find by IAT name
pure = set()
for imp in getattr(pe, "DIRECTORY_ENTRY_IMPORT", []):
    for i in imp.imports:
        if i.name == b"_purecall": pure.add(i.address - base)
def label(rva):
    t = follow(rva)
    if t in names: return " | ".join(names[t])
    b = pe.get_data(t, 6)
    if b[:2] == b"\xff\x25" and int.from_bytes(b[2:], "little") - base in pure: return "_purecall"
    return "<unnamed>"
for a, n in exports:
    if not n.startswith("??_7") or (rx and not rx.search(n)): continue
    print(f"{n}  @ {a:#x}")
    i = 0
    while True:
        p = int.from_bytes(pe.get_data(a + 4 * i, 4), "little") - base
        if not is_code(p) or (i > 0 and any(e == a + 4 * i for e, _ in exports)): break
        print(f"  [{i:2d}] +{4*i:#04x} {follow(p):#08x} {label(p)}")
        i += 1
    print(f"  slots: {i}")
