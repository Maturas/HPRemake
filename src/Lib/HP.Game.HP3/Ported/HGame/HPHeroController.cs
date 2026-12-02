using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// Hand port of HGame.HPHeroController (work/hp3/src/HGame/HPHeroController.uc) and HGame.HPPlayerInput — H3.2,
    /// the parts the hero's walking needs: bShouldSnapRotation (the camera pitch snaps while walking and moving, not
    /// while aiming), ArrowKeysPitch, PlayerTick (Super, then the JacobsLadder cheat's camera effect: **not ported**,
    /// only reached after the exec), HPPlayerInput (savedBFlap). HarryController (the class heroes spawn) adds nothing.
    /// Not ported here: Buckbeak/hopping/retractum/boss states, menus and the cheat execs.
    /// </summary>
    public partial class HPHeroController
    {
        /// <summary>Ask the session to restore the party's latest checkpoint from the selected slot.</summary>
        public virtual void LoadLastSavegame() => kwGame.Hp3Game.NoteLoadRequest(XLevel);

        public override void Global_Fire(float strength)
        {
            base.Global_Fire(strength);
            if (IsInState("PlayerWalking")) (Pawn as kwGame.KWPawn)?.ThrowCarryingActor();
        }

        /// <summary>HGame.HPHeroController.bShouldSnapRotation: the pawn walks, fire is not held and it moves in X/Y.</summary>
        public override bool Global_bShouldSnapRotation()
        {
            if (Pawn != null)
                return Pawn.Physics == EPhysics.PHYS_Walking && bFire == 0 && (Pawn.Velocity.X != 0f || Pawn.Velocity.Y != 0f);
            return false;
        }

        /// <summary>HGame.HPHeroController.ArrowKeysPitch: only while fire is held (and bArrowKeysPitch). The script
        /// falls off the end otherwise (returns false).</summary>
        public override bool Global_ArrowKeysPitch() => bArrowKeysPitch && bFire != 0;

        /// <summary>HGame.HPHeroController.PlayerTick (event): Super; the JacobsLadder cheat (jlTime) is not ported.</summary>
        public override void Global_PlayerTick(float DeltaTime)
        {
            base.Global_PlayerTick(DeltaTime);
            if (jlTime != 0f) Unported.Call("HGame.HPHeroController.PlayerTick(jlTime)");
        }

        /// <summary>HGame.HPPlayerInput.PlayerInput: Super (KWPlayerInput), savedBFlap = bFlap.</summary>
        public override void PlayerInputEvent(float DeltaTime)
        {
            base.PlayerInputEvent(DeltaTime);
            savedBFlap = bFlap;
        }
    }
}
