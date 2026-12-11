using System;
using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Network snapshot of the presentation state: the <see cref="SimActorState"/> list of one tick (what
    /// <see cref="ISimulation.ReadActors"/> returned), not the full world. Decision (unity agent, M2): the full HP.Sim
    /// world snapshot of Lev_Tut1 is ~1.3–1.4 MB and takes ~36 ms (.NET) / ~300 ms (editor Mono) to produce, which cannot
    /// run every tick; clients only draw (own-player prediction is M4), so they receive what they draw. The full
    /// snapshot stays the format for save/load/rewind and for an M4 client that simulates.
    ///
    /// Layout (fixed-size records first, strings last, so consecutive ticks XOR-delta (<see cref="SnapshotDelta"/>) to
    /// almost nothing when only a few actors move): magic, version, tick, count, count × 108-byte record, string table.
    /// Strings (class, anim sequence, object name, mesh) are indices into the table (0xFFFF = null); the table lists
    /// strings in first-use order.
    /// </summary>
    public static class ActorStateCodec
    {
        public const ushort Magic = 0x5341; // "AS"
        public const byte Version = 8; // 8: HP3 spawned static meshes and bone attachments (FB1210 C7). 7: per-actor material overrides for HP2 co-op.
        const ushort NullString = 0xFFFF;
        const int SkinSlots = 8;

        public static byte[] Encode(int tick, IReadOnlyList<SimActorState> states)
        {
            var w = new ByteWriter(16 + states.Count * 96 + 512);
            Encode(tick, states, w);
            return w.ToArray();
        }

        /// <summary>
        /// PERF round 2 (docs/milestones/PERF.md): the string table of one encode, kept across encodes (one per thread).
        /// Each string object maps (by reference: the simulation hands out the same objects tick after tick) to an entry
        /// shared by all strings of equal content (found by ordinal comparison only the first time an object is seen),
        /// which holds its table index in the current encode and its UTF-8 bytes. Before, every snapshot hashed ~14,000
        /// strings by content. The table (first-use order) and the bytes are exactly as before.
        /// </summary>
        sealed class StringTable
        {
            sealed class Entry { public int Stamp; public ushort Index; public byte[] Utf8; }

            public readonly List<string> Table = new List<string>();
            readonly List<Entry> _entries = new List<Entry>();
            readonly Dictionary<string, Entry> _byRef = new Dictionary<string, Entry>(RefComparer.Instance);
            readonly Dictionary<string, Entry> _byContent = new Dictionary<string, Entry>(StringComparer.Ordinal);
            int _stamp;

            public void Begin()
            {
                Table.Clear();
                _entries.Clear();
                if (++_stamp == int.MaxValue || _byRef.Count > 65536) { _byRef.Clear(); _byContent.Clear(); _stamp = 1; }
            }

            public ushort Of(string s)
            {
                if (s == null) return NullString;
                if (!_byRef.TryGetValue(s, out var e))
                {
                    if (!_byContent.TryGetValue(s, out e)) _byContent[s] = e = new Entry();
                    _byRef[s] = e;
                }
                if (e.Stamp != _stamp) { e.Stamp = _stamp; e.Index = (ushort)Table.Count; Table.Add(s); _entries.Add(e); }
                return e.Index;
            }

            /// <summary>The table as ByteWriter.Str writes it (table strings are never null).</summary>
            public void WriteTable(ByteWriter w)
            {
                w.VarU((uint)Table.Count);
                for (int i = 0; i < Table.Count; i++)
                {
                    var e = _entries[i];
                    var b = e.Utf8 ??= System.Text.Encoding.UTF8.GetBytes(Table[i]);
                    w.VarU((uint)b.Length + 1);
                    w.Bytes(b, 0, b.Length);
                }
            }
        }

        sealed class RefComparer : IEqualityComparer<string>
        {
            public static readonly RefComparer Instance = new RefComparer();
            public bool Equals(string x, string y) => ReferenceEquals(x, y);
            public int GetHashCode(string s) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(s);
        }

        [ThreadStatic] static StringTable _strings;
        [ThreadStatic] static List<int> _overrideIdx;
        [ThreadStatic] static List<int> _extraIdx;

        /// <summary>Bytes of one actor record (the fixed part written per state).</summary>
        const int RecordBytes = 152;

        public static void Encode(int tick, IReadOnlyList<SimActorState> states, ByteWriter w)
        {
            var st = _strings ??= new StringTable();
            st.Begin();
            w.U16(Magic);
            w.U8(Version);
            w.I32(tick);
            w.I32(states.Count);
            int overrides = 0;
            // PERF round 4: the records with material overrides are remembered here instead of a second pass copying
            // every state again (same bytes, same order).
            var oi = _overrideIdx ??= new List<int>();
            oi.Clear();
            var xi = _extraIdx ??= new List<int>();
            xi.Clear();
            // PERF round 2: room for all fixed records at once, then unchecked writes (same bytes as the checked writers).
            w.Reserve(states.Count * RecordBytes);
            for (int k = 0; k < states.Count; k++)
            {
                var s = states[k];
                w.RawI32(s.Id);
                w.RawU8((byte)(sbyte)s.PlayerSlot);
                w.RawU16(st.Of(s.ClassName));
                w.RawF32(s.X); w.RawF32(s.Y); w.RawF32(s.Z);
                w.RawI32(s.Pitch); w.RawI32(s.Yaw); w.RawI32(s.Roll);
                w.RawI32(s.ViewPitch); w.RawI32(s.ViewYaw);
                w.RawF32(s.VelX); w.RawF32(s.VelY); w.RawF32(s.VelZ);
                w.RawF32(s.CollisionRadius); w.RawF32(s.CollisionHeight);
                w.RawU8(s.Physics);
                w.RawU16(st.Of(s.AnimSequence));
                w.RawF32(s.AnimFrame); w.RawF32(s.AnimRate);
                w.RawU8((byte)((s.Hidden ? 1 : 0) | (s.IsViewCamera ? 2 : 0) | (s.AnimMove ? 4 : 0)));
                w.RawU8(s.TeleportCount);
                w.RawU16(st.Of(s.Name));
                w.RawU16(st.Of(s.Mesh));
                w.RawU8(s.DrawType);
                w.RawF32(s.DrawScale);
                w.RawI32(s.CameraId);
                w.RawU16(st.Of(s.Texture));
                w.RawU8(s.Style);
                w.RawF32(s.MeshOffsetZ);
                w.RawF32(s.PrePivotX); w.RawF32(s.PrePivotY); w.RawF32(s.PrePivotZ);
                w.RawF32(s.Transparency);
                w.RawU16(st.Of(s.WeaponMesh));
                w.RawF32(s.WeaponTransparency);
                w.RawU8(s.LightType); w.RawU8(s.LightEffect); w.RawU8(s.LightBrightness); w.RawU8(s.LightHue); w.RawU8(s.LightSaturation); w.RawU8(s.LightRadius);
                w.RawI32(s.ChannelOwnerId);
                w.RawU16(st.Of(s.ChannelRootBone));
                w.RawU8(s.ModernFlags);
                w.RawF32(s.ModernShoulder); w.RawF32(s.ModernCamClear);
                if (s.StaticMesh != null || s.AttachParentId != 0)
                {
                    xi.Add(k);
                    st.Of(s.StaticMesh);
                    st.Of(s.AttachBone);
                }
                if (!s.Unlit && s.Skin == null && s.Skins == null) continue;
                overrides++;
                oi.Add(k);
                st.Of(s.Skin);
                if (s.Skins != null)
                    for (int slot = 0; slot < Math.Min(s.Skins.Length, SkinSlots); slot++) st.Of(s.Skins[slot]);
            }
            st.WriteTable(w);
            w.VarU((uint)overrides);
            for (int o = 0; o < oi.Count; o++)
            {
                int k = oi[o];
                var s = states[k];
                w.VarU((uint)k);
                w.Bool(s.Unlit);
                w.U16(st.Of(s.Skin));
                int count = s.Skins == null ? 0 : Math.Min(s.Skins.Length, SkinSlots);
                w.U8((byte)count);
                for (int slot = 0; slot < count; slot++) w.U16(st.Of(s.Skins[slot]));
            }
            // v8 (FB1210 C7, co-op online): HP3 actors the simulation spawned as static meshes (the beans, the wizard card)
            // and UE2 bone attachments (held wands, a held wizard cracker). Before, a guest had DrawType 8 without the mesh
            // and drew nothing: the beans were invisible to the other players.
            w.VarU((uint)xi.Count);
            for (int o = 0; o < xi.Count; o++)
            {
                var s = states[xi[o]];
                w.VarU((uint)xi[o]);
                w.U16(st.Of(s.StaticMesh));
                w.I32(s.AttachParentId);
                w.U16(st.Of(s.AttachBone));
                w.F32(s.RelX); w.F32(s.RelY); w.F32(s.RelZ);
                w.I32(s.RelPitch); w.I32(s.RelYaw); w.I32(s.RelRoll);
            }
        }

        public static int Decode(byte[] data, List<SimActorState> into) => Decode(data, 0, data.Length, into);

        /// <summary>
        /// PERF round 3: per-thread scratch of <see cref="Decode(byte[], int, int, List{SimActorState})"/> — the record and
        /// string-index arrays and the string cache are reused (before: ~2,000 records (~400 KB), their index array and every
        /// table string new per Grandstaircase_hub snapshot, ~60 a second on a guest: its GC ran ~1.6 times a second).
        /// The decoded states are the same (strings equal by content; a repeated name is the same object).
        /// </summary>
        sealed class DecodeScratch
        {
            public SimActorState[] Recs = new SimActorState[0];
            public ushort[] StrIdx = new ushort[0];
            public string[] Table = new string[0];
            public readonly Utf8StringCache Strings = new Utf8StringCache();
        }

        [ThreadStatic] static DecodeScratch _decode;

        /// <summary>Decodes the actor-state snapshot in <paramref name="data"/>[<paramref name="offset"/>, +<paramref name="length"/>).</summary>
        public static int Decode(byte[] data, int offset, int length, List<SimActorState> into)
        {
            var r = new ByteReader(data, offset, length);
            if (r.U16() != Magic) throw new FormatException("not an actor-state snapshot");
            byte v = r.U8();
            if (v != Version) throw new FormatException($"actor-state snapshot version {v}, expected {Version}");
            int tick = r.I32();
            int n = r.I32();
            if (n < 0 || n > 1 << 20) throw new FormatException("actor count out of range");
            var sc = _decode ??= new DecodeScratch();
            if (sc.Recs.Length < n) sc.Recs = new SimActorState[n + n / 4 + 16];
            if (sc.StrIdx.Length < n * 7) sc.StrIdx = new ushort[sc.Recs.Length * 7];
            var recs = sc.Recs;
            var strIdx = sc.StrIdx;
            for (int k = 0; k < n; k++)
            {
                var s = new SimActorState();
                s.Id = r.I32();
                s.PlayerSlot = (sbyte)r.U8();
                strIdx[k * 7] = r.U16();
                s.X = r.F32(); s.Y = r.F32(); s.Z = r.F32();
                s.Pitch = r.I32(); s.Yaw = r.I32(); s.Roll = r.I32();
                s.ViewPitch = r.I32(); s.ViewYaw = r.I32();
                s.VelX = r.F32(); s.VelY = r.F32(); s.VelZ = r.F32();
                s.CollisionRadius = r.F32(); s.CollisionHeight = r.F32();
                s.Physics = r.U8();
                strIdx[k * 7 + 1] = r.U16();
                s.AnimFrame = r.F32(); s.AnimRate = r.F32();
                byte flags = r.U8();
                s.Hidden = (flags & 1) != 0;
                s.IsViewCamera = (flags & 2) != 0;
                s.AnimMove = (flags & 4) != 0;
                s.TeleportCount = r.U8();
                strIdx[k * 7 + 2] = r.U16();
                strIdx[k * 7 + 3] = r.U16();
                s.DrawType = r.U8();
                s.DrawScale = r.F32();
                s.CameraId = r.I32();
                strIdx[k * 7 + 4] = r.U16();
                s.Style = r.U8();
                s.MeshOffsetZ = r.F32();
                s.PrePivotX = r.F32(); s.PrePivotY = r.F32(); s.PrePivotZ = r.F32();
                s.Transparency = r.F32();
                strIdx[k * 7 + 5] = r.U16();
                s.WeaponTransparency = r.F32();
                s.LightType = r.U8(); s.LightEffect = r.U8(); s.LightBrightness = r.U8(); s.LightHue = r.U8(); s.LightSaturation = r.U8(); s.LightRadius = r.U8();
                s.ChannelOwnerId = r.I32();
                strIdx[k * 7 + 6] = r.U16();
                s.ModernFlags = r.U8();
                s.ModernShoulder = r.F32(); s.ModernCamClear = r.F32();
                recs[k] = s;
            }
            int m = (int)r.VarU();
            if (m < 0 || m > 1 << 20) throw new FormatException("string table out of range");
            if (sc.Table.Length < m) sc.Table = new string[m + m / 4 + 16];
            var table = sc.Table;
            for (int i = 0; i < m; i++) table[i] = r.Str(sc.Strings);
            string T(ushort i) => i == NullString ? null : (i < m ? table[i] : throw new FormatException("string index out of range"));
            uint overrides = r.VarU();
            if (overrides > n) throw new FormatException("too many material overrides");
            for (int i = 0; i < overrides; i++)
            {
                uint actor = r.VarU();
                if (actor >= n) throw new FormatException("material override actor out of range");
                ref var state = ref recs[actor];
                state.Unlit = r.Bool();
                state.Skin = T(r.U16());
                int count = r.U8();
                if (count > SkinSlots) throw new FormatException("too many skin slots");
                if (count == 0) continue;
                state.Skins = new string[SkinSlots];
                for (int slot = 0; slot < count; slot++) state.Skins[slot] = T(r.U16());
            }
            uint extras = r.VarU();
            if (extras > n) throw new FormatException("too many static mesh / attachment records");
            for (int i = 0; i < extras; i++)
            {
                uint actor = r.VarU();
                if (actor >= n) throw new FormatException("static mesh / attachment actor out of range");
                ref var state = ref recs[actor];
                state.StaticMesh = T(r.U16());
                state.AttachParentId = r.I32();
                state.AttachBone = T(r.U16());
                state.RelX = r.F32(); state.RelY = r.F32(); state.RelZ = r.F32();
                state.RelPitch = r.I32(); state.RelYaw = r.I32(); state.RelRoll = r.I32();
            }
            for (int k = 0; k < n; k++)
            {
                var s = recs[k];
                s.ClassName = T(strIdx[k * 7]);
                s.AnimSequence = T(strIdx[k * 7 + 1]);
                s.Name = T(strIdx[k * 7 + 2]);
                s.Mesh = T(strIdx[k * 7 + 3]);
                s.Texture = T(strIdx[k * 7 + 4]);
                s.WeaponMesh = T(strIdx[k * 7 + 5]);
                s.ChannelRootBone = T(strIdx[k * 7 + 6]);
                into.Add(s);
            }
            return tick;
        }
    }
}
