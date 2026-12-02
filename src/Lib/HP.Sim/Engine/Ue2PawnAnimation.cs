using System;

namespace HP.Sim.Engine
{
    /// <summary>
    /// H3.3 (HP3, UE2): the pawn's movement animation — APawn::UpdateMovementAnimation (HP3 Engine.dll!0x10478470) with
    /// APawn::ZeroMovementAlpha (!0x10478340), run once per tick after the physics for pawns with bPhysicsAnimUpdate.
    ///
    /// The original blends the four MovementAnims on skeletal channels 4..7 (forward, back, left, right) over the base
    /// channel 0 (idle/fidgets, played by script), with alphas moving toward their targets at dt / BlendChangeTime, and
    /// the channels' rate = GetMaxSpeed() / BaseMovementRate × the sequences' rates, all synced to channel 4's frame.
    /// Moving = (Acceleration + ConstantAcceleration) not zero and Velocity2D² ≥ 25 (PHYS_Ladder: always); the
    /// direction weights are the acceleration's components along the pawn's facing (forward) and its left
    /// ((f.Y, −f.X, 0)); falling or dying zeroes the movement alphas.
    ///
    /// **Not the original (simplified, labelled):** the simulation and the presentation have one animation channel
    /// over the base, so only the DOMINANT direction's sequence is kept (<see cref="MoveAnimSequence"/>,
    /// <see cref="MoveAnimFrame"/> 0..1, <see cref="MoveAnimAlpha"/> 0..1 blending as the original's channel alpha);
    /// the strafe-bias mixing (ForwardStrafeBias/BackwardStrafeBias), the turn-in-place channels 2/3
    /// (TurnLeftAnim/TurnRightAnim) and channel notifies are not ported. The presenter draws the movement sequence
    /// over channel 0 while <see cref="MoveAnimAlpha"/> ≥ 0.5.
    /// </summary>
    public partial class Pawn
    {
        /// <summary>Engine.Pawn.bPhysicsAnimUpdate (UE2): the native movement animation runs.</summary>
        [Ue2] public bool bPhysicsAnimUpdate;
        /// <summary>Engine.Pawn.MovementAnims[4] (UE2): forward, back, left, right (KWPawn.ChangeAnimation swaps in Walk/Run).</summary>
        [Ue2] public Name[] MovementAnims = new Name[4];
        [Ue2] public Name TurnLeftAnim;
        [Ue2] public Name TurnRightAnim;
        /// <summary>Engine.Pawn.BaseMovementRate (UE2, default 525): the ground speed the movement anims were made for.</summary>
        [Ue2] public float BaseMovementRate = 525f;
        /// <summary>Engine.Pawn.BlendChangeTime (UE2, default 0.25 s): time for a movement channel's alpha to go 0 → 1.</summary>
        [Ue2] public float BlendChangeTime = 0.25f;
        [Ue2] public float MovementBlendStartTime;
        [Ue2] public float ForwardStrafeBias;
        [Ue2] public float BackwardStrafeBias;

        /// <summary>The movement channel shown (dominant direction), its frame (0..1) and blend alpha (H3.3, see class remarks).</summary>
        [Ue2] public Name MoveAnimSequence;
        [Ue2] public float MoveAnimFrame;
        [Ue2] public float MoveAnimAlpha;
        /// <summary>APawn +0x5ac bits 0x2/0x4 (the walking/crouched state the last ChangeAnimation saw).</summary>
        [Ue2] public bool bAnimWasWalking;
        [Ue2] public bool bAnimStateInit;

        /// <summary>H3.10: the presentation's base pose — channel 1 while its alpha ≥ ½, else the movement channel while its
        /// alpha ≥ ½, else the main channel (see the class remarks and Actor.Ue2DrawnBasePose).</summary>
        public override void Ue2DrawnBasePose(out Name sequence, out float frame)
        {
            if (Chan1Alpha >= 0.5f && !Chan1Sequence.IsNone) { sequence = Chan1Sequence; frame = Chan1Frame; return; }
            if (MoveAnimAlpha >= 0.5f && !MoveAnimSequence.IsNone) { sequence = MoveAnimSequence; frame = MoveAnimFrame; return; }
            base.Ue2DrawnBasePose(out sequence, out frame);
        }

        /// <summary>
        /// H3.10 T13: AnimBlendToAlpha / AnimBlendParams on the movement channels 4..7 from script (kwGame.KWPawn
        /// TweenOutAnimChannels at the start of a ledge climb). While bPhysicsAnimUpdate is off the native movement update
        /// does not run, so the script's blend is what moves the alpha (USkeletalMeshInstance::UpdateBlendAlpha); with it on,
        /// the native targets take over again. Time 0: at once.
        /// </summary>
        [Ue2]
        public void Ue2BlendMovementTo(float alpha, float time)
        {
            MoveTweenTarget = alpha;
            if (time <= 0f) { MoveTweenRate = 0f; MoveAnimAlpha = alpha; if (MoveAnimAlpha <= 0f) { MoveAnimFrame = 0f; MoveAnimSequence = Name.None; } }
            else MoveTweenRate = Math.Abs(alpha - MoveAnimAlpha) / time;
        }
        [Ue2] public float MoveTweenTarget, MoveTweenRate;

        /// <summary>The KW script hook native code calls when walking/crouching changes (Engine.Pawn.ChangeAnimation event).</summary>
        [Ue2] public virtual void Ue2ChangeAnimation() { }

        /// <summary>APawn::UpdateMovementAnimation (HP3 Engine.dll!0x10478470), simplified to one channel (class remarks).</summary>
        [Ue2]
        public void Ue2UpdateMovementAnimation(float DeltaSeconds)
        {
            if (Mesh.IsNone) return;
            Ue2TickChannel1(DeltaSeconds);
            if (!bPhysicsAnimUpdate)
            {
                // H3.10: a script blend of the movement channels (Ue2BlendMovementTo) runs while the native update is off.
                if (MoveTweenRate > 0f) BlendMoveAlpha(MoveTweenTarget, MoveTweenRate * DeltaSeconds);
                if (MoveAnimAlpha == MoveTweenTarget) MoveTweenRate = 0f;
                return;
            }
            MoveTweenRate = 0f;
            // +0x5ac & 0x10: one-time channel set-up; the walking flag compared with the last seen one → ChangeAnimation.
            if (!bAnimStateInit || bAnimWasWalking != bIsWalking)
            {
                bAnimStateInit = true;
                bAnimWasWalking = bIsWalking;
                Ue2ChangeAnimation();
            }
            // N10 (owner: "the jump animation doesn't play"): the falling transition of !0x10478470 — Physics vs the
            // OldPhysics byte (+0x5b0): leaving falling for walking → PlayLandingAnimation(Velocity.Z); entering falling →
            // a no-argument animation event, then OldPhysics = Physics. **uncertain (labelled):** the event's name is
            // hidden in the decompile (FindFunctionChecked); taken as PlayJump when the pawn rises (a jump) and
            // PlayFalling otherwise (walking off a ledge) — the KW scripts' takeoff / air-still / landing sequence.
            bool fall = Physics == EPhysics.PHYS_Falling, wasFall = Ue2AnimOldPhysics == (byte)EPhysics.PHYS_Falling;
            if (fall != wasFall)
            {
                if (Physics == EPhysics.PHYS_Walking) Ue2PlayLandingAnimation(Velocity.Z);
                else if (fall) { if (Velocity.Z > 0f) Ue2PlayJump(); else Ue2PlayFalling(); }
            }
            Ue2AnimOldPhysics = (byte)Physics;
            float blendRate = BlendChangeTime > 0f ? DeltaSeconds / BlendChangeTime : 1f;
            if (bDeleteMe || Physics == EPhysics.PHYS_Falling)
            {
                BlendMoveAlpha(0f, blendRate);
                return;
            }
            var accel = Acceleration + ConstantAcceleration;
            const byte PHYS_Ladder = 11;
            if (!accel.IsZero() && ((byte)Physics == PHYS_Ladder || Velocity.SizeSquared2D() >= 25f))
            {
                var dir = Rotation.Vector();
                if (Physics == EPhysics.PHYS_Walking) dir.Z = 0f;
                dir = dir.SafeNormal();
                var left = new Vector(dir.Y, -dir.X, 0f).SafeNormal();
                float fwd = Vector.Dot(accel, dir), side = Vector.Dot(accel, left);
                int ch;
                if (Math.Abs(fwd) >= Math.Abs(side)) ch = fwd >= 0f ? 0 : 1;
                else ch = side >= 0f ? 2 : 3;
                var seq = MovementAnims != null && ch < MovementAnims.Length ? MovementAnims[ch] : Name.None;
                if (seq.IsNone && MovementAnims != null && MovementAnims.Length > 0) seq = MovementAnims[0];
                if (seq != MoveAnimSequence)
                {
                    // Channels are frame-synced to channel 4 (forward): the direction change keeps the cycle's phase.
                    MoveAnimSequence = seq;
                }
                BlendMoveAlpha(1f, blendRate);
                float rateScale = BaseMovementRate > 0f ? Ue2MaxSpeed() / BaseMovementRate : 1f;
                if (!seq.IsNone && XLevel?.Anims != null && XLevel.Anims.TryGetSequence(Mesh, seq, out var info) && info.NumFrames > 0)
                {
                    float old = MoveAnimFrame;
                    MoveAnimFrame += DeltaSeconds * rateScale * info.Rate / info.NumFrames;
                    float now = MoveAnimFrame;
                    MoveAnimFrame -= (float)Math.Floor(MoveAnimFrame);
                    // H3.8: the movement channel's notifies (KWPawn.AddFootStepsNotify's PlayFootStepsSound on the run/walk
                    // cycles) fire as the frame passes them, the wrap included. **Not the original (labelled):** one
                    // dominant channel stands for the four blended ones (class remarks), so only its notifies fire.
                    if (info.Notifys != null && info.Notifys.Length > 0 && MoveAnimAlpha > 0f)
                        foreach (var n in info.Notifys)
                            if ((n.Time > old && n.Time <= now) || (now >= 1f && n.Time + 1f > old && n.Time + 1f <= now))
                                AnimNotify(n.Function);
                }
                return;
            }
            // Not moving: ChangeAnimation when the movement anims were replaced (MovementAnims[0] none ⇒ never here),
            // the movement channels blend out (ZeroMovementAlpha 4..12); turn-in-place channels not ported.
            BlendMoveAlpha(0f, blendRate);
        }

        void BlendMoveAlpha(float target, float rate)
        {
            // USkeletalMeshInstance::UpdateBlendAlpha: alpha moves toward the target by rate per call.
            if (MoveAnimAlpha < target) MoveAnimAlpha = Math.Min(target, MoveAnimAlpha + rate);
            else if (MoveAnimAlpha > target) MoveAnimAlpha = Math.Max(target, MoveAnimAlpha - rate);
            if (MoveAnimAlpha <= 0f) { MoveAnimFrame = 0f; MoveAnimSequence = Name.None; }  // ZeroMovementAlpha: rate 0, frame 0
        }

        // ------------------------------------------------------------------------------------------------
        // Skeletal channel 1 (N10: jump takeoff / air / landing)

        /// <summary>
        /// The KW scripts play the jump on skeletal channel 1 (AnimBlendParams(1, 1.0, …, RootBone): a full-body
        /// override of the base and movement channels): takeoff (PlayJump), air-still (PlayFalling), landing
        /// (PlayLanded), then AnimBlendToAlpha(1, 0, t). **Not the original (labelled reduction):** this one extra
        /// channel is kept per pawn (sequence, frame 0..1, rate, loop, blend alpha moving toward its target); the
        /// presenter draws it over everything while its alpha is at least ½ (no per-bone blend, no tween).
        /// </summary>
        [Ue2] public Name Chan1Sequence;
        [Ue2] public float Chan1Frame, Chan1Rate, Chan1Last, Chan1Alpha, Chan1BlendTarget, Chan1BlendRate;
        [Ue2] public bool Chan1Loop, Chan1Ended;
        /// <summary>APawn OldPhysics (+0x5b0) as UpdateMovementAnimation keeps it.</summary>
        [Ue2] public byte Ue2AnimOldPhysics;

        /// <summary>Engine.Pawn.PlayJump (event; native caller, see Ue2UpdateMovementAnimation).</summary>
        [Ue2] public virtual void Ue2PlayJump() { }
        /// <summary>Engine.Pawn.PlayLandingAnimation (event, empty in Engine.Pawn; KW plays its landing in PlayLanded).</summary>
        [Ue2] public virtual void Ue2PlayLandingAnimation(float impactVel) { }
        /// <summary>The AnimEnd(1) event (UE2 AnimEnd(int Channel) with Channel 1).</summary>
        [Ue2] public virtual void Ue2AnimEndChannel1() { }

        /// <summary>PlayAnim / LoopAnim on channel 1 (USkeletalMeshInstance::PlayAnim: frame 0, rate = Rate·SeqRate/NumFrames).</summary>
        [Ue2]
        public void Ue2PlayAnimChannel1(Name sequence, float rate, bool loop)
        {
            if (sequence.IsNone || XLevel?.Anims == null || !XLevel.Anims.TryGetSequence(Mesh, sequence, out var info) || info.NumFrames <= 0) return;
            Chan1Sequence = sequence;
            Chan1Frame = 0f;
            Chan1Rate = rate * info.Rate / info.NumFrames;
            Chan1Last = 1f - 1f / info.NumFrames;
            Chan1Loop = loop;
            Chan1Ended = false;
        }

        /// <summary>AnimBlendParams(1, Alpha, …): the channel's blend alpha at once.</summary>
        [Ue2] public void Ue2SetBlendAlphaChannel1(float alpha) { Chan1Alpha = Chan1BlendTarget = alpha; Chan1BlendRate = 0f; }

        /// <summary>AnimBlendToAlpha(1, Alpha, Time): the alpha moves to <paramref name="alpha"/> over <paramref name="time"/> seconds.</summary>
        [Ue2]
        public void Ue2BlendToAlphaChannel1(float alpha, float time)
        {
            Chan1BlendTarget = alpha;
            if (time <= 0f) { Chan1Alpha = alpha; Chan1BlendRate = 0f; }
            else Chan1BlendRate = Math.Abs(alpha - Chan1Alpha) / time;
        }

        /// <summary>Advances channel 1 (frame, notifies of the sequence, AnimEnd(1) once at the end, the blend alpha).</summary>
        void Ue2TickChannel1(float dt)
        {
            if (Chan1BlendRate > 0f)
            {
                if (Chan1Alpha < Chan1BlendTarget) Chan1Alpha = Math.Min(Chan1BlendTarget, Chan1Alpha + Chan1BlendRate * dt);
                else Chan1Alpha = Math.Max(Chan1BlendTarget, Chan1Alpha - Chan1BlendRate * dt);
                if (Chan1Alpha == Chan1BlendTarget) Chan1BlendRate = 0f;
            }
            if (Chan1Sequence.IsNone || Chan1Ended || Chan1Rate <= 0f) return;
            float old = Chan1Frame, now = old + Chan1Rate * dt;
            if (XLevel?.Anims != null && XLevel.Anims.TryGetSequence(Mesh, Chan1Sequence, out var info) && info.Notifys != null)
                foreach (var n in info.Notifys)
                    if (n.Time > old && n.Time <= now) AnimNotify(n.Function);
            if (now >= Chan1Last)
            {
                if (Chan1Loop) { Chan1Frame = now - (float)Math.Floor(now / Math.Max(Chan1Last, 1e-6f)) * Chan1Last; return; }
                Chan1Frame = Chan1Last;
                Chan1Ended = true;
                Ue2AnimEndChannel1();
                return;
            }
            Chan1Frame = now;
        }

        /// <summary>APawn::GetMaxSpeed (UE2): AirSpeed flying, WaterSpeed swimming, else GroundSpeed.</summary>
        [Ue2]
        public float Ue2MaxSpeed() => Physics == EPhysics.PHYS_Flying ? AirSpeed : Physics == EPhysics.PHYS_Swimming ? WaterSpeed : GroundSpeed;
    }
}
