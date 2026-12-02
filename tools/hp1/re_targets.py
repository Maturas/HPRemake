"""List native RE targets (KnowWonder-specific or gameplay-critical Engine.dll functions) with RVAs and an
approximate size (distance to the next exported/known symbol start in .text).
Usage: python -I tools/hp1/re_targets.py [HP1_ROOT] [OUT_DIR]"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import os, re, sys, pefile, bisect
ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
PAT = re.compile(r"(phys\w+@A|stepUp@|\?Mount@|walkMove@|calcVelocity@|moveSmooth@|physicsRotation@|"
                 r"@USkeletalMesh@@|@UAnimation@@|@AAnimChannel@@|AnimEnd|PlayAnim@|LoopAnim@|GetAnim@|"
                 r"@UGesture@@|@AParticleFX@@|@UParticleList@@|@UParticle@@|@AWind@@|@UGameSaveInfo@@|"
                 r"@USoundContainer@@|@UImpactSoundSet@@|@AActorShadow|@ADecal@@|SaveGameSaveInfo|LoadGameSaveInfo|"
                 r"SaveObjectAsFile|LoadObjectAsFile|CreateTextureFrom|SaveGameExists|MP2|Serialize@USound@@|"
                 r"Serialize@UMusic@@|GetSoundDuration|execPlaySound|execPlayAnim|execLoopAnim|execFinishAnim|"
                 r"execCreateAnimChannel|execBone)")
rows = []
for dll in ("Engine.dll", "Render.dll", "Galaxy.dll", "Core.dll"):
    pe = pefile.PE(os.path.join(ROOT, "System", dll))
    raw = [(s.address, s.name.decode("latin-1")) for s in pe.DIRECTORY_ENTRY_EXPORT.symbols if s.name]
    text = [s for s in pe.sections if s.Name.startswith(b".text")][0]
    lo, hi = text.VirtualAddress, text.VirtualAddress + text.Misc_VirtualSize

    def follow(a):
        # incremental-linking thunk: E9 rel32 -> real body
        for _ in range(3):
            if not (lo <= a < hi):
                break
            b = pe.get_data(a, 5)
            if b[0] != 0xE9:
                break
            a = (a + 5 + int.from_bytes(b[1:5], "little", signed=True)) & 0xFFFFFFFF
        return a
    syms = sorted((follow(a), n) for a, n in raw)
    starts = sorted({a for a, n in syms if lo <= a < hi})
    for a, n in syms:
        if not PAT.search(n) or not (lo <= a < hi):
            continue
        i = bisect.bisect_right(starts, a)
        size = (starts[i] - a) if i < len(starts) else (hi - a)
        if n.startswith(("??_", "??0", "??1", "??2", "??4")):
            continue
        rows.append((dll, a, size, n))
with open(os.path.join(OUT, "re_targets.txt"), "w") as f:
    f.write("dll  rva  approx_size(bytes, upper bound)  symbol\n")
    for d, a, s, n in rows:
        f.write(f"{d:11s} {a:#09x} {s:7d}  {n}\n")
tot = sum(s for d, a, s, n in rows if s < 100000)
print(len(rows), "targets, approx bytes", tot)
