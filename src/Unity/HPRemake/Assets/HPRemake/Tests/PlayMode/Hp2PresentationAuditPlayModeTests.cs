using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HP.Sim.Engine;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H2.15 (agents hp2visual, hp2leftB): presentation audit of every HP2 PC map — hubs, lessons, challenges, adventures, bosses, duels,
    /// Quidditch, the cut-scene maps. Each map runs in the live session (GameSession → Hp2Simulation → presenter, one player)
    /// with automation input (the level-start scene plays ~5 s, then HP2's skip key; then the player runs in circles,
    /// jumps and aims/casts, as -autoinput -autocast do). Every 30 ticks the presentation is compared with the simulation:
    ///  • not drawn: a DT_Mesh actor that is not hidden in the simulation without an active visual / enabled renderer;
    ///    hidden mismatch: a hidden simulation actor still drawn (players included);
    ///  • animation channels (Engine.AnimChannel actors with a sequence on an owner that is drawn) not passed to the presenter
    ///    (as FB1119 L73's Basilisk head);
    ///  • skeletal meshes held in the bind pose (no sequence drawn while the simulation plays one) or frozen (the simulation's
    ///    sequence/frame changes, the drawn pose does not; on screen only);
    ///  • missing textures (renderers using the magenta checker, materials without a texture);
    ///  • ParticleFX actors that emit in the simulation (bEmit, a rate, not hidden) without a presented particle;
    ///  • ambient sounds within their radius whose channel / clip never starts, and PlaySound events with missing clips
    ///    (clip state only: the run is muted, -mute).
    /// Captures at the level-start scene, after control, mid-play and at the end. Output: work\logs\unity\hp2leftB\&lt;tag&gt;\
    /// (&lt;map&gt;_*.png, &lt;map&gt;.log, audit.csv). The test reports; it fails only on a map that does not load or throws.
    ///   Unity -batchmode -mute -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode
    ///         -testFilter Hp2PresentationAudit [-auditMaps a,b,c] [-auditTicks N] [-auditTag name]
    /// </summary>
    public sealed class Hp2PresentationAuditPlayModeTests
    {
        const int W = 960, H = 540;

        /// <summary>Every HP2 PC map the game plays (level-select entries "Map@GSTATEnnn" for maps visited more than once).</summary>
        public static readonly (string entry, string group)[] Maps =
        {
            ("PrivetDr", "cut scenes"), ("FlyingFordCutScene", "cut scenes"), ("Adv1Willow", "adventure"), ("Grounds_Night", "hub"),
            ("Transition", "hub"), ("Entryhall_hub", "hub"), ("Grandstaircase_hub", "lesson (Rictusempra)"), ("Grounds_hub", "hub"),
            ("Ch1Rictusempra", "challenge"), ("Grandstaircase_hub@GSTATE050", "lesson (Skurge)"), ("Ch2Skurge", "challenge + boss (Peeves)"),
            ("Entryhall_hub@GSTATE040", "lesson (potions)"), ("Adv3DungeonQuest", "adventure"),
            ("Quidditch_Intro@GSTATE035", "Quidditch"), ("Quidditch@GSTATE040", "Quidditch"),
            ("Grounds_hub@GSTATE080", "lesson (Diffindo)"), ("Ch3Diffindo", "challenge"), ("Adv4Greenhouse", "adventure"),
            ("Adv6Goyle", "adventure"), ("Adv7SlythComRoom", "adventure"), ("Grandstaircase_hub@GSTATE130", "lesson (Spongify)"),
            ("Ch4Spongify", "challenge"), ("Ch6WizardCard", "challenge"), ("Sepia_Hallway", "adventure"), ("Ch7Gryffindor", "challenge"),
            ("Adv8Forest", "adventure"), ("Adv9Aragog", "adventure + boss (Aragog)"), ("Adv11aCorridor", "adventure"),
            ("Adv11bSecrets", "adventure"), ("Adv12Chamber", "boss (Basilisk)"), ("GreatHall_G", "hub"), ("BeanRewardRoom", "hub"),
            ("Credits", "cut scenes"),
            ("Duel01", "duel"), ("Duel02", "duel"), ("Duel03", "duel"), ("Duel04", "duel"), ("Duel05", "duel"),
            ("Duel06", "duel"), ("Duel07", "duel"), ("Duel08", "duel"), ("Duel09", "duel"), ("Duel10", "duel"),
        };

        /// <summary>Story values of the audit entries the level select does not list (Hp2Simulation.StoryTravelFor returns null).</summary>
        static Dictionary<string, object> ExtraTravel(string map, string state)
        {
            string gs = null, from = null;
            switch ((map + "@" + state).ToLowerInvariant())
            {
                case "entryhall_hub@gstate040": gs = "GSTATE040"; from = "Grandstaircase_hub"; break;   // Snape's potion lesson (H2.9)
                case "quidditch_intro@gstate035": gs = "GSTATE035"; from = "Grounds_hub"; break;
                case "quidditch@gstate040": gs = "GSTATE040"; from = "Grounds_hub"; break;
            }
            return gs == null ? null : new Dictionary<string, object> { ["CurrentGameState"] = gs, ["PreviousLevelName"] = from };
        }

        static int ArgInt(string name, int def)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase) && int.TryParse(a[i + 1], out int v)) return v;
            return def;
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < a.Length; i++) if (a[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
            return null;
        }

        static string OutDir()
        {
            var hp2 = GameContentSource.FindHp2Root();
            string repo = hp2 != null ? Path.GetFullPath(Path.Combine(hp2, "..", "..", "..")) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2leftB", Arg("-auditTag") ?? "audit");
            Directory.CreateDirectory(d);
            return d;
        }

        // ============================================================================================ per-map record

        public sealed class Finding
        {
            public string Kind, Key;
            public int Count;
            public string Example;
        }

        public sealed class MapAudit
        {
            public string Entry, Group, Error = "";
            public int Ticks, Samples, MaxActors, MeshActors, SkeletalSeen;
            public readonly Dictionary<(string, string), Finding> Findings = new Dictionary<(string, string), Finding>();
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Warnings = new List<string>();
            public readonly HashSet<string> ChannelsDrawn = new HashSet<string>();
            public int ParticleSystemsSeen, ParticleSystemsDrawn, AmbientInRange, AmbientPlaying, SoundsStarted, SoundsMissing;

            public void Add(string kind, string key, string example)
            {
                if (!Findings.TryGetValue((kind, key), out var f)) Findings[(kind, key)] = f = new Finding { Kind = kind, Key = key, Example = example };
                f.Count++;
            }

            public int Count(string kind) => Findings.Values.Where(f => f.Kind == kind).Select(f => f.Key).Distinct().Count();
            public string Keys(string kind, int max = 6) => string.Join("; ", Findings.Values.Where(f => f.Kind == kind).OrderByDescending(f => f.Count).Take(max).Select(f => $"{f.Key}×{f.Count}"));
        }

        sealed class ActorTrack
        {
            public string LastSeq;
            public float LastFrame;
            public Vector3 LastSig;
            public int Changing, FrozenRun, MaxFrozenRun;
            public bool SigKnown;
        }

        // ============================================================================================ the test

        [UnityTest, Timeout(14400000)]
        public IEnumerator Hp2PresentationAudit_EveryMap()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            string dir = OutDir();
            int ticks = ArgInt("-auditTicks", 2400);
            var only = Arg("-auditMaps")?.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            var list = Maps.Where(m => only == null || only.Any(o => string.Equals(o, m.entry, StringComparison.OrdinalIgnoreCase)
                                                                     || string.Equals(o, m.entry.Split('@')[0], StringComparison.OrdinalIgnoreCase))).ToList();
            var results = new List<MapAudit>();
            var failures = new List<string>();
            TempSettings();
            foreach (var (entry, group) in list)
            {
                var a = new MapAudit { Entry = entry, Group = group };
                results.Add(a);
                yield return AuditMap(a, dir, ticks);
                File.WriteAllText(Path.Combine(dir, Safe(entry) + ".log"), a.Log.ToString());
                if (a.Error.Length > 0) failures.Add($"{entry}: {a.Error}");
                File.WriteAllText(Path.Combine(dir, "audit.csv"), Csv(results));
                File.WriteAllText(Path.Combine(dir, "audit.md"), Markdown(results));
                GameContentSource.SharedHp2?.ClearUnityObjects();
                yield return Frames(2);
            }
            DestroySettings();
            Assert.That(failures, Is.Empty, string.Join(" | ", failures));
        }

        /// <summary>
        /// H2.15 regression check on the gaps the audit found and fixed: the duellist and head-look channels are drawn
        /// (Duel01, Quidditch), hidden Harry is not drawn (Credits), and HP2 meshes placed with their centre in solid space
        /// are drawn (Ch1 wall candles, Ch2's ghosts and Peeves, Adv9's mushroom lights and Aragog, the Flying Ford's
        /// Boeing). 600 ticks per map; fails on any not-drawn, hidden-drawn or channel-not-passed finding.
        /// </summary>
        [UnityTest, Timeout(3600000)]
        public IEnumerator Hp2PresentationAudit_FixedGaps()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            string dir = Path.Combine(OutDir(), "fixedgaps");
            Directory.CreateDirectory(dir);
            var failures = new List<string>();
            TempSettings();
            foreach (var entry in new[] { "Credits", "Duel01", "Quidditch@GSTATE040", "Ch1Rictusempra", "Ch2Skurge", "Adv9Aragog", "FlyingFordCutScene" })
            {
                var a = new MapAudit { Entry = entry, Group = "fixed gaps" };
                yield return AuditMap(a, dir, 600);
                File.WriteAllText(Path.Combine(dir, Safe(entry) + ".log"), a.Log.ToString());
                if (a.Error.Length > 0) failures.Add($"{entry}: {a.Error}");
                foreach (var k in new[] { "not-drawn", "hidden-drawn", "player-not-drawn", "player-hidden-drawn", "channel-not-passed" })
                    if (a.Count(k) > 0) failures.Add($"{entry}: {k} {a.Keys(k)}");
                GameContentSource.SharedHp2?.ClearUnityObjects();
                yield return Frames(2);
            }
            DestroySettings();
            Assert.That(failures, Is.Empty, string.Join(" | ", failures));
        }

        static string Safe(string s) => s.Replace('@', '_');

        IEnumerator AuditMap(MapAudit a, string dir, int ticks)
        {
            string map = Hp2Simulation.SplitStoryEntry(a.Entry, out var state);
            var pad = InputSystem.AddDevice<Gamepad>("hp2audit_" + Safe(a.Entry));
            GameSession s = null;
            GameUi ui = null;
            Application.LogCallback onLog = (msg, st, type) =>
            {
                if (type == LogType.Exception || type == LogType.Error) { a.Warnings.Add("ERROR " + msg); if (a.Error.Length == 0 && type == LogType.Exception) a.Error = "exception: " + First(msg); }
                else if (type == LogType.Warning && a.Warnings.Count < 400) a.Warnings.Add(msg);
            };
            Application.logMessageReceived += onLog;
            bool inScene = false;
            int sceneTicks = 0, controlAt = -1;
            Func<int, int, PlayerInputFrame?> input = (tick, slot) =>
            {
                if (slot != 0) return null;
                var f = PlayerInputFrame.Neutral;
                if (inScene)
                {
                    // the level-start scene plays ~5 s (captured), then HP2's skip key (Enter, held; pressed every 20 ticks)
                    if (sceneTicks > 300) { f.Buttons |= PlayerButtons.SkipCutScene; if (tick % 20 == 0) f.Pressed |= PlayerButtons.SkipCutScene; }
                    return f;
                }
                // -autoinput: run in circles and jump; -autocast: aim (Fire held) 1 s of every 3 s, then release (cast)
                f.aForward = 1f;
                f.aTurn = (tick / 240) % 2 == 0 ? 0.35f : -0.35f;
                if (tick % 150 == 0) { f.Buttons |= PlayerButtons.Jump; f.Pressed |= PlayerButtons.Jump; }
                if (tick % 180 < 60) { f.Buttons |= PlayerButtons.Fire; if (tick % 180 == 0) f.Pressed |= PlayerButtons.Fire; }
                if (tick % 600 == 300) { f.Buttons |= PlayerButtons.DuelCycleSpell; f.Pressed |= PlayerButtons.DuelCycleSpell; }
                return f;
            };
            try
            {
                var opt = new SessionOptions
                {
                    Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                    JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = true, Hp2StoryState = state,
                    Hp2Travel = ExtraTravel(map, state), ScriptedInput = input, DisableCutSceneSkip = true,
                };
                s = GameSession.Create(opt);
                if (s.Hp2Sim == null) a.Error = "no HP2 simulation: " + s.Message;
                else
                {
                    s.AutoSaves = false;
                    s.Audio.EventLog = new List<string>();
                    ui = GameUi.Create(null, true, W, H);
                    ui.DebugOverlay = false;
                    ui.AttachSession(s);
                }
            }
            catch (Exception ex) { a.Error = "create: " + ex.GetType().Name + ": " + First(ex.Message); }
            yield return Frames(3);
            if (s != null && s.Hp2Sim != null)
            {
                s.Runner.AutoRun = false;
                var track = new Dictionary<int, ActorTrack>();
                var everParticles = new Dictionary<int, (string cls, int emitting, int maxParticles)>();
                var ambientSeen = new Dictionary<(int, string), bool>();
                bool shotScene = false, shotControl = false, shotMid = false;
                var sim = s.Hp2Sim;
                AuditTextures(a, s, "load");
                for (int t = 0; t < ticks; t++)
                {
                    inScene = sim.InCutScene(0);
                    if (inScene) sceneTicks++;
                    else if (controlAt < 0 && t > 30) controlAt = t;
                    try { s.Runner.StepOnce(); }
                    catch (Exception ex) { a.Error = $"tick {t}: {ex.GetType().Name}: {First(ex.Message)}"; break; }
                    a.Ticks = t + 1;
                    if (s.Hp2Sim != sim || s.Runner.Paused || sim.PendingTravel != null) { a.Log.AppendLine($"{t}: level change requested ({sim.PendingTravel}) — stop"); break; }
                    if (t % 10 == 0) yield return null;
                    if (t % 30 == 29)
                    {
                        yield return null;   // the presenter's LateUpdate draws this tick's state
                        Sample(a, s, track, everParticles, ambientSeen, t);
                    }
                    if (!shotScene && inScene && sceneTicks == 120) { shotScene = true; yield return Shot(a, s, ui, dir, "scene"); }
                    if (!shotControl && controlAt >= 0 && t == controlAt + 60) { shotControl = true; yield return Shot(a, s, ui, dir, "control"); }
                    if (!shotMid && t == ticks / 2) { shotMid = true; yield return Shot(a, s, ui, dir, "mid"); }
                }
                if (a.Error.Length == 0 || a.Ticks > 0) yield return Shot(a, s, ui, dir, "end");
                AuditTextures(a, s, "end");
                foreach (var kv in everParticles)
                    if (kv.Value.emitting >= 2 && kv.Value.maxParticles == 0) a.Add("particles-none", kv.Value.cls, $"actor {kv.Key} emitting in {kv.Value.emitting} samples, no particle presented");
                a.ParticleSystemsSeen = everParticles.Count(kv => kv.Value.emitting > 0);
                a.ParticleSystemsDrawn = everParticles.Count(kv => kv.Value.maxParticles > 0);
                foreach (var kv in ambientSeen) { a.AmbientInRange++; if (kv.Value) a.AmbientPlaying++; else a.Add("ambient-silent", kv.Key.Item2, $"actor {kv.Key.Item1}"); }
                if (s.Audio != null)
                {
                    foreach (var line in s.Audio.EventLog)
                    {
                        var c = line.Split(',');
                        if (c.Length < 8) continue;
                        if (c[7] == "started") a.SoundsStarted++;
                        else if (c[7] == "missing") { a.SoundsMissing++; a.Add("sound-missing", c[2], line); }
                    }
                    foreach (var m in s.Audio.MissingClips) a.Add("sound-missing", m, "clip not loaded");
                }
                foreach (var kv in track) if (kv.Value.MaxFrozenRun >= 3) { }   // logged in Sample
                a.Log.AppendLine($"control at tick {controlAt}, scene ticks {sceneTicks}, ticks run {a.Ticks}, samples {a.Samples}");
                a.Log.AppendLine($"channels drawn: {string.Join(", ", a.ChannelsDrawn)}");
                a.Log.AppendLine($"particles: {a.ParticleSystemsDrawn}/{a.ParticleSystemsSeen} emitting systems presented; ambient playing {a.AmbientPlaying}/{a.AmbientInRange}; sounds started {a.SoundsStarted}, missing {a.SoundsMissing}");
                foreach (var f in a.Findings.Values.OrderBy(f => f.Kind).ThenByDescending(f => f.Count)) a.Log.AppendLine($"[{f.Kind}] {f.Key} ×{f.Count}: {f.Example}");
                a.Log.AppendLine("warnings:");
                foreach (var w in a.Warnings.Distinct().Take(120)) a.Log.AppendLine("  " + First(w));
            }
            Application.logMessageReceived -= onLog;
            if (ui != null) UnityEngine.Object.Destroy(ui.gameObject);
            if (s != null) UnityEngine.Object.Destroy(s.gameObject);
            InputSystem.RemoveDevice(pad);
            yield return Frames(3);
            Debug.Log($"[H2.15 audit] {a.Entry}: {a.Ticks} ticks, findings {a.Findings.Count} {a.Error}");
        }

        static string First(string m) { if (m == null) return ""; int i = m.IndexOf('\n'); return (i >= 0 ? m.Substring(0, i) : m).Trim(); }

        IEnumerator Shot(MapAudit a, GameSession s, GameUi ui, string dir, string name)
        {
            s.Runner.ResetInterpolation();
            yield return Frames(2);
            try { File.WriteAllBytes(Path.Combine(dir, $"{Safe(a.Entry)}_{name}.png"), s.CapturePng(ui != null ? ui.UiTexture : null)); a.Log.AppendLine($"{s.Sim.Tick}: shot {name}"); }
            catch (Exception ex) { a.Log.AppendLine("capture failed: " + ex.Message); }
        }

        // ============================================================================================ checks

        static bool Drawn(GameObject go, out bool visible)
        {
            visible = false;
            if (go == null || !go.activeInHierarchy) return false;
            bool any = false;
            foreach (var rr in go.GetComponentsInChildren<Renderer>())
                if (rr.enabled && rr.gameObject.activeInHierarchy) { any = true; if (rr.isVisible) visible = true; }
            return any;
        }

        static Vector3 PoseSignature(UnrealAnimator anim)
        {
            if (anim == null || anim.Bones == null) return Vector3.zero;
            var sum = Vector3.zero;
            var root = anim.transform;
            foreach (var t in anim.Bones) if (t != null) sum += root.InverseTransformPoint(t.position) * 1.37f + t.localRotation.eulerAngles * 0.001f;
            return sum;
        }

        /// <summary>The drawn sequence has the same pose at its start and middle (a held pose such as a closed chest's 'Start'
        /// loop): a frozen-looking actor is then right. Evaluated on the animator and restored.</summary>
        static bool StaticSequence(UnrealAnimator anim)
        {
            if (anim == null || anim.Bones == null || anim.Sequence < 0) return false;
            float keep = anim.Time, len = anim.Length;
            anim.Time = 0f; anim.Apply(); var a0 = PoseSignature(anim);
            anim.Time = len * 0.37f; anim.Apply(); var a1 = PoseSignature(anim);
            anim.Time = len * 0.74f; anim.Apply(); var a2 = PoseSignature(anim);
            anim.Time = keep; anim.Apply();
            return (a0 - a1).sqrMagnitude < 1e-6f && (a0 - a2).sqrMagnitude < 1e-6f;
        }

        static string Who(in SimActorState st) => $"{st.ClassName}{(st.Name != null ? " " + st.Name : "")}";

        void Sample(MapAudit a, GameSession s, Dictionary<int, ActorTrack> track, Dictionary<int, (string cls, int emitting, int maxParticles)> particles,
                    Dictionary<(int, string), bool> ambient, int t)
        {
            a.Samples++;
            var sim = s.Hp2Sim;
            var states = s.Runner.CurrentStates;
            a.MaxActors = Math.Max(a.MaxActors, states.Count);
            var byId = new Dictionary<int, SimActorState>();
            var channelExported = new HashSet<int>();
            foreach (var st in states) { byId[st.Id] = st; if (st.ChannelOwnerId != 0) channelExported.Add(st.Id); }
            int mesh = 0;
            foreach (var st in states)
            {
                if (st.IsViewCamera) continue;
                var go = s.Presenter.VisualOf(st.Id);
                bool drawn = Drawn(go, out bool visible);
                // not drawn / hidden mismatch
                if (st.DrawType == 2 && !string.IsNullOrEmpty(st.Mesh))
                {
                    if (!st.Hidden)
                    {
                        mesh++;
                        if (!drawn)
                            a.Add(st.PlayerSlot >= 0 ? "player-not-drawn" : "not-drawn", $"{st.ClassName} ({st.Mesh})",
                                  $"{Who(st)} at ({st.X:0},{st.Y:0},{st.Z:0}) r {st.CollisionRadius:0} h {st.CollisionHeight:0} visual {(go == null ? "none" : go.activeInHierarchy ? "no renderer" : "inactive")} [{s.Presenter.DescribeVisual(st.Id)}] t{t}");
                    }
                    else if (drawn)
                        a.Add(st.PlayerSlot >= 0 ? "player-hidden-drawn" : "hidden-drawn", $"{st.ClassName} ({st.Mesh})", $"{Who(st)} t{t}");
                }
                else if ((st.DrawType == 1 || st.DrawType == 5 || st.DrawType == 7) && !st.Hidden && !string.IsNullOrEmpty(st.Texture) && !drawn)
                    a.Add("sprite-not-drawn", $"{st.ClassName} ({st.Texture})", $"{Who(st)} t{t}");
                // skeletal: bind pose / frozen (on screen only)
                var anim = s.Presenter.AnimatorOf(st.Id);
                if (anim != null && drawn && !st.Hidden)
                {
                    a.SkeletalSeen++;
                    bool simSeq = !string.IsNullOrEmpty(st.AnimSequence) && !string.Equals(st.AnimSequence, "None", StringComparison.OrdinalIgnoreCase);
                    // only when the drawn mesh has the simulated sequence (props carry AnimSequence 'Fighter' and have none)
                    bool meshHasSeq = simSeq && anim.AnimAsset != null && anim.AnimAsset.SequenceIndex(st.AnimSequence) >= 0;
                    if (meshHasSeq && anim.Sequence < 0 && !(anim.SequenceName ?? "").StartsWith("alt:") && visible)
                        a.Add("bind-pose", $"{st.ClassName} ({st.AnimSequence})", $"{Who(st)} source {s.Presenter.AnimSource(st.Id)} t{t}");
                    if (!track.TryGetValue(st.Id, out var tr)) track[st.Id] = tr = new ActorTrack();
                    var sig = PoseSignature(anim);
                    bool simChanged = meshHasSeq && (st.AnimSequence != tr.LastSeq || Math.Abs(st.AnimFrame - tr.LastFrame) > 0.02f);
                    bool poseChanged = !tr.SigKnown || (sig - tr.LastSig).sqrMagnitude > 1e-6f;
                    if (simChanged && !poseChanged && visible && anim.Bones != null)
                    {
                        tr.FrozenRun++;
                        if (tr.FrozenRun == 3)
                            a.Add(StaticSequence(anim) ? "static-sequence" : "frozen", $"{st.ClassName} ({st.AnimSequence})", $"{Who(st)} sim {st.AnimSequence}@{st.AnimFrame:0.00} drawn {anim.SequenceName}@{anim.Time:0.00}s/{anim.Length:0.00}s frames {(anim.Sequence >= 0 ? anim.AnimAsset.Sequence(anim.Sequence).NumFrames : -1)} source {s.Presenter.AnimSource(st.Id)} t{t}");
                    }
                    else tr.FrozenRun = 0;
                    tr.LastSeq = st.AnimSequence; tr.LastFrame = st.AnimFrame; tr.LastSig = sig; tr.SigKnown = true;
                    if (anim.ChannelCount > 0) foreach (var c in anim.DescribeChannels()) a.ChannelsDrawn.Add(st.ClassName + ":" + c.Split(' ')[0]);
                }
            }
            a.MeshActors = Math.Max(a.MeshActors, mesh);
            // animation channels not passed (L73's class of gap)
            foreach (var act in sim.World.Actors)
            {
                if (!(act is HP.Game.HP2.Engine.AnimChannel ch) || ch.bDeleteMe || ch.Owner == null || ch.Owner.bDeleteMe || ch.AnimSequence.IsNone) continue;
                if (channelExported.Contains(ch.ActorId)) continue;
                if (!byId.TryGetValue(ch.Owner.ActorId, out var ost) || ost.Hidden) continue;
                if (!Drawn(s.Presenter.VisualOf(ch.Owner.ActorId), out _)) continue;
                // Harry's channel is exported only while he combines (HarryAnimType AT_Combine): the original rule.
                if (ch is cHarryAnimChannel && ch.Owner is harry hh && hh.HarryAnimType != EAnimType.AT_Combine) continue;
                // the duellist's channel likewise while DuellistAnimType is AT_Combine (H2.15)
                if (ch is cAnimChannel && ch.Owner is Duellist dd && dd.DuellistAnimType != EAnimType.AT_Combine) continue;
                // head look while watching (bAnimNotReplaceable; Idle leaves it replaceable)
                if (ch is HP.Game.HP2.Engine.cHeadLookAnimChannel && !ch.bAnimNotReplaceable) continue;
                a.Add("channel-not-passed", $"{ch.ClassName} on {ch.Owner.ClassName}", $"seq {ch.AnimSequence.Text}@{ch.AnimFrame:0.00} owner {ch.Owner.ObjectName} body {ch.Owner.AnimSequence} t{t}");
            }
            // particles
            var counts = new Dictionary<int, int>();
            if (s.Particles != null) foreach (var (id, n) in s.Particles.SystemCounts) counts[id] = n;
            foreach (var act in sim.World.Actors)
            {
                if (!(act is HP.Game.HP2.Engine.ParticleFX fx) || fx.bDeleteMe) continue;
                bool emitting = fx.bEmit && !fx.bHidden && fx.ParticlesPerSec.Base > 0f;
                particles.TryGetValue(fx.ActorId, out var p);
                if (p.cls == null) p.cls = fx.ClassName;
                if (emitting) p.emitting++;
                if (counts.TryGetValue(fx.ActorId, out int n)) p.maxParticles = Math.Max(p.maxParticles, n);
                particles[fx.ActorId] = p;
            }
            // ambient sounds within radius of the listener: a channel with the sound and a playing source
            if (s.Audio != null && s.Audio.Listener != null && s.Audio.Mixer != null)
            {
                var lp = UnrealSpace.ToUnreal(s.Audio.Listener.position);
                var amb = new List<AmbientSoundState>();
                (sim as IPresentationSource).ReadAmbientSounds(amb);
                foreach (var am in amb)
                {
                    float r = Ue1AudioMixer.AmbientRadius(am.SoundRadius);
                    float dx = am.X - lp.X, dy = am.Y - lp.Y, dz = am.Z - lp.Z;
                    if (dx * dx + dy * dy + dz * dz > r * r * 0.81f) continue;   // well inside the radius
                    var key = (am.ActorId, am.Sound);
                    bool playing = false;
                    var chs = s.Audio.Mixer.Channels;
                    for (int i = 0; i < chs.Length; i++)
                        if (chs[i].Active && chs[i].ActorId == am.ActorId && string.Equals(chs[i].Sound, am.Sound, StringComparison.OrdinalIgnoreCase) && s.Audio.SourcePlaying(i)) { playing = true; break; }
                    ambient.TryGetValue(key, out bool was);
                    if (!playing && !was)
                    {
                        int active = 0; bool chan = false;
                        for (int i = 0; i < chs.Length; i++) { if (chs[i].Active) active++; if (chs[i].Active && chs[i].ActorId == am.ActorId) chan = true; }
                        a.Log.AppendLine($"t{t}: ambient {am.Sound} actor {am.ActorId} not playing: channel {(chan ? "yes" : "no")}, {active}/{chs.Length} channels active, dist {Math.Sqrt(dx * dx + dy * dy + dz * dz):0} radius {r:0}");
                    }
                    ambient[key] = was || playing;
                }
            }
        }

        /// <summary>Renderers drawing the missing-texture checker or a UE1 material without a texture.</summary>
        static void AuditTextures(MapAudit a, GameSession s, string when)
        {
            int missing = 0, untextured = 0, total = 0;
            var roots = new List<GameObject>();
            if (s.Level != null) roots.Add(s.Level.gameObject);
            if (s.Presenter != null) roots.Add(s.Presenter.gameObject);
            foreach (var root in roots)
                foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        total++;
                        var tex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                        if (tex != null && tex.name == "HPRemake.Missing") { missing++; a.Add("texture-missing", m.name, $"{r.name} ({when})"); }
                        else if (tex == null && m.HasProperty("_MainTex") && m.shader != null && m.shader.name.StartsWith("HPRemake/UE1")) { untextured++; a.Add("texture-none", m.name, $"{r.name} ({when})"); }
                    }
            a.Log.AppendLine($"textures ({when}): {total} material slots, {missing} missing-checker, {untextured} without a texture");
        }

        // ============================================================================================ report

        static readonly string[] Kinds =
        {
            "not-drawn", "hidden-drawn", "player-not-drawn", "player-hidden-drawn", "sprite-not-drawn", "channel-not-passed", "bind-pose", "frozen", "static-sequence",
            "texture-missing", "texture-none", "particles-none", "ambient-silent", "sound-missing",
        };

        static string Csv(List<MapAudit> rs)
        {
            var sb = new StringBuilder("map,group,ticks,samples,actors,mesh_actors,error," + string.Join(",", Kinds) + ",particles_drawn,particles_seen,ambient_playing,ambient_in_range,sounds_started,channels_drawn\n");
            foreach (var r in rs)
            {
                sb.Append(r.Entry).Append(',').Append(r.Group).Append(',').Append(r.Ticks).Append(',').Append(r.Samples).Append(',').Append(r.MaxActors).Append(',')
                  .Append(r.MeshActors).Append(",\"").Append(r.Error.Replace('"', '\'')).Append('"');
                foreach (var k in Kinds) sb.Append(',').Append(r.Count(k));
                sb.Append(',').Append(r.ParticleSystemsDrawn).Append(',').Append(r.ParticleSystemsSeen).Append(',').Append(r.AmbientPlaying).Append(',').Append(r.AmbientInRange)
                  .Append(',').Append(r.SoundsStarted).Append(",\"").Append(string.Join(" ", r.ChannelsDrawn)).Append("\"\n");
            }
            return sb.ToString();
        }

        static string Markdown(List<MapAudit> rs)
        {
            var sb = new StringBuilder();
            foreach (var r in rs)
            {
                sb.Append($"### {r.Entry} ({r.Group}) — {r.Ticks} ticks{(r.Error.Length > 0 ? ", ERROR " + r.Error : "")}\n");
                foreach (var k in Kinds) { string keys = r.Keys(k); if (keys.Length > 0) sb.Append($"* {k}: {keys}\n"); }
                sb.Append($"* particles {r.ParticleSystemsDrawn}/{r.ParticleSystemsSeen}, ambient {r.AmbientPlaying}/{r.AmbientInRange}, sounds started {r.SoundsStarted}, channels [{string.Join(" ", r.ChannelsDrawn)}]\n\n");
            }
            return sb.ToString();
        }
    }
}
