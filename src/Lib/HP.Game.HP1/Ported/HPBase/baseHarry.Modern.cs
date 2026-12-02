using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md): the per-player switch and the
    /// raw inputs of the modern control scheme, and the shoulder pivot / aim ray shared by Harry's movement
    /// (HarryPotter/Harry.Modern.cs), the aiming reticle (Target.Modern.cs) and the presentation. With the scheme off
    /// none of this changes what the simulation does.
    /// </summary>
    public partial class baseHarry
    {
        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13): this player's input frames carry
        /// InputFrame.ExecModernControls (set every tick by <see cref="ModernReadInput"/>).
        /// </summary>
        public bool bModernControls;

        /// <summary>Not the original (modern controls): the modern rules applied last tick (leaving them levels the view pitch).</summary>
        public bool bModernWasActive;

        /// <summary>
        /// Not the original (modern controls): the tick's raw inputs, kept before Engine.PlayerPawn.PlayerInput mixes the
        /// mouse into aTurn/aForward: mouse counts, the turn and look keys/sticks normalised to [-1, 1], aBaseY (UE1 units).
        /// Rewritten every tick before use, so not saved.
        /// </summary>
        [NonSnapshot] public float ModernMouseX, ModernMouseY, ModernTurn, ModernLook, ModernForward;

        /// <summary>
        /// Not the original (modern controls): the shoulder pivot's sideways distance this tick (ModernAim.ShoulderRight,
        /// shortened when a wall is closer) and the free distance behind the pivot along the aim ray (presentation: the
        /// over-the-shoulder camera never goes further). Computed by Harry's modern rotation update.
        /// </summary>
        public float ModernShoulder = ModernAim.ShoulderRight, ModernCamClear = ModernAim.MaxCameraDistance;

        /// <summary>
        /// Not the original (modern controls): the modern rules apply now — the switch is on, Harry walks or aims
        /// (HarryPotter.Harry PlayerWalking / playeraiming, also as redeclared by Hub4.InvisibleHarry) and none of the
        /// original's own steering modes is active (boss lock-on, fixed facing, screen-relative movement). Broom Harry
        /// never (its PlayerWalking is the broom flight).
        /// </summary>
        public bool ModernActive =>
            bModernControls && this is Harry && !(this is BroomHarry) && !bLockedOnTarget && !bFixedFaceDirection && !bScreenRelativeMovement
            && (IsInState("PlayerWalking") || IsInState("playeraiming"));

        /// <summary>Not the original (modern controls): the shoulder pivot the aim ray and the presentation camera start from.</summary>
        public Vector ModernPivot() => ModernAim.Pivot(Location, ViewRotation.Yaw, ModernShoulder);

        /// <summary>Not the original (modern controls): the aim direction (ViewRotation as a unit vector).</summary>
        public Vector ModernAimDir() => ModernAim.Direction(ViewRotation);

        /// <summary>
        /// Not the original (modern controls, called by <see cref="ReadInput"/> before the Fire/AltFire execs): reads the
        /// scheme bit and the raw axes; leaving the modern rules levels the view pitch (the original never pitches Harry's
        /// view while walking).
        /// </summary>
        void ModernReadInput(in InputFrame f, float DeltaSeconds)
        {
            bModernControls = (f.ExecCustom & InputFrame.ExecModernControls) != 0;
            if (bModernControls)
            {
                // UInput (sim-core §6): mouse aMouseX = (20/dt)·0.01·Speed·counts; held keys/sticks = (20/dt)·Speed·v·dt.
                float mouseScale = 20f / DeltaSeconds * 0.01f * InputMapping.MouseSpeed;
                ModernMouseX = mouseScale != 0f ? aMouseX / mouseScale : 0f;
                ModernMouseY = mouseScale != 0f ? aMouseY / mouseScale : 0f;
                ModernTurn = aBaseX / (20f * InputMapping.RotSpeed);
                ModernLook = aLookUp / (20f * InputMapping.LookSpeed);
                ModernForward = aBaseY;
            }
            else ModernMouseX = ModernMouseY = ModernTurn = ModernLook = ModernForward = 0f;
            bool active = ModernActive;
            if (bModernWasActive && !active)
            {
                var v = ViewRotation;
                v.Pitch = 0;
                ViewRotation = v;
            }
            bModernWasActive = active;
        }
    }
}
