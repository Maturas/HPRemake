using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HP.Sim.Collision;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Meshes;
using Unreal.Formats.Script;
using UModel = Unreal.Formats.Levels.Model;

namespace HP.Sim.Levels
{
    /// <summary>
    /// Maps UnrealScript class names to C# actor classes. Unported classes fall back to the nearest ported ancestor
    /// (through the ClassRegistry super chain), so every placed actor exists in the simulation.
    /// </summary>
    public sealed class ClassResolver
    {
        readonly Dictionary<string, Type> _byName = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        public ClassResolver(IEnumerable<Assembly> assemblies = null)
        {
            foreach (var asm in assemblies ?? new[] { typeof(Actor).Assembly })
                foreach (var t in SafeTypes(asm))
                {
                    if (typeof(Actor).IsAssignableFrom(t) && !t.IsAbstract && !t.IsNested) _byName[t.Name] = t;
                    else if (t.IsClass && !t.IsAbstract && !t.IsNested && t.IsPublic && !typeof(Attribute).IsAssignableFrom(t)
                             && t.GetConstructor(Type.EmptyTypes) != null && t.Namespace != null && t.Namespace.StartsWith("HP.Game.", StringComparison.Ordinal))
                        _objects[t.Name] = t;
                }
        }

        // H3.5 (hp3dev7): non-actor script classes of the game assemblies (UE2 inline subobjects, e.g. the ScriptedAction
        // objects of a ScriptedSequence.Actions list).
        readonly Dictionary<string, Type> _objects = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The C# class of a non-actor script class (nearest registered ancestor through the ClassRegistry), or
        /// null.</summary>
        public Type ResolveObject(string unrealClass, ClassRegistry reg)
        {
            if (_objects.TryGetValue(unrealClass, out var t)) return t;
            var sc = reg?.FindClass(unrealClass);
            for (var c = sc?.Super; c != null; c = c.Super)
                if (_objects.TryGetValue(c.Name, out t)) return t;
            return null;
        }

        static IEnumerable<Type> SafeTypes(Assembly a)
        {
            try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
        }

        /// <summary>Registers (or overrides) the C# class used for an UnrealScript class name.</summary>
        public void Register(string unrealClass, Type t) => _byName[unrealClass] = t;
        public void Register(Type t) => _byName[t.Name] = t;

        public Type Find(string unrealClass) => _byName.TryGetValue(unrealClass, out var t) ? t : null;

        public Type Resolve(string unrealClass, ClassRegistry reg)
        {
            if (_byName.TryGetValue(unrealClass, out var t)) return t;
            var sc = reg?.FindClass(unrealClass);
            for (var c = sc?.Super; c != null; c = c.Super)
                if (_byName.TryGetValue(c.Name, out t)) return t;
            return typeof(Actor);
        }
    }

    /// <summary>
    /// Animation sequence data read lazily from the original packages (mesh AnimSeqs; skeletal meshes use their
    /// linked Animation, MeshAssets.FindAnimation).
    /// </summary>
    public sealed class PackageAnimData : IAnimData, IRootMotionData, IRootMotionSpan, IMeshCollisionData, IWeaponBoneData, IBonePosData, IUe2RootBoneData, IBoneCoordsData, IUe2BoneCoordsData
    {
        /// <summary>
        /// IUe2BoneCoordsData (H3.10): the base sequence's local pose at the fraction (bind pose without one), each blend
        /// stage in ascending order (as the presentation's UE2 blend stages: from the stage bone down, rotation slerped and
        /// translation lerped by the alpha), composed to mesh space, then (p − Origin) × Scale rotated by RotOrigin ×
        /// DrawScale (UE2: no Y mirror). **uncertain** as the root bone (tweens not blended).
        /// </summary>
        public bool TryGetUe2BoneCoords(ObjRef mesh, Name sequence, float animFrame, IReadOnlyList<Ue2BlendStage> stages,
            Name bone, float drawScale, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis)
        {
            origin = xAxis = yAxis = zAxis = Vector.Zero;
            SkeletalMesh m;
            Unreal.Formats.Meshes.Vec3 p, ax, ay, az;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk)) return false;
                m = sk.Mesh;
                int bi = bone.IsNone ? -1 : m.BoneIndex(bone.Text);
                if (bi < 0 || bi >= m.RefSkeleton.Length) return false;
                if (!_evals.TryGetValue(mesh, out var ev)) _evals[mesh] = ev = new PoseEvaluator(m, sk.Anim);
                if (animFrame < 0f) animFrame = 0f;
                int si = sequence.IsNone || sk.Anim == null ? -1 : sk.Anim.SequenceIndex(sequence.Text);
                var local = si >= 0 && si < sk.Anim.Moves.Length ? ev.SampleLocalAtFraction(si, animFrame) : SkeletalPose.BindLocal(m);
                if (stages != null && stages.Count > 0 && sk.Anim != null)
                {
                    var order = new List<Ue2BlendStage>(stages);
                    order.Sort((x, y) => x.Stage.CompareTo(y.Stage));
                    foreach (var st in order)
                    {
                        if (st.Alpha <= 0f || st.Sequence.IsNone) continue;
                        int ci = sk.Anim.SequenceIndex(st.Sequence.Text), root = st.Bone.IsNone ? 0 : m.BoneIndex(st.Bone.Text);   // no bone: the root (HP3 knock-back channel, HeroDamage.cs)
                        if (ci < 0 || ci >= sk.Anim.Moves.Length || root < 0) continue;
                        float a = Math.Min(st.Alpha, 1f);
                        float t = Math.Clamp(st.Frame, 0f, 1f) * sk.Anim.Moves[ci].TrackTime;
                        var inSub = new bool[local.Length];
                        for (int i = 0; i < local.Length; i++)
                        {
                            int par = m.RefSkeleton[i].ParentIndex;
                            inSub[i] = i == root || (i > 0 && par >= 0 && par < i && inSub[par]);
                            if (!inSub[i]) continue;
                            var smp = ev.SampleBoneLocal(ci, i, t);
                            local[i] = a >= 1f ? smp : new BoneTransform(Quat.Slerp(local[i].Rotation, smp.Rotation, a),
                                                                         local[i].Translation + (smp.Translation - local[i].Translation) * a);
                        }
                    }
                }
                var g = SkeletalPose.ToGlobal(m, local)[bi];
                p = g.TransformPoint(new Unreal.Formats.Meshes.Vec3(0f, 0f, 0f));
                ax = g.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(1f, 0f, 0f));
                ay = g.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(0f, 1f, 0f));
                az = g.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(0f, 0f, 1f));
            }
            var c = Coords.FromRotation(new Rotator(m.RotOrigin.Pitch, m.RotOrigin.Yaw, m.RotOrigin.Roll));
            Vector Turn(float x, float y, float z) => new Vector(
                x * c.XAxis.X + y * c.YAxis.X + z * c.ZAxis.X,
                x * c.XAxis.Y + y * c.YAxis.Y + z * c.ZAxis.Y,
                x * c.XAxis.Z + y * c.YAxis.Z + z * c.ZAxis.Z);
            origin = Turn((p.X - m.Origin.X) * m.Scale.X, (p.Y - m.Origin.Y) * m.Scale.Y, (p.Z - m.Origin.Z) * m.Scale.Z) * drawScale;
            xAxis = Turn(ax.X, ax.Y, ax.Z);
            yAxis = Turn(ay.X, ay.Y, ay.Z);
            zAxis = Turn(az.X, az.Y, az.Z);
            return true;
        }

        readonly PackageSet _set;
        readonly AnimTable _table = new AnimTable();
        readonly Dictionary<ObjRef, MeshBoundsInfo> _boxes = new Dictionary<ObjRef, MeshBoundsInfo>();
        readonly HashSet<ObjRef> _tried = new HashSet<ObjRef>();
        readonly Dictionary<ObjRef, (SkeletalMesh Mesh, Animation Anim)> _skel = new Dictionary<ObjRef, (SkeletalMesh, Animation)>();

        public PackageAnimData(PackageSet set) { _set = set; }

        public bool TryGetSequence(ObjRef mesh, Name sequence, out AnimSeqInfo info)
        {
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                return _table.TryGetSequence(mesh, sequence, out info);
            }
        }

        /// <summary>
        /// Root bone (mesh bone 0) position of a skeletal sequence at an animation frame, sampled with
        /// SkeletalPose.SampleTrack (USkeletalMesh::ApplyAnim, Engine.dll!0x11b710). Used for root motion.
        /// </summary>
        public bool TryGetRootPosition(ObjRef mesh, Name sequence, float animFrame, out Vector rootPos)
        {
            rootPos = Vector.Zero;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk) || sk.Mesh.RefSkeleton.Length == 0) return false;
                int si = sk.Anim.SequenceIndex(sequence.Text);
                if (si < 0 || si >= sk.Anim.Moves.Length) return false;
                var mv = sk.Anim.Moves[si];
                string root = sk.Mesh.RefSkeleton[0].Name;
                int j = Array.FindIndex(sk.Anim.RefBones, b => string.Equals(b.Name, root, StringComparison.OrdinalIgnoreCase));
                if (j < 0 || j >= mv.AnimTracks.Length) return false;
                float f = animFrame < 1f ? animFrame : 1f;
                SkeletalPose.SampleTrack(mv.AnimTracks[j], mv.TrackTime, f * mv.TrackTime, out _, out var p);
                rootPos = new Vector(p.X, p.Y, p.Z);
                return true;
            }
        }

        /// <summary>IRootMotionSpan: |last − first position key| of the root track per axis (ApplyAnim's hand-back limit).</summary>
        public bool TryGetRootSpan(ObjRef mesh, Name sequence, out Vector travel)
        {
            travel = Vector.Zero;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk) || sk.Mesh.RefSkeleton.Length == 0) return false;
                int si = sk.Anim.SequenceIndex(sequence.Text);
                if (si < 0 || si >= sk.Anim.Moves.Length) return false;
                var mv = sk.Anim.Moves[si];
                string root = sk.Mesh.RefSkeleton[0].Name;
                int j = Array.FindIndex(sk.Anim.RefBones, b => string.Equals(b.Name, root, StringComparison.OrdinalIgnoreCase));
                if (j < 0 || j >= mv.AnimTracks.Length || mv.AnimTracks[j].KeyPos.Length == 0) return false;
                var k = mv.AnimTracks[j].KeyPos;
                var a = k[0]; var b = k[k.Length - 1];
                travel = new Vector(Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y), Math.Abs(b.Z - a.Z));
                return true;
            }
        }

        /// <summary>IUe2RootBoneData (H3.3 part 5): the root track at the fraction (as <see cref="TryGetRootPosition"/>),
        /// (p − Origin) × Scale rotated by RotOrigin (Coords of the rotator, v.X·XAxis + v.Y·YAxis + v.Z·ZAxis) × DrawScale.</summary>
        public bool TryGetUe2RootLocal(ObjRef mesh, Name sequence, float animFrame, float drawScale, out Vector origin)
        {
            origin = Vector.Zero;
            if (!TryGetRootPosition(mesh, sequence, animFrame, out var p)) return false;
            SkeletalMesh m;
            lock (LevelLoader.LoadLock) { if (!_skel.TryGetValue(mesh, out var sk)) return false; m = sk.Mesh; }
            var v = new Vector((p.X - m.Origin.X) * m.Scale.X, (p.Y - m.Origin.Y) * m.Scale.Y, (p.Z - m.Origin.Z) * m.Scale.Z);
            var c = Coords.FromRotation(new Rotator(m.RotOrigin.Pitch, m.RotOrigin.Yaw, m.RotOrigin.Roll));
            origin = new Vector(
                (v.X * c.XAxis.X + v.Y * c.YAxis.X + v.Z * c.ZAxis.X) * drawScale,
                (v.X * c.XAxis.Y + v.Y * c.YAxis.Y + v.Z * c.ZAxis.Y) * drawScale,
                (v.X * c.XAxis.Z + v.Y * c.YAxis.Z + v.Z * c.ZAxis.Z) * drawScale);
            return true;
        }

        readonly Dictionary<ObjRef, PoseEvaluator> _evals = new Dictionary<ObjRef, PoseEvaluator>();

        /// <summary>
        /// IWeaponBoneData (M4.1): local bone poses of the sequence at AnimFrame (PoseEvaluator.SampleLocalAtFraction,
        /// as ApplyAnim samples), the overlay channel's pose for the bones from its root bone down, composed to mesh
        /// space; the weapon bone (WeaponBoneIndex) composed with WeaponAdjust (origin and axes taken in the bone's frame,
        /// **uncertain** whether the stored FCoords axes are rows or columns); then (p â’ Origin) Ă— Scale Ă— DrawScale with
        /// raw Y mirrored.
        /// </summary>
        public bool TryGetWeaponLocal(ObjRef mesh, Name sequence, float animFrame, Name overlaySequence, float overlayFrame, Name overlayRootBone,
            float drawScale, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis)
        {
            origin = xAxis = yAxis = zAxis = Vector.Zero;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk)) return false;
                var m = sk.Mesh;
                int wb = m.WeaponBoneIndex;
                if (wb < 0 || wb >= m.RefSkeleton.Length) return false;
                if (!_evals.TryGetValue(mesh, out var ev)) _evals[mesh] = ev = new PoseEvaluator(m, sk.Anim);
                int si = sk.Anim.SequenceIndex(sequence.Text);
                var local = si >= 0 && si < sk.Anim.Moves.Length ? ev.SampleLocalAtFraction(si, animFrame) : SkeletalPose.BindLocal(m);
                int oi = overlaySequence.IsNone ? -1 : sk.Anim.SequenceIndex(overlaySequence.Text);
                int root = overlayRootBone.IsNone ? -1 : m.BoneIndex(overlayRootBone.Text);
                if (oi >= 0 && oi < sk.Anim.Moves.Length && root >= 0)
                {
                    var over = ev.SampleLocalAtFraction(oi, overlayFrame);
                    var inSub = new bool[local.Length];
                    for (int i = 0; i < local.Length; i++)
                    {
                        int par = m.RefSkeleton[i].ParentIndex;
                        inSub[i] = i == root || (i > 0 && par >= 0 && par < i && inSub[par]);
                        if (inSub[i]) local[i] = over[i];
                    }
                }
                var g = SkeletalPose.ToGlobal(m, local)[wb];
                var adj = m.WeaponAdjust;
                Unreal.Formats.Meshes.Vec3 o = g.TransformPoint(adj.Origin);
                Unreal.Formats.Meshes.Vec3 ax = g.Rotation.Rotate(adj.XAxis), ay = g.Rotation.Rotate(adj.YAxis), az = g.Rotation.Rotate(adj.ZAxis);
                Vector ToLocal(Unreal.Formats.Meshes.Vec3 p) => new Vector((p.X - m.Origin.X) * m.Scale.X * drawScale, -(p.Y - m.Origin.Y) * m.Scale.Y * drawScale, (p.Z - m.Origin.Z) * m.Scale.Z * drawScale);
                Vector Dir(Unreal.Formats.Meshes.Vec3 d) => new Vector(d.X, -d.Y, d.Z);
                origin = ToLocal(o);
                xAxis = Dir(ax); yAxis = Dir(ay); zAxis = Dir(az);
                return true;
            }
        }

        /// <summary>
        /// IBonePosData (M4.5, KW Actor.BonePos): the named bone of the sequence's pose at AnimFrame (PoseEvaluator, as
        /// the weapon bone above), composed to mesh space, then (p â’ Origin) Ă— Scale Ă— DrawScale with raw Y mirrored.
        /// **uncertain** like the weapon bone (no RotOrigin, no tween blending, aux channels not applied).
        /// </summary>
        public bool TryGetBoneLocal(ObjRef mesh, Name sequence, float animFrame, Name bone, float drawScale, out Vector origin)
        {
            origin = Vector.Zero;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk)) return false;
                var m = sk.Mesh;
                int bi = bone.IsNone ? -1 : m.BoneIndex(bone.Text);
                if (bi < 0 || bi >= m.RefSkeleton.Length) return false;
                if (!_evals.TryGetValue(mesh, out var ev)) _evals[mesh] = ev = new PoseEvaluator(m, sk.Anim);
                int si = sk.Anim.SequenceIndex(sequence.Text);
                var local = si >= 0 && si < sk.Anim.Moves.Length ? ev.SampleLocalAtFraction(si, animFrame) : SkeletalPose.BindLocal(m);
                var g = SkeletalPose.ToGlobal(m, local)[bi];
                Unreal.Formats.Meshes.Vec3 p = g.TransformPoint(new Unreal.Formats.Meshes.Vec3(0f, 0f, 0f));
                origin = new Vector((p.X - m.Origin.X) * m.Scale.X * drawScale, -(p.Y - m.Origin.Y) * m.Scale.Y * drawScale, (p.Z - m.Origin.Z) * m.Scale.Z * drawScale);
                return true;
            }
        }

        /// <summary>IBoneCoordsData.TryGetBoneIndex: USkeletalMesh::BoneIndex (case-insensitive name match, -1 when absent).</summary>
        public bool TryGetBoneIndex(ObjRef mesh, Name bone, out int index)
        {
            index = -1;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk)) return false;
                index = bone.IsNone ? -1 : sk.Mesh.BoneIndex(bone.Text);
                return true;
            }
        }

        /// <summary>
        /// IBoneCoordsData.TryGetBoneCoordsLocal (H2.8): the bone's global pose (PoseEvaluator at AnimFrame, as
        /// <see cref="TryGetBoneLocal"/>) — origin as (p − Origin) × Scale × DrawScale, axes as the bone rotation's unit
        /// axes, both with raw Y mirrored. **uncertain** as the weapon bone (no RotOrigin, no tween, no aux channels).
        /// </summary>
        public bool TryGetBoneCoordsLocal(ObjRef mesh, Name sequence, float animFrame, Name overlaySequence, float overlayFrame, Name overlayRootBone,
            int index, float drawScale, out Vector origin, out Vector xAxis, out Vector yAxis, out Vector zAxis)
        {
            origin = xAxis = yAxis = zAxis = Vector.Zero;
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                if (!_skel.TryGetValue(mesh, out var sk)) return false;
                var m = sk.Mesh;
                if (index < 0 || index >= m.RefSkeleton.Length) return false;
                if (!_evals.TryGetValue(mesh, out var ev)) _evals[mesh] = ev = new PoseEvaluator(m, sk.Anim);
                // A tween into a sequence runs AnimFrame from below 0 up to 0: sampled at 0 here (the tween's blend from
                // the previous pose is not modelled, **uncertain**); a negative time would extrapolate the tracks.
                if (animFrame < 0f) animFrame = 0f;
                if (overlayFrame < 0f) overlayFrame = 0f;
                int si = sk.Anim.SequenceIndex(sequence.Text);
                var local = si >= 0 && si < sk.Anim.Moves.Length ? ev.SampleLocalAtFraction(si, animFrame) : SkeletalPose.BindLocal(m);
                int oi = overlaySequence.IsNone ? -1 : sk.Anim.SequenceIndex(overlaySequence.Text);
                int root = overlayRootBone.IsNone ? -1 : m.BoneIndex(overlayRootBone.Text);
                if (oi >= 0 && oi < sk.Anim.Moves.Length && root >= 0)
                {
                    var over = ev.SampleLocalAtFraction(oi, overlayFrame);
                    var inSub = new bool[local.Length];
                    for (int i = 0; i < local.Length; i++)
                    {
                        int par = m.RefSkeleton[i].ParentIndex;
                        inSub[i] = i == root || (i > 0 && par >= 0 && par < i && inSub[par]);
                        if (inSub[i]) local[i] = over[i];
                    }
                }
                var g = SkeletalPose.ToGlobal(m, local)[index];
                var p = g.TransformPoint(new Unreal.Formats.Meshes.Vec3(0f, 0f, 0f));
                origin = new Vector((p.X - m.Origin.X) * m.Scale.X * drawScale, -(p.Y - m.Origin.Y) * m.Scale.Y * drawScale, (p.Z - m.Origin.Z) * m.Scale.Z * drawScale);
                Vector Dir(Unreal.Formats.Meshes.Vec3 d) => new Vector(d.X, -d.Y, d.Z);
                xAxis = Dir(g.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(1f, 0f, 0f)));
                yAxis = Dir(g.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(0f, 1f, 0f)));
                zAxis = Dir(g.Rotation.Rotate(new Unreal.Formats.Meshes.Vec3(0f, 0f, 1f)));
                return true;
            }
        }

        /// <summary>
        /// IMeshCollisionData: (BoundingBox â’ Origin) Ă— DrawScale Ă— Scale per axis, the box UMesh/USkeletalMesh
        /// ::GetCollisionBoundingBox(Owner, false) returns (Engine.dll!0xb81b0 / !0x11b560: UPrimitive BoundingBox at
        /// +0x28, Scale at +0x100, Origin at +0x10c; x87 products stored as float).
        /// </summary>
        public bool TryGetMeshCollisionBox(ObjRef mesh, float drawScale, out Vector min, out Vector max)
        {
            lock (LevelLoader.LoadLock)
            {
                // PERF round 3: a mesh with a box was loaded already (the "tried" set is consulted only on a miss: one
                // case-insensitive hash per call instead of two; same answers).
                if (!_boxes.TryGetValue(mesh, out var b))
                {
                    if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                    if (!_boxes.TryGetValue(mesh, out b)) { min = max = Vector.Zero; return false; }
                }
                float F(float v, float o, float sc) => (float)(((double)v - o) * drawScale * sc);
                min = new Vector(F(b.Min.X, b.Origin.X, b.Scale.X), F(b.Min.Y, b.Origin.Y, b.Scale.Y), F(b.Min.Z, b.Origin.Z, b.Scale.Z));
                max = new Vector(F(b.Max.X, b.Origin.X, b.Scale.X), F(b.Max.Y, b.Origin.Y, b.Scale.Y), F(b.Max.Z, b.Origin.Z, b.Scale.Z));
                return true;
            }
        }

        /// <summary>IMeshCollisionData.TryGetMeshBounds: the raw bounds and placement of the mesh.</summary>
        public bool TryGetMeshBounds(ObjRef mesh, out MeshBoundsInfo bounds)
        {
            lock (LevelLoader.LoadLock)
            {
                if (!mesh.IsNone && _tried.Add(mesh)) Load(mesh);
                return _boxes.TryGetValue(mesh, out bounds);
            }
        }

        void Load(ObjRef mesh)
        {
            try
            {
                foreach (var cls in MeshReader.MeshClasses)
                {
                    if (!_set.Resolve(mesh.Path, cls, out var pkg, out var e)) continue;
                    var m = MeshReader.Read(pkg, e);
                    if (m.BoundingBox.IsValid)
                        _boxes[mesh] = new MeshBoundsInfo
                        {
                            Min = new Vector(m.BoundingBox.Min.X, m.BoundingBox.Min.Y, m.BoundingBox.Min.Z),
                            Max = new Vector(m.BoundingBox.Max.X, m.BoundingBox.Max.Y, m.BoundingBox.Max.Z),
                            Origin = new Vector(m.Origin.X, m.Origin.Y, m.Origin.Z),
                            Scale = new Vector(m.Scale.X, m.Scale.Y, m.Scale.Z),
                            RotOrigin = new Rotator(m.RotOrigin.Pitch, m.RotOrigin.Yaw, m.RotOrigin.Roll),
                            Skeletal = m is SkeletalMesh,
                        };
                    foreach (var s in m.AnimSeqs) _table.Add(mesh, Convert(s));
                    if (m is SkeletalMesh sk)
                    {
                        var anim = MeshAssets.FindAnimation(_set, pkg, sk, out _, out _);
                        if (anim != null) foreach (var s in anim.AnimSeqs) _table.Add(mesh, Convert(s));
                        if (anim != null) _skel[mesh] = (sk, anim);
                    }
                    return;
                }
            }
            catch (Exception) { /* missing/unreadable content: the actor simply has no sequences */ }
        }

        static AnimSeqInfo Convert(MeshAnimSeq s) => new AnimSeqInfo
        {
            Name = s.Name,
            Group = s.Group,
            NumFrames = s.NumFrames,
            Rate = s.Rate,
            Notifys = s.Notifys.Select(n => new AnimNotifyInfo { Time = n.Time, Function = n.Function }).ToArray(),
        };
    }

    /// <summary>
    /// Sound and music durations read lazily from the original packages (Unreal.Formats Sound.StoredDuration /
    /// Music.StoredDuration = FSoundData::GetPeriod, Engine.dll!0x7ec40), stored as the float the native returns.
    /// </summary>
    public sealed class PackageSoundData : ISoundData
    {
        readonly PackageSet _set;
        readonly Dictionary<ObjRef, float> _sounds = new Dictionary<ObjRef, float>();
        readonly Dictionary<ObjRef, float> _music = new Dictionary<ObjRef, float>();

        public PackageSoundData(PackageSet set) { _set = set; }

        public float GetSoundDuration(ObjRef sound)
        {
            if (sound.IsNone) return 0f;
            lock (LevelLoader.LoadLock)
            {
                if (_sounds.TryGetValue(sound, out var d)) return d;
                d = 0f;
                try
                {
                    if (_set.Resolve(sound.Path, "Sound", out var pkg, out var e))
                        d = (float)Unreal.Formats.Audio.Sound.Read(pkg, e).StoredDuration;
                }
                catch (Exception) { d = 0f; }
                _sounds[sound] = d;
                return d;
            }
        }

        public float GetMusicDuration(ObjRef music)
        {
            if (music.IsNone) return 0f;
            lock (LevelLoader.LoadLock)
            {
                if (_music.TryGetValue(music, out var d)) return d;
                d = 0f;
                try
                {
                    if (_set.Resolve(music.Path, "Music", out var pkg, out var e))
                        d = (float)Unreal.Formats.Audio.Music.Read(pkg, e).StoredDuration;
                }
                catch (Exception) { d = 0f; }
                _music[music] = d;
                return d;
            }
        }
    }

    /// <summary>
    /// Texture properties read lazily from the original packages: Texture.FootstepSound (KW enum, class default
    /// FOOTSTEP_Stone) and the PolyFlags bools (Engine Texture.uc order = PF_* bits, as Unreal.Formats PackageTextureInfo).
    /// </summary>
    public sealed class PackageTextureData : ITextureData
    {
        static readonly string[] FlagBools =
        {
            "bInvisible", "bMasked", "bTransparent", "bNotSolid", "bEnvironment", "bSemisolid", "bModulate",
            "bFakeBackdrop", "bTwoSided", "bAutoUPan", "bAutoVPan", "bNoSmooth", "bBigWavy", "bSmallWavy",
            "bWaterWavy", "bLowShadowDetail", "bNoMerge", "bCloudWavy", "bDirtyShadows", "bHighLedge",
            "bSpecialLit", "bGouraud", "bUnlit", "bHighShadowDetail",
        };

        readonly PackageSet _set;
        readonly Dictionary<ObjRef, (EFootstepSound Step, uint Flags)> _cache = new Dictionary<ObjRef, (EFootstepSound, uint)>();

        public PackageTextureData(PackageSet set) { _set = set; }

        public EFootstepSound GetFootstepSound(ObjRef texture) => Get(texture).Step;
        public uint GetPolyFlags(ObjRef texture) => Get(texture).Flags;

        readonly Dictionary<ObjRef, byte> _mtype = new Dictionary<ObjRef, byte>();

        /// <summary>H3.8, UE2: the material object's own MaterialType property (Engine.Material, KW; default MTYPE_None).</summary>
        public byte GetMaterialType(ObjRef material)
        {
            if (material.IsNone) return 0;
            lock (LevelLoader.LoadLock)
            {
                if (_mtype.TryGetValue(material, out var m)) return m;
                m = 0;
                try
                {
                    if (_set.Resolve(material.Path, null, out var pkg, out var e))
                        m = ObjectReader.ReadObject(pkg, e, out _).GetByte("MaterialType", 0);
                }
                catch (Exception) { m = 0; }
                _mtype[material] = m;
                return m;
            }
        }

        (EFootstepSound Step, uint Flags) Get(ObjRef texture)
        {
            if (texture.IsNone) return default;
            lock (LevelLoader.LoadLock)
            {
                if (_cache.TryGetValue(texture, out var c)) return c;
                c = default;
                try
                {
                    // Any texture class (Texture, FireTexture, WetTexture...): the export at that path.
                    if (_set.Resolve(texture.Path, null, out var pkg, out var e))
                    {
                        var props = ObjectReader.ReadObject(pkg, e, out _);
                        c.Step = (EFootstepSound)props.GetByte("FootstepSound", 0);
                        for (int i = 0; i < FlagBools.Length; i++)
                            if (props.GetBool(FlagBools[i])) c.Flags |= 1u << i;
                    }
                }
                catch (Exception) { c = default; }
                _cache[texture] = c;
                return c;
            }
        }
    }

    /// <summary>
    /// Builds a <see cref="World"/> from a map: BSP collision, zones, every placed actor with its class defaults and
    /// instance properties applied by name (UnrealScript property → C# field of the same name), brush models, lazy
    /// animation data. Actor order = ULevel.Actors order. Call <see cref="World.BeginPlay"/> afterwards.
    /// </summary>
    public static partial class LevelLoader
    {
        internal static readonly object LoadLock = new object();

        public static World Load(PackageSet set, ClassRegistry reg, string mapName, ClassResolver resolver = null)
        {
            // Package/ClassRegistry readers are not thread-safe; loads are serialised.
            lock (LoadLock) return LoadLocked(set, reg, mapName, resolver);
        }

        static World LoadLocked(PackageSet set, ClassRegistry reg, string mapName, ClassResolver resolver)
        {
            resolver ??= new ClassResolver();
            var map = LevelMap.Load(set, mapName);
            var w = new World { LevelId = map.Name, EngineVersion = map.Package.Version }; // H2.1: v79 = HP2 engine rules
            // H3.1: the UE2 Model (HP3 v129) is read too (Unreal.Formats Model.ReadUe2); its nodes, leaf hulls and zones have
            // the UE1 meaning, so the BSP collision code is shared. HP3 static meshes/terrain do not collide yet (H3.1 doc).
            var model = map.MainModel;
            if (model != null) w.Model = new BspModel(model);
            w.Anims = new PackageAnimData(set);
            w.Sounds = new PackageSoundData(set);
            w.Textures = new PackageTextureData(set);

            var byRef = new Dictionary<int, Actor>();
            var sub = map.Package.Version >= World.UE2Version ? new Subobjects { Reg = reg } : null;
            var placed = new List<(PlacedActor pa, Actor a, ScriptClass sc)>();
            foreach (var pa in map.Actors)
            {
                var type = resolver.Resolve(pa.ClassName, reg);
                Actor a;
                if (w.Level == null && (pa.LevelIndex == 0 || string.Equals(pa.ClassName, "LevelInfo", StringComparison.OrdinalIgnoreCase)))
                {
                    if (!typeof(LevelInfo).IsAssignableFrom(type)) type = typeof(LevelInfo);
                    a = w.CreateLevelInfo(type);
                    w.Actors.RemoveAt(0);
                }
                else a = (Actor)Activator.CreateInstance(type);
                a.XLevel = w;
                a.ObjectName = pa.Name;
                a.ScriptClass = pa.ClassName;
                byRef[pa.Export.Ref] = a;
                placed.Add((pa, a, reg.FindClass(pa.ClassName)));
            }
            // Actor list in ULevel.Actors order (LevelInfo first).
            foreach (var p in placed) { w.Actors.Add(p.a); if (p.a.ActorId == 0) p.a.ActorId = w.NextActorId++; }
            foreach (var p in placed) p.a.Level = w.Level;

            // Properties: class defaults (original data) then the instance's own values.
            foreach (var p in placed)
            {
                if (p.sc != null)
                {
                    var defs = reg.GetDefaults(p.sc);
                    foreach (var ep in defs.Effective) Apply(p.a, ep.Property, map.Package, byRef, resolver, reg, true, sub);
                }
                if (p.pa.Properties != null && p.sc != null)
                {
                    var typed = reg.Decode(map.Package, p.pa.Properties, p.sc);
                    foreach (var dp in typed.Items) Apply(p.a, dp, map.Package, byRef, resolver, reg, false, sub);
                }
                p.a.OldLocation = p.a.Location;
                p.a.ColLocation = p.a.Location;
                if (!p.a.Brush.IsNone && w.GetBrushModel(p.a.Brush) == null)
                {
                    int bref = p.pa.Properties?.GetObject("Brush") ?? 0;
                    if (bref > 0)
                    {
                        try { w.BrushModels[p.a.Brush] = new BspModel(UModel.Read(map.Package, map.Package.Exports[bref - 1])); }
                        catch (Exception) { }
                    }
                }
            }

            // H3.11 (hp3next): the subobjects in [NonSnapshot] fields are map content — kept by actor name so a snapshot
            // restore (which re-creates the actors) links them again (World.RelinkUe2Content).
            if (sub != null)
                foreach (var p in placed)
                {
                    if (p.a.ObjectName.IsNone) continue;
                    for (var c = p.a.GetType(); c != null && c != typeof(Actor); c = c.BaseType)
                        foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        {
                            if (f.IsInitOnly || !f.IsDefined(typeof(NonSnapshotAttribute), false) || !IsSubobjectType(f.FieldType)) continue;
                            var v = f.GetValue(p.a);
                            if (v == null || (v is System.Collections.ICollection col && col.Count == 0)) continue;
                            if (!w.SubobjectContent.TryGetValue(p.a.ObjectName, out var l)) w.SubobjectContent[p.a.ObjectName] = l = new List<(FieldInfo, object)>();
                            l.Add((f, v));
                        }
                }

            // H3.CHK: the AnimNotify objects of Actor.AnimNotifys (placed actors' own values, class defaults on demand).
            if (w.IsUE2) w.Ue2NotifyObjects = NotifyObjectData.Create(reg, resolver, map.Package, placed.Select(p => (p.pa, p.a, p.sc)).ToList());

            // H3.1b: UE2 static-mesh and terrain collision data.
            if (w.IsUE2) LoadUe2Collision(w, set, reg, map, placed.Select(p => (p.pa, p.a, p.sc)).ToList());
            // hp3content3: the UE2 navigation network (NavigationPoint.PathList's ReachSpec objects).
            if (w.IsUE2) LoadUe2Paths(w, reg, map.Package, byRef, placed.Select(p => (p.pa, p.a, p.sc)).ToList());
            if (w.IsUE2) LoadUe2MaterialTriggers(w, set, map);

            // Zones of the BSP.
            if (w.Model != null)
                for (int i = 0; i < w.Model.NumZones; i++)
                    if (byRef.TryGetValue(w.Model.ZoneActorRefs[i], out var z) && z is ZoneInfo zi) w.Model.ZoneActors[i] = zi;

            // Load the animation data of every placed mesh now (M2 follow-up: the lazy first use stalled a tick).
            var seen = new HashSet<ObjRef>();
            foreach (var p in placed)
                if (!p.a.Mesh.IsNone && seen.Add(p.a.Mesh)) w.Anims.TryGetSequence(p.a.Mesh, Name.None, out _);
            return w;
        }

        static void LoadUe2MaterialTriggers(World world, PackageSet set, LevelMap map)
        {
            foreach (var actor in map.Actors)
            {
                if (!string.Equals(actor.ClassName, "MaterialTrigger", StringComparison.OrdinalIgnoreCase) ||
                    !(actor.Properties?.Find("MaterialsToTrigger") is PropertyTag { Type: PropertyType.Array } targets)) continue;

                var reader = actor.Properties.ValueReader(targets);
                var switches = new List<(string Path, int Count, int Initial)>();
                try
                {
                    int count = reader.Index();
                    if (count < 1 || count > reader.Remaining) continue;
                    for (int i = 0; i < count; i++)
                    {
                        var material = Ue2Materials.Resolve(set, map.Package, reader.Index());
                        if (material?.SwitchCount > 1) switches.Add((material.SwitchPath, material.SwitchCount, material.SwitchInitialIndex));
                    }
                }
                catch (UFormatException) { continue; }
                if (switches.Count > 0) world.Ue2MaterialTriggers[actor.Name] = switches;
            }
        }

        /// <summary>
        /// H3.1b: the collision content of a UE2 map. Every placed actor with a StaticMesh gets that mesh's collision
        /// (UStaticMesh: vertex positions, collision triangles and tree, the simple collision UModel and the
        /// UseSimpleLineCollision/UseSimpleBoxCollision flags with the Engine.StaticMesh class defaults), shared by mesh;
        /// every TerrainInfo its terrain grid (native Vertices, HeightmapX/Y, ToHeightmap) with the QuadVisibilityBitmap,
        /// EdgeTurnBitmap and Inverted properties. Unreadable content leaves the actor without that primitive.
        /// </summary>
        static void LoadUe2Collision(World w, PackageSet set, ClassRegistry reg, LevelMap map, List<(PlacedActor pa, Actor a, ScriptClass sc)> placed)
        {
            bool defLine = false, defBox = false;
            try
            {
                var smDefs = reg.GetDefaults("StaticMesh");
                if (smDefs != null)
                    foreach (var ep in smDefs.Effective)
                    {
                        if (string.Equals(ep.Key, "UseSimpleLineCollision", StringComparison.OrdinalIgnoreCase) && ep.Value is BoolValue bl) defLine = bl.Value;
                        if (string.Equals(ep.Key, "UseSimpleBoxCollision", StringComparison.OrdinalIgnoreCase) && ep.Value is BoolValue bb) defBox = bb.Value;
                    }
            }
            catch (Exception) { }

            foreach (var (pa, a, sc) in placed)
            {
                if (!a.StaticMesh.IsNone && !w.StaticMeshes.ContainsKey(a.StaticMesh))
                {
                    int mref = pa.Properties?.GetObject("StaticMesh") ?? 0;
                    if (mref != 0 && set.Resolve(map.Package, mref, out var mp, out var me) && me.ClassName == "StaticMesh")
                        TryAddStaticMesh(w, a.StaticMesh, mp, me, defLine, defBox);
                    else if (set.Resolve(a.StaticMesh.Path, "StaticMesh", out var dp, out var de))   // a class default's mesh
                        TryAddStaticMesh(w, a.StaticMesh, dp, de, defLine, defBox);
                }
                if (string.Equals(pa.ClassName, "TerrainInfo", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var td = TerrainInfoData.Read(map.Package, pa.Export);
                        int[] quad = null, edge = null;
                        bool inverted = false;
                        if (sc != null && pa.Properties != null)
                        {
                            var typed = reg.Decode(map.Package, pa.Properties, sc);
                            quad = IntArray(typed.Get("QuadVisibilityBitmap"));
                            edge = IntArray(typed.Get("EdgeTurnBitmap"));
                            inverted = typed.Get("Inverted") is BoolValue bv && bv.Value;
                        }
                        var tc = new TerrainCollision(a.ObjectName.Text, td, quad, edge, inverted);
                        if (tc.IsValid) w.AddTerrain(a, tc);
                    }
                    catch (Exception) { }
                }
            }
        }

        static void TryAddStaticMesh(World w, ObjRef key, Package mp, ExportEntry me, bool defLine, bool defBox)
        {
            try
            {
                var m = Unreal.Formats.Levels.StaticMesh.Read(mp, me);
                BspModel col = null;
                if (m.CollisionModel > 0 && m.CollisionModel <= mp.Exports.Count && mp.Exports[m.CollisionModel - 1].ClassName == "Model")
                {
                    try { col = new BspModel(UModel.Read(mp, mp.Exports[m.CollisionModel - 1])); } catch (Exception) { col = null; }
                }
                bool line = m.Properties.GetBool("UseSimpleLineCollision", defLine);
                bool box = m.Properties.GetBool("UseSimpleBoxCollision", defBox);
                var smc = new StaticMeshCollision(key.Path, m, col, line, box);
                // H3.8: StaticMesh.Materials (native array of {Material, EnableCollision}: a compact count, then each
                // element's tagged properties) for KWPawn.TraceMaterial (footstep sounds).
                try
                {
                    var props = ObjectReader.ReadObject(mp, me, out _);
                    var t = props.Find("Materials");
                    if (t != null)
                    {
                        var r = props.ValueReader(t);
                        int n = r.Index();
                        var mats = new List<ObjRef>();
                        for (int i = 0; i < n && r.Remaining > 0; i++)
                        {
                            int mr = ObjectReader.ReadProperties(mp, r).GetObject("Material");
                            string p = mr == 0 ? null : Unreal.Formats.Levels.LevelMap.RefPathOf(mp, mr);
                            mats.Add(p == null ? ObjRef.None : new ObjRef(p));
                        }
                        smc.Materials = mats.ToArray();
                    }
                }
                catch (Exception) { }
                w.StaticMeshes[key] = smc;
            }
            catch (Exception) { /* unreadable mesh: the actor keeps its cylinder */ }
        }

        static int[] IntArray(PropertyValue v)
        {
            if (!(v is ArrayValue arr)) return null;
            var r = new int[arr.Items.Count];
            for (int i = 0; i < r.Length; i++) r[i] = arr.Items[i] is IntValue iv ? iv.Value : 0;
            return r;
        }

        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Level", "XLevel", "Region", "Touching", "Deleted", "Class", "Name", "Outer",
        };

        /// <summary>
        /// hp3content3: a UE2 map's navigation network. Each placed NavigationPoint's PathList (array of ReachSpec
        /// objects, exports of the map) is read into <see cref="World.Ue2PathLists"/>: Start/End as nav point object
        /// names, Distance, CollisionRadius/Height, reachFlags, MaxLandingVelocity, bPruned, bForced (tagged properties
        /// of each ReachSpec export). Unreadable specs are skipped.
        /// </summary>
        static void LoadUe2Paths(World w, ClassRegistry reg, Package pkg, Dictionary<int, Actor> byRef, List<(PlacedActor pa, Actor a, ScriptClass sc)> placed)
        {
            var rsClass = reg.FindClass("ReachSpec");
            if (rsClass == null) return;
            foreach (var (pa, a, sc) in placed)
            {
                if (!(a is NavigationPoint) || pa.Properties == null || sc == null) continue;
                DecodedProperty pathList = null;
                try { pathList = reg.Decode(pkg, pa.Properties, sc).Items.FirstOrDefault(dp => string.Equals(dp.Name, "PathList", StringComparison.OrdinalIgnoreCase)); }
                catch (Exception) { }
                if (!(pathList?.Value is ArrayValue av)) continue;
                var list = new List<Ue2ReachSpec>();
                foreach (var item in av.Items)
                {
                    if (!(item is ObjectValue ov) || ov.Ref <= 0 || ov.Ref > pkg.Exports.Count) continue;
                    try
                    {
                        var e = pkg.Exports[ov.Ref - 1];
                        var props = ObjectReader.ReadObject(pkg, e, out _);
                        var spec = new Ue2ReachSpec();
                        foreach (var dp in reg.Decode(pkg, props, rsClass).Items)
                        {
                            switch (dp.Name.ToLowerInvariant())
                            {
                                case "start": spec.Start = dp.Value is ObjectValue s && byRef.TryGetValue(s.Ref, out var sa) ? sa.ObjectName : Name.None; break;
                                case "end": spec.End = dp.Value is ObjectValue en && byRef.TryGetValue(en.Ref, out var ea) ? ea.ObjectName : Name.None; break;
                                case "distance": spec.Distance = I(dp.Value); break;
                                case "collisionradius": spec.CollisionRadius = I(dp.Value); break;
                                case "collisionheight": spec.CollisionHeight = I(dp.Value); break;
                                case "reachflags": spec.ReachFlags = I(dp.Value); break;
                                case "maxlandingvelocity": spec.MaxLandingVelocity = I(dp.Value); break;
                                case "bpruned": spec.bPruned = dp.Value is ByteValue b ? b.Value : (byte)I(dp.Value); break;
                                case "bforced": spec.bForced = dp.Value is BoolValue bf && bf.Value; break;
                            }
                        }
                        if (spec.Start.IsNone) spec.Start = a.ObjectName;
                        if (!spec.End.IsNone) list.Add(spec);
                    }
                    catch (Exception) { }
                }
                if (list.Count > 0) w.Ue2PathLists[a.ObjectName] = list;
            }
        }

        /// <summary>
        /// H3.5 (hp3dev7): UE2 inline subobjects. A placed actor's object property may reference a non-actor export of the
        /// map (an editinline "export" object, e.g. a ScriptedSequence's ScriptedAction list; ULevel loads them with their
        /// outer actor). Each such export is created once per load (its C# class through
        /// <see cref="ClassResolver.ResolveObject"/>), given its class defaults and its own properties, and shared by every
        /// reference, as UObjects are.
        /// </summary>
        sealed class Subobjects
        {
            public ClassRegistry Reg;
            public readonly Dictionary<int, object> ByRef = new Dictionary<int, object>();
        }

        static object LoadSubobject(int objRef, Type t, Package pkg, Dictionary<int, Actor> byRef, ClassResolver resolver, Subobjects sub)
        {
            if (sub == null || objRef <= 0 || objRef > pkg.Exports.Count) return Unset;
            if (sub.ByRef.TryGetValue(objRef, out var have)) return have != null && t.IsInstanceOfType(have) ? have : Unset;
            sub.ByRef[objRef] = null;   // a reference back to an object still being built stays unset
            var e = pkg.Exports[objRef - 1];
            var type = resolver.ResolveObject(e.ClassName, sub.Reg);
            if (type == null || !t.IsAssignableFrom(type)) return Unset;
            object o;
            try { o = Activator.CreateInstance(type); } catch (Exception) { return Unset; }
            var sc = sub.Reg.FindClass(e.ClassName);
            if (sc != null)
            {
                try
                {
                    var defs = sub.Reg.GetDefaults(sc);
                    foreach (var ep in defs.Effective) Apply(o, ep.Property, pkg, byRef, resolver, sub.Reg, true, sub);
                    var props = ObjectReader.ReadObject(pkg, e, out _);
                    var typed = sub.Reg.Decode(pkg, props, sc);
                    foreach (var dp in typed.Items) Apply(o, dp, pkg, byRef, resolver, sub.Reg, false, sub);
                }
                catch (Exception) { /* unreadable body: class defaults only */ }
            }
            sub.ByRef[objRef] = o;
            return o;
        }

        /// <summary>A non-actor game class (or a List of one) that a UE2 subobject reference can fill.</summary>
        static bool IsSubobjectType(Type t)
        {
            if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>)) t = t.GetGenericArguments()[0];
            return t.IsClass && t != typeof(string) && t != typeof(Type) && !typeof(Actor).IsAssignableFrom(t)
                && t.Namespace != null && t.Namespace.StartsWith("HP.Game.", StringComparison.Ordinal);
        }

        static void Apply(object a, DecodedProperty dp, Package pkg, Dictionary<int, Actor> byRef, ClassResolver resolver, ClassRegistry reg, bool isDefault, Subobjects sub = null)
        {
            if (dp?.Value == null || dp.Error != null || Skip.Contains(dp.Name)) return;
            // H3.8: UE2's float Actor.SoundRadius goes to the [Ue2] Ue2SoundRadius (HP.Sim's SoundRadius is UE1's byte).
            string name = dp.Name;
            if (pkg.Version >= World.UE2Version)
            {
                if (string.Equals(name, "SoundRadius", StringComparison.OrdinalIgnoreCase)) name = "Ue2SoundRadius";
                else if (string.Equals(name, "SoundOcclusion", StringComparison.OrdinalIgnoreCase)) name = "Ue2SoundOcclusion";
            }
            var f = FindField(a.GetType(), name, pkg.Version >= 79 && pkg.Version < World.UE2Version);
            // H3.5: a [NonSnapshot] field of a subobject class (e.g. ScriptedSequence.Actions) is filled from UE2 map data.
            if (f == null && sub != null && !isDefault) f = FindSubobjectField(a.GetType(), name);
            // H3.1b: [Ue2] fields only from UE2 packages (an HP1/HP2 map never assigns the UE2 engine layer).
            if (f != null && pkg.Version < World.UE2Version && f.IsDefined(typeof(Ue2Attribute), false)) return;
            if (f == null) return;
            try
            {
                if (dp.Value is ArrayValue av && pkg.Version >= World.UE2Version && f.FieldType.IsGenericType
                    && f.FieldType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    // H3.3 part 5 (UE2 only): dynamic arrays (ArrayProperty) into the port's List<T> fields — e.g.
                    // DementorEncounter.PuzzleInfos, Dispatcher-like event lists. Items that do not convert are skipped.
                    var et = f.FieldType.GetGenericArguments()[0];
                    var list = (System.Collections.IList)Activator.CreateInstance(f.FieldType);
                    foreach (var item in av.Items)
                    {
                        var v = Convert(item, et, pkg, byRef, resolver, isDefault, sub);
                        if (v != Unset) list.Add(v);
                        else if (et.IsValueType) list.Add(Activator.CreateInstance(et));
                        else list.Add(null);
                    }
                    f.SetValue(a, list);
                }
                else if (f.FieldType.IsArray)
                {
                    var arr = (Array)f.GetValue(a);
                    if (arr == null || dp.ArrayIndex >= arr.Length) return;
                    var v = Convert(dp.Value, f.FieldType.GetElementType(), pkg, byRef, resolver, isDefault, sub);
                    if (v != Unset) arr.SetValue(v, dp.ArrayIndex);
                }
                else if (dp.ArrayIndex == 0)
                {
                    var v = Convert(dp.Value, f.FieldType, pkg, byRef, resolver, isDefault, sub);
                    if (v != Unset) f.SetValue(a, v);
                }
            }
            catch (Exception) { /* type mismatch between data and port: keep the C# default */ }
        }

        static readonly object Unset = new object();

        static object Convert(PropertyValue v, Type t, Package pkg, Dictionary<int, Actor> byRef, ClassResolver resolver, bool isDefault, Subobjects sub = null)
        {
            switch (v)
            {
                case FloatValue fv:
                    if (t == typeof(float)) return fv.Value;
                    if (t == typeof(int)) return (int)fv.Value;
                    return Unset;
                case IntValue iv:
                    if (t == typeof(int)) return iv.Value;
                    if (t == typeof(float)) return (float)iv.Value;
                    return Unset;
                case ByteValue bv:
                    if (t == typeof(byte)) return bv.Value;
                    if (t.IsEnum)
                    {
                        // H3.0: UE2 enums are renumbered against HP.Sim's UE1 ones (EPhysics: UE2 8 = PHYS_MovingBrush, UE1
                        // 8 = PHYS_Interpolating; docs/specs/hp3-engine-diff.md Â§3), so UE2 values map by name; a name
                        // HP.Sim's enum lacks (PHYS_Ladder, PHYS_Karma, CT_Box …) is left at the default.
                        if (pkg.Version >= World.UE2Version)
                        {
                            if (bv.EnumName != null && Enum.TryParse(t, bv.EnumName, false, out object named)) return named;
                            // FB1126 T28: UE2's EDrawType keeps UE1's numbering and appends DT_StaticMesh 8, DT_DrawType 9,
                            // DT_Particle 10, DT_AntiPortal 11, DT_FluidSurface 12 — those keep their UE2 value (the
                            // presentation draws none of them as a sprite). Before, an AntiPortalActor (DT_AntiPortal,
                            // never drawn) stayed HP.Sim's DT_Sprite with S_Actor: the "gizmo" in the Express crate.
                            if (t == typeof(EDrawType)) return Enum.ToObject(t, bv.Value);
                            return Unset;
                        }
                        return Enum.ToObject(t, bv.Value);
                    }
                    if (t == typeof(int)) return (int)bv.Value;
                    return Unset;
                case BoolValue boolv:
                    return t == typeof(bool) ? (object)boolv.Value : Unset;
                case NameValue nv:
                    if (t == typeof(Name)) return (Name)nv.Value;
                    if (t == typeof(string)) return nv.Value;
                    return Unset;
                case StrValue sv:
                    return t == typeof(string) ? sv.Value : Unset;
                case ObjectValue ov:
                    if (t == typeof(ObjRef)) return ov.IsNone ? ObjRef.None : new ObjRef(ov.Path);
                    if (t == typeof(Type))
                    {
                        if (ov.IsNone) return null;
                        string n = ov.Path; int dot = n.LastIndexOf('.');
                        return resolver.Find(dot >= 0 ? n.Substring(dot + 1) : n) ?? Unset;
                    }
                    if (typeof(Actor).IsAssignableFrom(t))
                    {
                        if (ov.IsNone) return null;
                        if (isDefault || ov.Ref <= 0) return Unset;
                        return byRef.TryGetValue(ov.Ref, out var target) && t.IsInstanceOfType(target) ? target : Unset;
                    }
                    if (sub != null && !isDefault && IsSubobjectType(t))
                        return ov.IsNone ? null : LoadSubobject(ov.Ref, t, pkg, byRef, resolver, sub);
                    return Unset;
                case StructValue st:
                    if (t == typeof(Vector))
                        return new Vector(F(st.Get("X")), F(st.Get("Y")), F(st.Get("Z")));
                    if (t == typeof(Rotator))
                        return new Rotator(I(st.Get("Pitch")), I(st.Get("Yaw")), I(st.Get("Roll")));
                    if (t.IsValueType && !t.IsPrimitive && !t.IsEnum)
                    {
                        object boxed = Activator.CreateInstance(t);
                        foreach (var kv in st.Fields)
                        {
                            var sf = t.GetField(kv.Key, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase);
                            if (sf == null) continue;
                            var sv2 = Convert(kv.Value, sf.FieldType, pkg, byRef, resolver, isDefault, sub);
                            if (sv2 != Unset) sf.SetValue(boxed, sv2);
                        }
                        return boxed;
                    }
                    return Unset;
            }
            return Unset;
        }

        static float F(PropertyValue v) => v is FloatValue f ? f.Value : (v is IntValue i ? i.Value : 0f);
        static int I(PropertyValue v) => v is IntValue i ? i.Value : (v is FloatValue f ? (int)f.Value : 0);

        static readonly Dictionary<(Type, string, bool), FieldInfo> FieldCache = new Dictionary<(Type, string, bool), FieldInfo>();

        /// <summary>The field a property name maps to (most derived first). [KwV79] fields only for v79 packages (H2.1:
        /// HP2's SpecialEvent redeclares SoundRadius etc., which must not capture HP1's Actor.SoundRadius).</summary>
        static readonly Dictionary<(Type, string), FieldInfo> SubFieldCache = new Dictionary<(Type, string), FieldInfo>();

        /// <summary>H3.5: a field of a subobject type (non-actor game class or a List of one), [NonSnapshot] or not.</summary>
        static FieldInfo FindSubobjectField(Type t, string name)
        {
            lock (SubFieldCache)
            {
                if (SubFieldCache.TryGetValue((t, name), out var f)) return f;
                for (var c = t; c != null && f == null; c = c.BaseType)
                    f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                if (f != null && (f.IsInitOnly || !IsSubobjectType(f.FieldType))) f = null;
                SubFieldCache[(t, name)] = f;
                return f;
            }
        }

        static FieldInfo FindField(Type t, string name, bool v79)
        {
            lock (FieldCache)
            {
                if (FieldCache.TryGetValue((t, name, v79), out var f)) return f;
                for (var c = t; c != null && f == null; c = c.BaseType)
                {
                    f = c.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly | BindingFlags.IgnoreCase);
                    if (f != null && !v79 && f.IsDefined(typeof(KwV79Attribute), false)) f = null;
                }
                if (f != null && (f.GetCustomAttribute<NonSnapshotAttribute>() != null || f.IsInitOnly)) f = null;
                FieldCache[(t, name, v79)] = f;
                return f;
            }
        }
    }
}
