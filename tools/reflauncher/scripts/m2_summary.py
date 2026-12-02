# Prints a compact event timeline of an M2 trace (LOCAL RESEARCH TOOL): every tick where Physics, state, animation
# or Base changes, or where the engine delivered a non-routine event (Landed, Mount, HitWall, Bump, AnimEnd...),
# or where the input script fired an event.
# Usage: python -I tools\reflauncher\scripts\m2_summary.py work\ref\hp1\traces\m2\<name>.csv [fromFrame toFrame]
import csv, math, sys

ROUTINE = {"PlayerInput", "PlayerTick", "UpdateEyeHeight", "PlayerCalcView", "ViewFlash", "PreRender", "PostRender",
           "ClientHearSound", "PlayFootStep"}


def main():
    rows = list(csv.DictReader(open(sys.argv[1], encoding="utf-8")))
    f0 = int(sys.argv[2]) if len(sys.argv) > 2 else 0
    f1 = int(sys.argv[3]) if len(sys.argv) > 3 else 10 ** 9
    prev = None
    for r in rows:
        f = int(r["frame"])
        if not f0 <= f <= f1:
            continue
        calls = [c for c in r["@Calls"].split(";") if c and c not in ROUTINE]
        key = (r["Physics"], r["@State"], r["AnimSequence"], r["Base"].split(".")[-1].strip("'\""))
        if prev is None or key != prev or calls or r["@Events"]:
            v2 = math.hypot(float(r["Velocity.X"]), float(r["Velocity.Y"]))
            print(f"{f} L=({float(r['Location.X']):.2f},{float(r['Location.Y']):.2f},{float(r['Location.Z']):.2f}) "
                  f"v2d={v2:.2f} vz={float(r['Velocity.Z']):.2f} yaw={r['Rotation.Yaw']} {'/'.join(key)} "
                  f"frame={float(r['AnimFrame']):.3f} rate={float(r['AnimRate']):.3f} "
                  f"CH={r['CollisionHeight']} calls={','.join(calls)} ev={r['@Events']}")
        prev = key


if __name__ == "__main__":
    main()
