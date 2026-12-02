# Writes the M4.2 golden-trace input scripts to work\ref\hp1\traces\m4_2\<name>.input.txt (LOCAL RESEARCH TOOL).
# Header keys read by m3_common.command: tracefrom, exitafter, eventsfrom, map, traceclasses.
# Every map is loaded directly with the Lev_Tut3b travel values set at tick 1 (m4_2_common.TRAVEL). Beats are short
# and isolated: load -> (arrival cut scene) -> teleport -> one encounter -> stop, because creature AI draws from the
# global RNG. Every scripted tick was found with exploration runs (work\ref\hp1\traces\m4_2\_explore) and is
# documented in docs\specs\hp1-ch2-traces.md. Aiming: press LeftMouse (Target picks the best target in view; Down
# lowers the Target's pitch for low targets as M4.1's chest), release -> cast. Facing for a cast is set with the
# launcher teleport at the current spot (Yaw), as M3/M4.1 teleports.
# Usage: python -I tools\reflauncher\scripts\m4_2_scripts.py [name ...]
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from m4_2_common import M42, travel_lines

S = {}


def tp(f, x, y, z, yaw):
    return f"f{f} teleport {x} {y} {z} {yaw} 200 60"


def cast(press, release, down=None):
    """Aim at `press`, cast on `release`; down=(a, b): hold Down a..b while aiming (lower Target pitch)."""
    out = [f"f{press} press LeftMouse"]
    if down:
        out += [f"f{down[0]} press Down", f"f{down[1]} release Down"]
    return out + [f"f{release} release LeftMouse"]


def walk(a, b, key="Up"):
    return [f"f{a} press {key}", f"f{b} release {key}"]


# ---- Lev2_HogFront (Harry released by the arrival CutScene0 at 2107; teleports from 2120) ---------------------------
HF = dict(map="Lev2_HogFront", eventsfrom=1)
S["hf_arrival"] = dict(HF, tracefrom=1, exitafter=2200, traceclasses="Pawn,Mover", lines=[],
    desc="Lev2_HogFront from map load: CutScene0 (Hagrid: Hag_010 385, 121HagridA1 810 .. 1781), Harry released 2107.")
S["hf_fredgeorge"] = dict(HF, tracefrom=2100, exitafter=4900, traceclasses="Harry,Tut1Fred,Tut1George,WizzardCardIcon",
    lines=[tp(2120, -1519, 6900, 60, 16384), "f2880 exec set baseHarry numBeans 25"] + walk(2900, 3020)
          + [tp(4200, -1416, 7044, 44, 0)],
    desc="Teleport into CutScene8 (touch, Fred & George intro, 'Have you collected 25 beans?', release 2852); "
         "numBeans set to 25 at 2880 (the travel has 0); Up 2900-3020 bumps Tut1Fred0 (merchant, salePrice 25) -> "
         "CutScene3 WizardCardCut 2963 (beans 25 -> 0), SpawnWizardCard: WCGriffindor0 spawned 3450, doors "
         "OPENDAMNYOU/SSD, release 4157; teleport onto the card 4200 -> PickingUpWizardCard, card destroyed 4574, "
         "PlayerWalking 4762.")
S["hf_gnomes"] = dict(HF, tracefrom=2100, exitafter=3900, traceclasses="Harry,Tut1Gnome,Projectile,Jellybean",
    lines=["f2110 exec set baseHarry numBeans 10", tp(2120, -3650, 4862, 50, 32768)] + cast(2180, 2210)
          + walk(2370, 2470) + [tp(2740, -3924, 4858, 45, 26000)] + cast(2745, 2765)
          + [tp(2812, -3946, 4750, 45, 46536), tp(3120, -4100, 4950, 45, 36780)] + cast(3122, 3132)
          + [tp(3540, -4100, 4950, 45, 53520)] + cast(3541, 3551),
    desc="numBeans 10 at 2110; Alohomora on spellTrigger21 (gnome-garden gate SecGard3a) 2180-2210, gate open "
         "2246-2366, Mover35 Event GnomeSec -> the 3 gnomes 'hide'; walk in 2370-2470; tut1gnome1 bump 2743 (damage 2, "
         "3 beans dropped, PickupBeans); Flipendo tut1gnome0 2745-2765 -> knockback 2794, stunned 2906; teleport "
         "next to a dropped bean 2812 -> picked up 2834; the gnome eats the others; gnome1 bump again 3044; a cast "
         "at 3122 finds no target (tut1gnome2 waitforAttack, not targetable from there: 'no target'); Flipendo "
         "tut1gnome1 3541-3551 -> knockback 3571, stunned 3683.")
S["hf_snail"] = dict(HF, tracefrom=2100, exitafter=3400, traceclasses="Harry,Snail,SnailTrailColObj,Projectile",
    lines=[tp(2120, -1150, 2432, 60, 32768)] + walk(2400, 2440) + cast(2520, 2534, down=(2522, 2528))
          + walk(2620, 2680),
    desc="Teleport into Snail0's lane behind it (-1150,2432) facing -X; Up 2400-2440 into its trail: "
         "SnailTrailColObj touch, damage 5 (2437, 43 -> 38); Flipendo on Snail0 2520-2534 (+Down 2522-2528), "
         "spell 2539, hit 2553 -> stateStunned; Up 2620-2680 into the stunned snail (touch ignored, no damage); "
         "Snail0 back to patrol 3265 (fStunTime 10).")
S["hf_tentacula"] = dict(HF, tracefrom=2100, exitafter=2800,
    traceclasses="Harry,VenomousTent2,VenomousTent1,VenTent2Head",
    lines=[tp(2120, -657, 4300, 50, 16384)] + walk(2200, 2215),
    desc="Teleport into the plot of VenomousTent14 (VT2, -657,4440) / VenomousTent16 (VT1): damage 5 at 2130 and "
         "2310 (lifePotions 43 -> 38 -> 33), VT14 stateActive/stateLunge cycle (2210/2222, 2390/2402, ...). No "
         "Incendio (not learned yet in play order).")
S["hf_exit"] = dict(HF, tracefrom=2100, exitafter=2500, traceclasses="Harry",
    lines=[tp(2120, -1792, 7381, 60, 16384)],
    desc="Teleport into CutScene6 (touch, greenhouse door) 2120 -> ChangeLevel Lev2_Inc_A at 2121; Inc_A CutScene0 "
         "(SPROUT_003 2235).")


# ---- Lev2_Inc_A (Herbology). CutScene0 from load (SPROUT_003 114), release 752 -> Trigger SpellLearnTrigger1
# (Incendio, DrawTime 10, Teacher H2Sprout0): Template 753, Draw 1367. Four full IncendioPattern strokes, 15 ticks
# after each Draw (M4.1 method: m4_1_scripts.draw, 240 ticks per stroke): every judge 1, 5+10+15+20 points, lesson
# over 6528/6709, trigger destroyed 7009 -> Event EndCut: CutScene1 (SPROUT_065, ClassDoor, Spiky Bush lines), Harry
# released 8464. Every Inc_A creature beat replays this lesson first (the play-order state; the lesson's solo section
# keeps Harry until then), then teleports.
def _draws():
    import m4_1_scripts as M41S
    return sum((M41S.draw("IncendioPattern", p, 1.0) for p in IA_PRESSES), [])


IA_PRESSES = [1382, 2778, 4177, 5547]
IA = dict(map="Lev2_Inc_A", eventsfrom=1300)
S["inca_lesson"] = dict(IA, tracefrom=1, eventsfrom=1, exitafter=8600,
    traceclasses="Harry,H2Sprout,hermioneclass,ronclass,nevilleclass,Mover", lines=_draws(),
    desc="Lev2_Inc_A from map load: CutScene0 (release 752), Incendio lesson SpellLearnTrigger1 (Template 753, Draw "
         "1367/2763/4162/5532), four full strokes pressed 1382/2778/4177/5547 (each judge 1): LessonLevel 1..4 at "
         "2363/3759/5158/6528, points 55/65/80/100 (+50), iLessonPoints 50 at 6709, trigger destroyed 7009 -> "
         "CutScene1 EndCut (ClassDoor 7583, 'Those are Spiky Bushes' 8009), Harry released 8464.")
_SN = [tp(8480, -1950, -1600, 50, 32768)]
for _t, _y in ((8500, 32768), (8600, 32768), (8700, 35770), (8800, 36720), (8900, 28820)):
    _SN += [tp(_t - 2, -1950, -1600, 50, _y)] + cast(_t, _t + 15)
S["inca_snare"] = dict(IA, tracefrom=8440, exitafter=9300,
    traceclasses="Harry,DevilsSnare,DevilsSnareEncounter,Projectile", lines=_draws() + _SN,
    desc="After the lesson: teleport into the Devil's Snare room (-1950,-1600) 8480; Incendio on each plant, facing set "
         "by teleport before each aim: DevilsSnare0 (aim 8500, hit 8539 -> stateReceding, stateWilted 8646), "
         "DevilsSnare1 (8600/8646), DevilsSnare4 (8700/8743), DevilsSnare2 (8800/8851), DevilsSnare3 (8900/8953); last "
         "one wilted 9004 -> CheckForGameWin: all stateWiltedForGood, DevilsSnareEncounter.SendDefeatedTrigger -> "
         "VinesDown movers 9037. DevilsSnareEncounter0 is never triggered on this map (no Event names it), so no "
         "StartBossEncounter / growth timer.")
S["inca_doxie"] = dict(IA, tracefrom=8440, exitafter=10500, traceclasses="Harry,Doxie1,Projectile",
    lines=_draws() + [tp(8480, -1322, -1608, 60, 32768)] + cast(10195, 10215),
    desc="After the lesson: teleport into CutScene6 (touch, 'Those vines are attacking that poor tree!', 'That looks "
         "like a Doxy!', TriggerSetBaseCharOnPatrolPath + Trigger Doxie1), Doxie0 patrol 9150, Harry released 9565; "
         "MoveToScowl 9576, SwoopAttacking 9825, swoop hit 9843 (lifePotions 43 -> 38), Backoff, MoveToScowl 10074; "
         "Flipendo 10195-10215 -> knockback 10238 (strength 1 -> 0), KillDoxie 10336, destroyed 10355.")
S["inca_spiky"] = dict(IA, tracefrom=8440, exitafter=8900,
    traceclasses="Harry,SpikyBush,SpikyBushNoThorns,SpikeyPlantSpike,Projectile",
    lines=_draws() + [tp(8480, 51, -440, -50, 16384)] + cast(8640, 8660),
    desc="After the lesson: teleport 164 uu in front of SpikyBush7 (51,-276) 8480; within 200 uu it shoots 8 spikes "
         "8566 (one hits: damage 1 at 8595), Incendio 8640-8660 (spell 8665) -> ShootSpikes + KillMaimDestroy 8678 "
         "(SpikyBushNoThorns0 spawned, SpikyBush7 destroyed), last spike hits 8715.")
S["inca_vt1"] = dict(IA, tracefrom=8440, exitafter=9300,
    traceclasses="Harry,VenomousTent1,VenomousTent2,Projectile",
    lines=_draws() + [tp(8480, 976, -1650, -60, 49152)] + cast(8540, 8560),
    desc="After the lesson: teleport in front of spellTrigger0 / VenomousTent47 (VT1) and VenomousTent28 (VT2) in "
         "greenhouse 2; Incendio 8540-8560 targets spellTrigger0 (spell 8565, hit 8574) -> Event GreenhouseVT1hit: "
         "CutScene7 (SPROUT 'Good work. Now collect the Challenge Stars', 8574-8964); VenomousTent28 stateLunge 8571, "
         "stateWiltAndComeBack 8698.")


S["inca_jump"] = dict(IA, tracefrom=8440, exitafter=8700, traceclasses="Harry",
    lines=_draws() + [tp(8480, 150, -526, -80, 64680)] + walk(8490, 8540),
    desc="After the lesson: run across JumpLineTrigger6 (246,-534, yaw 64680) facing it, 8490-8540: Harry crosses the "
         "line at ~8530 and does NOT jump - JumpLineTrigger.bEnabled is False on all three Inc_A instances (class "
         "default, not set in the map) so Tick returns at once. The port must keep these lines inert.")


S["inca_exit"] = dict(IA, tracefrom=8440, exitafter=8900, traceclasses="Harry",
    lines=_draws() + [tp(8480, -1236, 1274, 330, 16384)],
    desc="After the lesson: teleport into CutScene2 (touch, -1236,1274) 8480 -> cut scene, Star9 (80 uu away) picked "
         "up on the way 8504 (numStars 1), ChangeLevel Lev2_Inc_B at 8604 (929 actors), Inc_B CutScene5 arrival.")


# ---- Lev2_Inc_B (Incendio challenge). CutScene5 (bLevelLoadStarts) does not capture Harry: over at 42. The nine
# canaries leave 'pause' after 1 s (62) and fly (move 100 uu/s up/forward, yaw +16000/s) until move() fails ->
# destroyed (170..717).
IB = dict(map="Lev2_Inc_B", eventsfrom=1)
S["incb_arrival"] = dict(IB, tracefrom=1, exitafter=800, traceclasses="Harry,canary,Mover", lines=[],
    desc="Lev2_Inc_B from map load (also the canary beat): CutScene5 over at 42 (no capture), canaries 1-4/7-11 Fly "
         "at 62, destroyed when blocked: canary10 170, canary4 380, canary7 431, canary3 616, canary8 679, "
         "canary1/2/9 708, canary11 717.")
S["incb_vt2"] = dict(IB, tracefrom=1, exitafter=1100,
    traceclasses="Harry,VenomousTent1,VenomousTent2,VenTent2Head,Projectile",
    lines=[tp(100, -620, 5946, 100, 32768)] + cast(160, 180),
    desc="Teleport in front of the VT cluster (-850,5946) 100: damage 5 at 106 (43 -> 38); Incendio 160-180 targets "
         "VenomousTent1 (the large VT1 linked to the VT2s), spell 185, hit 194 -> VenomousTent2/3/4/5/6/10 "
         "stateStunRetract (bFirstHit False), stateStunned 323, stateStunGoBackOut 923, stateActive 988.")
_STARS = [tp(100, -847, 6577, 85, 0), tp(220, -1232, 4947, 1054, 0), tp(340, -3856, 4048, 89, 0),
          tp(460, -5276, 2634, 60, 0)]
for _n, _k, _d in (("all", 5, "5 carried + 3 = 8 -> ALLSTARS CutScene53 (+20 points), TriggerReportCard -> ChangeLevel "
                                  "Lev2_HogFront_2 at 1361"),
                   ("some", 3, "3 carried + 3 = 6 -> SOMESTARS CutScene10"),
                   ("min", 0, "0 carried + 3 = 3 -> MINSTARS CutScene9")):
    S["incb_stars_" + _n] = dict(IB, tracefrom=1, exitafter=1700, traceclasses="Harry,Star", lines=list(_STARS),
        travel_extra=[("numStars", _k)],
        desc=f"numStars set to {_k} at f1 (stars of Lev2_Inc_A: 5 placed there); teleports onto Star1 100, Star0 220, "
             f"Star2 340 (picked up 124/244/364), onto StarsTrigger0 460: {_d}.")


# ---- Lev2_HogFront_2 / _3 (cut-scene maps). HogFront_2's load cut scene CutScene4 is only a FadeIn (over at 42).
H2 = dict(map="Lev2_HogFront_2", eventsfrom=1)
S["hf2_arrival"] = dict(H2, tracefrom=1, exitafter=1300, traceclasses="Pawn", lines=[tp(60, 44, 1176, 40, 0)],
    desc="Lev2_HogFront_2 from map load: CutScene4 FadeIn over 42; teleport into CutScene0 (touch r350 next to the "
         "spawn: CutHagridClippers0, cues StartTalkingMister/ImDoneTalkingKid) 60 -> capture 61, release 1157.")
S["hf2_exit"] = dict(H2, tracefrom=1, exitafter=2300, traceclasses="Pawn", lines=[tp(60, 225, 168, -30, 0)],
    desc="Teleport into CutScene5 (touch r300: Ron, Malfoy, Crabbe, Goyle, Neville; 125DracoMalfoy_Intro1/2/4, "
         "121NevilleA3) 60, release 2054, ChangeLevel Lev2_RemChase at 2055 (the original's flow; the port requests "
         "Lev2_HogFront_3 instead, AD4), RemChase CutScene0 runs to 2300.")
H3 = dict(map="Lev2_HogFront_3", eventsfrom=1)
S["hf3_arrival"] = dict(H3, tracefrom=1, exitafter=4200, traceclasses="Pawn", lines=[],
    desc="Lev2_HogFront_3 from map load: CutScene1 (Neville/Trevor 1242, McGonagall 1819 .. Quidditch lines), Harry "
         "released 4106, scene over 4127.")
S["hf3_exit"] = dict(H3, tracefrom=4050, exitafter=4500, traceclasses="Harry", lines=[tp(4120, -1681, 1000, 40, 0)],
    desc="After the arrival: teleport into CutScene3 (touch r250) 4120 -> ChangeLevel lev2_fire2 ~55 ticks later "
         "(4055 in exploration with the teleport at 4000).")


# ---- Lev2_Fire2 (Forest Edge). No cut scene plays from load (CutScene5 has no bLevelLoadStarts); Harry is free.
F2 = dict(map="Lev2_Fire2", eventsfrom=1)
S["f2_arrival"] = dict(F2, tracefrom=1, exitafter=600, traceclasses="Harry,Doxie1,Snail,VenomousTent2", lines=[],
    desc="Lev2_Fire2 from map load: no arrival cut scene (CutScene2/3 - Hagrid's request - are never started here; the "
         "request plays on Lev2_fire1), doxies in 'patrol' from 2.")
S["f2_log"] = dict(F2, tracefrom=1, exitafter=500, traceclasses="Harry,rolllog,Projectile",
    lines=[tp(100, 0, -900, 40, 49152)] + cast(160, 180),
    desc="Teleport north of rolllog1 facing -Y 100; Flipendo 160-180 (spell 185, hit 200) -> rolllog1 'patrol' along "
         "its path, atStation (baseStation5) 318, justwaitforever 319.")
S["f2_doxies"] = dict(F2, tracefrom=1, exitafter=1600, traceclasses="Harry,Doxie1,Mover,Projectile",
    lines=[tp(100, 207, -2100, 580, 49152)] + cast(160, 180),
    desc="Teleport next to spellTrigger0 (logbridge) 100 (lifePotions set to 50 at 100); spell on it 160-180 -> "
         "Mover7 opens 198, its Event DoxF releases Doxie0/1/4 (nDoxieDamage 2): PreMovePrep 319, MoveToScowl 330, "
         "swoops hit Harry 713 (Doxie0), 976 (Doxie1), 1554 (Doxie0): lifePotions 50 -> 48 -> 46 -> 44. The two 2.5 "
         "doxies (DoxS2/DoxS3) are not in this beat.")
S["f2_exit"] = dict(F2, tracefrom=1, exitafter=500, traceclasses="Harry", lines=[tp(100, -2731, -1109, 200, 0)],
    desc="Teleport into CutScene0 (touch r500 by Hagrid's path) 100 -> ChangeLevel Lev2_fire1 at 211; fire1 CutScene0 "
         "('Harry! Over here!' 283).")


# ---- Lev2_fire1 (Fire Seed caves + Hagrid's hut). CutScene0 from load (Hagrid "Harry! Over here!", walk to the hut)
# -> InsideHutCutscene CutScene1 (the dragon egg, the request for Fire Seeds), Harry released 4568.
F1 = dict(map="Lev2_fire1", eventsfrom=1)
S["f1_arrival"] = dict(F1, tracefrom=1, exitafter=4700, traceclasses="Pawn", lines=[],
    desc="Lev2_fire1 from map load: CutScene0 (bLevelLoadStarts, over 1212) -> InsideHutCutscene CutScene1 (egg, "
         "request lines 1472..3732), Harry released 4568, scene over 4573.")
S["f1_seedplant"] = dict(F1, tracefrom=4560, exitafter=6000, traceclasses="Harry,FireSeedPlant,FireSeeds,Projectile",
    lines=[tp(4600, 3350, -1710, 60, 0)] + cast(4660, 4680)
          + [tp(5250, 3706, -1577, -10, 0), tp(5370, 3460, -1818, -10, 0), tp(5490, 3454, -1597, -10, 0),
             tp(5640, 3450, -1710, 60, 0)] + walk(5650, 5700),
    desc="After the arrival: teleport in front of FireSeedPlant3 4600; Flipendo 4660-4680 -> ExplodingState 4700 "
         "(bFirstHit False), FireSeeds0/1/2 spawned flying, landedstate 4886/4888; teleports onto the landed seeds "
         "after they cooled (fTemperature 10 -> below fTemperatureSafeToTouch 5): pickupSeed, iFireSeedCount 1/2/3 at "
         "5268/5388/5508 - NO crash on these spawned pickups; walk into the (still exploding) plant 5650-5700: no "
         "bump damage (Harry stops ~68 uu from it).")


_F1_BACK = [tp(4600, 10329, -1166, 30, 16384), "f4900 exec set baseHarry iFireSeedCount 0",
            tp(4910, 6713, 1640, -290, 16384)]
S["f1_card_hatch"] = dict(F1, tracefrom=4560, exitafter=10400,
    traceclasses="Harry,H2Hagrid,CutHagridNorbert,CutNorbert,CutNorbertEggShake,CutNorbertEggHatched,"
                 "TriggerChangeActorMesh,Mover,WizzardCardIcon",
    lines=_F1_BACK + ["f4930 exec set baseHarry iFireSeedCount 18", tp(5000, 6757, 3168, -300, 16384),
                      tp(5960, 6747, 2898, -300, 0), tp(6600, -5156, -8938, 60, 0), tp(6720, -5238, -9074, 120, 0),
                      tp(6850, 6757, 3168, -300, 16384)],
    desc="After the arrival (f1_card + f1_hut + f1_hatch in one chain): teleport into CutScene5 (cave exit, touch "
         "r200) 4600 - it puts Harry back by the hut and teleports H2Hagrid0 outside (cutmark22), release 4892 "
         "(without it Hagrid stays inside the hut and CutScene8 stalls forever on his MoveTo cutmark11); "
         "iFireSeedCount 0 at 4900, teleport onto FireSeedTrigger0 4910 -> Activate (iCurrentNumSeeds 0), "
         "iFireSeedCount 18 at 4930 -> 18 collected since activation: Event TurnOnWizardCard 4930 (trigger "
         "destroyed; Trigger8/12 on); teleport into Trigger8 5000 -> GiveWizardCardCutscene CutScene8 (WCSlytherin0 "
         "spawned 5402, release 5925, TurnOnNextCutscene: Trigger16 active 5926); teleport onto the card 5960 -> "
         "PickingUpWizardCard, card destroyed 6334, walking 6522; Flute0 picked up 6600 (bHasFlute True), "
         "GreenPotionBottle0 6720 (lifePotions 43 -> 50); teleport into Trigger16 6850 -> GoInsideCutscene CutScene7, "
         "NorbertHatchCutscene CutScene2 6874, FireCutScene CutScene4 7285, ChangeLevel Lev2_Quid1 at 10163 (the "
         "port requests Lev3_Intro, AD4).")


S["f1_nocard"] = dict(F1, tracefrom=4560, exitafter=5800, traceclasses="Harry,H2Hagrid,FireSeedTrigger,Trigger",
    lines=_F1_BACK + ["f4930 exec set baseHarry iFireSeedCount 17", tp(4950, 6806, 1913, -290, 16384),
                      tp(5000, 6757, 3168, -300, 16384)],
    desc="As f1_card_hatch but one seed short: iFireSeedCount 17 since FireSeedTrigger0's activation -> no "
         "TurnOnWizardCard (FireSeedTrigger0 stays Active); teleport into Trigger11 4950 (ToggleNoCardTrig: Trigger9 "
         "on), into Trigger9 5000 -> NoWizardCard CutScene6 ('Great work, Harry!' without the card), release 5686, "
         "Trigger16 active 5687.")


def write(names=None):
    os.makedirs(M42, exist_ok=True)
    for name, s in S.items():
        if names and name not in names:
            continue
        lines = sorted(s["lines"], key=lambda l: int(l.split()[0][1:]))
        with open(os.path.join(M42, name + ".input.txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f"# {name}: {s['desc']}\n")
            f.write(f"# tracefrom={s['tracefrom']}\n# exitafter={s['exitafter']}\n")
            for k in ("eventsfrom", "map", "traceclasses"):
                if k in s:
                    f.write(f"# {k}={s[k]}\n")
            for l in travel_lines(extra=s.get("travel_extra", ())) + lines:
                f.write(l + "\n")
        print(name, len(lines), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
