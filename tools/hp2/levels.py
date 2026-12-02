"""HP2 level dump: actors per map, LevelInfo, BSP/lightmap stats, music, cutscenes, map graph.

python -I tools/hp2/levels.py <Maps_dir> <out_dir>

Outputs (out_dir):
  <map>_actors.csv          every actor in ULevel.Actors: name, class, Location, Rotation, Tag, Event,
                            destination-ish props, all props as JSON
  levels_summary.csv        per map: version, LevelInfo Title/Author/Song, actor count, BSP/lightmap stats
  class_histogram.csv       map x class counts
  transitions.csv           every string/name property whose value names another map (map graph edges)
  music.csv                 every Song/music reference per map
  cutscenes/<map>/<actor>.txt   CutScene actor scripts (aThreadScripts) + FileName
  levels.json               everything above in one file
"""
from __future__ import annotations

import collections
import csv
import json
import os
import sys

sys.path.insert(0, os.path.dirname(__file__))
import fork_b_model as fm  # noqa: E402
import fork_b_props as fp  # noqa: E402
import upkg  # noqa: E402

DEST_KEYS = ("NewMapName", "PreviousLevelName", "URL", "LevelName", "MapName", "NextLevel", "DestMap",
             "FileName", "Song", "NextMap")


def main(argv):
    maps_dir, out = argv[1], argv[2]
    os.makedirs(os.path.join(out, "cutscenes"), exist_ok=True)
    maps = sorted(f for f in os.listdir(maps_dir) if f.lower().endswith(".unr"))
    map_names = {os.path.splitext(m)[0].lower(): os.path.splitext(m)[0] for m in maps}
    summary, hist, edges, music, alljs = [], {}, [], [], {}
    for mf in maps:
        mname = os.path.splitext(mf)[0]
        pkg = upkg.load(os.path.join(maps_dir, mf))
        lvs = [e for e in pkg.exports if e.class_name == "Level"]
        lv = lvs[0]
        L = fm.read_level(pkg, lv)
        model = fm.read_model(pkg, pkg.exports[L["model"] - 1]) if L["model"] > 0 else {}
        rows = []
        prop_fail = 0
        stack_count = 0
        for ref in L["actors"]:
            if ref <= 0:
                continue
            e = pkg.exports[ref - 1]
            if e.flags & upkg.RF_HAS_STACK:
                stack_count += 1
            try:
                props, end = fp.read_props(pkg, e)
            except Exception as ex:
                props, end = {"<error>": str(ex)}, -1
                prop_fail += 1
            rows.append((e, props))
        hist[mname] = collections.Counter(e.class_name for e, _ in rows)
        li = next((p for e, p in rows if e.class_name == "LevelInfo"), {})
        with open(os.path.join(out, f"{mname}_actors.csv"), "w", newline="", encoding="utf-8") as f:
            w = csv.writer(f)
            w.writerow(["name", "class", "Location", "Rotation", "Tag", "Event", "dest", "props"])
            for e, p in rows:
                dest = {k: v for k, v in p.items() if k.split("[")[0] in DEST_KEYS}
                small = {k: v for k, v in p.items() if k not in ("aThreadScripts",)}
                w.writerow([e.name, e.class_name, p.get("Location"), p.get("Rotation"), p.get("Tag"),
                            p.get("Event"), json.dumps(dest) if dest else "", json.dumps(small, default=str)])
        for e, p in rows:
            for k, v in p.items():
                if not isinstance(v, str):
                    continue
                base = os.path.splitext(v.split("#")[0].split("?")[0])[0].lower()
                if base in map_names and base != mname.lower():
                    edges.append([mname, e.name, e.class_name, k, map_names[base], p.get("Tag"), p.get("Event")])
                if "song" in k.lower() or "music" in k.lower():
                    music.append([mname, e.name, e.class_name, k, v])
            if e.class_name == "CutScene" or "aThreadScripts" in p:
                d = os.path.join(out, "cutscenes", mname)
                os.makedirs(d, exist_ok=True)
                with open(os.path.join(d, f"{e.name}.txt"), "w", encoding="utf-8", newline="\n") as f:
                    f.write(f"// FileName={p.get('FileName')} Tag={p.get('Tag')} "
                            f"bTriggerStarts={p.get('bTriggerStarts')} bBumpStarts={p.get('bBumpStarts')}\n")
                    f.write(str(p.get("aThreadScripts", "")).replace("\r\n", "\n"))
        s = {"map": mname, "version": pkg.version, "title": li.get("Title"), "author": li.get("Author"),
             "song": li.get("Song"), "actors": len(rows), "actor_slots": len(L["actors"]),
             "classes": len(hist[mname]), "hasstack_actors": stack_count, "prop_failures": prop_fail,
             "url_map": L["url"][2], **{f"bsp_{k}": v for k, v in model.items() if not k.startswith("polys")}}
        summary.append(s)
        alljs[mname] = {"summary": s, "levelinfo": li, "classes": dict(hist[mname])}
        print(f"{mname:22s} v{pkg.version} actors={len(rows):5d} classes={len(hist[mname]):3d} "
              f"title={li.get('Title')!r} model_ok={model.get('_ok')} lightmaps={model.get('lightmaps')} "
              f"propfail={prop_fail}")
    keys = list(summary[0].keys())
    for s in summary:
        for k in s:
            if k not in keys:
                keys.append(k)
    with open(os.path.join(out, "levels_summary.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, keys)
        w.writeheader()
        w.writerows(summary)
    allcls = sorted({c for h in hist.values() for c in h})
    with open(os.path.join(out, "class_histogram.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["class", "total"] + [os.path.splitext(m)[0] for m in maps])
        rows_ = [[c, sum(h[c] for h in hist.values())] + [hist[os.path.splitext(m)[0]][c] for m in maps]
                 for c in allcls]
        rows_.sort(key=lambda r_: -r_[1])
        w.writerows(rows_)
    with open(os.path.join(out, "transitions.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["from_map", "actor", "class", "property", "to_map", "Tag", "Event"])
        w.writerows(edges)
    with open(os.path.join(out, "music.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["map", "actor", "class", "property", "value"])
        w.writerows(music)
    with open(os.path.join(out, "levels.json"), "w", encoding="utf-8") as f:
        json.dump(alljs, f, indent=1, default=str)
    print(f"{len(maps)} maps, {sum(s['actors'] for s in summary)} actors, {len(edges)} map-reference edges, "
          f"model ok on {sum(1 for s in summary if s.get('bsp__ok'))}")


if __name__ == "__main__":
    main(sys.argv)
