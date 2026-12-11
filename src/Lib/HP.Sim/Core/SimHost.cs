using System;
using System.Collections.Generic;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>Digital inputs of a device-normalised frame (mirrors Unity's HPRemake.Simulation.PlayerButtons bit for bit).</summary>
    [Flags]
    public enum DeviceButtons : uint
    {
        None = 0, Jump = 1 << 0, Fire = 1 << 1, AltFire = 1 << 2, Use = 1 << 3, Duck = 1 << 4, Run = 1 << 5, Look = 1 << 6,
        /// <summary>HP1 broom boost (DefUser.ini: RightMouse, A → Button bBroomBoost). M4.8; Unity sets it on broom maps.</summary>
        BroomBoost = 1 << 7,
        /// <summary>HP1 broom brake (DefUser.ini: Z → Button bBroomBrake; LeftMouse = AltFire also brakes). M4.8.</summary>
        BroomBrake = 1 << 8,
        /// <summary>HP2 cut-scene skip key (DefUser.ini binds it to hgame.harry's input byte bSkipCutScene). H2.2.</summary>
        SkipCutScene = 1 << 9,
        /// <summary>
        /// Not the original (modern controls, owner 2026-11-13): held in every frame of a player using the modern control
        /// scheme (InputFrame.ExecModernControls; docs/specs/modern-controls.md §2.1).
        /// </summary>
        ModernControls = 1 << 10,
        /// <summary>HP2 drink-a-potion key (DefUser.ini: Q, Space → Button bDrinkWiggenwell on hgame.harry). H2.9.</summary>
        DrinkPotion = 1 << 11,
        /// <summary>HP2 duel spell keys (DefUser.ini 1/2/3 → Button bDuelRictusempra / bDuelMimblewimble / bDuelExpelliarmus
        /// on hgame.harry). H2.9 (hp2duel).</summary>
        DuelRictusempra = 1 << 12, DuelMimblewimble = 1 << 13, DuelExpelliarmus = 1 << 14,
        /// <summary>HP2 duel spell cycle (DefUser.ini Space and RightMouse → Button bDuelCycleSpell). H2.9 (hp2duel).</summary>
        DuelCycleSpell = 1 << 15,
        /// <summary>
        /// Not the original (co-op gather triggers, owner 2026-11-19, docs/specs/coop-rules.md §8): teleport to the party
        /// member frozen at a held party volume (pressed edge → InputFrame.ExecCoopTeleport). Every game.
        /// </summary>
        CoopTeleport = 1u << 16,
    }

    /// <summary>
    /// One player's device-normalised input for one tick (mirrors Unity's HPRemake.Simulation.PlayerInputFrame):
    /// axes in [-1, 1], mouse counts accumulated over the tick, buttons held + pressed edges.
    /// <see cref="InputMapping"/> turns it into the UE1 input variables.
    /// </summary>
    public struct DeviceInput
    {
        public float aForward, aStrafe, aTurn, aLookUp, aUp;
        public float MouseX, MouseY;
        public DeviceButtons Buttons, Pressed;
    }

    /// <summary>
    /// The UE1 input path for device-normalised frames (docs/specs/sim-core.md §6): HP1 DefUser.ini aliases give each
    /// direction a Speed; UInput applies held keys as Axis += Speed * dt (IST_Hold) and analog/mouse input as
    /// Axis += 0.01 * Speed * value (IST_Axis), then UInput::ReadInput (Engine.dll!0xa5880) multiplies every input axis
    /// by 20/dt (computed once, stored as float). Axis values in [-1, 1] are treated as a partial key hold.
    /// </summary>
    public static class InputMapping
    {
        // DefUser.ini [Engine.Input] Aliases (HP1\System\DefUser.ini lines 9-23).
        public const float MoveForwardSpeed = 300f, MoveBackwardSpeed = 150f;
        public const float StrafeSpeed = 300f, RotSpeed = 150f, LookSpeed = 100f, UpSpeed = 300f;
        /// <summary>MouseX/MouseY=Axis aMouseX/aMouseY Speed=6.0 (DefUser.ini lines 108-109).</summary>
        public const float MouseSpeed = 6f;
        /// <summary>
        /// HP2: MouseX/MouseY=Axis aMouseX/aMouseY Speed=4.0 | Axis aBroomYaw/aBroomPitch Speed=±4.0 (HP2 System\DefUser.ini
        /// lines 105-106). Owner decision 2026-11-14: HP2 uses the original mouse speed 4, not HP1's 6 (HP1 unchanged).
        /// </summary>
        public const float Hp2MouseSpeed = 4f;

        static float Hold(float value, float posSpeed, float negSpeed, float dt) =>
            value >= 0f ? (posSpeed * value) * dt : (negSpeed * value) * dt;

        public static InputFrame ToUE1(in DeviceInput d, float dt) => ToUE1(d, dt, MouseSpeed);

        /// <summary>The UE1 path with the game's mouse Speed (HP1 6, HP2 4: <see cref="Hp2MouseSpeed"/>), applied to
        /// aMouseX/aMouseY and the broom axes aBroomYaw (+Speed) / aBroomPitch (−Speed).</summary>
        public static InputFrame ToUE1(in DeviceInput d, float dt, float mouseSpeed)
        {
            // UInput::ReadInput: 20.0 / DeltaSeconds stays in an x87 register (double); each axis = (float)(scale * axis).
            // Checked against trace run_stop f3600: raw:aBaseY = 6000.00049 for a held Up key.
            double scale = 20.0 / dt;
            var f = new InputFrame
            {
                aBaseY = (float)(scale * Hold(d.aForward, MoveForwardSpeed, MoveBackwardSpeed, dt)),
                aStrafe = (float)(scale * Hold(d.aStrafe, StrafeSpeed, StrafeSpeed, dt)),
                aBaseX = (float)(scale * Hold(d.aTurn, RotSpeed, RotSpeed, dt)),
                aLookUp = (float)(scale * Hold(d.aLookUp, LookSpeed, LookSpeed, dt)),
                aUp = (float)(scale * Hold(d.aUp, UpSpeed, UpSpeed, dt)),
                aMouseX = (float)(scale * (0.01f * mouseSpeed * d.MouseX)),
                aMouseY = (float)(scale * (0.01f * mouseSpeed * d.MouseY)),
                bDuck = (byte)((d.Buttons & DeviceButtons.Duck) != 0 ? 1 : 0),
                bRun = (byte)((d.Buttons & DeviceButtons.Run) != 0 ? 1 : 0),
                bLook = (byte)((d.Buttons & DeviceButtons.Look) != 0 ? 1 : 0),
                bFire = (byte)((d.Buttons & DeviceButtons.Fire) != 0 ? 1 : 0),
                bAltFire = (byte)((d.Buttons & DeviceButtons.AltFire) != 0 ? 1 : 0),
                ExecJump = (d.Pressed & DeviceButtons.Jump) != 0,
                ExecFire = (d.Pressed & DeviceButtons.Fire) != 0,
                ExecAltFire = (d.Pressed & DeviceButtons.AltFire) != 0,
                ExecCustom = ((d.Buttons & DeviceButtons.SkipCutScene) != 0 ? InputFrame.ExecSkipCutScene : 0u)
                    | ((d.Buttons & DeviceButtons.ModernControls) != 0 ? InputFrame.ExecModernControls : 0u)
                    | ((d.Buttons & DeviceButtons.DrinkPotion) != 0 ? InputFrame.ExecDrinkPotion : 0u)
                    | ((d.Buttons & DeviceButtons.DuelRictusempra) != 0 ? InputFrame.ExecDuelRictusempra : 0u)
                    | ((d.Buttons & DeviceButtons.DuelMimblewimble) != 0 ? InputFrame.ExecDuelMimblewimble : 0u)
                    | ((d.Buttons & DeviceButtons.DuelExpelliarmus) != 0 ? InputFrame.ExecDuelExpelliarmus : 0u)
                    | ((d.Buttons & DeviceButtons.DuelCycleSpell) != 0 ? InputFrame.ExecDuelCycleSpell : 0u)
                    | ((d.Pressed & DeviceButtons.CoopTeleport) != 0 ? InputFrame.ExecCoopTeleport : 0u),
            };
            MapBroom(ref f, d, scale, mouseSpeed / MouseSpeed);
            return f;
        }

        // HP3 defuser.ini [Engine.Input] (HP3\System\defuser.ini): MoveForward/MoveBackward = Axis aBaseY Speed=±1200,
        // StrafeLeft/Right = Axis aStrafe Speed=∓1200, TurnLeft/Right = Axis aArrowRight SpeedBase=0.9 (Invert=-1 left),
        // Up/Down = Axis aArrowUp SpeedBase=0.7, Jump = "Jump | Axis aUp Speed=+1200", Duck = Axis aUp Speed=-1200,
        // LookUp/LookDown = Axis aLookUp Speed=±25, MouseX/MouseY = Axis aMouseX/aMouseY Speed=6.0; Shift = Walking
        // (Button bRun); LeftMouse = Fire. H3.2.
        public const float Hp3MoveSpeed = 1200f, Hp3LookSpeed = 25f, Hp3TurnSpeedBase = 0.9f, Hp3ArrowUpSpeedBase = 0.7f;

        /// <summary>
        /// The HP3 (KW-UE2) input path (H3.2): the same UInput::ReadInput scale 20/dt (HP3 Engine.dll!0x1042bdf0), with
        /// HP3's bindings. W/S and A/D (device aForward/aStrafe) → aBaseY/aStrafe (Speed 1200, held: Speed·dt); turning
        /// (device aTurn, the arrow keys) → aArrowRight with SpeedBase 0.9 (UInput::Exec "SPEEDBASE": a fixed 0.9 per
        /// held frame, not ·dt — HP3 Engine.dll!0x1042aae0); device aLookUp → aLookUp (Speed 25); aUp ±1200; mouse
        /// counts → aMouseX/aMouseY (IST_Axis 0.01·6·counts). The Up/Down arrows (aArrowUp) are not separate device
        /// axes: 0. **uncertain**: whether SpeedBase also applies on the press/release events (taken as hold only).
        /// </summary>
        public static InputFrame ToKwUe2(in DeviceInput d, float dt)
        {
            double scale = 20.0 / dt;
            var f = new InputFrame
            {
                aBaseY = (float)(scale * Hold(d.aForward, Hp3MoveSpeed, Hp3MoveSpeed, dt)),
                aStrafe = (float)(scale * Hold(d.aStrafe, Hp3MoveSpeed, Hp3MoveSpeed, dt)),
                aArrowRight = (float)(scale * (Hp3TurnSpeedBase * d.aTurn)),
                aLookUp = (float)(scale * Hold(d.aLookUp, Hp3LookSpeed, Hp3LookSpeed, dt)),
                aUp = (float)(scale * Hold(d.aUp, Hp3MoveSpeed, Hp3MoveSpeed, dt)),
                aMouseX = (float)(scale * (0.01f * MouseSpeed * d.MouseX)),
                aMouseY = (float)(scale * (0.01f * MouseSpeed * d.MouseY)),
                bDuck = (byte)((d.Buttons & DeviceButtons.Duck) != 0 ? 1 : 0),
                bRun = (byte)((d.Buttons & DeviceButtons.Run) != 0 ? 1 : 0),
                bLook = (byte)((d.Buttons & DeviceButtons.Look) != 0 ? 1 : 0),
                // N13 (owner 2026-11-14: "spellcasting doesn't work at all in play"): HP3 binds its cast to the Fire
                // alias — defuser.ini LeftMouse=Fire, Alt=Fire ("Button bFire | Fire"). The device layer names its
                // left-mouse/Alt/right-trigger button AltFire after HP1's DefUser.ini (HP1 casts with AltFire), so in
                // HP3 that button is bFire; the device Fire button (F / right shoulder) stays Fire too. No HP3 key holds
                // Button bAltFire; RightMouse/Ctrl/Space run "Jump | WingFlap | bWingFlap", whose bWingFlap alias is
                // "Button bFlap | AltFire" — the AltFire exec on the jump press and bFlap held with the jump key
                // (hp3content4: Buckbeak's flight).
                bFire = (byte)((d.Buttons & (DeviceButtons.Fire | DeviceButtons.AltFire)) != 0 ? 1 : 0),
                bAltFire = 0,
                bFlap = (byte)((d.Buttons & DeviceButtons.Jump) != 0 ? 1 : 0),
                ExecJump = (d.Pressed & DeviceButtons.Jump) != 0,
                ExecFire = (d.Pressed & (DeviceButtons.Fire | DeviceButtons.AltFire)) != 0,
                ExecAltFire = (d.Pressed & DeviceButtons.Jump) != 0,
                ExecCustom = ((d.Buttons & DeviceButtons.ModernControls) != 0 ? InputFrame.ExecModernControls : 0u)
                    | ((d.Pressed & DeviceButtons.CoopTeleport) != 0 ? InputFrame.ExecCoopTeleport : 0u)
                    | ((d.Pressed & DeviceButtons.Use) != 0 ? InputFrame.ExecHp3Use : 0u),   // Enter = Use | … | EndCreaturePossess
            };
            return f;
        }

        /// <summary>The input path for a world: HP3's (UE2) bindings or the UE1 ones.</summary>
        public static InputFrame For(World w, in DeviceInput d, float dt) =>
            w != null && w.IsUE2 ? ToKwUe2(d, dt) : w != null && w.IsKwV79 ? ToUE1(d, dt, Hp2MouseSpeed) : ToUE1(d, dt);

        /// <summary>DefUser.ini MouseX=…| Axis aBroomYaw Speed=6.0, MouseY=…| Axis aBroomPitch Speed=-6.0 (IST_Axis like aMouseX/Y).</summary>
        public const float BroomYawMouseSpeed = 6f, BroomPitchMouseSpeed = -6f;
        /// <summary>A device axis at or beyond this counts as the key held (digital broom buttons).</summary>
        public const float BroomButtonThreshold = 0.5f;

        /// <summary>
        /// HP1 broom inputs (M4.8, docs/milestones/M4.8.md §2) from the DefUser.ini bindings: Up/Down (aForward) → Button
        /// bBroomPitchUp/Down, Left/Right (aTurn or aStrafe) → bBroomYawLeft/Right, mouse → aBroomYaw/aBroomPitch, the Jump
        /// alias → bBroomAction, boost (RightMouse/A) and brake (Z, LeftMouse = AltFire) buttons.
        /// Not the original: a partial axis (controller stick) is read as the digital button from |v| ≥ 0.5; the original
        /// binds JoyX/JoyY to aBroomYaw/aBroomPitch (Speed ±6), which needs the raw stick DeviceInput does not keep.
        /// </summary>
        static void MapBroom(ref InputFrame f, in DeviceInput d, double scale, float mouseScale = 1f)
        {
            float t = BroomButtonThreshold;
            f.bBroomPitchUp = (byte)(d.aForward >= t ? 1 : 0);
            f.bBroomPitchDown = (byte)(d.aForward <= -t ? 1 : 0);
            f.bBroomYawLeft = (byte)(d.aTurn <= -t || d.aStrafe <= -t ? 1 : 0);
            f.bBroomYawRight = (byte)(d.aTurn >= t || d.aStrafe >= t ? 1 : 0);
            f.aBroomYaw = (float)(scale * (0.01f * (BroomYawMouseSpeed * mouseScale) * d.MouseX));
            f.aBroomPitch = (float)(scale * (0.01f * (BroomPitchMouseSpeed * mouseScale) * d.MouseY));
            f.bBroomAction = (byte)((d.Buttons & DeviceButtons.Jump) != 0 ? 1 : 0);
            f.bBroomBoost = (byte)((d.Buttons & DeviceButtons.BroomBoost) != 0 ? 1 : 0);
            f.bBroomBrake = (byte)((d.Buttons & (DeviceButtons.BroomBrake | DeviceButtons.AltFire)) != 0 ? 1 : 0);
        }
    }

    /// <summary>Read-only presentation view of one actor at the end of a tick.</summary>
    public struct ActorView
    {
        public int Id;
        public int PlayerSlot;
        public string ClassName;
        public Vector Location;
        public Rotator Rotation, ViewRotation;
        public Vector Velocity;
        public float CollisionRadius, CollisionHeight;
        public EPhysics Physics;
        public string AnimSequence;
        public float AnimFrame, AnimRate;
        /// <summary>
        /// Actor.bAnimMove (the sequence was played with RootBone 'move', AActor+0x28 flag 0x20): the root bone's motion is
        /// the actor's movement (root motion), so the renderer draws the root bone at its RefSkeleton position
        /// (USkeletalMesh::ApplyAnim !0x11b710, FB1119 L67).
        /// </summary>
        public bool AnimMove;
        public bool Hidden;
        public byte TeleportCount;
        /// <summary>Looping ambient sound (Actor.AmbientSound path, null = none) with its SoundRadius/Volume/Pitch bytes.</summary>
        public string AmbientSound;
        public byte SoundRadius, SoundVolume, SoundPitch;
        /// <summary>
        /// Where the mesh is drawn (M4.1, F2): mesh origin = Location + PrePivot + (0, 0, MeshOffsetZ), then the actor
        /// rotation and DrawScale. MeshOffsetZ is <see cref="Actor.MeshAlignOffsetZ"/> (KW bAlignBottom; changes with
        /// Physics, CollisionHeight and DrawScale, so it is per tick).
        /// </summary>
        public Vector PrePivot;
        public float MeshOffsetZ, DrawScale;
    }

    /// <summary>
    /// Thin facade for hosts (the Unity adapter implements HPRemake.Simulation.ISimulation on it): fixed 60 Hz steps,
    /// up to 3 player slots, actor views, snapshots with stable actor ids.
    /// </summary>
    public sealed class SimHost
    {
        /// <summary>The fixed tick: 1/60 s as the float the original engine used with -fixeddt=1/60 (0.0166666675).</summary>
        public const float TickSeconds = 1f / 60f;
        /// <summary>Co-op player slots (owner decision: max 3).</summary>
        public const int MaxPlayers = 3;

        public World World { get; }
        /// <summary>Class spawned for player slots that the level does not already provide (the game layer sets Harry).</summary>
        public Type PlayerClass = typeof(PlayerPawn);
        /// <summary>State a possessed pawn starts in (Engine.Pawn.PlayerReStartState default).</summary>
        public Name StartState = "PlayerWalking";

        public SimHost(World world) { World = world; }

        public int Tick => (int)World.FrameCount;
        public IReadOnlyList<SimEvent> Events => World.Events;

        /// <summary>Advances exactly one tick of <see cref="TickSeconds"/>. <paramref name="tick"/> must equal <see cref="Tick"/>.</summary>
        public void Step(int tick, IReadOnlyList<DeviceInput> inputs)
        {
            if (tick != Tick) throw new InvalidOperationException($"Step({tick}) but the world is at tick {Tick}");
            for (int s = 0; s < MaxPlayers; s++)
                World.SetInput(s, inputs != null && s < inputs.Count ? InputMapping.For(World, inputs[s], TickSeconds) : InputFrame.Empty);
            World.Tick(TickSeconds);
        }

        public PlayerPawn PawnOf(int slot)
        {
            if (_pawnCacheDepth > 0 && slot >= 0 && slot < MaxPlayers) return _pawnCache[slot];
            var r = PawnOfIndexed(slot);
            if (VerifyPlayerIndex && !ReferenceEquals(r, PawnOfScan(slot))) throw new InvalidOperationException($"player index: PawnOf({slot}) differs from the scan");
            return r;
        }

        /// <summary>The plain scan PawnOf answered before round 4 (tests compare the index with it).</summary>
        public PlayerPawn PawnOfScan(int slot)
        {
            // PERF round 3: index loops over the actor list (here and in the other per-tick scans): the same visits, but
            // IL2CPP's List enumerator stores each element through the incremental GC's write barrier (~8 % of the
            // player's main thread in Grandstaircase_hub went to GC_end_stubborn_change, most of it from these loops).
            var actors = World.Actors;
            for (int i = 0; i < actors.Count; i++) if (actors[i] is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex == slot) return p;
            return null;
        }

        /// <summary>The plain scan ControllerOf answered before round 4 (tests).</summary>
        public PlayerController ControllerOfScan(int slot)
        {
            if (!World.IsUE2) return null;
            var actors = World.Actors;
            for (int i = 0; i < actors.Count; i++) if (actors[i] is PlayerController c && !c.bDeleteMe && c.PlayerIndex == slot) return c;
            return null;
        }

        // PERF round 4 (not the original; no effect on the simulation): PawnOf/ControllerOf were still ~1.5 % of a
        // Grandstaircase_hub frame outside the pawn cache (~20 scans of 3,759 actors per frame). The index keeps every
        // PlayerPawn and PlayerController of World.Actors in list order; an answer evaluates the scan's own test
        // (!bDeleteMe && PlayerIndex == slot, read now) over that sub-list in the same order, so it is the scan's answer
        // as long as the list's membership and order are those the index was built from. Those change only with the
        // list itself: the index is rebuilt when World.ActorListStamp or the list's count differs (or the world was
        // replaced). PlayerIndex / bDeleteMe changes (possession, destroy, actor-set restores) need no rebuild.
        /// <summary>Tests: every PawnOf/ControllerOf outside the pawn cache also runs the plain scan and throws when
        /// the answers differ.</summary>
        public static bool VerifyPlayerIndex = Environment.GetEnvironmentVariable("HP_VERIFY_PLAYER_INDEX") == "1";
        readonly List<PlayerPawn> _idxPawns = new List<PlayerPawn>();
        readonly List<PlayerController> _idxControllers = new List<PlayerController>();
        World _idxWorld;
        int _idxStamp, _idxCount = -1;
        /// <summary>Times the player index was rebuilt (tests, diagnostics).</summary>
        public int PlayerIndexRebuilds { get; private set; }

        void EnsurePlayerIndex()
        {
            var w = World;
            var actors = w.Actors;
            if (ReferenceEquals(_idxWorld, w) && _idxStamp == w.ActorListStamp && _idxCount == actors.Count) return;
            _idxPawns.Clear();
            _idxControllers.Clear();
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a is PlayerPawn p) _idxPawns.Add(p);
                if (a is PlayerController c) _idxControllers.Add(c);
            }
            _idxWorld = w; _idxStamp = w.ActorListStamp; _idxCount = actors.Count;
            PlayerIndexRebuilds++;
        }

        PlayerPawn PawnOfIndexed(int slot)
        {
            EnsurePlayerIndex();
            var l = _idxPawns;
            for (int i = 0; i < l.Count; i++) { var p = l[i]; if (!p.bDeleteMe && p.PlayerIndex == slot) return p; }
            return null;
        }

        PlayerController ControllerOfIndexed(int slot)
        {
            EnsurePlayerIndex();
            var l = _idxControllers;
            for (int i = 0; i < l.Count; i++) { var c = l[i]; if (!c.bDeleteMe && c.PlayerIndex == slot) return c; }
            return null;
        }

        // PERF round 2 (perf3; not the original, presentation only): the host's presentation capture and HUD asked
        // PawnOf/ControllerOf ~20 times per frame, each a scan of every actor (Grandstaircase_hub: 3,759; 0.6 ms per
        // snapshot). Between BeginPawnCache and EndPawnCache — read-only presentation work, nothing changes the world —
        // the first match per slot of one scan is returned: the same pawns the scans would find.
        readonly PlayerPawn[] _pawnCache = new PlayerPawn[MaxPlayers];
        readonly PlayerController[] _controllerCache = new PlayerController[MaxPlayers];
        int _pawnCacheDepth;

        /// <summary>Starts a read-only stretch in which <see cref="PawnOf"/> and <see cref="ControllerOf"/> answer from one scan
        /// (nestable; every call must be paired with <see cref="EndPawnCache"/>). The world must not change meanwhile.</summary>
        public void BeginPawnCache()
        {
            if (_pawnCacheDepth++ > 0) return;
            Array.Clear(_pawnCache, 0, MaxPlayers);
            Array.Clear(_controllerCache, 0, MaxPlayers);
            bool ue2 = World.IsUE2;
            var actors = World.Actors;
            for (int i = 0; i < actors.Count; i++)
            {
                var a = actors[i];
                if (a is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex >= 0 && p.PlayerIndex < MaxPlayers && _pawnCache[p.PlayerIndex] == null)
                    _pawnCache[p.PlayerIndex] = p;
                else if (ue2 && a is PlayerController c && !c.bDeleteMe && c.PlayerIndex >= 0 && c.PlayerIndex < MaxPlayers && _controllerCache[c.PlayerIndex] == null)
                    _controllerCache[c.PlayerIndex] = c;
            }
        }

        public void EndPawnCache()
        {
            if (_pawnCacheDepth > 0 && --_pawnCacheDepth == 0) { Array.Clear(_pawnCache, 0, MaxPlayers); Array.Clear(_controllerCache, 0, MaxPlayers); }
        }

        public bool HasPlayer(int slot) => PawnOf(slot) != null || ControllerOf(slot) != null;

        /// <summary>H3.1b (UE2 worlds): the PlayerController of a slot, or null.</summary>
        public PlayerController ControllerOf(int slot)
        {
            if (!World.IsUE2) return null;
            if (_pawnCacheDepth > 0 && slot >= 0 && slot < MaxPlayers) return _controllerCache[slot];
            var r = ControllerOfIndexed(slot);
            if (VerifyPlayerIndex && !ReferenceEquals(r, ControllerOfScan(slot))) throw new InvalidOperationException($"player index: ControllerOf({slot}) differs from the scan");
            return r;
        }

        /// <summary>The pawn a slot plays: its PlayerPawn (UE1) or its controller's pawn (UE2).</summary>
        public Pawn PlayerPawnOf(int slot) => (Pawn)PawnOf(slot) ?? ControllerOf(slot)?.Pawn;

        /// <summary>
        /// H3.1b: how slot 0 got its pawn in a UE2 world: "main" (KWGame.Login: the first KWPawn with bIsMainPlayer),
        /// "fallback" (no such pawn: <see cref="PlayerClass"/> spawned at the first PlayerStart — not the original, whose
        /// Login returns no player then), null before AddPlayer.
        /// </summary>
        public string Ue2JoinKind { get; private set; }

        /// <summary>
        /// H3.2 (co-op, owner decision H3D1, **not the original**): picks the hero a co-op slot (1–2) plays in a UE2 world
        /// — set by the game layer (HP3: Ron for slot 1, Hermione for slot 2, HP.Game.HP3.Hp3Coop). Null: co-op slots
        /// are refused in UE2 worlds.
        /// </summary>
        public Func<World, int, Pawn> Ue2CoopHero;

        /// <summary>
        /// UE2 join. Slot 0 = kwGame.KWGame.Login (work/hp3/src/kwGame/KWGame.uc:158): the first pawn in actor order with
        /// bIsMainPlayer — the one its controller already has (Possess again if needed), or a new controller of the
        /// pawn's DefaultPlayerControllerClass (<see cref="Pawn.Ue2DefaultPlayerControllerClass"/>; HP3 heroes:
        /// HGame.HarryController), sent to state Spectating, then Possess (→ Restart → PlayerWalking). Without a main
        /// pawn a <see cref="PlayerClass"/> pawn is spawned at the first PlayerStart (labelled fallback; the original
        /// Login returns no player). Slots 1–2 (H3.2, co-op H3D1, **not the original**): the hero
        /// <see cref="Ue2CoopHero"/> names, possessed by its own new player controller of the hero's
        /// DefaultPlayerControllerClass; an AI controller the hero had is unpossessed (it takes the hero back when the
        /// player leaves).
        /// </summary>
        bool Ue2AddPlayer(int slot)
        {
            if (slot != 0) return Ue2AddCoopPlayer(slot);
            Pawn pawn = null;
            foreach (var a in World.Actors)
                if (a is Pawn p && !p.bDeleteMe && p.bIsMainPlayer && !(p.Controller is PlayerController pc0 && pc0.PlayerIndex >= 0)) { pawn = p; break; }
            Ue2JoinKind = "main";
            if (pawn == null)
            {
                PlayerStart start = null;
                foreach (var a in World.Actors) if (a is PlayerStart ps && ps.bEnabled) { start = ps; break; }
                if (start == null) return false;
                pawn = World.SpawnActor(PlayerClass, null, Name.None, start.Location, start.Rotation, null) as Pawn;
                if (pawn == null) return false;
                if (pawn is PlayerPawn spp) spp.bCoopSpawned = true;
                // As kwGame.KWPawn.SetMovementPhysics leaves a pawn that is neither walking nor falling: falling.
                if (pawn.Physics != EPhysics.PHYS_Walking) pawn.SetPhysicsUe2(EPhysics.PHYS_Falling, null, new Vector(0f, 0f, 1f));
                Ue2JoinKind = "fallback";
            }
            var ctrl = pawn.Controller as PlayerController;
            if (ctrl != null)
            {
                ctrl.PlayerIndex = slot;
                if (ctrl.Pawn != pawn) ctrl.Possess(pawn);
                return true;
            }
            if (pawn.Controller != null) return false;   // Login: an AI-controlled main pawn returns PlayerController(AI) = None
            ctrl = SpawnPlayerController(pawn, slot);
            if (ctrl == null) return false;
            ctrl.GotoState("Spectating");   // no such state ported: no state until Possess → Restart → PlayerWalking
            ctrl.Possess(pawn);
            return true;
        }

        /// <summary>Spawns the pawn's DefaultPlayerControllerClass at the pawn (Login: Spawn(class) at the GameInfo —
        /// the location is overwritten by Possess/UnPossess) with the player slot set before BeginPlay runs.</summary>
        PlayerController SpawnPlayerController(Pawn pawn, int slot)
        {
            var cls = pawn.Ue2DefaultPlayerControllerClass ?? typeof(PlayerController);
            World.PendingPlayerIndex = slot;
            try { return World.SpawnActor(cls, null, Name.None, pawn.Location, pawn.Rotation, null) as PlayerController; }
            finally { World.PendingPlayerIndex = -1; }
        }

        /// <summary>H3.2 co-op join in a UE2 world (H3D1, not the original): see <see cref="Ue2AddPlayer"/>.</summary>
        bool Ue2AddCoopPlayer(int slot)
        {
            if (Ue2CoopHero == null || ControllerOf(0) == null) return false;
            var hero = Ue2CoopHero(World, slot);
            if (hero == null || hero.bDeleteMe || (hero.Controller is PlayerController hc && hc.PlayerIndex >= 0)) return false;
            var ctrl = SpawnPlayerController(hero, slot);
            if (ctrl == null) return false;
            ctrl.GotoState("Spectating");
            // FB1210 C9 (co-op, not the original): the game layer may bind the controller itself (HP3: a companion held by
            // a running cut scene waits for the scene's end, as the AI controller it replaces would).
            if (Ue2CoopTakeOver != null && Ue2CoopTakeOver(hero, ctrl)) return true;
            if (hero.Controller != null) hero.Controller.UnPossess();
            ctrl.Possess(hero);
            return true;
        }

        /// <summary>
        /// FB1210 C9 (co-op, not the original): binds a new co-op player's controller to its hero when the game layer
        /// needs to (true: done). HP3: a companion held by a cut scene (HP.Game.HP3.Hp3Coop.TakeOver). Null or false: the
        /// hero's controller is unpossessed and the new one possesses it at once.
        /// </summary>
        public Func<Pawn, PlayerController, bool> Ue2CoopTakeOver;

        /// <summary>
        /// The active player-1-only section ("" when none; co-op AD1, not the original): players 2/3 are spectators and
        /// presentation shows them player 1's view. Also announced by Custom events "SoloSectionBegin:&lt;reason&gt;" /
        /// "SoloSectionEnd:&lt;reason&gt;" (World.SoloSectionBeginEvent / SoloSectionEndEvent).
        /// </summary>
        public string SoloSection => World.InSoloSection ? World.SoloSection.Text : "";

        /// <summary>
        /// True while player 1 is in a cut scene (co-op, owner 2026-11-12, not the original): players 2/3 are hidden, get
        /// no input and should see player 1's view (CoopRules.cs).
        /// </summary>
        public bool InCutScene => World.InCoopCutScene;

        /// <summary>True while <paramref name="slot"/>'s pawn is hidden by player 1's cut scene (co-op, not the original).</summary>
        public bool IsCutSceneHidden(int slot) => PawnOf(slot) is PlayerPawn p && p.bCoopCutHidden;

        /// <summary>True while <paramref name="slot"/> spectates a player-1-only section (its pawn is hidden and gets no input).</summary>
        public bool IsSpectating(int slot) => PawnOf(slot) is PlayerPawn p && p.bSoloSpectator;

        /// <summary>
        /// Gives a slot a pawn between ticks: slot 0 (and any slot while one exists) first possesses an unpossessed
        /// PlayerPawn placed in the level (Harry); otherwise spawns <see cref="PlayerClass"/> beside player 1 (else at the
        /// first PlayerStart), offset sideways per slot (other sides when it does not fit). **Not the original**: co-op players beyond the level's own pawn (owner's call).
        /// </summary>
        public bool AddPlayer(int slot)
        {
            if (slot < 0 || slot >= MaxPlayers || HasPlayer(slot)) return false;
            if (World.IsUE2) return Ue2AddPlayer(slot);   // H3.1b: Controller/Pawn split
            PlayerPawn pawn = null;
            foreach (var a in World.Actors)
                if (a is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex < 0 && !p.bCoopSpawned && !IsEditorCamera(p)) { pawn = p; break; }
            if (pawn == null)
            {
                Vector loc = Vector.Zero;
                Rotator rot = Rotator.Zero;
                var lead = PawnOf(0);
                PlayerStart start = null;
                foreach (var a in World.Actors) if (a is PlayerStart ps && ps.bEnabled) { start = ps; break; }
                if (lead != null) { loc = lead.Location; rot = lead.Rotation; }
                else if (start != null) { loc = start.Location; rot = start.Rotation; }
                var axes = Coords.FromRotation(rot);
                var side = axes.YAxis;
                // Right of the lead first (40 uu per slot, as before); if the class does not fit there (ULevel::SpawnActor
                // "will not fit"), left, behind, in front, then on the lead's spot (FindSpot moves it out of the BSP).
                // M4.4 (co-op, not the original): player 1's pawn may ask for its own class (InvisibleHarry on sneak maps).
                var cls = lead?.CoopPlayerClass ?? PlayerClass;
                var tries = new[] { side * (40f * slot), side * (-40f * slot), axes.XAxis * (-40f * slot), axes.XAxis * (40f * slot), Vector.Zero };
                foreach (var off in tries)
                {
                    pawn = (PlayerPawn)World.SpawnActor(cls, null, Name.None, loc + off, rot, null);
                    if (pawn != null) break;
                }
                if (pawn == null) return false;
                pawn.bCoopSpawned = true;
            }
            pawn.PlayerIndex = slot;
            pawn.ViewRotation = pawn.Rotation;
            pawn.GotoState(StartState);
            pawn.OnPlayerPossessed(slot, pawn.bCoopSpawned);
            // Co-op late join (not the original): a later player gets player 1's current music (MusicEvent state).
            if (slot >= 1) pawn.JoinMusicOf(PawnOf(0));
            // Co-op AD1 (not the original): a player joining during a player-1-only section starts as a spectator.
            if (slot >= 1 && World.InSoloSection) World.StartSpectating(pawn);
            // Co-op (not the original, owner 2026-11-12): a player joining during a cut scene starts hidden (CoopRules.cs).
            else if (slot >= 1) World.CoopSync();
            return true;
        }

        /// <summary>
        /// UnrealEd viewport cameras saved in a map (class Engine.Camera, a PlayerPawn; Lev_Tut1 Camera35..41) are never
        /// possessed by a player slot.
        /// </summary>
        public static bool IsEditorCamera(Actor a) => a.ClassName.Equals("Camera", StringComparison.OrdinalIgnoreCase) || a.IsA("Camera");

        /// <summary>Removes a slot's pawn: co-op spawned pawns are destroyed, the level's own pawn is unpossessed.</summary>
        public void RemovePlayer(int slot)
        {
            if (World.IsUE2) { ControllerOf(slot)?.Ue2Leave(); return; }   // H3.2
            var p = PawnOf(slot);
            if (p == null) return;
            p.PlayerIndex = -1;
            p.Acceleration = Vector.Zero;
            if (p.bCoopSpawned) World.DestroyActor(p);
        }

        /// <summary>Appends a view of every live actor (hidden ones included, flagged).</summary>
        public void ReadActors(List<ActorView> into)
        {
            foreach (var a in World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                into.Add(ViewOf(a));
            }
        }

        /// <summary>The view of one live actor (<see cref="ReadActors"/>; PERF round 2: callers that skip most actors build
        /// only the views they keep).</summary>
        public static ActorView ViewOf(Actor a)
        {
            var p = a as PlayerPawn;
            var pw = a as Pawn;
            return new ActorView
            {
                Id = a.ActorId,
                PlayerSlot = p != null ? p.PlayerIndex : -1,
                ClassName = a.ClassName,
                Location = a.Location,
                Rotation = a.Rotation,
                ViewRotation = pw != null ? pw.ViewRotation : a.Rotation,
                Velocity = a.Velocity,
                CollisionRadius = a.CollisionRadius,
                CollisionHeight = a.CollisionHeight,
                Physics = a.Physics,
                AnimSequence = a.AnimSequence.IsNone ? null : a.AnimSequence.Text,
                AnimFrame = a.AnimFrame,
                AnimRate = a.AnimRate,
                AnimMove = a.bAnimMove,
                Hidden = a.bHidden,
                TeleportCount = a.TeleportCount,
                AmbientSound = a.AmbientSound.Path,
                SoundRadius = a.SoundRadius,
                SoundVolume = a.SoundVolume,
                SoundPitch = a.SoundPitch,
                PrePivot = a.PrePivot,
                MeshOffsetZ = a.MeshAlignOffsetZ(),
                DrawScale = a.DrawScale,
            };
        }

        public byte[] Snapshot() => HP.Sim.Snapshot.Save(World);
        public void Restore(byte[] snapshot) => HP.Sim.Snapshot.Restore(World, snapshot);
    }
}
