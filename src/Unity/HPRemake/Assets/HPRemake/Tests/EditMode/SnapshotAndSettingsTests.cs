using System;
using System.Collections.Generic;
using System.IO;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;

namespace HPRemake.Tests
{
    /// <summary>M2: snapshot round trip of the stub sim, delta codec, wire formats, remote input queue.</summary>
    public sealed class SnapshotTests
    {
        static PlayerInputFrame RandomFrame(System.Random r) => new PlayerInputFrame
        {
            aForward = (float)(r.NextDouble() * 2 - 1),
            aStrafe = (float)(r.NextDouble() * 2 - 1),
            aTurn = (float)(r.NextDouble() * 2 - 1),
            aLookUp = (float)(r.NextDouble() * 2 - 1),
            MouseX = r.Next(-20, 21),
            MouseY = r.Next(-5, 6),
            Buttons = r.Next(10) == 0 ? PlayerButtons.Jump : PlayerButtons.None,
            Pressed = r.Next(30) == 0 ? PlayerButtons.Jump : PlayerButtons.None,
        }.Quantized();

        static StubSimulation NewSim()
        {
            var s = new StubSimulation(new StubSimulation.Config { StartX = 100, StartY = -50, StartZ = 42, StartYaw = 16384 });
            s.AddPlayer(0);
            s.AddPlayer(2);
            return s;
        }

        [Test]
        public void StubSnapshot_RoundTrip_IsBitwiseDeterministic()
        {
            var rng = new System.Random(1234);
            var inputs = new List<PlayerInputFrame[]>();
            for (int t = 0; t < 600; t++) inputs.Add(new[] { RandomFrame(rng), RandomFrame(rng), RandomFrame(rng) });

            var a = NewSim();
            byte[] mid = null;
            for (int t = 0; t < 600; t++)
            {
                if (t == 250) mid = a.Snapshot();
                a.Step(t, inputs[t]);
            }
            var b = new StubSimulation(new StubSimulation.Config { StartX = 100, StartY = -50, StartZ = 42, StartYaw = 16384 });
            b.Restore(mid);
            Assert.That(b.Tick, Is.EqualTo(250));
            for (int t = 250; t < 600; t++) b.Step(t, inputs[t]);
            Assert.That(b.Snapshot(), Is.EqualTo(a.Snapshot()), "restore + step == step without the round trip");
            Assert.That(b.Snapshot(), Is.EqualTo(Restored(a.Snapshot()).Snapshot()), "snapshot → restore → snapshot is identity");
        }

        static StubSimulation Restored(byte[] s) { var x = new StubSimulation(); x.Restore(s); return x; }

        [Test]
        public void Step_RejectsWrongTick()
        {
            var s = NewSim();
            Assert.Throws<InvalidOperationException>(() => s.Step(5, null));
        }

        [Test]
        public void Delta_RoundTrip_RandomPayloads()
        {
            var rng = new System.Random(99);
            for (int i = 0; i < 300; i++)
            {
                var cur = new byte[rng.Next(0, 4000)];
                rng.NextBytes(cur);
                byte[] baseline = null;
                if (i % 3 != 0)
                {
                    baseline = new byte[Math.Max(0, cur.Length + rng.Next(-50, 50))];
                    for (int k = 0; k < baseline.Length; k++) baseline[k] = k < cur.Length && rng.Next(10) > 0 ? cur[k] : (byte)rng.Next(256);
                }
                var delta = SnapshotDelta.Encode(baseline, cur);
                Assert.That(SnapshotDelta.Decode(baseline, delta), Is.EqualTo(cur), $"case {i}");
            }
        }

        [Test]
        public void Delta_OfUnchangedSnapshot_IsTiny()
        {
            var s = NewSim();
            var snap = s.Snapshot();
            var d = SnapshotDelta.Encode(snap, snap);
            Assert.That(d.Length, Is.LessThanOrEqualTo(6), "length + one zero run");
            s.Step(0, new[] { new PlayerInputFrame { aForward = 1 }, default, default });
            var d2 = SnapshotDelta.Encode(snap, s.Snapshot());
            Assert.That(d2.Length, Is.LessThan(snap.Length), "one moving player: delta smaller than the full snapshot");
            Assert.That(SnapshotDelta.Decode(snap, d2), Is.EqualTo(s.Snapshot()));
        }

        [Test]
        public void InputFrame_Wire_RoundTrip_EqualsQuantized()
        {
            var rng = new System.Random(5);
            for (int i = 0; i < 200; i++)
            {
                var f = RandomFrame(rng);
                f.aUp = (float)(rng.NextDouble() * 4 - 2); // out of range: clamped
                var w = new ByteWriter();
                f.Write(w);
                Assert.That(w.Length, Is.EqualTo(PlayerInputFrame.WireSize));
                var back = PlayerInputFrame.Read(new ByteReader(w.ToArray()));
                Assert.That(back, Is.EqualTo(f.Quantized()));
                Assert.That(back.Quantized(), Is.EqualTo(back), "quantisation is idempotent");
            }
        }

        [Test]
        public void PredictionMessages_RoundTrip()
        {
            // M4.7: the predicted set travels XOR-delta'd against an acknowledged one, deflated; the seed deflated.
            var rnd = new System.Random(5);
            var a = new byte[11000]; rnd.NextBytes(a);
            var b = (byte[])a.Clone(); for (int i = 0; i < 40; i++) b[rnd.Next(b.Length)] ^= 0x5A;
            var hist = new SnapshotHistory(8);
            hist.Put(100, a);
            var m = new PredictionSetMessage { Epoch = 3, Tick = 104, Slots = new[] { 1, 2 }, NewestInput = new[] { 110, 111 }, Margin = new[] { 3, -2 }, State = b, LevelFlags = 1, Solo = "Lesson" };
            var w = new ByteWriter();
            m.Write(w, 100, a);
            Assert.That(w.Length, Is.LessThan(1000), "a small change is a small message");
            Assert.That(PredictionSetMessage.TryRead(new ByteReader(w.ToArray()), hist, out var r));
            Assert.That(r.State, Is.EqualTo(b));
            Assert.That(r.Epoch == 3 && r.Tick == 104 && r.Slots[1] == 2 && r.NewestInput[0] == 110 && r.Margin[1] == -2 && r.LevelFlags == 1 && r.Solo == "Lesson");
            Assert.That(PredictionSetMessage.TryRead(new ByteReader(w.ToArray()), new SnapshotHistory(8), out _), Is.False, "baseline not held");
            w.Clear();
            m.Write(w);
            Assert.That(PredictionSetMessage.TryRead(new ByteReader(w.ToArray()), null, out r));
            Assert.That(r.State, Is.EqualTo(b), "without a baseline");

            var seed = new PredictionSeedMessage { Epoch = 2, NetTickBase = 5000, Options = 1, Snapshot = new byte[300000] };
            seed.Snapshot[1234] = 7;
            w.Clear();
            seed.Write(w);
            Assert.That(w.Length, Is.LessThan(10000));
            var s2 = PredictionSeedMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(s2.Epoch == 2 && s2.NetTickBase == 5000 && s2.Options == 1 && s2.Snapshot.Length == 300000 && s2.Snapshot[1234] == 7);

            Assert.That(HPRemake.Game.LinkConditions.TryParse("50,15,5", out var lc) && lc.OneWayDelayMs == 50 && lc.JitterMs == 15 && lc.LossPercent == 5);
        }

        [Test]
        public void Messages_RoundTrip()
        {
            var m = new InputMessage
            {
                AckTick = 77,
                SetAckTick = 61,
                Epoch = 3,
                Slots = new[]
                {
                    new InputMessage.SlotFrames { Slot = 1, FirstSequence = 40, Predicted = true, Frames = new[] { new PlayerInputFrame { aForward = 1 }.Quantized(), default } },
                    new InputMessage.SlotFrames { Slot = 2, FirstSequence = 3, Frames = new[] { new PlayerInputFrame { Pressed = PlayerButtons.Jump } } },
                },
            };
            var w = new ByteWriter();
            m.Write(w);
            var r = InputMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(r.AckTick, Is.EqualTo(77));
            Assert.That(r.Slots.Length, Is.EqualTo(2));
            Assert.That(r.Slots[0].Frames, Is.EqualTo(m.Slots[0].Frames));
            Assert.That(r.Slots[1].FirstSequence, Is.EqualTo(3));
            Assert.That(r.SetAckTick, Is.EqualTo(61));
            Assert.That(r.Epoch, Is.EqualTo(3));
            Assert.That(r.Slots[0].Predicted && r.Slots[0].Slot == 1 && !r.Slots[1].Predicted && r.Slots[1].Slot == 2);

            var a = new AssignMessage { Refused = true, Reason = "session full (3 players)", Slots = new[] { (0, 1), (1, 2) } };
            w.Clear();
            a.Write(w);
            var a2 = AssignMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(a2.Refused && a2.Reason == a.Reason && a2.Slots.Length == 2 && a2.Slots[1] == (1, 2));

            Assert.That(NetProtocol.TryDecodeApproval(NetProtocol.EncodeApproval(2), out var v, out var n) && v == NetProtocol.Version && n == 2);
        }

        [Test]
        public void SnapshotMessage_DecodesAgainstHistory()
        {
            var hist = new SnapshotHistory(8);
            var s = NewSim();
            var s0 = s.Snapshot();
            hist.Put(0, s0);
            s.Step(0, null);
            var s1 = s.Snapshot();
            var w = new ByteWriter();
            SnapshotMessage.Write(w, 1, 0, s0, s1);
            Assert.That(SnapshotMessage.TryRead(new ByteReader(w.ToArray()), hist, out int tick, out var dec));
            Assert.That(tick, Is.EqualTo(1));
            Assert.That(dec, Is.EqualTo(s1));
            // Baseline no longer held → refused (the host falls back to its next delta against a newer ack).
            w.Clear();
            SnapshotMessage.Write(w, 1, 5, s0, s1);
            Assert.That(SnapshotMessage.TryRead(new ByteReader(w.ToArray()), hist, out _, out _), Is.False);
        }

        [Test]
        public void RemoteInputQueue_DedupesRepeatsAndCarriesEdges()
        {
            var q = new RemoteInputQueue { MaxBuffered = 3 };
            var fwd = new PlayerInputFrame { aForward = 1, Buttons = PlayerButtons.Run };
            // Redundant delivery: frames 0..3, then 2..5 again.
            for (int s = 0; s < 4; s++) q.Push(s, fwd);
            for (int s = 2; s < 6; s++) q.Push(s, s == 4 ? new PlayerInputFrame { Pressed = PlayerButtons.Jump, MouseX = 3 } : fwd);
            Assert.That(q.Buffered, Is.EqualTo(6));
            var f = q.Consume(); // over MaxBuffered: 0,1,2 merged away, 3 used
            Assert.That(q.NextSequence, Is.EqualTo(4));
            f = q.Consume();
            Assert.That(f.WasPressed(PlayerButtons.Jump) && f.MouseX == 3);
            f = q.Consume();
            f = q.Consume(); // starved: repeat held state, no edges
            Assert.That(q.Starved, Is.EqualTo(1));
            Assert.That(f.aForward, Is.EqualTo(1f));
            Assert.That(f.Pressed, Is.EqualTo(PlayerButtons.None));
            q.Push(2, new PlayerInputFrame { Pressed = PlayerButtons.Fire }); // too old
            Assert.That(q.Buffered, Is.EqualTo(0));
        }

        [Test]
        public void SlotTable_AllocatesLowestFree()
        {
            var t = new SlotTable(3);
            Assert.That(t.Allocate(SlotTable.LocalOwner, 0), Is.EqualTo(0));
            Assert.That(t.Allocate(5, 0), Is.EqualTo(1));
            Assert.That(t.Allocate(5, 1), Is.EqualTo(2));
            Assert.That(t.Allocate(6, 0), Is.EqualTo(-1));
            t.Release(1);
            Assert.That(t.Free, Is.EqualTo(1));
            Assert.That(t.SlotsOf(5), Is.EqualTo(new List<int> { 2 }));
            Assert.That(t.Allocate(6, 0), Is.EqualTo(1));
        }
    }

    /// <summary>M2: settings persistence and presets.</summary>
    public sealed class SettingsTests
    {
        [Test]
        public void Settings_RoundTrip_ThroughFile()
        {
            string path = Path.Combine(Path.GetTempPath(), $"hpremake_settings_{Guid.NewGuid():N}.json");
            try
            {
                var s = GameSettings.Defaults();
                s.ResolutionWidth = 1920; s.ResolutionHeight = 1080;
                s.WindowMode = WindowMode.BorderlessWindow;
                s.VSync = true; s.FrameLimit = 144; s.RenderScale = 0.75f; s.FieldOfView = 100;
                s.Aspect = AspectMode.Original; s.TextureFiltering = TextureFiltering.Point; s.MaskedTextures = MaskingRule.D3D;
                s.AntiAliasing = AntiAliasingMode.TAA; s.Bloom = true; s.Ssao = true;
                s.MasterVolume = 0.5f; s.MusicVolume = 0.25f; s.EffectsVolume = 0.75f; s.VoiceVolume = 0f; s.Subtitles = false;
                s.Hp2Pc.Controls.Player1 = "{\"bindings\":[]}"; s.SplitLayout = SplitLayout.Horizontal; s.GameSpeed = 2f;
                SettingsStore.Save(s, path);
                var back = SettingsStore.Load(path);
                Assert.That(JsonUtility.ToJson(back), Is.EqualTo(JsonUtility.ToJson(s)));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Test]
        public void Settings_MissingOrCorruptFile_GivesDefaults()
        {
            string path = Path.Combine(Path.GetTempPath(), $"hpremake_settings_{Guid.NewGuid():N}.json");
            Assert.That(JsonUtility.ToJson(SettingsStore.Load(path)), Is.EqualTo(JsonUtility.ToJson(GameSettings.Defaults())));
            File.WriteAllText(path, "{ not json");
            try
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                Assert.That(JsonUtility.ToJson(SettingsStore.Load(path)), Is.EqualTo(JsonUtility.ToJson(GameSettings.Defaults())));
            }
            finally { File.Delete(path); UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false; }
        }

        [Test]
        public void Presets_OriginalTurnsEveryModernOptionOff()
        {
            var s = GameSettings.Defaults();
            s.ApplyPreset(SettingsPreset.Enhanced);
            Assert.That(s.MatchingPreset(), Is.EqualTo(SettingsPreset.Enhanced));
            Assert.That(s.Bloom && s.Ssao && s.AntiAliasing == AntiAliasingMode.SMAA && s.TextureFiltering == TextureFiltering.Anisotropic && s.Aspect == AspectMode.HorPlus);
            s.WindowMode = WindowMode.BorderlessWindow; // not touched by presets
            s.ApplyPreset(SettingsPreset.Original);
            Assert.That(s.MatchingPreset(), Is.EqualTo(SettingsPreset.Original));
            Assert.That(!s.Bloom && !s.Ssao && s.AntiAliasing == AntiAliasingMode.None);
            Assert.That(s.Subtitles, Is.True, "HP1 shows dialogue text (baseHud.bDrawDialogText = True)");
            Assert.That(s.TextureFiltering, Is.EqualTo(TextureFiltering.Original));
            Assert.That(s.Aspect, Is.EqualTo(AspectMode.Original));
            Assert.That(s.Lighting, Is.EqualTo(LightingMode.Faithful));
            Assert.That(s.MaskedTextures, Is.EqualTo(MaskingRule.PerPolygon));
            Assert.That(s.FieldOfView, Is.EqualTo(90f));
            Assert.That(s.GameSpeed, Is.EqualTo(1f));
            Assert.That(s.WindowMode, Is.EqualTo(WindowMode.BorderlessWindow));
            s.Bloom = true;
            Assert.That(s.MatchingPreset(), Is.Null, "custom");
            // Defaults: Original except Hor+ (lead decision 2026-11-08).
            var d = GameSettings.Defaults();
            Assert.That(d.Aspect, Is.EqualTo(AspectMode.HorPlus));
            Assert.That(d.WindowMode, Is.EqualTo(WindowMode.Windowed));
            d.Aspect = AspectMode.Original;
            Assert.That(d.MatchingPreset(), Is.EqualTo(SettingsPreset.Original));
        }

        [Test]
        public void Sanitize_ClampsLoadedValues()
        {
            var s = new GameSettings { RenderScale = 9, FieldOfView = 5, MasterVolume = 3, GameSpeed = 0, FrameLimit = -4 };
            s.Hp1Pc.Controls.Player1 = null;
            s.Sanitize();
            Assert.That(s.RenderScale, Is.EqualTo(2f));
            Assert.That(s.FieldOfView, Is.EqualTo(60f));
            Assert.That(s.MasterVolume, Is.EqualTo(1f));
            Assert.That(s.GameSpeed, Is.EqualTo(0.25f));
            Assert.That(s.FrameLimit, Is.EqualTo(0));
            Assert.That(s.Hp1Pc.Controls.Player1, Is.EqualTo(""));
        }
    }
}
