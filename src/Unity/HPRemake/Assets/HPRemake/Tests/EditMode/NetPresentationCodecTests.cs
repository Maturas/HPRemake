using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HP.Fx.Particles;
using HPRemake.Simulation;
using NUnit.Framework;

namespace HPRemake.Tests
{
    /// <summary>
    /// M3 unity2 item 1: the online client's presentation messages — sectioned snapshot deltas, the presentation frame
    /// (slots, ambient, shadows, ParticleFX descriptors, HUD canvases), events, level and view messages, and the
    /// client's tick selection.
    /// </summary>
    public sealed class NetPresentationCodecTests
    {
        [Test]
        public void Hp3ViewStateRoundTripsAndClearsWhenAbsent()
        {
            var frame = new PresentationFrame { HasHp3View = true, Hp3CutSceneSlot = 1, Hp3DementorSlot = 2, Hp3CreatureSlot = 1, Hp3MaterialRevision = 17 };
            frame.Slots[1] = new SlotPresentation { Present = true, ScriptFov = 52f };
            frame.Hp3MaterialSwitches.Add("Test.Switch", 3);
            frame.Ambient.Add(new AmbientSoundState { ActorId = 9, Sound = "Test.Sound", RadiusUe2 = 1200f, LightScale = 0.75f, FullVolume = true, Occlusion = 2 });
            frame.Hp3CastChannels.Add((13, "clav", "cast", 0.25f, 0.5f, 14));
            frame.Hp3BoneTurns.Add((13, "head", 500, -100, 0, 0.5f));
            frame.Hp3Emitters.Add(new Hp3EmitterState
            {
                Id = 90, Class = "TestEmitter", Killed = true, HasLine = true, HasLineTarget = true, AddOverTime = true,
                LineStart = new HP.Sim.Vector(4, 5, 6), LineTarget = new HP.Sim.Vector(14, 15, 16), TimeToHit = 0.5f,
                TimeToFill = 0.8f, TimeSoFar = 0.4f, LineTargetRadius = 40,
            });
            var decoded = new PresentationFrame();
            PresentationCodec.Decode(PresentationCodec.Encode(frame), 0, decoded);
            Assert.That(decoded.HasHp3View, Is.True);
            Assert.That(decoded.Hp3CutSceneSlot, Is.EqualTo(1));
            Assert.That(decoded.Hp3DementorSlot, Is.EqualTo(2));
            Assert.That(decoded.Hp3CreatureSlot, Is.EqualTo(1));   // FB1210 C10
            Assert.That(decoded.Slots[1].ScriptFov, Is.EqualTo(52f));
            Assert.That(decoded.Hp3MaterialRevision, Is.EqualTo(17));
            Assert.That(decoded.Hp3MaterialSwitches["test.switch"], Is.EqualTo(3));
            Assert.That(decoded.Ambient[0].RadiusUe2, Is.EqualTo(1200f));
            Assert.That(decoded.Ambient[0].LightScale, Is.EqualTo(0.75f));
            Assert.That(decoded.Ambient[0].FullVolume, Is.True);
            Assert.That(decoded.Ambient[0].Occlusion, Is.EqualTo(2));
            Assert.That(decoded.Hp3CastChannels, Is.EqualTo(frame.Hp3CastChannels));
            Assert.That(decoded.Hp3BoneTurns, Is.EqualTo(frame.Hp3BoneTurns));
            Assert.That(decoded.Hp3Emitters, Is.EqualTo(frame.Hp3Emitters));

            frame.Clear();
            PresentationCodec.Decode(PresentationCodec.Encode(frame), 0, decoded);
            Assert.That(decoded.HasHp3View, Is.False);
            Assert.That(decoded.Hp3CutSceneSlot, Is.EqualTo(-1));
            Assert.That(decoded.Hp3DementorSlot, Is.EqualTo(-1));
            Assert.That(decoded.Hp3CreatureSlot, Is.EqualTo(-1));
            Assert.That(decoded.Slots[1].ScriptFov, Is.Zero);
            Assert.That(decoded.Hp3MaterialSwitches, Is.Empty);
            Assert.That(decoded.Hp3Emitters, Is.Empty);
        }

        /// <summary>FB1210 C7: a spawned static mesh (an HP3 bean) and a bone attachment reach the guest (actor-state v8).</summary>
        [Test]
        public void ActorState_StaticMeshAndAttachmentRoundTrip()
        {
            var states = new List<SimActorState>
            {
                new SimActorState { Id = 5, ClassName = "harry", Mesh = "HP3.Harry", DrawType = 2 },
                new SimActorState { Id = 6, ClassName = "Jellybean", DrawType = 8, StaticMesh = "HP3_GamePlay_sm.BeanPickup", DrawScale = 1f },
                new SimActorState { Id = 7, ClassName = "WeaponWand", Mesh = "HP3.Wand", DrawType = 2, AttachParentId = 5, AttachBone = "hand_r",
                    RelX = 1f, RelY = 2f, RelZ = 3f, RelPitch = 100, RelYaw = -200, RelRoll = 300 },
            };
            var back = new List<SimActorState>();
            Assert.That(ActorStateCodec.Decode(ActorStateCodec.Encode(42, states), back), Is.EqualTo(42));
            Assert.That(back.Count, Is.EqualTo(3));
            Assert.That(back[0].StaticMesh, Is.Null);
            Assert.That(back[0].AttachParentId, Is.Zero);
            Assert.That(back[1].StaticMesh, Is.EqualTo("HP3_GamePlay_sm.BeanPickup"));
            Assert.That(back[1].DrawType, Is.EqualTo(8));
            Assert.That(back[2].AttachParentId, Is.EqualTo(5));
            Assert.That(back[2].AttachBone, Is.EqualTo("hand_r"));
            Assert.That(back[2].RelX == 1f && back[2].RelY == 2f && back[2].RelZ == 3f);
            Assert.That(back[2].RelPitch == 100 && back[2].RelYaw == -200 && back[2].RelRoll == 300);
        }

        static byte[] Bytes(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }

        [Test]
        public void SectionedSnapshot_DeltaPerSection_RoundTrips_AndLengthChangeDoesNotShiftOthers()
        {
            var a0 = Bytes(3000, 1);
            var hud0 = Bytes(2000, 2);
            var tail = Bytes(4000, 3);
            var s0 = SnapshotSections.Join(new[] { a0, hud0, tail });
            // Section 0 grows by 92 bytes (an actor spawned), the HUD changes a little, the tail stays.
            var a1 = a0.Concat(Bytes(92, 4)).ToArray();
            var hud1 = (byte[])hud0.Clone();
            hud1[17] ^= 0x40;
            var s1 = SnapshotSections.Join(new[] { a1, hud1, tail });

            var hist = new SnapshotHistory(8);
            hist.Put(10, s0);
            var w = new ByteWriter();
            SnapshotMessage.Write(w, 11, 10, s0, s1, 7);
            int sectioned = w.Length;
            Assert.That(SnapshotMessage.TryRead(new ByteReader(w.ToArray()), hist, out int tick, out byte epoch, out var dec));
            Assert.That(tick, Is.EqualTo(11));
            Assert.That(epoch, Is.EqualTo(7));
            // Sectioned decoding can return a pooled buffer with spare bytes.
            var parts = SnapshotSections.Split(dec);
            Assert.That(parts.Length, Is.EqualTo(3));
            Assert.That(parts[0], Is.EqualTo(a1));
            Assert.That(parts[1], Is.EqualTo(hud1));
            Assert.That(parts[2], Is.EqualTo(tail));

            // The same change coded as one flat delta: everything after section 0 moved, so the whole tail is literal.
            w.Clear();
            var flat0 = a0.Concat(hud0).Concat(tail).ToArray();
            var flat1 = a1.Concat(hud1).Concat(tail).ToArray();
            SnapshotMessage.Write(w, 11, 10, flat0, flat1);
            Assert.That(sectioned, Is.LessThan(400), "sectioned delta: new actor + one HUD byte");
            Assert.That(w.Length, Is.GreaterThan(5000), "flat delta pays for the shifted bytes");

            // Flat payloads still round-trip (transport tests send raw bytes).
            hist.Put(20, flat0);
            w.Clear();
            SnapshotMessage.Write(w, 21, 20, flat0, flat1, 3, SnapshotMessage.FlagPrediction);
            Assert.That(SnapshotMessage.TryRead(new ByteReader(w.ToArray()), hist, out _, out byte e2, out byte f2, out var dec2));
            Assert.That(e2, Is.EqualTo(3));
            Assert.That(f2, Is.EqualTo(SnapshotMessage.FlagPrediction), "the host's prediction flag rides in the header");
            Assert.That(dec2, Is.EqualTo(flat1));
        }

        // ------------------------------------------------------------------------------------------ presentation frame

        /// <summary>Fills every public field of an object with distinct non-default values (reflection, so a field added later is covered).</summary>
        static object Fill(Type t, Random r, int depth)
        {
            if (t == typeof(float)) return (float)(r.NextDouble() * 1000 - 500);
            if (t == typeof(int)) return r.Next(-100000, 100000);
            if (t == typeof(byte)) return (byte)r.Next(1, 255);
            if (t == typeof(bool)) return true;
            if (t == typeof(string)) return "s" + r.Next();
            if (t.IsArray)
            {
                var a = Array.CreateInstance(t.GetElementType(), 3);
                for (int i = 0; i < 3; i++) a.SetValue(Fill(t.GetElementType(), r, depth), i);
                return a;
            }
            if (t == typeof(ParticleSystemDesc) && depth > 1) return null;
            var o = Activator.CreateInstance(t);
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.IsInitOnly) continue;
                f.SetValue(o, Fill(f.FieldType, r, depth + 1));
            }
            return o;
        }

        static void AssertSame(object a, object b, string path)
        {
            if (a == null || b == null) { Assert.That(b, Is.EqualTo(a), path); return; }
            var t = a.GetType();
            if (t.IsPrimitive || t == typeof(string) || t.IsEnum) { Assert.That(b, Is.EqualTo(a), path); return; }
            if (t.IsArray)
            {
                var x = (Array)a; var y = (Array)b;
                Assert.That(y.Length, Is.EqualTo(x.Length), path + ".Length");
                for (int i = 0; i < x.Length; i++) AssertSame(x.GetValue(i), y.GetValue(i), $"{path}[{i}]");
                return;
            }
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance)) AssertSame(f.GetValue(a), f.GetValue(b), path + "." + f.Name);
        }

        static CanvasFrame Canvas(int n, int seed)
        {
            var r = new Random(seed);
            var f = new CanvasFrame { SizeX = 853, SizeY = 480 };
            for (int i = 0; i < n; i++)
                f.Items.Add(new CanvasItem
                {
                    Texture = i % 3 == 0 ? "HPMenu.Icons.BeanIcon" : "HPBase.MedInkFont_PageA", X = r.Next(0, 800), Y = r.Next(0, 480), W = 12, H = 16,
                    U = r.Next(0, 256), V = r.Next(0, 256), UL = 12, VL = 16, R = 255, G = 200, B = (byte)i, A = 255, PolyFlags = 0x1000802,
                });
            return f;
        }

        [Test]
        public void PresentationFrame_RoundTrips_EveryField()
        {
            var r = new Random(5);
            var f = new PresentationFrame();
            f.Slots[0] = new SlotPresentation
            {
                Present = true, HasMusic = true, HasFlash = true, CutScene = true, FlashR = 0.1f, FlashG = 0.2f, FlashB = 0.3f, FlashW = 0.25f,
                Music = new MusicState { Song = "happy_hogwarts_mxlp1.happy_hogwarts_mxlp1", SongSection = 0, Transition = MusicTransition.FastFade, PercentMusicVolume = 150, DontLoop = true },
                PawnState = "SpellLearning",
            };
            f.Slots[1] = new SlotPresentation { Present = true, PawnState = "PlayerWalking" };
            f.Ambient.Add(new AmbientSoundState { ActorId = 44, Sound = "AmbientSounds.torch_fire", X = 1, Y = 2, Z = 3, SoundRadius = 32, SoundVolume = 190, SoundPitch = 64 });
            f.Shadows.Add(new ShadowSource { OwnerId = 9, X = 1, Y = 2, Z = 3, Hit = true, HitX = 4, HitY = 5, HitZ = 6, NX = 0, NY = 0, NZ = 1, Texture = "Engine.ShadowT", Opacity = 1, Style = 4 });
            f.Shadows.Add(new ShadowSource { OwnerId = 10, Texture = null });
            var desc = (ParticleSystemDesc)Fill(typeof(ParticleSystemDesc), r, 0);
            desc.Parent = (ParticleSystemDesc)Fill(typeof(ParticleSystemDesc), r, 0);
            desc.Parent.Parent = null;
            desc.Parent.Pattern = null;
            var ps = new ParticleSource { ActorId = 77, Desc = desc, Style = 3, Hidden = false };
            ps.Textures[0] = "HPParticle.hp_fx.Particles.Sparkle_1";
            ps.Textures[3] = "HPParticle.hp_fx.Particles.Sparkle_2";
            f.Particles.Add(ps);
            f.Hud[1] = Canvas(40, 1);
            f.FollowHud[1] = Canvas(25, 2);
            f.Lights.Add(("TriggerLight0", 150));
            f.Lights.Add(("TriggerLight1", 0));

            var sec = PresentationCodec.Encode(f);
            Assert.That(sec.Length, Is.EqualTo(PresentationCodec.SectionCount));
            // As the snapshot carries it: actor states first.
            var all = new byte[1 + sec.Length][];
            all[0] = new byte[] { 1, 2, 3 };
            Array.Copy(sec, 0, all, 1, sec.Length);
            var blob = SnapshotSections.Join(all);
            var g = new PresentationFrame();
            PresentationCodec.Decode(SnapshotSections.Split(blob), 1, g);

            for (int s = 0; s < PresentationFrame.MaxSlots; s++) AssertSame(f.Slots[s], g.Slots[s], $"Slots[{s}]");
            AssertSame(f.Ambient.ToArray(), g.Ambient.ToArray(), "Ambient");
            Assert.That(g.Lights, Is.EqualTo(f.Lights), "script-controlled lights (M4.1)");
            AssertSame(f.Shadows.ToArray(), g.Shadows.ToArray(), "Shadows");
            Assert.That(g.Particles.Count, Is.EqualTo(1));
            Assert.That(g.Particles[0].ActorId, Is.EqualTo(77));
            Assert.That(g.Particles[0].Style, Is.EqualTo(3));
            AssertSame(ps.Textures, g.Particles[0].Textures, "Textures");
            AssertSame(desc, g.Particles[0].Desc, "Desc");
            Assert.That(g.Hud[0], Is.Null);
            Assert.That(g.Hud[2], Is.Null);
            Assert.That(g.FollowHud[0], Is.Null);
            Assert.That(g.Hud[1].SizeX, Is.EqualTo(853));
            AssertSame(f.Hud[1].Items.ToArray(), g.Hud[1].Items.ToArray(), "Hud[1]");
            AssertSame(f.FollowHud[1].Items.ToArray(), g.FollowHud[1].Items.ToArray(), "FollowHud[1]");
        }

        [TestCase(0)]
        [TestCase(HP.Sim.SimEvent.FlagUe2 | HP.Sim.SimEvent.FlagNo3D)]
        public void EventsLevelAndViewMessages_RoundTrip(int soundFlags)
        {
            var ev = new List<SimEvent>
            {
                new SimEvent { Tick = 98, ActorId = 12, Type = "PlaySound", Data = "HPSounds.door_open", Volume = 0.8f, Pitch = 1.1f, Radius = 900, Slot = 5, NoOverride = true,
                               X = 1, Y = 2, Z = 3, Duration = 1.5f, SoundId = 12 * 16 + 11, SourcePlayer = -1, A = 4, B = 5, C = 6, Flags = soundFlags },
                new SimEvent { Tick = 98, ActorId = 1, Type = "PlayMusic", Data = "happy_hogwarts_mxlp1.happy_hogwarts_mxlp1", Slot = 3, SourcePlayer = 0, A = 0, C = 1 },
                new SimEvent { Type = EventsMessage.HudSound, Slot = 1, Data = "HPSounds.menu_sfx.tick", Volume = 0.5f, ActorId = -1 },
            };
            Assert.That(ev.All(e => EventsMessage.Forwarded(e.Type)));
            Assert.That(EventsMessage.Forwarded("Custom"), Is.False);
            var w = new ByteWriter();
            EventsMessage.Write(w, 1234, 2, ev);
            var back = new List<SimEvent>();
            int tick = EventsMessage.Read(new ByteReader(w.ToArray()), out byte epoch, back);
            Assert.That(tick, Is.EqualTo(1234));
            Assert.That(epoch, Is.EqualTo(2));
            AssertSame(ev.ToArray(), back.ToArray(), "events");

            w.Clear();
            new LevelMessage { Epoch = 3, Map = "Lev_Tut1b", FirstTick = 14700, CheckpointReload = true }.Write(w);
            var lm = LevelMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(lm.Epoch == 3 && lm.Map == "Lev_Tut1b" && lm.FirstTick == 14700 && lm.CheckpointReload);

            w.Clear();
            new ViewMessage { Views = new[] { new ViewMessage.View { Slot = 1, SizeX = 853, Subtitles = true, ModernSubtitles = true }, new ViewMessage.View { Slot = 2, SizeX = 640 } } }.Write(w);
            var vm = ViewMessage.Read(new ByteReader(w.ToArray()));
            Assert.That(vm.Views.Length, Is.EqualTo(2));
            Assert.That(vm.Views[0].Slot == 1 && vm.Views[0].SizeX == 853 && vm.Views[0].Subtitles && vm.Views[0].ModernSubtitles);
            Assert.That(vm.Views[1].Slot == 2 && vm.Views[1].SizeX == 640 && !vm.Views[1].Subtitles);
            Assert.That(NetProtocol.Version, Is.EqualTo(10));
        }

        [Test]
        public void RemotePresentation_SelectsTheFrameOfTheRenderTick()
        {
            byte[][] Frame(string song)
            {
                var f = new PresentationFrame();
                f.Slots[0] = new SlotPresentation { Present = true, HasMusic = true, Music = new MusicState { Song = song, PercentMusicVolume = 100 }, CutScene = song == "b" };
                if (song == "b") f.Slots[0].Subtitle = "A line from the host";
                f.Slots[0].WaitingForParty = song == "c";
                f.Hud[0] = Canvas(3, song[0]);
                var sec = PresentationCodec.Encode(f);
                var all = new byte[1 + sec.Length][];
                all[0] = Array.Empty<byte>();
                Array.Copy(sec, 0, all, 1, sec.Length);
                return all;
            }
            var rp = new RemotePresentation();
            Assert.That(rp.Select(double.NaN), Is.False);
            rp.Store(100, Frame("a"));
            rp.Store(101, Frame("b"));
            rp.Store(102, Frame("c"));
            Assert.That(rp.Select(100.6));
            Assert.That(rp.Tick, Is.EqualTo(100));
            Assert.That(rp.TryReadMusic(0, out var m) && m.Song == "a");
            Assert.That(rp.InCutScene(0), Is.False);
            int v = rp.Version;
            Assert.That(rp.Select(100.9), Is.False, "same tick: nothing decoded again");
            Assert.That(rp.Select(101.0));
            Assert.That(rp.Version, Is.GreaterThan(v));
            Assert.That(rp.InCutScene(0), "frame 101");
            Assert.That(rp.Hud(0).Items.Count, Is.EqualTo(3));
            var hud = new HPRemake.Game.HudPresenter { ModernSubtitles = true };
            hud.ApplyRemote(rp, new[] { 1 });
            Assert.That(hud.SubtitleForView(1, 0), Is.EqualTo("A line from the host"));
            Assert.That(rp.Select(102));
            Assert.That(rp.Current.Slots[0].WaitingForParty, Is.True);
            hud.ApplyRemote(rp, new[] { 1 });
            Assert.That(hud.SubtitleForView(1, 0), Is.Null);
            Assert.That(rp.TryReadMusic(1, out _), Is.False, "slot 1 not present");
            var epoch = rp.FxEpoch;
            rp.Reset();
            Assert.That(rp.FxEpoch, Is.Not.SameAs(epoch));
            Assert.That(rp.Tick, Is.EqualTo(-1));
            Assert.That(rp.TryReadMusic(0, out _), Is.False);
        }
    }
}
