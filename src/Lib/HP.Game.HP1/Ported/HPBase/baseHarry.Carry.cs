using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Carrying and throwing (M4.1, Malfoy's wizard-cracker duel; reused by Quirrell's in 4.5): Harry picks up a landed
    /// cracker (spellFireCracker.OnSurface.ProcessTouch → SetCarryingActor), holds it in his right hand (the upper-body
    /// anim channel raises the arm; the cracker follows Pawn.WeaponLoc every tick), and in a boss fight without casting
    /// the cast button throws it (the channel's 'throw' calls ThrowCarryingActor 0.225 s in). The space key (HPConsole)
    /// also throws while carrying.
    /// </summary>
    public partial class baseHarry
    {
        /// <summary>
        /// InputFrame.ExecCustom bits for the console keys HPConsole handles itself (Space is unbound in DefUser.ini):
        /// press = bSpacePressed, bBoostKeyPressed, bSkipKeyPressed true; release = all false (HPConsole.KeyEvent
        /// IK_SPACE, work/hp1/src/HPMenu/HPConsole.uc).
        /// </summary>
        public const uint ExecSpacePress = 1u, ExecSpaceRelease = 2u;

        /// <summary>
        /// HPMenu.HPConsole.bSpacePressed / bBoostKeyPressed. Not the original: the console's flags live on each Harry
        /// (one console per player in co-op); identical with one player.
        /// </summary>
        public bool bSpacePressed, bBoostKeyPressed;

        /// <summary>HPConsole.KeyEvent(IK_SPACE) press/release as exec bits (see <see cref="ExecSpacePress"/>).</summary>
        public override void ExecCustom(uint bits)
        {
            base.ExecCustom(bits);
            if ((bits & ExecSpacePress) != 0) { bSpacePressed = true; bBoostKeyPressed = true; bSkipKeyPressed = true; }
            if ((bits & ExecSpaceRelease) != 0) { bSpacePressed = false; bBoostKeyPressed = false; bSkipKeyPressed = false; }
        }

        /// <summary>
        /// HPBase.baseHarry.SetCarryingActor: carrying hides the wand, raises the arm (channel) and combines Harry's
        /// animations with it; a cracker plays its pickup sound. Letting go shows the wand. bThrow is cleared.
        /// </summary>
        public virtual void SetCarryingActor(Actor A)
        {
            CarryingActor = A;
            if (CarryingActor != null)
            {
                if (Weapon != null) Weapon.bHidden = true;
                HarryAnimChannel?.GotoStateHoldUpArm();
                HarryAnimType = EAnimType.AT_Combine;
                if (A is spellFireCracker fc) fc.ActorPickedUp();
            }
            else if (Weapon != null) Weapon.bHidden = false;
            bThrow = false;
        }

        /// <summary>
        /// HPBase.baseHarry.ThrowCarryingActor (called by the channel's throw): a cracker flies (explodes on contact, no
        /// target), falling, 500 uu/s along Harry's yaw pitched up 30° (5461 units), kept for 2 ticks against the first
        /// physics; the instigator is Harry; it collides again; let go.
        /// </summary>
        public virtual void ThrowCarryingActor()
        {
            if (bThrow && CarryingActor is Projectile)
            {
                bThrow = false;
                var fc = CarryingActor as spellFireCracker;
                if (fc != null)
                {
                    CarryingActor.GotoState("Flying");
                    fc.bExplodeOnContact = true;
                    fc.Target = null;
                }
                CarryingActor.SetPhysics(EPhysics.PHYS_Falling);
                Rotator r = Rotation;
                r.Pitch = 30 * 65536 / 360;
                Vector v = ToVector(r);
                v *= 500f;
                CarryingActor.Velocity = v;
                if (fc != null)
                {
                    fc.iKeepResettingVel = 2;
                    fc.vInitialVelSave = v;
                }
                CarryingActor.Instigator = this;
                CarryingActor.SetCollision(true, true, false);
                SetCarryingActor(null);
            }
        }

        /// <summary>
        /// The hand position for the carried actor (Pawn.WeaponLoc/WeaponRot), with the anim channel's pose on the upper
        /// body while Harry's animations combine with it. Not the original: the engine computes these while drawing the
        /// previous frame; here they are computed when the script reads them (see Pawn.UpdateWeaponCoords).
        /// </summary>
        public void UpdateHandCoords()
        {
            var ch = HarryAnimChannel;
            if (ch != null && !ch.bDeleteMe && HarryAnimType == EAnimType.AT_Combine && !ch.AnimSequence.IsNone)
                UpdateWeaponCoords(ch.AnimSequence, ch.AnimFrame, ch.ChannelRootBone);
            else UpdateWeaponCoords();
        }

        /// <summary>
        /// Engine.Actor.CreateAnimChannel (native 265) as Harry.PostBeginPlay uses it: spawn the channel actor (owner
        /// Harry, at his location and rotation, same mesh, DT_None, not colliding) that animates the bones from <paramref name="RootBone"/> down.
        /// **uncertain**: the native's spawn details (location, flags); only the channel's animation state is used.
        /// </summary>
        public HP.Game.HP1.Engine.AnimChannel CreateAnimChannel(System.Type NewClass, EAnimType Type, Name RootBone)
        {
            var ch = (HP.Game.HP1.Engine.AnimChannel)Spawn(NewClass, this, default, Location, Rotation);
            if (ch == null) return null;
            ch.Mesh = Mesh;
            ch.DrawType = EDrawType.DT_None;   // the original channel: DT_None, not hidden, the creator's rotation (m4_0 smoke traces @1)
            ch.SetCollision(false, false, false);
            ch.ChannelType = Type;
            ch.ChannelRootBone = RootBone;
            return ch;
        }
    }

    /// <summary>
    /// Hand port of HPBase.cHarryAnimChannel (work/hp1/src/HPBase/cHarryAnimChannel.uc): Harry's upper-body channel
    /// ('harry spine1' down): idle, holding the arm up (trans2throw), throwing (throw at 1.5, the release 0.3375/1.5 s
    /// in, back to idle; the reset of Harry's animation type after GotoStateIdle is never reached).
    /// </summary>
    public partial class cHarryAnimChannel
    {
        /// <summary>HPBase.cHarryAnimChannel.GotoStateHoldUpArm: only from idle.</summary>
        public virtual void GotoStateHoldUpArm()
        {
            if (IsInState("stateIdle")) GotoState("stateHoldUpArm");
        }

        /// <summary>HPBase.cHarryAnimChannel.GotoStateIdle.</summary>
        public virtual void GotoStateIdle() => GotoState("stateIdle");

        /// <summary>HPBase.cHarryAnimChannel.GotoStateThrow.</summary>
        public virtual void GotoStateThrow() => GotoState("stateThrow");

        /// <summary>state HPBase.cHarryAnimChannel.stateHoldUpArm.</summary>
        public partial class stateHoldUpArm
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.cHarryAnimChannel.stateHoldUpArm code: 'trans2throw' to its end, then wait.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        (a.Owner as baseHarry)?.ClientMessage("hold up arm");
                        a.PlayAnim("trans2throw", 1.0f);
                        a.FinishAnim();
                        return 1;
                    case 1:
                        a.Sleep(1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HPBase.cHarryAnimChannel.stateThrow.</summary>
        public partial class stateThrow
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HPBase.cHarryAnimChannel.stateThrow code: 'throw' at 1.5; 0.3375/1.5 s later Harry lets go
            /// (ThrowCarryingActor); at the end idle (the lines after GotoStateIdle are never run).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("throw", 1.5f);
                        self.Sleep(0.3375f / 1.5f);
                        return 100;
                    case 100:
                        (self.Owner as baseHarry)?.ThrowCarryingActor();
                        self.FinishAnim();
                        return 101;
                    case 101:
                        // The state change ends the code here (sim-core §5): the original's following
                        // "HarryAnimType = AT_Replace; GotoState('stateIdle')" is never reached, so Harry keeps combining.
                        self.GotoStateIdle();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.Engine
{
    /// <summary>Engine.AnimChannel (native aux animation channel): the channel's blend type and root bone, set by CreateAnimChannel.</summary>
    public partial class AnimChannel
    {
        /// <summary>The EAnimType the channel was created with (CreateAnimChannel's Type).</summary>
        public EAnimType ChannelType;

        /// <summary>The first bone the channel animates (CreateAnimChannel's RootBone).</summary>
        public Name ChannelRootBone;
    }
}

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// HarryPotter.Harry.DropCarryingActor (hit / falling): the carried actor drops (falling, 125 up) and is let go.
        /// </summary>
        public virtual void DropCarryingActor()
        {
            CarryingActor.SetPhysics(EPhysics.PHYS_Falling);
            CarryingActor.Velocity = new Vector(0f, 0f, 125f);
            SetCarryingActor(null);
        }
    }
}
