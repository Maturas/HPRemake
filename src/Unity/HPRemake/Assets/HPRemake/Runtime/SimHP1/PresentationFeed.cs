using System;
using System.Collections.Generic;
using HP.Fx.Particles;

namespace HPRemake.Simulation
{
    /// <summary>
    /// What the particle and blob-shadow presenters read each frame: the local simulation (<see cref="HPSimulation"/>)
    /// or, on an online client, the host's presentation state (<see cref="RemotePresentation"/>).
    /// </summary>
    public interface IFxFeed
    {
        /// <summary>Simulation tick of the state read (particles advance by the ticks that passed).</summary>
        int FxTick { get; }
        /// <summary>Changes when the state starts over (new level, load): presenters drop what they hold.</summary>
        object FxEpoch { get; }
        void ReadParticleSystems(List<ParticleSource> into);
        void ReadShadows(List<ShadowSource> into);
    }

    public sealed partial class HPSimulation : IFxFeed
    {
        int IFxFeed.FxTick => Tick;
        object IFxFeed.FxEpoch => this;
    }

    /// <summary>HP3 sprite-emitter state. Each peer reads the emitter definition from its local game data.</summary>
    public struct Hp3EmitterState
    {
        public int Id;
        public string Class, Name, GestureSpell;
        public HP.Sim.Vector Location, LineStart, LineTarget;
        public int Pitch, Yaw, Roll;
        public bool Placed, Hidden, Killed, HasLine, HasLineTarget, AddOverTime, DeleteOverTime;
        public float Opacity, GestureRadius, TimeToFill, TimeToHit, TimeSoFar, LineTargetRadius;
        public int SurfaceId;
        public float SurfaceRate;
    }

    /// <summary>Per player slot presentation state (the pawn's view of the world that is not an actor pose).</summary>
    public struct SlotPresentation
    {
        public bool Present;
        public bool HasMusic;
        public MusicState Music;
        public bool HasFlash;
        public float FlashR, FlashG, FlashB, FlashW;
        public bool CutScene;
        /// <summary>A player-1-only section is running (session-wide; sent with every present slot, IPresentationSource.InPlayer1OnlySection).</summary>
        public bool Player1Only;
        /// <summary>The pawn's UnrealScript state ("SpellLearning" switches the right stick to gesture drawing).</summary>
        public string PawnState;
        public string Subtitle;
        public bool WaitingForParty;
        public float ScriptFov;
    }

    /// <summary>
    /// The presentation state of one tick beyond actor poses, as the host sends it to online clients (M3 unity2 item 1):
    /// per-slot music/flash/cut-scene/pawn state, ambient sound sources, blob shadows, ParticleFX descriptors and the
    /// HUD canvases the host's HUD script drew for each remote player's view. Events (sounds) travel separately
    /// (<see cref="EventsMessage"/>), because they must not be lost with an unreliable snapshot.
    /// </summary>
    public sealed class PresentationFrame
    {
        public const int MaxSlots = 3;
        public readonly SlotPresentation[] Slots = new SlotPresentation[MaxSlots];
        public readonly List<AmbientSoundState> Ambient = new List<AmbientSoundState>();
        public readonly List<ShadowSource> Shadows = new List<ShadowSource>();
        public readonly List<ParticleSource> Particles = new List<ParticleSource>();
        /// <summary>Script-controlled lights (TriggerLight…): object name → live LightBrightness (FaithfulLighting.ApplyScriptLights).</summary>
        public readonly List<(string Name, byte Brightness)> Lights = new List<(string, byte)>();
        /// <summary>The HUD drawn for each slot's own view (null = none / not sent).</summary>
        public readonly CanvasFrame[] Hud = new CanvasFrame[MaxSlots];
        /// <summary>Co-op cut-scene follow view: the followed player's HUD drawn for view slot i (null = none).</summary>
        public readonly CanvasFrame[] FollowHud = new CanvasFrame[MaxSlots];
        public bool HasHp3View;
        public int Hp3CutSceneSlot = -1;
        public int Hp3DementorSlot = -1;
        /// <summary>FB1210 C10 (co-op, not the original): the slot whose player controls a Lapifors rabbit or a Draconifors
        /// bird (−1: none); the other views follow it unless their player chose his own view.</summary>
        public int Hp3CreatureSlot = -1;
        public int Hp3MaterialRevision;
        public readonly List<(int Owner, string Bone, string Sequence, float Frame, float Alpha, int Stage)> Hp3CastChannels = new();
        public readonly List<(int Owner, string Bone, int Pitch, int Yaw, int Roll, float Alpha)> Hp3BoneTurns = new();
        public readonly List<Hp3EmitterState> Hp3Emitters = new();
        public readonly Dictionary<string, int> Hp3MaterialSwitches = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public void Clear()
        {
            for (int i = 0; i < MaxSlots; i++) { Slots[i] = default; Hud[i] = null; FollowHud[i] = null; }
            Ambient.Clear();
            Shadows.Clear();
            Particles.Clear();
            Lights.Clear();
            HasHp3View = false;
            Hp3CutSceneSlot = Hp3DementorSlot = Hp3CreatureSlot = -1;
            Hp3MaterialRevision = 0;
            Hp3MaterialSwitches.Clear();
            Hp3CastChannels.Clear();
            Hp3BoneTurns.Clear();
            Hp3Emitters.Clear();
        }
    }

    /// <summary>
    /// Byte layout of a <see cref="PresentationFrame"/> as <see cref="SectionCount"/> independent sections (each delta
    /// coded on its own inside the snapshot message): 0 slots + ambient, 1 shadows, 2 particles, 3..5 HUD of slot 0..2,
    /// 6..8 follow-view HUD of view slot 0..2 (an empty section = no canvas). Fixed-size records come before strings
    /// where records repeat, so consecutive ticks XOR to little.
    /// </summary>
    public static class PresentationCodec
    {
        public const byte Version = 2;
        public const int SectionCount = 3 + 2 * PresentationFrame.MaxSlots;
        const ushort NullString = 0xFFFF;

        public static byte[][] Encode(PresentationFrame f)
        {
            var res = new byte[SectionCount][];
            var w = new ByteWriter(512);
            EncodeSlots(f, w); res[0] = w.ToArray(); w.Clear();
            EncodeShadows(f.Shadows, w); res[1] = w.ToArray(); w.Clear();
            EncodeParticles(f.Particles, w); res[2] = w.ToArray();
            for (int s = 0; s < PresentationFrame.MaxSlots; s++)
            {
                res[3 + s] = EncodeCanvas(f.Hud[s]);
                res[3 + PresentationFrame.MaxSlots + s] = EncodeCanvas(f.FollowHud[s]);
            }
            return res;
        }

        /// <summary>Decodes sections <paramref name="offset"/>..offset+<see cref="SectionCount"/>−1 of <paramref name="sections"/>.</summary>
        public static void Decode(IReadOnlyList<byte[]> sections, int offset, PresentationFrame into)
        {
            into.Clear();
            byte[] Sec(int i) => offset + i < sections.Count ? sections[offset + i] : null;
            var s0 = Sec(0);
            if (s0 != null && s0.Length > 0) DecodeSlots(new ByteReader(s0), into);
            var s1 = Sec(1);
            if (s1 != null && s1.Length > 0) DecodeShadows(new ByteReader(s1), into.Shadows);
            var s2 = Sec(2);
            if (s2 != null && s2.Length > 0) DecodeParticles(new ByteReader(s2), into.Particles);
            for (int s = 0; s < PresentationFrame.MaxSlots; s++)
            {
                into.Hud[s] = DecodeCanvas(Sec(3 + s));
                into.FollowHud[s] = DecodeCanvas(Sec(3 + PresentationFrame.MaxSlots + s));
            }
        }

        // ------------------------------------------------------------------------------------------ slots + ambient

        static void EncodeSlots(PresentationFrame f, ByteWriter w)
        {
            w.U8(Version);
            w.U8(PresentationFrame.MaxSlots);
            foreach (var s in f.Slots)
            {
                w.U8((byte)((s.Present ? 1 : 0) | (s.HasMusic ? 2 : 0) | (s.HasFlash ? 4 : 0) | (s.CutScene ? 8 : 0)
                    | (s.Player1Only ? 16 : 0) | (s.WaitingForParty ? 32 : 0)));
                w.F32(s.FlashR); w.F32(s.FlashG); w.F32(s.FlashB); w.F32(s.FlashW);
                w.U8(s.Music.SongSection); w.U8((byte)s.Music.Transition); w.U8(s.Music.PercentMusicVolume); w.Bool(s.Music.DontLoop);
            }
            foreach (var s in f.Slots) { w.Str(s.Music.Song); w.Str(s.PawnState); w.Str(s.Subtitle); }
            w.VarU((uint)f.Ambient.Count);
            foreach (var a in f.Ambient)
            {
                w.I32(a.ActorId); w.F32(a.X); w.F32(a.Y); w.F32(a.Z);
                w.U8(a.SoundRadius); w.U8(a.SoundVolume); w.U8(a.SoundPitch);
            }
            foreach (var a in f.Ambient) w.Str(a.Sound);
            // M4.1: script-controlled light brightness, appended (frames without it end here; no version change).
            w.VarU((uint)f.Lights.Count);
            foreach (var l in f.Lights) w.U8(l.Brightness);
            foreach (var l in f.Lights) w.Str(l.Name);
            // Optional HP3 state. HP1 and HP2 keep their existing frame layout.
            if (!f.HasHp3View) return;
            w.U8((byte)(f.Hp3CutSceneSlot + 1));
            w.U8((byte)(f.Hp3DementorSlot + 1));
            foreach (var s in f.Slots) w.F32(s.ScriptFov);
            w.I32(f.Hp3MaterialRevision);
            w.VarU((uint)f.Hp3MaterialSwitches.Count);
            foreach (var state in f.Hp3MaterialSwitches) { w.Str(state.Key); w.I32(state.Value); }
            foreach (var a in f.Ambient)
            {
                w.F32(a.RadiusUe2); w.F32(a.LightScale);
                w.Bool(a.FullVolume); w.U8(a.Occlusion);
            }
            w.VarU((uint)f.Hp3CastChannels.Count);
            foreach (var c in f.Hp3CastChannels)
            {
                w.I32(c.Owner); w.Str(c.Bone); w.Str(c.Sequence);
                w.F32(c.Frame); w.F32(c.Alpha); w.I32(c.Stage);
            }
            w.VarU((uint)f.Hp3BoneTurns.Count);
            foreach (var b in f.Hp3BoneTurns)
            {
                w.I32(b.Owner); w.Str(b.Bone);
                w.I32(b.Pitch); w.I32(b.Yaw); w.I32(b.Roll); w.F32(b.Alpha);
            }
            EncodeHp3Emitters(f.Hp3Emitters, w);
            w.U8((byte)(f.Hp3CreatureSlot + 1));   // FB1210 C10, appended
        }

        static void DecodeSlots(ByteReader r, PresentationFrame f)
        {
            byte v = r.U8();
            if (v != Version) throw new FormatException($"presentation version {v}, expected {Version}");
            int n = r.U8();
            var tmp = new SlotPresentation[n];
            for (int i = 0; i < n; i++)
            {
                byte fl = r.U8();
                var s = new SlotPresentation
                {
                    Present = (fl & 1) != 0, HasMusic = (fl & 2) != 0, HasFlash = (fl & 4) != 0, CutScene = (fl & 8) != 0, Player1Only = (fl & 16) != 0,
                    WaitingForParty = (fl & 32) != 0,
                    FlashR = r.F32(), FlashG = r.F32(), FlashB = r.F32(), FlashW = r.F32(),
                };
                s.Music.SongSection = r.U8(); s.Music.Transition = (MusicTransition)r.U8(); s.Music.PercentMusicVolume = r.U8(); s.Music.DontLoop = r.Bool();
                tmp[i] = s;
            }
            for (int i = 0; i < n; i++) { tmp[i].Music.Song = r.Str(); tmp[i].PawnState = r.Str(); tmp[i].Subtitle = r.Str(); }
            for (int i = 0; i < n && i < PresentationFrame.MaxSlots; i++) f.Slots[i] = tmp[i];
            int m = (int)r.VarU();
            if (m > 1 << 16) throw new FormatException("ambient count out of range");
            for (int i = 0; i < m; i++)
                f.Ambient.Add(new AmbientSoundState { ActorId = r.I32(), X = r.F32(), Y = r.F32(), Z = r.F32(), SoundRadius = r.U8(), SoundVolume = r.U8(), SoundPitch = r.U8() });
            for (int i = 0; i < m; i++) { var a = f.Ambient[i]; a.Sound = r.Str(); f.Ambient[i] = a; }
            if (r.Remaining <= 0) return;
            int nl = (int)r.VarU();
            if (nl > 1 << 12) throw new FormatException("light count out of range");
            var br = new byte[nl];
            for (int i = 0; i < nl; i++) br[i] = r.U8();
            for (int i = 0; i < nl; i++) f.Lights.Add((r.Str(), br[i]));
            if (r.Remaining <= 0) return;
            f.HasHp3View = true;
            f.Hp3CutSceneSlot = r.U8() - 1;
            f.Hp3DementorSlot = r.U8() - 1;
            if (f.Hp3CutSceneSlot >= PresentationFrame.MaxSlots || f.Hp3DementorSlot >= PresentationFrame.MaxSlots)
                throw new FormatException("HP3 camera slot out of range");
            for (int i = 0; i < PresentationFrame.MaxSlots; i++) f.Slots[i].ScriptFov = r.F32();
            f.Hp3MaterialRevision = r.I32();
            int ns = (int)r.VarU();
            if (ns < 0 || ns > 1 << 12) throw new FormatException("material switch count out of range");
            for (int i = 0; i < ns; i++)
            {
                string key = r.Str();
                int value = r.I32();
                if (key == null) throw new FormatException("material switch name missing");
                f.Hp3MaterialSwitches[key] = value;
            }
            for (int i = 0; i < f.Ambient.Count; i++)
            {
                var a = f.Ambient[i];
                a.RadiusUe2 = r.F32(); a.LightScale = r.F32();
                a.FullVolume = r.Bool(); a.Occlusion = r.U8();
                f.Ambient[i] = a;
            }
            int channels = (int)r.VarU();
            if (channels < 0 || channels > 1 << 14) throw new FormatException("cast channel count out of range");
            for (int i = 0; i < channels; i++)
                f.Hp3CastChannels.Add((r.I32(), r.Str(), r.Str(), r.F32(), r.F32(), r.I32()));
            int turns = (int)r.VarU();
            if (turns < 0 || turns > 1 << 14) throw new FormatException("bone turn count out of range");
            for (int i = 0; i < turns; i++)
                f.Hp3BoneTurns.Add((r.I32(), r.Str(), r.I32(), r.I32(), r.I32(), r.F32()));
            if (r.Remaining > 0) DecodeHp3Emitters(r, f.Hp3Emitters);
            if (r.Remaining > 0)
            {
                f.Hp3CreatureSlot = r.U8() - 1;
                if (f.Hp3CreatureSlot >= PresentationFrame.MaxSlots) throw new FormatException("HP3 creature slot out of range");
            }
        }

        static void EncodeHp3Emitters(List<Hp3EmitterState> emitters, ByteWriter w)
        {
            w.VarU((uint)emitters.Count);
            foreach (var e in emitters)
            {
                w.I32(e.Id); w.Str(e.Class); w.Str(e.Name);
                w.U8((byte)((e.Placed ? 1 : 0) | (e.Hidden ? 2 : 0) | (e.Killed ? 4 : 0) |
                    (e.HasLine ? 8 : 0) | (e.HasLineTarget ? 16 : 0) | (e.AddOverTime ? 32 : 0) | (e.DeleteOverTime ? 64 : 0)));
                WritePosition(w, e.Location);
                w.I32(e.Pitch); w.I32(e.Yaw); w.I32(e.Roll);
                w.F32(e.Opacity);
                w.I32(e.SurfaceId);
                if (e.SurfaceId > 0) w.F32(e.SurfaceRate);
                w.Str(e.GestureSpell);
                if (e.GestureSpell != null) w.F32(e.GestureRadius);
                if (!e.HasLine) continue;
                WritePosition(w, e.LineStart);
                w.F32(e.TimeToFill); w.F32(e.TimeToHit); w.F32(e.TimeSoFar);
                if (!e.HasLineTarget) continue;
                WritePosition(w, e.LineTarget);
                w.F32(e.LineTargetRadius);
            }
        }

        static void DecodeHp3Emitters(ByteReader r, List<Hp3EmitterState> emitters)
        {
            int n = (int)r.VarU();
            if (n < 0 || n > 1 << 14) throw new FormatException("HP3 emitter count out of range");
            for (int i = 0; i < n; i++)
            {
                var e = new Hp3EmitterState { Id = r.I32(), Class = r.Str(), Name = r.Str() };
                byte flags = r.U8();
                e.Placed = (flags & 1) != 0; e.Hidden = (flags & 2) != 0; e.Killed = (flags & 4) != 0;
                e.HasLine = (flags & 8) != 0; e.HasLineTarget = (flags & 16) != 0;
                e.AddOverTime = (flags & 32) != 0; e.DeleteOverTime = (flags & 64) != 0;
                e.Location = ReadPosition(r);
                e.Pitch = r.I32(); e.Yaw = r.I32(); e.Roll = r.I32();
                e.Opacity = r.F32();
                e.SurfaceId = r.I32();
                if (e.SurfaceId > 0) e.SurfaceRate = r.F32();
                e.GestureSpell = r.Str();
                if (e.GestureSpell != null) e.GestureRadius = r.F32();
                if (e.HasLine)
                {
                    e.LineStart = ReadPosition(r);
                    e.TimeToFill = r.F32(); e.TimeToHit = r.F32(); e.TimeSoFar = r.F32();
                    if (e.HasLineTarget)
                    {
                        e.LineTarget = ReadPosition(r);
                        e.LineTargetRadius = r.F32();
                    }
                }
                if (!string.IsNullOrEmpty(e.Class)) emitters.Add(e);
            }
        }

        static void WritePosition(ByteWriter w, HP.Sim.Vector v) { w.F32(v.X); w.F32(v.Y); w.F32(v.Z); }
        static HP.Sim.Vector ReadPosition(ByteReader r) => new HP.Sim.Vector(r.F32(), r.F32(), r.F32());

        // ------------------------------------------------------------------------------------------ shadows

        static void EncodeShadows(List<ShadowSource> list, ByteWriter w)
        {
            var table = new StringTable();
            w.VarU((uint)list.Count);
            foreach (var s in list)
            {
                w.I32(s.OwnerId); w.F32(s.X); w.F32(s.Y); w.F32(s.Z);
                w.Bool(s.Hit); w.F32(s.HitX); w.F32(s.HitY); w.F32(s.HitZ); w.F32(s.NX); w.F32(s.NY); w.F32(s.NZ);
                w.U16(table.Index(s.Texture)); w.F32(s.Opacity); w.U8(s.Style);
            }
            table.Write(w);
        }

        static void DecodeShadows(ByteReader r, List<ShadowSource> into)
        {
            int n = (int)r.VarU();
            if (n > 1 << 16) throw new FormatException("shadow count out of range");
            var tex = new ushort[n];
            int first = into.Count;
            for (int i = 0; i < n; i++)
            {
                var s = new ShadowSource
                {
                    OwnerId = r.I32(), X = r.F32(), Y = r.F32(), Z = r.F32(),
                    Hit = r.Bool(), HitX = r.F32(), HitY = r.F32(), HitZ = r.F32(), NX = r.F32(), NY = r.F32(), NZ = r.F32(),
                };
                tex[i] = r.U16();
                s.Opacity = r.F32();
                s.Style = r.U8();
                into.Add(s);
            }
            var t = StringTable.Read(r);
            for (int i = 0; i < n; i++) { var s = into[first + i]; s.Texture = StringTable.Get(t, tex[i]); into[first + i] = s; }
        }

        // ------------------------------------------------------------------------------------------ particles

        static void EncodeParticles(List<ParticleSource> list, ByteWriter w)
        {
            w.VarU((uint)list.Count);
            foreach (var p in list)
            {
                w.I32(p.ActorId); w.U8(p.Style); w.Bool(p.Hidden);
                for (int i = 0; i < p.Textures.Length; i++) w.Str(p.Textures[i]);
                WriteDesc(w, p.Desc, 0);
            }
        }

        static void DecodeParticles(ByteReader r, List<ParticleSource> into)
        {
            int n = (int)r.VarU();
            if (n > 1 << 16) throw new FormatException("particle system count out of range");
            for (int i = 0; i < n; i++)
            {
                var p = new ParticleSource { ActorId = r.I32(), Style = r.U8(), Hidden = r.Bool() };
                for (int k = 0; k < p.Textures.Length; k++) p.Textures[k] = r.Str();
                p.Desc = ReadDesc(r, 0);
                into.Add(p);
            }
        }

        static void V(ByteWriter w, Vec3 v) { w.F32(v.X); w.F32(v.Y); w.F32(v.Z); }
        static Vec3 V(ByteReader r) => new Vec3(r.F32(), r.F32(), r.F32());
        static void P(ByteWriter w, FloatParam p) { w.F32(p.Base); w.F32(p.Rand); }
        static FloatParam P(ByteReader r) => new FloatParam(r.F32(), r.F32());
        static void C(ByteWriter w, ColorParam c) { w.U8(c.Base.R); w.U8(c.Base.G); w.U8(c.Base.B); w.U8(c.Base.A); w.U8(c.Rand.R); w.U8(c.Rand.G); w.U8(c.Rand.B); w.U8(c.Rand.A); }
        static ColorParam C(ByteReader r) => new ColorParam { Base = new Rgba(r.U8(), r.U8(), r.U8(), r.U8()), Rand = new Rgba(r.U8(), r.U8(), r.U8(), r.U8()) };

        /// <summary>Every field of <see cref="ParticleSystemDesc"/> (declaration order; EditMode test checks completeness by reflection).</summary>
        public static void WriteDesc(ByteWriter w, ParticleSystemDesc d, int depth)
        {
            w.Bool(d != null);
            if (d == null) return;
            V(w, d.Location); w.I32(d.Rotation.Pitch); w.I32(d.Rotation.Yaw); w.I32(d.Rotation.Roll);
            w.F32(d.DrawScale); V(w, d.OwnerVelocity); w.Bool(d.HasOwner); V(w, d.ZoneGravity);
            P(w, d.ParticlesPerSec); P(w, d.SourceWidth); P(w, d.SourceHeight); P(w, d.SourceDepth);
            P(w, d.Period); P(w, d.Decay); P(w, d.AngularSpreadWidth); P(w, d.AngularSpreadHeight);
            w.Bool(d.bSteadyState); w.Bool(d.bPrime);
            P(w, d.Speed); P(w, d.Lifetime);
            C(w, d.ColorStart); C(w, d.ColorEnd);
            P(w, d.AlphaStart); P(w, d.AlphaEnd); P(w, d.SizeWidth); P(w, d.SizeLength); P(w, d.SizeEndScale); P(w, d.SpinRate); P(w, d.DripTime);
            w.Bool(d.bUpdate); w.Bool(d.bVelocityRelative); w.Bool(d.bSystemRelative);
            w.F32(d.ParentBlend);
            w.F32(d.AlphaDelay); w.F32(d.ColorDelay); w.F32(d.SizeDelay); w.F32(d.AlphaGrowPeriod); w.F32(d.SizeGrowPeriod);
            w.F32(d.Chaos); w.F32(d.ChaosDelay); w.F32(d.Elasticity);
            V(w, d.Attraction); w.F32(d.Damping); w.U8(d.Distribution);
            w.VarU(d.Pattern == null ? 0u : (uint)d.Pattern.Length + 1);
            if (d.Pattern != null) foreach (var p in d.Pattern) V(w, p);
            w.F32(d.WindModifier); w.Bool(d.bWindPerParticle); w.F32(d.GravityModifier); V(w, d.Gravity);
            w.I32(d.ParticlesAlive); w.I32(d.ParticlesMax); w.U8(d.RenderPrimitive); w.Bool(d.bEmit);
            V(w, d.LastEmitLocation);
            if (depth < 4) WriteDesc(w, d.Parent, depth + 1);
            else w.Bool(false);
        }

        public static ParticleSystemDesc ReadDesc(ByteReader r, int depth)
        {
            if (!r.Bool()) return null;
            if (depth > 4) throw new FormatException("particle parent chain too deep");
            var d = new ParticleSystemDesc();
            d.Location = V(r); d.Rotation = new Rot3(r.I32(), r.I32(), r.I32());
            d.DrawScale = r.F32(); d.OwnerVelocity = V(r); d.HasOwner = r.Bool(); d.ZoneGravity = V(r);
            d.ParticlesPerSec = P(r); d.SourceWidth = P(r); d.SourceHeight = P(r); d.SourceDepth = P(r);
            d.Period = P(r); d.Decay = P(r); d.AngularSpreadWidth = P(r); d.AngularSpreadHeight = P(r);
            d.bSteadyState = r.Bool(); d.bPrime = r.Bool();
            d.Speed = P(r); d.Lifetime = P(r);
            d.ColorStart = C(r); d.ColorEnd = C(r);
            d.AlphaStart = P(r); d.AlphaEnd = P(r); d.SizeWidth = P(r); d.SizeLength = P(r); d.SizeEndScale = P(r); d.SpinRate = P(r); d.DripTime = P(r);
            d.bUpdate = r.Bool(); d.bVelocityRelative = r.Bool(); d.bSystemRelative = r.Bool();
            d.ParentBlend = r.F32();
            d.AlphaDelay = r.F32(); d.ColorDelay = r.F32(); d.SizeDelay = r.F32(); d.AlphaGrowPeriod = r.F32(); d.SizeGrowPeriod = r.F32();
            d.Chaos = r.F32(); d.ChaosDelay = r.F32(); d.Elasticity = r.F32();
            d.Attraction = V(r); d.Damping = r.F32(); d.Distribution = r.U8();
            uint pn = r.VarU();
            if (pn > 1 << 16) throw new FormatException("pattern too long");
            if (pn > 0) { d.Pattern = new Vec3[pn - 1]; for (int i = 0; i < d.Pattern.Length; i++) d.Pattern[i] = V(r); }
            d.WindModifier = r.F32(); d.bWindPerParticle = r.Bool(); d.GravityModifier = r.F32(); d.Gravity = V(r);
            d.ParticlesAlive = r.I32(); d.ParticlesMax = r.I32(); d.RenderPrimitive = r.U8(); d.bEmit = r.Bool();
            d.LastEmitLocation = V(r);
            d.Parent = ReadDesc(r, depth + 1);
            return d;
        }

        // ------------------------------------------------------------------------------------------ HUD canvas

        public static byte[] EncodeCanvas(CanvasFrame f)
        {
            if (f == null) return Array.Empty<byte>();
            var w = new ByteWriter(16 + f.Items.Count * 48);
            var table = new StringTable();
            w.U16((ushort)f.SizeX); w.U16((ushort)f.SizeY);
            w.VarU((uint)f.Items.Count);
            foreach (var it in f.Items)
            {
                w.U16(table.Index(it.Texture));
                w.F32(it.X); w.F32(it.Y); w.F32(it.W); w.F32(it.H); w.F32(it.U); w.F32(it.V); w.F32(it.UL); w.F32(it.VL);
                w.U8(it.R); w.U8(it.G); w.U8(it.B); w.U8(it.A);
                w.I32(unchecked((int)it.PolyFlags));
            }
            table.Write(w);
            return w.ToArray();
        }

        public static CanvasFrame DecodeCanvas(byte[] b)
        {
            if (b == null || b.Length == 0) return null;
            var r = new ByteReader(b);
            var f = new CanvasFrame { SizeX = r.U16(), SizeY = r.U16() };
            int n = (int)r.VarU();
            if (n > 1 << 16) throw new FormatException("canvas item count out of range");
            var tex = new ushort[n];
            for (int i = 0; i < n; i++)
            {
                tex[i] = r.U16();
                f.Items.Add(new CanvasItem
                {
                    X = r.F32(), Y = r.F32(), W = r.F32(), H = r.F32(), U = r.F32(), V = r.F32(), UL = r.F32(), VL = r.F32(),
                    R = r.U8(), G = r.U8(), B = r.U8(), A = r.U8(), PolyFlags = unchecked((uint)r.I32()),
                });
            }
            var t = StringTable.Read(r);
            for (int i = 0; i < n; i++) { var it = f.Items[i]; it.Texture = StringTable.Get(t, tex[i]); f.Items[i] = it; }
            return f;
        }

        sealed class StringTable
        {
            readonly List<string> _list = new List<string>();
            readonly Dictionary<string, ushort> _index = new Dictionary<string, ushort>(StringComparer.Ordinal);

            public ushort Index(string s)
            {
                if (s == null) return NullString;
                if (!_index.TryGetValue(s, out var i)) { i = (ushort)_list.Count; _index[s] = i; _list.Add(s); }
                return i;
            }

            public void Write(ByteWriter w) { w.VarU((uint)_list.Count); foreach (var s in _list) w.Str(s); }

            public static string[] Read(ByteReader r)
            {
                int m = (int)r.VarU();
                if (m > 1 << 16) throw new FormatException("string table too large");
                var t = new string[m];
                for (int i = 0; i < m; i++) t[i] = r.Str();
                return t;
            }

            public static string Get(string[] t, ushort i) => i == NullString ? null : i < t.Length ? t[i] : throw new FormatException("string index out of range");
        }
    }

    /// <summary>
    /// The online client's presentation source (M3 unity2 item 1): the host's <see cref="PresentationFrame"/>s, kept per
    /// network tick as received and decoded for the tick the client's interpolated picture shows, so music, fades, HUD,
    /// particles and shadows change with the picture. Implements the same read interfaces as the local simulation, so the
    /// presenters (SimAudio, MusicPlayer, ParticlePresenter, ShadowPresenter, GameUi fades) run unchanged.
    /// </summary>
    public sealed class RemotePresentation : IPresentationSource, IFxFeed
    {
        /// <summary>Frames kept (≈1 s at 60 Hz; the render clock runs a few ticks behind the newest).</summary>
        public int Capacity = 64;
        readonly SortedList<int, byte[][]> _stored = new SortedList<int, byte[][]>();
        int _offset = 1;
        public PresentationFrame Current { get; } = new PresentationFrame();
        /// <summary>Network tick of <see cref="Current"/> (−1 = none yet).</summary>
        public int Tick { get; private set; } = -1;
        /// <summary>Incremented whenever <see cref="Current"/> changes (HUD refresh).</summary>
        public int Version { get; private set; }
        object _epoch = new object();

        /// <summary>Keeps the presentation sections of a received snapshot (<paramref name="offset"/> = index of the first presentation section).</summary>
        public void Store(int tick, byte[][] sections, int offset = 1)
        {
            _offset = offset;
            _stored[tick] = sections;
            while (_stored.Count > Capacity) _stored.RemoveAt(0);
        }

        /// <summary>Makes the newest stored frame at or before <paramref name="renderTick"/> current (the oldest if all are later).</summary>
        public bool Select(double renderTick)
        {
            if (_stored.Count == 0 || double.IsNaN(renderTick)) return false;
            int pick = _stored.Keys[0];
            foreach (var t in _stored.Keys) { if (t <= renderTick) pick = t; else break; }
            if (pick == Tick) return false;
            PresentationCodec.Decode(_stored[pick], _offset, Current);
            Tick = pick;
            Version++;
            // Frames older than the picked one are not needed again.
            while (_stored.Count > 0 && _stored.Keys[0] < pick) _stored.RemoveAt(0);
            return true;
        }

        /// <summary>A new level or load: forget everything (presenters see a new <see cref="FxEpoch"/>).</summary>
        public void Reset()
        {
            _stored.Clear();
            Current.Clear();
            Tick = -1;
            Version++;
            _epoch = new object();
        }

        public int FxTick => Tick;
        public object FxEpoch => _epoch;
        public void ReadParticleSystems(List<ParticleSource> into) => into.AddRange(Current.Particles);
        public void ReadShadows(List<ShadowSource> into) => into.AddRange(Current.Shadows);
        public void ReadAmbientSounds(List<AmbientSoundState> into) => into.AddRange(Current.Ambient);

        bool Slot(int slot, out SlotPresentation s)
        {
            s = default;
            if (slot < 0 || slot >= PresentationFrame.MaxSlots) return false;
            s = Current.Slots[slot];
            return s.Present;
        }

        public bool TryReadMusic(int slot, out MusicState music)
        {
            music = default;
            if (!Slot(slot, out var s) || !s.HasMusic) return false;
            music = s.Music;
            return true;
        }

        public SaveInfo ReadSaveInfo() => default;

        public bool TryReadViewFlash(int slot, out float r, out float g, out float b, out float w)
        {
            r = g = b = 0; w = 1;
            if (!Slot(slot, out var s) || !s.HasFlash) return false;
            r = s.FlashR; g = s.FlashG; b = s.FlashB; w = s.FlashW;
            return true;
        }

        public bool InCutScene(int slot) => Slot(slot, out var s) && s.CutScene;

        public bool InPlayer1OnlySection()
        {
            for (int i = 0; i < PresentationFrame.MaxSlots; i++)
                if (Current.Slots[i].Present) return Current.Slots[i].Player1Only;
            return false;
        }
        public float ScriptFov(int slot) => Slot(slot, out var s) ? s.ScriptFov : 0f;
        public string PawnState(int slot) => Slot(slot, out var s) ? s.PawnState : null;

        /// <summary>The host's live LightBrightness of a script-controlled light (−1 = not sent).</summary>
        public float LightBrightnessOf(string objectName)
        {
            foreach (var l in Current.Lights) if (string.Equals(l.Name, objectName, StringComparison.OrdinalIgnoreCase)) return l.Brightness;
            return -1f;
        }
        public CanvasFrame Hud(int slot) => slot >= 0 && slot < PresentationFrame.MaxSlots ? Current.Hud[slot] : null;
        public CanvasFrame FollowHud(int viewSlot) => viewSlot >= 0 && viewSlot < PresentationFrame.MaxSlots ? Current.FollowHud[viewSlot] : null;
    }
}
