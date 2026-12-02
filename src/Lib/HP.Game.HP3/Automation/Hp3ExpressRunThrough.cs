using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.Automation
{
    /// <summary>
    /// Automation (not the original; H3.3 part 6): HP3_Adv1Express from the intro to the 0180 DemExit level change, beat by
    /// beat, as one player input per tick. Shared by the simulation test (Hp3RunThroughTests), the Unity PlayMode
    /// run-through and the player's <c>-hp3runthrough</c> capture, so all three play the same script.
    /// The player is placed at each beat's trigger (walking between beats is not scripted; ledges have their own test) and
    /// does what the beat asks through the real input path: aims with the camera (turn/look axes) while holding fire,
    /// releases on lock-on (AimAndCast), touches pickups. Between ticks the driver only teleports the player's pawn
    /// (SetLocation / FancySetLocation) — everything else is the game reacting to input.
    /// Use: call <see cref="Next"/> once before every simulation tick (single player, slot 0); it returns that tick's input,
    /// or null when the run is over (<see cref="Done"/>). <see cref="TakeShot"/> names a moment worth a capture.
    /// </summary>
    public sealed partial class Hp3ExpressRunThrough
    {
        readonly World w;
        readonly IEnumerator<DeviceInput> _it;
        public readonly StringBuilder Log = new StringBuilder();
        /// <summary>Cut scenes in the order they started (KWCutScene.ScriptFileName, upper case).</summary>
        public readonly List<string> Started = new List<string>();
        /// <summary>The beat being played ("intro", "0020 alohomora", …).</summary>
        public string Beat { get; private set; } = "intro";
        public bool Done { get; private set; }
        public bool Alohomora { get; private set; }
        public string Travel { get; private set; }
        /// <summary>A beat failed (a cut scene did not end): the run stops.</summary>
        public string Failure { get; private set; }
        /// <summary>Ticks driven.</summary>
        public int Ticks { get; private set; }

        readonly Queue<string> _shots = new Queue<string>();
        string _playing;
        int _playingTicks, _logged;

        /// <summary>
        /// H3.11: true = the player walks between the beats by input (<see cref="Hp3Autopilot"/>: camera turn + forward/
        /// strafe, jumps, climbs) instead of being teleported to each beat's trigger.
        /// </summary>
        public bool ByInput { get; }

        public Hp3ExpressRunThrough(World world, bool byInput = false)
        {
            w = world ?? throw new ArgumentNullException(nameof(world));
            ByInput = byInput;
            _it = (byInput ? ScriptByInput() : Script()).GetEnumerator();
        }

        /// <summary>The input for the next tick (call once per tick, before stepping), null when the run is over.</summary>
        public DeviceInput? Next()
        {
            if (Done) return null;
            ObserveCutScene();
            if (!_it.MoveNext()) { Done = true; Flush(); return null; }
            Ticks++;
            return _it.Current;
        }

        /// <summary>A capture name requested since the last call (beat moments and cut scenes 2 s in), null when none.</summary>
        public string TakeShot() => _shots.Count > 0 ? _shots.Dequeue() : null;

        public bool Has(string scene) => Started.Contains(scene.ToUpperInvariant());

        void Shot(string name) => _shots.Enqueue($"{Started.Count:00}_{Safe(name)}");
        static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        void Note(string s) => Log.AppendLine($"t{w.Level.TimeSeconds:0.0} {s}");

        /// <summary>Companion shots (a companion's combat controller entering stateShootAtTarget), per beat.</summary>
        public readonly Dictionary<string, int> CompanionShots = new Dictionary<string, int>();
        readonly Dictionary<Pawn, bool> _shooting = new Dictionary<Pawn, bool>();
        /// <summary>H3.11: every controller state the heroes' controllers were seen in.</summary>
        public readonly HashSet<string> CompanionStates = new HashSet<string>();
        readonly Dictionary<Pawn, string> _ctrlState = new Dictionary<Pawn, string>();
        /// <summary>H3.11: the objectives (dialogue tags) the cut scenes set.</summary>
        public readonly HashSet<string> Objectives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>FB1126 T14: companion jumps of more than 60 UU in a tick outside cut scenes, seen by the camera / not.</summary>
        public int CompanionJumpsSeen { get; private set; }
        public int CompanionJumpsHidden { get; private set; }
        readonly Dictionary<Pawn, Vector> _lastLoc = new Dictionary<Pawn, Vector>();
        int _onPawnTicks;
        /// <summary>FB1126 T15: ticks a hero stood on another pawn outside cut scenes.</summary>
        public int HeroOnPawnTicks => _onPawnTicks;

        /// <summary>FB1126 T21: cut scenes in which a hero's cast channels were still blended in 2 s after the start.</summary>
        public readonly HashSet<string> CastInCut = new HashSet<string>();

        void ObserveCompanions()
        {
            if (Hp3Game.GetHeroController(w)?.Cursor is SpellCursor gcur && gcur.SpellGestures.Count > GesturesAtLockBox) GesturesAtLockBox = gcur.SpellGestures.Count;
            var jcam = Hp3Game.GetHeroController(w)?.Camera;
            bool cut = KWCutScene.Playing(w) != null;
            if (cut && _playingTicks > 120)
                foreach (var hc in w.AllActors<HPCharacter>())
                    if (hc is HPHeroPawn && Math.Max(hc.CastChAlpha0, hc.CastChAlpha1) > 0.05f && CastInCut.Add(_playing))
                        Note($"T21: {hc.ObjectName} still casting in {_playing} ({hc.GetStateName()}, {hc.CastChSeq0}@{hc.CastChAlpha0:0.00} {hc.CastChSeq1}@{hc.CastChAlpha1:0.00})");
            foreach (var h in w.AllActors<HPHeroPawn>())
            {
                if (_lastLoc.TryGetValue(h, out var lp) && !cut && h.Controller is KWAIController && (h.Location - lp).Size() > 60f)
                {
                    bool seen = jcam != null && jcam.CameraCanSeeYou(h.Location);
                    if (seen) CompanionJumpsSeen++; else CompanionJumpsHidden++;
                    Note($"companion {h.ObjectName} jumped {(h.Location - lp).Size():0} UU ({(seen ? "seen" : "hidden")}) in {h.Controller.GetStateName()}");
                }
                _lastLoc[h] = h.Location;
                // FB1126 T15: a hero standing on another pawn (Harry on Hermione's head after the first switch).
                if (h.Base is Pawn bp && !cut)
                {
                    _onPawnTicks++;
                    if (_onPawnTicks % 120 == 1) Note($"{h.ObjectName} stands on {bp.ObjectName} ({h.Controller?.GetStateName()}, {h.GetStateName()}) at {h.Location}");
                }
            }
            foreach (var h in w.AllActors<HPHeroPawn>())
            {
                if (h.Controller != null)
                {
                    string st = h.Controller.GetStateName().Text;
                    _ctrlState.TryGetValue(h, out var prev);
                    // H3.11: captures of the companions' idle states and of every bump line as it starts.
                    if (st != prev && (st == "DoingBumpLine" || (!CompanionStates.Contains(st) && (st == "IdleWanderCorral" || st == "IdleWander" || st == "stateRandomIdleAnim" || st == "DoNotBlockCamera"))))
                        Shot(st + "_" + h.ObjectName.Text);
                    _ctrlState[h] = st;
                    CompanionStates.Add(st);
                }
                bool s = h.Controller is HPCompanionCombatController c && c.IsInState("stateShootAtTarget");
                _shooting.TryGetValue(h, out bool was);
                if (s && !was)
                {
                    CompanionShots.TryGetValue(Beat, out int n);
                    CompanionShots[Beat] = n + 1;
                    if (n == 0) Note($"companion {h.ObjectName} ({h.Controller.GetType().Name}) shoots");
                }
                _shooting[h] = s;
            }
        }

        /// <summary>H3.11 round 4: spawned students (HPGenericStudentSpawner) seen, and how many came into the camera's
        /// view walking (a capture of the first three, 1 s after they come into view within 900 UU).</summary>
        public readonly HashSet<string> Students = new HashSet<string>();
        public int StudentsSeenWalking { get; private set; }
        /// <summary>FB1126 T16: beans the opened 0080 chest spilled.</summary>
        public int ChestBeans { get; private set; }
        /// <summary>FB1126 T19: the cursor's spell gestures while the companions cast at the lock box.</summary>
        public int GesturesAtLockBox { get; private set; }
        /// <summary>FB1126 T17: beans the chest by the save book spilled.</summary>
        public int Chest2Beans { get; private set; }
        readonly Dictionary<Pawn, int> _studentInView = new Dictionary<Pawn, int>();

        void ObserveStudents()
        {
            var cam = Hp3Game.GetHeroController(w)?.Camera;
            foreach (var s in w.AllActors<HPGenericStudent>())
            {
                if (s.SpawnedBy == null || s.bDeleteMe) continue;
                if (Students.Add(s.ObjectName.Text)) Note($"student {s.ObjectName} spawned at {s.Location} ({s.RouteName} from {s.FirstStopOnRoute})");
                bool view = cam != null && cam.CameraCanSeeYou(s.Location) && (s.Location - cam.Location).Size() < 900f && s.Velocity.Size() > 20f;
                _studentInView.TryGetValue(s, out int n);
                n = view ? n + 1 : 0;
                _studentInView[s] = n;
                if (n == 60)
                {
                    StudentsSeenWalking++;
                    if (StudentsSeenWalking <= 3) Shot("student_" + s.ObjectName.Text);
                }
            }
        }

        /// <summary>H3.11 round 4: the largest neck turn (SetBoneRotation from HeadLookManager) seen per pawn, and a capture
        /// the first time a speaker's neck is turned more than 3000 (head-look during a bump line).</summary>
        public readonly Dictionary<string, int> HeadTurns = new Dictionary<string, int>();
        bool _headShot;

        void ObserveHeadLook()
        {
            foreach (var k in w.AllActors<KWPawn>())
            {
                if (k.bDeleteMe || k.BoneTurnBone0.IsNone) continue;
                var r = k.BoneTurn0;
                int m = Math.Max(Math.Abs(r.Pitch), Math.Max(Math.Abs(r.Yaw), Math.Abs(r.Roll)));
                if (m == 0) continue;
                HeadTurns.TryGetValue(k.ObjectName.Text, out int was);
                if (m > was) HeadTurns[k.ObjectName.Text] = m;
                if (!_headShot && m > 3000) { _headShot = true; Shot("headlook_" + k.ObjectName.Text); Note($"head-look: {k.ObjectName} neck {r}"); }
            }
        }

        void ObserveCutScene()
        {
            ObserveCompanions();
            ObserveStudents();
            ObserveHeadLook();
            if (w.Level.InventoryCarrierPawn is harry hh && !string.IsNullOrEmpty(hh.PlayerObjectiveDialogTag)) Objectives.Add(hh.PlayerObjectiveDialogTag);
            var p = KWCutScene.Playing(w)?.ScriptFileName;
            if (p != _playing)
            {
                if (p != null) { Started.Add(p); Note($"cut scene {p}"); }
                _playing = p;
                _playingTicks = 0;
            }
            else if (p != null && ++_playingTicks == 120) Shot(p);
        }

        void Flush()
        {
            var l = CutLog.Lines(w);
            for (; _logged < l.Count; _logged++) if (!l[_logged].StartsWith("  ")) Log.AppendLine("    log: " + l[_logged]);
        }

        Actor A(string n) => w.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && string.Equals(a.ObjectName.Text, n, StringComparison.OrdinalIgnoreCase));
        Pawn Player() => Hp3Game.GetHeroController(w)?.Pawn;
        KWPawn Lead() => Player() as KWPawn;

        static readonly DeviceInput None = default;

        IEnumerable<DeviceInput> Wait(int ticks)
        {
            for (int i = 0; i < ticks; i++) yield return None;
        }

        /// <summary>Waits until no cut scene plays (max <paramref name="maxSeconds"/>), then 0.5 s.</summary>
        IEnumerable<DeviceInput> WaitCut(float maxSeconds = 100f)
        {
            int i = 0;
            for (; i < 60 * maxSeconds && KWCutScene.Playing(w) != null; i++) yield return None;
            if (KWCutScene.Playing(w) != null)
            {
                foreach (var h in w.AllActors<HPHeroPawn>())
                    Note($"STUCK in {KWCutScene.Playing(w)?.ScriptFileName}: {h.ObjectName} state {h.GetStateName()} phys {h.Physics} ctrl {h.Controller?.GetType().Name}/{h.Controller?.GetStateName()} at {h.Location}");
                Failure = "cut scene stuck: " + KWCutScene.Playing(w)?.ScriptFileName;
                yield break;
            }
            foreach (var x in Wait(30)) yield return x;
        }

        /// <summary>Places the player at an actor (its trigger) and plays what it starts.</summary>
        IEnumerable<DeviceInput> Go(string n, string shot = null)
        {
            var t = A(n);
            var p = Player();
            if (t == null || p == null) { Note($"go {n}: missing ({t}, {p})"); yield break; }
            bool ok = p.SetLocation(t.Location + new Vector(0f, 0f, 10f)) || Hp3Game.FancySetLocation(p, t.Location);
            Note($"go {n} ({t.GetType().Name} ev {t.Event}) as {p.ObjectName}: {ok} at {p.Location}");
            if (shot != null) Shot(shot);
            foreach (var x in Wait(30)) yield return x;
            foreach (var x in WaitCut()) yield return x;
            Flush();
        }

        Actor _locked;

        /// <summary>
        /// One aim-and-cast: the camera is steered toward <paramref name="target"/> with the turn/look axes while fire is
        /// held (from 1/3 s on); fire is released as soon as the spell cursor locks on (or after <paramref name="maxHold"/> s).
        /// </summary>
        IEnumerable<DeviceInput> AimAndCast(Actor target, float maxHold)
        {
            var hc = Hp3Game.GetHeroController(w);
            _locked = null;
            if (hc == null || target == null) yield break;
            for (int t = 0; t < 60 * maxHold; t++)
            {
                var cam = hc.rCameraRot();
                var want = (target.Location - hc.vCameraStart()).Rotation();
                int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
                yield return new DeviceInput
                {
                    aTurn = Math.Clamp(dy / 3000f, -1f, 1f),
                    aLookUp = Math.Clamp(dp / 3000f, -1f, 1f),
                    Buttons = t >= 20 ? DeviceButtons.Fire : DeviceButtons.None,
                };
                if (t == 40) Shot("aim_" + target.ObjectName.Text);
                if (hc.Cursor is SpellCursor sc && sc.aCurrentTarget != null) { _locked = sc.aCurrentTarget; break; }
            }
            for (int i = 0; i < 6; i++) yield return new DeviceInput { Buttons = _locked != null ? DeviceButtons.None : DeviceButtons.Fire };
        }

        IEnumerable<DeviceInput> Cast(string n, float maxHold = 4f)
        {
            var t = A(n);
            if (t == null) { Note($"cast {n}: missing"); _locked = null; yield break; }
            foreach (var x in AimAndCast(t, maxHold)) yield return x;
            Note($"cast at {n} as {Player()?.ObjectName}: locked {_locked?.ObjectName}");
            var cast = _locked;
            foreach (var x in Wait(60 * 3)) yield return x;
            foreach (var x in WaitCut()) yield return x;
            Flush();
            _locked = cast;
        }

        IEnumerable<DeviceInput> Script()
        {
            // Intro (0010Intro, NOBYPASS)
            foreach (var x in Wait(60)) yield return x;
            foreach (var x in WaitCut(150f)) yield return x;
            Note($"intro done: {Has("0010Intro")}");
            if (Failure != null) yield break;

            // 0020 Alohomora tutorial: the padlock
            Beat = "0020 alohomora";
            foreach (var x in Go("Trigger2")) yield return x;
            foreach (var x in Cast("AlohomoraTrigger0")) yield return x;
            Alohomora = _locked != null;
            Shot("0020_padlock_open");
            Note($"0020 {Has("0020ADV1AloTut")}, alohomora {Alohomora}, door mover {(A("Mover35") as Mover)?.KeyNum}");

            // 0030/0040/0050: climb, jump-climb, beans (the mounts: Hp3GameplayTests)
            Beat = "0030-0050 climb, beans";
            foreach (var x in Go("Trigger6")) yield return x;
            foreach (var x in Go("CutSceneTrigger6")) yield return x;
            foreach (var x in Go("Trigger20")) yield return x;
            int n = 0;
            foreach (var b in w.AllActors<Jellybean>().Take(3).ToList())
            {
                Player()?.SetLocation(b.Location + new Vector(0, 0, 20));
                foreach (var x in Wait(10)) yield return x;
                if (n++ == 0) Shot("0050_bean_picked");
            }
            foreach (var x in Wait(30)) yield return x;
            Note($"0030 {Has("0030ADV1ClimbTut")} 0040 {Has("0040ADV1JmpClimbTut")} 0050 {Has("0050ADV1BeanTut")} beans {((KWPawn)w.Level.PlayerHeroActor).GetInventoryCount("Jellybean")}");

            // 0070 Rictusempra (Hermione)
            Beat = "0070 rictusempra";
            foreach (var x in Go("Trigger21")) yield return x;
            foreach (var x in Go("Trigger31")) yield return x;
            foreach (var x in Cast("RictusempraTrigger0")) yield return x;
            Note($"0070 {Has("0070ADV1RictaTut")} ricta {_locked != null} congrat {Has("ADV1RictaCongrat")} player {Player()?.ObjectName}");

            // 0080 chests, 0090 save book
            Beat = "0080-0090 chest, save book";
            foreach (var x in Go("Trigger22")) yield return x;
            foreach (var x in Go("Trigger19")) yield return x;
            foreach (var x in Go("SaveBook4", "0090_savebook")) yield return x;
            Note($"0080 {Has("0080ADV1ChestTut")} 0090 {Has("0090ADV1SaveTut")} save {CutLog.Lines(w).Any(l => l.StartsWith("save requested"))}");

            // 0110 lock box (Ron) with the companions casting together, 0115 Lumos
            Beat = "0110-0115 lock box, lumos";
            foreach (var x in Go("Trigger32")) yield return x;
            foreach (var x in Go("Trigger25")) yield return x;
            Note($"0110 {Has("0110ADV1LockBoxTut")} player {Player()?.ObjectName}; trail {string.Join(",", Lead()?.TrailingChar.Select(t => t?.ObjectName.Text) ?? new string[0])}");
            for (int k = 0; k < 90; k++)
            {
                yield return new DeviceInput { Buttons = DeviceButtons.Fire };
                if (k == 60) Shot("0110_companions_cast");
            }
            foreach (var x in Cast("CompanionSpellTrigger0")) yield return x;
            Note($"0115 {Has("0115ADV1Lumos")} (lock box cast {_locked != null})");
            foreach (var x in Cast("gargoyle0")) yield return x;
            Note($"lumos {w.Level.PlayerHeroActor.bLumosOn} / player {Player()?.bLumosOn} gargoyle {A("gargoyle0")?.GetStateName()}");
            foreach (var x in Go("LumosTrigger0", "0115_lumos")) yield return x;

            // Flying books (the pixie fight)
            Beat = "0120-0127 flying books";
            foreach (var x in Go("Trigger27")) yield return x;
            foreach (var x in Go("CutSceneTrigger10")) yield return x;
            foreach (var x in Wait(60 * 4)) yield return x;
            Shot("0120_books");
            // H3.4: the books fly and throw now (Poxie stateMove/stateAttack): a cast may lock onto another book or
            // miss a moving one, so the script casts at a live book until none is left (bounded).
            for (int round = 0; round < 40; round++)
            {
                var fb = w.AllActors<FlyingBook>().FirstOrDefault(b => !b.bDeleteMe && !b.IsInState("stateFallingToDeath"));
                if (fb == null) break;
                foreach (var x in Cast(fb.ObjectName.Text)) yield return x;
            }
            foreach (var x in Wait(60 * 2)) yield return x;
            Note($"books left {w.AllActors<FlyingBook>().Count(b => !b.bDeleteMe && !b.IsInState("stateFallingToDeath"))}; 0127 {Has("0127ADV1PixieExit")}");

            // 0130 frog, 0140 swap
            Beat = "0130-0140 frog, swap";
            foreach (var x in Go("CutSceneTrigger7")) yield return x;
            foreach (var x in Go("Trigger34")) yield return x;
            foreach (var x in Go("CutSceneTrigger3")) yield return x;
            Note($"0130 {Has("0130ADV1FrogTut")} 0140 {Has("0140ADV1Swap")} player {Player()?.ObjectName}");

            // 0150 Draco → Monster Book fight
            Beat = "0150 monster book";
            foreach (var x in Go("CutSceneTrigger4")) yield return x;
            var book = (MonsterBook)A("MonsterBook0");
            Note($"0150 {Has("0150ADV1Draco")} book {book?.GetStateName()} health {book?.Health}; companions {string.Join(", ", w.AllActors<HPHeroPawn>().Select(h => $"{h.ObjectName}:{h.Controller?.GetType().Name}/{h.Controller?.GetStateName()}"))}");
            bool fightShot = false;
            for (int round = 0; round < 400 && book != null && book.Health > 0; round++)
            {
                var page = w.AllActors<MonsterBookPage>().FirstOrDefault(p => !p.bDeleteMe && p.bIsAttacking);
                if (page == null) { foreach (var x in Wait(30)) yield return x; continue; }
                if (!fightShot) { fightShot = true; Shot("0150_page_attacks"); }
                foreach (var x in Cast(page.ObjectName.Text, 3f)) yield return x;
            }
            Note($"book health {book?.Health}; 0157 {Has("0157ADV1MBOMVictory")}");

            // 0160 Dementor intro → the encounter → 0180 → level change
            Beat = "0160-0180 dementor";
            foreach (var x in Go("CutSceneTrigger1")) yield return x;
            var enc = A("DementorEncounter0") as DementorEncounter;
            Note($"0160 {Has("0160ADV1DemIntro")} encounter {enc?.GetStateName()} player {Player()?.ObjectName}");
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
