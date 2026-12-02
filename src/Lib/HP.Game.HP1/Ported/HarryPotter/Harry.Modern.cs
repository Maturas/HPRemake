using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2): Harry's modern movement
    /// and casting. Strafing relative to the view yaw, mouse/stick yaw and pitch, casting while moving with the wand
    /// animations on the upper-body channel (as HP2's hgame.harry.PlayerWalking.StartAiming / hgame.cHarryAnimChannel
    /// do), the spell launched along the crosshair ray. Only reached while <see cref="baseHarry.ModernActive"/>; the
    /// original code paths are untouched otherwise.
    /// </summary>
    public partial class Harry
    {
        /// <summary>Not the original (modern controls): the current cast plays wave/cast on the upper-body channel.</summary>
        public bool bModernAimChannel;
        /// <summary>Not the original (modern controls): Cast() was called for the current modern cast.</summary>
        public bool bModernCastDone;
        /// <summary>Not the original (modern controls): HarryAnimType before the modern cast set AT_Combine.</summary>
        public EAnimType ModernSavedAnimType;

        /// <summary>Not the original (modern controls): the original's Cast notify time of 'cast' (HPModels skHarry anim data).</summary>
        public const float CastNotifyDefault = 0.1f;

        // ------------------------------------------------------------------------------------------
        // Rotation and movement

        /// <summary>
        /// Not the original (modern controls, §2.3): replaces HarryPotter.Harry.UpdateRotation while modern: the raw mouse
        /// counts and turn/look keys or sticks move the view yaw and pitch directly (no turn lag, also in the air); Harry
        /// faces the view yaw (no pitch). ViewShake and its hand-off to the camera actor are the original's
        /// (HarryPotter.Harry.UpdateRotation). Then the shoulder pivot and the free camera distance are updated.
        /// </summary>
        public void ModernUpdateRotation(float DeltaTime)
        {
            float dYaw = ModernMouseX * ModernAim.MouseYawPerCount + ModernTurn * ModernAim.KeyYawRate * DeltaTime;
            float dPitch = ModernMouseY * ModernAim.MouseYawPerCount + ModernLook * ModernAim.KeyPitchRate * DeltaTime;
            if (bReverseInput) dYaw = -dYaw;    // as the original's aTurn = -aTurn (HarryPotter.Harry.PlayerWalking.PlayerMove)
            var v = ViewRotation;
            v.Yaw = (v.Yaw + Int(dYaw)) & 0xffff;
            v.Pitch = ModernAim.ClampPitch(ModernAim.SignedPitch(v.Pitch) + Int(dPitch)) & 0xffff;
            DesiredRotation = v;
            ViewRotation = v;

            Rotator newRotation = ViewRotation;
            ViewShake(DeltaTime);
            if (ViewTarget != null)
            {
                newRotation = ViewTarget.Rotation + ViewRotation - newRotation;
                newRotation.Roll = newRotation.Roll & 0xffff;
                ViewTarget.SetRotation(newRotation);
            }
            SetRotation(new Rotator(0, ViewRotation.Yaw, Rotation.Roll));
            DesiredRotation = Rotation;
            ModernUpdatePivot();
        }

        /// <summary>
        /// Not the original (modern controls): the shoulder pivot's sideways distance (a wall on Harry's right shortens it,
        /// so the aim ray and the camera never start inside a wall) and the free distance behind the pivot along the aim
        /// ray (the over-the-shoulder camera stops there). World line checks only (level and movers).
        /// </summary>
        void ModernUpdatePivot()
        {
            var head = new Vector(Location.X, Location.Y, Location.Z + ModernAim.PivotHeight);
            var full = ModernAim.Pivot(Location, ViewRotation.Yaw, ModernAim.ShoulderRight + 4f);
            if (Trace(out var hl, out _, full, head, false) != null)
                ModernShoulder = UMath.FMax(0f, VSize(hl - head) - 4f);
            else ModernShoulder = ModernAim.ShoulderRight;
            if (ModernShoulder > ModernAim.ShoulderRight) ModernShoulder = ModernAim.ShoulderRight;
            var pivot = ModernPivot();
            var back = pivot - ModernAimDir() * ModernAim.MaxCameraDistance;
            ModernCamClear = Trace(out var bl, out _, back, pivot, false) != null ? VSize(bl - pivot) : ModernAim.MaxCameraDistance;
        }

        /// <summary>
        /// Not the original (modern controls, §2.4): the acceleration of HP2's hgame.harry.PlayerWalking.PlayerMove —
        /// aForward and aStrafe ×0.08 relative to Harry's yaw — with HP1's bReverseInput and bKeepStationary rules
        /// (HarryPotter.Harry.PlayerWalking.PlayerMove). aForward is the raw aBaseY (the original also adds the mouse Y).
        /// </summary>
        public Vector ModernAccel()
        {
            float fwd = ModernForward, strafe = aStrafe;
            if (bReverseInput)
            {
                fwd = Abs(fwd * 2f);
                strafe = -strafe;
            }
            fwd *= 0.08f;
            strafe *= 0.08f;
            if (bKeepStationary) { fwd = 0f; strafe = 0f; }
            aForward = fwd;
            aStrafe = strafe;
            aTurn = 0f;
            aLookUp = 0f;
            GetAxes(Rotation, out var X, out var Y, out _);
            Vector NewAccel = fwd * X + strafe * Y;
            NewAccel.Z = 0f;
            return NewAccel;
        }

        /// <summary>
        /// Not the original (modern controls): the run loop for the acceleration direction, as HarryPotter.Harry.PlayRunning
        /// picks it (forward 'run', back 'runback', sideways 'StrafeRight'/'StrafeLeft').
        /// </summary>
        public Name ModernRunAnim()
        {
            GetAxes(Rotation, out var X, out var Y, out _);
            Vector Dir = Normal(Acceleration);
            if (Dot(Dir, X) < 0.75f && Dir != Vector.Zero)
            {
                if (Dot(Dir, X) < -0.75f) return "runback";
                return Dot(Dir, Y) > 0f ? "StrafeRight" : "StrafeLeft";
            }
            return "run";
        }

        static bool IsRunLoop(Name n) => n == "run" || n == "runback" || n == "StrafeLeft" || n == "StrafeRight";

        /// <summary>
        /// Not the original (modern controls): PlayerWalking while modern — rotation, acceleration, then the original
        /// ProcessMove (jump, crouch, animation selection). A running Harry whose direction changes switches the run loop
        /// at once (the original waits for the loop's AnimEnd, which with tank controls only ever meant forward/back).
        /// </summary>
        public void ModernWalkingMove(float DeltaTime)
        {
            Vector NewAccel = ModernAccel();
            Rotator OldRotation = Rotation;
            ModernUpdateRotation(DeltaTime);
            PlayerWalking.WalkingProcessMove(this, DeltaTime, NewAccel, OldRotation - Rotation);
            if (Physics == EPhysics.PHYS_Walking && !bIsCrouching && !bIsWalking && Acceleration != Vector.Zero && IsRunLoop(AnimSequence))
            {
                Name want = ModernRunAnim();
                if (want != AnimSequence)
                {
                    LoopAnim(want, 1f, 0.15f, 0f, HarryAnimType);
                    bMovingBackwards = want == "runback";
                }
            }
        }

        /// <summary>
        /// Not the original (modern controls, §2.5): playeraiming while modern — Harry keeps moving and turning (the
        /// original's playeraiming.PlayerMove stops him); jumping is allowed; the legs (main channel) play the run/strafe
        /// loop or 'breath' while the wand animations run on the upper-body channel.
        /// </summary>
        public void ModernAimingMove(float DeltaTime)
        {
            Vector NewAccel = ModernAccel();
            Rotator OldRotation = Rotation;
            ModernUpdateRotation(DeltaTime);
            Acceleration = NewAccel;
            bIsTurning = Abs((OldRotation - Rotation).Yaw / DeltaTime) > 5000f;
            if (bPressedJump)
            {
                DoJump();
                bPressedJump = false;
            }
            if (Physics != EPhysics.PHYS_Walking) return;
            Name want;
            if (Acceleration != Vector.Zero) want = ModernRunAnim();
            else if (Velocity.X * Velocity.X + Velocity.Y * Velocity.Y < 1000f) want = "breath";
            else want = IsRunLoop(AnimSequence) ? AnimSequence : (Name)"breath";
            // K2 (owner feedback FB1119): PlayerWalking starts 'run' as a one-shot (its AnimEnd loops it); in playeraiming no
            // AnimEnd restarts it, so a run that was playing when the aim began ran out and froze on its last frame while
            // Harry kept moving. The loop is (re)started unless it is already looping.
            if (want == AnimSequence && bAnimLoop && IsAnimating()) return;
            // A one-shot (landing, the original's full-body wave if the modern switch came on mid-aim) finishes first.
            if (!IsRunLoop(AnimSequence) && AnimSequence != "breath" && AnimSequence != "wave" && IsAnimating() && !bAnimLoop) return;
            LoopAnim(want, want == "breath" ? 0.4f : 1f, 0.2f, 0f, HarryAnimType);
            bMovingBackwards = want == "runback";
        }

        // ------------------------------------------------------------------------------------------
        // Casting on the upper-body channel

        /// <summary>
        /// Not the original (modern controls): the cast starts on the upper-body channel (HP2:
        /// hgame.harry.PlayerWalking.StartAiming → hgame.cHarryAnimChannel.stateCasting): 'wave' loops on 'harry spine1'
        /// down, Harry combines it with his own (leg) animation. False (original path) without a usable channel.
        /// </summary>
        public bool ModernBeginAimChannel()
        {
            bModernAimChannel = false;
            bModernCastDone = false;
            var ch = HarryAnimChannel;
            if (!ModernActive || ch == null || ch.bDeleteMe || !ch.IsInState("stateIdle")) return false;
            bModernAimChannel = true;
            ModernSavedAnimType = HarryAnimType;
            HarryAnimType = EAnimType.AT_Combine;
            ch.LoopAnim("wave", 1f, 0.2f);
            return true;
        }

        /// <summary>
        /// Not the original (modern controls): the release — 'cast' at double speed on the channel (bCastFastSpells: from
        /// frame 0.09 at rate 3, as the original's playeraiming code).
        /// </summary>
        public void ModernReleaseCast()
        {
            var ch = HarryAnimChannel;
            if (ch == null || ch.bDeleteMe) return;
            ch.PlayAnim("cast", 2.0f, 0.1f);
            if (bCastFastSpells)
            {
                ch.AnimFrame = 0.09f;
                ch.AnimRate = 3f;
            }
        }

        /// <summary>
        /// Not the original (modern controls): the original's 'cast' notify (Cast) polled on the channel's frame — HP2
        /// forwards it from the channel (hgame.cHarryAnimChannel.Cast). True once the cast animation is 95 % through
        /// (the original's end condition) or the channel cannot play it.
        /// </summary>
        public bool ModernCastStep()
        {
            var ch = HarryAnimChannel;
            bool playing = ch != null && !ch.bDeleteMe && ch.AnimSequence == "cast" && ch.IsAnimating();
            if (!bModernCastDone && (!playing || ch.AnimFrame >= ModernCastNotifyTime()))
            {
                bModernCastDone = true;
                Cast();
            }
            return !playing || ch.AnimFrame >= 0.95f;
        }

        /// <summary>The Cast notify time of Harry's 'cast' sequence (anim data), 0.1 without data.</summary>
        float ModernCastNotifyTime()
        {
            if (XLevel?.Anims != null && !Mesh.IsNone && XLevel.Anims.TryGetSequence(Mesh, "cast", out var seq) && seq.Notifys != null)
                foreach (var n in seq.Notifys)
                    if (n.Function == "Cast") return n.Time;
            return CastNotifyDefault;
        }

        /// <summary>
        /// Not the original (modern controls): the channel stops overriding the upper body (no sequence, as before the
        /// cast) and Harry's animation type is restored (HP2: hgame.harry.StopAiming). Called by playeraiming.EndState.
        /// </summary>
        public void ModernEndAimChannel()
        {
            if (!bModernAimChannel) return;
            bModernAimChannel = false;
            HarryAnimType = ModernSavedAnimType;
            var ch = HarryAnimChannel;
            if (ch == null || ch.bDeleteMe || !ch.IsInState("stateIdle")) return;
            ch.AnimSequence = Name.None;
            ch.AnimRate = 0f;
            ch.TweenRate = 0f;
            ch.AnimFrame = 0f;
            ch.bAnimLoop = false;
        }

        /// <summary>
        /// Not the original (modern controls, §2.6): the spell starts towards the crosshair's victim (its box centre) or the
        /// aim point (the reticle), instead of HarryPotter.Harry.AdjustAim's "horizontal along Harry's yaw, the target's Z".
        /// </summary>
        public Rotator ModernAdjustAim(Vector projStart)
        {
            Vector aim;
            if (rectarget != null && !rectarget.bDeleteMe)
            {
                if (rectarget.Victim != null && !rectarget.Victim.bDeleteMe) aim = rectarget.Victim.GetWorldCollisionBox(true).Center;
                else aim = rectarget.Location;
            }
            else aim = ModernPivot() + ModernAimDir() * 512f;
            Vector dir = Normal(aim - projStart);
            if (dir == Vector.Zero) dir = ModernAimDir();
            return ToRotator(dir);
        }
    }
}
