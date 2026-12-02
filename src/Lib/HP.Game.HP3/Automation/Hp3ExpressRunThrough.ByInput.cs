using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP3.Automation.Hp3Autopilot;

namespace HP.Game.HP3.Automation
{
    /// <summary>
    /// H3.11 (automation, not the original): the Hogwarts Express walked by input from the intro to the level change — no
    /// teleports. Between beats the <see cref="Hp3Autopilot"/> walks the controlled hero along waypoints (camera turn,
    /// forward/strafe, jumps, ledge climbs by running at them); at each beat the hero touches the beat's trigger and does
    /// what it asks (aims and casts, picks up, fights) through the same input path as the teleporting script.
    /// </summary>
    public sealed partial class Hp3ExpressRunThrough
    {
        static readonly bool _trace = Environment.GetEnvironmentVariable("HP3_TRACE") == "1";
        static readonly string _stopAfter = Environment.GetEnvironmentVariable("HP3_STOPAFTER");

        string F(Vector v) => FormattableString.Invariant($"({v.X:0},{v.Y:0},{v.Z:0})");

        /// <summary>
        /// Walks <paramref name="route"/> by input until <paramref name="done"/> holds (default: a new cut scene started);
        /// then lets the cut scene play out. A stuck route or a timeout ends the run with a <see cref="Failure"/>.
        /// </summary>
        /// <summary>The player within <paramref name="r"/> UU (2D) of (x, y).</summary>
        bool Near(float x, float y, float r) { var p = Player(); return p != null && new Vector(p.Location.X - x, p.Location.Y - y, 0f).Size() < r; }

        IEnumerable<DeviceInput> Walk(string beat, Func<bool> done, params Waypoint[] route)
        {
            int started = Started.Count;
            done ??= () => Started.Count > started || KWCutScene.Playing(w) != null;
            var ap = new Hp3Autopilot(w, route);
            int t = 0;
            Note($"walk {beat} from {F(Player()?.Location ?? default)} as {Player()?.ObjectName}");
            while (!done())
            {
                if (ap.Stuck || t++ > 60 * 180 || (ap.Done && t > 0 && _afterDone++ > 600))
                {
                    var p = Player();
                    Failure = $"walk {beat}: {(ap.Stuck ? "stuck" : ap.Done ? "route done, beat not reached" : "timeout")} at {F(p?.Location ?? default)} ({p?.Physics} {p?.GetStateName()})";
                    if (p != null && ap.Current != null)
                    {
                        var to = new Vector(ap.Current.At.X, ap.Current.At.Y, p.Location.Z);
                        var hit = p.Trace(out var hl, out var hn, to, p.Location, true, new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight));
                        Note($"  blocked by {hit?.ObjectName} ({hit?.GetType().Name} at {F(hit?.Location ?? default)} state {hit?.GetStateName()}) hit {F(hl)} n {F(hn)}");
                    }
                    break;
                }
                var din = default(DeviceInput);
                ap.Think(ref din);
                if (t % 150 == 60) Shot($"walk_{beat}_{t / 60}s");
                if (_trace && t % 30 == 0)
                {
                    var p = Player();
                    Note($"  {F(p.Location)} {p.Physics} {p.GetStateName()} cam {Hp3Game.GetHeroController(w)?.Camera?.Rotation.Yaw & 65535} → {ap.Current} in {din.aForward:0.0}/{din.aStrafe:0.0}/{din.aTurn:0.0}{((din.Buttons & DeviceButtons.Jump) != 0 ? " J" : "")}");
                }
                yield return din;
            }
            _afterDone = 0;
            Sidesteps += ap.Sidesteps;
            foreach (var l in ap.Log) Note("  " + l);
            Note($"walk {beat} {(Failure == null ? "done" : "FAILED")} at {F(Player()?.Location ?? default)}");
            if (Failure != null) yield break;
            foreach (var x in Wait(30)) yield return x;
            foreach (var x in WaitCut()) yield return x;
            Flush();
        }
        int _afterDone;

        /// <summary>Diagnostics: spawned actors drawn as sprites (not hidden, DT_Sprite with a texture).</summary>
        void NoteSprites()
        {
            foreach (var g in w.Actors.Where(a => a != null && !a.bDeleteMe && !a.bHidden && a.DrawType == EDrawType.DT_Sprite && !a.Texture.IsNone && !(a is Mover) && a.GetType().Name != "Actor").GroupBy(a => a.GetType().Name))
                Note($"  sprites {g.Key} x{g.Count()}: {string.Join(" ", g.Take(4).Select(a => a.ObjectName + "(" + a.Texture + ")" + F(a.Location)))}");
        }

        /// <summary>Snag side-steps the autopilot needed over the whole by-input run (0 = every route is clean).</summary>
        public int Sidesteps { get; private set; }

        string DoorState(string n) => A(n) is Mover m ? FormattableString.Invariant($"{n} key {m.KeyNum} {m.GetStateName()} at {F(m.Location)} rot {m.Rotation} keys {F(m.KeyPos[0])}/{m.KeyRot[0]} {F(m.KeyPos[1])}/{m.KeyRot[1]} num {m.NumKeys} mesh {m.StaticMesh} col {m.bCollideActors}/{m.bBlockActors}/{m.bBlockPlayers}") : n + " none";

        bool Stop(string beat) => Failure != null || string.Equals(_stopAfter, beat, StringComparison.OrdinalIgnoreCase);

        /// <summary>A waypoint at an actor's place.</summary>
        Waypoint At(string actor, float radius = 16f)
        {
            var a = A(actor);
            return a == null ? P(0, 0, name: actor + " (missing)") : new Waypoint { At = a.Location, Radius = radius, Name = actor };
        }

        IEnumerable<DeviceInput> ScriptByInput()
        {
            // Intro (0010Intro, NOBYPASS)
            foreach (var x in Wait(60)) yield return x;
            foreach (var x in WaitCut(150f)) yield return x;
            Note($"intro done: {Has("0010Intro")} harry at {F(Player().Location)}");
            if (Stop("intro")) yield break;

            // 0020 Alohomora tutorial: out of the compartment, along the corridor to the padlocked door
            Beat = "0020 alohomora";
            foreach (var x in Walk("0020", null, At("Trigger2", 8))) yield return x;
            if (Failure != null) yield break;
            foreach (var x in Cast("AlohomoraTrigger0")) yield return x;
            Alohomora = _locked != null;
            Shot("0020_padlock_open");
            Note($"0020 {Has("0020ADV1AloTut")}, alohomora {Alohomora}, door mover {(A("Mover35") as Mover)?.KeyNum}");
            if (Stop("0020")) yield break;

            // 0030 climb tutorial
            Beat = "0030-0050 climb, beans";
            foreach (var x in Walk("0030", null, At("Trigger6", 8))) yield return x;
            if (Stop("0030")) yield break;
            foreach (var x in Walk("0040", null, At("CutSceneTrigger6", 8))) yield return x;
            if (Stop("0040")) yield break;
            foreach (var x in Walk("0050", null, P(40, 5, 16), P(75, 5, 12, jump: true), At("Trigger20", 8))) yield return x;
            if (Stop("0050")) yield break;
            // (the second stack is too high to climb from the floor: a running jump at it grabs the ledge — 0040's lesson)
            // the beans on the far side of the stack
            var beans = w.AllActors<Jellybean>().Where(b => !b.bDeleteMe && b.Location.X > 150 && b.Location.X < 560).OrderBy(b => b.Location.X).ToList();
            Note($"beans ahead: {string.Join(" ", beans.Select(b => b.ObjectName + F(b.Location)))}");
            int n0 = Lead()?.GetInventoryCount("Jellybean") ?? 0;
            foreach (var b in beans)
            {
                if (b.bDeleteMe) continue;
                var bean = b;
                foreach (var x in Walk("bean " + b.ObjectName, () => bean.bDeleteMe, new Waypoint { At = b.Location, Radius = 6, Name = b.ObjectName.Text })) yield return x;
                if (Failure != null) yield break;
            }
            Shot("0050_bean_picked");
            Note($"0050 beans {n0} → {Lead()?.GetInventoryCount("Jellybean")}");
            if (Stop("beans")) yield break;

            // 0070 Rictusempra (Hermione): the door to the next carriage, then the tutorial
            Beat = "0070 rictusempra";
            foreach (var x in Walk("0070", null, At("Trigger21", 16), At("Trigger31", 8))) yield return x;
            if (Failure != null) yield break;
            foreach (var x in Cast("RictusempraTrigger0")) yield return x;
            Note($"0070 {Has("0070ADV1RictaTut")} ricta {_locked != null} congrat {Has("ADV1RictaCongrat")} player {Player()?.ObjectName}");
            if (Stop("0070")) yield break;

            // 0080 chests, 0090 save book
            Beat = "0080-0090 chest, save book";
            foreach (var x in Walk("0080", null, At("Trigger22", 8))) yield return x;
            if (Stop("0080")) yield break;
            // FB1126 T16: open the nearest Alohomora chest (the tutorial's) and see its beans spill.
            {
                var pl = Player();
                var chest = w.AllActors<KWGenericSpawner>().Where(s => !s.bDeleteMe && s.vulnerableToClass == typeof(AlohomoraSpell) && pl != null)
                    .OrderBy(s => (s.Location - pl.Location).Size()).FirstOrDefault();
                if (chest != null)
                {
                    var b0 = new HashSet<Jellybean>(w.AllActors<Jellybean>());
                    Note($"chest {chest.ObjectName} {F(chest.Location)} state {chest.GetStateName()} lives {chest.Lives}");
                    foreach (var x in AimAndCast(chest, 4f)) yield return x;
                    for (int k = 0; k < 60 * 3; k++) { yield return default; if (k == 90) Shot("0080_chest_open"); }
                    ChestBeans = w.AllActors<Jellybean>().Count(b => !b0.Contains(b));
                    Note($"chest {chest.ObjectName}: locked {_locked?.ObjectName} state {chest.GetStateName()} anim {chest.AnimSequence} beans spilled {ChestBeans}");
                }
            }
            // the luggage pile in the middle of the carriage (BlockingVolume23/102): round it on the right
            foreach (var x in Walk("0090", null, P(1440, -112, 24), P(1660, -112, 24), P(1720, 0, 24), At("Trigger19", 8))) yield return x;
            if (Stop("0090")) yield break;
            var book = A("SaveBook4");
            foreach (var x in Walk("save book", () => book == null || book.bDeleteMe, At("SaveBook4", 6))) yield return x;
            Shot("0090_savebook");
            // FB1126 T17: the chest on the crate beside the save book (HPGenericSpawner1).
            if (A("HPGenericSpawner1") is KWGenericSpawner c2 && !c2.bDeleteMe)
            {
                var b0 = new HashSet<Jellybean>(w.AllActors<Jellybean>());
                // in front of it (it faces -X), as the owner stood (shot 15)
                // the cage door (CageDoor1) opens with its padlock (AlohomoraTrigger1 -> Dispatcher26)
                foreach (var x in Walk("cage1", () => Near(1840f, -40f, 24f), P(1840f, -40f, 16))) yield return x;
                foreach (var x in Cast("AlohomoraTrigger1")) yield return x;
                Note($"cage door 1: key {(A("Mover16") as Mover)?.KeyNum} state {A("Mover16")?.GetStateName()}");
                foreach (var x in Walk("chest2", () => Near(c2.Location.X - 130f, c2.Location.Y, 24f), P(1840f, -140f, 16), P(c2.Location.X - 130f, c2.Location.Y, 16))) yield return x;
                if (Failure != null) yield break;
                int kk = 0;
                foreach (var x in AimAndCast(c2, 4f))
                {
                    if (kk++ % 30 == 0 && Environment.GetEnvironmentVariable("HP3_TRACE") == "1" && Hp3Game.GetHeroController(w)?.Cursor is Actor cu)
                        Note($"  aim {kk}: cursor {F(cu.Location)} state {cu.GetStateName()} touching {string.Join(",", cu.Touching.Where(t => t != null).Select(t => t.ObjectName))} r {cu.CollisionRadius} coll {cu.bCollideActors} hit {(cu as SelectCursor)?.aPossibleTarget?.ObjectName} {(cu as SelectCursor)?.aPossibleTarget?.GetType().Name}");
                    yield return x;
                }
                for (int k = 0; k < 60 * 3; k++) { yield return default; if (k == 90) Shot("0090_chest2_open"); }
                Chest2Beans = w.AllActors<Jellybean>().Count(b => !b0.Contains(b));
                Note($"chest {c2.ObjectName}: locked {_locked?.ObjectName} state {c2.GetStateName()} anim {c2.AnimSequence} beans spilled {Chest2Beans}; player {F(Player().Location)}");
                // back out of the cage to the corridor
                foreach (var x in Walk("cage1 out", () => Near(1840f, -20f, 24f), P(1960f, -150f, 16), P(1840f, -150f, 16), P(1840f, -20f, 16))) yield return x;
                if (Failure != null) yield break;
            }
            Note($"0080 {Has("0080ADV1ChestTut")} 0090 {Has("0090ADV1SaveTut")} save {CutLog.Lines(w).Any(l => l.StartsWith("save requested"))}");
            if (Stop("save")) yield break;

            // 0110 lock box (Ron) with the companions casting together, 0115 Lumos
            Beat = "0110-0115 lock box, lumos";
            foreach (var x in Walk("0110", null, At("Trigger32", 16), At("Trigger25", 8))) yield return x;
            if (Failure != null) yield break;
            Note($"0110 {Has("0110ADV1LockBoxTut")} player {Player()?.ObjectName}; trail {string.Join(",", Lead()?.TrailingChar.Select(t => t?.ObjectName.Text) ?? new string[0])}");
            for (int k = 0; k < 90; k++)
            {
                yield return new DeviceInput { Buttons = DeviceButtons.Fire };
                if (k == 60) Shot("0110_companions_cast");
                if ((k == 30 || k == 60 || k == 89) && Hp3Game.GetHeroController(w)?.Cursor is SpellCursor scur)
                    Note($"0110 cursor gestures {scur.SpellGestures.Count} state {scur.GetStateName()} target {scur.aCurrentTarget?.ObjectName} rot {scur.Rotation.Pitch} cursor {F(scur.Location)} desired {F(scur.vDesiredGestLoc)} canCast {scur.canCast()}: "
                         + string.Join("; ", scur.SpellGestures.Select(g => g == null ? "null" : $"{F(g.Location)} hidden {g.bHidden} r {g.GestureRadius}")));
            }
            foreach (var x in Cast("CompanionSpellTrigger0")) yield return x;
            Note($"0115 {Has("0115ADV1Lumos")} (lock box cast {_locked != null})");
            foreach (var x in Cast("gargoyle0")) yield return x;
            Note($"lumos {w.Level.PlayerHeroActor.bLumosOn} / player {Player()?.bLumosOn} gargoyle {A("gargoyle0")?.GetStateName()}");
            int started = Started.Count;
            foreach (var x in Walk("lumos", () => Started.Count > started || A("Mover23") is Mover m && m.KeyNum > 0, At("LumosTrigger0", 8))) yield return x;
            Shot("0115_lumos");
            if (Stop("lumos")) yield break;

            // Flying books (the pixie fight)
            Beat = "0120-0127 flying books";
            foreach (var x in Walk("0120", null, At("CutSceneTrigger10", 16))) yield return x;
            if (Failure != null) yield break;
            foreach (var x in Wait(60 * 4)) yield return x;
            Shot("0120_books");
            for (int round = 0; round < 40; round++)
            {
                var fb = w.AllActors<FlyingBook>().FirstOrDefault(b => !b.bDeleteMe && !b.IsInState("stateFallingToDeath"));
                if (fb == null) break;
                foreach (var x in Cast(fb.ObjectName.Text)) yield return x;
            }
            foreach (var x in Wait(60 * 2)) yield return x;
            Note($"books left {w.AllActors<FlyingBook>().Count(b => !b.bDeleteMe && !b.IsInState("stateFallingToDeath"))}; 0127 {Has("0127ADV1PixieExit")}");
            if (Stop("books")) yield break;

            // 0130 frog, 0140 swap
            Beat = "0130-0140 frog, swap";
            foreach (var x in Walk("0130", null, At("CutSceneTrigger7", 16))) yield return x;
            if (Stop("0130")) yield break;
            foreach (var x in Walk("0140", null, At("Trigger34", 16), At("CutSceneTrigger3", 16))) yield return x;
            Note($"0130 {Has("0130ADV1FrogTut")} 0140 {Has("0140ADV1Swap")} player {Player()?.ObjectName}");
            if (Stop("0140")) yield break;

            // 0150 Draco → Monster Book fight
            Beat = "0150 monster book";
            // the creature cages in the middle of the car: past them on the left
            foreach (var x in Walk("0150", null, P(4380, -130, 24), P(4620, -130, 24), At("CutSceneTrigger4", 16))) yield return x;
            if (Failure != null) yield break;
            var mb = (MonsterBook)A("MonsterBook0");
            Note($"0150 doors {DoorState("Mover19")} {DoorState("Mover30")}; {Has("0150ADV1Draco")} book {mb?.GetStateName()} health {mb?.Health}");
            bool fightShot = false;
            for (int round = 0; round < 400 && mb != null && mb.Health > 0; round++)
            {
                var page = w.AllActors<MonsterBookPage>().FirstOrDefault(p => !p.bDeleteMe && p.bIsAttacking);
                if (page == null) { foreach (var x in Wait(30)) yield return x; continue; }
                if (!fightShot) { fightShot = true; Shot("0150_page_attacks"); NoteSprites(); }
                foreach (var x in Cast(page.ObjectName.Text, 3f)) yield return x;
            }
            foreach (var x in WaitCut()) yield return x;
            Note($"book health {mb?.Health}; 0157 {Has("0157ADV1MBOMVictory")}; doors {DoorState("Mover19")} {DoorState("Mover30")} {DoorState("Mover12")}");
            if (Stop("0150")) yield break;

            // 0160 Dementor intro → the encounter → 0180 → level change
            Beat = "0160-0180 dementor";
            foreach (var x in Walk("0160", null, At("CutSceneTrigger1", 16))) yield return x;
            if (Failure != null) yield break;
            var enc = A("DementorEncounter0") as DementorEncounter;
            Note($"0160 {Has("0160ADV1DemIntro")} encounter {enc?.GetStateName()} player {Player()?.ObjectName} at {F(Player()?.Location ?? default)}");
            for (int round = 0; round < 60 && enc != null && !enc.bDeleteMe && Hp3Game.PendingTravel(w) == null; round++)
            {
                int i = enc.CurrentPuzzleIndex;
                var lt = i >= 0 && i < enc.PuzzleInfos.Count ? enc.PuzzleInfos[i].LockTrigger : null;
                if (lt != null && lt.bInitiallyActive)
                {
                    if (round < 2) Shot("0170_dementor_puzzle");
                    foreach (var x in Cast(lt.ObjectName.Text, 2f)) yield return x;
                }
                else foreach (var x in Wait(30)) yield return x;
            }
            foreach (var x in WaitCut()) yield return x;
            Flush();
            Travel = Hp3Game.PendingTravel(w);
            Beat = "travel";
            Note($"0180 {Has("0180ADV1DemExit")} travel {Travel}; companion shots {string.Join(", ", CompanionShots.Select(kv => kv.Key + ": " + kv.Value))}");
        }
    }
}
