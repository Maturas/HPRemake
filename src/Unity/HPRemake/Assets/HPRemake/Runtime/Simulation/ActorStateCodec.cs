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
        public const byte Version = 7; // Per-actor material overrides for HP2 co-op.
        const ushort NullString = 0xFFFF;
        const int SkinSlots = 8;

        public static byte[] Encode(int tick, IReadOnlyList<SimActorState> states)
        {
            var w = new ByteWriter(16 + states.Count * 96 + 512);
            Encode(tick, states, w);
            return w.ToArray();
        }

        public static void Encode(int tick, IReadOnlyList<SimActorState> states, ByteWriter w)
        {
            var table = new List<string>();
            var index = new Dictionary<string, ushort>(StringComparer.Ordinal);
            ushort S(string s)
            {
                if (s == null) return NullString;
                if (!index.TryGetValue(s, out var i)) { i = (ushort)table.Count; index[s] = i; table.Add(s); }
                return i;
            }
            w.U16(Magic);
            w.U8(Version);
            w.I32(tick);
            w.I32(states.Count);
            int overrides = 0;
            for (int k = 0; k < states.Count; k++)
            {
                var s = states[k];
                w.I32(s.Id);
                w.U8((byte)(sbyte)s.PlayerSlot);
                w.U16(S(s.ClassName));
                w.F32(s.X); w.F32(s.Y); w.F32(s.Z);
                w.I32(s.Pitch); w.I32(s.Yaw); w.I32(s.Roll);
                w.I32(s.ViewPitch); w.I32(s.ViewYaw);
                w.F32(s.VelX); w.F32(s.VelY); w.F32(s.VelZ);
                w.F32(s.CollisionRadius); w.F32(s.CollisionHeight);
                w.U8(s.Physics);
                w.U16(S(s.AnimSequence));
                w.F32(s.AnimFrame); w.F32(s.AnimRate);
                w.U8((byte)((s.Hidden ? 1 : 0) | (s.IsViewCamera ? 2 : 0) | (s.AnimMove ? 4 : 0)));
                w.U8(s.TeleportCount);
                w.U16(S(s.Name));
                w.U16(S(s.Mesh));
                w.U8(s.DrawType);
                w.F32(s.DrawScale);
                w.I32(s.CameraId);
                w.U16(S(s.Texture));
                w.U8(s.Style);
                w.F32(s.MeshOffsetZ);
                w.F32(s.PrePivotX); w.F32(s.PrePivotY); w.F32(s.PrePivotZ);
                w.F32(s.Transparency);
                w.U16(S(s.WeaponMesh));
                w.F32(s.WeaponTransparency);
                w.U8(s.LightType); w.U8(s.LightEffect); w.U8(s.LightBrightness); w.U8(s.LightHue); w.U8(s.LightSaturation); w.U8(s.LightRadius);
                w.I32(s.ChannelOwnerId);
                w.U16(S(s.ChannelRootBone));
                w.U8(s.ModernFlags);
                w.F32(s.ModernShoulder); w.F32(s.ModernCamClear);
                if (!s.Unlit && s.Skin == null && s.Skins == null) continue;
                overrides++;
                S(s.Skin);
                if (s.Skins != null)
                    for (int slot = 0; slot < Math.Min(s.Skins.Length, SkinSlots); slot++) S(s.Skins[slot]);
            }
            w.VarU((uint)table.Count);
            foreach (var t in table) w.Str(t);
            w.VarU((uint)overrides);
            if (overrides == 0) return;
            for (int k = 0; k < states.Count; k++)
            {
                var s = states[k];
                if (!s.Unlit && s.Skin == null && s.Skins == null) continue;
                w.VarU((uint)k);
                w.Bool(s.Unlit);
                w.U16(S(s.Skin));
                int count = s.Skins == null ? 0 : Math.Min(s.Skins.Length, SkinSlots);
                w.U8((byte)count);
                for (int slot = 0; slot < count; slot++) w.U16(S(s.Skins[slot]));
            }
        }

        public static int Decode(byte[] data, List<SimActorState> into)
        {
            var r = new ByteReader(data);
            if (r.U16() != Magic) throw new FormatException("not an actor-state snapshot");
            byte v = r.U8();
            if (v != Version) throw new FormatException($"actor-state snapshot version {v}, expected {Version}");
            int tick = r.I32();
            int n = r.I32();
            if (n < 0 || n > 1 << 20) throw new FormatException("actor count out of range");
            var recs = new SimActorState[n];
            var strIdx = new ushort[n * 7];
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
            var table = new string[m];
            for (int i = 0; i < m; i++) table[i] = r.Str();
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
