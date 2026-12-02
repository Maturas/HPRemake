using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HarryPotter;

namespace HP.Game.HP1.Hub4
{
    /// <summary>
    /// Hand port of Hub4.InvisibleHarry (work/hp1/src/Hub4/InvisibleHarry.uc), Harry under the invisibility cloak on the
    /// sneak levels (M4.4, docs/milestones/M4.4.md): every PlayerTick fades his opacity toward InvisibleValue while he
    /// has the cloak and is not aiming (toward 1 otherwise) at 3·(1 − InvisibleValue) per second, with a sound when he
    /// crosses the midpoint; flags IsMoving when he moved more than FlagMovementRadius since the last tick; records the
    /// floor texture at each footstep (HitTexture) for the sneak actors' hearing. Caught: state harryfrozen
    /// ('caughtbyfilch' on the ground) and stateDead (reload the selected slot).
    /// </summary>
    public partial class InvisibleHarry
    {
        /// <summary>
        /// Hub4.InvisibleHarry.PostBeginPlay: Harry's PostBeginPlay (camera target, wand, …), then the wand takes the
        /// cloak opacity, Harry starts invisible and still, PlayerTick is enabled, sneaking on.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (Weapon != null) Weapon.Opacity = InvisibleValue;   // weapon None: Accessed None in the original
            bVisible = false;
            LastLocation = Location;
            Enable("PlayerTick");
            IsMoving = false;
            bInSneak = true;
        }

        /// <summary>The cloak's midpoint opacity: halfway between InvisibleValue and 1 (sound threshold).</summary>
        float CloakMidpoint => ((1.0f - InvisibleValue) / 2.0f) + InvisibleValue;

        /// <summary>
        /// Hub4.InvisibleHarry.MakeInvisible: unless already at InvisibleValue, fade down by dt·3·(1 − InvisibleValue)
        /// (clamped), the wand follows; below the midpoint a visible Harry plays HAR_invisible and becomes invisible.
        /// </summary>
        public virtual void MakeInvisible(float DeltaTime)
        {
            if (Opacity != InvisibleValue)
            {
                Opacity = Opacity - (DeltaTime * 3f * (1.0f - InvisibleValue));
                if (Opacity < InvisibleValue) Opacity = InvisibleValue;
                if (Weapon != null) Weapon.Opacity = Opacity;
                if (Opacity < CloakMidpoint && bVisible)
                {
                    PlaySound("HPSounds.magic_sfx.HAR_invisible");
                    bVisible = false;
                }
            }
        }

        /// <summary>
        /// Hub4.InvisibleHarry.MakeVisible: below 1, fade up by dt·3·(1 − InvisibleValue) (clamped to 1), the wand
        /// follows; at or above the midpoint an invisible Harry plays HAR_visible and becomes visible.
        /// </summary>
        public virtual void MakeVisible(float DeltaTime)
        {
            if (Opacity < 1.0f)
            {
                Opacity = Opacity + (DeltaTime * 3f * (1.0f - InvisibleValue));
                if (Opacity > 1.0f) Opacity = 1.0f;
                if (Weapon != null) Weapon.Opacity = Opacity;
                if (Opacity >= CloakMidpoint && !bVisible)
                {
                    PlaySound("HPSounds.magic_sfx.HAR_visible");
                    bVisible = true;
                }
            }
        }

        /// <summary>
        /// Hub4.InvisibleHarry.OverrideTick: aiming → visible; else invisible with the cloak, visible without; IsMoving
        /// when the distance since the last tick exceeds FlagMovementRadius.
        /// </summary>
        public virtual void OverrideTick(float DeltaTime)
        {
            if (!IsInState("playeraiming"))
            {
                if (bHasCloak) MakeInvisible(DeltaTime);
                else MakeVisible(DeltaTime);
            }
            else MakeVisible(DeltaTime);
            IsMoving = UScript.VSize(LastLocation - Location) > FlagMovementRadius;
            LastLocation = Location;
        }

        /// <summary>Hub4.InvisibleHarry.PlayerTick (global): Super.PlayerTick, then OverrideTick.</summary>
        public override void Global_PlayerTick(float DeltaTime)
        {
            base.Global_PlayerTick(DeltaTime);
            OverrideTick(DeltaTime);
        }

        /// <summary>
        /// Hub4.InvisibleHarry.PlayFootStep: a water step in water; else remember the floor texture 128 below
        /// (HitTexture: Filch and Norris read it to hear him), then Harry's footstep.
        /// </summary>
        public override void PlayFootStep()
        {
            if (FootRegion.Zone != null && FootRegion.Zone.bWaterZone)
            {
                PlaySound(WaterStep, Hp1Slot.Interact, 1f, false, 1000.0f, 1.0f);
                return;
            }
            HitTexture = TraceTexture(Location + new Vector(0f, 0f, -128f), Location, out _);
            base.PlayFootStep();
        }

        /// <summary>
        /// Co-op hook (HP.Sim SimHost): a co-op player joining a sneak level is an InvisibleHarry too.
        /// Not the original (co-op): HP1 has one player (docs/milestones/M4.4.md §0.2).
        /// </summary>
        public override System.Type CoopPlayerClass => typeof(InvisibleHarry);

        /// <summary>
        /// Not the original (co-op, M4.4 §0.2): a spawned co-op Harry takes player 1's cloak settings (the class defaults
        /// differ from the level's placed Harry: InvisibleValue 0.15 and no cloak).
        /// </summary>
        public override void OnPlayerPossessed(int slot, bool coopSpawned)
        {
            base.OnPlayerPossessed(slot, coopSpawned);
            if (!coopSpawned) return;
            InvisibleHarry lead = null;
            foreach (var h in AllActors<InvisibleHarry>())
                if (h != this && h.PlayerIndex == 0) { lead = h; break; }
            if (lead == null) return;
            InvisibleValue = lead.InvisibleValue;
            bHasCloak = lead.bHasCloak;
            Opacity = lead.Opacity;
            bVisible = lead.bVisible;
            if (Weapon != null) Weapon.Opacity = Opacity;
            LastLocation = Location;
            IsMoving = false;
        }

        /// <summary>state Hub4.InvisibleHarry.harryfrozen: frozen by Filch/Norris; the cloak keeps fading.</summary>
        public new partial class harryfrozen
        {
            /// <summary>Hub4.InvisibleHarry.harryfrozen.PlayerTick: Super (Harry.harryfrozen), then OverrideTick.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                ((InvisibleHarry)p).OverrideTick(DeltaTime);
            }

            /// <summary>
            /// Hub4.InvisibleHarry.harryfrozen.ProcessMove: take the (zero) acceleration, no casting, no jumping; on the
            /// ground loop 'caughtbyfilch'.
            /// </summary>
            public override void ProcessMove(PlayerPawn p, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
            {
                var self = (InvisibleHarry)p;
                self.Acceleration = NewAccel;
                self.bIsTurning = UScript.Abs(DeltaRot.Yaw / DeltaTime) > 5000f;
                if (self.bJustAltFired || self.bJustFired)
                {
                    self.Velocity = Vector.Zero;
                    return;
                }
                if (self.bPressedJump) self.bPressedJump = false;   // jumping disabled
                if (self.Physics == EPhysics.PHYS_Walking) self.LoopAnim("caughtbyfilch");
            }
        }

        /// <summary>state Hub4.InvisibleHarry.stateDead (ignores Tick, AltFire, Fire): caught — reload the slot.</summary>
        public new partial class stateDead
        {
            /// <summary>Hub4.InvisibleHarry.stateDead.BeginState: stop and play 'caughtbyfilch'.</summary>
            public override void BeginState(Actor a)
            {
                var self = (InvisibleHarry)a;
                var v = self.Velocity; v.X = 0f; v.Y = 0f; self.Velocity = v;
                self.Acceleration = Vector.Zero;
                self.PlayAnim("caughtbyfilch");
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.InvisibleHarry.stateDead code: the camera to its cut state; then every 0.5 s a dead Harry
            /// (bAllowHarryToDie) loads the selected save slot — the Custom "LoadSelectedSlot" event to the presentation, as
            /// baseHarry.stateDead.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (InvisibleHarry)a;
                switch (pc)
                {
                    case 0:
                        self.Cam?.GotoState("CutState");
                        goto case 1;
                    case 1:
                        self.Sleep(0.5f);
                        return 2;
                    case 2:
                        if (self.bAllowHarryToDie) self.XLevel.Emit(new SimEvent(SimEventKind.Custom, self, baseHarry.LoadSelectedSlotEvent));
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.InvisibleHarry.FallingMount: Harry's, then OverrideTick.</summary>
        public new partial class FallingMount
        {
            /// <summary>Hub4.InvisibleHarry.FallingMount.PlayerTick.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                ((InvisibleHarry)p).OverrideTick(DeltaTime);
            }
        }

        /// <summary>state Hub4.InvisibleHarry.Mounting: Harry's, then OverrideTick.</summary>
        public new partial class Mounting
        {
            /// <summary>Hub4.InvisibleHarry.Mounting.PlayerTick.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                ((InvisibleHarry)p).OverrideTick(DeltaTime);
            }
        }

        /// <summary>state Hub4.InvisibleHarry.playeraiming: fade in first (casting shows Harry), then Harry's.</summary>
        public new partial class playeraiming
        {
            /// <summary>Hub4.InvisibleHarry.playeraiming.PlayerTick: MakeVisible, then Super.PlayerTick (no OverrideTick: IsMoving keeps its value).</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                ((InvisibleHarry)p).MakeVisible(DeltaTime);
                base.PlayerTick(p, DeltaTime);
            }
        }

        /// <summary>state Hub4.InvisibleHarry.PlayerWalking: Harry's, then OverrideTick.</summary>
        public new partial class PlayerWalking
        {
            /// <summary>Hub4.InvisibleHarry.PlayerWalking.PlayerTick.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                base.PlayerTick(p, DeltaTime);
                ((InvisibleHarry)p).OverrideTick(DeltaTime);
            }
        }
    }
}
