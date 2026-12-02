# Lesson-score check for M4.1 recordings (LOCAL RESEARCH TOOL).
# Re-computes every SpellLearnTrigger judge offline from the DrawnPoints snapshot in an event log and compares it
# with the Success value the original wrote. Port of the scoring in Engine.dll UGesture::execCompareGesture
# (0x103a3c40: drop unused points (z = -1) and points within 0.001 of an earlier one; the template gets 7 points
# interpolated between each pair of pattern points, count 8n-7) and its helper 0x103a36a0 (per template point: min
# distance <= fAccuracy -> 2 of 2, else min(2, trunc(d / (5 fAccuracy) + 1)) bad of that many; per drawn point:
# d > fAccuracy -> min(3, trunc(d / fAccuracy)) bad of that many; fewer than 10 drawn points -> +500 bad / +500;
# score = clamp(1 - bad/total, 0, 1)). Pattern points come from work\hp1\gestures.json (derived data, not copied here).
# Why: on rare runs the original's first Alohomora judge scored a prefix of the stroke (0.48459959 / 0.368852466
# for the full pattern, = the first 85 / 52 stored points) although DrawnPoints, inputs and every traced value were
# identical to a good run; the recorder re-records such runs (see docs/specs/hp1-tut3-traces.md, "bad run").
import csv, json, math, os, struct

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
GESTURES = os.path.join(ROOT, "work", "hp1", "gestures.json")
PATTERN = {"Alohomora": "HPBase.AlohoPattern", "Wingardium": "HPBase.LevPattern"}
ACCURACY = 0.03     # HPBase.SpellLearnTrigger default fAccuracy (the Lev_Tut3 triggers keep it)
_f32 = lambda x: struct.unpack("f", struct.pack("f", x))[0]
_G = None


def template(pattern):
    global _G
    if _G is None:
        _G = json.load(open(GESTURES, encoding="utf-8"))
    pts = [(p["X"], p["Y"]) for p in _G[pattern]["Points"]]
    out = []
    for i, (x, y) in enumerate(pts):
        out.append((x, y))
        if i + 1 < len(pts):
            nx, ny = pts[i + 1]
            out += [(_f32((nx - x) * k / 8 + x), _f32((ny - y) * k / 8 + y)) for k in range(1, 8)]
    return out


def score(drawn, tmpl, acc=ACCURACY):
    dd = []
    for x, y, z in drawn:
        if z == -1.0 or any(abs(px - x) < 0.001 and abs(py - y) < 0.001 for px, py in dd):
            continue
        dd.append((x, y))
    bad = tot = 0
    for tx, ty in tmpl:
        m = min([1.0] + [math.hypot(dx - tx, dy - ty) for dx, dy in dd])
        if m <= acc:
            tot += 2
        else:
            v = min(2, int(m / (acc * 5) + 1)); bad += v; tot += v
    for dx, dy in dd:
        m = min([1.0] + [math.hypot(dx - tx, dy - ty) for tx, ty in tmpl])
        if m > acc:
            v = min(3, int(m / acc)); bad += v; tot += v
    if len(dd) < 10:
        bad += 500; tot += 500
    return min(1.0, max(0.0, 1 - bad / tot))


def check(events_csv, tol=1e-5, patterns=None):
    """[(tick, trigger, game, offline)] for every judge whose game score differs from the offline score.
    patterns: {trigger actor name: gesture key}; default the Lev_Tut3 pair (SpellLearnTrigger0 Alohomora, else
    Wingardium). M4.2 passes {"SpellLearnTrigger1": "HPBase.IncendioPattern"} for Lev2_Inc_A."""
    csv.field_size_limit(1 << 30)
    succ, state, spell, bad, pend = {}, {}, {}, [], []
    for r in csv.reader(open(events_csv, encoding="utf-8")):
        if len(r) < 7 or r[0] == "frame":
            continue
        tick, kind, actor, key, val = int(r[0]), r[2], r[3], r[5], r[6]
        if actor.startswith("SpellLearnTrigger"):
            if key == "Success":
                succ[actor] = float(val)
            elif key == "@State":
                state[actor] = val
            elif kind == "snap" and key == "DrawnPoints" and state.get(actor) == "Judge":
                pend.append((tick, actor, val))
    # Success is logged only when it changes, so the value in force at the judge tick is the last one at or before it
    hist = {}
    for r in csv.reader(open(events_csv, encoding="utf-8")):
        if len(r) >= 7 and r[3].startswith("SpellLearnTrigger") and r[5] == "Success" and r[2] in ("set", "init"):
            hist.setdefault(r[3], []).append((int(r[0]), float(r[6])))
    for tick, actor, val in pend:
        g = [v for t, v in hist.get(actor, []) if t <= tick]
        game = g[-1] if g else 0.0
        drawn = [tuple(map(float, p.split(","))) for p in val.split(":", 1)[1].split(";") if p.count(",") == 2]
        if patterns is not None:
            pat = patterns.get(actor)
            if pat is None:
                continue
        else:
            pat = PATTERN["Alohomora"] if actor == "SpellLearnTrigger0" else PATTERN["Wingardium"]
        off = score(drawn, template(pat))
        if abs(off - game) > tol:
            bad.append((tick, actor, game, off))
    return bad


if __name__ == "__main__":
    import sys
    for f in sys.argv[1:]:
        print(f, check(f) or "ok")
