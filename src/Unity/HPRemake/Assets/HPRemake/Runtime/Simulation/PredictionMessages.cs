using System;
using System.IO;
using System.IO.Compression;

namespace HPRemake.Simulation
{
    /// <summary>
    /// M4.7 online prediction messages (docs/milestones/M4.7.md §8). Not the original (HP1 has no network play).
    /// </summary>
    public static class PredictionProtocol
    {
        /// <summary>Host → one predicting client, with every snapshot: the client's predicted set at a host tick + input
        /// margins (delta-coded against the set the client acknowledged; unreliable-sequenced when small).</summary>
        public const string SetMessage = "hp.pset";
        /// <summary>Host → one client, reliable: a full HP.Sim snapshot (deflated) to seed the client's mirror world
        /// (level start, late join, reconnect, on request).</summary>
        public const string SeedMessage = "hp.seed";
        /// <summary>Client → host, reliable: "my mirror needs a seed" (prediction on, level built, missing blockers).</summary>
        public const string SeedRequestMessage = "hp.seedreq";
    }

    /// <summary>The predicted set of one client at host network tick <see cref="Tick"/> (HP.Sim Snapshot.SaveActorSet bytes).</summary>
    public struct PredictionSetMessage
    {
        public byte Epoch;
        public int Tick;
        /// <summary>Per slot of the client: newest input tick the host holds and its margin at the last consume.</summary>
        public int[] Slots, NewestInput, Margin;
        /// <summary>The set state (raw; the wire carries it XOR-delta'd against <c>baseline</c>).</summary>
        public byte[] State;
        /// <summary>World-level co-op state the predicted ticks read (World.GetInput gives players 2/3 no input in a cut
        /// scene or solo section): bit 0 LevelInfo.bCoopCutScene; <see cref="Solo"/> = LevelInfo.SoloSection ("" none).</summary>
        public byte LevelFlags;
        public string Solo;

        /// <summary>[u8 epoch][i32 tick][i32 baseline tick or −1][u8 n]{u8 slot, i32 newest, i16 margin}×n [SnapshotDelta].</summary>
        public void Write(ByteWriter w, int baselineTick = -1, byte[] baseline = null)
        {
            w.U8(Epoch);
            w.I32(Tick);
            w.I32(baseline != null ? baselineTick : -1);
            int n = Slots?.Length ?? 0;
            w.U8((byte)n);
            for (int i = 0; i < n; i++) { w.U8((byte)Slots[i]); w.I32(NewestInput[i]); w.I16((short)Math.Max(short.MinValue, Math.Min(short.MaxValue, Margin[i]))); }
            w.U8(LevelFlags);
            w.Str(Solo ?? "");
            // The XOR/RLE delta, deflated (a full set is ~11 KB raw, ~2–3 KB deflated; a delta a few hundred bytes), so
            // the message fits one unreliable payload and a lost one costs nothing (the next snapshot brings the next).
            var d = SnapshotDelta.Encode(baseline, State ?? Array.Empty<byte>());
            var z = PredictionSeedMessage.Deflate(d);
            w.VarU((uint)d.Length);
            w.VarU((uint)z.Length);
            w.Bytes(z, 0, z.Length);
        }

        /// <summary>Decodes against the client's set history; false when the baseline it names is no longer held.</summary>
        public static bool TryRead(ByteReader r, SnapshotHistory history, out PredictionSetMessage m)
        {
            m = new PredictionSetMessage { Epoch = r.U8(), Tick = r.I32() };
            int baseTick = r.I32();
            int n = r.U8();
            m.Slots = new int[n]; m.NewestInput = new int[n]; m.Margin = new int[n];
            for (int i = 0; i < n; i++) { m.Slots[i] = r.U8(); m.NewestInput[i] = r.I32(); m.Margin[i] = r.I16(); }
            m.LevelFlags = r.U8();
            m.Solo = r.Str() ?? "";
            byte[] baseline = null;
            if (baseTick >= 0 && (history == null || !history.TryGet(baseTick, out baseline))) return false;
            int raw = (int)r.VarU(), zl = (int)r.VarU();
            if (raw < 0 || raw > 16 << 20 || zl < 0 || zl > r.Remaining) throw new FormatException("predicted set length out of range");
            m.State = SnapshotDelta.Decode(baseline, PredictionSeedMessage.Inflate(r.Bytes(zl), raw));
            return true;
        }
    }

    /// <summary>Host → client: the full simulation snapshot that seeds the client's mirror world.</summary>
    public struct PredictionSeedMessage
    {
        public byte Epoch;
        /// <summary>Network tick of simulation tick 0 of this epoch (network tick = base + World.FrameCount).</summary>
        public int NetTickBase;
        /// <summary>Host game options that are not in snapshots (bit 0: LessonOneAttempt).</summary>
        public byte Options;
        /// <summary>HPSimulation.Snapshot() bytes (deflated on the wire).</summary>
        public byte[] Snapshot;

        public void Write(ByteWriter w)
        {
            w.U8(Epoch);
            w.I32(NetTickBase);
            w.U8(Options);
            var z = Deflate(Snapshot ?? Array.Empty<byte>());
            w.VarU((uint)(Snapshot?.Length ?? 0));
            w.VarU((uint)z.Length);
            w.Bytes(z, 0, z.Length);
        }

        public static PredictionSeedMessage Read(ByteReader r)
        {
            var m = new PredictionSeedMessage { Epoch = r.U8(), NetTickBase = r.I32(), Options = r.U8() };
            int raw = (int)r.VarU();
            int zl = (int)r.VarU();
            if (raw < 0 || raw > 256 << 20 || zl < 0 || zl > r.Remaining) throw new FormatException("seed length out of range");
            m.Snapshot = Inflate(r.Bytes(zl), raw);
            return m;
        }

        public static byte[] Deflate(byte[] data)
        {
            using var ms = new MemoryStream(data.Length / 3 + 64);
            using (var d = new DeflateStream(ms, CompressionLevel.Fastest, true)) d.Write(data, 0, data.Length);
            return ms.ToArray();
        }

        public static byte[] Inflate(byte[] z, int rawLength)
        {
            var o = new byte[rawLength];
            using var d = new DeflateStream(new MemoryStream(z), CompressionMode.Decompress);
            int got = 0;
            while (got < rawLength)
            {
                int n = d.Read(o, got, rawLength - got);
                if (n <= 0) throw new FormatException("seed truncated");
                got += n;
            }
            return o;
        }
    }
}
