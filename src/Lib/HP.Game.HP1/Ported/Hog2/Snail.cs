using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPParticle;
using HP.Game.HP1.HarryPotter;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.Snail (work/hp1/src/Hog2/Snail.uc) (M4.2): it patrols its PatrolPoints with baseChar's patrol
    /// state, drags a SnailTrailFX and every 0.5 s (when it moved more than 20 uu) drops a SnailTrailColObj that lives
    /// 0.9 × the trail life and hurts Harry 5 when he walks into it. Touching something blocking turns it back to its
    /// last patrol point; touching Harry hurts him 5 and stuns the snail; Flipendo stuns it (stateStunned: ouch,
    /// a full turn in three steps, 'idle2stun', fStunTime, 'stun2idle', patrol) and sends its Event (once with
    /// bOnlySendTriggerOnce). A random slither sound every 3–8 s. Its touches and bumps already apply to any baseHarry
    /// (co-op needs no change); the trail's damage applies to any Harry.
    /// </summary>
    public partial class Snail
    {
        /// <summary>
        /// Hog2.Snail.PostBeginPlay (no Super): move direction (1, 0, 0), tether origin here, the SnailTrailFX (Lifetime
        /// = fSnailTrailLife), a repeating timer of RandRange(3, 8) s.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            vMoveDir = new Vector(1f, 0f, 0f);
            vOriginalLoc = Location;
            bOutsideOfTether = false;
            fRotVel = 0f;
            SpawnGooColBoxTimer = 0f;
            ParticleFXActor = (HP.Game.HP1.Engine.ParticleFX)Spawn(typeof(SnailTrailFX), null, default, Location);
            if (ParticleFXActor != null) ParticleFXActor.Lifetime.Base = fSnailTrailLife;
            SetTimer(RandRange(3.0f, 8.0f), true);
        }

        /// <summary>Hog2.Snail.Timer: a new RandRange(3, 8) s period; slither sound 1 or 2 (Rand(2)) at RandRange volume/pitch.</summary>
        public override void Global_Timer()
        {
            SetTimer(RandRange(3.0f, 8.0f), true);
            ObjRef snd = Rand(2) == 0 ? (ObjRef)"HPSounds.Snail_sfx.snail_slither1" : (ObjRef)"HPSounds.Snail_sfx.snail_slither2";
            float vol = RandRange(0.8f, 1.0f);
            float pitch = RandRange(0.8f, 1.1f);
            PlaySound(snd, SoundSlot.None, vol, false, null, pitch);
        }

        /// <summary>
        /// Hog2.Snail.HandleFlipSpell (from baseChar.TakeSpellEffect): send Event (cleared after the first with
        /// bOnlySendTriggerOnce), stateStunned, stay a Flipendo target. No return statement: false.
        /// </summary>
        public override bool HandleFlipSpell()
        {
            if (!Event.IsNone)
            {
                TriggerEvent(Event, this, this);
                if (bOnlySendTriggerOnce) Event = Name.None;
            }
            GotoState("stateStunned");
            bFlipTarget = true;
            return false;
        }

        /// <summary>
        /// Hog2.Snail.Touch: anything blocking that is not its own trail or a spell turns a patrol-point snail back
        /// (bGoBackToLastNavPoint, via stateGotoPatrol); a baseHarry not in 'hit' is stopped and takes 5; the snail is
        /// stunned by touching Harry.
        /// </summary>
        public override void Global_Touch(Actor other)
        {
            if (!(other is SnailTrailColObj) && !(other is baseSpell) && other.bBlockActors)
            {
                if (bFollowPatrolPoints)
                {
                    bGoBackToLastNavPoint = true;
                    GotoState("stateGotoPatrol");
                }
            }
            if (other is baseHarry h)
            {
                if (!h.IsInState("hit"))
                {
                    h.Acceleration = Vector.Zero;
                    h.TakeDamage(5, null, Vector.Zero, Vector.Zero, Name.None);
                }
                GotoState("stateStunned");
            }
        }

        /// <summary>Hog2.Snail.Bump: as Touch.</summary>
        public override void Global_Bump(Actor other) => Touch(other);

        /// <summary>Hog2.Snail.HitWall: as touching the wall.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall) => Touch(Wall);

        /// <summary>
        /// Hog2.Snail.Tick (no Super): the trail sits CollisionHeight below the snail; every 0.5 s, when the snail moved
        /// more than 20 uu since the last one, a SnailTrailColObj with LifeSpan 0.9 × the trail's Lifetime.Base.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            ParticleFXActor?.SetLocation(Location - Vec(0f, 0f, CollisionHeight * 1.0f));
            SpawnGooColBoxTimer += DeltaTime;
            if (SpawnGooColBoxTimer > 0.5f)
            {
                SpawnGooColBoxTimer = 0f;
                if (VSize(Location - vLastGooSpawnLoc) > 20f)
                {
                    vLastGooSpawnLoc = Location;
                    var a = Spawn(typeof(SnailTrailColObj), null, default, Location);
                    if (a != null)
                    {
                        a.LifeSpan = ParticleFXActor != null ? ParticleFXActor.Lifetime.Base : 0f;
                        a.LifeSpan *= 0.9f;
                    }
                }
            }
        }

        /// <summary>state Hog2.Snail.stateGotoPatrol: straight back to patrol (leaves a latent MoveTo).</summary>
        public partial class stateGotoPatrol
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) a.GotoState("Patrol");
                return Stop;
            }
        }

        /// <summary>state Hog2.Snail.stateStunned.</summary>
        public partial class stateStunned
        {
            /// <summary>Hog2.Snail.stateStunned.Touch: nothing.</summary>
            public override void Touch(Actor self, Actor Other) { }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.Snail.stateStunned code: ouch 1/2 (Rand(2)) at RandRange volume/pitch; stop; loop 'idlefast'; turn a
            /// full circle in three TurnTo steps (21845, 21845, 21846); 'idle2stun'; sleep fStunTime; 'stun2idle'; loop
            /// 'idleslow'; patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Snail)a;
                switch (pc)
                {
                    case 0:
                    {
                        ObjRef snd = self.Rand(2) == 0 ? (ObjRef)"HPSounds.Snail_sfx.snail_ouch1" : (ObjRef)"HPSounds.Snail_sfx.snail_ouch2";
                        float vol = self.RandRange(0.8f, 1.0f);
                        float pitch = self.RandRange(0.8f, 1.1f);
                        self.PlaySound(snd, SoundSlot.None, vol, false, null, pitch);
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim("idlefast");
                        self.TurnTo(self.Location + ToVector(self.Rotation + new Rotator(0, 21845, 0)));
                        return 100;
                    }
                    case 100: self.TurnTo(self.Location + ToVector(self.Rotation + new Rotator(0, 21845, 0))); return 101;
                    case 101: self.TurnTo(self.Location + ToVector(self.Rotation + new Rotator(0, 21846, 0))); return 102;
                    case 102: self.PlayAnim("idle2stun"); self.FinishAnim(); return 103;
                    case 103: self.Sleep(self.fStunTime); return 104;
                    case 104: self.PlayAnim("stun2idle"); self.FinishAnim(); return 105;
                    case 105:
                        self.LoopAnim("idleslow");
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Snail.TurnToNewDir (no script enters it): every 0.5 s turn to vMoveDir and patrol.</summary>
        public partial class TurnToNewDir
        {
            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Snail)a;
                switch (pc)
                {
                    case 0:
                    case 1: self.Sleep(0.5f); return 100;
                    case 100: self.TurnTo(self.Location + self.vMoveDir); return 101;
                    case 101: self.GotoState("patrol"); return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hog2.SnailTrailColObj (work/hp1/src/Hog2/SnailTrailColObj.uc): a piece of slime trail; a Harry not in
    /// 'hit' walking into it hears a hit sound (Rand(2)), is stopped and takes 5.
    /// </summary>
    public partial class SnailTrailColObj
    {
        /// <summary>auto state Hog2.SnailTrailColObj.JustSittinThere.</summary>
        public partial class JustSittinThere
        {
            /// <summary>Hog2.SnailTrailColObj.JustSittinThere.Touch: hurts a Harry (HarryPotter.Harry) not already hit.</summary>
            public override void Touch(Actor self, Actor other)
            {
                if (other is Harry h && !h.IsInState("hit"))
                {
                    if (self.Rand(2) == 0) self.PlaySound("HPSounds.Snail_sfx.snail_hit_01", SoundSlot.None);
                    else self.PlaySound("HPSounds.Snail_sfx.snail_hit_02", SoundSlot.None);
                    h.Acceleration = Vector.Zero;
                    h.TakeDamage(5, null, self.Location, Vector.Zero, Name.None);
                }
            }
        }
    }
}
