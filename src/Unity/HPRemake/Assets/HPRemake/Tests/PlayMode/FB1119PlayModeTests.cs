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
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback FB1119 (docs/milestones/FB1119.md), Unity side: the launcher (U1–U6: menu music per title by state,
    /// never by ear — tests are muted; the grid's scrollbar; the fixed bottom panel) and the HP2-models option's Hagrid with
    /// the garden shears in Lev2_HogFront (K1). Captures and logs: work\logs\unity\fbfix\.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter FB1119 -mute
    /// </summary>
    public sealed class FB1119PlayModeTests
    {
        const int W = 960, H = 540;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        string _tag;

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "fbfix");
            Directory.CreateDirectory(d);
            return d;
        }

        [TearDown]
        public void TearDown()
        {
            if (_tag != null) File.WriteAllText(Path.Combine(Dir(), _tag + ".log"), _log.ToString());
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            LauncherCatalog.NoData = false;
            DestroySettings();
            _log.Clear();
            _tag = null;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[FB1119] " + s); }

        // ============================================================================================ launcher U1–U6

        /// <summary>
        /// U1–U4: the launcher's menu song follows the last played game, per title (PC/PS2/PS1 share the PC original's song:
        /// HP1 Engine.JS_HP_Title_Screen_v2, HP2 hgame.FEBook's sm_dia_Ambient02_01.ogg, HP3 HPPageMainMenu's hud_music.ogg),
        /// and with no game played yet it is the first game with data; checked by state (the selected song and the clip
        /// that plays), muted. U5: the grid's scroll view shows a scrollbar when the grid does not fit. U6: the bottom panel
        /// (studio logos, note, footer) is outside the scrolled content, below it and on screen at both scroll ends.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Launcher_MusicPerTitle_Scrollbar_BottomPanel()
        {
            _tag = "launcher";
            var settings = TempSettings();
            settings.Set(c => c.LastPlayedGame = null);
            var app = new GameObject("FB1119 launcher app").AddComponent<GameApp>();
            _cleanup.Add(app);
            app.CaptureOverride = true;
            yield return Frames(3);
            var ui = app.Ui;
            ui.ShowLauncher();
            yield return Frames(3);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));

            string Key(string id) { var g = LauncherCatalog.Find(id); return g != null ? g.Id + ":" + g.MenuSong : null; }
            var set = SettingsService.Instance.Current;
            foreach (var g in LauncherCatalog.Games) Note($"{g.Id}: data {(LauncherCatalog.DataFound(g, set) ? "located" : "not located")}, song {g.MenuSong ?? "-"}");

            // U4: no game played yet → the first game with data.
            var first = LauncherCatalog.Games.FirstOrDefault(g => LauncherCatalog.DataFound(g, set));
            string want = first != null ? Key(LauncherCatalog.MusicGame(set)?.Id) : null;
            yield return Until(() => ui.LauncherMusicPlaying == want || (want == null && ui.LauncherMusicSong == null), 20f);
            Note($"U4 none played: first with data {first?.Id}; selected {ui.LauncherMusicSong}, playing {ui.LauncherMusicPlaying}; label '{ui.Root.Q<Label>("launcher-music")?.text}'");
            if (first != null && first.Id == "hp1pc") Assert.That(ui.LauncherMusicPlaying, Is.EqualTo(Key("hp1pc")), "U4: Philosopher's Stone's song with no game played");
            app.Shot(Path.Combine(Dir(), "launcher_u4_none_played.png"));

            // U1–U3: each game's last-played song, the console versions with their PC original's.
            var cases = new[] { ("hp2pc", "hp2pc"), ("hp3pc", "hp3pc"), ("hp2ps1", "hp2pc"), ("hp3ps2", "hp3pc"), ("hp1ps1", "hp1pc"), ("hp1ps2", "hp1pc"), ("hp1pc", "hp1pc") };
            int checkedSongs = 0;
            foreach (var (played, pc) in cases)
            {
                settings.Set(c => c.LastPlayedGame = played);
                ui.ShowLauncher();
                bool data = LauncherCatalog.DataFound(LauncherCatalog.Find(pc), SettingsService.Instance.Current);
                string expect = data ? Key(pc) : null;
                yield return Until(() => ui.LauncherMusicPlaying == expect && (expect != null || ui.LauncherMusicSong == null), 20f);
                Note($"last played {played}: PC data {(data ? "located" : "not located")}; selected {ui.LauncherMusicSong}, playing {ui.LauncherMusicPlaying} (expected {expect ?? "silence"}); label '{ui.Root.Q<Label>("launcher-music")?.text}'");
                Assert.That(ui.LauncherMusicPlaying, Is.EqualTo(expect), $"{played}: the {pc} song");
                if (expect != null) checkedSongs++;
            }
            Note($"songs checked playing: {checkedSongs}");
            Assert.That(checkedSongs, Is.GreaterThanOrEqualTo(3), "HP1, HP2 and HP3 songs (data on this machine)");

            // U5/U6: scrollbar and the fixed bottom panel.
            var scroll = ui.Root.Q<ScrollView>("launcher-scroll");
            var bottom = ui.Root.Q("launcher-bottom");
            Assert.That(scroll, Is.Not.Null);
            Assert.That(bottom, Is.Not.Null, "U6: the bottom panel");
            Assert.That(scroll.Contains(bottom), Is.False, "U6: not part of the scrolled content");
            Assert.That(scroll.verticalScrollerVisibility, Is.EqualTo(ScrollerVisibility.Auto), "U5: the scrollbar shows when needed");
            yield return Frames(3);
            float content = scroll.contentContainer.layout.height, view = scroll.contentViewport.layout.height;
            bool overflow = content > view + 1f;
            bool scrollerShown = scroll.verticalScroller.resolvedStyle.display == DisplayStyle.Flex && scroll.verticalScroller.worldBound.width > 0;
            Note($"U5: content {content:0} px in a {view:0} px view → overflow {overflow}; scroller shown {scrollerShown} ({scroll.verticalScroller.worldBound})");
            if (overflow) Assert.That(scrollerShown, "U5: a visible scrollbar when the grid does not fit");
            var rootH = ui.Root.worldBound.height;
            Note($"U6: scroll {scroll.worldBound}, bottom {bottom.worldBound}, root height {rootH:0}");
            Assert.That(bottom.worldBound.yMin, Is.GreaterThanOrEqualTo(scroll.worldBound.yMax - 1f), "U6: below the grid's view, never covered by it");
            Assert.That(bottom.worldBound.yMax, Is.LessThanOrEqualTo(rootH + 1f), "U6: on screen");
            Assert.That(bottom.resolvedStyle.visibility, Is.EqualTo(Visibility.Visible));
            app.Shot(Path.Combine(Dir(), "launcher_u6_top.png"));
            scroll.scrollOffset = new Vector2(0, 100000);
            yield return Frames(4);
            Note($"U6 scrolled to the end: offset {scroll.scrollOffset.y:0}; bottom {bottom.worldBound}");
            Assert.That(bottom.worldBound.yMax, Is.LessThanOrEqualTo(rootH + 1f), "U6: still on screen scrolled down");
            app.Shot(Path.Combine(Dir(), "launcher_u6_scrolled.png"));
        }

        // ============================================================================================ K1

        static int FindActor(GameSession s, string cls)
        {
            var ids = new List<int>();
            s.Poses.CollectIds(ids);
            foreach (var id in ids)
                if (s.Poses.TryGetPose(id, out var st) && string.Equals(st.ClassName, cls, StringComparison.OrdinalIgnoreCase)) return id;
            return 0;
        }

        void FrontShot(in SimActorState a, Vector3 target, string name, float distUU, float sideUU)
        {
            var go = new GameObject("front camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rt = new RenderTexture(W, H, 24);
                cam.targetTexture = rt;
                cam.fieldOfView = 40f;
                cam.nearClipPlane = 0.02f;
                var rot = UnrealSpace.ToUnity(0, a.Yaw, 0);
                var fwd = (rot * (UnrealSpace.ToUnity(100f, 0f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                var side = (rot * (UnrealSpace.ToUnity(0f, 100f, 0f) - UnrealSpace.ToUnity(0f, 0f, 0f))).normalized;
                go.transform.position = target + fwd * (distUU * UnrealSpace.UnitScale) + side * (sideUU * UnrealSpace.UnitScale) + Vector3.up * (10f * UnrealSpace.UnitScale);
                go.transform.LookAt(target);
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                Note($"shot {name}");
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        /// <summary>
        /// K1: Lev2_HogFront's level-load scene with Hagrid and the garden shears (Hub2.CutHagridClippers): with the HP2-models
        /// option he is drawn as HP2's Hagrid holding HP1's clippers (only the clippers' polygons of skhagridclippersMesh) at
        /// his right hand whenever he is visible; option off: HP1's mesh.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator K1_HogFront_ClippersHagridUsesTheHp2Model()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            _tag = "k1_hogfront";
            var settings = TempSettings();
            settings.Set(c => { c.Hp1Pc.Hp2CharacterModels = true; c.ModernSubtitles = true; });
            var errors = new List<string>();
            Application.LogCallback onLog = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };
            Application.logMessageReceived += onLog;
            try
            {
                var pad = InputSystem.AddDevice<Gamepad>("fb1119k1");
                _devices.Add(pad);
                var s = GameSession.Create(new SessionOptions
                {
                    Map = "Lev2_HogFront", Game = Unreal.Formats.Core.GameId.HP1, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                    JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, DisableCutSceneSkip = true,
                });
                _cleanup.Add(s);
                s.Runner.AutoRun = false;
                s.AutoSaves = false;
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Frames(3);
                int id = FindActor(s, "CutHagridClippers");
                Assert.That(id, Is.Not.EqualTo(0), "CutHagridClippers is in the level");
                int visible = 0, held = 0, shots = 0;
                float maxDist = 0f;
                string drawnAs = null, lastSeq = null;
                var seqs = new List<string>();
                for (int k = 0; k < 3000; k++)
                {
                    s.Runner.StepOnce();
                    if (k % 3 != 0) continue;
                    yield return null;
                    if (!s.Poses.TryGetPose(id, out var st) || st.Hidden) continue;
                    visible++;
                    if (st.AnimSequence != lastSeq) { lastSeq = st.AnimSequence; seqs.Add($"{st.AnimSequence}@{s.Sim.Tick}"); }
                    drawnAs ??= s.Presenter.Hp2CharacterOf(id)?.Name;
                    var (item, hand) = s.Presenter.Hp2HeldOf(id);
                    if (item != null && hand != null && item.gameObject.activeInHierarchy)
                    {
                        held++;
                        maxDist = Mathf.Max(maxDist, Vector3.Distance(item.position, hand.position) / UnrealSpace.UnitScale);
                    }
                    if ((visible == 20 || visible == 200 || visible == 500) && shots < 3)
                    {
                        shots++;
                        string n = $"k1_hagrid_clippers_{shots}_{(st.AnimSequence ?? "none").ToLowerInvariant()}";
                        File.WriteAllBytes(Path.Combine(Dir(), n + ".png"), s.CapturePng());
                        var target = hand != null ? hand.position : UnrealSpace.ToUnity(st.X, st.Y, st.Z);
                        FrontShot(st, target, n + "_front", 170f, 0f);
                        FrontShot(st, target, n + "_side", 120f, 90f);
                        var anim = s.Presenter.AnimatorOf(id);
                        Note($"{n}: drawn {s.Presenter.AnimSource(id)}/{anim?.SequenceName}, channels [{(anim != null ? string.Join("; ", anim.DescribeChannels()) : "")}]");
                    }
                    if (visible > 600) break;
                }
                Note($"sequences: {string.Join(", ", seqs)}");
                Note($"drawn as {drawnAs}; visible {visible}, clippers held {held}, clippers root to hand max {maxDist:0.0} units");
                Note("HP2 characters: " + string.Join(" | ", s.Presenter.DescribeHp2Characters()));
                Assert.That(visible, Is.GreaterThan(0), "Hagrid with the shears appears");
                Assert.That(drawnAs, Is.EqualTo("Hagrid (clippers)"), "K1: drawn as HP2's Hagrid");
                Assert.That(held, Is.EqualTo(visible), "the clippers drawn whenever Hagrid is");
                Assert.That(maxDist, Is.LessThan(5f), "the clippers at his right hand");
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally { Application.logMessageReceived -= onLog; }
        }
    }
}
