using System;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Digital inputs of one player, named after the UE1/HP1 input buttons and exec aliases
    /// (HP1\System\DefUser.ini [Engine.Input] Aliases; Engine.PlayerPawn "var input byte" buttons).
    /// </summary>
    [Flags]
    public enum PlayerButtons : uint
    {
        None = 0,
        /// <summary>Alias Jump: "Jump | Axis aUp Speed=+300.0" (exec Jump on press; RightMouse / Ctrl in DefUser.ini).</summary>
        Jump = 1 << 0,
        /// <summary>Alias Fire: "Button bFire | Fire".</summary>
        Fire = 1 << 1,
        /// <summary>Alias AltFire: "Button bAltFire | AltFire" (HP1 casts with it: LeftMouse / Alt in DefUser.ini).</summary>
        AltFire = 1 << 2,
        /// <summary>Not a UE1 alias: the "use/interact" button HP1 does not bind (reserved for co-op/modern use).</summary>
        Use = 1 << 3,
        /// <summary>Alias Duck: "Button bDuck | Axis aUp Speed=-300.0".</summary>
        Duck = 1 << 4,
        /// <summary>Alias Walking: "Button bRun".</summary>
        Run = 1 << 5,
        /// <summary>Alias Look: "Button bLook".</summary>
        Look = 1 << 6,
        /// <summary>HP1 broom boost (DefUser.ini: RightMouse, A → Button bBroomBoost; HP.Sim DeviceButtons.BroomBoost). M4.8.</summary>
        BroomBoost = 1 << 7,
        /// <summary>HP1 broom brake (DefUser.ini: Z → Button bBroomBrake; AltFire also brakes in the simulation). M4.8.</summary>
        BroomBrake = 1 << 8,
        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13; docs/specs/modern-controls.md §2.1): held in every frame of
        /// a player who uses the modern control scheme (HP.Sim DeviceButtons.ModernControls, bit 10; bit 9 is HP.Sim's HP2
        /// cut-scene skip key). The simulation reads it per player and per tick, so it is deterministic and replicated.
        /// </summary>
        ModernControls = 1 << 10,
        /// <summary>
        /// HP2's cut-scene skip key (hgame.harry input byte bSkipCutScene, DefUser.ini Enter; HP.Sim DeviceButtons.SkipCutScene,
        /// bit 9): held while a cut scene runs, hgame.harry.PlayerInput fast-forwards it (HPConsole.StartFastForward).
        /// </summary>
        SkipCutScene = 1 << 9,
        /// <summary>HP2's potion key (hgame.harry input byte bDrinkWiggenwell, DefUser.ini Q; HP.Sim DeviceButtons.DrinkPotion,
        /// bit 11): drinks a Wiggenweld potion while walking (hgame.harry.PlayerInput → DoDrinkWiggenwell). H2.9.</summary>
        DrinkPotion = 1 << 11,
        /// <summary>HP2's duel spell keys (hgame.harry input bytes bDuelRictusempra / bDuelMimblewimble / bDuelExpelliarmus,
        /// DefUser.ini 1/2/3; HP.Sim DeviceButtons bits 12–14). H2.9 (hp2duel).</summary>
        DuelRictusempra = 1 << 12, DuelMimblewimble = 1 << 13, DuelExpelliarmus = 1 << 14,
        /// <summary>HP2's duel spell cycle (hgame.harry bDuelCycleSpell, DefUser.ini Space and RightMouse; HP.Sim bit 15).</summary>
        DuelCycleSpell = 1 << 15,
        /// <summary>Not the original (co-op gather triggers, owner 2026-11-19, docs/specs/coop-rules.md §8): teleport to the
        /// party member frozen at a held party volume (HP.Sim DeviceButtons.CoopTeleport, bit 16; its own remappable action).</summary>
        CoopTeleport = 1u << 16,
    }

    /// <summary>
    /// One player's input for one 60 Hz simulation tick — the only thing a device contributes to the simulation.
    ///
    /// Axis names mirror the UE1 PlayerPawn input axes (Engine.PlayerPawn "var input float aForward, aTurn, aStrafe,
    /// aUp, aLookUp"), but the values are DEVICE-NORMALISED, not UInput-scaled: each axis is in [−1, 1] (full key
    /// press or full stick deflection = ±1). The simulation's input path applies the original's per-alias speeds
    /// (DefUser.ini: MoveForward aBaseY +300, MoveBackward aBaseY −150, StrafeLeft/Right aStrafe ∓300, RotLeft/Right
    /// aBaseX ∓150, LookUp/LookDown aLookUp ±100, Jump/Duck aUp ±300) and UInput's DeltaTime scaling, so the
    /// faithful numbers live in one place (HP.Sim), not in every input device.
    /// • aForward ↔ aBaseY (forward +), aStrafe (right +), aTurn ↔ aBaseX (turn right +), aLookUp (up +),
    ///   aUp (jump +1 / duck −1, derived from the buttons by the sampler).
    /// • MouseX/MouseY: raw mouse counts accumulated over the tick (right/up positive). The sim applies
    ///   "MouseX=Axis aMouseX Speed=6.0" and PlayerPawn.PlayerInput's MouseSensitivity/smoothing.
    /// • Buttons: held at the end of the tick; Pressed: went down at least once during the tick (UE1 exec aliases
    ///   such as Jump fire on the key-down event, so a tap shorter than a tick must not be lost).
    /// Axes are quantised to 1/32767 (<see cref="Quantized"/>) so a frame simulated on the host from a local device
    /// is bit-identical to the same frame received over the network.
    /// </summary>
    public struct PlayerInputFrame : IEquatable<PlayerInputFrame>
    {
        /// <summary>Bytes of <see cref="Write"/>: 5 axes × 2 + 2 mouse floats × 4 + 2 masks × 4 (protocol 8: 32-bit masks for the co-op teleport button).</summary>
        public const int WireSize = 26;

        public float aForward, aStrafe, aTurn, aLookUp, aUp;
        public float MouseX, MouseY;
        public PlayerButtons Buttons, Pressed;

        public static readonly PlayerInputFrame Neutral = default;

        public bool Held(PlayerButtons b) => (Buttons & b) != 0;
        public bool WasPressed(PlayerButtons b) => (Pressed & b) != 0;

        static short Q(float v)
        {
            if (float.IsNaN(v)) return 0;
            if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
            return (short)Math.Round(v * 32767f);
        }

        static float DQ(short q) => q / 32767f;

        /// <summary>The frame as it will exist after a network round trip (axes clamped and quantised).</summary>
        public PlayerInputFrame Quantized()
        {
            var f = this;
            f.aForward = DQ(Q(aForward));
            f.aStrafe = DQ(Q(aStrafe));
            f.aTurn = DQ(Q(aTurn));
            f.aLookUp = DQ(Q(aLookUp));
            f.aUp = DQ(Q(aUp));
            return f;
        }

        /// <summary>A repeat of this frame for a tick with no new input (held state kept, edges and mouse cleared).</summary>
        public PlayerInputFrame Repeat()
        {
            var f = this;
            f.Pressed = PlayerButtons.None;
            f.MouseX = 0;
            f.MouseY = 0;
            return f;
        }

        public void Write(ByteWriter w)
        {
            w.I16(Q(aForward)); w.I16(Q(aStrafe)); w.I16(Q(aTurn)); w.I16(Q(aLookUp)); w.I16(Q(aUp));
            w.F32(MouseX); w.F32(MouseY);
            w.I32((int)Buttons); w.I32((int)Pressed);
        }

        public static PlayerInputFrame Read(ByteReader r)
        {
            var f = new PlayerInputFrame
            {
                aForward = DQ(r.I16()), aStrafe = DQ(r.I16()), aTurn = DQ(r.I16()), aLookUp = DQ(r.I16()), aUp = DQ(r.I16()),
                MouseX = r.F32(), MouseY = r.F32(),
            };
            f.Buttons = (PlayerButtons)(uint)r.I32();
            f.Pressed = (PlayerButtons)(uint)r.I32();
            return f;
        }

        public bool Equals(PlayerInputFrame o) =>
            aForward.Equals(o.aForward) && aStrafe.Equals(o.aStrafe) && aTurn.Equals(o.aTurn) && aLookUp.Equals(o.aLookUp) &&
            aUp.Equals(o.aUp) && MouseX.Equals(o.MouseX) && MouseY.Equals(o.MouseY) && Buttons == o.Buttons && Pressed == o.Pressed;

        public override bool Equals(object obj) => obj is PlayerInputFrame o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(aForward, aStrafe, aTurn, aLookUp, aUp, MouseX, MouseY, ((ulong)Buttons << 32) | (ulong)Pressed);
        public override string ToString() =>
            $"fwd {aForward:0.##} str {aStrafe:0.##} turn {aTurn:0.##} look {aLookUp:0.##} up {aUp:0.##} mouse ({MouseX:0.#},{MouseY:0.#}) held {Buttons} pressed {Pressed}";
    }
}
