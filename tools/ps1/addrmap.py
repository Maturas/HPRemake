"""P1.2: HP1 PS1 -> HP2 PS1 address map from the Ghidra decompiles (no game data copied).

Pairs every opcode handler of EURO1.GAM (HP1) with the handler of the same opcode in HP2's EURO1.GAM, compares the
decompiled bodies with every hex constant / DAT_ / FUN_ / string symbol replaced by a placeholder, and where the
token streams are equal, pairs the constants position by position. Paired FUN_ addresses are compared the same way
(breadth first), which spreads the map into the native code the handlers call.

Output: work/hp2_ps1/addrmap.tsv  (hp1 \t hp2 \t kind \t votes \t conflicts), plus a per-op report
work/hp2_ps1/opdiff.tsv (op \t hp1 handler \t hp2 handler \t same-shape | changed | new).

usage: python -I tools/ps1/addrmap.py <repo>/work
"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import os, re, sys
from collections import defaultdict, Counter

TOK = re.compile(r"(?:_?DAT|FUN|PTR_FUN|LAB|switchD|caseD|code_r0x)_[0-9a-fA-F]{5,8}\w*|s_\w+?_[0-9a-f]{8}|0x[0-9a-fA-F]+|\d+|[A-Za-z_]\w*|\S")
ADDR = re.compile(r"(?:_?DAT|FUN|PTR_FUN|s_\w+?)_([0-9a-fA-F]{8})$|^0x([0-9a-fA-F]{5,8})$")


def load(work, game):
    base = os.path.join(work, game, "ghidra", "decomp", "EURO1")
    files = {}
    for line in open(os.path.join(base, "index.tsv"), encoding="utf-8").read().splitlines()[1:]:
        c = line.split("\t")
        if len(c) >= 6:
            files[int(c[1], 16)] = os.path.join(base, c[5])
    ops = {}
    for line in open(os.path.join(work, game, "asl_opcodes.tsv"), encoding="utf-8").read().splitlines()[1:]:
        c = line.split("\t")
        ops[int(c[0], 16)] = int(c[1], 16)
    return files, ops


def tokens(path):
    try:
        src = open(path, encoding="utf-8", errors="replace").read()
    except OSError:
        return None
    body = src[src.find("{"):] if "{" in src else src
    out = []
    for t in TOK.findall(body):
        m = ADDR.match(t)
        if m:
            a = int(m.group(1) or m.group(2), 16)
            kind = "fun" if t.startswith(("FUN", "PTR_FUN")) else "str" if t.startswith("s_") else "dat"
            if kind == "dat" and t.startswith("0x") and not (0x10000 <= a < 0x200000):
                out.append(("lit", t))       # plain numbers stay literal
                continue
            out.append((kind, a))
        elif re.match(r"(?:LAB|switchD|caseD|code_r0x)_", t):
            out.append(("lab", None))
        else:
            out.append(("lit", t))
    return out


LOCAL = re.compile(r"^(?:[a-z]+Var\d+|[a-zA-Z]*Stack_?\w*|local_\w+|param_\d+|in_\w+|unaff_\w+|extraout_\w+|stack0x\w+|[a-z]+_stack\w*)$")


def shape(toks):
    names, out = {}, []
    for k, v in toks:
        if k in ("fun", "dat", "str"):
            out.append((k, None))
        elif k == "lit" and isinstance(v, str) and LOCAL.match(v):
            out.append(("var", names.setdefault(v, len(names))))
        elif k == "lit" and isinstance(v, str) and re.match(r"^(?:0x)?[0-9a-fA-F]+$", v):
            out.append(("num", None))   # small constants (struct offsets) may differ between the games: compared loosely
        else:
            out.append((k, v))
    return out


def main(work):
    f1, ops1 = load(work, "hp1_ps1")
    f2, ops2 = load(work, "hp2_ps1")
    votes = defaultdict(Counter)
    opdiff = []
    queue, seen = [], set()
    for op in sorted(set(ops1) | set(ops2)):
        if op not in ops1 or op not in ops2:
            opdiff.append((op, ops1.get(op), ops2.get(op), "new"))
            continue
        queue.append((ops1[op], ops2[op], op))
    while queue:
        a1, a2, op = queue.pop(0)
        if (a1, a2) in seen:
            continue
        seen.add((a1, a2))
        t1, t2 = tokens(f1.get(a1, "")), tokens(f2.get(a2, ""))
        same = t1 is not None and t2 is not None and shape(t1) == shape(t2)
        if op is not None:
            opdiff.append((op, a1, a2, "same-shape" if same else "changed"))
        if not same:
            continue
        for (k1, v1), (k2, v2) in zip(t1, t2):
            if k1 in ("fun", "dat", "str") and v1 is not None:
                votes[(v1, k1)][v2] += 1
                if k1 == "fun" and v1 in f1 and v2 in f2:
                    queue.append((v1, v2, None))
    out = os.path.join(work, "hp2_ps1")
    with open(os.path.join(out, "addrmap.tsv"), "w", encoding="utf-8") as fo:
        fo.write("hp1\thp2\tkind\tvotes\tconflicts\n")
        for (a1, k), c in sorted(votes.items()):
            best, n = c.most_common(1)[0]
            fo.write(f"0x{a1:X}\t0x{best:X}\t{k}\t{n}\t{sum(c.values()) - n}\n")
    with open(os.path.join(out, "opdiff.tsv"), "w", encoding="utf-8") as fo:
        fo.write("op\thp1\thp2\tstate\n")
        for op, a1, a2, st in sorted(opdiff):
            fo.write(f"0x{op:03X}\t{'' if a1 is None else hex(a1)}\t{'' if a2 is None else hex(a2)}\t{st}\n")
    print(len(votes), "addresses paired;", Counter(s for *_, s in opdiff))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "work")
