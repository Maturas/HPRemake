using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.8 (Adv4Greenhouse): hgame.SpiderLarge — the large spider on the shared Spider walk (Spider.cs): within SightRadius
// it attacks (a pre-attack anim beyond jumpingDistanceFromHarry), walks to Harry and bites (fDamageAmount) when close;
// Rictusempra stuns it (numSpells hits flip it onto its back: OutForTheCount). Source work/hp2/src/hgame/SpiderLarge.uc;
// debug cm/ClientMessage lines left out.

namespace HP.Game.HP2.hgame
{
    public partial class SpiderLarge
    {
        static readonly string[] _begin = { "Begin" };
        static readonly string[] _beginLoop = { "Begin", "Loop" };

        public override void Global_KilledBy(Pawn EventInstigator) => GotoState("stateCrushSpider");
        public virtual void AddWebs() { }
        public virtual void SubWebs() { }

        /// <summary>hgame.SpiderLarge.HandleSpellRictusempra: stunned (HitBySpell), again while stunned (preHitBySpell).</summary>
        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            base.HandleSpellRictusempra(spell, vHitLocation);
            if (!IsInState("OutForTheCount") && !IsInState("HitBySpell"))
            {
                GroundSpeed = NormalSpeed;
                GotoState("HitBySpell");
                return true;
            }
            if (IsInState("HitBySpell"))
            {
                GroundSpeed = NormalSpeed;
                GotoState("preHitBySpell");
                return true;
            }
            return false;
        }

        /// <summary>hgame.SpiderLarge.Landed: Spider's, then the pitch levelled.</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            var r = Rotation;
            r.Pitch = 0;
            SetRotation(r);
        }

        /// <summary>hgame.SpiderLarge.UnTouch: leaving its marker stops it at the edge (RandomWait).</summary>
        public override void Global_UnTouch(Actor Other)
        {
            base.Global_UnTouch(Other);
            if (IsInState("OutForTheCount")) return;
            if (Other is SpiderMarker m && m == currentMarker)
            {
                Velocity = Vector.Zero;
                Acceleration = Vector.Zero;
                atTheEdge = true;
                GroundSpeed = NormalSpeed;
                GotoState("RandomWait");
            }
        }

        /// <summary>hgame.SpiderLarge.ReadyPosition: Harry within its saved collision radius + his − 9·DrawScale.</summary>
        public virtual bool ReadyPosition() => VSize(PlayerHarry.Location - Location) < savedCollision + PlayerHarry.CollisionRadius - 9 * DrawScale;

        void ScaledCollision(float dr) => SetCollisionSize(Def.CollisionRadius * DrawScale / Def.DrawScale - dr, Def.CollisionHeight * DrawScale / Def.DrawScale);

        void Snd(string s, float v0, float v1, float radius, float p0, float p1)
        {
            float vol = RandRange(v0, v1), pitch = RandRange(p0, p1);
            PlaySound(new ObjRef(s), SoundSlot.None, vol, false, radius, pitch);
        }

        public partial class stateCrushSpider
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                switch (pc)
                {
                    case 0: self.Sleep(0.1f); return 1;
                    case 1:
                        self.fxDestroy1ParticleEffect = self.Spawn(typeof(HP.Game.HP2.HPParticle.WebFx), null, default, self.Location) as HP.Game.HP2.Engine.ParticleFX;
                        self.fxDestroy2ParticleEffect = self.Spawn(typeof(HP.Game.HP2.HPParticle.WebDust), null, default, self.Location) as HP.Game.HP2.Engine.ParticleFX;
                        self.Sleep(0.1f); return 2;
                    case 2:
                        if (self.fxDestroy1ParticleEffect != null) self.fxDestroy1ParticleEffect.bEmit = false;
                        if (self.fxDestroy2ParticleEffect != null) self.fxDestroy2ParticleEffect.bEmit = false;
                        self.Sleep(0.05f); return 3;
                    case 3: self.Destroy(); return Stop;
                }
                return Stop;
            }
        }

        public partial class preAttackCheck
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                self.bAttacking = true;
                self.GroundSpeed = self.attackSpeed;
                self.savedCollision = self.CollisionRadius;
                self.GotoState(VSize2D(self.PlayerHarry.Location - self.Location) > self.jumpingDistanceFromHarry ? "playPreAttackAnim" : "AttackHarry");
                return Stop;
            }
        }

        public partial class playPreAttackAnim
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.vTemp = new Vector(self.PlayerHarry.Location.X, self.PlayerHarry.Location.Y, self.Location.Z);
                        self.vDir = Normal(self.vTemp - self.Location);
                        self.DesiredRotation = self.vDir.Rotation();
                        switch (self.ePreAttackAnim)
                        {
                            case enumPreAttackAnim.ATTACK_NONE: self.Sleep(0.5f); return 20;
                            case enumPreAttackAnim.ATTACK_JUMP: self.PlayAnim("walk2jump"); self.FinishAnim(); return 1;
                            case enumPreAttackAnim.ATTACK_REAR:
                                if (self.Rand(2) == 0) self.Snd("HPSounds.Critters_sfx.SPI_large_Hiss1", 0.6f, 1.0f, 200000f, 0.8f, 1.2f);
                                else self.Snd("HPSounds.Critters_sfx.SPI_large_Hiss2", 0.6f, 1.0f, 200000f, 0.8f, 1.2f);
                                self.PlayAnim("webattack"); self.FinishAnim(); return 10;
                        }
                        goto case 20;
                    case 1:
                        self.Snd("HPSounds.Critters_sfx.SPI_large_preattack", 0.6f, 1.0f, 200000f, 3.5f, 4.4f);
                        self.LoopAnim("Jump");
                        self.Sleep(0.3f); return 2;
                    case 2: self.PlayAnim("jump2walk"); self.FinishAnim(); return 20;
                    case 10: self.Sleep(0.4f); return 20;
                    case 20: self.GotoState("AttackHarry"); return Stop;
                }
                return Stop;
            }
        }

        public partial class AttackHarry
        {
            public override void BeginState(Actor a)
            {
                var self = (SpiderLarge)a;
                self.ScaledCollision(self.DrawScale >= 1.0f ? 14 * self.DrawScale : 17f);
                self.iterationCheck = 0;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderLarge)a;
                self.Global_Tick(DeltaTime);
                if (self.ReadyPosition() && !((self.PlayerHarry.myHUD as baseHUD)?.bCutSceneMode ?? false)) self.GotoState("stateBiteHarry");
                self.randomAttackSfx -= DeltaTime;
                if (self.randomAttackSfx <= 0)
                {
                    self.randomAttackSfx = self.FRand() * 5 + 1;
                    self.playAttackSound();
                }
            }

            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Walk", 1.0f);
                        self.eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
                        goto case 1;
                    case 1: self.MoveToward(self.PlayerHarry); return 2;
                    case 2: self.Sleep(0.1f); return 1;
                }
                return Stop;
            }
        }

        public partial class stateBiteHarry
        {
            public override void BeginState(Actor a) { }

            public override void EndState(Actor a)
            {
                var self = (SpiderLarge)a;
                self.ScaledCollision(0f);
                self.SetCollision(true, true, true);
                self.bAttacking = false;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.Snd("HPSounds.Critters_sfx.SPI_large_jump", 0.9f, 1.0f, 20000f, 0.8f, 1.2f);
                        self.PlayAnim("Attack", 2.0f);
                        self.Sleep(0.3f); return 1;
                    case 1:
                        if (self.Rand(2) == 0) self.Snd("HPSounds.Critters_sfx.SPI_large_bite1", 0.9f, 1.0f, 250f, 0.8f, 1.2f);
                        else self.Snd("HPSounds.Critters_sfx.SPI_large_bite2", 0.9f, 1.0f, 250f, 0.8f, 1.2f);
                        self.Sleep(0.04f); return 2;
                    case 2:
                        if (VSize(self.PlayerHarry.Location - self.Location) < self.savedCollision + self.PlayerHarry.CollisionRadius)
                            self.PlayerHarry.TakeDamage((int)self.fDamageAmount, self.Instigator, Vector.Zero, Vector.Zero, "largeSpider");
                        self.Velocity = Normal(self.Location - self.PlayerHarry.Location) * self.GroundSpeed;
                        self.Acceleration = Normal(self.Location - self.PlayerHarry.Location) * self.GroundSpeed * 2;
                        self.PlayAnim("lungeAttackend", 1.3f);
                        self.FinishAnim(); return 3;
                    case 3: self.Sleep(0.15f); return 4;
                    case 4: self.GotoState("Wander"); return Stop;
                }
                return Stop;
            }
        }

        public partial class preHitBySpell
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { a.GotoState("HitBySpell"); return Stop; }
        }

        public partial class HitBySpell
        {
            public override void BeginState(Actor a)
            {
                var self = (SpiderLarge)a;
                self.fStunned = self.timeStunnedWhenHit;
                self.ScaledCollision(0f);
                self.numSpells--;
            }

            public override void EndState(Actor a) => ((SpiderLarge)a).bStunned = false;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderLarge)a;
                self.Global_Tick(DeltaTime);
                if (!self.bStunned) return;
                self.fStunned -= DeltaTime;
                if (self.fStunned <= 0) self.GotoState("Wander");
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                switch (pc)
                {
                    case 0:
                        self.Snd("HPSounds.Critters_sfx.SPI_hit", 0.9f, 1.0f, 2000f, 0.8f, 1.2f);
                        if (self.Rand(2) == 0) self.Snd("HPSounds.Critters_sfx.SPI_large_ouch1", 0.9f, 1.0f, 2000f, 0.8f, 1.2f);
                        else self.Snd("HPSounds.Critters_sfx.SPI_large_ouch2", 0.9f, 1.0f, 2000f, 0.8f, 1.2f);
                        if (self.numSpells > 0)
                        {
                            self.Velocity = Vector.Zero;
                            self.Acceleration = Vector.Zero;
                            self.PlayAnim("jump2walk", 2.5f);
                            self.FinishAnim(); return 1;
                        }
                        self.GotoState("OutForTheCount"); return Stop;
                    case 1:
                        self.bStunned = true;
                        self.LoopAnim("Idle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class OutForTheCount
        {
            /// <summary>BeginState: the pitch as Harry's.</summary>
            public override void BeginState(Actor a)
            {
                var self = (SpiderLarge)a;
                if (self.Rotation.Pitch != self.PlayerHarry.Rotation.Pitch)
                {
                    self.currentRotation = self.Rotation;
                    self.currentRotation.Pitch = self.PlayerHarry.Rotation.Pitch;
                    self.DesiredRotation = self.currentRotation;
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderLarge)a;
                switch (pc)
                {
                    case 0:
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.SetCollisionSize(15.0f, 20.0f);
                        if (self.bDoEvent) self.TriggerEvent("OutForTheCount", self, null);
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim("flippedOver", 1.4f);
                        self.Sleep(0.72f); return 1;
                    case 1:
                        self.Snd("HPSounds.Critters_sfx.SPI_large_LandOnBack", 0.9f, 1.0f, 200000f, 0.8f, 1.2f);
                        self.Sleep(0.5f); return 2;
                    case 2:
                        self.LoopAnim("idleOnBack");
                        self.Spider = null;
                        foreach (var s in self.AllActors<Aragog>()) { self.Spider = s; break; }
                        if (self.Spider == null) return Stop;
                        self.Sleep(0.2f); return 3;
                    case 3:
                        self.fxDestroy1ParticleEffect = self.Spawn(typeof(HP.Game.HP2.HPParticle.WebFx), null, default, self.Location) as HP.Game.HP2.Engine.ParticleFX;
                        self.fxDestroy2ParticleEffect = self.Spawn(typeof(HP.Game.HP2.HPParticle.WebDust), null, default, self.Location) as HP.Game.HP2.Engine.ParticleFX;
                        self.Sleep(0.1f); return 4;
                    case 4:
                        if (self.fxDestroy1ParticleEffect != null) self.fxDestroy1ParticleEffect.bEmit = false;
                        if (self.fxDestroy2ParticleEffect != null) self.fxDestroy2ParticleEffect.bEmit = false;
                        self.Sleep(0.05f); return 5;
                    case 5: self.Destroy(); return Stop;
                }
                return Stop;
            }
        }
    }
}
