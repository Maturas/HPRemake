# Digest of the M4.3 / M4.4 golden traces (LOCAL RESEARCH TOOL): as m4_2_summary (beat timeline without per-tick
# noise), with the per-tick values of the new watches left out as well (troll GroundSpeed / fSwingClubTime, club
# RemainingTimeToHit, InvisibleHarry Opacity, sneak actor GroundSpeed are in the event log and the per-tick trace).
# Usage: python -I tools\reflauncher\scripts\m4_3_summary.py [--set m4_4] [name ...]
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_summary as M3S
import m4_2_summary as S42
from m4_3_common import DIRS

M3S.NOISY_KEYS = tuple(M3S.NOISY_KEYS) + ("GroundSpeed", "fSwingClubTime", "RemainingTimeToHit", "Opacity",
                                            # M4.5: bone positions, head/attack/snare timers, mirror spin
                                            "@Bone", "_Timer", "fAttackTimer", "NoDamageTimer", "rotateTime",
                                            # M4.8 / M4.10: broom controls, progress, catch bar
                                            "fPitchControl", "fYawControl", "fRotationRateYaw", "fProgressPercent",
                                            "fGrabTime", "iAimPoint", "fCountdownTime", "WallAvoidanceYaw")


def digest(name, d):
    S42.digest(name, d)


def main():
    args, st = sys.argv[1:], "m4_3"
    if args[:1] == ["--set"]:
        st, args = args[1], args[2:]
    d = DIRS[st]
    for n in args or sorted(f[:-len("_events.csv")] for f in os.listdir(d) if f.endswith("_events.csv")):
        digest(n, d)


if __name__ == "__main__":
    main()
