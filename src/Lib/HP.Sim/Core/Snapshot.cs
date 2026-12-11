using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>Optional runtime objects owned by an actor, outside its fixed field layout.</summary>
    public interface ISnapshotActorExtension
    {
        bool HasSnapshotExtension { get; }
        void WriteSnapshotExtension(Snapshot.SnapWriter writer);
        void ReadSnapshotExtension(Snapshot.SnapReader reader);
    }

    /// <summary>
    /// Full world snapshots: binary, versioned, every instance field of every actor (class chain in declaration order;
    /// [NonSnapshot] fields excluded) plus the state frame and the world globals. Floats are stored as raw bits, so
    /// Save → Restore → Save is byte-identical and stepping a restored world equals stepping the original. Content
    /// (BSP, brush models, animation/sound data) is not stored; a snapshot is applied to a world that has the same level
    /// loaded (checked by <see cref="World.LevelId"/>). Supported field types: docs/specs/sim-core.md §7.
    /// <para>Format 2 (M3, fast path): a string table (names, object paths, class names — each stored once) followed
    /// by the body; per actor class a codec compiled once with System.Linq.Expressions writes/reads the fields
    /// directly. Where code generation is not available (IL2CPP) the same encoding runs through reflection
    /// (<see cref="UseCompiledCodecs"/>); both produce identical bytes.</para>
    /// </summary>
    public static partial class Snapshot
    {
        public const uint Magic = 0x4E535048; // "HPSN"
        public const int Version = 2;
        const uint MaterialSwitchMagic = 0x5354414D; // "MATS"
        const uint ActorExtensionMagic = 0x58544341; // "ACTX"

        /// <summary>Use compiled per-class codecs (default); false forces the reflection codec (tests compare both).</summary>
        public static bool UseCompiledCodecs = true;

        // ------------------------------------------------------------------------------------------------
        public static byte[] Save(World w)
        {
            var wr = new SnapWriter();
            var actors = new List<Actor>(w.Actors.Count);
            foreach (var a in w.Actors) if (a != null && !a.bDeleteMe) actors.Add(a);
            for (int i = 0; i < actors.Count; i++) wr.ActorIndex[actors[i]] = i;

            wr.Str(w.LevelId);
            wr.U32(w.Random.State);
            wr.Bool(w.Ticked);
            wr.Bool(w.bSpecialPause);
            wr.I64(w.TimeFixed);
            wr.I64(w.FrameCount);
            wr.I32(w.iFirstDynamicActor);
            wr.I32(w.iFirstNetRelevantActor);
            wr.I32(w.SpawnCounter);
            wr.I32(w.NextActorId);
            wr.I32(w.ClassUnique.Count);
            foreach (var kv in w.ClassUnique) { wr.Str(kv.Key); wr.I32(kv.Value); }
            wr.I32(actors.Count);
            foreach (var a in actors) wr.Str(TypeName(a.GetType()));
            foreach (var a in actors)
            {
                Codec.For(a.GetType()).Write(a, wr);
                SaveFrame(wr, a);
            }
            // Optional extension keeps the actor schemas and older HP3 saves readable.
            if (w.Ue2MaterialStates.Count > 0)
            {
                wr.U32(MaterialSwitchMagic);
                wr.I32(w.Ue2MaterialStates.Count);
                foreach (var material in w.Ue2MaterialStates) { wr.Str(material.Key); wr.I32(material.Value); }
            }
            if (w.IsUE2)
            {
                var extended = actors.Where(a => a is ISnapshotActorExtension { HasSnapshotExtension: true }).ToArray();
                if (extended.Length > 0)
                {
                    wr.U32(ActorExtensionMagic);
                    wr.I32(extended.Length);
                    foreach (var actor in extended)
                    {
                        wr.ActorRef(actor);
                        ((ISnapshotActorExtension)actor).WriteSnapshotExtension(wr);
                    }
                }
            }

            // Output: magic, version, string table, body.
            var ms = new MemoryStream(wr.Length + wr.StringBytesEstimate + 64);
            var bw = new BinaryWriter(ms, Encoding.UTF8);
            bw.Write(Magic);
            bw.Write(Version);
            bw.Write(wr.Strings.Count);
            foreach (var s in wr.Strings)
            {
                var b = Encoding.UTF8.GetBytes(s);
                bw.Write(b.Length);
                bw.Write(b);
            }
            bw.Write(wr.Buffer, 0, wr.Length);
            bw.Flush();
            return ms.ToArray();
        }

        public static void Restore(World w, byte[] data)
        {
            var rd = new SnapReader(data);
            if (rd.U32() != Magic) throw new InvalidDataException("not an HP.Sim snapshot");
            int ver = rd.I32();
            if (ver != Version) throw new InvalidDataException($"snapshot version {ver}, expected {Version}");
            int ns = rd.I32();
            var strings = new string[ns];
            for (int i = 0; i < ns; i++)
            {
                int n = rd.I32();
                strings[i] = Encoding.UTF8.GetString(data, rd.Pos, n);
                rd.Pos += n;
            }
            rd.Strings = strings;

            string levelId = rd.Str();
            if (levelId != w.LevelId) throw new InvalidDataException($"snapshot of level '{levelId}', world has '{w.LevelId}'");
            w.Random.State = rd.U32();
            w.Ticked = rd.Bool();
            w.bSpecialPause = rd.Bool();
            w.TimeFixed = rd.I64();
            w.FrameCount = rd.I64();
            w.iFirstDynamicActor = rd.I32();
            w.iFirstNetRelevantActor = rd.I32();
            w.SpawnCounter = rd.I32();
            w.NextActorId = rd.I32();
            w.ClassUnique.Clear();
            int nu = rd.I32();
            for (int i = 0; i < nu; i++) { var k = rd.Str(); w.ClassUnique[k] = rd.I32(); }
            int count = rd.I32();
            var actors = new List<Actor>(count);
            for (int i = 0; i < count; i++)
            {
                var t = ResolveType(rd.Str());
                var a = (Actor)Activator.CreateInstance(t, true);
                a.XLevel = w;
                actors.Add(a);
            }
            rd.Actors = actors;
            foreach (var a in actors)
            {
                Codec.For(a.GetType()).Read(a, rd);
                LoadFrame(rd, a);
            }
            if (w.IsUE2)
            {
                w.Ue2MaterialStates.Clear();
                while (rd.Pos < data.Length)
                {
                    if (data.Length - rd.Pos < 8) throw new InvalidDataException("incomplete HP3 snapshot extension");
                    uint kind = rd.U32();
                    int entries = rd.I32();
                    if (entries <= 0) throw new InvalidDataException("invalid HP3 snapshot extension count");
                    if (kind == MaterialSwitchMagic && (long)entries * 8 <= data.Length - rd.Pos)
                    {
                        for (int i = 0; i < entries; i++) w.Ue2MaterialStates.Add(rd.Str(), rd.I32());
                    }
                    else if (kind == ActorExtensionMagic && entries <= actors.Count)
                    {
                        for (int i = 0; i < entries; i++)
                        {
                            if (rd.ActorRef() is not ISnapshotActorExtension extension)
                                throw new InvalidDataException("invalid HP3 snapshot extension actor");
                            extension.ReadSnapshotExtension(rd);
                        }
                    }
                    else throw new InvalidDataException("invalid HP3 snapshot extension");
                }
                w.MaterialSwitchRevision++;
            }
            if (w.IsUE2 && actors.Any(a => a is Mover { MoveTimes: { Length: 8 } }))
            {
                // Older UE2 snapshots had eight empty times because the map loader skipped the property.
                var placedMovers = new Dictionary<Name, Mover>();
                foreach (var a in w.Actors)
                    if (a is Mover { MoveTimes: { Length: 24 } } mover && !mover.ObjectName.IsNone)
                        placedMovers[mover.ObjectName] = mover;
                foreach (var a in actors)
                    if (a is Mover { MoveTimes: { Length: 8 } } mover && placedMovers.TryGetValue(mover.ObjectName, out var placed))
                        mover.MoveTimes = (float[])placed.MoveTimes.Clone();
            }
            w.Actors.Clear();
            w.Actors.AddRange(actors);
            w.InvalidateColliders();
            w.SetLevel(actors.Count > 0 ? actors[0] as LevelInfo : null);
            // Content that points at actors (BSP zone table) is re-linked by object name.
            if (w.Model != null)
            {
                var byName = new Dictionary<Name, Actor>();
                foreach (var a in actors) if (!a.ObjectName.IsNone && !byName.ContainsKey(a.ObjectName)) byName[a.ObjectName] = a;
                for (int i = 0; i < w.Model.ZoneActors.Length; i++)
                {
                    var z = w.Model.ZoneActors[i];
                    w.Model.ZoneActors[i] = z != null && byName.TryGetValue(z.ObjectName, out var nz) ? nz as ZoneInfo : null;
                }
            }
            if (w.IsUE2) w.RelinkUe2Content(actors);   // H3.1b: terrain actors
            // H3.8/H3.11: the animation notifies script adds (AActor::SetAnimNotifys / AddNotify: footsteps) live in the
            // animation data, not in the actors; the saved world's log replays them.
            // H3.11: the logged AddNotify calls of the saved world (LevelInfo.Ue2NotifyLog), exactly.
            if (w.IsUE2) w.Ue2ReplayNotifyLog();
        }

        /// <summary>Byte-exact comparison helper: true when two worlds serialise identically.</summary>
        public static bool Equal(World a, World b) => Save(a).AsSpan().SequenceEqual(Save(b));

        // ------------------------------------------------------------------------------------------------
        // State frame

        static void SaveFrame(SnapWriter w, Actor a)
        {
            w.Str(a.StateNode.Name.IsNone ? null : a.StateNode.Name.Text);
            int depth = -1;
            if (a.CodeNode != null)
            {
                depth = 0;
                for (var n = a.StateNode; n != null && n != a.CodeNode; n = n.Super) depth++;
            }
            w.I32(depth);
            w.I32(a.CodePC);
            w.I32(a.LatentAction);
            w.I32(a.DisabledProbes.Count);
            foreach (var p in a.DisabledProbes) w.Str(p.Text);
        }

        static void LoadFrame(SnapReader r, Actor a)
        {
            var name = (Name)r.Str();
            a.StateNode = a.States.Find(name) ?? throw new InvalidDataException($"{a.GetType().Name} has no state {name}");
            int depth = r.I32();
            a.CodeNode = null;
            if (depth >= 0)
            {
                var n = a.StateNode;
                for (int i = 0; i < depth && n != null; i++) n = n.Super;
                a.CodeNode = n;
            }
            a.CodePC = r.I32();
            a.LatentAction = r.I32();
            int c = r.I32();
            a.DisabledProbes.Clear();
            for (int i = 0; i < c; i++) a.DisabledProbes.Add(r.Str());
        }

        // ------------------------------------------------------------------------------------------------
        // Writer / reader

        /// <summary>Growable little-endian buffer with a string table and the actor index of the snapshot.</summary>
        public sealed class SnapWriter
        {
            public byte[] Buffer;
            public SnapWriter() : this(1 << 20) { }
            /// <summary>M4.7 (net): small writers for actor-set states.</summary>
            public SnapWriter(int capacity) { Buffer = new byte[Math.Max(64, capacity)]; }
            public int Length;
            public readonly List<string> Strings = new List<string>();
            readonly Dictionary<string, int> _strIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            internal readonly Dictionary<Actor, int> ActorIndex = new Dictionary<Actor, int>(ReferenceEqualityComparer.Instance);
            public int StringBytesEstimate;

            /// <summary>PERF round 4: empties the writer for reuse (keeps its buffer).</summary>
            public void Reset()
            {
                Length = 0;
                Strings.Clear();
                _strIndex.Clear();
                ActorIndex.Clear();
                StringBytesEstimate = 0;
                RefsById = false;
            }

            void Ensure(int n)
            {
                if (Length + n <= Buffer.Length) return;
                var nb = new byte[Math.Max(Buffer.Length * 2, Length + n)];
                System.Buffer.BlockCopy(Buffer, 0, nb, 0, Length);
                Buffer = nb;
            }

            public void U8(byte v) { Ensure(1); Buffer[Length++] = v; }
            public void Bool(bool v) { Ensure(1); Buffer[Length++] = v ? (byte)1 : (byte)0; }
            public void I32(int v)
            {
                Ensure(4);
                var b = Buffer; int p = Length;
                b[p] = (byte)v; b[p + 1] = (byte)(v >> 8); b[p + 2] = (byte)(v >> 16); b[p + 3] = (byte)(v >> 24);
                Length = p + 4;
            }
            public void U32(uint v) => I32(unchecked((int)v));
            public void I64(long v) { I32(unchecked((int)v)); I32(unchecked((int)(v >> 32))); }
            public void I16(short v) { Ensure(2); Buffer[Length++] = (byte)v; Buffer[Length++] = (byte)(v >> 8); }
            public void F32(float v) => I32(BitConverter.SingleToInt32Bits(v));
            public void F64(double v) => I64(BitConverter.DoubleToInt64Bits(v));
            public void Str(string s)
            {
                if (s == null) { I32(-1); return; }
                if (!_strIndex.TryGetValue(s, out int i))
                {
                    i = Strings.Count;
                    Strings.Add(s);
                    _strIndex[s] = i;
                    StringBytesEstimate += 4 + s.Length * 2;
                }
                I32(i);
            }
            public void NameV(Name n) => Str(n.IsNone ? null : n.Text);
            public void ObjRefV(ObjRef o) => Str(o.Path);
            public void Vec(Vector v) { F32(v.X); F32(v.Y); F32(v.Z); }
            public void Rot(Rotator r) { I32(r.Pitch); I32(r.Yaw); I32(r.Roll); }
            /// <summary>M4.7 (net): references are written as <see cref="Actor.ActorId"/> (actor-set states, Net/SnapshotActorSet.cs).</summary>
            internal bool RefsById;
            public void ActorRef(Actor a)
            {
                if (RefsById) { I32(a != null && !a.bDeleteMe ? a.ActorId : -1); return; }
                I32(a != null && ActorIndex.TryGetValue(a, out int i) ? i : -1);
            }
            public void TypeRef(Type t) => Str(t == null ? null : TypeName(t));
            /// <summary>Any supported value (arrays, lists, structs, the rest) — the generic path.</summary>
            public void Value(Type t, object v) => WriteValue(this, t, v);
        }

        public sealed class SnapReader
        {
            readonly byte[] _d;
            public int Pos;
            public string[] Strings;
            internal List<Actor> Actors;

            public SnapReader(byte[] d) { _d = d; }
            public int Remaining => _d.Length - Pos;

            public byte U8() => _d[Pos++];
            public bool Bool() => _d[Pos++] != 0;
            public int I32()
            {
                int p = Pos; Pos = p + 4;
                return _d[p] | (_d[p + 1] << 8) | (_d[p + 2] << 16) | (_d[p + 3] << 24);
            }
            public uint U32() => unchecked((uint)I32());
            public long I64() { uint lo = (uint)I32(); long hi = I32(); return (hi << 32) | lo; }
            public short I16() { int p = Pos; Pos = p + 2; return (short)(_d[p] | (_d[p + 1] << 8)); }
            public float F32() => BitConverter.Int32BitsToSingle(I32());
            public double F64() => BitConverter.Int64BitsToDouble(I64());
            public string Str() { int i = I32(); return i < 0 ? null : Strings[i]; }
            public Name NameV() => (Name)Str();
            public ObjRef ObjRefV() => new ObjRef(Str());
            public Vector Vec() => new Vector(F32(), F32(), F32());
            public Rotator Rot() => new Rotator(I32(), I32(), I32());
            /// <summary>M4.7 (net): when set, references are actor ids resolved through this table (unknown ids → null).</summary>
            internal Dictionary<int, Actor> ById;
            public Actor ActorRef()
            {
                int i = I32();
                if (i < 0) return null;
                if (ById != null) return ById.TryGetValue(i, out var a) ? a : null;
                return Actors[i];
            }
            public Type TypeRef() { var s = Str(); return s == null ? null : ResolveType(s); }
            public object Value(Type t) => ReadValue(this, t);
        }

        // ------------------------------------------------------------------------------------------------
        // Generic values (reflection path; also used by compiled codecs for arrays, lists and structs)

        static void WriteValue(SnapWriter w, Type t, object v)
        {
            if (t == typeof(float)) { w.F32((float)v); return; }
            if (t == typeof(int)) { w.I32((int)v); return; }
            if (t == typeof(bool)) { w.Bool((bool)v); return; }
            if (t == typeof(byte)) { w.U8((byte)v); return; }
            if (t == typeof(Name)) { w.NameV((Name)v); return; }
            if (t == typeof(Vector)) { w.Vec((Vector)v); return; }
            if (t == typeof(Rotator)) { w.Rot((Rotator)v); return; }
            if (t == typeof(ObjRef)) { w.ObjRefV((ObjRef)v); return; }
            if (t == typeof(string)) { w.Str((string)v); return; }
            if (t.IsEnum) { WriteValue(w, Enum.GetUnderlyingType(t), Convert.ChangeType(v, Enum.GetUnderlyingType(t))); return; }
            if (t == typeof(double)) { w.F64((double)v); return; }
            if (t == typeof(long)) { w.I64((long)v); return; }
            if (t == typeof(uint)) { w.U32((uint)v); return; }
            if (t == typeof(ulong)) { w.I64(unchecked((long)(ulong)v)); return; }
            if (t == typeof(short)) { w.I16((short)v); return; }
            if (t == typeof(ushort)) { w.I16(unchecked((short)(ushort)v)); return; }
            if (t == typeof(sbyte)) { w.U8(unchecked((byte)(sbyte)v)); return; }
            if (typeof(Actor).IsAssignableFrom(t)) { w.ActorRef((Actor)v); return; }
            if (t == typeof(Type)) { w.TypeRef((Type)v); return; }
            if (t.IsArray)
            {
                var arr = (Array)v;
                if (arr == null) { w.I32(-1); return; }
                w.I32(arr.Length);
                switch (arr)
                {
                    case float[] fa: foreach (var x in fa) w.F32(x); return;
                    case int[] ia: foreach (var x in ia) w.I32(x); return;
                    case byte[] ba: foreach (var x in ba) w.U8(x); return;
                    case bool[] bo: foreach (var x in bo) w.Bool(x); return;
                    case Name[] na: foreach (var x in na) w.NameV(x); return;
                    case ObjRef[] oa: foreach (var x in oa) w.ObjRefV(x); return;
                    case Vector[] va: foreach (var x in va) w.Vec(x); return;
                    case Rotator[] ra: foreach (var x in ra) w.Rot(x); return;
                    case string[] sa: foreach (var x in sa) w.Str(x); return;
                    case Actor[] aa when typeof(Actor).IsAssignableFrom(t.GetElementType()): foreach (var x in aa) w.ActorRef(x); return;
                }
                var et = t.GetElementType();
                foreach (var e in arr) WriteValue(w, et, e);
                return;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = (IList)v;
                if (list == null) { w.I32(-1); return; }
                w.I32(list.Count);
                var et = t.GetGenericArguments()[0];
                foreach (var e in list) WriteValue(w, et, e);
                return;
            }
            if (t.IsValueType)
            {
                foreach (var f in Layout.StructFields(t)) WriteValue(w, f.FieldType, f.GetValue(v));
                return;
            }
            throw new NotSupportedException($"snapshot: unsupported field type {t}");
        }

        static object ReadValue(SnapReader r, Type t)
        {
            if (t == typeof(float)) return r.F32();
            if (t == typeof(int)) return r.I32();
            if (t == typeof(bool)) return r.Bool();
            if (t == typeof(byte)) return r.U8();
            if (t == typeof(Name)) return r.NameV();
            if (t == typeof(Vector)) return r.Vec();
            if (t == typeof(Rotator)) return r.Rot();
            if (t == typeof(ObjRef)) return r.ObjRefV();
            if (t == typeof(string)) return r.Str();
            if (t.IsEnum) return Enum.ToObject(t, ReadValue(r, Enum.GetUnderlyingType(t)));
            if (t == typeof(double)) return r.F64();
            if (t == typeof(long)) return r.I64();
            if (t == typeof(uint)) return r.U32();
            if (t == typeof(ulong)) return unchecked((ulong)r.I64());
            if (t == typeof(short)) return r.I16();
            if (t == typeof(ushort)) return unchecked((ushort)r.I16());
            if (t == typeof(sbyte)) return unchecked((sbyte)r.U8());
            if (typeof(Actor).IsAssignableFrom(t)) return r.ActorRef();
            if (t == typeof(Type)) return r.TypeRef();
            if (t.IsArray)
            {
                int n = r.I32();
                if (n < 0) return null;
                var et = t.GetElementType();
                if (et == typeof(float)) { var a = new float[n]; for (int i = 0; i < n; i++) a[i] = r.F32(); return a; }
                if (et == typeof(int)) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = r.I32(); return a; }
                if (et == typeof(byte)) { var a = new byte[n]; for (int i = 0; i < n; i++) a[i] = r.U8(); return a; }
                if (et == typeof(bool)) { var a = new bool[n]; for (int i = 0; i < n; i++) a[i] = r.Bool(); return a; }
                if (et == typeof(Name)) { var a = new Name[n]; for (int i = 0; i < n; i++) a[i] = r.NameV(); return a; }
                if (et == typeof(ObjRef)) { var a = new ObjRef[n]; for (int i = 0; i < n; i++) a[i] = r.ObjRefV(); return a; }
                if (et == typeof(Vector)) { var a = new Vector[n]; for (int i = 0; i < n; i++) a[i] = r.Vec(); return a; }
                if (et == typeof(Rotator)) { var a = new Rotator[n]; for (int i = 0; i < n; i++) a[i] = r.Rot(); return a; }
                if (et == typeof(string)) { var a = new string[n]; for (int i = 0; i < n; i++) a[i] = r.Str(); return a; }
                var arr = Array.CreateInstance(et, n);
                for (int i = 0; i < n; i++) arr.SetValue(ReadValue(r, et), i);
                return arr;
            }
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
            {
                int n = r.I32();
                if (n < 0) return null;
                var list = (IList)Activator.CreateInstance(t);
                var et = t.GetGenericArguments()[0];
                for (int i = 0; i < n; i++) list.Add(ReadValue(r, et));
                return list;
            }
            if (t.IsValueType)
            {
                object boxed = Activator.CreateInstance(t);
                foreach (var f in Layout.StructFields(t)) f.SetValue(boxed, ReadValue(r, f.FieldType));
                return boxed;
            }
            throw new NotSupportedException($"snapshot: unsupported field type {t}");
        }

        // ------------------------------------------------------------------------------------------------
        // Per-class codecs

        sealed class Codec
        {
            public Action<Actor, SnapWriter> Write;
            public Action<Actor, SnapReader> Read;

            static readonly Dictionary<Type, Codec> Compiled = new Dictionary<Type, Codec>();
            static readonly Dictionary<Type, Codec> Reflected = new Dictionary<Type, Codec>();
            static bool _compileFailed;

            public static Codec For(Type t)
            {
                if (UseGeneratedCodecs)
                {
                    var g = GeneratedFor(t);
                    if (g != null) return g;
                }
                bool compiled = UseCompiledCodecs && !_compileFailed;
                var cache = compiled ? Compiled : Reflected;
                lock (cache)
                {
                    if (cache.TryGetValue(t, out var c)) return c;
                    var fields = Layout.For(t).Fields;
                    if (compiled)
                    {
                        try { c = Compile(t, fields); }
                        catch (Exception) { _compileFailed = true; } // no dynamic code (IL2CPP): reflection codec
                    }
                    if (c == null)
                    {
                        lock (Reflected)
                        {
                            if (!Reflected.TryGetValue(t, out c)) Reflected[t] = c = Reflect(fields);
                        }
                        if (cache == Reflected) return c;
                    }
                    cache[t] = c;
                    return c;
                }
            }

            static Codec Reflect(FieldInfo[] fields) => new Codec
            {
                Write = (a, w) => { foreach (var f in fields) WriteValue(w, f.FieldType, f.GetValue(a)); },
                Read = (a, r) => { foreach (var f in fields) f.SetValue(a, ReadValue(r, f.FieldType)); },
            };

            static readonly MethodInfo WValue = typeof(SnapWriter).GetMethod(nameof(SnapWriter.Value));
            static readonly MethodInfo RValue = typeof(SnapReader).GetMethod(nameof(SnapReader.Value));

            /// <summary>Writer/reader method for a directly encoded type, else null (generic path).</summary>
            static (string w, string r) Direct(Type t)
            {
                if (t == typeof(float)) return ("F32", "F32");
                if (t == typeof(int)) return ("I32", "I32");
                if (t == typeof(bool)) return ("Bool", "Bool");
                if (t == typeof(byte)) return ("U8", "U8");
                if (t == typeof(Name)) return ("NameV", "NameV");
                if (t == typeof(ObjRef)) return ("ObjRefV", "ObjRefV");
                if (t == typeof(Vector)) return ("Vec", "Vec");
                if (t == typeof(Rotator)) return ("Rot", "Rot");
                if (t == typeof(string)) return ("Str", "Str");
                if (t == typeof(long)) return ("I64", "I64");
                if (t == typeof(double)) return ("F64", "F64");
                if (t == typeof(uint)) return ("U32", "U32");
                if (t == typeof(Type)) return ("TypeRef", "TypeRef");
                if (typeof(Actor).IsAssignableFrom(t)) return ("ActorRef", "ActorRef");
                return (null, null);
            }

            static Codec Compile(Type t, FieldInfo[] fields)
            {
                var a = Expression.Parameter(typeof(Actor), "a");
                var w = Expression.Parameter(typeof(SnapWriter), "w");
                var r = Expression.Parameter(typeof(SnapReader), "r");
                var self = Expression.Variable(t, "self");
                var writes = new List<Expression> { Expression.Assign(self, Expression.Convert(a, t)) };
                var reads = new List<Expression> { Expression.Assign(self, Expression.Convert(a, t)) };
                foreach (var f in fields)
                {
                    var fe = Expression.Field(self, f);
                    var ft = f.FieldType;
                    var enc = ft.IsEnum ? Enum.GetUnderlyingType(ft) : ft;
                    var (wm, rm) = Direct(enc);
                    if (wm != null && (!ft.IsEnum || enc == typeof(byte) || enc == typeof(int)))
                    {
                        var wmi = typeof(SnapWriter).GetMethod(wm);
                        var rmi = typeof(SnapReader).GetMethod(rm);
                        Expression val = fe;
                        if (ft.IsEnum) val = Expression.Convert(fe, enc);
                        else if (typeof(Actor).IsAssignableFrom(ft)) val = Expression.Convert(fe, typeof(Actor));
                        writes.Add(Expression.Call(w, wmi, val));
                        Expression rv = Expression.Call(r, rmi);
                        if (rv.Type != ft) rv = Expression.Convert(rv, ft);
                        reads.Add(Expression.Assign(fe, rv));
                    }
                    else
                    {
                        writes.Add(Expression.Call(w, WValue, Expression.Constant(ft, typeof(Type)), Expression.Convert(fe, typeof(object))));
                        reads.Add(Expression.Assign(fe, Expression.Convert(Expression.Call(r, RValue, Expression.Constant(ft, typeof(Type))), ft)));
                    }
                }
                var wl = Expression.Lambda<Action<Actor, SnapWriter>>(Expression.Block(new[] { self }, writes), a, w).Compile();
                var rl = Expression.Lambda<Action<Actor, SnapReader>>(Expression.Block(new[] { self }, reads), a, r).Compile();
                return new Codec { Write = wl, Read = rl };
            }
        }

        static readonly Dictionary<Type, string> TypeNames = new Dictionary<Type, string>();

        static string TypeName(Type t)
        {
            lock (TypeNames)
            {
                if (!TypeNames.TryGetValue(t, out var s)) TypeNames[t] = s = t.FullName + ", " + t.Assembly.GetName().Name;
                return s;
            }
        }

        static readonly Dictionary<string, Type> TypeCache = new Dictionary<string, Type>();

        static Type ResolveType(string name)
        {
            lock (TypeCache)
            {
                if (TypeCache.TryGetValue(name, out var t)) return t;
                t = Type.GetType(name);
                if (t == null)
                {
                    int comma = name.IndexOf(',');
                    string full = comma < 0 ? name : name.Substring(0, comma);
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                        if ((t = asm.GetType(full)) != null) break;
                }
                TypeCache[name] = t ?? throw new InvalidDataException($"snapshot: unknown class {name}");
                return t;
            }
        }

        // ------------------------------------------------------------------------------------------------
        /// <summary>Serialised field list per actor class: base classes first, declaration (metadata) order.</summary>
        public sealed class Layout
        {
            public readonly FieldInfo[] Fields;
            Layout(FieldInfo[] f) { Fields = f; }

            static readonly Dictionary<Type, Layout> Cache = new Dictionary<Type, Layout>();
            static readonly Dictionary<Type, FieldInfo[]> StructCache = new Dictionary<Type, FieldInfo[]>();

            public static Layout For(Type t)
            {
                lock (Cache)
                {
                    if (Cache.TryGetValue(t, out var l)) return l;
                    var chain = new List<Type>();
                    for (var c = t; c != null && c != typeof(object); c = c.BaseType) chain.Insert(0, c);
                    var fields = new List<FieldInfo>();
                    foreach (var c in chain) fields.AddRange(DeclaredFields(c));
                    foreach (var f in fields) Validate(f.FieldType, f.DeclaringType.Name + "." + f.Name);
                    l = new Layout(fields.ToArray());
                    Cache[t] = l;
                    return l;
                }
            }

            public static FieldInfo[] StructFields(Type t)
            {
                lock (StructCache)
                {
                    if (StructCache.TryGetValue(t, out var f)) return f;
                    f = DeclaredFields(t).ToArray();
                    StructCache[t] = f;
                    return f;
                }
            }

            static IEnumerable<FieldInfo> DeclaredFields(Type c) =>
                c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                 .Where(f => f.GetCustomAttribute<NonSnapshotAttribute>() == null && !f.IsLiteral && !f.IsInitOnly)
                 .OrderBy(f => f.MetadataToken);

            static void Validate(Type t, string where)
            {
                if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Name) || t == typeof(ObjRef) ||
                    t == typeof(Vector) || t == typeof(Rotator) || t == typeof(Type) || typeof(Actor).IsAssignableFrom(t)) return;
                if (t.IsArray) { Validate(t.GetElementType(), where); return; }
                if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) { Validate(t.GetGenericArguments()[0], where); return; }
                if (t.IsValueType) { foreach (var f in StructFields(t)) Validate(f.FieldType, where + "." + f.Name); return; }
                throw new NotSupportedException($"snapshot: field {where} has unsupported type {t} (mark it [NonSnapshot] or use a supported type)");
            }
        }

        sealed class ReferenceEqualityComparer : IEqualityComparer<Actor>
        {
            public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();
            public bool Equals(Actor x, Actor y) => ReferenceEquals(x, y);
            public int GetHashCode(Actor obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
