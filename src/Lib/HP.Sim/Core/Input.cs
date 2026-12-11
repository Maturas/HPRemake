namespace HP.Sim
{
    /// <summary>
    /// One player's input for one tick, in the units of Engine.PlayerPawn's input variables after UInput::ReadInput
    /// (keyboard axes arrive pre-scaled: HP1 binds MoveForward to aBaseY with Speed=+300, which the input system turns
    /// into 6000 per held tick, see docs/specs/sim-core.md §6). Button bytes are 0/1 like the UnrealScript `input byte`s.
    /// Exec commands bound to keys (Jump, Fire, ...) are flags that fire once before the tick.
    /// </summary>
    public struct InputFrame
    {
        // input float axes (PlayerPawn.uc)
        public float aBaseX, aBaseY, aBaseZ, aMouseX, aMouseY, aForward, aTurn, aStrafe, aUp, aLookUp, aExtra0, aExtra1;
        // input byte buttons
        public byte bStrafe, bSnapLevel, bLook, bFreeLook, bRun, bDuck, bFire, bAltFire, bExtra0, bExtra1, bExtra2, bExtra3;
        /// <summary>exec Jump (PlayerPawn.Jump → bPressedJump).</summary>
        public bool ExecJump;
        /// <summary>exec Fire / AltFire pressed this tick.</summary>
        public bool ExecFire, ExecAltFire;
        /// <summary>Game-specific exec bits for ported classes (meaning defined by the game layer).</summary>
        public uint ExecCustom;
        /// <summary>ExecCustom bit (held, not an edge) for HP2's skip key (DeviceButtons.SkipCutScene → harry.bSkipCutScene). H2.2.</summary>
        public const uint ExecSkipCutScene = 0x80000000u;
        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13): ExecCustom bit (held, not an edge) set in every frame of a
        /// player who uses the modern control scheme (DeviceButtons.ModernControls; docs/specs/modern-controls.md §2.1).
        /// </summary>
        public const uint ExecModernControls = 0x40000000u;
        /// <summary>ExecCustom bit (held) for HP2's potion key (DeviceButtons.DrinkPotion → harry.bDrinkWiggenwell). H2.9.</summary>
        public const uint ExecDrinkPotion = 0x20000000u;
        /// <summary>ExecCustom bits (held) for HP2's duel keys (DeviceButtons.Duel* → harry.bDuelRictusempra /
        /// bDuelMimblewimble / bDuelExpelliarmus / bDuelCycleSpell). H2.9 (hp2duel).</summary>
        public const uint ExecDuelRictusempra = 0x10000000u, ExecDuelMimblewimble = 0x08000000u, ExecDuelExpelliarmus = 0x04000000u, ExecDuelCycleSpell = 0x02000000u;
        /// <summary>
        /// Not the original (co-op gather triggers, owner 2026-11-19, docs/specs/coop-rules.md §8): ExecCustom bit (an
        /// edge: the tick the teleport button went down, DeviceButtons.CoopTeleport) — teleport to the party member waiting
        /// at a held party volume. Read by World.CoopSync; no game class reacts to it.
        /// </summary>
        public const uint ExecCoopTeleport = 0x01000000u;
        /// <summary>
        /// HP3: ExecCustom bit (an edge: the tick the Use button went down, DeviceButtons.Use) for HP3 defuser.ini's
        /// "Enter = Use | BypassCutscene | EndCreaturePossess" — read by HGame.HPHeroController as exec EndCreaturePossess
        /// (the cut-scene bypass of the same key is the presentation's, Hp3HudOverlay). hp3content11.
        /// </summary>
        public const uint ExecHp3Use = 0x00800000u;
        // HP1 broom input variables (HPBase.baseHarry `input` vars, bound in DefUser.ini; M4.8): axes for mouse/joystick,
        // buttons for keyboard/digital pad.
        public float aBroomYaw, aBroomPitch;
        public byte bBroomYawLeft, bBroomYawRight, bBroomPitchUp, bBroomPitchDown, bBroomBoost, bBroomBrake, bBroomAction;
        // HP3 (KW-UE2) input variables of kwGame.KWHeroController (var input float aArrowUp, aArrowRight; bound to the
        // arrow keys in HP3 defuser.ini). H3.2.
        public float aArrowUp, aArrowRight;
        /// <summary>HP3: HGame.HPHeroController's `input byte bFlap` — defuser.ini binds RightMouse/Ctrl/Space to
        /// "Jump | WingFlap | bWingFlap" and bWingFlap is "Button bFlap | AltFire", so it is held while the jump key is
        /// (Buckbeak's flight flaps while it is held: AviforPawn.bHoldButtonToFlap). hp3content4.</summary>
        public byte bFlap;

        public static readonly InputFrame Empty = default;
    }
}
