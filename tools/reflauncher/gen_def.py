r"""Write a module-definition file from a DLL's export table, for `lib /def:X.def /machine:x86`.

python -I tools/reflauncher/gen_def.py <path\to\Module.dll> <out.def>

Exports whose RVA is outside every executable section are marked DATA (e.g. ?GMalloc@@3PAVFMalloc@@A).
Only the name list is read from the DLL; nothing of its code or data is copied.
"""
import os, sys, pefile
dll, out = sys.argv[1], sys.argv[2]
pe = pefile.PE(dll, fast_load=True)
pe.parse_data_directories(directories=[pefile.DIRECTORY_ENTRY["IMAGE_DIRECTORY_ENTRY_EXPORT"]])
code = [(s.VirtualAddress, s.VirtualAddress + max(s.Misc_VirtualSize, s.SizeOfRawData))
        for s in pe.sections if s.Characteristics & 0x20000000]
lines = [f"LIBRARY {os.path.basename(dll)}", "EXPORTS"]
n = 0
for e in pe.DIRECTORY_ENTRY_EXPORT.symbols:
    if not e.name:
        continue
    name = e.name.decode()
    data = not any(a <= e.address < b for a, b in code)
    lines.append(f"    {name}" + (" DATA" if data else ""))
    n += 1
open(out, "w", encoding="ascii").write("\n".join(lines) + "\n")
print(f"{os.path.basename(dll)}: {n} exports -> {out}")
