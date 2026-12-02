"""P1.3 (p1next): compare two P1Batch.Survey logs (e.g. geo2 vs geo3): per map, the camera strat's zone, whether the
visibility was bypassed (camera outside every zone), whether the player is in view, the eye-player distance and whether
the player moved between the survey frames.

  python -I survey_compare.py <old survey.log> <new survey.log>
"""
import re
import sys

LINE = re.compile(r"P1 survey: (\w+) (\S+) frame (\d+) portals (\w+) .*?camZone (\d+) .*?cam (-?\d+),(-?\d+),(-?\d+) .*?"
                  r"player (none|(-?\d+),(-?\d+),(-?\d+)) (?:inView (\w+) .*?dist ([\d,]+)m)?")


def load(path):
    out = {}
    for line in open(path, encoding="utf-8", errors="replace"):
        m = LINE.search(line)
        if not m:
            continue
        wad, frame = m.group(2), int(m.group(3))
        player = None if m.group(9) == "none" else (int(m.group(10)), int(m.group(11)), int(m.group(12)))
        out[(wad, frame)] = dict(mode=m.group(4), zone=int(m.group(5)), player=player,
                                 inview=m.group(13) == "True", dist=float((m.group(14) or "0").replace(",", ".")))
    return out


def summary(d):
    wads = sorted({w for w, _ in d})
    bypass = sum(1 for (w, f), v in d.items() if v["mode"] == "bypassed" or v["zone"] == 0)
    inview = sum(1 for v in d.values() if v["inview"])
    moved = 0
    for w in wads:
        a, b = d.get((w, 120)), d.get((w, 400))
        if a and b and a["player"] and b["player"] and a["player"] != b["player"]:
            moved += 1
    return wads, bypass, inview, moved


old, new = load(sys.argv[1]), load(sys.argv[2])
for name, d in (("old", old), ("new", new)):
    wads, bypass, inview, moved = summary(d)
    print(f"{name}: maps {len(wads)}, frames {len(d)}, camera outside zones {bypass}, player in view {inview}, "
          f"player moved 120->400 in {moved} maps")
print("changed camera-zone state:")
for k in sorted(set(old) & set(new)):
    o, n = old[k], new[k]
    if (o["zone"] == 0) != (n["zone"] == 0) or o["inview"] != n["inview"]:
        print(f"  {k[0]} f{k[1]}: zone {o['zone']}->{n['zone']} inView {o['inview']}->{n['inview']} dist {o['dist']}->{n['dist']}")
