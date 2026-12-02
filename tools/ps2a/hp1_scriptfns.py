"""hp1_scriptfns.py <SLES_520.55> <out.tsv> - list the native script-command bindings of HP1 PS2.
The function at SLES_520.55!0x289020 (RegisterScriptFn(name, handler, nargs, argtypes...)) is called 370 times
from one registration routine (0x291a3c..0x294658). For every `jal 0x289020` this tracks the last lui/addiu pair
written to $a0 (name) and $a1 (handler) and $a2 (arg count) in the preceding instructions of the same block."""
import struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from mips import Elf
import capstone
e = Elf(sys.argv[1]); md = capstone.Cs(capstone.CS_ARCH_MIPS, capstone.CS_MODE_MIPS64 + capstone.CS_MODE_LITTLE_ENDIAN)
start, end = 0x291900, 0x294700
code = e.read(start, end - start)
reg = {}; rows = []
insns = []
for off in range(0, len(code), 4):                     # word by word: capstone stops at R5900-only opcodes
    got = list(md.disasm(code[off:off + 4], start + off))
    if got: insns.append(got[0])
    else: insns.append(type('Bad', (), {'mnemonic': '.word', 'op_str': '', 'address': start + off})())
for i, ins in enumerate(insns):
    ops = [o.strip() for o in ins.op_str.split(',')]
    m = ins.mnemonic
    if m == 'lui': reg[ops[0]] = int(ops[1], 0) << 16
    elif m == 'addiu' and ops[1] in reg and ops[0] == ops[1]: reg[ops[0]] = (reg[ops[0]] + int(ops[2], 0)) & 0xffffffff
    elif m == 'addiu' and ops[1] == '$zero': reg[ops[0]] = int(ops[2], 0)
    elif m == 'move' and ops[1] == '$zero': reg[ops[0]] = 0
    if m == 'jal' and int(ops[0], 0) == 0x289020:
        # delay slot executes before the call
        d = insns[i + 1]; dops = [o.strip() for o in d.op_str.split(',')]
        if d.mnemonic == 'addiu' and dops[1] == '$zero': reg[dops[0]] = int(dops[2], 0)
        elif d.mnemonic == 'move' and dops[1] == '$zero': reg[dops[0]] = 0
        elif d.mnemonic == 'addiu' and dops[1] in reg and dops[0] == dops[1]: reg[dops[0]] = (reg[dops[0]] + int(dops[2], 0)) & 0xffffffff
        a0 = reg.get('$a0'); name = e.read(a0, 48).split(b'\0')[0].decode('latin1') if a0 else '?'
        rows.append((name, reg.get('$a1', 0), reg.get('$a2', -1), ins.address))
with open(sys.argv[2], 'w') as w:
    w.write('name\thandler\tnargs\tcall_site\n')
    for n, h, a, s in rows: w.write('%s\t0x%06x\t%d\t0x%06x\n' % (n, h, a, s))
print(len(rows), 'bindings;', len({r[1] for r in rows}), 'distinct handlers')
