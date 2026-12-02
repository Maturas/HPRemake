# Digest of the M3 golden traces (LOCAL RESEARCH TOOL): for every <name>_events.csv in work\ref\hp1\traces\m3 writes
# <name>_digest.txt - the beat timeline (cutscene threads, subtitles, sounds heard, states, spawns, counters) with the
# per-tick noise left out - and prints a few headline numbers per trace. Usage:
#   python -I tools\reflauncher\scripts\m3_summary.py [name ...]
import csv, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from m3_common import M3

NOISY_KEYS = ("fNextActionTime", "fCutSceneBoarderOffset", "FlashFog", "ConstantGlowFog", "PercentMusicVolume",
              "WandX", "WandY", "TimeDrawn", "TotalDrawnTime", "fCountdownTime", "fDist", "Location", "Velocity",
              "TargetPitch", "TargetYaw", "DrawnPoints")
NOISY_SOUNDS = ("FootSteps",)


def keep(r):
    k = r["kind"]
    if k in ("init", "present"):
        return False
    if k == "input" and r["key"] == "mousehold":
        return False
    if k in ("playsound", "hear", "stopsound") and any(s in r["key"] for s in NOISY_SOUNDS):
        return False
    if k == "playsound":       # the "hear" row carries the parameters; keep calls that were not heard
        return False
    if k in ("set",) and any(r["key"].startswith(n) or r["key"].endswith(n) for n in NOISY_KEYS):
        return False
    return True


def digest(name):
    path = os.path.join(M3, name + "_events.csv")
    rows = list(csv.DictReader(open(path, encoding="utf-8")))
    heard = {(r["frame"], r["actor"], r["key"]) for r in rows if r["kind"] == "hear"}
    out = []
    for r in rows:
        if r["kind"] == "playsound" and (r["frame"], r["actor"], r["key"]) not in heard and \
                not any(s in r["key"] for s in NOISY_SOUNDS):
            out.append(f"{r['frame']:>6} playsound(unheard) {r['actor']} {r['key']} {r['value']}")
            continue
        if not keep(r):
            continue
        v = r["value"] if len(r["value"]) < 160 else r["value"][:157] + "..."
        out.append(f"{r['frame']:>6} {r['kind']:<9} {r['actor']} {r['key']} {v}")
    with open(os.path.join(M3, name + "_digest.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    kinds = {}
    for r in rows:
        kinds[r["kind"]] = kinds.get(r["kind"], 0) + 1
    subs = [(r["frame"], r["value"]) for r in rows if r["key"] == "curIconMessage.message" and r["kind"] == "set"]
    print(f"{name}: {len(rows)} events {kinds}; {len(subs)} subtitles; digest {len(out)} lines")


def main():
    names = sys.argv[1:] or sorted(f[:-len("_events.csv")] for f in os.listdir(M3) if f.endswith("_events.csv"))
    for n in names:
        digest(n)


if __name__ == "__main__":
    main()
