# M4.0 map smoke traces: per-map summary of work\ref\hp1\traces\m4_0\<map>.csv / _events.csv (LOCAL RESEARCH TOOL;
# reads and writes work\ref\hp1\ only). Writes _summary.tsv (one line per map) and <map>_digest.txt (actors that
# moved / changed state / animation, spawns, destroys, sounds heard, cut-scenes, level changes).
# Usage: python -I tools\reflauncher\scripts\m4_summary.py [map ...]
import csv, os, sys
from collections import Counter, defaultdict
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_smoke as S

OUT = S.OUT


def summarize(mp, rec):
    t, e = os.path.join(OUT, mp + ".csv"), os.path.join(OUT, mp + "_events.csv")
    if not os.path.exists(t):
        return None, []
    first = {}
    vals = defaultdict(lambda: defaultdict(set))   # actor -> column -> values
    cls = {}
    rows = 0
    with open(t, encoding="utf-8") as f:
        r = csv.reader(f)
        h = next(r)
        ix = {k: i for i, k in enumerate(h)}
        for row in r:
            rows += 1
            a = row[3]
            cls[a] = row[ix["@Class"]]
            first.setdefault(a, int(row[0]))
            v = vals[a]
            v["loc"].add((row[ix["Location.X"]], row[ix["Location.Y"]], row[ix["Location.Z"]]))
            v["rot"].add((row[ix["Rotation.Pitch"]], row[ix["Rotation.Yaw"]], row[ix["Rotation.Roll"]]))
            v["state"].add(row[ix["@State"]])
            v["anim"].add(row[ix["AnimSequence"]])
            v["phys"].add(row[ix["Physics"]])
            v["hidden"].add(row[ix["bHidden"]])
            v["key"].add(row[ix["KeyNum"]])
    at1 = [a for a, f0 in first.items() if f0 == 1]
    changing = {cls[a] for a, v in vals.items() if any(len(x) > 1 for x in v.values())}
    moved = Counter(cls[a] for a, v in vals.items() if len(v["loc"]) > 1)
    turned = Counter(cls[a] for a, v in vals.items() if len(v["rot"]) > 1)
    stated = Counter(cls[a] for a, v in vals.items() if len(v["state"]) > 1)
    animd = Counter(cls[a] for a, v in vals.items() if len(v["anim"]) > 1)
    keyd = Counter(cls[a] for a, v in vals.items() if len(v["key"]) > 1)
    ev = Counter()
    spawns, destroys, hears, levels, cuts, notes = Counter(), Counter(), Counter(), [], [], []
    hud_mode = "-"
    player = "-"
    if os.path.exists(e):
        with open(e, encoding="utf-8") as f:
            r = csv.reader(f)
            next(r)
            for row in r:
                fr, kind, actor, klass, key, value = row[0], row[2], row[3], row[4], row[5], row[6]
                ev[kind] += 1
                if kind == "spawn":
                    spawns[klass] += 1
                elif kind == "destroy":
                    destroys[klass] += 1
                elif kind == "hear":
                    hears[key] += 1
                elif kind == "level":
                    levels.append(f"{fr}:{key}")
                elif kind in ("init", "set") and klass == "CutScene" and key == "bPlaying" and value == "True":
                    cuts.append(f"{actor}@{fr}")
                elif kind in ("init", "set") and key == "bCutSceneMode":
                    hud_mode = f"{value}@{fr}"
                if kind == "input":
                    notes.append(f"input {key} {value}@{fr}")
    pl = [a for a in at1 if cls[a].lower() in ("harry", "broomharry", "invisibleharry", "harryl502")] or \
         [a for a in at1 if "harry" in cls[a].lower() and "base" not in cls[a].lower()]
    if pl:
        player = f"{pl[0]}({cls[pl[0]]})"
    top = lambda c: ";".join(f"{k}:{n}" for k, n in c.most_common())
    line = [mp, rec.get("identical", "-"), rec.get("exit", "-"), str(len(at1)), str(len(set(cls.values()))), str(rows),
            str(sum(moved.values())), str(sum(stated.values())), str(sum(animd.values())), str(ev["spawn"]),
            str(ev["destroy"]), str(ev["playsound"]), str(ev["hear"]), str(len(cuts)), hud_mode,
            ";".join(levels) or "-", player]
    dg = [f"# {mp}: 600 ticks from map load (seed 1, no input); identical twice: {rec.get('identical', '-')}, "
          f"exit codes {rec.get('exit', '-')}",
          f"actors at tick 1: {len(at1)} ({len(set(cls.values()))} classes); trace rows {rows}; player {player}",
          f"moved (Location changed): {top(moved) or '-'}",
          f"rotated: {top(turned) or '-'}",
          f"state changed: {top(stated) or '-'}",
          f"AnimSequence changed: {top(animd) or '-'}",
          f"Mover KeyNum changed: {top(keyd) or '-'}",
          f"spawned: {top(spawns) or '-'}",
          f"destroyed: {top(destroys) or '-'}",
          f"heard: {top(hears) or '-'}",
          f"cut-scenes playing: {', '.join(cuts) or '-'}; HPHud.bCutSceneMode last: {hud_mode}",
          f"level changes: {', '.join(levels) or '-'}",
          f"event rows: {dict(ev)}"]
    open(os.path.join(OUT, mp + "_digest.txt"), "w", encoding="utf-8", newline="\n").write("\n".join(dg) + "\n")
    return line, changing


def main():
    recs = {}
    tsv = os.path.join(OUT, "_record.tsv")
    if os.path.exists(tsv):
        for r in csv.DictReader(open(tsv, encoding="utf-8"), delimiter="\t"):
            recs[r["map"]] = r
    names = sys.argv[1:] or S.MAPS
    lines = []
    changing = {}
    for mp in names:
        line, ch = summarize(mp, recs.get(mp, {}))
        if line:
            lines.append(line)
            for c in ch:
                changing.setdefault(c, []).append(mp)
            print("\t".join(line), flush=True)
    if not sys.argv[1:]:
        with open(os.path.join(OUT, "_summary.tsv"), "w", encoding="utf-8", newline="\n") as f:
            f.write("map\tidentical\texit\tactors\tclasses\ttrace_rows\tmoved\tstate_changed\tanim_changed\tspawn\t"
                    "destroy\tplaysound\thear\tcutscenes\tbCutSceneMode_last\tlevel_change\tplayer\n")
            for l in lines:
                f.write("\t".join(l) + "\n")
        # classes with at least one actor whose Location/Rotation/Physics/@State/AnimSequence/bHidden/KeyNum changed
        with open(os.path.join(OUT, "_changing_classes.tsv"), "w", encoding="utf-8", newline="\n") as f:
            f.write("class\tmaps\tmap_list\n")
            for c, m in sorted(changing.items(), key=lambda x: (-len(x[1]), x[0])):
                f.write(f"{c}\t{len(m)}\t{','.join(m)}\n")


if __name__ == "__main__":
    main()
