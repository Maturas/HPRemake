using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.13 (hp2story): functions the scripted story playthrough reached that were still stubs (docs/milestones/H2.13.md).
// Sources: work/hp2/src/hgame/*.uc (decompiled), behaviour only.

namespace HP.Game.HP2.hgame
{
    /// <summary>hgame.HPHud's pickup-prop slots: props flying to the HUD (HProp.PickupProp) register while they fly.</summary>
    public partial class HPHud
    {
        /// <summary>hgame.HPHud.RegisterPickupProp: the first free of the 20 slots (none free: a warning only).</summary>
        public virtual void RegisterPickupProp(HProp Prop)
        {
            for (int I = 0; I < 20; I++)
                if (propArray[I] == null) { propArray[I] = Prop; return; }
        }

        /// <summary>hgame.HPHud.UnregisterPickupProp: frees the prop's slot and closes the gap.</summary>
        public virtual void UnregisterPickupProp(HProp Prop)
        {
            for (int I = 0; I < 20; I++)
            {
                if (propArray[I] != Prop) continue;
                propArray[I] = null;
                for (int J = I + 1; J < 20; J++)
                {
                    propArray[J - 1] = propArray[J];
                    propArray[J] = null;
                }
                break;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.BoulderChase (Adv11bSecrets): the block that slides after Harry. The first trigger starts it on its
    /// patrol path (the slide sound), the second raises its speed to FinalGroundSpeed (the patrol animation rate scaled with
    /// it); at the path's last point it crashes and becomes a static blocker 300 high. Touching Harry while it moves kills
    /// him ('RolledOver'); bumping Diffindo vines triggers them. Not the original: the slide sound does not loop (HP.Sim's
    /// PlaySound has no loop flag).
    /// </summary>
    public partial class BoulderChase
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            TriggerCount++;
            switch (TriggerCount)
            {
                case 1:
                    PlaySound("HPSounds.Adv11_COS.Adv11b_blockslide_slide");
                    GotoState("patrol");
                    break;
                case 2:
                    GroundRunSpeed = FinalGroundSpeed;
                    fPatrolAnimRate *= GroundRunSpeed / GroundSpeed;
                    GroundSpeed = GroundRunSpeed;
                    break;
            }
        }

        public override void Global_PawnAtPatrolPoint(HP.Game.HP2.Engine.PatrolPoint pP)
        {
            if (!pP.NextPatrol_ObjectName.IsNone) return;
            PlaySound("HPSounds.Adv11_COS.Adv11b_blockslide_crash");
            GotoState("stateIdle");
            Velocity = Vector.Zero;
            Acceleration = Vector.Zero;
            AnimRate = 0f;
            SetPhysics(EPhysics.PHYS_None);
            bCollideWorld = false;
            SetCollisionSize(CollisionRadius, 300f);
            SetCollision(true, true, true);
        }

        public override void Global_Touch(Actor Other)
        {
            if (CoopIsPartyHarry(Other) && IsInState("patrol"))   // Not the original (co-op, O2 round 3b): the party Harry touched (Coop.cs)
                ((Pawn)Other).TakeDamage(10000, null, Location, Vector.Zero, "RolledOver");
        }

        public override void Global_Bump(Actor Other)
        {
            if (Other is DiffindoVines) Other.Trigger(this, this);
        }

        public new partial class patrol
        {
            /// <summary>Super(HPawn).Tick (the parent state's, **uncertain** whether the compiler bound HPawn's state or global
            /// Tick) and now and then a small dust cloud under the block.</summary>
            public override void Tick(Actor a, float dtime)
            {
                base.Tick(a, dtime);
                if (a.Rand(20) == 0)
                    a.Spawn<HP.Game.HP2.HPParticle.DustCloud01_tiny>(null, default, a.Location + new Vector(a.RandRange(-10f, 10f), a.RandRange(-40f, 40f), -100f));
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.WizDuelKiosk: the duelling club's board in the Entrance Hall; bumped by Harry (book closed) it
    /// opens the menu book on the DUEL page (HPConsole.LaunchUWindow + menuBook.OpenBook("DUEL"): the host's front end,
    /// <see cref="Hp2MenuRequests"/> "DUEL"), then ignores him for 2 s. The page starts a duel with harry.LoadLevel
    /// ("Duel0" + (curWizardDuel + 1)). Not the original: bQuickKeyEnable (the console's quick keys) is the host's.
    /// </summary>
    public partial class WizDuelKiosk
    {
        public partial class Idle
        {
            public override void Bump(Actor a, Actor Other)
            {
                if (!(Other is harry)) return;
                if (Hp2MenuRequests.Pending(a.XLevel)) return;   // menuBook.bIsOpen
                Hp2MenuRequests.Request(a.XLevel, "DUEL");
                a.GotoState("debounce");
            }
        }

        public partial class debounce
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(2.0f);
                        return 1;
                    case 1:
                        a.GotoState("Idle");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }
    }
}
