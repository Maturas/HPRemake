using System;
using System.Collections.Generic;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Script;

namespace HP.Sim.Levels
{
    public static partial class LevelLoader
    {
        /// <summary>
        /// H3.CHK (UE2): Engine.Actor.AnimNotifys — the AnimNotify objects AActor::SetAnimNotifys adds to the actor's
        /// animation (AnimNotify_Sound, kwGame.AnimNotify_KWSound: the heroes' climbing sounds, the transfigured rabbit's
        /// and bird's sounds, the creatures', Buckbeak's, the Express props' and cut-scene sounds …). A placed actor's own
        /// map value wins; otherwise the class defaults' (objects in the class's package, e.g. HGame.harry.AnimNotify_KWSound0),
        /// read on first use (spawned actors). Each object is built as the loader builds a UE2 subobject (its C# class through
        /// <see cref="ClassResolver.ResolveObject"/>, class defaults, then its own properties) once per world and shared by
        /// every actor that names it, as UObjects are. Objects whose C# class does not implement
        /// <see cref="IAnimNotifyObject"/> are skipped.
        /// </summary>
        sealed class NotifyObjectData : IUe2NotifyObjects
        {
            readonly ClassRegistry _reg;
            readonly ClassResolver _resolver;
            readonly Package _map;
            readonly Dictionary<Name, (string Class, List<int> Refs)> _placed = new Dictionary<Name, (string, List<int>)>();
            readonly Dictionary<Name, List<(string, IAnimNotifyObject)>> _byActor = new Dictionary<Name, List<(string, IAnimNotifyObject)>>();
            readonly Dictionary<string, List<(string, IAnimNotifyObject)>> _byClass = new Dictionary<string, List<(string, IAnimNotifyObject)>>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<string, IAnimNotifyObject> _byKey = new Dictionary<string, IAnimNotifyObject>(StringComparer.OrdinalIgnoreCase);
            readonly Dictionary<Package, Subobjects> _subs = new Dictionary<Package, Subobjects>();
            static readonly Dictionary<int, Actor> NoActors = new Dictionary<int, Actor>();

            NotifyObjectData(ClassRegistry reg, ClassResolver resolver, Package map) { _reg = reg; _resolver = resolver; _map = map; }

            internal static NotifyObjectData Create(ClassRegistry reg, ClassResolver resolver, Package map,
                List<(PlacedActor pa, Actor a, ScriptClass sc)> placed)
            {
                var d = new NotifyObjectData(reg, resolver, map);
                foreach (var p in placed)
                {
                    if (p.pa.Properties == null || p.sc == null || p.a.ObjectName.IsNone) continue;
                    try
                    {
                        foreach (var dp in reg.Decode(map, p.pa.Properties, p.sc).Items)
                        {
                            if (!string.Equals(dp.Name, "AnimNotifys", StringComparison.OrdinalIgnoreCase) || !(dp.Value is ArrayValue av)) continue;
                            var refs = new List<int>();
                            foreach (var item in av.Items) if (item is ObjectValue ov && ov.Ref > 0) refs.Add(ov.Ref);
                            d._placed[p.a.ObjectName] = (p.sc.Name, refs);
                        }
                    }
                    catch (Exception) { /* unreadable properties: class defaults apply */ }
                }
                return d;
            }

            public IReadOnlyList<(string Key, IAnimNotifyObject Obj)> For(Actor actor)
            {
                if (actor == null) return null;
                string cls = !actor.ScriptClass.IsNone ? actor.ScriptClass.Text : actor.GetType().Name;
                lock (LoadLock)
                {
                    if (!actor.ObjectName.IsNone && _placed.TryGetValue(actor.ObjectName, out var own) &&
                        string.Equals(own.Class, cls, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!_byActor.TryGetValue(actor.ObjectName, out var l))
                        {
                            _byActor[actor.ObjectName] = l = new List<(string, IAnimNotifyObject)>();
                            foreach (int r in own.Refs) Add(l, _map, r);
                        }
                        return l;
                    }
                    if (!_byClass.TryGetValue(cls, out var cl))
                    {
                        _byClass[cls] = cl = new List<(string, IAnimNotifyObject)>();
                        var sc = _reg.FindClass(cls);
                        var ep = sc != null ? _reg.GetDefaults(sc)?.FindEffective("AnimNotifys") : null;
                        if (ep?.Value is ArrayValue av && ep.SetBy?.Package != null)
                            foreach (var item in av.Items)
                                if (item is ObjectValue ov && ov.Ref > 0) Add(cl, ep.SetBy.Package, ov.Ref);
                    }
                    return cl;
                }
            }

            public IAnimNotifyObject Find(string key)
            {
                lock (LoadLock)
                {
                    if (key == null) return null;
                    if (_byKey.TryGetValue(key, out var o)) return o;
                    // A restored world that has not built this object yet: by its package and path.
                    int dot = key.IndexOf('.');
                    if (dot <= 0) return null;
                    string pkgName = key.Substring(0, dot), path = key.Substring(dot + 1);
                    Package pkg = string.Equals(pkgName, _map.Name, StringComparison.OrdinalIgnoreCase) ? _map : _reg.Packages.Get(pkgName);
                    if (pkg == null) return null;
                    foreach (var e in pkg.Exports)
                        if (string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase))
                        {
                            Add(null, pkg, e.Ref);
                            return _byKey.TryGetValue(key, out o) ? o : null;
                        }
                    return null;
                }
            }

            void Add(List<(string, IAnimNotifyObject)> into, Package pkg, int objRef)
            {
                if (objRef <= 0 || objRef > pkg.Exports.Count) return;
                string key = pkg.Name + "." + pkg.Exports[objRef - 1].Path;
                if (!_byKey.TryGetValue(key, out var obj))
                {
                    if (!_subs.TryGetValue(pkg, out var sub)) _subs[pkg] = sub = new Subobjects { Reg = _reg };
                    obj = LoadSubobject(objRef, typeof(IAnimNotifyObject), pkg, NoActors, _resolver, sub) as IAnimNotifyObject;
                    if (obj == null) return;
                    _byKey[key] = obj;
                }
                into?.Add((key, obj));
            }
        }
    }
}
