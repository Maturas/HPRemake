"""Per-map survey of HP3 .unr files: actor class counts, key actor properties (level transitions,
game states, music, save points, cutscene triggers, player starts), BSP/terrain/static mesh presence.

Usage: python -I tools/hp3/levels.py <HP3 root> <outdir>
Writes <outdir>/levels_summary.tsv, <outdir>/actors_by_map.tsv, <outdir>/maps/<map>.txt (key actors)
"""
import os
import sys
import collections

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402

KEY = {"LevelInfo": None, "ChangeLevelTrigger": None, "KWMusicTrigger": ("Song", "DoNotLoop", "Stab", "Tag"),
       "MusicTrigger": None, "SaveBook": None, "SavePoint": None, "PlayerStart": ("Tag", "Location", "Group"),
       "SmartStart": None, "CutSceneTrigger": ("Tag", "Event", "Group"), "CutScene": None, "KWCutScene": None,
       "MovieTrigger": None, "ResolutionBasedMovieTrigger": None, "CompanionTrigger": ("ETriggerType", "CompanionName",
                                                                                        "Group"),
       "harry": ("Location", "Group", "Tag"), "Ron": ("Location", "Group", "Tag"),
       "Hermione": ("Location", "Group", "Tag"), "TerrainInfo": ("TerrainMap", "TerrainScale", "Layers"),
       "ZoneInfo": ("ZoneTag", "AmbientBrightness", "DistanceFogColor", "DistanceFogStart", "DistanceFogEnd"),
       "SkyZoneInfo": None, "KWMiniGame": None, "PixieGame": None, "MBOMGame": None, "HippoFlyGame": None,
       "BeanBonusGame": None, "FinalExamGame": None, "ChallengeStarManager": None, "SecretAreaMarker": None,
       "PortraitPasswordTrigger": None, "EndChallengeTrigger": None, "HPBossEncounterTrigger": None,
       "BossEncounterTrigger": None, "DementorEncounter": None}


def main(argv):
    root, outdir = argv[1], argv[2]
    os.makedirs(os.path.join(outdir, "maps"), exist_ok=True)
    ps = hp3lib.PackageSet(root)
    cm = hp3lib.ClassModel(ps)
    td = hp3lib.TagDecoder(ps, cm)
    for pn in ("Core", "Engine", "KWGame", "HGame", "GamePlay"):
        ps.get(pn)
    md = os.path.join(root, "maps")
    summ = open(os.path.join(outdir, "levels_summary.tsv"), "w", encoding="utf-8")
    summ.write("map\texports\tactors\tbrushes\tstaticmeshactors\tlights\tterrain\tbsp_polys\tmodels\t"
               "lightmap_textures\tzones\tplayerstarts\tgamestates\tdefault_gamestate\tlevel_id\tnext_maps\tsongs\t"
               "decode_fail\n")
    abm = open(os.path.join(outdir, "actors_by_map.tsv"), "w", encoding="utf-8")
    abm.write("map\tclass\tcount\n")
    for f in sorted(os.listdir(md)):
        pn = os.path.splitext(f)[0]
        pkg = ps.get(pn)
        cnt = collections.Counter(e.class_name for e in pkg.exports)
        actors = 0
        fails = 0
        lines = []
        next_maps, songs, gstates = set(), set(), set()
        dgs = lid = ""
        for e in pkg.exports:
            # actors live inside the level (outer chain ends at MyLevel); class resolved through imports
            cp, ce = ps.resolve(pkg, e.class_ref) if e.class_ref else (None, None)
            if ce is None or e.class_name in ("Model", "Polys", "Level", "Texture", "Palette", "StaticMesh",
                                              "Sound", "Package", "Shader", "Combiner", "FinalBlend",
                                              "TexPanner", "TexRotator", "TexScaler", "TexOscillator",
                                              "MaterialSwitch", "ConstantColor", "FadeColor", "TexEnvMap",
                                              "Cubemap", "MaterialSequence", "ReachSpec", "TerrainSector",
                                              "LevelSummary", "TexPannerTriggered", "ColorModifier"):
                continue
            if e.class_name.endswith(("Emitter",)) and e.package > 0 and pkg.exports[e.package - 1].class_name \
                    in ("Emitter",):
                continue
            want = e.class_name in KEY
            try:
                r = hp3lib.obj_header(pkg, e)
                props = cm.props(cp, ce)
                items = td.decode(pkg, r, e.offset + e.size, props)
            except Exception:
                fails += 1
                continue
            d = {}
            for name, aidx, val, typ, sn in items:
                d[name if not aidx else f"{name}[{aidx}]"] = val
            if "Location" in d or e.class_name.endswith(("Info",)) or "Level" in d:
                actors += 1
            grp = d.get("Group", "")
            for g in grp.split(","):
                if g.lower().startswith("gstate"):
                    gstates.add(g)
            if e.class_name == "LevelInfo":
                dgs = d.get("DefaultGameState", "").strip('"')
                lid = d.get("ID", "").strip('"')
            if e.class_name == "ChangeLevelTrigger" or e.class_name == "KWACTION_ChangeLevel":
                next_maps.add(d.get("NewMapName", "?").strip('"') + (
                    f"@{d['NewGameState'].strip(chr(34))}" if "NewGameState" in d else ""))
            if e.class_name in ("KWMusicTrigger", "MusicTrigger"):
                songs.add(d.get("Song", "?").strip('"'))
            if want:
                keys = KEY[e.class_name]
                shown = {k: v for k, v in d.items() if keys is None or k.split("[")[0] in keys}
                lines.append(f"{e.class_name} {e.path}: " + "; ".join(f"{k}={v}" for k, v in shown.items())[:1500])
        lm = sum(1 for e in pkg.exports if e.class_name == "Texture" and "lightmap" in e.path.lower())
        summ.write(f"{pn}\t{len(pkg.exports)}\t{actors}\t{cnt['Brush']}\t{cnt['StaticMeshActor']}\t"
                   f"{cnt['Light'] + cnt['Spotlight'] + cnt['Sunlight'] + cnt['TriggerLight'] + cnt['KWLight'] + cnt['CandleLight']}\t"
                   f"{cnt['TerrainInfo']}\t{cnt['Polys']}\t{cnt['Model']}\t{lm}\t{cnt['ZoneInfo'] + cnt['SkyZoneInfo']}\t"
                   f"{cnt['PlayerStart'] + cnt['SmartStart']}\t{','.join(sorted(gstates))}\t{dgs}\t{lid}\t"
                   f"{','.join(sorted(next_maps))}\t{','.join(sorted(songs))}\t{fails}\n")
        for k, v in sorted(cnt.items(), key=lambda kv: -kv[1]):
            abm.write(f"{pn}\t{k}\t{v}\n")
        with open(os.path.join(outdir, "maps", pn + ".txt"), "w", encoding="utf-8") as fo:
            fo.write("\n".join(sorted(lines)) + "\n")
        if pn.lower() not in ("core", "engine", "hgame", "kwgame", "gameplay"):
            ps.cache.pop(pn.lower(), None)
        print(pn, len(pkg.exports), actors, fails)
    summ.close()
    abm.close()


if __name__ == "__main__":
    main(sys.argv)
