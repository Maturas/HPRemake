using System;
using System.Collections.Generic;

namespace Unreal.Formats.Meshes
{
    /// <summary>
    /// Bone maths for HP1/HP2 skeletal meshes.
    ///
    /// Conventions (FORMAT_SkeletalMesh.txt §5, verified numerically in §6 and by <see cref="BindPoseError"/>):
    /// * Stored orientations — RefSkeleton.Orientation AND every animation key — are the CONJUGATE of the bone's local
    ///   rotation, for every bone including the root. (ActorX/UT conjugate non-root bones only; with the root left
    ///   unconjugated HPModels.u skdevilplant2Mesh is off by 660 units.) The engine never conjugates explicitly: its
    ///   FCoords(FPlace) / "/=" composition in USkeletalMesh::GetFrame (Engine.dll!0x11dc00) is the inverse-rotation
    ///   form of the same maths.
    /// * Local real rotation Lq = conj(stored); Global_i = Global_parent ∘ (Lq_i, Position_i); the root's parent is itself.
    ///   UE2 (HP3) data differs for the root only: its stored quaternion is the real rotation (<see cref="BindBone"/>).
    /// * Skinning (GetFrame Engine.dll!0x11dc00): P = Σ_k w_k · (Global_b(k) · LocalPoints[k]), w = BoneWeight/65535.
    ///   Meshes with exactly one bone transform LocalPoints[i] directly, ignoring weights/point indices.
    /// All values here are in RAW mesh space (Z up, facing +X, right-handed); see <see cref="MeshSpace"/>.
    /// </summary>
    public static class SkeletalPose
    {
        /// <summary>Bind pose as local REAL transforms (rotation = conj(stored Orientation); UE2 root: see <see cref="BindBone"/>).</summary>
        public static BoneTransform[] BindLocal(SkeletalMesh mesh)
        {
            var res = new BoneTransform[mesh.RefSkeleton.Length];
            for (int i = 0; i < res.Length; i++) res[i] = BindBone(mesh, i);
            return res;
        }

        /// <summary>
        /// UE2 (HP3) skeletal mesh: the ROOT bone's stored quaternion — RefSkeleton and MeshAnimation key alike — is its
        /// real rotation; every other bone is stored conjugated as in KW-UE1 (FB1126 T24, hp3crates).
        /// Evidence: UE2 files carry no LocalPoints. The engine skins the mesh-space vertices with
        /// bone(t) · RefBasesInverse, building RefBasesInverse at run time from the RefSkeleton with the same per-bone
        /// maths as the animated pose (USkeletalMeshInstance::GetFrame HP3 Engine.dll!0x104f63d0: one quat→FCoords
        /// helper !0x104e2460 for the reference bases, PivotInverse stored per bone, and !0x104c7460 for the animated
        /// bones), so the reference root convention cannot be read from the bind pose — only from animation.
        /// HProps.CratesFalling 'Tumble' decides it: with the root real = stored (rest root rotated 159°), both crates end
        /// lying flat on the floor, end to end, at the BlockingVolumes the level designer placed for them, never below the
        /// floor during the fall; with the root conjugated (the H3.3 rule, and FB1126 T18's relative-key rule) the top crate
        /// ends 130–145 UU below the floor and both crates tilted. Meshes whose rest root is the identity (BlackDog, the
        /// heroes) are unchanged; a mesh rotated at rest (gargoyle, Buckbeak, Spider) keeps its rest facing while animating
        /// (root keys equal the rest root), the T18 symptom.
        /// </summary>
        public static BoneTransform BindBone(SkeletalMesh mesh, int i)
        {
            var b = mesh.RefSkeleton[i];
            return i == 0 && IsUe2(mesh) ? new BoneTransform(b.Orientation, b.Position) : FromStored(b.Orientation, b.Position);
        }

        /// <summary>UE2 (HP3) skeletal data: root orientations stored as the real rotation (<see cref="BindBone"/>).</summary>
        public static bool IsUe2(SkeletalMesh mesh) => mesh != null && mesh.PackageVersion >= 100;

        /// <summary>Stored (conjugated) orientation + position → real local transform.</summary>
        public static BoneTransform FromStored(Quat stored, Vec3 position) => new BoneTransform(stored.Conjugate, position);

        /// <summary>Composes local transforms into mesh space (parents precede children; the root's parent is itself).</summary>
        public static BoneTransform[] ToGlobal(SkeletalMesh mesh, BoneTransform[] local)
        {
            var g = new BoneTransform[local.Length];
            for (int i = 0; i < local.Length; i++)
            {
                int p = mesh.RefSkeleton[i].ParentIndex;
                if (i == 0 || p == i || p < 0 || p >= i) g[i] = local[i];
                else g[i] = g[p] * local[i];
            }
            return g;
        }

        public static BoneTransform[] BindGlobal(SkeletalMesh mesh) => ToGlobal(mesh, BindLocal(mesh));

        /// <summary>
        /// Root motion as drawn (FB1119 L67): for an actor playing a sequence with RootBone 'move' (actor flag 0x20 at
        /// AActor+0x28, Actor.bAnimMove), USkeletalMesh::ApplyAnim (HP1 Engine.dll!0x1041b710, HP2 !0x1042a520) takes
        /// the root's sampled position only for the root-motion delta and then replaces it with RefSkeleton[0].Position
        /// (the FMeshBone at +0x1c8, position at +0x18) before the tween blend — the root keeps its rotation but stays at
        /// its reference position, because the actor itself was moved by the delta. Pins <paramref name="local"/>[0].
        /// </summary>
        public static void PinRootToReference(SkeletalMesh mesh, BoneTransform[] local)
        {
            if (mesh == null || local == null || local.Length == 0 || mesh.RefSkeleton.Length == 0) return;
            var r = local[0];
            local[0] = new BoneTransform(r.Rotation, mesh.RefSkeleton[0].Position);
        }

        /// <summary>Skinned vertex positions (one per Point) for global bone transforms (GetFrame Engine.dll!0x11dc00).</summary>
        public static Vec3[] Skin(SkeletalMesh mesh, BoneTransform[] global)
        {
            var outp = new Vec3[mesh.Points.Length];
            if (mesh.BoneWeightIdx.Length == 1)
            {
                // GetFrame single-bone branch: LocalPoints[i] → point i, no weights.
                int n = Math.Min(mesh.BoneWeightIdx[0].Number, outp.Length);
                for (int i = 0; i < n && i < mesh.LocalPoints.Length; i++) outp[i] = global[0].TransformPoint(mesh.LocalPoints[i]);
                return outp;
            }
            for (int b = 0; b < mesh.BoneWeightIdx.Length && b < global.Length; b++)
            {
                var bi = mesh.BoneWeightIdx[b];
                var gb = global[b];
                for (int k = bi.WeightIndex; k < bi.WeightIndex + bi.Number; k++)
                {
                    var inf = mesh.BoneWeights[k];
                    if (inf.PointIndex >= outp.Length) continue; // GetFrame skips points beyond the frame (Engine.dll!0x11dc00)
                    float w = inf.BoneWeight * 1.5259022e-05f;
                    outp[inf.PointIndex] += gb.TransformPoint(mesh.LocalPoints[k]) * w;
                }
            }
            return outp;
        }

        /// <summary>
        /// Rebuilds the bind-pose vertices from RefSkeleton + LocalPoints + weights and returns the largest distance to
        /// the stored Points (reference: max 0.016 over all HP1 meshes, Harry 0.001). Evaluated in double precision so
        /// the result measures the data, not float round-off of a 13-deep bone chain (the float path in
        /// <see cref="Skin"/> adds up to ~0.004 on the largest meshes).
        /// </summary>
        public static float BindPoseError(SkeletalMesh mesh, out int worstPoint)
        {
            int nb = mesh.RefSkeleton.Length;
            var gq = new double[nb, 4];
            var gt = new double[nb, 3];
            for (int i = 0; i < nb; i++)
            {
                var bone = mesh.RefSkeleton[i];
                // local real rotation = conj(stored), normalised in double (UE2 root: stored, BindBone)
                double cs = i == 0 && IsUe2(mesh) ? 1 : -1;
                double qx = cs * bone.Orientation.X, qy = cs * bone.Orientation.Y, qz = cs * bone.Orientation.Z, qw = bone.Orientation.W;
                double l = Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                if (l > 0) { qx /= l; qy /= l; qz /= l; qw /= l; }
                double tx = bone.Position.X, ty = bone.Position.Y, tz = bone.Position.Z;
                int p = bone.ParentIndex;
                if (i == 0 || p == i || p < 0 || p >= i)
                {
                    gq[i, 0] = qx; gq[i, 1] = qy; gq[i, 2] = qz; gq[i, 3] = qw;
                    gt[i, 0] = tx; gt[i, 1] = ty; gt[i, 2] = tz;
                    continue;
                }
                double ax = gq[p, 0], ay = gq[p, 1], az = gq[p, 2], aw = gq[p, 3];
                RotateD(ax, ay, az, aw, tx, ty, tz, out double rx, out double ry, out double rz);
                gt[i, 0] = gt[p, 0] + rx; gt[i, 1] = gt[p, 1] + ry; gt[i, 2] = gt[p, 2] + rz;
                gq[i, 0] = aw * qx + ax * qw + ay * qz - az * qy;
                gq[i, 1] = aw * qy - ax * qz + ay * qw + az * qx;
                gq[i, 2] = aw * qz + ax * qy - ay * qx + az * qw;
                gq[i, 3] = aw * qw - ax * qx - ay * qy - az * qz;
            }
            int np = mesh.Points.Length;
            var acc = new double[np, 3];
            void Add(int bone, Vec3 lp, int point, double w)
            {
                RotateD(gq[bone, 0], gq[bone, 1], gq[bone, 2], gq[bone, 3], lp.X, lp.Y, lp.Z, out double x, out double y, out double z);
                acc[point, 0] += w * (x + gt[bone, 0]);
                acc[point, 1] += w * (y + gt[bone, 1]);
                acc[point, 2] += w * (z + gt[bone, 2]);
            }
            if (mesh.BoneWeightIdx.Length == 1)
            {
                int n = Math.Min(mesh.BoneWeightIdx[0].Number, np);
                for (int i = 0; i < n && i < mesh.LocalPoints.Length; i++) Add(0, mesh.LocalPoints[i], i, 1.0);
            }
            else
            {
                for (int b = 0; b < mesh.BoneWeightIdx.Length && b < nb; b++)
                {
                    var bi = mesh.BoneWeightIdx[b];
                    for (int k = bi.WeightIndex; k < bi.WeightIndex + bi.Number; k++)
                        if (mesh.BoneWeights[k].PointIndex < np) Add(b, mesh.LocalPoints[k], mesh.BoneWeights[k].PointIndex, mesh.BoneWeights[k].BoneWeight / 65535.0);
                }
            }
            double max = 0;
            worstPoint = -1;
            for (int i = 0; i < np; i++)
            {
                double dx = acc[i, 0] - mesh.Points[i].X, dy = acc[i, 1] - mesh.Points[i].Y, dz = acc[i, 2] - mesh.Points[i].Z;
                double d = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (d > max) { max = d; worstPoint = i; }
            }
            return (float)max;
        }

        static void RotateD(double qx, double qy, double qz, double qw, double vx, double vy, double vz, out double x, out double y, out double z)
        {
            double tx = 2 * (qy * vz - qz * vy), ty = 2 * (qz * vx - qx * vz), tz = 2 * (qx * vy - qy * vx);
            x = vx + qw * tx + (qy * tz - qz * ty);
            y = vy + qw * ty + (qz * tx - qx * tz);
            z = vz + qw * tz + (qx * ty - qy * tx);
        }

        public static float BindPoseError(SkeletalMesh mesh) => BindPoseError(mesh, out _);

        /// <summary>
        /// Samples one track at <paramref name="time"/> seconds the way USkeletalMesh::ApplyAnim (Engine.dll!0x11b710) does,
        /// returning the STORED (conjugated) orientation and the position:
        /// * 1 key: key 0 (FQuat(x,y,z) rebuilds w, Core.dll!0x20300).
        /// * otherwise walk keys k = 1.. accumulating next = delta[k]·TimeScale + acc while time ≥ next; if time equals
        ///   the reached key time exactly, that key is used; past the last key the segment interpolates from the last key
        ///   back to key 0 ending at <paramref name="trackTime"/> (the engine's loop wrap);
        ///   rotation = SlerpQuat(prev, next, α) (Core.dll!0x4f590), position = lerp (Engine.dll!0x11f270) or pos[0] if the
        ///   track has a single position key, α = (time − tPrev)/(tNext − tPrev).
        /// The caller supplies time = min(AnimFrame, 1) × TrackTime (ApplyAnim: fStack_58).
        /// </summary>
        public static void SampleTrack(AnalogTrack t, float trackTime, float time, out Quat stored, out Vec3 position)
        {
            int n = t.NumKeys;
            if (n <= 1 || t.KeyQuat.Length < n)
            {
                stored = t.KeyQuat.Length > 0 ? t.KeyQuat[0] : Quat.Identity;
                position = t.KeyPos.Length > 0 ? t.KeyPos[0] : Vec3.Zero;
                return;
            }
            float acc = 0f, next = 0f;
            int k = 1;
            do
            {
                next = t.KeyTime[k];
                if (time < next) break;
                k++;
                acc = next;
            } while (k < n);
            int prev = k - 1;
            if (acc == time)
            {
                stored = t.KeyQuat[prev];
                position = PosKey(t, prev);
                return;
            }
            if (k >= n)
            {
                k = 0;
                next = trackTime;
                prev = n - 1;
            }
            if (prev == k)
            {
                stored = t.KeyQuat[prev];
                position = PosKey(t, prev);
                return;
            }
            float alpha = (time - acc) / (next - acc);
            stored = Quat.Slerp(t.KeyQuat[prev], t.KeyQuat[k], alpha);
            position = t.KeyPos.Length == 1 ? t.KeyPos[0] : Vec3.Lerp(PosKey(t, prev), PosKey(t, k), alpha);
        }

        static Vec3 PosKey(AnalogTrack t, int k) =>
            t.KeyPos.Length == 0 ? Vec3.Zero : t.KeyPos.Length == 1 ? t.KeyPos[0] : t.KeyPos[Math.Min(k, t.KeyPos.Length - 1)];
    }

    /// <summary>
    /// Binds an <see cref="Animation"/> to a <see cref="SkeletalMesh"/> and evaluates poses like
    /// USkeletalMesh::ApplyAnim (Engine.dll!0x11b710):
    /// * mesh bone i ↔ animation track j where RefBones[j].Name == RefSkeleton[i].Name (FName compare, case-insensitive),
    ///   j &lt; AnimTracks.Num; MotionChunk.BoneIndices is not consulted. Unmatched mesh bones keep their RefSkeleton
    ///   pose (the engine logs "Warning: missing bone animation link").
    /// * if mesh bone 0 maps to an animation bone that has parents, the parents' sampled transforms are composed into
    ///   it (the 'iStack_4c == 0' parent walk). Not exercised by matching skeletons (root ↔ root).
    /// Not ported (engine/actor state, later milestones): tweening between sequences (blend 1 − actor+0x60), animation
    /// channels (partial skeleton, actor+0x64), and root-motion extraction (actor flag 0x20: the root keeps its
    /// RefSkeleton position and the key delta is accumulated as movement — the caller pins the root with
    /// <see cref="SkeletalPose.PinRootToReference"/>; the delta is HP.Sim Actor.ApplyRootMotion).
    /// Uncertain: the engine builds the bone map once per animation pointer, from the sequence playing at that moment;
    /// here it is built per sequence (identical whenever every move has a track per RefBone, as in HP1).
    /// </summary>
    public sealed class PoseEvaluator
    {
        public SkeletalMesh Mesh { get; }
        public Animation Animation { get; }
        /// <summary>Per mesh bone: the animation bone (track) index with the same name, or -1.</summary>
        public int[] AnimBoneOfMeshBone { get; }
        /// <summary>Mesh bones with no animation bone of the same name.</summary>
        public IReadOnlyList<string> UnmatchedBones => _unmatched;

        readonly List<string> _unmatched = new List<string>();

        public PoseEvaluator(SkeletalMesh mesh, Animation anim) : this(mesh, anim, null) { }

        /// <summary>
        /// <paramref name="alias"/> (optional; HP2-models option, not the original): a mesh bone with no animation bone of
        /// its own name is matched by alias(name) == alias(animation bone name) — e.g. HP2's "bip01 X" and HP1 Hagrid's
        /// "Bip02 X" (3ds Max Biped names differing only by the rig prefix).
        /// </summary>
        public PoseEvaluator(SkeletalMesh mesh, Animation anim, Func<string, string> alias)
        {
            Mesh = mesh ?? throw new ArgumentNullException(nameof(mesh));
            Animation = anim ?? throw new ArgumentNullException(nameof(anim));
            AnimBoneOfMeshBone = new int[mesh.RefSkeleton.Length];
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int j = 0; j < anim.RefBones.Length; j++)
                if (!byName.ContainsKey(anim.RefBones[j].Name)) byName[anim.RefBones[j].Name] = j;
            Dictionary<string, int> byAlias = null;
            if (alias != null)
            {
                byAlias = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int j = 0; j < anim.RefBones.Length; j++)
                {
                    var a = alias(anim.RefBones[j].Name);
                    if (a != null && !byAlias.ContainsKey(a)) byAlias[a] = j;
                }
            }
            for (int i = 0; i < mesh.RefSkeleton.Length; i++)
            {
                AnimBoneOfMeshBone[i] = byName.TryGetValue(mesh.RefSkeleton[i].Name, out int j) ? j : -1;
                if (AnimBoneOfMeshBone[i] < 0 && byAlias != null)
                {
                    var a = alias(mesh.RefSkeleton[i].Name);
                    if (a != null && byAlias.TryGetValue(a, out int ja)) AnimBoneOfMeshBone[i] = ja;
                }
                if (AnimBoneOfMeshBone[i] < 0) _unmatched.Add(mesh.RefSkeleton[i].Name);
            }
        }

        /// <summary>Track driving a mesh bone in a sequence, or null.</summary>
        public AnalogTrack TrackFor(int seq, int meshBone)
        {
            int j = AnimBoneOfMeshBone[meshBone];
            var tracks = Animation.Moves[seq].AnimTracks;
            return j >= 0 && j < tracks.Length ? tracks[j] : null;
        }

        /// <summary>Number of animation bones composed into mesh bone 0 (0 when the root maps to an animation root).</summary>
        public int RootChainLength(int seq)
        {
            int j = AnimBoneOfMeshBone.Length > 0 ? AnimBoneOfMeshBone[0] : -1;
            int n = 0;
            var tracks = Animation.Moves[seq].AnimTracks;
            if (j < 0 || j >= tracks.Length) return 0;
            for (int guard = 0; guard < 256; guard++)
            {
                int p = Animation.RefBones[j].ParentIndex;
                if (p == j || p < 0 || p >= tracks.Length) break;
                n++;
                j = p;
            }
            return n;
        }

        /// <summary>Local real transforms of every mesh bone at <paramref name="time"/> seconds into sequence <paramref name="seq"/>.</summary>
        public BoneTransform[] SampleLocal(int seq, float time)
        {
            var res = new BoneTransform[Mesh.RefSkeleton.Length];
            for (int i = 0; i < res.Length; i++) res[i] = SampleBoneLocal(seq, i, time);
            return res;
        }

        /// <summary>Local real transform of one mesh bone (RefSkeleton pose when no track drives it).</summary>
        public BoneTransform SampleBoneLocal(int seq, int bone, float time)
        {
            var move = Animation.Moves[seq];
            var tracks = move.AnimTracks;
            int j = AnimBoneOfMeshBone[bone];
            if (j < 0 || j >= tracks.Length)
                return SkeletalPose.BindBone(Mesh, bone);
            SkeletalPose.SampleTrack(tracks[j], move.TrackTime, time, out var q, out var p);
            if (bone == 0)
            {
                // ApplyAnim root parent walk (bone 0 only): stored' = -(child * parent) — the same rotation as
                // conj(Lparent * Lchild) — and position' = parent.Position + rotate(conj(parent stored), position).
                // The position half follows the verified conjugate convention; the engine's FCoords(FPlace) axis
                // construction itself was not decoded (uncertain, and unused by HP1 data where roots map to roots).
                for (int guard = 0; guard < 256; guard++)
                {
                    int par = Animation.RefBones[j].ParentIndex;
                    if (par == j || par < 0 || par >= tracks.Length) break;
                    SkeletalPose.SampleTrack(tracks[par], move.TrackTime, time, out var pq, out var pp);
                    p = pp + pq.Conjugate.Rotate(p);
                    q = -(q * pq);
                    j = par;
                }
                // UE2 (HP3): the root key is the real rotation, like the UE2 RefSkeleton root (SkeletalPose.BindBone, FB1126
                // T24). H3.3 found the key half (BlackDog 'Sitting', rest root = identity: conjugated, the nose tips into
                // the ground); FB1126 T18's relative rule conj(R)·conj(R)·key (gargoyle turned 180°) is superseded — the
                // T18 turn came from the bind root being conjugated while the keys were not.
                if (Ue2RootKeys) return new BoneTransform(q, p);
            }
            return SkeletalPose.FromStored(q, p);
        }

        /// <summary>UE2 (HP3) animation: root keys are not conjugated (see <see cref="SkeletalPose.BindBone"/>).</summary>
        public bool Ue2RootKeys => SkeletalPose.IsUe2(Mesh);

        /// <summary>Tracks whose keys influence a mesh bone in a sequence (the bone's own track plus, for bone 0, the parent walk).</summary>
        public List<AnalogTrack> TracksAffecting(int seq, int bone)
        {
            var list = new List<AnalogTrack>();
            var tracks = Animation.Moves[seq].AnimTracks;
            int j = AnimBoneOfMeshBone[bone];
            if (j < 0 || j >= tracks.Length) return list;
            list.Add(tracks[j]);
            if (bone != 0) return list;
            for (int guard = 0; guard < 256; guard++)
            {
                int par = Animation.RefBones[j].ParentIndex;
                if (par == j || par < 0 || par >= tracks.Length) break;
                list.Add(tracks[par]);
                j = par;
            }
            return list;
        }

        /// <summary>Samples at a fraction of the sequence (the engine's AnimFrame, clamped to ≤ 1) × TrackTime.</summary>
        public BoneTransform[] SampleLocalAtFraction(int seq, float animFrame) =>
            SampleLocal(seq, Math.Min(animFrame, 1f) * Animation.Moves[seq].TrackTime);

        public BoneTransform[] SampleGlobal(int seq, float time) => SkeletalPose.ToGlobal(Mesh, SampleLocal(seq, time));

        /// <summary>Distinct key times (seconds) of all tracks that drive mesh bones in a sequence, plus TrackTime.</summary>
        public float[] KeyTimes(int seq)
        {
            var set = new SortedSet<float>();
            for (int i = 0; i < Mesh.RefSkeleton.Length; i++)
            {
                var t = TrackFor(seq, i);
                if (t != null) foreach (var k in t.KeyTime) set.Add(k);
            }
            set.Add(0f);
            set.Add(Animation.Moves[seq].TrackTime);
            var a = new float[set.Count];
            set.CopyTo(a);
            return a;
        }
    }
}
