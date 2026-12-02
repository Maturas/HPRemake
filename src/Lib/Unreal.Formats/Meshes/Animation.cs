using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Meshes
{
    /// <summary>
    /// One bone track of a sequence (AnalogTrack). KnowWonder serialises only the key COUNTS, PosScale and TimeScale
    /// (FORMAT_SkeletalMesh.txt §3); the keys live in the animation's pools and are sliced in Moves/track order
    /// (post-load fix-up Engine.dll!0x11a032..0x11a0c1).
    /// In-memory layout used by ApplyAnim (0x24 bytes): +4 KeyQuat, +0xC KeyPos, +0x10 NumPos, +0x14 KeyTime,
    /// +0x18 NumKeys, +0x1C PosScale, +0x20 TimeScale (USkeletalMesh::ApplyAnim Engine.dll!0x11b710).
    /// </summary>
    public sealed class AnalogTrack
    {
        public uint Flags;
        /// <summary>Stored (conjugated) orientations, decoded with FAnimVec::Quat (Engine.dll!0x119dd0).</summary>
        public Quat[] KeyQuat = Array.Empty<Quat>();
        /// <summary>Positions, decoded with FAnimVec::Vector(PosScale) (Engine.dll!0x103c20). One key = constant.</summary>
        public Vec3[] KeyPos = Array.Empty<Vec3>();
        /// <summary>Raw TimePool bytes: frames since the previous key (the first byte is not read by the engine).</summary>
        public byte[] KeyTimeDeltas = Array.Empty<byte>();
        /// <summary>Absolute key times in seconds, accumulated in float exactly like ApplyAnim: t[k] = t[k-1] + delta[k]*TimeScale, t[0]=0.</summary>
        public float[] KeyTime = Array.Empty<float>();
        /// <summary>Max |component| of the track's positions (FAnimVec::Init Engine.dll!0x119bd0); 0 if none.</summary>
        public float PosScale;
        /// <summary>Seconds per KeyTime unit (1/30 in every HP1 track).</summary>
        public float TimeScale;
        // Raw INT16 key components, kept for byte-exact round trips/tests.
        public short[] RawQuat = Array.Empty<short>();
        public short[] RawPos = Array.Empty<short>();

        /// <summary>Key count as the engine sees it (AnalogTrack+0x18 = NumTime; NumQuat == NumTime in all HP1 data).</summary>
        public int NumKeys => KeyTime.Length;
    }

    /// <summary>
    /// MotionChunk (Engine.dll!0x11ff00), one per sequence and in the same order. KnowWonder variant: NO RootTrack
    /// (FORMAT §3). Root motion is not stored: PlayAnim(..., RootBone 'move') is resolved natively from the root
    /// bone's key deltas (ApplyAnim root-motion branch, actor flag 0x20 at AActor+0x28; USkeletalMesh::AdjustRootMovement
    /// 0x11eca0 / AnimCycleMovement 0x11ee20 — not ported here).
    /// </summary>
    public sealed class MotionChunk
    {
        public Vec3 RootSpeed3D;
        /// <summary>Sequence length in seconds (= NumFrames / Rate). ApplyAnim samples at AnimFrame(0..1) × TrackTime.</summary>
        public float TrackTime;
        public int StartBone;
        public uint Flags;
        /// <summary>0..N-1 or empty. NOT used by ApplyAnim: track j always drives RefBones[j].</summary>
        public int[] BoneIndices = Array.Empty<int>();
        public AnalogTrack[] AnimTracks = Array.Empty<AnalogTrack>();
    }

    /// <summary>
    /// UAnimation (UAnimation::Serialize Engine.dll!0x119fa0; FORMAT_SkeletalMesh.txt §3) with the KnowWonder key pools.
    /// Same layout in HP2 (tools/hp2/meshes.py).
    /// </summary>
    public sealed class Animation
    {
        public string PackageName;
        public string Name;
        public int ExportRef;

        public NamedBone[] RefBones = Array.Empty<NamedBone>();
        public MotionChunk[] Moves = Array.Empty<MotionChunk>();
        public List<MeshAnimSeq> AnimSeqs = new List<MeshAnimSeq>();

        public int QuatPoolCount, PosPoolCount, TimePoolCount;
        /// <summary>True when the track key counts consume each pool exactly (verified for all 381 HP1 animations).</summary>
        public bool PoolsExactlyUsed;
        public int LeftoverBytes;

        /// <summary>(π/2)/32767 as the float in Engine.dll .rdata 0x104dba2c (FAnimVec::Quat).</summary>
        public const float QuatScale = 4.79383634228725e-05f;
        /// <summary>1/32767 as the float in Engine.dll .rdata 0x1047b3e8 (FAnimVec::Vector; ApplyAnim uses 3.051851e-05).</summary>
        public const float PosUnit = 3.051851e-05f;

        public int SequenceIndex(string name)
        {
            for (int i = 0; i < AnimSeqs.Count; i++)
                if (string.Equals(AnimSeqs[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        public MeshAnimSeq Sequence(string name)
        {
            int i = SequenceIndex(name);
            return i < 0 ? null : AnimSeqs[i];
        }

        /// <summary>
        /// FAnimVec::Quat (Engine.dll!0x119dd0): x = sin(sx·k), y = sin(sy·k), z = sin(sz·k), k = (π/2)/32767,
        /// w = sqrt(max(0, 1 − x² − y² − z²)) — w ≥ 0 always. Computed in float like the x87 code (float10 sin, stored float).
        /// </summary>
        public static Quat DecodeQuat(short sx, short sy, short sz)
        {
            float x = (float)Math.Sin(sx * (double)QuatScale);
            float y = (float)Math.Sin(sy * (double)QuatScale);
            float z = (float)Math.Sin(sz * (double)QuatScale);
            float w2 = ((1f - x * x) - y * y) - z * z;
            if (w2 <= 0f) w2 = 0f;
            return new Quat(x, y, z, (float)Math.Sqrt(w2));
        }

        /// <summary>FAnimVec::Vector(scale) (Engine.dll!0x103c20) as inlined in ApplyAnim: k = PosScale·3.051851e-05; v = s·k.</summary>
        public static Vec3 DecodePos(short sx, short sy, short sz, float posScale)
        {
            float k = posScale * PosUnit;
            return new Vec3(sx * k, sy * k, sz * k);
        }

        public static Animation Read(Package pkg, ExportEntry e)
        {
            if (!string.Equals(e.ClassName, "Animation", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"{e.Path} is a {e.ClassName}, not an Animation");
            var a = new Animation { PackageName = pkg.Name, Name = e.Name, ExportRef = e.Ref };
            ObjectReader.ReadObject(pkg, e, out var r);
            var c = new MeshStream(pkg, r);

            a.RefBones = c.Array(() => new NamedBone { Name = c.Name(), Flags = r.U32(), ParentIndex = r.I32() });
            a.Moves = c.Array(() =>
            {
                var m = new MotionChunk { RootSpeed3D = c.Vec(), TrackTime = r.F32(), StartBone = r.I32(), Flags = r.U32() };
                m.BoneIndices = c.Array(() => r.I32());
                // AnalogTrack as serialised (Engine.dll!0x1201b0): DWORD Flags, INDEX NumQuat, INDEX NumPos (!0x1204b0),
                // INDEX NumTime (!0x120410), FLOAT PosScale, FLOAT TimeScale. Keys come from the pools below.
                m.AnimTracks = c.Array(() =>
                {
                    var t = new AnalogTrack { Flags = r.U32() };
                    int nq = c.Count(0), np = c.Count(0), nt = c.Count(0);
                    t.PosScale = r.F32();
                    t.TimeScale = r.F32();
                    t.KeyQuat = new Quat[nq];
                    t.KeyPos = new Vec3[np];
                    t.KeyTime = new float[nt];
                    return t;
                });
                return m;
            });
            a.AnimSeqs = new List<MeshAnimSeq>(c.Array(() => MeshReader.ReadAnimSeq(c)));

            // Pools: INDEX n + n × 3 INT16 (bulk Engine.dll!0x11f300), twice, then INDEX n + n BYTE (bulk !0x163a0).
            a.QuatPoolCount = c.Count(6);
            int quatOff = r.Position;
            r.Skip(a.QuatPoolCount * 6);
            a.PosPoolCount = c.Count(6);
            int posOff = r.Position;
            r.Skip(a.PosPoolCount * 6);
            a.TimePoolCount = c.Count(1);
            int timeOff = r.Position;
            r.Skip(a.TimePoolCount);
            a.LeftoverBytes = r.Limit - r.Position;

            var d = pkg.Data;
            int qi = 0, pi = 0, ti = 0;
            bool overrun = false;
            foreach (var m in a.Moves)
                foreach (var t in m.AnimTracks)
                {
                    int nq = t.KeyQuat.Length, np = t.KeyPos.Length, nt = t.KeyTime.Length;
                    if (qi + nq > a.QuatPoolCount || pi + np > a.PosPoolCount || ti + nt > a.TimePoolCount)
                    {
                        overrun = true;
                        break;
                    }
                    t.RawQuat = new short[nq * 3];
                    for (int k = 0; k < nq * 3; k++) t.RawQuat[k] = I16(d, quatOff + (qi * 3 + k) * 2);
                    for (int k = 0; k < nq; k++) t.KeyQuat[k] = DecodeQuat(t.RawQuat[3 * k], t.RawQuat[3 * k + 1], t.RawQuat[3 * k + 2]);
                    t.RawPos = new short[np * 3];
                    for (int k = 0; k < np * 3; k++) t.RawPos[k] = I16(d, posOff + (pi * 3 + k) * 2);
                    for (int k = 0; k < np; k++) t.KeyPos[k] = DecodePos(t.RawPos[3 * k], t.RawPos[3 * k + 1], t.RawPos[3 * k + 2], t.PosScale);
                    t.KeyTimeDeltas = new byte[nt];
                    Buffer.BlockCopy(d, timeOff + ti, t.KeyTimeDeltas, 0, nt);
                    // ApplyAnim Engine.dll!0x11b710: acc = (float)byte[k] * TimeScale + acc for k >= 1 (byte 0 ignored, always 0).
                    float acc = 0f;
                    for (int k = 0; k < nt; k++)
                    {
                        if (k > 0) acc = t.KeyTimeDeltas[k] * t.TimeScale + acc;
                        t.KeyTime[k] = acc;
                    }
                    qi += nq;
                    pi += np;
                    ti += nt;
                }
            if (overrun) throw new UFormatException($"{pkg.Name}.{e.Name}: animation tracks overrun the key pools");
            a.PoolsExactlyUsed = qi == a.QuatPoolCount && pi == a.PosPoolCount && ti == a.TimePoolCount;
            return a;
        }

        static short I16(byte[] d, int o) => unchecked((short)(d[o] | (d[o + 1] << 8)));

        public override string ToString() => $"Animation {PackageName}.{Name} ({AnimSeqs.Count} seqs, {RefBones.Length} bones)";
    }
}
