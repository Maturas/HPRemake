using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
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
    /// FB1126 (agent hp3fb), muted (-mute), hidden batch editor:
    /// • T26: the spell sign (HGame.SpellGesture) is drawn on every rendered frame while it is shown — its one-particle
    ///   GestureSprite (0.1 s life) is respawned in place as UE2's UpdateParticles does (it blinked).
    /// • T30: the masked spell-sign WetTextures (RictusWet1, CarpeRetractumWet1: palette entry 0 pure red) are uploaded
    ///   with index 0 transparent black — no red squares.
    /// • T34: the DADA intro narrator's lines play at pitch 1 (22,050 Hz mono clips).
    /// Captures/logs: work\logs\unity\hp3_unity\fb1126\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Fb
    /// </summary>
    public sealed class Hp3FbPlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "fb1126", sub);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public string Dir;
            public readonly StringBuilder Log = new StringBuilder();
            public Func<int, int, PlayerInputFrame?> Input;
            public Hp3Simulation Sim => S.Hp3Sim;
            public World W => Sim.World;

            public void Shot(string name)
            {
                var png = S.CapturePng(Ui.UiTexture);
                File.WriteAllBytes(Path.Combine(Dir, $"{name}_t{S.Sim.Tick}.png"), png);
                Note($"shot {name}");
            }

            public void Note(string what) => Log.AppendLine($"{S.Sim.Tick},{what}");
        }

        IEnumerator Start(Run r, string map)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            var pad = InputSystem.AddDevice<Gamepad>("hp3fbpad");
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => r.Input != null ? r.Input(tick, slot) : PlayerInputFrame.Neutral,
            };
            r.S = GameSession.Create(opt);
            Assert.That(r.S.Hp3Sim, Is.Not.Null, r.S.Message);
            r.S.Runner.AutoRun = false;
            r.S.AutoSaves = false;
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            yield return Frames(3);
        }

        void Finish(Run r, string name)
        {
            r.Note("end");
            File.WriteAllText(Path.Combine(r.Dir, name + ".log"), r.Log.ToString());
            Debug.Log($"[HP3 FB1126 test] {name}:\n{r.Log}");
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp3fb")).ToList()) InputSystem.RemoveDevice(d);
            DestroySettings();
        }

        static PlayerInputFrame Frame(DeviceInput d) => new PlayerInputFrame
        {
            aForward = d.aForward, aStrafe = d.aStrafe, aTurn = d.aTurn, aLookUp = d.aLookUp, aUp = d.aUp,
            Buttons = (PlayerButtons)(ushort)d.Buttons, Pressed = (PlayerButtons)(ushort)d.Pressed,
        };

        [UnityTest, Timeout(600000)]
        public IEnumerator HeroDeath_RestoresCheckpoint_OrRestartsWithAnEmptySlot()
        {
            var r = new Run();
            try
            {
                yield return Start(r, "HP3_Ch1CarpeRetractum");
                var s = r.S;
                string saves = Path.Combine(Path.GetTempPath(), $"hpremake_hp3_death_{Guid.NewGuid():N}");
                s.Saves = new SaveStore(saves);
                s.SelectedSlot = 2;
                for (int i = 0; i < 4200 && (i < 120 || KWCutScene.Playing(r.W) != null); i++)
                    s.Runner.StepOnce();
                Assert.That(KWCutScene.Playing(r.W), Is.Null);
                var hero = (HPHeroPawn)r.Sim.Host.PlayerPawnOf(0);
                Assert.That(hero, Is.TypeOf<Ron>());
                Assert.That(hero.Health, Is.Positive);
                int healthy = hero.Health;
                Assert.That(s.SaveTo(2, "savepoint", true), s.Message);
                int savedTick = s.Sim.Tick;
                hero.KillPawn();
                for (int i = 0; i < 600 && !s.Runner.Paused; i++) s.Runner.StepOnce();
                Assert.That(s.Runner.Paused, Is.True, "death queues the load for the frame boundary");
                yield return Frames(2);
                Assert.That(s.LoadLog, Has.Count.EqualTo(1));
                Assert.That(s.LoadLog[0], Does.StartWith("2:HP3_Ch1CarpeRetractum"));
                Assert.That(s.Sim.Tick, Is.EqualTo(savedTick));
                var restored = (HPHeroPawn)r.Sim.Host.PlayerPawnOf(0);
                Assert.That(restored.Health, Is.EqualTo(healthy));
                Assert.That(r.Sim.PendingLoad, Is.False);
                Assert.That(s.Runner.Paused, Is.False);

                s.SelectedSlot = 3;
                restored.KillPawn();
                for (int i = 0; i < 600 && !s.Runner.Paused; i++) s.Runner.StepOnce();
                yield return Frames(2);
                Assert.That(s.LoadLog, Has.Count.EqualTo(2));
                Assert.That(s.LoadLog[1], Does.StartWith("restart:HP3_Ch1CarpeRetractum"));
                Assert.That(s.Sim.Tick, Is.LessThan(5));
                Assert.That(((HPHeroPawn)r.Sim.Host.PlayerPawnOf(0)).Health, Is.Positive);
            }
            finally
            {
                if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
                if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
                foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp3fb")).ToList()) InputSystem.RemoveDevice(d);
                DestroySettings();
            }
        }

        /// <summary>Pixels of an uploaded texture that are strong red (the bad palette entry 0).</summary>
        static int RedPixels(Texture2D t)
        {
            int n = 0;
            foreach (var p in t.GetPixels32()) if (p.r > 200 && p.g < 40 && p.b < 40) n++;
            return n;
        }

        /// <summary>
        /// T26 + T30: the run-through to the 0020 padlock; harry aims at AlohomoraTrigger0 and holds the lock for 3 s,
        /// one simulation step per rendered frame (60 Hz presentation clock): the sign's GestureSprite must be drawn on
        /// every frame the gesture is shown. Then (test-only, labelled) the shown gesture is switched to Rictusempra and
        /// Carpe Retractum to capture their signs; their masked textures hold no red.
        /// </summary>
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Hp3Fb_T26_T30_SpellSigns()
        {
            var r = new Run { Dir = OutDir("t26_t30") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
            bool manual = false;
            PlayerInputFrame manualInput = PlayerInputFrame.Neutral;
            r.Input = (tick, slot) => slot != 0 ? PlayerInputFrame.Neutral : manual ? manualInput : run.Next() is DeviceInput d ? Frame(d) : PlayerInputFrame.Neutral;
            int k = 0;
            // ---- to the padlock beat, idle (no cut scene)
            while (k < 60 * 300)
            {
                r.S.Runner.StepOnce();
                k++;
                if (k % 8 == 0) yield return null;
                if (run.Beat == "0020 alohomora" && KWCutScene.Playing(w) == null && k > 60) break;
            }
            Assert.That(run.Beat, Is.EqualTo("0020 alohomora"), "did not reach the padlock");
            // as the sim test (Hp3Fix2Tests): harry at Trigger2, the Alohomora tutorial's talk, then he aims himself
            manual = true;
            var harry = (HPCharacter)w.Level.PlayerHeroActor;
            var t2 = w.Actors.First(a => a != null && a.ObjectName == "Trigger2");
            harry.SetLocation(t2.Location + new HP.Sim.Vector(0, 0, 10));
            for (int i = 0; i < 30; i++) { r.S.Runner.StepOnce(); if (i % 8 == 0) yield return null; }
            for (int i = 0; i < 60 * 60 && KWCutScene.Playing(w) != null; i++) { r.S.Runner.StepOnce(); if (i % 8 == 0) yield return null; }
            r.Note("at the padlock, cut scenes done");
            var hc = Hp3Game.GetHeroController(w);
            var sc = (SpellCursor)hc.Cursor;
            var alo = w.Actors.First(a => a != null && a.ObjectName == "AlohomoraTrigger0");
            var p = r.S.Ue2Emitters;
            int lockedAt = -1, shown = 0, gaps = 0, frames = 0;
            var gapLog = new List<string>();
            Time.captureFramerate = 60;
            for (int t = 0; t < 60 * 10; t++)
            {
                var cam = hc.rCameraRot();
                var want = (alo.Location - hc.vCameraStart()).Rotation();
                int dy = (short)(want.Yaw - cam.Yaw), dp = (short)(want.Pitch - cam.Pitch);
                bool hold = lockedAt < 0 || t < lockedAt + 240;
                manualInput = new PlayerInputFrame
                {
                    aTurn = Mathf.Clamp(dy / 3000f, -1f, 1f), aLookUp = Mathf.Clamp(dp / 3000f, -1f, 1f),
                    Buttons = hold ? PlayerButtons.Fire : PlayerButtons.None, Pressed = t == 0 ? PlayerButtons.Fire : PlayerButtons.None,
                };
                r.S.Runner.StepOnce();
                yield return null;   // one rendered frame per step: the presenter draws (LateUpdate)
                frames++;
                if (lockedAt < 0 && sc.aCurrentTarget != null) { lockedAt = t; r.Note($"locked t{t}"); }
                var g = sc.SpellGestures.FirstOrDefault();
                bool visible = g != null && !g.bHidden && p.ClassesSeen.Contains("SpellGesture");
                if (visible)
                {
                    shown++;
                    p.DrawnByClass.TryGetValue("SpellGesture#0", out int drawn);
                    // the system needs its first spawn frame
                    if (drawn == 0 && shown > 2) { gaps++; if (gapLog.Count < 20) gapLog.Add($"t{t} gesture shown, GestureSprite not drawn"); }
                    if (shown == 60) { r.S.Runner.ResetInterpolation(); yield return Frames(1); r.Shot("t26_alohomora_sign"); }
                    if (shown == 120)
                    {
                        // T30 (test only, labelled): the same shown gesture with the Rictusempra and Carpe Retractum signs.
                        g.GestureSpellClass = typeof(RictusempraSpell);
                        yield return Frames(20);
                        r.Shot("t30_rictusempra_sign");
                        g.GestureSpellClass = typeof(RetractumSpell);
                        yield return Frames(20);
                        r.Shot("t30_carpe_sign");
                        g.GestureSpellClass = typeof(AlohomoraSpell);
                    }
                }
                if (lockedAt >= 0 && t > lockedAt + 300) break;
            }
            Time.captureFramerate = 0;
            foreach (var s in gapLog) r.Note(s);
            r.Note($"T26: frames {frames}, gesture shown {shown}, GestureSprite missing on {gaps}");
            // T30: the uploaded (masked) sign textures vs the unmasked upload.
            var tex = r.S.Level.Source.Textures;
            var report = new List<string>();
            int red = 0;
            foreach (var name in new[] { "HGame.SpellFX.RictusWet1", "HGame.SpellFX.CarpeRetractumWet1", "HGame.SpellFX.AlohomoraWet1" })
            {
                var masked = tex.Get(name)?.Texture as Texture2D;
                var plain = tex.Get(name, false)?.Texture as Texture2D;
                int rm = masked != null ? RedPixels(masked) : -1, rp = plain != null ? RedPixels(plain) : -1;
                red += Math.Max(rm, 0);
                report.Add($"{name}: masked upload red px {rm} (of {masked?.width * masked?.height}), unmasked {rp}");
            }
            foreach (var s in report) r.Note("T30 " + s);
            Finish(r, "t26_t30");
            Assert.That(lockedAt, Is.GreaterThanOrEqualTo(0), "never locked on the padlock");
            Assert.That(shown, Is.GreaterThan(100), "the sign was not shown long enough");
            Assert.That(gaps, Is.EqualTo(0), "the spell sign blinked:\n" + string.Join("\n", gapLog));
            Assert.That(red, Is.EqualTo(0), string.Join("\n", report));
        }

        /// <summary>
        /// T33: Lupin's Expecto Patronum charge (0180 DemExit's StartCasting → PatronumDementorSpell.StateCharge) — here on
        /// the Express's Lupin after the intro (test set-up, labelled: the cut scene itself is ~8 minutes into the level):
        /// the charge loop (AmbientSound spell_patronus_charge) plays on a mixer channel and the light ring
        /// (PatBodyChargeEmitter) is drawn travelling along his arm (shoulder → hand → wand tip).
        /// </summary>
        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fb_T33_PatronusCharge()
        {
            var r = new Run { Dir = OutDir("t33") };
            yield return Start(r, "HP3_Adv1Express");
            if (r.S == null) yield break;
            var w = r.W;
            for (int k = 0; k < 60 * 150 && !(k > 120 && KWCutScene.Playing(w) == null); k++) { r.S.Runner.StepOnce(); if (k % 8 == 0) yield return null; }
            // T29 (same session): a hit on harry fades the health portraits in (HPHeroPawn.TakeDamage → FadeHudItem(0)).
            var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(w));
            var healthItem = hud?.HudItems.Count > 0 ? hud.HudItems[0] : null;
            bool hudBefore = healthItem != null && healthItem.IsDrawn;
            var harry = (KWPawn)w.Level.PlayerHeroActor;
            harry.TakeDamage(5, null, harry.Location, HP.Sim.Vector.Zero, "Bitten");
            for (int i = 0; i < 40; i++) { r.S.Runner.StepOnce(); yield return null; }
            bool hudAfter = healthItem != null && healthItem.IsDrawn;
            r.S.Runner.ResetInterpolation(); yield return Frames(1);
            r.Shot("t29_health_hud_after_hit");
            r.Note($"T29: health HUD drawn before the hit {hudBefore}, 40 ticks after {hudAfter} ({healthItem?.GetStateName()})");
            Assert.That(hudBefore, Is.False, "idle in play");
            Assert.That(hudAfter, Is.True, "a hit shows the health portraits");
            var lupin = w.Actors.OfType<HPCharacter>().FirstOrDefault(a => a.GetType().Name == "Lupin" && !a.bDeleteMe);
            Assert.That(lupin, Is.Not.Null, "Lupin");
            lupin.ShowWeapon(true);
            lupin.StopCasting();
            lupin.StartCasting(typeof(PatronumDementorSpell));
            r.Note($"Lupin {lupin.ObjectName} state {lupin.GetStateName()} wand {lupin.Wand?.ObjectName}");
            var p = r.S.Ue2Emitters;
            int ringFrames = 0, chargeSoundFrames = 0, frames = 0;
            float worst = 0f;
            var path = new List<string>();
            for (int t = 0; t < 110; t++)
            {
                r.S.Runner.StepOnce();
                yield return null;
                frames++;
                var spell = w.Actors.OfType<PatronumSpell>().FirstOrDefault(s => !s.bDeleteMe);
                if (r.S.Audio.Mixer.Channels.Any(c => c.Active && c.Sound != null && c.Sound.IndexOf("spell_patronus_charge", StringComparison.OrdinalIgnoreCase) >= 0)) chargeSoundFrames++;
                var ring = spell?.BodyChargeEffect;
                if (ring != null && p.DrawnByClass.TryGetValue("PatBodyChargeEmitter", out int n) && n > 0)
                {
                    ringFrames++;
                    var at = p.DrawnLocation(ring.ActorId);
                    if (at.HasValue)
                    {
                        float d = (at.Value - UnrealSpace.ToUnity(lupin.Location.X, lupin.Location.Y, lupin.Location.Z)).magnitude / UnrealSpace.UnitScale;
                        worst = Mathf.Max(worst, d);
                        if (t % 15 == 0) path.Add($"t{t} ring {d:0} UU from Lupin's origin, segment {spell.currentMIndex}, alpha {ring.lastAlpha:0.00}, charge {spell.GetChargePercent():0.00}");
                    }
                }
                if (t == 45 || t == 90)
                {
                    r.S.Runner.ResetInterpolation(); yield return Frames(1);
                    r.Shot("t33_charge_" + t);
                }
            }
            foreach (var s in path) r.Note(s);
            r.Note($"T33: frames {frames}, ring drawn {ringFrames}, charge sound playing {chargeSoundFrames}, ring at most {worst:0} UU from Lupin");
            Finish(r, "t33");
            Assert.That(chargeSoundFrames, Is.GreaterThan(60), "the charge sound");
            Assert.That(ringFrames, Is.GreaterThan(60), "the light ring");
            Assert.That(worst, Is.LessThan(120f), "the ring stays on Lupin's arm");
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Fb_ExpressBookAndPatronus()
        {
            var root = GameContentSource.FindHp3Root();
            if (root == null) Assert.Ignore("HP3 install missing");
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(root)), "work", "logs", "unity", "hp3_unity", "express_bosses");
            Directory.CreateDirectory(dir);
            var r = new Run { Dir = dir };
            yield return Start(r, "HP3_Adv1Express");
            var w = r.W;
            try
            {
                var route = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(w, byInput: true);
                r.Input = (tick, slot) => slot == 0 && route.Next() is DeviceInput input ? Frame(input) : PlayerInputFrame.Neutral;
                var book = w.AllActors<MonsterBook>().Single();
                var lupin = w.AllActors<Lupin>().Single();
                int lastHealth = -1, ringFrames = 0;
                bool sawBattleEnd = false, sawRelease = false;
                while (!route.Done && r.S.Sim.Tick < 60 * 650)
                {
                    r.S.Runner.StepOnce();
                    if (r.S.Sim.Tick % 30 == 0) yield return null;
                    if (route.Beat == "0150 monster book" && book.Health != lastHealth)
                    {
                        lastHealth = book.Health;
                        int pages = w.AllActors<MonsterBookPage>().Count();
                        r.S.Runner.ResetInterpolation();
                        yield return Frames(2);
                        r.Note($"book health {book.Health}, live pages {pages}, ended {book.bBattleEnded}, HUD {Hp3HudRenderer.LastItems(0)}");
                        r.Shot($"book_health_{book.Health}");
                        if (book.Health == 0 && book.bBattleEnded)
                        {
                            Assert.That(pages, Is.EqualTo(0), "no page survives the end of the fight");
                            sawBattleEnd = true;
                        }
                    }
                    if (!(lupin.Controller is KWCutController scene) || scene.ScriptFileName != "0180ADV1DEMEXIT") continue;
                    if (lupin.Wand?.currentSpell is PatronumSpell charge && charge.IsInState("StateCharge"))
                    {
                        yield return null;
                        Assert.That(lupin.AnimSequence.Text, Is.EqualTo("SpellCast").IgnoreCase);
                        if (r.S.Ue2Emitters.DrawnByClass.TryGetValue("PatBodyChargeEmitter", out int count) && count > 0)
                        {
                            ringFrames++;
                            if (ringFrames == 12 || ringFrames == 30) r.Shot("patronus_charge");
                        }
                    }
                    if (lupin.Wand?.LastCastedSpell is PatronumSpell) { sawRelease = true; break; }
                }
                Assert.That(route.Failure, Is.Null);
                Assert.That(sawBattleEnd, "the Book fight ends and clears every live page");
                Assert.That(ringFrames, Is.GreaterThan(12), "the real cutscene renders Lupin's charge ring");
                Assert.That(sawRelease, "Lupin releases the Patronus at the cutscene cue");
            }
            finally { Finish(r, "express_bosses"); }
        }

        [UnityTest]
        public IEnumerator Hp3Fb_T38_BookBarShowsLowHealth()
        {
            var root = GameContentSource.FindHp3Root();
            if (root == null) Assert.Ignore("HP3 install missing");
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(root)), "work", "logs", "unity", "hp3_unity", "book_bar");
            Directory.CreateDirectory(dir);
            var r = new Run { Dir = dir };
            yield return Start(r, "HP3_Adv1Express");
            var w = r.W;
            try
            {
                for (int k = 0; k < 60 * 150 && !(k > 120 && KWCutScene.Playing(w) == null); k++) r.S.Runner.StepOnce();
                var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(w));
                var book = w.AllActors<MonsterBook>().Single();
                ((KWPawn)w.Level.PlayerHeroActor).aBoss = book;
                hud.FadeHudItemIn(4);

                int CountFillPixels()
                {
                    var texture = new Texture2D(2, 2);
                    texture.LoadImage(r.S.CapturePng(r.Ui.UiTexture));
                    int count = 0;
                    for (int x = 1082; x < 1262; x++)
                    {
                        Color32 pixel = texture.GetPixel(x, H - 96);
                        if (pixel.g > pixel.r + 15 && pixel.b > pixel.r + 15 && Mathf.Abs(pixel.g - pixel.b) < 20) count++;
                    }
                    UnityEngine.Object.Destroy(texture);
                    return count;
                }

                book.Health = 4;
                for (int i = 0; i < 50; i++) r.S.Runner.StepOnce();
                yield return Frames(2);
                int low = CountFillPixels();
                r.Shot("four_percent");
                book.Health = 0;
                r.S.Runner.StepOnce();
                yield return Frames(2);
                int empty = CountFillPixels();
                r.Shot("zero_percent");
                r.Note($"filled pixels at 4%: {low}, at 0%: {empty}");
                Assert.That(low - empty, Is.GreaterThanOrEqualTo(4), "4% boss health leaves visible teal fill");
            }
            finally { Finish(r, "book_bar"); }
        }

        /// <summary>T34: HP3_GroundsDADA's intro — the narrator lines (Say on the Camera thread → HPCam) play at pitch 1.</summary>
        [UnityTest]
        [Timeout(1800000)]
        public IEnumerator Hp3Fb_T34_NarratorPitch()
        {
            var r = new Run { Dir = OutDir("t34") };
            yield return Start(r, "HP3_GroundsDADA");
            if (r.S == null) yield break;
            var seen = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < 60 * 40 && seen.Count < 3; k++)
            {
                r.S.Runner.StepOnce();
                if (k % 4 == 0) yield return null;
                foreach (var c in r.S.Audio.Mixer.Channels)
                    if (c.Active && c.Sound.IndexOf("PC_NAR_", StringComparison.OrdinalIgnoreCase) >= 0 && !seen.ContainsKey(c.Sound))
                    {
                        seen[c.Sound] = c.Pitch;
                        r.Note($"{c.Sound}: channel pitch {c.Pitch}, volume {c.Volume}");
                    }
            }
            var clips = new List<string>();
            foreach (var s in seen.Keys)
            {
                AudioAsset a = null;
                for (int i = 0; i < 600 && (a = r.S.Audio.Clip(s)) == null; i++) yield return null;
                if (a != null) clips.Add($"{s}: {a.Clip.frequency} Hz {a.Clip.channels} ch {a.Clip.length:0.000} s");
            }
            foreach (var c in clips) r.Note("clip " + c);
            Finish(r, "t34");
            Assert.That(seen.Count, Is.GreaterThanOrEqualTo(2), "narrator lines not played");
            Assert.That(seen.Values, Has.All.EqualTo(1f), "narrator pitch");
        }
    }
}
