using System;

namespace HP.Sim.Engine
{
    public partial class Actor
    {
        /// <summary>
        /// AActor::Tick (Engine.dll!0xb3520), the engine's per-actor frame update. Order: owner first; skip if already
        /// ticked; animation; then for player-controlled PlayerPawns PlayerInput + PlayerTick (no Tick event), for others
        /// the Tick event; ProcessState; Timer; LifeSpan; performPhysics; pawn post-update.
        /// Not modelled: stasis (needs render times), network roles other than Authority, AI sight counters.
        /// </summary>
        /// <summary>This actor is ticking its parents (cycle guard, not saved).</summary>
        [NonSnapshot] bool _tickingParents;

        public virtual bool TickActor(float DeltaSeconds, ELevelTick TickType)
        {
            // H2.2, KW v79 (HP2 AActor::Tick, Engine.dll!0xc0e10): TickParent (+0x3c) and TickParent2 (+0x40) tick first,
            // then the owner unless the owner names this actor as one of its tick parents. Both are always None in HP1.
            // **uncertain** / not the original: an actor already ticking its parents further up the chain is not entered
            // again. HP2 has parent cycles (BaseCam owned by its BaseCamTarget, which it spawned and so owns); the
            // original's recursion must end on its ticked flag somewhere we have not located — without a guard the chain
            // recurses forever. For acyclic chains the order is the original's.
            if (!_tickingParents)
            {
                _tickingParents = true;
                try
                {
                    if (TickParent != null && !TickParent.bDeleteMe) TickParent.TickActor(DeltaSeconds, TickType);
                    if (TickParent2 != null && !TickParent2.bDeleteMe) TickParent2.TickActor(DeltaSeconds, TickType);
                    if (Owner != null && !Owner.bDeleteMe && Owner.TickParent != this && Owner.TickParent2 != this) Owner.TickActor(DeltaSeconds, TickType);
                }
                finally { _tickingParents = false; }
            }
            if (bTicked == XLevel.Ticked) return true;
            if (XLevel.bSpecialPause)
            {
                if (!bCanMoveInSpecialPause) return true;
                bInSpecialPause = true;
            }
            else bInSpecialPause = false;
            bTicked = XLevel.Ticked;

            UpdateAnimation(DeltaSeconds);
            if (bDeleteMe) return true;
            // H3.9 T8 (HP3 only): the extra UE2 skeletal channels a game keeps (HP3's cast channels 12/14) advance with the
            // main channel (USkeletalMeshInstance::UpdateAnimation runs every channel). UE1 games never take this branch.
            if (XLevel.IsUE2)
            {
                Ue2TickExtraChannels(DeltaSeconds);
                if (bDeleteMe) return true;
                // H3.10 T11: a bone-attached actor follows its base's evaluated bone (AActor::UpdateAttachment).
                if (!AttachmentBone.IsNone) Ue2UpdateAttachment();
            }

            var player = this as PlayerPawn;
            if (player != null && player.PlayerIndex >= 0)
            {
                // Player update: Player->ReadInput(dt); eventPlayerInput; eventPlayerTick; Player->ReadInput(-1).
                player.ReadInput(DeltaSeconds);
                player.PlayerInput(DeltaSeconds);
                player.PlayerTick(DeltaSeconds);
                player.ReadInput(-1f);
            }
            else if (!Ue2PlayerUpdate(DeltaSeconds))   // H3.1b: a UE2 PlayerController with a player slot
            {
                if (TickType == ELevelTick.LEVELTICK_ViewportsOnly) return true;
                if (IsProbing("Tick")) Tick(DeltaSeconds);
            }
            if (bDeleteMe) return true;

            ProcessState(DeltaSeconds);
            if (bDeleteMe) return true;

            // Timer (TimerRate +0x44, TimerCounter +0x48, bTimerLoop bit 14).
            if (TimerRate > 0f)
            {
                TimerCounter += DeltaSeconds;
                if (TimerRate <= TimerCounter)
                {
                    int ticks = UMath.Round(TimerCounter / TimerRate); // fistp: **uncertain** rounding mode (nearest assumed)
                    TimerCounter -= ticks * TimerRate;
                    if (ticks != 0 && !bTimerLoop) TimerRate = 0f;
                    Timer();
                }
            }
            if (bDeleteMe) return true;

            // LifeSpan (+0x4c): expires when it reaches 0.0001.
            if (LifeSpan != 0f)
            {
                float l = LifeSpan;
                LifeSpan = l - DeltaSeconds;
                if (l - DeltaSeconds <= 0.0001f)
                {
                    Expired();
                    Destroy();
                    return true;
                }
            }

            if (Physics != EPhysics.PHYS_None && Role != ENetRole.ROLE_AutonomousProxy) performPhysics(DeltaSeconds);
            if (bDeleteMe) return true;

            PostTickPawn(DeltaSeconds, TickType);
            if (bAnimMove && Role == ENetRole.ROLE_Authority && !Mesh.IsNone) ApplyRootMotion();
            // The render pass's ApplyAnim (param_3 = 0) invalidates the root-motion cache when the sequence differs from
            // the cached one (USkeletalMesh::ApplyAnim !0x11b710: cache+0x10 != AnimSequence → flag +0x94 = 0).
            if (RootMotionValid && AnimSequence != RootMotionSeq) { RootMotionValid = false; RootMotionLastFrame = 0f; }
            return true;
        }

        // ------------------------------------------------------------------------------------------------
        // Root motion (AActor::Tick tail, Engine.dll!0xb3520 lines after LAB_103b4365)

        /// <summary>Root-bone position at the previous evaluation (UE1: skeletal cache +0x6c; engine state, saved).</summary>
        public Vector RootMotionLast;
        /// <summary>Sequence of the last root-motion evaluation (UE1: cache +0x10).</summary>
        public Name RootMotionSeq;
        /// <summary>RootMotionLast is valid (UE1: cache flag +0x94).</summary>
        public bool RootMotionValid;
        /// <summary>Root movement a blocked move did not consume, in actor-local (raw-Y-mirrored) space (UE1: cache +0x88).</summary>
        public Vector RootMotionRemainder;
        /// <summary>AnimFrame of the last remainder hand-back (UE1: cache +0x78).</summary>
        public float RootMotionLastFrame;

        /// <summary>
        /// Root motion for animations played with RootBone 'move' (bAnimMove): Mesh->GetRootMovement (USkeletalMesh,
        /// Engine.dll!0x11ead0) calls ApplyAnim (!0x11b710) without the cache reset, which samples the root track
        /// (mesh bone 0) at AnimFrame and returns the difference to the previous sample — the first sample after the
        /// cache was invalidated starts from the sequence's first key; a sequence change between two root-motion
        /// evaluations is NOT a reset, so the climb96start → climb96end hand-over moves by the gap between them — turned
        /// into world space by the actor's frame (raw mesh Y is mirrored: mesh space is right-handed); then
        /// XLevel->MoveActor(delta); on a hit the rest slides along the wall once and moves again. Checked against
        /// the mount traces (HarryTraceTests). What the slide did not consume goes back to the mesh
        /// (USkeletalMesh::AdjustRootMovement !0x11eca0: into mesh space, added to the cache's remainder) and ApplyAnim
        /// hands it back on later frames of the same sequence, per axis at most (AnimFrame − last frame) × the sequence's
        /// whole root travel (|last − first position key|) — Harry pressed against a ledge while climbing gets the blocked
        /// part once he is over the edge (Lev2_Fire2 1123, hp1improve2). Not ported: tween blending of the root, mesh
        /// Scale/RotOrigin other than identity and DrawScale ≠ 1 (**uncertain**; all 1/identity for Harry).
        /// </summary>
        void ApplyRootMotion()
        {
            if (!(XLevel?.Anims is IRootMotionData rm)) return;
            float frame = AnimFrame < 1f ? AnimFrame : 1f;
            if (!rm.TryGetRootPosition(Mesh, AnimSequence, frame, out var pos)) return;
            bool sameSeq = RootMotionValid && RootMotionSeq == AnimSequence;
            if (!RootMotionValid)
            {
                rm.TryGetRootPosition(Mesh, AnimSequence, 0f, out RootMotionLast);
                RootMotionValid = true;
                RootMotionRemainder = Vector.Zero;
            }
            RootMotionSeq = AnimSequence;
            var local = new Vector(pos.X - RootMotionLast.X, -(pos.Y - RootMotionLast.Y), pos.Z - RootMotionLast.Z);
            RootMotionLast = pos;
            // ApplyAnim (!0x11b710, after the root sample): same sequence as cached and AnimFrame moved on → hand back part
            // of the remainder (clamped per axis as there).
            if (sameSeq && AnimFrame != RootMotionLastFrame)
            {
                if ((RootMotionRemainder.X != 0f || RootMotionRemainder.Y != 0f || RootMotionRemainder.Z != 0f) &&
                    XLevel.Anims is IRootMotionSpan span && span.TryGetRootSpan(Mesh, AnimSequence, out var travel))
                {
                    float f = (AnimFrame == 0f ? 1f : AnimFrame) - RootMotionLastFrame;
                    static float Clamp(float r, float lim) => -lim <= r ? (lim <= r ? lim : r) : -lim;
                    var take = new Vector(Clamp(RootMotionRemainder.X, f * travel.X), Clamp(RootMotionRemainder.Y, f * travel.Y), Clamp(RootMotionRemainder.Z, f * travel.Z));
                    local = local + take;
                    RootMotionRemainder = RootMotionRemainder - take;
                }
                RootMotionLastFrame = AnimFrame;
            }
            else
            {
                // Sequence changed between two root-motion evaluations (climb96start → climb96end): the remainder is
                // dropped and the frame taken over. **Uncertain** — inferred from the reference trace (Lev2_Fire2 1123:
                // with this, all 150 climb ticks match the original within 0.05 uu; handing the remainder back, or
                // keeping the stale frame as the decompile reads, puts Harry 0.24 / 78 uu off).
                RootMotionLastFrame = AnimFrame;
                RootMotionRemainder = Vector.Zero;
            }
            if (local.X == 0f && local.Y == 0f && local.Z == 0f) return;
            var c = Coords.FromRotation(Rotation);
            var delta = new Vector(
                (float)((double)local.X * c.XAxis.X + (double)local.Y * c.YAxis.X + (double)local.Z * c.ZAxis.X),
                (float)((double)local.X * c.XAxis.Y + (double)local.Y * c.YAxis.Y + (double)local.Z * c.ZAxis.Y),
                (float)((double)local.X * c.XAxis.Z + (double)local.Y * c.YAxis.Z + (double)local.Z * c.ZAxis.Z));
            XLevel.MoveActor(this, delta, Rotation, out var hit);
            if (hit.Time < 1f)
            {
                var rest = delta * (1f - hit.Time);
                float d = Vector.Dot(rest, hit.Normal);
                var slide = rest - hit.Normal * d;
                XLevel.MoveActor(this, slide, Rotation, out var hit2);
                // AActor::Tick tail: the unconsumed part = rest − slide × (second move's Time) → AdjustRootMovement.
                var left = rest - slide * hit2.Time;
                if (left.X != 0f || left.Y != 0f || left.Z != 0f)
                    RootMotionRemainder = RootMotionRemainder + new Vector(Vector.Dot(left, c.XAxis), Vector.Dot(left, c.YAxis), Vector.Dot(left, c.ZAxis));
            }
        }
        /// <summary>Pawn part of AActor::Tick (after physics). Overridden by Pawn.</summary>
        protected virtual void PostTickPawn(float DeltaSeconds, ELevelTick TickType) { }

        // ------------------------------------------------------------------------------------------------
        // Animation (AActor::Tick animation block, Engine.dll!0xb3520)

        /// <summary>
        /// Advances AnimFrame/TweenAlpha with up to 4 passes, firing notifies and AnimEnd. HP1 keeps the tween in
        /// TweenAlpha/TweenRate (KW) instead of negative AnimFrame (stock UE1).
        /// </summary>
        public void UpdateAnimation(float DeltaSeconds)
        {
            Actor animator = (AnimBone != 0 && bAnimTransient && Owner != null) ? Owner : this;
            // H3.3, UE2: a pawn whose controller controls its animation (Controller.bControlAnimations, set by cut-scene
            // controllers) sends AnimEnd to the controller instead (USkeletalMeshInstance::UpdateAnimation). HP3 only.
            if (this is Pawn ap && ap.Controller != null && ap.Controller.bControlAnimations && XLevel != null && XLevel.IsUE2) animator = ap.Controller;
            int iterations = 0;
            float seconds = DeltaSeconds;
            float oldFrame = AnimFrame;
            while (true)
            {
                // Loop guard: AnimSequence set, something to do, time left, at most 4 passes.
                do
                {
                    if (AnimSequence.IsNone || (AnimRate == 0f && TweenRate == 0f) || seconds <= 0f || ++iterations > 4) return;
                    if (TweenRate > 0f)
                    {
                        float a = seconds * TweenRate + TweenAlpha;
                        TweenAlpha = a;
                        if (1f <= a)
                        {
                            TweenAlpha = 1f;
                            TweenRate = 0f;
                            if (AnimRate == 0f)
                            {
                                bAnimFinished = true;
                                animator.AnimEnd();
                            }
                        }
                    }
                    oldFrame = AnimFrame;
                    // **uncertain**: the decompile loops back here while AnimRate == 0, so a pure tween advances
                    // up to 4 times per tick (Engine.dll!0xb3520 do/while). Ported as decompiled.
                } while (AnimRate == 0f);

                float step;
                if (AnimRate < 0f)
                {
                    float speed = Velocity.Size();
                    float r = -(speed * AnimRate);
                    if (r <= AnimMinRate) r = AnimMinRate;
                    step = r * seconds;
                }
                else step = seconds * AnimRate;
                AnimFrame = step + AnimFrame;

                // Notifies: earliest notify in (oldFrame, AnimFrame].
                if (bAnimNotify && !Mesh.IsNone && XLevel.Anims != null &&
                    XLevel.Anims.TryGetSequence(Mesh, AnimSequence, out var seq) && seq.Notifys != null)
                {
                    float best = 100000f;
                    int found = -1;
                    for (int i = 0; i < seq.Notifys.Length; i++)
                    {
                        float t = seq.Notifys[i].Time;
                        if (t <= oldFrame || AnimFrame < t || (found >= 0 && best <= t - oldFrame)) continue;
                        found = i;
                        best = t - oldFrame;
                    }
                    if (found >= 0)
                    {
                        float f = AnimFrame, t = seq.Notifys[found].Time;
                        AnimFrame = t;
                        seconds = ((f - t) * seconds) / (f - oldFrame);
                        FireAnimNotify(seq.Notifys[found], animator);
                        continue;
                    }
                }

                if (AnimFrame < AnimLast) return;

                float frame = AnimFrame;
                if (!bAnimLoop)
                {
                    AnimRate = 0f;
                    float f2 = AnimFrame;
                    AnimFrame = AnimLast;
                    bAnimFinished = true;
                    seconds = ((frame - AnimLast) * seconds) / (f2 - oldFrame);
                    animator.AnimEnd();
                }
                else
                {
                    if (1f <= frame)
                    {
                        float f2 = AnimFrame;
                        AnimFrame = 0f;
                        seconds = ((frame - 1f) * seconds) / (f2 - oldFrame);
                    }
                    else seconds = 0f;
                    if (oldFrame < AnimLast) animator.AnimEnd();
                }
            }
        }

        /// <summary>H3.9 T8: UE2 skeletal channels beyond the main one that a game keeps itself (HP3 HPCharacter's cast
        /// channels); advanced after the main channel every tick. UE2 only.</summary>
        [Ue2] public virtual void Ue2TickExtraChannels(float DeltaSeconds) { }

        /// <summary>
        /// One animation notify reached: an AnimNotify object (UE2, H3.CHK) is called with this actor — the mesh's owner
        /// (USkeletalMeshInstance::UpdateAnimation: NotifyObject->Notify(GetActor())); a script notify calls its function on
        /// <paramref name="animator"/> (this actor, or its owner/controller as the caller decided).
        /// </summary>
        public void FireAnimNotify(in AnimNotifyInfo n, Actor animator = null)
        {
            if (n.Obj != null) n.Obj.Notify(this);
            else (animator ?? this).AnimNotify(n.Function);
        }

        /// <summary>Calls the UnrealScript function named by an animation notify (FindFunction; ignored if missing).</summary>
        public virtual void AnimNotify(Name function)
        {
            var m = GetType().GetMethod(function.Text, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public |
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.IgnoreCase, null, Type.EmptyTypes, null);
            m?.Invoke(this, null);
        }

        AnimSeqInfo FindSeq(Name sequence)
        {
            if (Mesh.IsNone || XLevel?.Anims == null) return null;
            return XLevel.Anims.TryGetSequence(Mesh, sequence, out var s) ? s : null;
        }

        /// <summary>
        /// AActor::PlayAnim (Engine.dll!0x108b00) for the main channel: AnimRate = Rate*SeqRate/NumFrames,
        /// AnimLast = 1 - 1/NumFrames, TweenRate = 1/TweenTime (0 → TweenAlpha = 1, &lt;0 → TweenRate 2.0), RootBone
        /// 'Move' sets bAnimMove. Re-looping the same looping sequence only updates the rate.
        /// </summary>
        public bool PlayAnimNative(Name Sequence, bool bLoop, float Rate, float TweenTime, float MinRate, Name RootBone)
        {
            if (RootBone == "Move") bAnimMove = true; else bAnimMove = false;
            var seq = FindSeq(Sequence);
            if (seq == null && !Sequence.IsNone) return false;
            if (seq == null)
            {
                AnimLast = 0f;
                bAnimLoop = false;
            }
            else
            {
                float n = seq.NumFrames;
                if (AnimSequence == Sequence && bLoop && bAnimLoop && IsAnimating())
                {
                    AnimRate = (Rate * seq.Rate) / n;
                    bAnimFinished = false;
                    AnimMinRate = MinRate == 0f ? 0f : (seq.Rate / n) * MinRate;
                    return true;
                }
                AnimRate = (Rate * seq.Rate) / n;
                AnimLast = 1f - 1f / n;
                AnimMinRate = MinRate == 0f ? 0f : (seq.Rate / n) * MinRate;
                bAnimNotify = seq.Notifys != null && seq.Notifys.Length != 0;
                bAnimFinished = false;
                bAnimLoop = bLoop;
            }
            AnimSequence = Sequence;
            bAnimFinished = false;
            AnimFrame = 0f;
            TweenAlpha = 0f;
            if (AnimLast == 0f) { AnimMinRate = 0f; AnimRate = 0f; bAnimNotify = false; }
            if (TweenTime > 0f) TweenRate = 1f / TweenTime;
            else if (TweenTime < 0f) TweenRate = 2f;
            else { TweenRate = 0f; TweenAlpha = 1f; }
            return true;
        }

        /// <summary>PlayAnim(Sequence, Rate=1, TweenTime=-1 (default tween), Type, RootBone) (execPlayAnim !0x109b00).</summary>
        public void PlayAnim(Name Sequence, float Rate = 1f, float TweenTime = -1f, EAnimType Type = EAnimType.AT_Replace, Name RootBone = default)
            => PlayAnimNative(Sequence, false, Rate, TweenTime, 0f, RootBone);
        /// <summary>LoopAnim(Sequence, Rate=1, TweenTime=-1, MinRate=0, Type, RootBone) (execLoopAnim !0x109c40).</summary>
        public void LoopAnim(Name Sequence, float Rate = 1f, float TweenTime = -1f, float MinRate = 0f, EAnimType Type = EAnimType.AT_Replace, Name RootBone = default)
            => PlayAnimNative(Sequence, true, Rate, TweenTime, MinRate, RootBone);
        /// <summary>TweenAnim(Sequence, Time) (execTweenAnim !0x109db0): PlayAnim with Rate 0.</summary>
        public void TweenAnim(Name Sequence, float Time) => PlayAnimNative(Sequence, false, 0f, Time, 0f, Name.None);

        /// <summary>IsAnimating() (execIsAnimating !0x109e50): AnimSequence set and (AnimRate != 0 or TweenRate != 0).</summary>
        public bool IsAnimating() => !AnimSequence.IsNone && (AnimRate != 0f || TweenRate != 0f);

        /// <summary>GetAnimGroup(Sequence) (execGetAnimGroup !0x109fc0): the sequence's group, None if unknown.</summary>
        public Name GetAnimGroup(Name Sequence) => FindSeq(Sequence)?.Group ?? Name.None;
        public bool HasAnim(Name Sequence) => FindSeq(Sequence) != null;

        /// <summary>UE2 GetAnimFrame() for the main channel (HP3 AActor::execGetAnimFrame !0x104d04e0 →
        /// USkeletalMeshInstance::GetAnimFrame !0x104e9020): the channel's frame fraction × the sequence's NumFrames
        /// (0 without a sequence).</summary>
        [Ue2] public float Ue2GetAnimFrame()
        {
            var seq = FindSeq(AnimSequence);
            return seq == null ? 0f : seq.NumFrames * AnimFrame;
        }

        /// <summary>UE2 SetAnimFrame(frame) for the main channel in frames (UnitFlag 0; HP3 AActor::execSetAnimFrame
        /// !0x104d0220 → USkeletalMeshInstance::SetAnimFrame !0x104e8ee0): the fraction is frame / (NumFrames − 1) when
        /// NumFrames ≥ 1, else the frame itself (note the asymmetry with GetAnimFrame's × NumFrames).</summary>
        [Ue2] public void Ue2SetAnimFrame(float frame)
        {
            var seq = FindSeq(AnimSequence);
            float n = seq?.NumFrames ?? 0;
            AnimFrame = n >= 1f ? frame / (n - 1f) : frame;
        }
    }
}
