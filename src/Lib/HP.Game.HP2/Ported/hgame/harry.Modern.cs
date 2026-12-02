using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Not the original (modern controls on HP2, owner feedback L17 2026-11-14; docs/specs/modern-controls.md §7): the
    /// shared modern scheme (HP.Sim.ModernAim, the per-player input bit) on hgame.harry. HP2 already strafes, turns with
    /// the camera and casts while walking on the upper-body channel, so modern only changes the aim: the raw mouse/stick
    /// drives the standard camera's rotation directly (no fRotTightness lag, ModernAim rates and pitch limit), Harry faces
    /// the view yaw at once, and the spell cursor's line starts at the shoulder pivot along the view (the presentation's
    /// over-the-shoulder camera sits on that line; the cursor sparkles are hidden, the crosshair and the spell sign show).
    /// With the scheme off nothing here runs.
    /// </summary>
    public partial class harry
    {
        /// <summary>Not the original (modern controls): this player's input frames carry InputFrame.ExecModernControls.</summary>
        public bool bModernControls;

        /// <summary>Not the original (modern controls): the tick's raw mouse counts and turn/look keys or sticks ([-1, 1]).</summary>
        [NonSnapshot] public float ModernMouseX, ModernMouseY, ModernTurn, ModernLook;

        /// <summary>Not the original (modern controls): the shoulder's sideways distance (shortened by a wall) and the free
        /// distance behind the pivot (the presentation's camera stops there).</summary>
        public float ModernShoulder = ModernAim.ShoulderRight, ModernCamClear = ModernAim.MaxCameraDistance;

        /// <summary>
        /// Not the original (modern controls): the modern aim applies — the switch is on, Harry walks (PlayerWalking: the
        /// aiming of HP2 happens inside it) and his camera follows him in its standard state. Boss fights with manual
        /// aiming allow the sword. Duels use their own aiming.
        /// </summary>
        public bool ModernActive =>
            bModernControls && !bInDuelingMode && (BossTarget == null ? !bHarryUsingSword : ModernBoss) && Cam != null && !Cam.bDeleteMe
            && IsInState("PlayerWalking") && Cam.IsInState("StateStandardCam");

        // ------------------------------------------------------------------------------------------------ L69 boss fights

        /// <summary>
        /// Not the original (owner feedback L69, 2026-11-19): a boss encounter (StartBossEncounter: Ch2Skurge's Peeves,
        /// Aragog, the Basilisk, …) with the modern scheme on. The original locks Harry and the camera onto the boss
        /// (bLockedOnTarget: facing and movement around the boss, ProcessAccel; BaseCam.StateBossCam looks at the boss) and
        /// casts the forced spell at the boss whatever the aim (Cast: CastSpell(BossTarget), seeking). Here the modern aim
        /// stays: the over-the-shoulder camera (StateStandardCam with the modern rotation), Harry faces the view, moves as
        /// elsewhere (a rail boss's arena planes and the boss's push still apply) and the spell goes where the crosshair is
        /// (<see cref="ModernBossCast"/>). Encounters that fix Harry's facing or reverse the input keep the original. With the
        /// scheme off (the classic camera) the original behaviour is unchanged.
        /// </summary>
        public bool ModernBoss => bModernControls && BossTarget != null && !bInDuelingMode && !bFixedFaceDirection && !bReverseInput;

        /// <summary>Not the original (L69): the boss camera was replaced by the standard (modern) camera here.</summary>
        public bool bModernBossCam;

        /// <summary>
        /// Not the original (L69; start of PlayerWalking.PlayerTick): in a modern boss fight the boss camera
        /// (StateBossCam, set by StartBossEncounter or after a cut scene) becomes the standard camera; when the scheme is
        /// switched off during the fight, the boss camera comes back.
        /// </summary>
        internal void ModernBossCamera()
        {
            if (Cam == null || Cam.bDeleteMe) return;
            if (ModernBoss)
            {
                if (Cam.IsInState("StateBossCam")) { Cam.SetCameraMode(BaseCam.ECamMode.CM_Standard); bModernBossCam = true; }
            }
            else if (bModernBossCam)
            {
                bModernBossCam = false;
                if (BossTarget != null && bLockedOnTarget && Cam.IsInState("StateStandardCam")) Cam.SetCameraMode(BaseCam.ECamMode.CM_Boss);
            }
        }

        /// <summary>Not the original (L69): movement in a modern boss fight is the normal one (Harry's axes, Harry faces the
        /// view) — not ProcessAccel's lock onto the boss.</summary>
        public bool ModernBossMove => BossTarget != null && ModernActive;

        /// <summary>
        /// Not the original (L69): what of ProcessAccel stays in a modern boss fight — a rail boss's arena (KeepPawnInsidePlane
        /// with its four planes, as the locked branch) and the boss's push (vAdditionalAccel).
        /// </summary>
        internal Vector ModernBossAccel(Vector V)
        {
            if (bLockedOnTarget && BossTarget is BossRailMove B)
            {
                V = KeepPawnInsidePlane(V, B.v1, -B.n2);
                V = KeepPawnInsidePlane(V, B.v1, B.n1);
                V = KeepPawnInsidePlane(V, B.v2, B.n2);
                V = KeepPawnInsidePlane(V, B.v4, -B.n1);
            }
            V += vAdditionalAccel;
            vAdditionalAccel = Vector.Zero;
            return V;
        }

        /// <summary>
        /// Not the original (L69; harry.Cast in a modern boss fight): no auto-aim. The crosshair's target (the spell
        /// cursor locked on along the aim line) is cast at as anywhere else; with nothing under the crosshair, a forced
        /// boss spell (bAutoSelectSpell off, e.g. Skurge on Peeves) flies straight to the crosshair's point and hits what
        /// it meets (the original casts it at the boss, seeking, wherever Harry aims). Sword fire aims at the current
        /// crosshair trace when it launches.
        /// </summary>
        internal void ModernBossCast()
        {
            var w = Wand;
            var c = SpellCursor;
            if (w != null && c != null)
            {
                if (bHarryUsingSword) w.CastSpell(null, default, typeof(spellSwordFire));
                else if (c.IsLockedOn())
                {
                    w.CastSpell(c.aCurrentTarget, c.vTargetOffset);
                    if (!w.bAutoSelectSpell && w.LastCastedSpell != null) w.LastCastedSpell.SeekSpeed *= 0.25f;   // as the original's boss cast
                }
                else if (!w.bAutoSelectSpell)
                {
                    w.CastSpell(null, default);
                    w.LastCastedSpell?.SetSpellDirection(c.vLOS_End - w.LastCastedSpell.Location);
                }
            }
            TurnOffSpellCursor();
        }

        /// <summary>Not the original (modern controls): the shoulder pivot of the aim line.</summary>
        public Vector ModernPivot() => ModernAim.Pivot(Location, ViewRotation.Yaw, ModernShoulder);

        /// <summary>Not the original (modern controls): the aim direction (the view rotation).</summary>
        public Vector ModernAimDir() => ModernAim.Direction(ViewRotation);

        /// <summary>Not the original (modern controls, from <see cref="ReadInput"/>): the bit and the raw axes (as HP1's
        /// baseHarry.ModernReadInput).</summary>
        void ModernReadInput(in InputFrame f, float DeltaSeconds)
        {
            bModernControls = (f.ExecCustom & InputFrame.ExecModernControls) != 0;
            // The turn/look keys or sticks are read in both schemes: co-op partners turn their camera with them (L27).
            ModernTurn = f.aBaseX / (20f * InputMapping.RotSpeed);
            ModernLook = f.aLookUp / (20f * InputMapping.LookSpeed);
            if (bModernControls && DeltaSeconds > 0f)
            {
                float mouseScale = 20f / DeltaSeconds * 0.01f * InputMapping.Hp2MouseSpeed;
                ModernMouseX = mouseScale != 0f ? f.aMouseX / mouseScale : 0f;
                ModernMouseY = mouseScale != 0f ? f.aMouseY / mouseScale : 0f;
            }
            else ModernMouseX = ModernMouseY = 0f;
        }

        /// <summary>
        /// Not the original (modern controls; called by BaseCam.StateStandardCam.Tick instead of the mouse/rotation update):
        /// the camera's yaw and pitch from the raw inputs, current = destination (no lag); the pitch is clamped to
        /// ±ModernAim.MaxPitch.
        /// </summary>
        internal void ModernCamRotation(BaseCam cam, float dt)
        {
            float dYaw = ModernMouseX * ModernAim.MouseYawPerCount + ModernTurn * ModernAim.KeyYawRate * dt;
            float dPitch = ModernMouseY * ModernAim.MouseYawPerCount + ModernLook * ModernAim.KeyPitchRate * dt;
            if (bInvertMouse) dPitch = -dPitch;
            var r = cam.rCurrRotation;
            r.Yaw = (r.Yaw + (int)dYaw) & 0xffff;
            r.Pitch = ModernAim.ClampPitch(ModernAim.SignedPitch(r.Pitch) + (int)dPitch);
            r.Roll = 0;
            cam.rDestRotation = r;
            cam.rCurrRotation = r;
            cam.vForward = Normal(r.Vector());
            cam.SetFinalRotation(r);
        }

        /// <summary>
        /// Not the original (modern controls; end of PlayerTick): Harry faces the view yaw at once, then the shoulder pivot
        /// and the free camera distance (world line checks, as HP1's Harry.ModernUpdatePivot).
        /// </summary>
        internal void ModernAfterPlayerTick()
        {
            if (!ModernActive) return;
            SetRotation(new Rotator(0, ViewRotation.Yaw, Rotation.Roll));
            DesiredRotation = Rotation;
            var head = new Vector(Location.X, Location.Y, Location.Z + ModernAim.PivotHeight);
            var full = ModernAim.Pivot(Location, ViewRotation.Yaw, ModernAim.ShoulderRight + 4f);
            if (Trace(out var hl, out _, full, head, false) != null) ModernShoulder = System.Math.Max(0f, VSize(hl - head) - 4f);
            else ModernShoulder = ModernAim.ShoulderRight;
            if (ModernShoulder > ModernAim.ShoulderRight) ModernShoulder = ModernAim.ShoulderRight;
            var pivot = ModernPivot();
            var back = pivot - ModernAimDir() * ModernAim.MaxCameraDistance;
            ModernCamClear = Trace(out var bl, out _, back, pivot, false) != null ? VSize(bl - pivot) : ModernAim.MaxCameraDistance;
        }
    }
}
