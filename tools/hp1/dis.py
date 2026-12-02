"""Tiny disassembly helper: python -I tools/hp1/dis.py <dll> <export-regex|0xRVA> [nbytes]
import io as _io
Follows incremental-link thunks; annotates push/mov of addresses that point at UTF-16/ASCII strings."""
import re, sys, pefile, capstone
sys.stdout.reconfigure(encoding="utf-8", errors="replace")
pe = pefile.PE(sys.argv[1]); base = pe.OPTIONAL_HEADER.ImageBase
n = int(sys.argv[3]) if len(sys.argv) > 3 else 600
if sys.argv[2].startswith("0x"):
    rva = int(sys.argv[2], 16); name = sys.argv[2]
else:
    m = [(s.address, s.name.decode()) for s in pe.DIRECTORY_ENTRY_EXPORT.symbols if s.name and re.search(sys.argv[2], s.name.decode())]
    rva, name = m[0]
b = pe.get_data(rva, 5)
if b[0] == 0xE9: rva = (rva + 5 + int.from_bytes(b[1:], "little", signed=True)) & 0xffffffff
def strat(va):
    try:
        d = pe.get_data(va - base, 80)
    except Exception:
        return None
    if not d:
        return None
    if len(d) > 4 and d[1] == 0 and 32 <= d[0] < 127:
        s = d.decode("utf-16le", "ignore").split("\x00")[0]
        return "L" + repr(s)
    if 32 <= d[0] < 127:
        s = d.split(b"\x00")[0].decode("latin-1")
        if len(s) >= 2: return repr(s)
    return None
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
print(name, hex(rva))
for ins in md.disasm(pe.get_data(rva, n), base + rva):
    note = ""
    for mm in re.findall(r"0x[0-9a-f]{7,8}", ins.op_str):
        s = strat(int(mm, 16))
        if s: note += " ; " + s
    print(f"{ins.address - base:#08x}: {ins.mnemonic} {ins.op_str}{note}")
