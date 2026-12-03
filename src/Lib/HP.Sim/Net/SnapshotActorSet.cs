using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// M4.7 online prediction (not the original; docs/milestones/M4.7.md §3): the full state of a few actors — a client's
    /// predicted set (its Harrys, their camera, camera target, wand, shadow) — with actor references written as
    /// <see cref="Actor.ActorId"/>, so a host's state can be applied to a client's mirror world whose actor list differs.
    /// Same per-class codecs and state-frame encoding as full snapshots (§7 of sim-core.md); floats are raw bits, so two
    /// equal states give equal bytes (the client compares its prediction with the host's bytes).
    /// </summary>
    public static partial class Snapshot
    {
        public const uint ActorSetMagic = 0x41535048; // "HPSA"
        public const int ActorSetVersion = 1;

        /// <summary>Encodes the actors of <paramref name="set"/> (in ActorId order) and the world clock.</summary>
        public static byte[] SaveActorSet(World w, IReadOnlyList<Actor> set)
        {
            // Id order: the same on the host and on a client's mirror even where their actor lists differ.
            // PERF round 4: the sort list and the writer are reused per thread (one result array per call; same bytes).
            var actors = _setSort ??= new List<Actor>();
            actors.Clear();
            actors.AddRange(set);
            actors.Sort(ByActorId);
            var wr = _setWriter ??= new SnapWriter(4096 * Math.Max(1, actors.Count));
            wr.Reset();
            wr.RefsById = true;
            wr.I64(w.TimeFixed);
            wr.I64(w.FrameCount);
            wr.Bool(w.Ticked);
            int n = 0;
            foreach (var a in actors) if (a != null && !a.bDeleteMe) n++;
            wr.I32(n);
            foreach (var a in actors)
            {
                if (a == null || a.bDeleteMe) continue;
                wr.I32(a.ActorId);
                wr.Str(TypeName(a.GetType()));
            }
            foreach (var a in actors)
            {
                if (a == null || a.bDeleteMe) continue;
                Codec.For(a.GetType()).Write(a, wr);
                SaveFrame(wr, a);
            }
            // Magic, version, string table (count, then per string its UTF-8 length and bytes), body — as BinaryWriter wrote it.
            int size = 12 + wr.Length;
            for (int i = 0; i < wr.Strings.Count; i++) size += 4 + Encoding.UTF8.GetByteCount(wr.Strings[i]);
            var outp = new byte[size];
            int p = 0;
            PutI32(outp, ref p, unchecked((int)ActorSetMagic));
            PutI32(outp, ref p, ActorSetVersion);
            PutI32(outp, ref p, wr.Strings.Count);
            for (int i = 0; i < wr.Strings.Count; i++)
            {
                var str = wr.Strings[i];
                int len = Encoding.UTF8.GetBytes(str, 0, str.Length, outp, p + 4);
                PutI32(outp, ref p, len);
                p += len;
            }
            Buffer.BlockCopy(wr.Buffer, 0, outp, p, wr.Length);
            actors.Clear();
            return outp;
        }

        [ThreadStatic] static List<Actor> _setSort;
        [ThreadStatic] static SnapWriter _setWriter;
        static readonly Comparison<Actor> ByActorId = (x, y) => (x?.ActorId ?? 0).CompareTo(y?.ActorId ?? 0);

        static void PutI32(byte[] b, ref int p, int v)
        {
            b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); b[p + 2] = (byte)(v >> 16); b[p + 3] = (byte)(v >> 24);
            p += 4;
        }

        /// <summary>The world clock stored in an actor-set state (host tick count, fixed-point time, tick parity).</summary>
        public struct ActorSetClock { public long TimeFixed, FrameCount; public bool Ticked; }

        /// <summary>
        /// Applies an actor-set state to <paramref name="w"/>: every listed actor is found by id (or created and appended
        /// when the world does not have it, e.g. a camera target the host spawned later) and overwritten field by field;
        /// references resolve by id (ids the world does not know become None). Touch slots are made reciprocal again
        /// with the other actors. <paramref name="restored"/> receives the actors in the state's order.
        /// With <paramref name="restoreClock"/> the world clock (TimeFixed, FrameCount, parity, Level.TimeSeconds) is set
        /// to the state's.
        /// </summary>
        public static ActorSetClock RestoreActorSet(World w, byte[] data, bool restoreClock, List<Actor> restored)
        {
            var rd = new SnapReader(data);
            if (rd.U32() != ActorSetMagic) throw new InvalidDataException("not an HP.Sim actor-set state");
            int ver = rd.I32();
            if (ver != ActorSetVersion) throw new InvalidDataException($"actor-set version {ver}, expected {ActorSetVersion}");
            int ns = rd.I32();
            var strings = new string[ns];
            for (int i = 0; i < ns; i++)
            {
                int len = rd.I32();
                strings[i] = Encoding.UTF8.GetString(data, rd.Pos, len);
                rd.Pos += len;
            }
            rd.Strings = strings;
            var clock = new ActorSetClock { TimeFixed = rd.I64(), FrameCount = rd.I64(), Ticked = rd.Bool() };
            int n = rd.I32();
            var byId = new Dictionary<int, Actor>(w.Actors.Count + n);
            foreach (var a in w.Actors) if (a != null && !a.bDeleteMe) byId[a.ActorId] = a;
            restored.Clear();
            for (int i = 0; i < n; i++)
            {
                int id = rd.I32();
                var t = ResolveType(rd.Str());
                if (!byId.TryGetValue(id, out var a) || a.GetType() != t)
                {
                    if (a != null) a.bDeleteMe = true; // a different class under the same id: replaced (compacted below)
                    a = (Actor)Activator.CreateInstance(t, true);
                    a.XLevel = w;
                    a.ActorId = id;
                    w.Actors.Add(a);
                    byId[id] = a;
                }
                restored.Add(a);
            }
            rd.ById = byId;
            foreach (var a in restored)
            {
                Codec.For(a.GetType()).Read(a, rd);
                LoadFrame(rd, a);
                a.XLevel = w;
            }
            w.CompactDeleted();
            w.InvalidateColliders();
            // Touch slots are two-sided (AActor::BeginTouch/EndTouch); the other side of a restored slot is not in the state.
            var set = new HashSet<Actor>(restored);
            foreach (var o in w.Actors)
            {
                if (o == null || set.Contains(o)) continue;
                for (int k = 0; k < 4; k++)
                {
                    var t = o.Touching[k];
                    if (t != null && set.Contains(t) && Array.IndexOf(t.Touching, o) < 0) o.Touching[k] = null;
                }
            }
            foreach (var a in restored)
            {
                for (int k = 0; k < 4; k++)
                {
                    var o = a.Touching[k];
                    if (o == null || set.Contains(o) || Array.IndexOf(o.Touching, a) >= 0) continue;
                    int free = Array.IndexOf(o.Touching, null);
                    if (free >= 0) o.Touching[free] = a;
                }
            }
            if (restoreClock)
            {
                w.TimeFixed = clock.TimeFixed;
                w.FrameCount = clock.FrameCount;
                w.Ticked = clock.Ticked;
                if (w.Level != null) w.Level.TimeSeconds = (float)(clock.TimeFixed * (1.0 / 4294967296.0));
            }
            return clock;
        }

        /// <summary>True when two encoded states are byte-identical.</summary>
        public static bool SameState(byte[] a, byte[] b) => a != null && b != null && a.AsSpan().SequenceEqual(b);
    }
}
