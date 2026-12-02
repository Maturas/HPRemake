# M4.0 level flow (static part): every map exit in work\convert\hp1\levels\transitions.csv, the chain of actors that
# fires it (from the converted actors: Event properties, other name properties such as TriggerToSendWhenDone /
# OutEvents, cut-scene "TRIGGER x" lines, cut-scene start flags, script classes' TriggerEvent('x') literals), the
# target resolved to a map file, and the play-order successor (Dobby.int). LOCAL RESEARCH TOOL; reads derived data
# under work\ and the installed HP1\System\Dobby.int + script source text under work\hp1\src (read-only); writes
# work\ref\hp1\traces\m4_0\level_flow_static.tsv. Prints class/actor/map names only.
# Usage: python -I tools\reflauncher\scripts\m4_levelflow.py
import csv, json, os, re, sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
LEV = os.path.join(ROOT, "work", "convert", "hp1", "levels")
SRC = os.path.join(ROOT, "work", "hp1", "src")
OUT = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m4_0")


def play_order():
    idx = {}
    for line in open(os.path.join(ROOT, "HP1", "System", "Dobby.int"), encoding="latin-1"):
        m = re.match(r"\s*n_(\w+)\s*=\s*(\d+)", line)
        if m:
            idx[m.group(1).lower()] = int(m.group(2))
    return idx


def map_files():
    return {os.path.splitext(f)[0].lower(): os.path.splitext(f)[0]
            for f in os.listdir(os.path.join(ROOT, "HP1", "Maps")) if f.lower().endswith(".unr")}


def script_events():
    """class (lower) -> (superclass lower, set of names passed as TriggerEvent('x') literals)."""
    cls = {}
    for dp, _, fs in os.walk(SRC):
        for f in fs:
            if not f.lower().endswith(".uc"):
                continue
            t = open(os.path.join(dp, f), encoding="latin-1").read()
            m = re.search(r"^\s*class\s+(\w+)\s+extends\s+(\w+)", t, re.M | re.I)
            if not m:
                continue
            ev = set(x.lower() for x in re.findall(r"TriggerEvent\s*\(\s*'(\w+)'", t, re.I))
            cls[m.group(1).lower()] = (m.group(2).lower(), ev)
    return cls


def chain_of(cls, c):
    seen = []
    while c in cls and c not in seen:
        seen.append(c)
        c = cls[c][0]
    return seen


def cut_starts(p):
    """CutScene start flags (HPBase.CutScene defaults: bTouchStarts and bTriggerStarts True, bLevelLoadStarts False)."""
    d = {"bLevelLoadStarts": False, "bTouchStarts": True, "bTriggerStarts": True}
    return [f for f, v in d.items() if p.get(f, v) is True]


def target_name(t, files):
    t = t.strip().split("?")[0].split("#")[0]
    if t.lower().startswith("storybook"):
        return t
    b = os.path.splitext(t)[0].lower()
    return files.get(b, "MISSING:" + t)


def main():
    order = play_order()
    files = map_files()
    seq = sorted((v, k) for k, v in order.items() if v < 40)
    nxt = {seq[i][1]: files.get(seq[i + 1][1], seq[i + 1][1]) for i in range(len(seq) - 1)}
    nxt["snapes_office"] = "startup"
    cls = script_events()
    trans = list(csv.DictReader(open(os.path.join(LEV, "transitions.csv"), encoding="utf-8")))
    cache = {}

    def actors(mp):
        if mp not in cache:
            cache[mp] = json.load(open(os.path.join(LEV, mp, "actors.json"), encoding="utf-8"))["actors"]
        return cache[mp]

    def sources(mp, tag, depth=0, seen=None):
        """Who fires `tag` in map mp, as a list of strings (recursive up to 3 levels)."""
        seen = seen or set()
        if depth > 3 or tag.lower() in seen or tag.lower() in ("none", ""):
            return []
        seen = seen | {tag.lower()}
        out = []
        for a in actors(mp):
            p = a.get("props", {})
            hits = []
            if a.get("event", "None").lower() == tag.lower():
                hits.append("Event")
            for k, v in p.items():
                if k in ("Tag", "Event") or not isinstance(v, str):
                    continue
                if v.lower() == tag.lower():
                    hits.append(k)
                elif re.match(r"(?i)\s*trigger\s+" + re.escape(tag) + r"\s*$", v):
                    hits.append(k + "=TRIGGER")
            for c in chain_of(cls, a["class"].lower()):
                if tag.lower() in cls[c][1]:
                    hits.append(f"script {c}.TriggerEvent")
                    break
            if not hits:
                continue
            s = f"{a['name']}({a['class']}:{'+'.join(hits)}"
            starts = []
            if a["class"].lower() == "cutscene" or "cutscene" in chain_of(cls, a["class"].lower()):
                starts = cut_starts(p)
            if starts:
                s += ";" + ",".join(starts)
            s += ")"
            up = sources(mp, a.get("tag", "None"), depth + 1, seen) if a.get("tag") else []
            if up:
                s += " <- [" + " | ".join(up) + "]"
            out.append(s)
        return out

    rows = []
    for t in trans:
        mp = t["map"]
        exp = nxt.get(mp.lower(), "-")
        tgt = target_name(t["target"], files)
        kind = t["kind"]
        if kind == "TriggerGotoStoryBook":
            m = re.search(r"send=(\w+)", t["extra"])
            send = m.group(1) if m else "None"
            # the storybook page sends TriggerToSendWhenDone when closed; resolve to the TriggerChangeLevel it fires
            follow = [x for x in trans if x["map"] == mp and x["tag"].lower() == send.lower()]
            tgt2 = target_name(follow[0]["target"], files) if follow else "-"
            tgt = f"{t['target']} -> {send} -> {tgt2}"
            match = "yes" if tgt2.lower() == exp.lower() else ("league" if mp.lower().startswith("quid_") else "NO")
        else:
            match = "yes" if tgt.lower() == exp.lower() else ("league" if mp.lower().startswith("quid_") else "NO")
        src = sources(mp, t["tag"])
        # a cut-scene exit also starts by its own flags
        a = next((x for x in actors(mp) if x["name"] == t["actor"]), None)
        own = []
        if a:
            if a["class"] == "CutScene":
                own += cut_starts(a.get("props", {}))
            if a["class"] in ("TriggerChangeLevel", "TriggerGotoStoryBook"):
                own.append("touch" if a.get("props", {}).get("bCollideActors", True) else "no-touch(bCollideActors=False)")
        rows.append([mp, str(order.get(mp.lower(), "-")), t["actor"], kind, t["tag"], ",".join(own) or "-", tgt, exp,
                     match, " | ".join(src) or "-"])
    os.makedirs(OUT, exist_ok=True)
    p = os.path.join(OUT, "level_flow_static.tsv")
    with open(p, "w", encoding="utf-8", newline="\n") as f:
        f.write("map\tindex\texit_actor\tkind\ttag\tstarts\ttarget\tplay_order_next\tmatch\tfired_by\n")
        for r in sorted(rows, key=lambda r: (int(r[1]) if r[1] != "-" else 99, r[2])):
            f.write("\t".join(r) + "\n")
    # maps without any exit
    have = {r[0].lower() for r in rows}
    for k, v in sorted(order.items(), key=lambda x: x[1]):
        if k not in have:
            print("no exit:", files.get(k, k))
    print(p)


if __name__ == "__main__":
    main()
