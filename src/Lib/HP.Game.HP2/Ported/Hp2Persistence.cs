using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Script;

namespace HP.Game.HP2
{
    /// <summary>
    /// HP2's persistent actors (H2.13, hp2story): harry.LoadLevel's ConsoleCommand("SavePActors") → ULevel::
    /// SavePersistentActors (Engine.dll RVA 0xb9030) writes every bPersistent actor of the level it leaves with
    /// AActor::SerializePersistence → UStruct::SerializeTaggedPersistentProperties (Core.dll RVA 0x29300: the script
    /// properties without CPF_Native, and without CPF_Transient); UGameEngine::LoadMap (RVA 0xa5430) calls
    /// ULevel::LoadPersistentActors on the next entry of that level <b>before</b> ScreenActorsByGameState and BeginPlay,
    /// so the actors come back as they were left (hgame.Characters.PostBeginPlay then resumes their PersistentState).
    /// <para>Not the original (labelled): the original keeps the data in a cache file per level; here it travels with the
    /// player as one travel value (<see cref="TravelKey"/>, a byte array in the HP.Sim value encoding: "map|actor|property"
    /// → value), so it follows the level changes, the "LoadGame" reload (the entry travel) and the HP2 saves (which keep
    /// the entry travel). Actor references are not kept (the script saves the ones it needs by name); a saved Location
    /// is applied with FarMoveActor.</para>
    /// </summary>
    public static class Hp2Persistence
    {
        /// <summary>The travel key of the persistent-actor store (not a script property: Travel.Apply ignores it).</summary>
        public const string TravelKey = "#PersistentActors";

        sealed class Store { public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase); }
        static readonly ConditionalWeakTable<World, Store> _store = new ConditionalWeakTable<World, Store>();
        static ClassRegistry _reg;

        static string MapKey(World w) => (w?.LevelId ?? "").ToLowerInvariant();

        /// <summary>The level's store as entered (the travel's), kept on the world (LoadWithTravel).</summary>
        internal static void Enter(World w, ClassRegistry reg, Dictionary<string, object> travel)
        {
            _reg = reg;
            var s = new Store();
            if (travel != null && travel.TryGetValue(TravelKey, out var v) && v is byte[] b && b.Length > 0)
                s.Values = Snapshot.RestoreValues(b);
            _store.AddOrUpdate(w, s);
            // ULevel::LoadPersistentActors: this level's saved actors get their properties back
            string prefix = MapKey(w) + "|";
            var byActor = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in s.Values)
            {
                if (!kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var parts = kv.Key.Split('|');
                if (parts.Length != 3) continue;
                if (!byActor.TryGetValue(parts[1], out var d)) byActor[parts[1]] = d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                d[parts[2]] = kv.Value;
            }
            if (byActor.Count == 0) return;
            foreach (var a in w.Actors)
            {
                if (a == null || !a.bPersistent || !byActor.TryGetValue(a.ObjectName.ToString(), out var props)) continue;
                Vector? loc = null;
                foreach (var p in props)
                {
                    var f = FieldOf(a.GetType(), p.Key);
                    if (f == null || f.IsInitOnly || typeof(Actor).IsAssignableFrom(f.FieldType)) continue;
                    var val = p.Value is Array arr ? arr.Clone() : p.Value;
                    if (val == null ? f.FieldType.IsValueType : !f.FieldType.IsInstanceOfType(val)) continue;
                    if (f.Name == nameof(Actor.Location) && val is Vector vl) { loc = vl; continue; }
                    f.SetValue(a, val);
                }
                if (loc is Vector l && a.XLevel != null) a.XLevel.FarMoveActor(a, l);
            }
        }

        /// <summary>ConsoleCommand("SavePActors"): this level's persistent actors replace its earlier entry in the store.</summary>
        public static void Save(World w)
        {
            if (w == null || _reg == null) return;
            var s = _store.GetValue(w, _ => new Store());
            string prefix = MapKey(w) + "|";
            var old = new List<string>();
            foreach (var k in s.Values.Keys) if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) old.Add(k);
            foreach (var k in old) s.Values.Remove(k);
            foreach (var a in w.Actors)
            {
                if (a == null || a.bDeleteMe || !a.bPersistent) continue;
                var sc = _reg.FindClass(a.ClassName);
                if (sc == null) continue;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in sc.Chain())
                    foreach (var prop in c.Properties)
                    {
                        if ((prop.Flags & (PropertyFlagBits.Native | PropertyFlagBits.Transient)) != 0 || !seen.Add(prop.Name)) continue;
                        var f = FieldOf(a.GetType(), prop.Name);
                        if (f == null || typeof(Actor).IsAssignableFrom(f.FieldType)) continue;
                        if (f.FieldType.IsArray && typeof(Actor).IsAssignableFrom(f.FieldType.GetElementType())) continue;
                        var v = f.GetValue(a);
                        if (v is Actor || v is Type || !Encodable(f.FieldType)) continue;   // class/object references are not kept
                        if (!f.FieldType.IsPrimitive && f.FieldType != typeof(string) && !f.FieldType.IsEnum)
                        {
                            try { Snapshot.SaveValues(new[] { new KeyValuePair<string, object>("x", v) }); }
                            catch (NotSupportedException) { continue; }
                        }
                        s.Values[prefix + a.ObjectName + "|" + prop.Name] = v is Array arr ? arr.Clone() : v;
                    }
            }
        }

        /// <summary>The store as a travel value (CaptureTravel), or null when nothing was saved.</summary>
        internal static byte[] TravelValue(World w) =>
            w != null && _store.TryGetValue(w, out var s) && s.Values.Count > 0 ? Snapshot.SaveValues(s.Values) : null;

        static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, bool> _encodable = new System.Collections.Concurrent.ConcurrentDictionary<Type, bool>();

        /// <summary>Whether the HP.Sim value encoding takes the field type (tried once per type with its default value).</summary>
        static bool Encodable(Type t) => _encodable.GetOrAdd(t, ft =>
        {
            if (ft == typeof(Type) || typeof(Actor).IsAssignableFrom(ft)) return false;
            if (ft.IsArray && (ft.GetElementType() == typeof(Type) || typeof(Actor).IsAssignableFrom(ft.GetElementType()))) return false;
            try
            {
                object sample = ft.IsArray ? Array.CreateInstance(ft.GetElementType(), 1) : ft.IsValueType ? Activator.CreateInstance(ft) : ft == typeof(string) ? "" : null;
                if (sample == null) return false;
                Snapshot.SaveValues(new[] { new KeyValuePair<string, object>("x", sample) });
                return true;
            }
            catch (Exception) { return false; }
        });

        static FieldInfo FieldOf(Type t, string name)
        {
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
            {
                var f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                if (f != null) return f;
            }
            return null;
        }
    }
}
