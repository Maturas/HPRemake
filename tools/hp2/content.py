"""HP2 content map: maps (meaning/order), gameplay class categories with placements, cutscene
script vocabulary, dialog text <-> audio mapping.

python -I tools/hp2/content.py <install_root> <lang_root> <levels_out_dir> <out_dir>
  install_root   work/hp2/install
  lang_root      work/hp2/lang   (fre/ger/dut overlays)
  levels_out_dir work/hp2/levels (output of levels.py: class_histogram.csv, transitions.csv, *_actors.csv)
Outputs in out_dir: maps.csv, categories.csv, cutscene_vocab.csv, cutscene_files.csv,
                    dialog_audio.csv, dialog_summary.txt
"""
from __future__ import annotations

import collections
import csv
import json
import os
import re
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "upkg"))
import upkg  # noqa: E402

CATEGORY_ROOTS = [  # (category, root class) - first match wins, checked against the ancestor chain
    ("spell", "baseSpell"),
    ("boss", "baseBoss"),
    ("collectible-bean", "Jellybean"),
    ("collectible-card-bronze", "BronzeCards"),
    ("collectible-card-silver", "SilverCards"),
    ("collectible-card-gold", "Goldcards"),
    ("collectible-potion-ingredient", "PotionIngredients"),
    ("hud-status-item", "StatusItem"),
    ("hud-status-group", "StatusGroup"),
    ("hud-manager", "HudItemManager"),
    ("menu-page", "baseFEPage"),
    ("quidditch", "QuidditchPlayer"),
    ("npc-character", "Characters"),
    ("creature-enemy", "HChar"),
    ("spell-target-diffindo", "HDiffindo"),
    ("spell-target-flipendo", "HFlipendo"),
    ("spell-target-alohomora", "HAlohomora"),
    ("spawner", "GenericSpawner"),
    ("trigger", "Triggers"),
    ("player", "harry"),
    ("camera", "BaseCam"),
    ("prop", "HProp"),
    ("hidden-pawn", "HiddenHPawn"),
]
EXTRA = {  # classes that are clearly content but not under one of the roots (name evidence)
    "ChocolateFrog": "collectible-health", "WizardCardIcon": "collectible-card-icon", "SavePoint": "save",
    "DuelTrigger": "minigame-duel", "Duellist": "minigame-duel", "DuelVendor": "minigame-duel",
    "WizDuelKiosk": "minigame-duel", "QuidditchKiosk": "minigame-quidditch", "QuidditchDirector": "minigame-quidditch",
    "QuidditchLessonDirector": "minigame-quidditch", "BroomHarry": "minigame-quidditch",
    "FlyingCarHarry": "minigame-flying-car", "GNOME": "creature-gnome", "GnomeHome": "creature-gnome",
    "ChallengeStar": "challenge-star", "ChallengeStarFinal": "challenge-star", "FinalStar": "challenge-star",
    "SpellLessonTrigger": "spell-lesson", "SpellChallengeTrigger": "spell-challenge",
    "VendorNimbusBroom": "shop", "JarBeans": "collectible-bean",
}


def read_ini(path):
    b = open(path, "rb").read()
    t = b.decode("utf-16") if b[:2] in (b"\xff\xfe", b"\xfe\xff") else b.decode("latin-1")
    sec, out = None, collections.OrderedDict()
    for line in t.splitlines():
        s = line.strip()
        if s.startswith("[") and s.endswith("]"):
            sec = s[1:-1]
            out.setdefault(sec, collections.OrderedDict())
        elif "=" in s and sec is not None:
            k, v = s.split("=", 1)
            out[sec][k.strip()] = v
    return out


def class_tree(sysdir):
    sup, pkgof = {}, {}
    for f in ("Core.u", "Engine.u", "UWindow.u", "Fire.u", "HPParticle.u", "HPModels.u", "HProps.u", "hgame.u"):
        p = upkg.load(os.path.join(sysdir, f))
        for e in p.exports:
            if e.class_name == "Class":
                sup[e.name] = p.obj_name(e.super_ref) if e.super_ref else None
                pkgof[e.name] = f
    return sup, pkgof


def ancestors(sup, c):
    out, g = [], 0
    while c in sup and sup[c] and g < 64:
        c = sup[c]
        out.append(c)
        g += 1
    return out


def categorize(sup, c):
    if c in EXTRA:
        return EXTRA[c]
    chain = [c] + ancestors(sup, c)
    lchain = [x.lower() for x in chain]
    for cat, root in CATEGORY_ROOTS:
        if root.lower() in lchain:
            return cat
    return ""


def main(argv):
    inst, langroot, lvdir, out = argv[1:5]
    os.makedirs(out, exist_ok=True)
    sysdir = os.path.join(inst, "system")
    sup, pkgof = class_tree(sysdir)

    # ---- placements per class from levels.py output
    hist = {}
    with open(os.path.join(lvdir, "class_histogram.csv")) as f:
        rd = csv.reader(f)
        hdr = next(rd)
        maps = hdr[2:]
        for row in rd:
            hist[row[0]] = {m: int(v) for m, v in zip(maps, row[2:]) if int(v)}

    # ---- categories
    rows = []
    for c in sorted(sup):
        if pkgof.get(c) != "hgame.u" and c not in hist:
            continue
        cat = categorize(sup, c)
        if not cat:
            continue
        h = hist.get(c, {})
        rows.append([cat, c, pkgof.get(c, "?"), " < ".join(ancestors(sup, c)[:6]), sum(h.values()),
                     " ".join(f"{m}:{n}" for m, n in sorted(h.items(), key=lambda kv: -kv[1]))])
    rows.sort()
    with open(os.path.join(out, "categories.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["category", "class", "package", "ancestors", "placed_total", "placed_per_map"])
        w.writerows(rows)
    cc = collections.Counter(r[0] for r in rows)
    print("categories:", dict(sorted(cc.items())))

    # ---- cutscene scripts (.int command language)
    cutdir = os.path.join(sysdir, "CUTSCENES")
    vocab = collections.Counter()
    vocab_files = collections.defaultdict(set)
    globals_ = collections.Counter()
    file_rows = []
    say_keys = set()
    flags = collections.Counter()
    for fn in sorted(os.listdir(cutdir)):
        if not fn.lower().endswith(".int"):
            continue
        ini = read_ini(os.path.join(cutdir, fn))
        captured = set()
        nlines = 0
        for sec, kv in ini.items():
            for _k, v in kv.items():
                toks = v.split()
                if toks and toks[0].lower() == "capture" and len(toks) > 1:
                    captured.add(toks[1].lower())
        for sec, kv in ini.items():
            for _k, v in kv.items():
                toks = v.split()
                if not toks:
                    continue
                nlines += 1
                for t in toks:
                    if t.startswith("*"):
                        flags["*label (async/notify)"] += 1
                    m = re.match(r"(?i)^(\w+)=", t)
                    if m:
                        flags[m.group(1).lower() + "="] += 1
                first = toks[0].lower()
                if first in captured and len(toks) > 1 or first in ("basecam", "harry"):
                    verb = toks[1].lower() if len(toks) > 1 else "?"
                    vocab["<actor> " + verb] += 1
                    vocab_files["<actor> " + verb].add(fn)
                    if verb in ("say", "talk", "talkto", "saynowait") and len(toks) > 2:
                        say_keys.add(toks[2])
                else:
                    vocab[first] += 1
                    vocab_files[first].add(fn)
        file_rows.append([fn, len(ini), nlines, " ".join(sorted(captured)), fn[:5] if fn[:5].isdigit() else ""])
    with open(os.path.join(out, "cutscene_vocab.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["command", "count", "files"])
        for k, v in vocab.most_common():
            w.writerow([k, v, len(vocab_files[k])])
        for k, v in flags.most_common():
            w.writerow(["arg:" + k, v, ""])
    with open(os.path.join(out, "cutscene_files.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["file", "threads", "lines", "captured_actors", "story_number"])
        w.writerows(file_rows)
    print(f"cutscene files {len(file_rows)}, commands {sum(vocab.values())}, distinct {len(vocab)}")

    # ---- dialog text <-> audio
    dlg = read_ini(os.path.join(sysdir, "hpdialog.int")).get("All", {})
    bump = read_ini(os.path.join(sysdir, "BumpDialog.int")).get("All", {})
    keys = read_ini(os.path.join(sysdir, "HPDialogKeys.int")).get("All", {})
    text = {k.lower(): (k, v, "hpdialog") for k, v in dlg.items()}
    for k, v in bump.items():
        text.setdefault(k.lower(), (k, v, "BumpDialog"))
    uax = upkg.load(os.path.join(inst, "Sounds", "AllDialog.uax"))
    snd = {}
    groups = collections.Counter()
    for e in uax.exports:
        if e.class_name == "Sound":
            snd[e.name.lower()] = e.path
            groups[e.path.split(".")[0]] += 1
    emo = collections.Counter(re.match(r"\[(\w+)\]", v).group(1) if re.match(r"\[(\w+)\]", v) else "(none)"
                              for _k, v, _s in text.values())
    with open(os.path.join(out, "dialog_audio.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["key", "source", "has_audio", "sound_path", "text"])
        for lk, (k, v, src) in sorted(text.items()):
            w.writerow([k, src, lk in snd, snd.get(lk, ""), v])
        for lk, path in sorted(snd.items()):
            if lk not in text:
                w.writerow([path.split(".")[-1], "(audio only)", True, path, ""])
    with_audio = sum(1 for lk in text if lk in snd)
    audio_only = sum(1 for lk in snd if lk not in text)
    keyvals = {v.lower() for v in keys.values()}
    lines = [f"hpdialog.int keys: {len(dlg)}; BumpDialog.int keys: {len(bump)}; HPDialogKeys.int entries: {len(keys)}",
             f"AllDialog.uax sounds: {len(snd)} (groups {dict(groups)})",
             f"text keys with audio: {with_audio}; text keys without audio: {len(text) - with_audio}; "
             f"audio without text: {audio_only}",
             f"HPDialogKeys values present in text: {sum(1 for k in keyvals if k in text)}/{len(keyvals)}; "
             f"with audio: {sum(1 for k in keyvals if k in snd)}",
             f"cutscene Say/Talk keys: {len(say_keys)}; with text {sum(1 for k in say_keys if k.lower() in text)}; "
             f"with audio {sum(1 for k in say_keys if k.lower() in snd)}",
             f"emotion tags in text: {dict(emo.most_common())}"]
    for lang in sorted(os.listdir(langroot)) if os.path.isdir(langroot) else []:
        ldir = os.path.join(langroot, lang)
        for dp, _dn, fns in os.walk(ldir):
            for fn in fns:
                if "_uax" in fn.lower():
                    lp = upkg.load(os.path.join(dp, fn))
                    lg = collections.Counter(e.path.split(".")[0] for e in lp.exports if e.class_name == "Sound")
                    lnames = {e.name.lower() for e in lp.exports if e.class_name == "Sound"}
                    lines.append(f"{lang}: {fn} sounds={len(lnames)} groups={dict(lg)} "
                                 f"same-key-as-English={len(lnames & set(snd))}")
                if fn.lower().startswith("hpdialog."):
                    ld = read_ini(os.path.join(dp, fn)).get("All", {})
                    lines.append(f"{lang}: {fn} keys={len(ld)} shared-with-English={len(set(k.lower() for k in ld) & set(k.lower() for k in dlg))}")
    with open(os.path.join(out, "dialog_summary.txt"), "w") as f:
        f.write("\n".join(lines) + "\n")
    print("\n".join(lines))

    # ---- maps: titles, cutscene story numbers, transitions
    summ = {r["map"]: r for r in csv.DictReader(open(os.path.join(lvdir, "levels_summary.csv"), encoding="utf-8"))}
    tin, tout = collections.defaultdict(set), collections.defaultdict(set)
    for r in csv.DictReader(open(os.path.join(lvdir, "transitions.csv"))):
        if r["class"] == "SmartStart":
            tin[r["from_map"]].add(r["to_map"])
        else:
            tout[r["from_map"]].add(r["to_map"])
    cut_by_map = collections.defaultdict(list)
    for m in summ:
        p = os.path.join(lvdir, f"{m}_actors.csv")
        for r in csv.DictReader(open(p, encoding="utf-8")):
            pr = json.loads(r["props"])
            fnm = pr.get("FileName")
            if fnm:
                cut_by_map[m].append(fnm)
    with open(os.path.join(out, "maps.csv"), "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["map", "title", "first_cutscene", "cutscenes", "comes_from", "goes_to", "actors"])
        def order_key(m):
            nums = sorted(c for c in cut_by_map[m] if c[:5].isdigit())
            return nums[0] if nums else "~"
        for m in sorted(summ, key=order_key):
            nums = sorted(set(cut_by_map[m]))
            w.writerow([m, summ[m]["title"], order_key(m) if order_key(m) != "~" else "", " ".join(nums),
                        " ".join(sorted(tin[m])), " ".join(sorted(tout[m])), summ[m]["actors"]])
    print(f"maps.csv written ({len(summ)} maps)")


if __name__ == "__main__":
    main(sys.argv)
