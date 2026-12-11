using System;
using System.Collections.Generic;
using Unreal.Formats.Meshes;
using UnityEngine;
using UMesh = Unreal.Formats.Meshes.Mesh;

namespace HPRemake.Content
{
    /// <summary>
    /// Drives a mesh instance from the original animation data (handover §4.3: our own animator, not Unity's).
    /// Skeletal: bone Transforms from <see cref="PoseEvaluator"/> (sampling rule of USkeletalMesh::ApplyAnim,
    /// Engine.dll!0x11b710). LodMesh: vertex frames lerped on the CPU (frame = StartFrame + AnimFrame × NumFrames).
    /// Time runs in sequence seconds: TrackTime = NumFrames / Rate, looping. Presentation only — the M2 simulation
    /// owns AnimFrame and notifies; this component will then just read it.
    /// </summary>
    public sealed class UnrealAnimator : MonoBehaviour
    {
        public MeshAsset Asset { get; private set; }
        public Transform[] Bones { get; private set; }
        public SkinnedMeshRenderer SkinnedRenderer { get; private set; }

        /// <summary>Current sequence index (-1 = reference/bind pose).</summary>
        public int Sequence = -1;
        /// <summary>Seconds into the sequence.</summary>
        public float Time;
        /// <summary>Playback rate multiplier (1 = the sequence's own Rate).</summary>
        public float Rate = 1f;
        public bool Playing = true;
        public bool Loop = true;
        /// <summary>
        /// The actor plays its sequence with RootBone 'move' (Actor.bAnimMove): the root bone is drawn at its reference
        /// position, as USkeletalMesh::ApplyAnim does under actor flag 0x20 (<see cref="SkeletalPose.PinRootToReference"/>;
        /// the simulation already moved the actor by the root's motion). FB1119 L67.
        /// </summary>
        public bool LockRoot;

        // Not the original (experimental option "HP2 character models" in HP1; docs/specs/hp2-models-in-hp1.md §10).
        /// <summary>
        /// **Not the original (HP2-models option):** a second animation evaluated on this mesh's skeleton (bones matched by
        /// name, as <see cref="PoseEvaluator"/> always does) — HP2's Harry animations on HP2's Ron/Hermione/student meshes
        /// for sequences their own sets lack (jump, climb). HP2 itself shares one set this way: HPModels.skGoyleMesh is
        /// linked to skHarryAnims. Used while <see cref="AltSequence"/> ≥ 0.
        /// </summary>
        public PoseEvaluator AltEvaluator;
        /// <summary>Sequence of <see cref="AltEvaluator"/> drawn instead of <see cref="Sequence"/> (−1: none).</summary>
        public int AltSequence = -1;
        bool UsingAlt => AltEvaluator != null && AltSequence >= 0 && AltSequence < AltEvaluator.Animation.Moves.Length;

        /// <summary>
        /// **Not the original (HP2-models option):** <see cref="CrossFade"/> keeps the last base pose and blends from it to
        /// the new sequence (HP2 tweens 0.1–0.25 s between its anims; the HP1 sim's own tween is not drawn on HP2 sets).
        /// Off (no copy, no blend) unless <see cref="KeepPose"/> is set — only HP2-model visuals set it.
        /// </summary>
        public bool KeepPose;
        BoneTransform[] _lastPose, _blendFrom;
        float _blendStart, _blendLength;

        /// <summary>FB1210 D2: the <see cref="CrossFade"/> weight set by the caller each frame (0..1, linear; the HP3
        /// simulation's TweenAlpha); below 0 the blend runs by time, smoothstepped (HP2 models).</summary>
        public float CrossFadeWeight = -1f;

        /// <summary>A <see cref="CrossFade"/> blend is running (tests, logs).</summary>
        public bool CrossFading => KeepPose && _blendFrom != null && _blendLength > 0f;

        /// <summary>Blends from the pose drawn last to whatever is drawn next over <paramref name="seconds"/> (KeepPose only).</summary>
        public void CrossFade(float seconds)
        {
            if (!KeepPose || _lastPose == null || seconds <= 0f) return;
            if (_blendFrom == null || _blendFrom.Length != _lastPose.Length) _blendFrom = new BoneTransform[_lastPose.Length];
            Array.Copy(_lastPose, _blendFrom, _lastPose.Length);
            _blendStart = UnityEngine.Time.time;
            _blendLength = seconds;
        }

        UnityEngine.Mesh _vertexMesh;
        Vector3[] _frameA, _frameB, _out;

        internal void Init(MeshAsset asset, Transform[] bones, SkinnedMeshRenderer smr, UnityEngine.Mesh vertexMesh)
        {
            Asset = asset;
            AnimAsset = asset;
            Bones = bones;
            SkinnedRenderer = smr;
            _vertexMesh = vertexMesh;
        }

        /// <summary>The mesh whose animation set drives this instance: <see cref="Asset"/> itself, or another skeletal mesh
        /// of the same skeleton family (<see cref="UseAnimationOf"/>). Sequence indices refer to it.</summary>
        public MeshAsset AnimAsset { get; private set; }

        // Not the original (HP2 co-op, owner feedback L55): this mesh bone → the animation mesh's bone of the same name.
        int[] _boneMap;
        BoneTransform[] _ownBind, _animBind;
        int _rootBone = -1;

        /// <summary>
        /// **Not the original (HP2 co-op, owner feedback L55, 2026-11-14):** drives this skeletal mesh with another mesh's
        /// animation set, bones matched by name (both 3ds Max Biped rigs, "bip01 …"). Rotations come from the animation;
        /// translations stay this mesh's bind pose (its own proportions), except the root bone, which moves by the
        /// animation's offset from its own bind pose. Bones the animation mesh lacks keep their bind pose. Used for HP2's
        /// co-op Ron/Hermione (HPModels.skGenMaleAnims / skGenFemaleAnims have no jump, fall, aim or cast-aim and another
        /// run) so they move as Harry does. False (nothing changed) when either mesh is not skeletal or has no animation.
        /// </summary>
        public bool UseAnimationOf(MeshAsset anim)
        {
            if (Asset == null || anim == null || !Asset.Data.IsSkeletal || !anim.Data.IsSkeletal || anim.Data.Evaluator == null) return false;
            if (ReferenceEquals(anim, Asset)) { AnimAsset = Asset; _boneMap = null; return true; }
            var own = Asset.Data.Skeletal.RefSkeleton;
            var src = anim.Data.Skeletal.RefSkeleton;
            var map = new int[own.Length];
            int matched = 0;
            for (int b = 0; b < own.Length; b++)
            {
                map[b] = -1;
                for (int j = 0; j < src.Length; j++)
                    if (string.Equals(own[b].Name, src[j].Name, StringComparison.OrdinalIgnoreCase)) { map[b] = j; matched++; break; }
            }
            if (matched == 0) return false;
            _boneMap = map;
            _ownBind = SkeletalPose.BindLocal(Asset.Data.Skeletal);
            _animBind = SkeletalPose.BindLocal(anim.Data.Skeletal);
            _rootBone = 0;
            AnimAsset = anim;
            Sequence = -1;
            _channels.Clear();
            return true;
        }

        /// <summary>The local transform of this mesh's bone <paramref name="b"/> at (seq, t) through the bone map.</summary>
        BoneTransform SampleMapped(PoseEvaluator ev, int seq, int b, float t)
        {
            int m = _boneMap[b];
            if (m < 0) return _ownBind[b];
            var a = ev.SampleBoneLocal(seq, m, t);
            var r = new BoneTransform { Rotation = a.Rotation, Translation = _ownBind[b].Translation };
            if (b == _rootBone) r.Translation = _ownBind[b].Translation + (a.Translation - _animBind[m].Translation);
            return r;
        }

        /// <summary>Sequence length in seconds (NumFrames / Rate; MotionChunk.TrackTime for skeletal data).</summary>
        public float Length
        {
            get
            {
                if (UsingAlt) return AltEvaluator.Animation.Moves[AltSequence].TrackTime;
                var A = AnimAsset;
                if (A == null || Sequence < 0 || Sequence >= A.SequenceCount) return 0;
                var s = A.Sequence(Sequence);
                if (A.Data.IsSkeletal && A.Data.Animation != null && Sequence < A.Data.Animation.Moves.Length)
                    return A.Data.Animation.Moves[Sequence].TrackTime;
                return s.Rate > 0 ? s.NumFrames / s.Rate : 0;
            }
        }

        public string SequenceName => UsingAlt ? "alt:" + AltEvaluator.Animation.AnimSeqs[AltSequence].Name
            : AnimAsset != null && Sequence >= 0 && Sequence < AnimAsset.SequenceCount ? AnimAsset.Sequence(Sequence).Name : null;

        /// <summary>Plays a sequence by name; returns false (and keeps the current one) when the mesh has none of that name.</summary>
        public bool Play(string name, bool loop = true)
        {
            int i = AnimAsset?.SequenceIndex(name) ?? -1;
            if (i < 0) return false;
            Play(i, loop);
            return true;
        }

        public void Play(int sequence, bool loop = true)
        {
            Sequence = sequence;
            AltSequence = -1;
            Time = 0;
            Loop = loop;
            Playing = true;
            Apply();
        }

        void Update()
        {
            if (!Playing || Asset == null || Sequence < 0) return;
            float len = Length;
            Time += UnityEngine.Time.deltaTime * Rate;
            if (len > 0)
            {
                if (Loop) Time = Mathf.Repeat(Time, len);
                else if (Time > len) { Time = len; Playing = false; }
            }
            Apply();
        }

        /// <summary>Poses the instance at <see cref="Sequence"/>/<see cref="Time"/> (call directly when not playing, e.g. the tour).</summary>
        public void Apply()
        {
            if (Asset == null) return;
            if (Asset.Data.IsSkeletal) ApplySkeletal();
            else ApplyVertex();
        }

        void ApplySkeletal()
        {
            var sk = Asset.Data.Skeletal;
            BoneTransform[] local;
            if (_boneMap != null) { ApplyMapped(sk); return; }
            var ev = Asset.Data.Evaluator;
            if (UsingAlt) local = AltEvaluator.SampleLocal(AltSequence, Mathf.Clamp(Time, 0, Length));
            else if (ev == null || Sequence < 0 || Sequence >= ev.Animation.Moves.Length) local = SkeletalPose.BindLocal(sk);
            else local = ev.SampleLocal(Sequence, Mathf.Clamp(Time, 0, Length));
            if (LockRoot) SkeletalPose.PinRootToReference(sk, local);
            if (KeepPose)
            {
                if (_blendFrom != null && _blendLength > 0f)
                {
                    bool driven = CrossFadeWeight >= 0f;
                    float w = driven ? CrossFadeWeight : (UnityEngine.Time.time - _blendStart) / _blendLength;
                    if (w >= 1f || w < 0f || _blendFrom.Length != local.Length) _blendLength = 0f;
                    else
                    {
                        if (!driven) w = w * w * (3f - 2f * w);
                        local = (BoneTransform[])local.Clone();
                        for (int b = 0; b < local.Length; b++)
                            local[b] = new BoneTransform(Quat.Slerp(_blendFrom[b].Rotation, local[b].Rotation, w),
                                                         _blendFrom[b].Translation + (local[b].Translation - _blendFrom[b].Translation) * w);
                    }
                }
                if (_lastPose == null || _lastPose.Length != local.Length) _lastPose = new BoneTransform[local.Length];
                Array.Copy(local, _lastPose, local.Length);
            }
            // KW animation channels (Engine.AnimChannel, AT_Replace): a channel's sequence replaces the bones from its
            // root bone down (Fluffy's three heads over the body's animation).
            if (_channels.Count > 0)
                foreach (var c in _channels.Values)
                {
                    var cev = c.Evaluator ?? ev;
                    if (cev == null || c.Sequence < 0 || c.Sequence >= cev.Animation.Moves.Length || c.Root < 0) continue;
                    float t = Mathf.Clamp01(c.Frame) * cev.Animation.Moves[c.Sequence].TrackTime;
                    if (c.RotationOnly && (_bindLocal == null || _bindLocal.Length != local.Length)) _bindLocal = SkeletalPose.BindLocal(sk);
                    for (int b = 0; b < local.Length; b++)
                        if (InSubtree(sk, b, c.Root))
                        {
                            var smp = cev.SampleBoneLocal(c.Sequence, b, t);
                            local[b] = c.RotationOnly ? new BoneTransform(smp.Rotation, _bindLocal[b].Translation) : smp;
                        }
                }
            ApplyBlends(sk, ev, local);
            ApplyBoneTurns(sk, local);
            for (int b = 0; b < Bones.Length && b < local.Length; b++)
            {
                Bones[b].localPosition = UnrealSpace.SkeletalToUnity(local[b].Translation, Asset.Data.IsUe2);
                Bones[b].localRotation = UnrealSpace.SkeletalToUnity(local[b].Rotation, Asset.Data.IsUe2);
            }
        }

        /// <summary><see cref="ApplySkeletal"/> with another mesh's animation (<see cref="UseAnimationOf"/>).</summary>
        void ApplyMapped(Unreal.Formats.Meshes.SkeletalMesh sk)
        {
            var ev = AnimAsset.Data.Evaluator;
            var local = new BoneTransform[sk.RefSkeleton.Length];
            bool seqOk = Sequence >= 0 && Sequence < ev.Animation.Moves.Length;
            float t = Mathf.Clamp(Time, 0, Length);
            for (int b = 0; b < local.Length; b++) local[b] = seqOk ? SampleMapped(ev, Sequence, b, t) : _ownBind[b];
            if (LockRoot) SkeletalPose.PinRootToReference(sk, local);
            foreach (var c in _channels.Values)
            {
                if (c.Sequence < 0 || c.Sequence >= ev.Animation.Moves.Length || c.Root < 0) continue;
                float ct = Mathf.Clamp01(c.Frame) * ev.Animation.Moves[c.Sequence].TrackTime;
                for (int b = 0; b < local.Length; b++)
                    if (InSubtree(sk, b, c.Root)) local[b] = SampleMapped(ev, c.Sequence, b, ct);
            }
            for (int b = 0; b < Bones.Length && b < local.Length; b++)
            {
                Bones[b].localPosition = UnrealSpace.SkeletalToUnity(local[b].Translation, Asset.Data.IsUe2);
                Bones[b].localRotation = UnrealSpace.SkeletalToUnity(local[b].Rotation, Asset.Data.IsUe2);
            }
        }

        struct Channel { public int Root, Sequence; public float Frame; public PoseEvaluator Evaluator; public bool RotationOnly; }
        BoneTransform[] _bindLocal;
        readonly Dictionary<int, Channel> _channels = new Dictionary<int, Channel>();

        /// <summary>Animation channels applied over the base sequence (key: the channel actor's id).</summary>
        public int ChannelCount => _channels.Count;

        /// <summary>
        /// Sets (or replaces) channel <paramref name="key"/>: <paramref name="sequence"/> at <paramref name="frame01"/> (AnimFrame
        /// 0..1) replaces the local pose of <paramref name="rootBone"/> and every bone below it. False when the bone or the
        /// sequence is not in this mesh.
        /// </summary>
        public bool SetChannel(int key, string rootBone, string sequence, float frame01)
        {
            if (Asset == null || !Asset.Data.IsSkeletal || string.IsNullOrEmpty(rootBone) || string.IsNullOrEmpty(sequence)) return false;
            var sk = Asset.Data.Skeletal;
            int root = -1;
            for (int b = 0; b < sk.RefSkeleton.Length; b++)
                if (string.Equals(sk.RefSkeleton[b].Name, rootBone, StringComparison.OrdinalIgnoreCase)) { root = b; break; }
            int seq = -1;
            for (int i = 0; i < AnimAsset.SequenceCount; i++)
                if (string.Equals(AnimAsset.Sequence(i).Name, sequence, StringComparison.OrdinalIgnoreCase)) { seq = i; break; }
            if (root < 0 || seq < 0) { _channels.Remove(key); return false; }
            _channels[key] = new Channel { Root = root, Sequence = seq, Frame = frame01 };
            return true;
        }

        /// <summary>
        /// **Not the original (HP2-models option):** a channel whose sequence comes from another animation evaluated on this
        /// skeleton (<see cref="AltEvaluator"/>-style: HP2 Harry's CastAim/cast on co-op Ron/Hermione's upper body).
        /// </summary>
        /// <param name="rotationOnly">**Not the original (HP2-models option, Hagrid holding Norbert, owner's call 2026-11-18):**
        /// only the animation's local rotations are drawn; the bones keep this mesh's own bind translations (its proportions)
        /// — for another game's animation of the same Biped rig (HP1's skHagridNorbertAnims arm on HP2's Hagrid).</param>
        public bool SetChannel(int key, string rootBone, PoseEvaluator evaluator, int sequence, float frame01, bool rotationOnly = false)
        {
            if (Asset == null || !Asset.Data.IsSkeletal || evaluator == null || string.IsNullOrEmpty(rootBone)
                || sequence < 0 || sequence >= evaluator.Animation.Moves.Length) return false;
            var sk = Asset.Data.Skeletal;
            int root = -1;
            for (int b = 0; b < sk.RefSkeleton.Length; b++)
                if (string.Equals(sk.RefSkeleton[b].Name, rootBone, StringComparison.OrdinalIgnoreCase)) { root = b; break; }
            if (root < 0) { _channels.Remove(key); return false; }
            _channels[key] = new Channel { Root = root, Sequence = sequence, Frame = frame01, Evaluator = evaluator, RotationOnly = rotationOnly };
            return true;
        }

        public bool RemoveChannel(int key) => _channels.Remove(key) | _blends.Remove(key);

        // UE2 blend stages (H3.7 T1, HP3 lip sync): USkeletalMeshInstance stages with a BlendAlpha, applied in stage order
        // over the base pose and the replace channels: each bone from the stage's bone down is lerped (rotation slerp)
        // from the pose below toward the stage's pose by the alpha (bGlobalPose 0: local).
        struct Blend { public int Root, Sequence, Stage; public float Frame, Alpha; }
        readonly Dictionary<int, Blend> _blends = new Dictionary<int, Blend>();
        readonly List<Blend> _blendOrder = new List<Blend>();
        public int BlendCount => _blends.Count;

        /// <summary>
        /// Sets (or replaces) blend stage <paramref name="key"/>: <paramref name="sequence"/> at <paramref name="frame01"/>
        /// blended by <paramref name="alpha"/> (0..1) over the bones from <paramref name="rootBone"/> down; stages apply in
        /// <paramref name="stage"/> order. False (and removed) when the bone or the sequence is not in this mesh.
        /// </summary>
        public bool SetBlendChannel(int key, string rootBone, string sequence, float frame01, float alpha, int stage)
        {
            if (Asset == null || !Asset.Data.IsSkeletal || rootBone == null || string.IsNullOrEmpty(sequence)) return false;
            if (_blends.TryGetValue(key, out var b))
            {
                b.Alpha = alpha; b.Frame = frame01;
                _blends[key] = b;
                return true;
            }
            var sk = Asset.Data.Skeletal;
            int root = rootBone.Length == 0 ? 0 : -1;   // "": bone 0 (the HP3 knock-back channel, HeroDamage.cs)
            for (int i = 0; root < 0 && i < sk.RefSkeleton.Length; i++)
                if (string.Equals(sk.RefSkeleton[i].Name, rootBone, StringComparison.OrdinalIgnoreCase)) { root = i; break; }
            int seq = -1;
            for (int i = 0; i < AnimAsset.SequenceCount; i++)
                if (string.Equals(AnimAsset.Sequence(i).Name, sequence, StringComparison.OrdinalIgnoreCase)) { seq = i; break; }
            if (root < 0 || seq < 0) return false;
            _blends[key] = new Blend { Root = root, Sequence = seq, Frame = frame01, Alpha = alpha, Stage = stage };
            return true;
        }

        // H3.11 round 4 (hp3next): UE2 Actor.SetBoneRotation bone controllers (KW HeadLookManager: neck and head), applied
        // over the animated pose and the blend stages: the bone's local rotation turned by the rotator (Space 0, in the
        // bone's own frame), slerped from the pose by the alpha. **Uncertain (labelled):** the UE2 multiplication order and
        // the rotator-to-quaternion axes of the skeletal convention were not fully traced in HP3's Engine.dll
        // (USkeletalMeshInstance::SetBoneRotation !0x104e4960 stores {bone, rotator, space, alpha}; GetFrame !0x104f63d0
        // turns the bone's local coords by UnitCoords/(rotator·alpha), origin kept). hp3polish checked it on screen
        // (PlayMode Hp3Polish_Express_ByInputChecks, Ron's bump lines): with local·T the head bone turns about the world
        // vertical (axis 0.99 up) toward the player by the neck turn (4368 → 24°, 8008 → 44°); the inverse turn
        // (modes 2/3) turns it away, T·local gives the same result here.
        readonly Dictionary<int, (Quat Turn, float Alpha)> _boneTurns = new Dictionary<int, (Quat, float)>();
        public int BoneTurnCount => _boneTurns.Count;

        /// <summary>Sets the turn of <paramref name="bone"/> (Unreal rotator units); a zero turn or alpha removes it. False
        /// when the bone is not in this mesh.</summary>
        public bool SetBoneTurn(string bone, int pitch, int yaw, int roll, float alpha)
        {
            if (Asset == null || !Asset.Data.IsSkeletal || string.IsNullOrEmpty(bone)) return false;
            var sk = Asset.Data.Skeletal;
            int bi = -1;
            for (int i = 0; i < sk.RefSkeleton.Length; i++)
                if (string.Equals(sk.RefSkeleton[i].Name, bone, StringComparison.OrdinalIgnoreCase)) { bi = i; break; }
            if (bi < 0) return false;
            if (alpha <= 0f || (pitch == 0 && yaw == 0 && roll == 0)) { _boneTurns.Remove(bi); return true; }
            _boneTurns[bi] = (RotatorQuat(pitch, yaw, roll), Mathf.Clamp01(alpha));
            return true;
        }

        public void ClearBoneTurns() => _boneTurns.Clear();

        /// <summary>FRotator → quaternion: yaw about Z, pitch about Y, roll about X (applied roll, pitch, yaw).</summary>
        static Quat RotatorQuat(int pitch, int yaw, int roll)
        {
            const float k = (float)(Math.PI / 32768.0);
            Quat Axis(float x, float y, float z, float a) { float s = (float)Math.Sin(a * 0.5f); return new Quat(x * s, y * s, z * s, (float)Math.Cos(a * 0.5f)); }
            return Axis(0, 0, 1, yaw * k) * Axis(0, 1, 0, pitch * k) * Axis(1, 0, 0, roll * k);
        }

        /// <summary>Tests only (hp3polish head-look check): how the turn is composed with the bone's local rotation —
        /// 0 local·T, 1 T·local, 2 local·T⁻¹, 3 T⁻¹·local.</summary>
        public static int BoneTurnMode = 0;

        void ApplyBoneTurns(Unreal.Formats.Meshes.SkeletalMesh sk, BoneTransform[] local)
        {
            if (_boneTurns.Count == 0) return;
            foreach (var kv in _boneTurns)
            {
                int b = kv.Key;
                if (b < 0 || b >= local.Length) continue;
                var T = kv.Value.Turn;
                var Ti = new Quat(-T.X, -T.Y, -T.Z, T.W);
                var turned = (BoneTurnMode == 1 ? T * local[b].Rotation : BoneTurnMode == 2 ? local[b].Rotation * Ti
                              : BoneTurnMode == 3 ? Ti * local[b].Rotation : local[b].Rotation * T).Normalized();
                local[b] = new BoneTransform(kv.Value.Alpha >= 1f ? turned : Quat.Slerp(local[b].Rotation, turned, kv.Value.Alpha), local[b].Translation);
            }
        }

        /// <summary>The blend alpha of stage <paramref name="key"/> (−1 when none; tests).</summary>
        public float BlendAlpha(int key) => _blends.TryGetValue(key, out var b) ? b.Alpha : -1f;

        void ApplyBlends(Unreal.Formats.Meshes.SkeletalMesh sk, PoseEvaluator ev, BoneTransform[] local)
        {
            if (_blends.Count == 0 || ev == null) return;
            _blendOrder.Clear();
            _blendOrder.AddRange(_blends.Values);
            _blendOrder.Sort((x, y) => x.Stage.CompareTo(y.Stage));
            foreach (var c in _blendOrder)
            {
                if (c.Alpha <= 0f || c.Sequence < 0 || c.Sequence >= ev.Animation.Moves.Length || c.Root < 0) continue;
                float a = Mathf.Clamp01(c.Alpha);
                float t = Mathf.Clamp01(c.Frame) * ev.Animation.Moves[c.Sequence].TrackTime;
                for (int b = 0; b < local.Length; b++)
                    if (InSubtree(sk, b, c.Root))
                    {
                        var smp = ev.SampleBoneLocal(c.Sequence, b, t);
                        local[b] = a >= 1f ? smp : new BoneTransform(Quat.Slerp(local[b].Rotation, smp.Rotation, a),
                                                                      local[b].Translation + (smp.Translation - local[b].Translation) * a);
                    }
            }
        }

        /// <summary>Tests and logs: the channels drawn now, "key rootBone:sequence@frame".</summary>
        public List<string> DescribeChannels()
        {
            var r = new List<string>();
            if (Asset == null || !Asset.Data.IsSkeletal) return r;
            var sk = Asset.Data.Skeletal;
            foreach (var kv in _channels)
            {
                var c = kv.Value;
                string root = c.Root >= 0 && c.Root < sk.RefSkeleton.Length ? sk.RefSkeleton[c.Root].Name : "?";
                string seq = c.Evaluator != null ? (c.Sequence < c.Evaluator.Animation.AnimSeqs.Count ? "alt:" + c.Evaluator.Animation.AnimSeqs[c.Sequence].Name : "alt:?")
                           : c.Sequence >= 0 && c.Sequence < Asset.SequenceCount ? Asset.Sequence(c.Sequence).Name : "?";
                r.Add($"{kv.Key} {root}:{seq}@{c.Frame:0.00}");
            }
            return r;
        }

        static bool InSubtree(Unreal.Formats.Meshes.SkeletalMesh sk, int bone, int root)
        {
            for (int b = bone, guard = 0; b >= 0 && guard < 256; guard++)
            {
                if (b == root) return true;
                int p = sk.RefSkeleton[b].ParentIndex;
                if (p == b) return false;
                b = p;
            }
            return false;
        }

        void ApplyVertex()
        {
            var m = Asset.Data.Lod;
            if (_vertexMesh == null || m.FrameVerts <= 0 || m.AnimFrames <= 0) return;
            float frame = 0;
            if (Sequence >= 0 && Sequence < m.AnimSeqs.Count)
            {
                var s = m.AnimSeqs[Sequence];
                float len = Length;
                float f = len > 0 ? Mathf.Clamp01(Time / len) * s.NumFrames : 0;
                frame = s.StartFrame + Mathf.Min(f, Mathf.Max(0, s.NumFrames - 0.001f));
            }
            int a = Mathf.Clamp((int)frame, 0, m.AnimFrames - 1);
            int b = Mathf.Min(a + 1, m.AnimFrames - 1);
            if (Sequence >= 0 && Sequence < m.AnimSeqs.Count)
            {
                var s = m.AnimSeqs[Sequence];
                if (b >= s.StartFrame + s.NumFrames) b = s.StartFrame; // loop back inside the sequence
            }
            float t = frame - (int)frame;
            int n = m.FrameVerts;
            if (_frameA == null) { _frameA = new Vector3[n]; _frameB = new Vector3[n]; _out = new Vector3[Asset.VertexPoint.Length]; }
            for (int i = 0; i < n; i++)
            {
                _frameA[i] = UnrealSpace.UnrealToUnityUnscaled(m.FrameVertex(a, i));
                _frameB[i] = UnrealSpace.UnrealToUnityUnscaled(m.FrameVertex(b, i));
            }
            var vp = Asset.VertexPoint;
            for (int i = 0; i < vp.Length; i++) _out[i] = Vector3.LerpUnclamped(_frameA[vp[i]], _frameB[vp[i]], t);
            _vertexMesh.vertices = _out;
            _vertexMesh.RecalculateNormals();
        }

        /// <summary>Notifies of the current sequence (time as a fraction 0..1, FMeshAnimNotify).</summary>
        public IReadOnlyList<MeshAnimNotify> Notifies => AnimAsset != null && Sequence >= 0 && Sequence < AnimAsset.SequenceCount ? AnimAsset.Sequence(Sequence).Notifys : Array.Empty<MeshAnimNotify>();

        void OnDestroy()
        {
            if (_vertexMesh != null) UnityObjects.Destroy(_vertexMesh);
        }
    }
}
