using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellpeevesthrow (work/hp1/src/HPBase/spellpeevesthrow.uc), what Peeves throws (an apple
    /// mesh): thrown up-and-forward under gravity (PHYS_Falling, 400 uu/s + 120 up), bouncing at half speed off walls;
    /// touching anyone but Peeves (or anything once it lies still) bursts it: HurtRadius (Damage 5, radius
    /// min(250, 75·DrawScale)) and gone. It also bursts 3 s after the throw (Exploding: 0.1–0.3 s later) or when
    /// damaged.
    /// </summary>
    public partial class spellpeevesthrow
    {
        bool _inTakeDamage;

        /// <summary>HPBase.spellpeevesthrow.PostBeginPlay: baseSpell's, then a 3 s timer (replacing the seeking one).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetTimer(3.0f, false);
            PreviousLocation = Vector.Zero;
        }

        /// <summary>HPBase.spellpeevesthrow.Destroyed: baseSpell's.</summary>
        public override void Global_Destroyed() => base.Global_Destroyed();

        /// <summary>
        /// HPBase.spellpeevesthrow.Timer: the burst — MiscSound (volume 3·DrawScale), a damage-triggered mover it rests
        /// on takes the damage, HurtRadius, destroy.
        /// </summary>
        public override void Global_Timer()
        {
            PlaySound(MiscSound, SoundSlot.Misc, 3.0f * DrawScale);
            if (Base is Mover m && m.bDamageTriggered)
                Base.TakeDamage(UMath.Ftol(Damage), Instigator, Location, (float)MomentumTransfer * Normal(Velocity), MyDamageType);
            HurtRadius(Damage, UMath.FMin(250f, DrawScale * 75f), MyDamageType, MomentumTransfer * DrawScale, Location);
            Destroy();
        }

        /// <summary>HPBase.spellpeevesthrow.SetWall: lie against the surface (rolled over), on a mover: based on it.</summary>
        public virtual void SetWall(Vector HitNormal, Actor Wall)
        {
            SurfaceNormal = HitNormal;
            Rotator RandRot = ToRotator(HitNormal);
            RandRot.Roll += 32768;
            SetRotation(RandRot);
            if (Wall is Mover) SetBase(Wall);
        }

        /// <summary>HPBase.spellpeevesthrow.TakeDamage (singular): burst (Exploding).</summary>
        public override void Global_TakeDamage(int NDamage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            if (_inTakeDamage) return;
            _inTakeDamage = true;
            try
            {
                if (damageType == MyDamageType) numBio = 3;
                GotoState("Exploding");
            }
            finally { _inTakeDamage = false; }
        }

        /// <summary>Engine.Projectile.RandSpin: random spin up to ±spinRate per axis and a random desired rotation.</summary>
        void RandSpin(float spinRate)
        {
            DesiredRotation = RotRand();
            var rr = RotationRate;
            rr.Yaw = UMath.Ftol(spinRate * 2f * FRand() - spinRate);
            rr.Pitch = UMath.Ftol(spinRate * 2f * FRand() - spinRate);
            rr.Roll = UMath.Ftol(spinRate * 2f * FRand() - spinRate);
            RotationRate = rr;
        }

        /// <summary>auto state HPBase.spellpeevesthrow.Flying.</summary>
        public new partial class Flying
        {
            /// <summary>HPBase.spellpeevesthrow.Flying.ProcessTouch: anyone but the thrower (or anything once landed) bursts it.</summary>
            public override void ProcessTouch(baseSpell s, Actor Other, Vector HitLocation)
            {
                var self = (spellpeevesthrow)s;
                if ((Other as Pawn) != self.Instigator || self.bOnGround) self.Global_Timer();
            }

            /// <summary>
            /// HPBase.spellpeevesthrow.Flying.HitWall: impact sound; still moving → half speed, mirrored; stopped → lies
            /// on the wall ('Hit', OnSurface).
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (spellpeevesthrow)a;
                self.PlaySound(self.ImpactSound);
                if (self.PreviousLocation != self.Location)
                {
                    self.Velocity *= 0.5f;
                    self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                    self.PreviousLocation = self.Location;
                }
                else
                {
                    self.SetPhysics(EPhysics.PHYS_None);
                    // MakeNoise(0.3): AI hearing only (not ported).
                    self.bOnGround = true;
                    self.SetWall(HitNormal, Wall);
                    self.PlayAnim("Hit");
                    self.GotoState("OnSurface");
                }
            }

            /// <summary>HPBase.spellpeevesthrow.Flying.Timer: burst soon (Exploding).</summary>
            public override void Timer(Actor a) => a.GotoState("Exploding");

            /// <summary>
            /// HPBase.spellpeevesthrow.Flying.BeginState: Speed along the rotation + 120 up (×0.7 in water); random spin;
            /// loop 'Flying'; the spawn sound.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (spellpeevesthrow)a;
                var v = ToVector(self.Rotation) * self.Speed;
                v.Z += 120f;
                if (self.Region.Zone != null && self.Region.Zone.bWaterZone) v = v * 0.7f;
                self.Velocity = v;
                self.RandSpin(100000f);
                self.LoopAnim("Flying", 0.4f);
                self.bOnGround = false;
                self.PlaySound(self.SpawnSound);
            }
        }

        /// <summary>state HPBase.spellpeevesthrow.Exploding (ignores Touch, TakeDamage): burst in 0.1–0.3 s (global Timer).</summary>
        public partial class Exploding
        {
            /// <summary>HPBase.spellpeevesthrow.Exploding.BeginState.</summary>
            public override void BeginState(Actor a) => a.SetTimer(0.1f + a.FRand() * 0.2f, false);
        }

        /// <summary>state HPBase.spellpeevesthrow.OnSurface: lying still; a touch or its timer bursts it.</summary>
        public partial class OnSurface
        {
            /// <summary>HPBase.spellpeevesthrow.OnSurface.ProcessTouch: Exploding.</summary>
            public override void ProcessTouch(baseSpell self, Actor Other, Vector HitLocation) => self.GotoState("Exploding");

            /// <summary>HPBase.spellpeevesthrow.OnSurface.CheckSurface: drip on ceilings, slide on walls.</summary>
            public override void CheckSurface(spellpeevesthrow self)
            {
                float DotProduct = Dot(self.SurfaceNormal, new Vector(0f, 0f, -1f));
                if (DotProduct > 0.7f) self.PlayAnim("Drip", 0.1f);
                else if (DotProduct > -0.5f) self.PlayAnim("Slide", 0.2f);
            }

            /// <summary>HPBase.spellpeevesthrow.OnSurface.Timer: on a mover it bursts when the mover moves it away; else at once.</summary>
            public override void Timer(Actor a)
            {
                var self = (spellpeevesthrow)a;
                if (self.Base is Mover)
                {
                    self.wallTime -= 0.2f;
                    if (self.wallTime < 0.15f) self.Global_Timer();
                    else if (VSize(self.Location - self.Base.Location) > self.BaseOffset + 4f) self.Global_Timer();
                }
                else self.Global_Timer();
            }

            /// <summary>HPBase.spellpeevesthrow.OnSurface.BeginState: wallTime 0.1; on a mover poll every 0.2 s, else burst in 0.1 s.</summary>
            public override void BeginState(Actor a)
            {
                var self = (spellpeevesthrow)a;
                self.wallTime = 0.1f;
                if (self.Base is Mover)
                {
                    self.BaseOffset = VSize(self.Location - self.Base.Location);
                    self.SetTimer(0.2f, true);
                }
                else self.SetTimer(self.wallTime, false);
            }

            /// <summary>HPBase.spellpeevesthrow.OnSurface.AnimEnd: check the surface once (DrawScale &gt; 1).</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (spellpeevesthrow)a;
                if (!self.bCheckedSurface && self.DrawScale > 1.0f) self.CheckSurface();
                self.bCheckedSurface = true;
            }
        }
    }
}
