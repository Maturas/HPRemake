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
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H3.6: HP3 sounds through the own Bink audio decoder in Unity, muted (AudioListener volume 0 and paused, and the
    /// editor runs with -mute): the Hogwarts Express intro (0010Intro) plays; every dialogue line and sound effect it
    /// asks for resolves to a decoded AudioClip of the right length (GetSoundDuration), with signal in it; the level's
    /// ambient sounds start. Log: work\logs\unity\hp3_audio\. Needs HP3\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Audio
    /// </summary>
    public sealed class Hp3AudioPlayModeTests
    {
        const int W = 640, H = 360;

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3Audio_ExpressIntroDialogueDecodes()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var hp3 = GameContentSource.FindHp3Root();
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_audio");
            Directory.CreateDirectory(dir);
            var log = new StringBuilder();
            float oldVolume = AudioListener.volume;
            AudioListener.volume = 0f;   // no sound in tests
            AudioListener.pause = true;
            TempSettings();
            var errors = new List<string>();
            Application.LogCallback onLog = (msg, st, type) =>
            {
                if (type == LogType.Exception || type == LogType.Error || msg.StartsWith("[Audio]")) errors.Add(msg);
            };
            Application.logMessageReceived += onLog;
            var pad = InputSystem.AddDevice<Gamepad>("hp3audio0");
            GameSession s = null;
            try
            {
                s = GameSession.Create(new SessionOptions
                {
                    Map = "HP3_Adv1Express", Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true,
                    CaptureWidth = W, CaptureHeight = H, JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                    ScriptedInput = (tick, slot) => PlayerInputFrame.Neutral,
                });
                Assert.That(s.Hp3Sim, Is.Not.Null, s.Message);
                Assert.That(s.Audio, Is.Not.Null, "SimAudio");
                s.Runner.AutoRun = false;
                s.AutoSaves = false;
                s.Audio.EventLog = new List<string>();
                yield return Frames(3);

                // Run the intro cut scene to its end (≈ 88 s).
                var world = s.Hp3Sim.World;
                bool sawPlaying = false;
                int endTick = -1, maxAmbient = 0;
                for (int k = 0; k < 60 * 240; k++)
                {
                    s.Runner.StepOnce();
                    var playing = HP.Game.HP3.kwGame.KWCutScene.Playing(world);
                    if (playing != null) sawPlaying = true;
                    if (k % 4 == 0)
                    {
                        maxAmbient = Math.Max(maxAmbient, s.Audio.Mixer.Channels.Count(c => c.Active && c.Looping));
                        yield return null;
                    }
                    if (sawPlaying && playing == null) { endTick = k; break; }
                }
                Assert.That(endTick, Is.GreaterThan(0), "0010Intro did not end");
                log.AppendLine($"# intro ended at tick {endTick}; sounds started {s.Audio.Started}, dropped {s.Audio.Dropped}, max looping (ambient) channels {maxAmbient}");

                // Every sound the intro asked for: a decoded clip of the engine's length.
                var paths = new List<string>();
                foreach (var line in s.Audio.EventLog)
                {
                    log.AppendLine("event " + line);
                    var f = line.Split(',');
                    if (f.Length > 2 && !paths.Contains(f[2], StringComparer.OrdinalIgnoreCase)) paths.Add(f[2]);
                }
                int dialog = 0;
                foreach (var p in paths)
                {
                    AudioAsset a = null;
                    for (int w = 0; w < 600 && (a = s.Audio.Clip(p)) == null; w++) yield return null;
                    Assert.That(a, Is.Not.Null, p + ": no clip (decode failed or still decoding)");
                    var clip = a.Clip;
                    var data = new float[clip.samples * clip.channels];
                    clip.GetData(data, 0);
                    double rms = Math.Sqrt(data.Select(v => (double)v * v).Average());
                    bool isDialog = p.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase);
                    if (isDialog) dialog++;
                    log.AppendLine($"clip {p}: {a.Data.Codec} {clip.frequency} Hz {clip.channels} ch {clip.length:F3} s (GetSoundDuration {a.Data.StoredDuration:F3} s), RMS {20 * Math.Log10(rms + 1e-12):F1} dBFS");
                    Assert.That(a.Data.Codec, Is.EqualTo(Unreal.Formats.Audio.SoundCodec.Bink), p);
                    Assert.That(clip.length, Is.EqualTo((float)a.Data.StoredDuration).Within(0.01f), p);
                    Assert.That(rms, Is.GreaterThan(0.003), p + ": silent");
                    if (isDialog)
                    {
                        Assert.That(clip.length, Is.InRange(0.3f, 20f), p);
                        Assert.That(clip.frequency, Is.EqualTo(22050), p);
                        Assert.That(clip.channels, Is.EqualTo(1), p);
                    }
                }
                log.AppendLine($"# {paths.Count} distinct sounds, {dialog} dialogue lines, all decoded; audio warnings/errors: {errors.Count}");
                foreach (var e in errors) log.AppendLine("# error: " + e);
                Assert.That(dialog, Is.GreaterThanOrEqualTo(10), "intro dialogue lines");
                Assert.That(errors.Where(e => e.StartsWith("[Audio]")), Is.Empty, "audio warnings");
                Assert.That(maxAmbient, Is.GreaterThan(0), "no ambient sound started");
            }
            finally
            {
                File.WriteAllText(Path.Combine(dir, "hp3_audio_express_intro.log"), log.ToString());
                Debug.Log("[HP3 audio] " + log);
                Application.logMessageReceived -= onLog;
                if (s != null) UnityEngine.Object.Destroy(s.gameObject);
                InputSystem.RemoveDevice(pad);
                DestroySettings();
                AudioListener.pause = false;
                AudioListener.volume = oldVolume;
            }
        }
    }
}
