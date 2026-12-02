"""Dump every actor of every HP1 map (.unr) with decoded properties, plus per-map summaries.

Usage: python -I tools/hp1/levels.py [HP1_ROOT] [OUT_DIR]
Writes OUT/levels/<Map>.json (all non-brush actors with decoded props; brushes summarised),
OUT/levels/levels_summary.csv, OUT/levels/actor_class_by_map.csv, OUT/levels/transitions.txt
Actor object layout (v76, verified): FStateFrame {Node ci, StateNode ci, ProbeMask u64, LatentAction i32,
[Offset ci if Node != 0]} then tagged properties.
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import collections
import csv
import glob
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import defaults  # noqa: E402
import upkg  # noqa: E402

SKIP_BODY = {"Model", "Polys", "Level", "LevelSummary", "TextBuffer", "Package"}
KEY_PROPS = ("Location", "Rotation", "Tag", "Event", "AttachTag", "Group")


def main():
    root = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
    reg = defaults.Registry(root)
    odir = os.path.join(out, "levels")
    os.makedirs(odir, exist_ok=True)
    summary = []
    by_map = {}
    trans = []
    errors_total = 0
    for path in sorted(glob.glob(os.path.join(root, "Maps", "*.unr"))):
        mname = os.path.splitext(os.path.basename(path))[0]
        pkg = upkg.load(path)
        counts = collections.Counter(e.class_name for e in pkg.exports)
        actors = []
        nerr = 0
        level_info = {}
        summ = {}
        for e in pkg.exports:
            if e.class_name in SKIP_BODY or e.size <= 0:
                continue
            if not (e.flags & upkg.RF_HAS_STACK) and e.class_name not in ("LevelSummary",):
                continue
            r = upkg.object_body_start(pkg, e)
            try:
                tags = upkg.read_prop_tags(pkg, r, e.offset + e.size)
            except Exception as ex:
                nerr += 1
                actors.append(dict(name=e.name, cls=e.class_name, error=str(ex)))
                continue
            dec = reg.decode_tags(pkg, tags, e.class_name)
            props = {}
            for n, i, v, err in dec:
                if err:
                    nerr += 1
                props[n if i == 0 else f"{n}[{i}]"] = v
            a = dict(name=e.name, cls=e.class_name, props=props)
            if e.class_name in ("Brush",):
                # keep brushes compact: only CSG/flags/location
                a["props"] = {k: v for k, v in props.items() if k in ("CsgOper", "PolyFlags", "Location", "MainScale",
                                                                       "PostScale", "Rotation", "bColored", "Brush")}
            actors.append(a)
            if e.class_name == "LevelInfo":
                level_info = props
            if e.class_name in ("TriggerChangeLevel",) and "NewMapName" in props:
                trans.append(f"{mname}: {e.name} TriggerChangeLevel -> {props['NewMapName']}  tag={props.get('Tag')} "
                             f"event={props.get('Event')}")
            if e.class_name in ("Teleporter",) and props.get("URL"):
                trans.append(f"{mname}: {e.name} Teleporter URL={props['URL']}")
            if e.class_name == "TriggerGotoStoryBook":
                trans.append(f"{mname}: {e.name} TriggerGotoStoryBook idx={props.get('StoryBookIdx')} "
                             f"send={props.get('TriggerToSendWhenDone')}")
        for e in pkg.exports:
            if e.class_name == "LevelSummary":
                r = upkg.Reader(pkg.data, e.offset)
                tags = upkg.read_prop_tags(pkg, r, e.offset + e.size)
                summ = {n: v for n, i, v, err in reg.decode_tags(pkg, tags, "LevelSummary")}
        errors_total += nerr
        with open(os.path.join(odir, mname + ".json"), "w", encoding="utf-8") as f:
            json.dump(dict(map=mname, version=pkg.version, export_class_counts=dict(counts.most_common()),
                           level_info=level_info, level_summary=summ, actors=actors), f, indent=1, default=str)
        acls = collections.Counter(a["cls"] for a in actors)
        by_map[mname] = acls
        summary.append([mname, pkg.version, os.path.getsize(path), len(actors), counts.get("Brush", 0),
                        counts.get("Model", 0), counts.get("Polys", 0), counts.get("Light", 0),
                        counts.get("ZoneInfo", 0) + counts.get("SkyZoneInfo", 0) + counts.get("WarpZoneInfo", 0),
                        level_info.get("Title", ""), level_info.get("Song", ""), summ.get("Author", ""),
                        level_info.get("DefaultGameType", ""), nerr])
        print(f"{mname:22s} actors={len(actors):5d} errs={nerr} title={level_info.get('Title', '')!r}")
    with open(os.path.join(odir, "levels_summary.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["map", "version", "size", "actors(non-model)", "brushes", "models", "polys", "lights", "zones",
                    "title", "song", "author", "gametype", "decode_errors"])
        w.writerows(summary)
    allc = sorted({c for m in by_map.values() for c in m})
    with open(os.path.join(odir, "actor_class_by_map.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["class"] + list(by_map))
        for c in allc:
            w.writerow([c] + [by_map[m].get(c, 0) for m in by_map])
    with open(os.path.join(odir, "transitions.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(trans) + "\n")
    print("total decode errors", errors_total)


if __name__ == "__main__":
    main()
