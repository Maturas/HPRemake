"""Find virtual calls through a Core global interface pointer in a UE1 DLL and show their pushed arguments.

python -I tools/reflauncher/inspect/callsites.py <dll> <GlobalMangledOrPlain> [maxPerSlot]
  e.g. callsites.py HP1/System/Engine.dll GConfig 5

The global is resolved either as a local export (Core.dll: ?GConfig@@3PAVFConfigCache@@A) or as an import
(other DLLs). A linear capstone sweep of the code section finds `call [reg+off]` whose vtable register was
loaded (within the previous ~12 instructions) from the global. Pushes since the previous call are printed
(first printed = last argument), with UTF-16/ASCII string literals annotated. Heuristic, but call sites of
the MSVC6 code in these DLLs follow the `mov ecx,[G]; mov eax,[ecx]; push..; call [eax+N]` pattern.
"""
import re, sys, collections, pefile, capstone
sys.stdout.reconfigure(encoding="utf-8", errors="replace")
pe = pefile.PE(sys.argv[1]); base = pe.OPTIONAL_HEADER.ImageBase
g = sys.argv[2]; mx = int(sys.argv[3]) if len(sys.argv) > 3 else 5
addrs = set()
for s in getattr(pe, "DIRECTORY_ENTRY_EXPORT", None).symbols if hasattr(pe, "DIRECTORY_ENTRY_EXPORT") else []:
    if s.name and re.fullmatch(r"\?" + g + r"@@3.*", s.name.decode()): addrs.add(("direct", base + s.address))
for imp in getattr(pe, "DIRECTORY_ENTRY_IMPORT", []):
    for i in imp.imports:
        if i.name and re.fullmatch(r"\?" + g + r"@@3.*", i.name.decode()): addrs.add(("import", i.address))
if not addrs: sys.exit("global not found")
def strat(va):
    try: d = pe.get_data(va - base, 120)
    except Exception: return None
    if len(d) > 4 and d[1] == 0 and 32 <= d[0] < 127:
        return "L" + repr(d.decode("utf-16le", "ignore").split("\x00")[0])
    if d and 32 <= d[0] < 127:
        s = d.split(b"\x00")[0].decode("latin-1")
        if len(s) >= 3: return repr(s)
    return None
text = [s for s in pe.sections if s.Name.startswith(b".text")][0]
md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
md.skipdata = True
ins = list(md.disasm(text.get_data(), base + text.VirtualAddress))
gaddrs = {a for _, a in addrs}; imports = {a for k, a in addrs if k == "import"}
res = collections.defaultdict(list)
for i, x in enumerate(ins):
    m = re.fullmatch(r"dword ptr \[(e[a-ds][xip]|e[sd]i)(?: \+ (0x[0-9a-f]+))?\]", x.op_str)
    if x.mnemonic != "call" or not m: continue
    reg, off = m.group(1), int(m.group(2) or "0", 16)
    # walk back: find "mov reg, dword ptr [X]" (vptr load) then X loaded from global
    win = ins[max(0, i - 14):i]
    tainted = None
    for y in win:
        ops = y.op_str
        mm = re.fullmatch(r"(e\w\w), dword ptr \[(0x[0-9a-f]+)\]", ops)
        if y.mnemonic == "mov" and mm and int(mm.group(2), 16) in gaddrs:
            tainted = {mm.group(1): ("obj" if int(mm.group(2), 16) not in imports else "imp")}
            continue
        if tainted is None: continue
        mm = re.fullmatch(r"(e\w\w), dword ptr \[(e\w\w)\]", ops)
        if y.mnemonic == "mov" and mm and mm.group(2) in tainted:
            st = tainted[mm.group(2)]
            nst = {"imp": "obj", "obj": "vt"}.get(st)
            tainted[mm.group(1)] = nst
            continue
        mm = re.fullmatch(r"(e\w\w), (e\w\w)", ops)
        if y.mnemonic == "mov" and mm and mm.group(2) in tainted:
            tainted[mm.group(1)] = tainted[mm.group(2)]
    if not tainted or tainted.get(reg) != "vt": continue
    pushes = []
    for y in reversed(win):
        if y.mnemonic == "call": break
        if y.mnemonic == "push":
            s = ""
            for h in re.findall(r"0x[0-9a-f]{7,8}", y.op_str):
                t = strat(int(h, 16))
                if t: s = t
            pushes.append(s or y.op_str)
    res[off].append((x.address - base, pushes))
for off in sorted(res):
    print(f"+{off:#04x} slot {off//4}: {len(res[off])} sites")
    for a, p in res[off][:mx]:
        print(f"    {a:#08x} args={p}")
