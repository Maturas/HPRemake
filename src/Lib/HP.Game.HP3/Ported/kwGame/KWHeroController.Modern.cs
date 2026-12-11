using HP.Game.HP3.HGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.9 T10 — **Not the original (modern controls on HP3, owner feedback FB1119 T10; docs/specs/modern-controls.md
    /// §7):** the shared modern scheme (HP.Sim.ModernAim, the per-player input bit InputFrame.ExecModernControls, the
    /// presentation's over-the-shoulder camera and crosshair) on kwGame.KWHeroController, the same options and behaviour
    /// as HP1/HP2's. HP3's PC controls already strafe with WSAD relative to the camera and turn the camera with the
    /// mouse; the modern rules change, while the hero walks with the camera in its standard follow state: the raw mouse/stick drives the BaseCam's rotation directly (no fRotTightness lag, no snap or lock-cone pull,
    /// ModernAim rates, pitch within ±ModernAim.MaxPitch), the hero faces the view yaw at once, and the spell cursor's
    /// line of sight starts at the shoulder pivot along the view (the over-the-shoulder camera sits on that line, so the
    /// screen centre is the aim; the original locks on with the same cursor rules). With the setting off nothing here
    /// runs and the original code paths are unchanged.
    /// </summary>
    public partial class KWHeroController
    {
        /// <summary>Not the original (modern controls): this player's input frames carry InputFrame.ExecModernControls.</summary>
        public bool bModernControls;

        /// <summary>Not the original (modern controls): the tick's raw mouse counts and turn/look keys or sticks ([-1, 1]).</summary>
        [NonSnapshot] public float ModernMouseX, ModernMouseY, ModernTurn, ModernLook;

        /// <summary>Not the original (modern controls): the shoulder's sideways distance (shortened by a wall) and the free
        /// distance behind the pivot (the presentation's camera stops there).</summary>
        public float ModernShoulder = ModernAim.ShoulderRight, ModernCamClear = ModernAim.MaxCameraDistance;

        /// <summary>
        /// Not the original (modern controls): the modern rules apply — the setting is on, the controller walks its pawn
        /// (PlayerWalking) through the BaseCam, the camera follows it in StateStandardCam outside a transition and
        /// without rotation sync (creature control, boss offsets keep the original). A cut scene that takes control moves
        /// the camera out of StateStandardCam; scenes that only talk while the player plays (the Alohomora tutorial's
        /// lines) keep the modern rules.
        /// FB1210 D3: StateNoPawnMoveCanTurn counts as PlayerWalking — it extends Engine.PlayerController.PlayerWalking
        /// (the original's IsInState('PlayerWalking') is true in it; the scaffold does not model that cross-class parent,
        /// so the sim's IsInState is not): the hero held by a DementorManager (Lupin's cellar trap, HP3_Adv2ExpPatronum;
        /// HP3_DementorBattle) or carried by a corral mover cannot walk but turns, aims and casts, with the modern rules.
        /// </summary>
        public bool ModernActive =>
            bModernControls && Pawn != null && !Pawn.bDeleteMe && bUseBaseCam && Camera != null && !Camera.bDeleteMe
            && (IsInState("PlayerWalking") || IsInState("StateNoPawnMoveCanTurn")) && Camera.IsInState("StateStandardCam")
            && !Camera.bTransitioning && !Camera.bSyncRotationWithTarget;

        /// <summary>Not the original (modern controls): the shoulder pivot of the aim line (the view yaw).</summary>
        public Vector ModernPivot() => ModernAim.Pivot(Pawn.Location, rCameraRot().Yaw, ModernShoulder);

        /// <summary>Not the original (modern controls): the aim direction (the view rotation).</summary>
        public Vector ModernAimDir() => ModernAim.Direction(rCameraRot());

        /// <summary>Not the original (modern controls, from ReadInput): the bit and the raw axes (as HP2's
        /// harry.ModernReadInput, with HP3's input scales: InputMapping.ToKwUe2).</summary>
        void ModernReadInput(in InputFrame f, float DeltaSeconds)
        {
            bModernControls = (f.ExecCustom & InputFrame.ExecModernControls) != 0;
            if (!bModernControls || DeltaSeconds <= 0f) { ModernMouseX = ModernMouseY = ModernTurn = ModernLook = 0f; return; }
            float scale = 20f / DeltaSeconds;
            float mouseScale = scale * 0.01f * InputMapping.MouseSpeed;
            ModernMouseX = mouseScale != 0f ? f.aMouseX / mouseScale : 0f;
            ModernMouseY = mouseScale != 0f ? f.aMouseY / mouseScale : 0f;
            ModernTurn = f.aArrowRight / (scale * InputMapping.Hp3TurnSpeedBase);
            ModernLook = f.aLookUp / (20f * InputMapping.Hp3LookSpeed);
        }

        /// <summary>
        /// Not the original (modern controls; BaseCam.StateStandardCam.ApplyInput instead of the mouse → destination
        /// rotation): the camera's yaw and pitch from the raw inputs, current = destination (no lag); the pitch is clamped
        /// to ±ModernAim.MaxPitch.
        /// </summary>
        internal void ModernCamRotation(BaseCam cam, float dt)
        {
            float dYaw = ModernMouseX * ModernAim.MouseYawPerCount + ModernTurn * ModernAim.KeyYawRate * dt;
            float dPitch = ModernMouseY * ModernAim.MouseYawPerCount + ModernLook * ModernAim.KeyPitchRate * dt;
            if (InvertMouse()) dPitch = -dPitch;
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
        /// Not the original (modern controls; end of PlayerTick): the hero faces the view yaw at once; then the shoulder
        /// pivot and the free camera distance (world line checks, as HP2's harry.ModernAfterPlayerTick).
        /// </summary>
        void ModernAfterPlayerTick()
        {
            if (!ModernActive) return;
            var yaw = rCameraRot().Yaw;
            var face = new Rotator(0, yaw, Pawn.Rotation.Roll);
            Pawn.SetRotation(face);
            Pawn.DesiredRotation = face;
            var loc = Pawn.Location;
            var head = new Vector(loc.X, loc.Y, loc.Z + ModernAim.PivotHeight);
            var full = ModernAim.Pivot(loc, yaw, ModernAim.ShoulderRight + 4f);
            if (Trace(out var hl, out _, full, head, false) != null) ModernShoulder = System.Math.Max(0f, VSize(hl - head) - 4f);
            else ModernShoulder = ModernAim.ShoulderRight;
            if (ModernShoulder > ModernAim.ShoulderRight) ModernShoulder = ModernAim.ShoulderRight;
            var pivot = ModernPivot();
            var back = pivot - ModernAimDir() * ModernAim.MaxCameraDistance;
            ModernCamClear = Trace(out var bl, out _, back, pivot, false) != null ? VSize(bl - pivot) : ModernAim.MaxCameraDistance;
        }
    }
}
