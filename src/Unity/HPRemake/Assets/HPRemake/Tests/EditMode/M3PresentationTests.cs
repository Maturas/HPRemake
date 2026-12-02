using System.Collections.Generic;
using HPRemake.Simulation;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>M3 presentation rules that need no game data: UE1 audio channels, the canvas port, save slot files.</summary>
    public sealed class M3PresentationTests
    {
        static readonly Ue1AudioMixer.Listener At0 = new Ue1AudioMixer.Listener { Fx = 1, Ry = 1 };

        [Test]
        public void Audio_EffectsCannotEvictPrioritisedSpeech()
        {
            var mixer = new Ue1AudioMixer(1);
            mixer.StartOn(0, Ue1AudioMixer.SoundId(1, 5, true), 1, "speech", 0, 0, 0, 0.75f, 1600f, 1f,
                100f, 1.5, false, fixedPriority: 100f);
            mixer.Update(At0, System.Array.Empty<AmbientSoundState>(), null, 0.1, 1f);
            Assert.That(mixer.Channels[0].Priority, Is.EqualTo(100f));
            Assert.That(mixer.PlaySound(2, 3, false, "impact", 0, 0, 0, 2f, 1600f, 1f, At0), Is.EqualTo(-1));
            Assert.That(mixer.Channels[0].Sound, Is.EqualTo("speech"));
        }

        [Test]
        public void Audio_SameActorAndSlot_ReplacesTheSound()
        {
            var m = new Ue1AudioMixer();
            int a = m.PlaySound(7, 5, false, "AllDialog.line1", 0, 0, 0, 1, 1600, 1, At0);
            int b = m.PlaySound(7, 5, false, "AllDialog.line2", 0, 0, 0, 1, 1600, 1, At0);
            Assert.That(b, Is.EqualTo(a), "SLOT_Talk of the same actor reuses its channel");
            Assert.That(m.Channels[a].Sound, Is.EqualTo("AllDialog.line2"));
            int c = m.PlaySound(8, 5, false, "AllDialog.line3", 0, 0, 0, 1, 1600, 1, At0);
            Assert.That(c, Is.Not.EqualTo(a), "another actor gets another channel");
        }

        [Test]
        public void Audio_NoOverride_KeepsThePlayingSound()
        {
            var m = new Ue1AudioMixer();
            int a = m.PlaySound(7, 3, false, "s1", 0, 0, 0, 1, 1600, 1, At0);
            int b = m.PlaySound(7, 3, true, "s2", 0, 0, 0, 1, 1600, 1, At0);
            Assert.That(b, Is.EqualTo(-1));
            Assert.That(m.Channels[a].Sound, Is.EqualTo("s1"));
        }

        [Test]
        public void Audio_SlotNone_NeverReplaces_AndLowPriorityIsStolen()
        {
            var m = new Ue1AudioMixer(4);
            var used = new HashSet<int>();
            // Galaxy keeps the last channel of the lowest priority: empty channels fill from the end.
            for (int i = 0; i < 4; i++) Assert.That(used.Add(m.PlaySound(1, 0, false, "s" + i, 0, 0, 0, 0.5f, 1600, 1, At0)), Is.True);
            Assert.That(used.Contains(-1), Is.False);
            // Full: a quieter sound is dropped, a louder one takes the lowest-priority channel.
            Assert.That(m.PlaySound(1, 0, false, "quiet", 0, 0, 0, 0.1f, 1600, 1, At0), Is.EqualTo(-1));
            int loud = m.PlaySound(1, 0, false, "loud", 0, 0, 0, 1f, 1600, 1, At0);
            Assert.That(loud, Is.InRange(0, 3));
            Assert.That(m.Channels[loud].Sound, Is.EqualTo("loud"));
        }

        [Test]
        public void Audio_Ambient_StartsInRadius_StopsOutside()
        {
            var m = new Ue1AudioMixer();
            var amb = new List<AmbientSoundState> { new AmbientSoundState { ActorId = 3, Sound = "amb", X = 100, SoundRadius = 31, SoundVolume = 128, SoundPitch = 64 } };
            m.Update(At0, amb, null, 0.016);
            var ch = System.Array.Find(m.Channels, c => c.Active);
            Assert.That(ch?.Sound, Is.EqualTo("amb"), "(31+1)·25 = 800 UU radius covers 100 UU");
            Assert.That(ch.Ambient, Is.True);
            Assert.That(ch.Id, Is.EqualTo(3 * 16 + 8), "SLOT_Ambient id");
            Assert.That(ch.Volume, Is.EqualTo(2f * 128 * 0.7f / 255f).Within(1e-5));
            Assert.That(ch.Gain, Is.GreaterThan(0f));
            m.Update(At0, amb, null, 0.016);
            Assert.That(System.Array.FindAll(m.Channels, c => c.Active).Length, Is.EqualTo(1), "not started twice");
            var far = new Ue1AudioMixer.Listener { X = 2000, Fx = 1, Ry = 1 };
            m.Update(far, amb, null, 0.016);
            Assert.That(ch.Active, Is.False, "1900 UU away: stopped");
        }

        [Test]
        public void Audio_GainAndPan_FollowTheListener()
        {
            var m = new Ue1AudioMixer();
            int ch = m.PlaySound(1, 1, false, "s", 0, 800, 0, 1, 1600, 1, At0, 10);
            m.Update(At0, null, null, 0.016, 1f);
            Assert.That(m.Channels[ch].Gain, Is.EqualTo(0.5f).Within(1e-4), "linear roll-off at half the radius");
            Assert.That(m.Channels[ch].Pan, Is.EqualTo(1f).Within(1e-4), "+Y is the listener's right");
            m.Update(At0, null, null, 20, 1f);
            Assert.That(m.Channels[ch].Active, Is.False, "a 10 s sound ends");
        }

        // ------------------------------------------------------------------------------------------ canvas

        sealed class FakeContent : ICanvasContent
        {
            public readonly CanvasFont F;
            public FakeContent()
            {
                // 8×10 glyphs for every printable ASCII character except lower case (falls back to upper case).
                var page = new CanvasFont.Page { Texture = "Fake.Font", Chars = new CanvasFont.Glyph[256] };
                for (int c = 32; c < 127; c++) if (c < 'a' || c > 'z') page.Chars[c] = new CanvasFont.Glyph { StartU = c * 8 % 256, StartV = c / 32 * 10, USize = 8, VSize = 10 };
                F = new CanvasFont { Path = "Fake.Font", CharactersPerPage = 256, Pages = new[] { page } };
            }
            public CanvasFont Font(string path) => path == "Fake.Font" ? F : null;
            public bool TextureInfo(string path, out int u, out int v, out bool masked) { u = 64; v = 32; masked = path == "Fake.Masked"; return true; }
        }

        [Test]
        public void CanvasRecorder_Text_GlyphByGlyph_WithCaseFallback()
        {
            var f = new FakeContent().F;
            var frame = new CanvasFrame();
            int adv = CanvasRecorder.Text(frame, f, "Abé", 10, 20, 1, 255, 255, 255, CanvasRecorder.TextFlags(CanvasRecorder.STY_Masked));
            Assert.That(frame.Items.Count, Is.EqualTo(2), "é has no glyph: nothing drawn, no advance");
            Assert.That(adv, Is.EqualTo(18), "advance = USize + SpaceX per drawn glyph");
            Assert.That(frame.Items[1].X, Is.EqualTo(19));
            Assert.That(frame.Items[1].U, Is.EqualTo('B' * 8 % 256), "b drawn with B's cell");
            Assert.That(frame.Items[0].PolyFlags & CanvasRecorder.PF_Masked, Is.Not.Zero, "text is always masked");
            Assert.That(CanvasRecorder.GlyphSize(f, 'b', out _, out _), Is.False, "GetGlyphSize itself has no case fallback");
            Assert.That(CanvasRecorder.GlyphSize(f, 'B', out int w, out int h) && w == 8 && h == 10);
        }

        [Test]
        public void CanvasRecorder_TileFlags()
        {
            Assert.That(CanvasRecorder.TileFlags(CanvasRecorder.STY_Normal, false, true), Is.EqualTo(CanvasRecorder.PF_Masked), "texture's own masked flag");
            Assert.That(CanvasRecorder.TileFlags(CanvasRecorder.STY_Translucent, true, false), Is.EqualTo(CanvasRecorder.PF_Translucent | CanvasRecorder.PF_NoSmooth));
            var frame = new CanvasFrame();
            CanvasRecorder.Tile(frame, "T", 0, 0, 1, 1, 0, 0, 1, 1, 1, 1, 1, CanvasRecorder.TileFlags(CanvasRecorder.STY_None, false, false));
            Assert.That(frame.Items, Is.Empty, "STY_None draws nothing");
        }

        [Test]
        public void InputScript_KeysTapsTeleports()
        {
            var s = InputScript.Parse(new[]
            {
                "# comment", "f3540 teleport -32 -4100 94 -16384 200 60", "f3600 press Up", "f3620 tap Ctrl", "f3621 mouse 5 -3", "f3800 release Up",
            });
            Assert.That(s.Teleports.Count, Is.EqualTo(1));
            Assert.That(s.Teleports[0].Yaw, Is.EqualTo(-16384));
            Assert.That(s.LastFrame, Is.EqualTo(3800));
            var a = s.FrameFor(3599);
            Assert.That(a.aForward, Is.EqualTo(0f));
            Assert.That(s.FrameFor(3600).aForward, Is.EqualTo(1f));
            for (int i = 3601; i < 3620; i++) s.FrameFor(i);
            var j = s.FrameFor(3620);
            Assert.That(j.WasPressed(PlayerButtons.Jump) && j.Held(PlayerButtons.Jump) && j.aUp == 1f && j.aForward == 1f);
            var k = s.FrameFor(3621);
            Assert.That(k.Held(PlayerButtons.Jump), Is.False, "tap = one tick");
            Assert.That(k.MouseX, Is.EqualTo(5f));
            for (int i = 3622; i < 3800; i++) s.FrameFor(i);
            Assert.That(s.FrameFor(3800).aForward, Is.EqualTo(0f));
        }

        [Test]
        public void SaveStore_RoundTrip_AndHeaderOnly()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "hpremake_savetest_" + System.Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveStore(dir);
                var s = new SaveGame
                {
                    Map = "Lev_Tut1", Tick = 1234, SavedUtc = new System.DateTime(2026, 11, 8, 12, 0, 0, System.DateTimeKind.Utc), Reason = "savepoint",
                    Info = new SaveInfo { NumBeans = 12, NumStars = 1, NumPoints = 30, SavePointId = 2, CurrentLevel = "Lev_Tut1" },
                    Players = 3, Snapshot = new byte[] { 1, 2, 3, 4 }, Thumbnail = new byte[] { 9 },
                };
                store.Write(2, s);
                var h = store.Read(2, headerOnly: true);
                Assert.That(h.Map, Is.EqualTo("Lev_Tut1"));
                Assert.That(h.Info.NumBeans, Is.EqualTo(12));
                Assert.That(h.Players, Is.EqualTo(3));
                var f = store.Read(2);
                Assert.That(f.Snapshot, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
                Assert.That(f.SavedUtc, Is.EqualTo(s.SavedUtc));
                var list = store.List();
                Assert.That(list.Count, Is.EqualTo(SaveStore.Slots));
                Assert.That(list[2], Is.Not.Null);
                Assert.That(list[1], Is.Null);
            }
            finally { if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true); }
        }

    }
}
