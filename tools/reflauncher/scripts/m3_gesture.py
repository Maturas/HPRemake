# Scripted mouse paths for the Flipendo lesson (M3 golden traces, LOCAL RESEARCH TOOL).
#
# SpellLearnTrigger.Draw.Tick (HPBase) moves the wand by WandX += SmoothMouseX*30*dt/64000 (WandY likewise with
# SmoothMouseY) and stores DrawnPoints[n] = (WandX+0.5, 0.5-WandY) while bAltFire is held, so the drawn points are in
# the gesture's own 0..1 coordinates (y down). Measured gain (m3\_explore cal run, 10 px/tick mousehold):
# 0.0168733 wand units per tick = 0.00168733 per pixel per tick (= 72 aMouseX/px * MouseSensitivity 3 * FOVScale 0.9999
# * 30/60/64000). +mouse X -> +WandX (gesture x grows); +mouse Y -> +WandY (gesture y shrinks).
# During the lesson bMaxMouseSmoothing is false, so Engine.PlayerPawn.PlayerInput's smoothing is
#   same sign as last tick and both non-zero: S = (S_prev + a - B_prev)/2, B = S - a   (i.e. S = (a + a_prev)/2)
#   otherwise:                                S = a, B = 0
# (plus: if the result's sign differs from a, S = +-1). paths() inverts that filter so the wand follows the target.
import json, math, os

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
GAIN = 0.00168733            # wand units per mouse pixel per tick at dt = 1/60


def flip_template():
    d = json.load(open(os.path.join(ROOT, "work", "hp1", "gestures.json"), encoding="utf-8"))
    pts = [(p["X"], p["Y"]) for p in d["HPBase.FlipPattern"]["Points"]]
    return pts


def resample(pts, n, frac=1.0, offset=(0.0, 0.0), scale=1.0, wobble=0.0):
    """n+1 positions along the polyline (arc-length uniform), covering the first `frac` of its length, then
    transformed: p' = c + scale*(p - c) + offset (c = first point), plus a sideways sine wobble of amplitude
    `wobble` (gesture units, 3 periods). Position 0 is always the first template point (where the wand starts)."""
    seg = [(a, b) for a, b in zip(pts, pts[1:])]
    lens = [math.dist(a, b) for a, b in seg]
    total = sum(lens) * frac
    out = []
    for i in range(n + 1):
        s = total * i / n
        for (a, b), L in zip(seg, lens):
            if s <= L or (a, b) == seg[-1]:
                t = 0 if L == 0 else min(s / L, 1.0)
                p = (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t)
                nx, ny = (-(b[1] - a[1]) / L, (b[0] - a[0]) / L) if L else (0, 0)
                break
            s -= L
        c = pts[0]
        w = wobble * math.sin(6 * math.pi * i / n) if i else 0.0
        out.append((c[0] + scale * (p[0] - c[0]) + offset[0] + w * nx, c[1] + scale * (p[1] - c[1]) + offset[1] + w * ny))
    out[0] = pts[0]
    return out


def smooth_step(S, B, a):
    """One tick of PlayerPawn.PlayerInput's mouse smoothing (bMaxMouseSmoothing false) for one axis."""
    if S == 0 or a == 0 or (S > 0) != (a > 0):
        return a, 0.0
    S2 = 0.5 * (S + a - B)
    if (S2 > 0) != (a > 0):
        S2 = 1.0 if a > 0 else -1.0
    return S2, S2 - a


def mouse_deltas(path):
    """Per-tick (dx_px, dy_px) so that the smoothed wand moves along `path` (gesture coords)."""
    res = []
    S = [0.0, 0.0]; B = [0.0, 0.0]
    for p, q in zip(path, path[1:]):
        want = [(q[0] - p[0]) / GAIN, -(q[1] - p[1]) / GAIN]    # smoothed pixels wanted this tick
        px = []
        for k in range(2):
            d = want[k]
            if abs(d) < 1e-6:
                a = 0.0
            elif S[k] != 0 and (S[k] > 0) == (d > 0):
                a = 2 * d - S[k] + B[k]          # invert S = (S_prev + a - B_prev)/2
                if a == 0 or (a > 0) != (d > 0):
                    a = d                          # cannot invert without a sign flip: take the plain value
            else:
                a = d
            S[k], B[k] = smooth_step(S[k], B[k], a)
            px.append(a)
        res.append(tuple(round(v, 4) for v in px))
    return res


def script_lines(first_tick, path):
    """'mousehold' lines (one per tick) starting at first_tick, then 'mousehold 0 0'."""
    lines = []
    for i, (dx, dy) in enumerate(mouse_deltas(path)):
        lines.append(f"f{first_tick + i} mousehold {dx:g} {dy:g}")
    lines.append(f"f{first_tick + len(path) - 1} mousehold 0 0")
    return lines
