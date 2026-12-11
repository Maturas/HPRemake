using System;
using System.Collections.Generic;
using HP.Sim.Collision;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// Marks an HP.Sim member or class that exists only in the KnowWonder Unreal Engine 2 layer (HP3, H3.1b,
    /// docs/specs/hp3-engine-diff.md). HP1 (v76) and HP2 (v79) never see it: HP.Scaffold's SimModel hides these members
    /// from the HP1/HP2 generators (their Generated trees stay as they were) and the level loader does not assign them
    /// from pre-UE2 maps. The UE2 rules themselves run only in a world loaded from a UE2 map (<see cref="World.IsUE2"/>).
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Property | AttributeTargets.Enum | AttributeTargets.Interface, Inherited = false)]
    public sealed class Ue2Attribute : Attribute { }

    /// <summary>
    /// UE2 trace flags (HP3 Engine.dll AActor::ShouldTrace !0xe2d80 tests these bits; names as stock UE2's ETraceFlags).
    /// HP.Sim's callers keep passing <see cref="TraceFlags"/> (UE1 meaning); these are used where UE2 code is ported.
    /// </summary>
    [Ue2]
    public static class Ue2TraceFlags
    {
        public const uint Pawns = 0x01, Movers = 0x02, Level = 0x04, Volumes = 0x08, Others = 0x10, OnlyProjActor = 0x20,
            Blocking = 0x40, LevelGeometry = 0x80, ShadowCast = 0x100, Material = 0x1000;
        public const uint World = Movers | Level | LevelGeometry;
        public const uint AllBlocking = Pawns | Movers | Volumes | Others | Level | Blocking | LevelGeometry;
    }

    public sealed partial class World
    {
        internal readonly Dictionary<Name, List<(string Path, int Count, int Initial)>> Ue2MaterialTriggers = new Dictionary<Name, List<(string, int, int)>>();
        internal readonly SortedDictionary<string, int> Ue2MaterialStates = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyDictionary<string, int> MaterialSwitchStates => Ue2MaterialStates;
        public int MaterialSwitchRevision { get; internal set; }

        internal void TriggerUe2Material(Name actor)
        {
            if (!Ue2MaterialTriggers.TryGetValue(actor, out var switches)) return;
            foreach (var target in switches)
            {
                if (!Ue2MaterialStates.TryGetValue(target.Path, out int current)) current = target.Initial;
                int next = (current + 1) % target.Count;
                if (next == target.Initial) Ue2MaterialStates.Remove(target.Path);
                else Ue2MaterialStates[target.Path] = next;
            }
            MaterialSwitchRevision++;
        }

        // ------------------------------------------------------------------------------------------------
        // H3.1b: UE2 level content used by collision (not saved: rebuilt by the loader from the packages; a snapshot is
        // restored into a world loaded from the same map).

        /// <summary>Static-mesh collision data by mesh object path (StaticMesh actors' <c>StaticMesh</c> ObjRef).</summary>
        [NonSnapshot] public readonly Dictionary<ObjRef, StaticMeshCollision> StaticMeshes = new Dictionary<ObjRef, StaticMeshCollision>();

        /// <summary>Terrain collision data by TerrainInfo actor object name.</summary>
        [NonSnapshot] public readonly Dictionary<string, TerrainCollision> Terrains = new Dictionary<string, TerrainCollision>(StringComparer.OrdinalIgnoreCase);

        /// <summary>TerrainInfo actors with terrain collision data, in actor-list order (set by the loader).</summary>
        [NonSnapshot] internal readonly List<Actor> _terrainActors = new List<Actor>();

        /// <summary>Registers terrain collision for a placed TerrainInfo actor (level loader).</summary>
        public void AddTerrain(Actor terrainInfo, TerrainCollision data)
        {
            Terrains[terrainInfo.ObjectName.Text] = data;
            if (!_terrainActors.Contains(terrainInfo)) _terrainActors.Add(terrainInfo);
        }

        /// <summary>
        /// H3.11 (hp3next): the UE2 inline subobjects the level loader put into placed actors' [NonSnapshot] fields
        /// (ScriptedSequence.Actions, GenericMobileSpawner.SpawnerDataArray …) by actor object name — map content, not
        /// state: a snapshot restore (which re-creates the actors) links them again.
        /// </summary>
        [NonSnapshot] internal readonly Dictionary<Name, List<(System.Reflection.FieldInfo Field, object Value)>> SubobjectContent
            = new Dictionary<Name, List<(System.Reflection.FieldInfo, object)>>();

        /// <summary>
        /// H3.11 (hp3next): AActor::execAddNotify's effect on the animation data (HP3 Engine.dll!0x104dcb40, the rule the
        /// HP3 port's AddNotify helpers use): a script notify at Frame / NumFrames on <paramref name="sequence"/> of
        /// <paramref name="mesh"/>'s animation, skipped when one of that name is already at that time (any time with
        /// <paramref name="anyTime"/>, HPHeroPawn's helper), only for 1 &lt; NumFrames and Frame &lt; NumFrames − 1 (not with
        /// anyTime). An added notify is logged on the LevelInfo (snapshot state) so a restore re-adds exactly these.
        /// </summary>
        public bool Ue2AddNotify(ObjRef mesh, Name sequence, float frame, Name notify, bool anyTime = false, bool log = true)
        {
            if (mesh.IsNone || Anims == null || !Anims.TryGetSequence(mesh, sequence, out var seq) || seq.NumFrames <= 0) return false;
            var list = seq.Notifys != null ? new List<AnimNotifyInfo>(seq.Notifys) : new List<AnimNotifyInfo>();
            float time = frame / seq.NumFrames;
            foreach (var n in list) if (n.Function == notify && (anyTime || Math.Abs(n.Time - time) < 0.0001f)) return false;
            if (!anyTime && !(seq.NumFrames > 1 && frame < seq.NumFrames - 1f)) return false;
            list.Add(new AnimNotifyInfo { Time = time, Function = notify });
            list.Sort((x, y) => x.Time.CompareTo(y.Time));
            seq.Notifys = list.ToArray();
            if (log && Level != null)
                Level.Ue2NotifyLog.Add(string.Join("\u0001", mesh.Path, sequence.Text, BitConverter.SingleToInt32Bits(frame).ToString(), notify.Text, anyTime ? "1" : "0"));
            return true;
        }

        /// <summary>
        /// H3.CHK: the AnimNotify objects of the actors' Actor.AnimNotifys (map content read by the level loader; null
        /// without one — then SetAnimNotifys adds no objects).
        /// </summary>
        [NonSnapshot] public IUe2NotifyObjects Ue2NotifyObjects;

        /// <summary>Marks a notify-object entry of <see cref="LevelInfo.Ue2NotifyLog"/> (script notifies have none).</summary>
        const string NotifyObjTag = "\u0002obj";

        /// <summary>
        /// H3.CHK: AActor::AddNotifyObj (HP3 Engine.dll!0x104dce40) for <paramref name="actor"/>'s mesh: the object goes at
        /// the end of its sequence's notifies at frame / (NumFrames − 1) — its Time when the frame is 0, NumFrames &lt; 2 or
        /// the frame not before the last one. No sequence of that name: nothing (the original logs it). The original's
        /// duplicate check covers AnimNotify_Script only, so the same object is added again by every SetAnimNotifys of an
        /// actor with this mesh; **equivalent (labelled):** here the same object at the same time is added once — a copy
        /// behind it never fires (the mesh instance fires only the first notify of a time). Logged on the LevelInfo
        /// (snapshot state) unless <paramref name="log"/> is false, so a restore re-adds it.
        /// </summary>
        public bool Ue2AddNotifyObj(Actor actor, string key, IAnimNotifyObject obj, bool log = true)
        {
            if (actor == null || obj == null || actor.Mesh.IsNone || Anims == null) return false;
            return AddNotifyObjTo(actor.Mesh, key, obj, log);
        }

        bool AddNotifyObjTo(ObjRef mesh, string key, IAnimNotifyObject obj, bool log)
        {
            if (!Anims.TryGetSequence(mesh, obj.NotifyAnimName, out var seq)) return false;
            float frame = obj.NotifyFrame, time;
            int n = seq.NumFrames;
            if (frame == 0f || n < 2 || (float)n - 1f <= frame) time = obj.NotifyTime;
            else time = frame / ((float)n - 1f);
            var list = seq.Notifys != null ? new List<AnimNotifyInfo>(seq.Notifys) : new List<AnimNotifyInfo>();
            foreach (var x in list) if (ReferenceEquals(x.Obj, obj) && x.Time == time) return false;
            list.Add(new AnimNotifyInfo { Time = time, Obj = obj });
            seq.Notifys = list.ToArray();
            if (log && Level != null && key != null)
                Level.Ue2NotifyLog.Add(string.Join("\u0001", NotifyObjTag, mesh.Path, key));
            return true;
        }

        /// <summary>A restore: the logged notifies are added again (to a freshly loaded world's animation data).</summary>
        internal void Ue2ReplayNotifyLog()
        {
            if (Level == null) return;
            foreach (var e in Level.Ue2NotifyLog)
            {
                var p = e.Split('\u0001');
                if (p.Length == 3 && p[0] == NotifyObjTag)
                {
                    var o = Ue2NotifyObjects?.Find(p[2]);
                    if (o != null && Anims != null) AddNotifyObjTo(new ObjRef(p[1]), p[2], o, false);
                    continue;
                }
                if (p.Length < 5) continue;
                Ue2AddNotify(new ObjRef(p[0]), new Name(p[1]), BitConverter.Int32BitsToSingle(int.Parse(p[2])), new Name(p[3]), p[4] == "1", log: false);
            }
        }

        /// <summary>After a snapshot restore: the terrain list points at the restored actors (matched by object name), the
        /// map's subobjects go back into their actors' fields, then every UE2 actor hears <see cref="Actor.Ue2SnapshotRestored"/>.</summary>
        internal void RelinkUe2Content(List<Actor> actors)
        {
            _terrainActors.Clear();
            _navByName.Clear();
            foreach (var a in actors)
                if (a != null && !a.ObjectName.IsNone && Terrains.TryGetValue(a.ObjectName.Text, out var t) && t.Owner == a.ObjectName.Text)
                    _terrainActors.Add(a);
            if (SubobjectContent.Count > 0)
                foreach (var a in actors)
                    if (a != null && !a.ObjectName.IsNone && SubobjectContent.TryGetValue(a.ObjectName, out var list))
                        foreach (var (f, v) in list)
                            if (f.DeclaringType.IsAssignableFrom(a.GetType())) f.SetValue(a, v);
            foreach (var a in actors) if (a != null && !a.bDeleteMe) a.Ue2SnapshotRestored();
        }

        /// <summary>The TerrainInfo actors with collision (read-only view).</summary>
        public IReadOnlyList<Actor> TerrainActors => _terrainActors;

        /// <summary>
        /// UE2 ULevel::MultiLineCheck's terrain pass (H3.1b): every terrain of the level (the original walks the zones'
        /// Terrains lists; **uncertain** which zones hold which terrain — all are tested here) adds its nearest hit.
        /// </summary>
        void Ue2TerrainLineChecks(List<CheckResult> hits, Vector end, Vector start, Vector extent, float timeScale)
        {
            foreach (var t in _terrainActors)
            {
                if (t.bDeleteMe) continue;
                var tc = TerrainPrimitive(t);
                if (tc == null) continue;
                var r = CheckResult.NoHit;
                if (tc.LineCheck(ref r, t, end, start, extent)) continue;
                r.Actor = t;
                r.Time *= timeScale;
                hits.Add(r);
            }
        }

        /// <summary>The static-mesh primitive of an actor (AActor::GetPrimitive, HP3 Engine.dll!0xe27c0: not a brush, no
        /// skeletal/vertex Mesh, a StaticMesh with collision data), else null.</summary>
        public StaticMeshCollision StaticMeshPrimitive(Actor a)
        {
            if (!IsUE2 || a.StaticMesh.IsNone || a.BrushModel != null || !a.Mesh.IsNone || a.CollideType == ECollideType.CT_Box) return null;
            return StaticMeshes.TryGetValue(a.StaticMesh, out var m) ? m : null;
        }

        /// <summary>The terrain primitive of a TerrainInfo actor (ATerrainInfo::GetPrimitive !0x1033c170), else null.</summary>
        public TerrainCollision TerrainPrimitive(Actor a)
        {
            if (!IsUE2 || Terrains.Count == 0 || a.ObjectName.IsNone) return null;
            return Terrains.TryGetValue(a.ObjectName.Text, out var t) ? t : null;
        }

        /// <summary>
        /// UE2 world geometry (AActor bWorldGeometry: static meshes and terrain). ULevel line checks with the level flag
        /// include it (stock UE2 TRACE_World = movers | level | level geometry, AActor::ShouldTrace !0xe2d80 returns
        /// TRACE_LevelGeometry for bWorldGeometry actors).
        /// </summary>
        public bool IsWorldGeometry(Actor a) => IsUE2 && a.bWorldGeometry;

        /// <summary>
        /// ALevelInfo::GetPhysicsVolume (HP3 Engine.dll!0x10433bb0) without the touch list (bUseTouch = 0, the SetZone
        /// path): the default physics volume, replaced by any PhysicsVolume whose brush contains the point (a zero-extent
        /// point check of the volume's primitive, the octree's ActorPointCheck) with a strictly higher Priority.
        /// Actor-list order replaces the octree order (**uncertain** for equal priorities: the first one found wins).
        /// </summary>
        public PhysicsVolume GetPhysicsVolume(Vector location)
        {
            var best = GetDefaultPhysicsVolume();
            Colliders();
            foreach (var v in _physicsVolumes)
            {
                if (v.bDeleteMe || v == best || !v.bCollideActors || v.BrushModel == null) continue;
                if (best != null && v.Priority <= best.Priority) continue;
                // Bounding-sphere reject first (not in the original, which asks the octree; exact).
                double br = BrushBoundRadius(v);
                if (br >= 0)
                {
                    double dx = location.X - v.Location.X, dy = location.Y - v.Location.Y, dz = location.Z - v.Location.Z;
                    if (dx * dx + dy * dy + dz * dz > (br + 1.0) * (br + 1.0)) continue;
                }
                if (v.Encompasses(location)) best = v;
            }
            return best;
        }

        /// <summary>
        /// The volume half of AActor::SetZone / APawn::SetZone (UE2): PhysicsVolume = GetPhysicsVolume(Location); on a
        /// change (not bTest) the old volume gets ActorLeavingVolume/PawnLeavingVolume, a pawn's controller
        /// NotifyPhysicsVolumeChange, the new volume ActorEnteredVolume/PawnEnteredVolume. A pawn's HeadVolume is the
        /// volume at Location + BaseEyeHeight. **Not sent yet**: the actor's own PhysicsVolumeChange and the pawn's
        /// HeadVolumeChange events (KWPawn script, H3.2).
        /// </summary>
        void Ue2SetVolumes(Actor a, bool bTest)
        {
            if (a == Level) return;
            var nv = GetPhysicsVolume(a.Location);
            if (a is Pawn p)
            {
                var head = GetPhysicsVolume(new Vector(a.Location.X, a.Location.Y, a.Location.Z + p.BaseEyeHeight));
                if (nv != p.PhysicsVolume)
                {
                    if (!bTest)
                    {
                        if (p.PhysicsVolume != null) p.PhysicsVolume.PawnLeavingVolume(p);
                        p.Controller?.NotifyPhysicsVolumeChange(nv);
                    }
                    p.PhysicsVolume = nv;
                    if (!bTest) nv?.PawnEnteredVolume(p);
                }
                if (head != p.HeadVolume)
                {
                    if (!bTest) p.Controller?.NotifyHeadVolumeChange(head);
                    p.HeadVolume = head;
                }
                return;
            }
            if (bTest) { a.PhysicsVolume = nv; return; }
            if (nv != a.PhysicsVolume)
            {
                a.PhysicsVolume?.ActorLeavingVolume(a);
                a.PhysicsVolume = nv;
                nv?.ActorEnteredVolume(a);
            }
        }

        /// <summary>
        /// ALevelInfo::GetDefaultPhysicsVolume (!0x104339f0): Level.PhysicsVolume, spawned on first use as a
        /// DefaultPhysicsVolume with Priority −1000000.
        /// </summary>
        public PhysicsVolume GetDefaultPhysicsVolume()
        {
            if (Level == null || _spawningDefaultVolume) return null;
            if (Level.PhysicsVolume is PhysicsVolume pv && !pv.bDeleteMe) return pv;
            _spawningDefaultVolume = true;
            PhysicsVolume d;
            try { d = SpawnActor(typeof(DefaultPhysicsVolume), null, Name.None, Vector.Zero, Rotator.Zero, null) as PhysicsVolume; }
            finally { _spawningDefaultVolume = false; }
            if (d != null) { d.Priority = -1000000; d.PhysicsVolume = d; }
            Level.PhysicsVolume = d;
            return d;
        }

        [NonSnapshot] bool _spawningDefaultVolume;
    }
}
