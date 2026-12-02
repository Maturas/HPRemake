using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.13 (hp2story3): the Adv11bSecrets boulder chase played by input reaches the chase's end (the crash point and the
// fire after it), which the shortened story never did. Sources: work/hp2/src/hgame/{Fireball,HallwayRunBoss}.uc
// (decompiled), behaviour only.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Fireball: a fire that lives fLifetime (3 s); a touch hurts Harry once (5), bumps
    /// count as touches, a wall bounces it back (90 % of the speed, mirrored, turned by the wall's normal).</summary>
    public partial class Fireball
    {
        public override void Global_PostBeginPlay() => SetTimer(fLifetime, false);

        public override void Global_Timer() => Destroy();

        public override void Global_Touch(Actor Other)
        {
            if (Other is Pawn p && p == Instigator) return;
            if (Other == PlayerHarry && bTouch)
            {
                Other.TakeDamage(5, null, Vector.Zero, Vector.Zero, Name.None);
                bTouch = false;
            }
            PlaySound(new ObjRef("HPSounds.Magic_sfx.spell_hit"), SoundSlot.Interact, 1.0f, false, 2000f, 1.0f);
        }

        public virtual void bounce(Vector HitNormal)
        {
            SetLocation(OldLocation);
            Velocity *= 0.9f;
            Velocity = MirrorVectorByNormal(Velocity, HitNormal);
            CurrentDir = Rotation.Vector();
            CurrentDir += HitNormal;
            SetRotation(CurrentDir.Rotation());
        }

        public override void Global_Bump(Actor Other) => Global_Touch(Other);

        public override void Global_HitWall(Vector HitNormal, Actor Wall) => bounce(HitNormal);
    }

    /// <summary>Hand port of hgame.HallwayRunBoss: triggered (the chase's end), Harry's boss encounter stops (the chase
    /// camera gives way to the standard one).</summary>
    public partial class HallwayRunBoss
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => PlayerHarry.StopBossEncounter();
    }
}
