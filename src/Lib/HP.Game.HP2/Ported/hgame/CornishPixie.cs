using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.7: Cornish pixies (Ch3Diffindo, Ch2Skurge) — hgame.CornishPixie: fly their spline path (FollowSplinePath; the path
// itself is HP2's Engine.Pawn spline port, Splines.cs) for StayOnSplineDefault seconds, then go after a Harry within
// SightRadius: fly to a point in front of him, bite (fDamageAmount), fly home; Rictusempra stuns one (numAttacks hits:
// the last makes it fall, spin and blow up on landing); hgame.PixieMarker (a group marker). Talk / attack / hit sounds draw
// the random stream (H2.5 open item).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.CornishPixie.</summary>
    public partial class CornishPixie
    {
        static CornishPixie _def;
        static CornishPixie Def => _def ??= new CornishPixie();
        static readonly string[] _begin = { "Begin" };

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            vHome = Location;
            vOriginalHome = Location;
            lockSpell = true;
            LoopAnim("Idle");
        }

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (DrawScale != Def.DrawScale)
                SetCollisionSize(Def.CollisionRadius * DrawScale / Def.DrawScale, Def.CollisionHeight * DrawScale / Def.DrawScale);
            numAttacks = numAttacksDefault;
            SetCollision(true, false, true);
            foreach (var p in AllActors<CornishPixie>())
                if (p != this && p.GroupName == GroupName && numFriends < myFriends.Length) myFriends[numFriends++] = p;
        }

        public override void PlayerCutCapture() => GotoState("CutIdle");

        public override void PlayerCutRelease()
        {
            LoopAnim("Fly");
            GotoState("stateLoopSplinePath");
        }

        public override void Global_Timer() => GotoState("BlowUpAndDie");

        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            base.HandleSpellRictusempra(spell, vHitLocation);
            GotoState("stateHitByRictusempra");
            return true;
        }

        public override void Global_Landed(Vector HitNormal)
        {
            SetTimer(0f, false);
            base.Global_Landed(HitNormal);
            GotoState("HitGround");
        }

        public virtual bool GoAfterHarry() => VSize(PlayerHarry.Location - Location) < SightRadius && !IsInState("CutIdle");

        void Say(string prefix, int n, string[] names, float vMin, float radius)
        {
            var s = new ObjRef("HPSounds.Critters_sfx." + names[Rand(n)]);
            float vol = RandRange(vMin, 1.0f), pitch = RandRange(0.8f, 1.2f);
            PlaySound(s, SoundSlot.None, vol, false, radius, pitch);
        }

        static readonly string[] _talk = { "PIX_talk_01", "PIX_talk_02", "PIX_talk_03", "PIX_talk_04", "PIX_talk_05", "PIX_talk_06" };
        static readonly string[] _attack = { "PIX_attack_01", "PIX_attack_02", "PIX_attack_03", "PIX_attack_04", "PIX_attack_05" };
        static readonly string[] _hit = { "pixie_ouch1", "pixie_ouch2", "pixie_ouch3", "pixie_ouch4", "pixie_ouch5", "pixie_ouch6" };
        static readonly string[] _bite = { "PIX_bite1", "PIX_bite2", "PIX_bite3", "PIX_bite4", "PIX_bite5" };

        public virtual void playTalkSound() => Say("talk", 6, _talk, 0.8f, 1000f);
        public virtual void playAttackSound() => Say("attack", 5, _attack, 0.6f, 10000f);
        public virtual void playHitSound() => Say("hit", 6, _hit, 0.6f, 10000f);
        public virtual void playBiteSound() => Say("bite", 5, _bite, 0.6f, 10000f);

        public partial class CutIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.Acceleration = Vector.Zero;
                a.Velocity = Vector.Zero;
                a.GotoState("waitingForTrigger");
                return Stop;
            }
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Fly");
                        if (self.waitForTrigger) { self.GotoState("waitingForTrigger"); return Stop; }
                        self.Sleep(self.FRand() * 2f);
                        return 1;
                    case 1:
                        self.GotoState("stateLoopSplinePath");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateLoopSplinePath
        {
            public override void BeginState(Actor a)
            {
                var self = (CornishPixie)a;
                self.LoopAnim("Fly");
                self.AmbientSound = self.pixieLoopSound;
                self.StayOnSpline = self.StayOnSplineDefault;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.fxFlyParticleEffect = self.Spawn(self.fxFlyParticleEffectClass, null, default, self.Location) as Engine.ParticleFX;
            }

            public override void EndState(Actor a)
            {
                var self = (CornishPixie)a;
                self.DestroyControllers();
                self.AmbientSound = default;
                self.SetPhysics(EPhysics.PHYS_Flying);
                self.bCollideWorld = true;
                self.bAlignBottom = false;
                self.fxFlyParticleEffect?.Shutdown();
            }

            /// <summary>After StayOnSpline seconds: Rictusempra-able; Harry in sight → go for him, else talk now and then;
            /// Harry within encroachRadius → attack.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (CornishPixie)a;
                self.Global_Tick(DeltaTime);
                self.StayOnSpline -= DeltaTime;
                if (self.StayOnSpline < 0f)
                {
                    self.eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
                    if (self.GoAfterHarry()) self.GotoState("stateMoveTowardHarry");
                    else
                    {
                        self.randomTalk -= DeltaTime;
                        if (self.randomTalk < 0f)
                        {
                            self.randomTalk = self.FRand() * 5f + 1f;
                            self.playTalkSound();
                        }
                    }
                }
                if (VSize(self.PlayerHarry.Location - self.Location) < self.encroachRadius) self.GotoState("stateAttackHarry");
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                ((Pawn)a).FollowSplinePath();
                return Stop;
            }
        }

        public partial class stateMoveTowardHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                self.SetPhysics(EPhysics.PHYS_Flying);
                self.vHome = self.Location;
                self.playAttackSound();
                self.GotoState("stateAttackHarry");
                return Stop;
            }
        }

        public partial class stateAttackHarry
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (CornishPixie)a;
                self.Global_Tick(DeltaTime);
                var h = self.PlayerHarry;
                if (VSize(self.Location - h.Location) <= h.CollisionRadius + self.CollisionRadius + 5f
                    && !((h.myHUD as baseHUD)?.bCutSceneMode ?? false))
                    self.GotoState("DamageHarry");
                if (VSize(self.vHome - h.Location) > self.StopAttackDistance)
                {
                    self.Velocity = Vector.Zero;
                    self.Acceleration = Vector.Zero;
                    self.GotoState("HarryGotAway");
                }
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            /// <summary>Begin/Loop: fly to the point in front of Harry (25 uu low), wait 0.1 s, again.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Fly");
                        goto case 1;
                    case 1:
                        self.vHarryAttackPosition = h.Location + h.Rotation.Vector() * (h.CollisionRadius + self.CollisionRadius + 5f) + new Vector(0f, 0f, -25f);
                        self.MoveTo(self.vHarryAttackPosition);
                        return 2;
                    case 2:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        public partial class DamageHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim("Attack", 3.0f);
                        self.Sleep(0.3f);
                        return 1;
                    case 1:
                        self.playBiteSound();
                        self.Sleep(0.1f);
                        return 2;
                    case 2:
                        self.PlayerHarry.TakeDamage((int)self.fDamageAmount, self.Owner as Pawn, self.Location, self.Velocity * 1f, "Pixie");
                        self.GotoState("stateRunAway");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateRunAway
        {
            public override string[] Labels => _begin;
            /// <summary>Begin: fly home in 0.2 s steps; if a step gains less than 5 uu go for the original home, or (already
            /// there) at Harry; within 35 uu of home: back on the spline.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Fly");
                        goto case 1;
                    case 1:
                        if (!(VSize(self.Location - self.vHome) > 35f)) { self.GotoState("stateLoopSplinePath"); return Stop; }
                        self.DistanceHome = VSize(self.Location - self.vHome);
                        self.MoveTo(self.vHome);
                        return 2;
                    case 2:
                        self.Sleep(0.2f);
                        return 3;
                    case 3:
                        if (self.DistanceHome - VSize(self.Location - self.vHome) < 5f)
                        {
                            if (self.vHome != self.vOriginalHome) self.vHome = self.vOriginalHome;
                            else
                            {
                                self.MoveTo(self.PlayerHarry.Location);
                                return 4;
                            }
                        }
                        goto case 1;
                    case 4:
                        self.Sleep(0.2f);
                        return 1;
                }
                return Stop;
            }
        }

        public partial class stateHitByRictusempra
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        {
                            self.DestroyControllers();
                            float vol = self.RandRange(0.9f, 1.0f), pitch = self.RandRange(1.6f, 2.2f);
                            self.PlaySound(new ObjRef("HPSounds.Critters_sfx.SPI_hit"), SoundSlot.None, vol, false, 2000f, pitch);
                            if (--self.numAttacks <= 0)
                            {
                                self.SetTimer(self.timeStunned, false);
                                self.bStunned = true;
                                self.fxFlyParticleEffect?.Shutdown();
                                self.SetCollision(false, false, false);
                                self.SetCollisionSize(Def.CollisionRadius / 5f, Def.CollisionHeight - (Def.CollisionHeight - 1f));
                                self.eVulnerableToSpell = ESpellType.SPELL_None;
                                self.Velocity = Vector.Zero;
                                self.Acceleration = Vector.Zero;
                                self.rHitRotation = self.Rotation;
                                self.rHitRotation.Pitch = 0;
                                self.DesiredRotation = self.rHitRotation;
                                self.SetRotation(self.rHitRotation);
                                self.playHitSound();
                                self.fxHit = self.Spawn(typeof(HP.Game.HP2.HPParticle.PixieHit), self, default, self.Location, self.Rotation) as Engine.ParticleFX;
                                self.LoopAnim("stunspin");
                                self.Sleep(0.15f);
                                return 1;
                            }
                            self.Velocity = Vector.Zero;
                            self.Acceleration = Vector.Zero;
                            self.playHitSound();
                            self.PlayAnim("stun");
                            self.FinishAnim();
                            return 2;
                        }
                    case 1:
                        self.bCollideWorld = true;
                        self.fxHit?.Shutdown();
                        self.playAttackSound();
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        return Stop;
                    case 2:
                        self.LoopAnim("Idle");
                        self.Sleep(0.1f);
                        return 3;
                    case 3:
                        self.GotoState("stateRunAway");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class HitGround
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                ((CornishPixie)a).playHitSound();
                a.GotoState("BlowUpAndDie");
                return Stop;
            }
        }

        public partial class HarryGotAway
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        self.vTemp = new Vector(self.PlayerHarry.Location.X, self.PlayerHarry.Location.Y, self.Location.Z);
                        self.vTargetDir = Normal(self.vTemp - self.Location);
                        self.DesiredRotation = self.vTargetDir.Rotation();
                        self.LoopAnim("Taunt");
                        self.playAttackSound();
                        self.Sleep(1.5f);
                        return 1;
                    case 1:
                        self.GotoState("stateRunAway");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class waitingForTrigger
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("Triggered");
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { a.LoopAnim("Fly"); return Stop; }
        }

        public partial class Triggered
        {
            public override string[] Labels => _begin;
            /// <summary>Begin: talk; with goToPatrolPoint fly to the first PatrolPoint tagged patrolPointTag (polling every
            /// 0.05 s until within 10 uu), then Harry or the spline; else the spline.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        self.playTalkSound();
                        if (!self.goToPatrolPoint) { self.GotoState("stateLoopSplinePath"); return Stop; }
                        self.pP = null;
                        foreach (var p in self.AllActors<HP.Game.HP2.Engine.PatrolPoint>(self.patrolPointTag)) { self.pP = p; break; }
                        self.LoopAnim("Fly");
                        self.MoveToward(self.pP);
                        return 1;
                    case 1:
                        if (VSize(self.Location - self.pP.Location) > 10f) { self.Sleep(0.05f); return 1; }
                        self.GotoState(self.GoAfterHarry() ? "stateMoveTowardHarry" : "stateLoopSplinePath");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class BlowUpAndDie
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (CornishPixie)a;
                switch (pc)
                {
                    case 0:
                        {
                            float vol = self.RandRange(0.6f, 1.0f), pitch = self.RandRange(0.8f, 1.2f);
                            self.PlaySound(new ObjRef("HPSounds.General.horklump_mushroom_head_explode"), SoundSlot.None, vol, false, 70000f, pitch);
                            self.fxBlowUp = self.Spawn(typeof(HP.Game.HP2.HPParticle.PixieExplode), self, default, self.Location, self.Rotation) as Engine.ParticleFX;
                            self.Sleep(0.1f);
                            return 1;
                        }
                    case 1:
                        self.fxBlowUp?.Shutdown();
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.PixieMarker (SetCollision() is a no-op; touchable, not blocking after BeginPlay).</summary>
    public partial class PixieMarker
    {
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(bCollideActors, bBlockActors, bBlockPlayers);
            bCollideWorld = false;
        }

        public override void Global_PostBeginPlay() => SetCollision(true, false, false);
        public override void Global_Touch(Actor Other) => base.Global_Touch(Other);
        public override void Global_UnTouch(Actor Other) => base.Global_UnTouch(Other);
        public override void Global_Bump(Actor Other) => Touch(Other);
    }
}
