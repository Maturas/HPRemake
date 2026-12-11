using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;
using Object = UnityEngine.Object;

namespace HPRemake.Tests
{
    /// <summary>
    /// H3.CHK round 3 (docs/milestones/H3.CHK.md, worker hp3checks3): HP3 presentation checks in play mode, muted, in the
    /// hidden batch editor — the movie textures' timing (the transformation skins), the library scenes' hidden wands, the
    /// transformation scene's skin, the DungeonHUB wall torches. Captures/logs: work\logs\unity\hp3_unity\hp3chk3\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Chk3
    /// </summary>
    public sealed class Hp3Chk3PlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string sub)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", "hp3chk3", sub);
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
            public HP.Sim.World W => S.Hp3Sim.World;
            public void Note(string s) { Log.AppendLine(s); Debug.Log("[Hp3Chk3] " + s); }
            public void Shot(string name) => File.WriteAllBytes(Path.Combine(Dir, name + ".png"), S.CapturePng(Ui.UiTexture));
            public void End()
            {
                File.WriteAllText(Path.Combine(Dir, "log.txt"), Log.ToString());
                if (Ui != null) Object.Destroy(Ui.gameObject);
                if (S != null) Object.Destroy(S.gameObject);
                foreach (var d in UnityEngine.InputSystem.InputSystem.devices.Where(d => d.name.StartsWith("hp3chk3")).ToList()) UnityEngine.InputSystem.InputSystem.RemoveDevice(d);
                DestroySettings();
            }
        }

        static Run Start(string map, string state, string sub)
        {
            TempSettings();
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, Hp3GameState = state, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("hp3chk3_0") }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => PlayerInputFrame.Neutral,
            };
            var s = GameSession.Create(opt);
            Assert.That(s.Level, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            var ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            return new Run { S = s, Ui = ui, Dir = OutDir(sub) };
        }

        static bool Drawn(Run r, int actorId)
        {
            var go = r.S.Presenter.VisualOf(actorId);
            if (go == null || !go.activeInHierarchy) return false;
            return go.GetComponentsInChildren<Renderer>().Any(x => x.enabled && x.gameObject.activeInHierarchy);
        }

        static bool Visible(Run r, int actorId)
        {
            var go = r.S.Presenter.VisualOf(actorId);
            return go != null && go.activeInHierarchy && go.GetComponentsInChildren<Renderer>().Any(x => x.enabled && x.isVisible);
        }

        /// <summary>Drawn by the movie textures' rule: visible to a camera and not behind the level's BSP from every view.</summary>
        static bool MovieDrawn(Run r, int actorId)
        {
            var go = r.S.Presenter.VisualOf(actorId);
            return go != null && go.activeInHierarchy && go.GetComponentsInChildren<Renderer>()
                .Any(x => x.enabled && x.isVisible && (MovieTextures.Occluded == null || !MovieTextures.Occluded(x)));
        }

        /// <summary>
        /// Item 1: UMovieTexture's timing (HP3 Engine.dll: ConstantTimeTick only for drawn textures, InitMovie → Play(loop)
        /// on the first draw, FBinkMovie::PreRender: frame = time since the start × fps, back to frame 1 with a new start
        /// once past the end). McGonaCat.bik (176 frames at 24 fps, the cat transformation's skin atlas): not drawn for
        /// 3 s — stays on frame 0, not started; drawn — starts at frame 0; 1 s later frame 24; not drawn for 10 s — the
        /// frame stays; drawn again 11.25 s after its start (past its 7.33 s) — back to frame 0, then 12 after 0.5 s.
        /// </summary>
        [Test]
        public void Hp3Chk3_MovieTexture_StartsOnFirstDrawAndRestartsAfterItsEnd()
        {
            var hp3 = GameContentSource.FindHp3Root();
            if (hp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); return; }
            string movies = Directory.GetDirectories(hp3).FirstOrDefault(d => string.Equals(Path.GetFileName(d), "Movies", StringComparison.OrdinalIgnoreCase));
            string file = movies == null ? null : Directory.GetFiles(movies).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "McGonaCat.bik", StringComparison.OrdinalIgnoreCase));
            if (file == null) { Assert.Ignore("McGonaCat.bik not found"); return; }
            Texture2D tex = null;
            bool drawn = false;
            MovieTextures.DrawnOverride = t => t == tex && drawn;
            try
            {
                tex = MovieTextures.TryCreate(new DecodedTexture { Key = "Hp3Chk3.McGonaCat", MovieFile = file });
                Assert.That(tex, Is.Not.Null);
                void Tick(int n) { for (int i = 0; i < n; i++) MovieTextures.TickAll(0.25f); }
                Tick(12);
                Assert.That(MovieTextures.StartedOf(tex), Is.False, "not drawn: not started");
                Assert.That(MovieTextures.FrameOf(tex), Is.EqualTo(0));
                drawn = true; Tick(1);
                Assert.That(MovieTextures.StartedOf(tex), Is.True, "started on its first draw");
                Assert.That(MovieTextures.FrameOf(tex), Is.EqualTo(0));
                Tick(4);
                Assert.That(MovieTextures.FrameOf(tex), Is.EqualTo(24), "1 s at 24 fps");
                drawn = false; Tick(40);
                Assert.That(MovieTextures.FrameOf(tex), Is.EqualTo(24), "not drawn: the frame stays");
                drawn = true; Tick(1);
                Assert.That(MovieTextures.FrameOf(tex), Is.EqualTo(0), "past its end: back to the first frame");
                Tick(2);
                Assert.That(MovieTextures.FrameOf(tex), Is.EqualTo(12));
            }
            finally
            {
                MovieTextures.DrawnOverride = null;
                if (tex != null) Object.Destroy(tex);
            }
        }

        /// <summary>
        /// Item 1 in the game: 6180TransIntro (HP3_InsideHub, GState060) — McGonagall's cat actor (McGonaCat0, VertMesh with
        /// the McGonaCat_S movie skin) waits out of sight, is teleported onto the stage and plays HumanToCat. The skin's
        /// movie must not run before the actor is drawn (visible to the camera, not behind the level's BSP from the view)
        /// and starts with its first drawn frame. The simulation runs in real time here (the movie's clock is the
        /// presentation's), so the movie frame is logged against the animation's (captures every 0.5 s of HumanToCat).
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Chk3_TransformationSkin_StartsWhenTheCatIsFirstDrawn()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var r = Start("HP3_InsideHub", "GSTATE060", "transformation");
            yield return Frames(3);
            var w = r.W;
            bool triggered = false;
            Action<HP.Sim.Engine.Actor, long> prev = w.TickTimer, hook = null;
            hook = (a, t) =>
            {
                prev?.Invoke(a, t);
                if (triggered || w.FrameCount < 600) return;
                triggered = true;
                w.TickTimer = prev;
                var hero = w.Level?.PlayerHeroActor;
                hero?.TriggerEvent(new HP.Sim.Name("6180TransIntro"), hero, hero);
            };
            w.TickTimer = hook;
            r.S.Runner.AutoRun = true;   // real time: the movie's clock and the simulation's agree
            HP.Sim.Engine.Actor cat = null;
            Texture2D skin = null;
            long firstDrawn = -1, startedAt = -1, animStart = -1, lastShot = -1;
            int startedBeforeDrawn = 0, inFrustumBehindWalls = 0, shots = 0, movieAtAnimStart = -1;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 200f)
            {
                yield return null;
                long k = w.FrameCount;
                cat ??= w.Actors.FirstOrDefault(a => a.GetType().Name == "McGonaCat" && !a.bDeleteMe);
                if (cat == null) continue;
                skin ??= MovieTextures.Textures().FirstOrDefault(t => t.name.IndexOf("McGonaCat.bik", StringComparison.OrdinalIgnoreCase) >= 0);
                bool drawn = MovieDrawn(r, cat.ActorId);
                if (!drawn && Visible(r, cat.ActorId)) inFrustumBehindWalls++;
                bool started = skin != null && MovieTextures.StartedOf(skin);
                if (drawn && firstDrawn < 0) { firstDrawn = k; r.Note($"t{k}: {cat.ObjectName} first drawn, anim {cat.AnimSequence} {cat.AnimFrame:0.00}, at {cat.Location}"); }
                if (started && startedAt < 0) { startedAt = k; r.Note($"t{k}: skin movie started (frame {MovieTextures.FrameOf(skin)})"); }
                if (started && firstDrawn < 0) startedBeforeDrawn++;
                if (cat.AnimSequence == "HumanToCat" && animStart < 0)
                {
                    animStart = k;
                    movieAtAnimStart = skin != null ? MovieTextures.FrameOf(skin) : -1;
                    r.Note($"t{k}: HumanToCat starts, movie frame {movieAtAnimStart} ({(firstDrawn >= 0 ? (k - firstDrawn) / 60f : -1f):0.00} s after the cat was first drawn)");
                }
                if (animStart >= 0 && k - lastShot >= 30 && shots < 16)
                {
                    shots++; lastShot = k;
                    r.Note($"t{k}: anim {cat.AnimSequence} frame {cat.AnimFrame:0.000} rate {cat.AnimRate:0.000}; movie frame {(skin != null ? MovieTextures.FrameOf(skin) : -1)}");
                    r.Shot($"cat_{k - animStart:0000}");
                }
                if (animStart >= 0 && k - animStart > 60 * 9) break;
            }
            r.S.Runner.AutoRun = false;
            r.Note($"frames the cat was in the frustum but behind the BSP from the view (not drawn): {inFrustumBehindWalls}");
            r.End();
            Assert.That(cat, Is.Not.Null, "McGonaCat in the map");
            Assert.That(skin, Is.Not.Null, "its skin is a movie texture");
            Assert.That(animStart, Is.GreaterThanOrEqualTo(0), "6180TransIntro plays HumanToCat");
            Assert.That(firstDrawn, Is.GreaterThanOrEqualTo(0), "the cat is drawn");
            Assert.That(startedBeforeDrawn, Is.EqualTo(0), "the skin movie does not run before the actor is drawn");
            Assert.That(startedAt - firstDrawn, Is.InRange(0L, 3L), "the movie starts with the actor's first drawn frame");
        }

        /// <summary>
        /// Item 2: 7100ScabbersGone (HP3_Adv3Library, GState070) — "Hermione: showweapon false", then she sits. The wand's
        /// attachment is hidden in the simulation and not drawn while she is seated (it hung beside her knee, off her
        /// hands); after the library intro the heroes' wands are drawn again. Captures of the seated scene.
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Chk3_LibraryScene_SeatedHermioneDrawsNoWand()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var r = Start("HP3_Adv3Library", "GSTATE070", "library_wand");
            yield return Frames(3);
            var w = r.W;
            int seated = 0, seatedWandDrawn = 0, after = 0, afterWandDrawn = 0, shots = 0;
            bool sawIntro = false;
            for (int k = 0; k < 60 * 100; k++)
            {
                r.S.Runner.StepOnce();
                if (k % 2 == 0) yield return null; else continue;
                var scene = HP.Game.HP3.kwGame.KWCutScene.Playing(w)?.ScriptFileName;
                if (scene != null && scene.Equals("7110Library_Intro", StringComparison.OrdinalIgnoreCase)) sawIntro = true;
                foreach (var c in w.Actors.OfType<HP.Game.HP3.HGame.HPHeroPawn>())
                {
                    var tp = c.Wand?.ThirdPersonActor;
                    if (tp == null || c.bDeleteMe) continue;
                    if (c.Tag == "Hermione" && c.AnimSequence == "sitting")
                    {
                        seated++;
                        if (Drawn(r, tp.ActorId)) seatedWandDrawn++;
                        if (seated % 60 == 1 && shots < 4) { shots++; r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"seated_{shots}"); }
                    }
                    if (sawIntro && scene == null && k % 30 == 0) { after++; if (Drawn(r, tp.ActorId)) afterWandDrawn++; }
                }
            }
            r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot("after_intro");
            r.Note($"Hermione seated samples {seated} (wand drawn {seatedWandDrawn}); after the intro {after} hero samples (wand drawn {afterWandDrawn})");
            r.End();
            Assert.That(seated, Is.GreaterThan(30));
            Assert.That(seatedWandDrawn, Is.EqualTo(0), "no wand drawn while Hermione sits (ShowWeapon false)");
            Assert.That(after, Is.GreaterThan(3));
            Assert.That(afterWandDrawn, Is.EqualTo(after), "the wands are drawn again after the scenes");
        }

        /// <summary>
        /// Item 6: HP3_DungeonHUB (GState060) — the wall torches near the start (HGame.WallTorchFlame: one SpriteEmitter,
        /// LargeFlamesBW, additive). Logs the torch systems, the particles drawn per class, the flame texture; captures.
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Chk3_DungeonHub_WallTorchFlamesDrawn()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var r = Start("HP3_DungeonHUB", "GSTATE060", "dungeon_torches");
            yield return Frames(3);
            var w = r.W;
            for (int k = 0; k < 60 * 8; k++)
            {
                r.S.Runner.StepOnce();
                if (k % 2 == 0) yield return null;
            }
            r.S.Runner.ResetInterpolation(); yield return Frames(3);
            r.Shot("start_8s");
            var em = r.S.Ue2Emitters;
            em.DrawnByClass.TryGetValue("WallTorchFlame", out int drawn);
            r.Note($"WallTorchFlame particles drawn: {drawn}; classes seen: {string.Join(",", em.ClassesSeen)}");
            var hero = w.Level?.PlayerHeroActor;
            foreach (var line in em.Describe().Where(l => l.StartsWith("WallTorchFlame")).Take(12)) r.Note(line);
            foreach (var kv in em.DrawnByClass.Where(kv => kv.Key.StartsWith("WallTorchFlame"))) r.Note($"drawn {kv.Key}: {kv.Value}");
            var cam = r.S.Locals.Players[0].View.Camera;
            foreach (var a in w.Actors.Where(a => a.GetType().Name == "WallTorchFlame" && hero != null && (a.Location - hero.Location).Size() < 900f))
            {
                var sp = cam.WorldToScreenPoint(UnrealSpace.ToUnity(a.Location.X, a.Location.Y, a.Location.Z));
                r.Note($"{a.ObjectName} at {a.Location} dist {(a.Location - hero.Location).Size():0} drawscale {a.DrawScale} hidden {a.bHidden} screen ({sp.x:0},{sp.y:0},{sp.z:0.0})");
            }
            var t = r.S.Level.Source.Textures.Get("EmitterTextures.MultiFrame.LargeFlamesBW");
            if (t?.Texture != null)
            {
                r.Note($"LargeFlamesBW {t.Texture.width}x{t.Texture.height} {t.Texture.format} masked {t.MaskedUpload} data format {t.Data?.Format}");
                try
                {
                    var px = t.Texture.GetPixels32();
                    r.Note($"  mean rgb {px.Average(p => (p.r + p.g + p.b) / 3.0):0.0} alpha {px.Average(p => p.a):0.0}, max {px.Max(p => Math.Max(p.r, Math.Max(p.g, p.b)))}");
                }
                catch (Exception ex) { r.Note("  pixels not readable: " + ex.Message); }
            }
            else r.Note("LargeFlamesBW not loaded");
            r.End();
            Assert.That(drawn, Is.GreaterThan(0), "the wall torches draw flame particles");
        }
    }
}
