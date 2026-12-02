using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellFireCracker (work/hp1/src/HPBase/spellFireCracker.uc), the wizard cracker of Malfoy's duel
    /// (and Quirrell's, 4.5): thrown in an arc (450 uu/s + 120 up, extra gravity 1100 while flying); on a floor it lies
    /// still (OnSurface) and Harry can pick it up by touching it; it swells at 2 s and shakes at 1 s of its 4.5 s life,
    /// then explodes — except while Harry holds it (its timer stays at 1). Thrown by Harry it explodes on contact.
    /// The explosion hurts Harry by a flat 7 (HurtRadiusCallBack) and other actors by HurtRadius (Damage 20, radius
    /// 100), with five coloured confetti particle systems (Rand(3) each).
    /// </summary>
    public partial class spellFireCracker
    {
        bool _inTakeDamage;

        /// <summary>HPBase.spellFireCracker.PostBeginPlay: baseSpell's, loop 'idle', the first baseHarry, a random colour mesh (Rand(3)).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("idle", 1f);
            PlayerHarry = null;
            foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
            switch (Rand(3))
            {
                case 0: Mesh = "HPModels.skwizardcrackergreenMesh"; break;
                case 1: Mesh = "HPModels.skwizardcrackerpurpleMesh"; break;
                case 2: Mesh = "HPModels.skwizardcrackeryellowMesh"; break;
            }
        }

        /// <summary>HPBase.spellFireCracker.Destroyed: baseSpell's.</summary>
        public override void Global_Destroyed() => base.Global_Destroyed();

        /// <summary>HPBase.spellFireCracker.AdjustLifeTimer.</summary>
        public override void AdjustLifeTimer(float NewLifeTimer) { LifeTimer = NewLifeTimer; }

        /// <summary>
        /// HPBase.spellFireCracker.DoExplode: the bang (radius 3000, pitch 0.9–1.1), a damage-triggered mover it rests on
        /// takes the damage, HurtRadius, five confetti systems (colours by Rand(3), gravity −30·(1..4)), destroy.
        /// </summary>
        public virtual void DoExplode()
        {
            PlaySound("HPSounds.hub1_sfx.MAL_candy_explodes", SoundSlot.None, null, false, 3000f, RandRange(0.9f, 1.1f));
            if (Base is Mover m && m.bDamageTriggered)
                Base.TakeDamage(UMath.Ftol(Damage), Instigator, Location, (float)MomentumTransfer * Normal(Velocity), MyDamageType);
            HurtRadius(Damage, ExplosionRadius, MyDamageType, MomentumTransfer * DrawScale, Location);
            for (int i = 0; i < 5; i++)
            {
                var a = (firecracker)Spawn(typeof(firecracker));
                int count = Rand(3);
                if (a == null) continue; // accessed none in the original (the Rand is drawn first there too)
                switch (count)
                {
                    case 0:
                        a.ColorStart.Base.R = 29; a.ColorStart.Base.G = 17; a.ColorStart.Base.B = 255;
                        a.ColorEnd.Base.R = 255; a.ColorEnd.Base.G = 128; a.ColorEnd.Base.B = 0;
                        break;
                    case 1:
                        a.ColorStart.Base.R = 254; a.ColorStart.Base.G = 18; a.ColorStart.Base.B = 24;
                        a.ColorEnd.Base.R = 24; a.ColorEnd.Base.G = 218; a.ColorEnd.Base.B = 3;
                        break;
                    case 2:
                        a.ColorStart.Base.R = 255; a.ColorStart.Base.G = 213; a.ColorStart.Base.B = 15;
                        a.ColorEnd.Base.R = 175; a.ColorEnd.Base.G = 11; a.ColorEnd.Base.B = 255;
                        break;
                }
                a.Gravity.Z = -(30 + Rand(4) * 30);
            }
            Destroy();
        }

        /// <summary>HPBase.spellFireCracker.HurtRadiusCallBack: Harry takes a flat 7 instead of the radius damage.</summary>
        public override bool HurtRadiusCallBack(Actor a)
        {
            if (a is baseHarry h)
            {
                h.TakeDamage(7, null, Location, Vector.Zero, Name.None);
                return false;
            }
            return true;
        }

        /// <summary>HPBase.spellFireCracker.ActorPickedUp: the pickup sound.</summary>
        public virtual void ActorPickedUp() => PlaySound("HPSounds.hub1_sfx.MAL_candy_pickup");

        /// <summary>HPBase.spellFireCracker.SetWall: lie against the surface (rolled over); on a mover: based on it.</summary>
        public virtual void SetWall(Vector HitNormal, Actor Wall)
        {
            SurfaceNormal = HitNormal;
            Rotator RandRot = ToRotator(HitNormal);
            RandRot.Roll += 32768;
            SetRotation(RandRot);
            if (Wall is Mover) SetBase(Wall);
        }

        /// <summary>
        /// HPBase.spellFireCracker.Tick: baseSpell's; extra gravity while flying; the life timer: swell (&lt; 2 s), shake
        /// (&lt; 1 s), explode below 0 unless the player Harry holds it (then the timer stays at 1).
        /// Not the original (co-op): any Harry holding it keeps it from exploding.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (IsInState("Flying"))
            {
                var acc = Acceleration;
                acc.Z = -GravityBoost;
                Acceleration = acc;
            }
            LifeTimer -= DeltaTime;
            if (LifeTimer < 2f && !bCrackerSwelling)
            {
                PlaySound("HPSounds.Hub1_sfx.Cracker_Stretch_01");
                PlayAnim("swell", 2f);
                bCrackerSwelling = true;
            }
            else if (LifeTimer < 1f && !bCrackerThrobbing)
            {
                LoopAnim("shake", 1f);
                bCrackerThrobbing = true;
            }
            else if (LifeTimer < 1f)
            {
                if (HeldByHarry()) LifeTimer = 1f;
                else if (LifeTimer < 0f) DoExplode();
            }
        }

        bool HeldByHarry()
        {
            if (PlayerHarry != null && PlayerHarry.CarryingActor == this) return true;
            foreach (var h in AllActors<baseHarry>()) if (h.CarryingActor == this) return true;
            return false;
        }

        /// <summary>HPBase.spellFireCracker.TakeDamage (singular): explode.</summary>
        public override void Global_TakeDamage(int NDamage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            if (_inTakeDamage) return;
            _inTakeDamage = true;
            try
            {
                if (damageType == MyDamageType) numBio = 3;
                DoExplode();
            }
            finally { _inTakeDamage = false; }
        }

        /// <summary>Engine.Projectile.RandSpin.</summary>
        void RandSpin(float spinRate)
        {
            DesiredRotation = RotRand();
            var rr = RotationRate;
            rr.Yaw = UMath.Ftol(spinRate * 2f * FRand() - spinRate);
            rr.Pitch = UMath.Ftol(spinRate * 2f * FRand() - spinRate);
            rr.Roll = UMath.Ftol(spinRate * 2f * FRand() - spinRate);
            RotationRate = rr;
        }

        /// <summary>auto state HPBase.spellFireCracker.Flying.</summary>
        public new partial class Flying
        {
            /// <summary>HPBase.spellFireCracker.Flying.ProcessTouch: anyone but the thrower (or once landed): explode.</summary>
            public override void ProcessTouch(baseSpell s, Actor Other, Vector HitLocation)
            {
                var self = (spellFireCracker)s;
                if ((Other as Pawn) != self.Instigator || self.bOnGround) self.DoExplode();
            }

            /// <summary>HPBase.spellFireCracker.Flying.Touch: Super (Engine.Projectile.Touch).</summary>
            public override void Touch(Actor a, Actor Other) => ((spellFireCracker)a).Global_Touch(Other);

            /// <summary>HPBase.spellFireCracker.Flying.Bump: as a touch.</summary>
            public override void Bump(Actor a, Actor Other) => ((spellFireCracker)a).ProcessTouch(Other, Vector.Zero);

            /// <summary>HPBase.spellFireCracker.Flying.Tick: global Tick; then the throw velocity is forced for iKeepResettingVel ticks.</summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (spellFireCracker)a;
                self.Global_Tick(dtime);
                if (self.iKeepResettingVel > 0)
                {
                    self.Velocity = self.vInitialVelSave;
                    self.iKeepResettingVel--;
                }
            }

            /// <summary>
            /// HPBase.spellFireCracker.Flying.HitWall: Harry is ignored; a floor (normal·Z &gt; 0.8) stops it (explodes first
            /// when thrown by Harry) and it lies there (OnSurface); a wall kills the horizontal speed.
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (spellFireCracker)a;
                if (Wall is baseHarry) return;
                if (Dot(HitNormal, new Vector(0f, 0f, 1f)) > 0.8f)
                {
                    if (self.bExplodeOnContact)
                    {
                        self.ProcessTouch(Wall, self.Location);
                        if (self.bDeleteMe) return;
                    }
                    self.SetPhysics(EPhysics.PHYS_None);
                    // MakeNoise(0.3): AI hearing only (not ported).
                    self.bOnGround = true;
                    self.PlaySound(self.ImpactSound);
                    self.SetWall(HitNormal, Wall);
                    self.PlayAnim("Hit");
                    self.GotoState("OnSurface");
                }
                else
                {
                    var v = self.Velocity; v.X = 0f; v.Y = 0f; self.Velocity = v;
                }
            }

            /// <summary>
            /// HPBase.spellFireCracker.Flying.BeginState: Malfoy's throw sound; Speed along the rotation + 120 up (×0.7 in
            /// water); random spin; loop 'Flying'; the spawn sound.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (spellFireCracker)a;
                self.PlaySound("HPSounds.hub1_sfx.Malfoy_throws", SoundSlot.Interact, 1.0f, false, 1000.0f, 1.0f);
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

        /// <summary>state HPBase.spellFireCracker.OnSurface: lying on the floor.</summary>
        public partial class OnSurface
        {
            /// <summary>
            /// HPBase.spellFireCracker.OnSurface.ProcessTouch: a Harry with empty hands picks it up (HarryCarrying, no
            /// collision); a boss touching it only makes it non-colliding.
            /// </summary>
            public override void ProcessTouch(baseSpell s, Actor Other, Vector HitLocation)
            {
                var self = (spellFireCracker)s;
                if (Other is baseHarry h && h.CarryingActor == null)
                {
                    h.SetCarryingActor(self);
                    self.SetCollision(false, false, false);
                    self.GotoState("HarryCarrying");
                }
                else if (Other is baseBoss) self.SetCollision(false, false, false);
            }

            /// <summary>HPBase.spellFireCracker.OnSurface.Bump: as a touch.</summary>
            public override void Bump(Actor a, Actor Other) => ((spellFireCracker)a).ProcessTouch(Other, Vector.Zero);
        }
    }
}
