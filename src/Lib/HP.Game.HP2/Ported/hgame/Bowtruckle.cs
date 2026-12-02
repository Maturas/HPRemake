using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.7: Ch3Diffindo's Bowtruckles — hgame.Bowtruckle (idles and wanders round its home; a Harry within SightRadius gets a
// twig thrown at him from afar, or a taunt; close by it runs at him; a bump hurts him and makes it react; Diffindo makes
// it drop bark and vanish) and hgame.BowTruckleTwig (the thrown twig: hurts Harry on touch, breaks on a wall or after its
// lifetime). Wandering, taunts and the throw's spread draw the random stream (H2.5 open item). The twig rides the hand
// bone (AttachToOwner 'bip01 R Hand'; H2.8: followed each tick by HP.Sim's KW-v79 bone trailer).

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.Bowtruckle.</summary>
    public partial class Bowtruckle
    {
        static readonly string[] _begin = { "Begin" };

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            vHome = Location;
            if (ThrowDelay <= 0f) ThrowDelay = 0.01f;
            NumMeshs = 0;
            for (int i = 0; i < 8; i++)
                if (Meshs[i].IsNone) { NumMeshs = i; break; }
            if (NumMeshs == 0)
            {
                Meshs[0] = new ObjRef("HProps.skWiggentreeBarkMesh");
                NumMeshs = 1;
            }
        }

        public virtual ObjRef GetRandomMesh() => Meshs[Rand(NumMeshs)];

        /// <summary>hgame.Bowtruckle.GetObjectToThrow: a twig in the right hand (not colliding), its mesh, particles,
        /// damage, scale and lifetime; held.</summary>
        public virtual void GetObjectToThrow()
        {
            objectToThrow = Spawn(typeof(BowTruckleTwig)) as BowTruckleTwig;
            if (objectToThrow == null) return;
            objectToThrow.SetCollision(false, false, false);
            objectToThrow.SetOwner(this);
            objectToThrow.bRotateToDesired = false;
            objectToThrow.AttachToOwner("bip01 R Hand");
            objectToThrow.Mesh = GetRandomMesh();
            objectToThrow.Particles = Particles.Twig;
            objectToThrow.Damage = Damage.ByTwig;
            objectToThrow.DrawScale = TwigScale;
            objectToThrow.MaxLiveTime = ThrowTime + 0.5f;
            aHolding = objectToThrow;
        }

        public override bool Global_HandleSpellDiffindo(baseSpell spell, Vector vHitLocation)
        {
            base.Global_HandleSpellDiffindo(spell, vHitLocation);
            if (!IsInState("stateHitBySpell")) GotoState("stateHitBySpell");
            return true;
        }

        public virtual void DestroyActor(Actor A)
        {
            Spawn(Particles.Died, null, default, Location, new Rotator(0, 0, 0));
            A.eVulnerableToSpell = ESpellType.SPELL_None;
            A.bHidden = true;
            A.Destroy();
        }

        /// <summary>hgame.Bowtruckle.RandomPosition: the throw's horizontal part turned by up to ±(1 − Accuracy)·45°.</summary>
        public virtual Vector RandomPosition(Vector NewPos, float Accuracy)
        {
            float spread = (1.0f - Accuracy) * 8192f;
            var D = new Vector(NewPos.X, NewPos.Y, 0f);
            var R = D.Rotation();
            R.Yaw += (int)RandRange(-spread, spread);
            var rv = R.Vector() * VSize(D);
            rv.Z = NewPos.Z;
            return rv;
        }

        /// <summary>hgame.Bowtruckle.DropBark: one piece of bark tossed up from above it in a random direction.</summary>
        public virtual void DropBark(Vector Loc, float Height)
        {
            var sloc = Loc;
            sloc.Z += Height + 30f;
            var A = Spawn(typeof(WiggentreeBark), null, default, sloc, RotRand(this));
            if (A == null) return;
            if (A is HPawn hp) hp.bDespawnable = false;
            float angle = RandRange(0.0f, 6.2832f);
            float len = RandRange(BarkDist.Min, BarkDist.Max);
            A.Velocity.X = len * (float)Math.Cos(angle);
            A.Velocity.Y = len * (float)Math.Sin(angle);
            A.Velocity.Z = 100.0f + FRand() * 100f;
            A.DrawScale = TwigScale;
        }

        /// <summary>Core.Object.RotRand (no roll): pitch and yaw from appRand (UObject::execRotRand).</summary>
        static Rotator RotRand(Actor a) => new Rotator(a.Rand(65536), a.Rand(65536), 0);

        public virtual bool CloseToHome() => VSize(Location - vHome) < travelFromHome;
        public virtual bool FarFromHarry() => bInCutScene || VSize(PlayerHarry.Location - Location) > SightRadius;

        static readonly string[] _ouch = { "BOW_ouch_01", "BOW_ouch_02", "BOW_ouch_03", "BOW_ouch_04", "BOW_ouch_05", "BOW_ouch_06", "BOW_ouch_07" };
        static readonly string[] _taunt = { "BOW_taunt1", "BOW_taunt2", "BOW_taunt3", "BOW_taunt4", "BOW_taunt5", "BOW_taunt6", "BOW_taunt7", "BOW_taunt8", "BOW_taunt9" };
        static readonly string[] _attack = { "BOW_attack1", "BOW_attack2", "BOW_attack3", "BOW_attack4" };
        static readonly string[] _surprise = { "BOW_surprise1", "BOW_surprise2", "BOW_surprise3", "BOW_surprise4", "BOW_surprise5" };

        static ObjRef Snd(string n) => new ObjRef("HPSounds.Critters_sfx." + n);

        /// <summary>hgame.Bowtruckle.PlaySoundOuch: a random ouch; its duration (the hit state waits for it).</summary>
        public virtual float PlaySoundOuch()
        {
            var s = Snd(_ouch[Rand(7)]);
            float d = GetSoundDuration(s);
            PlaySound(s);
            return d;
        }

        // The taunt/attack sound names are presentation; the draws (Rand(9), Rand(4)) are kept for the random stream.
        public virtual void PlaySoundTaunt() => PlaySound(Snd(_taunt[Rand(9)]));
        public virtual void PlaySoundAttack() => PlaySound(Snd(_attack[Rand(4)]));
        public virtual void PlaySoundSurprise() => PlaySound(Snd(_surprise[Rand(5)]));

        /// <summary>hgame.Bowtruckle.Bump: Harry bumping it (not while it attacks or is hit) is hurt and it reacts.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (!(Other is harry h)) return;
            if (GetStateName() == "stateAttackHarry" || IsInState("stateHitBySpell")) return;
            h.TakeDamage(Damage.ByBowTruckle, null, Vector.Zero, Vector.Zero, Name.None);
            GotoState("stateAttackHarry");
        }

        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (IsInState("stateGoHome") || IsInState("stateHitBySpell")) return;
            GotoState("stateGoHome");
        }

        public override void PlayerCutCapture() => bInCutScene = true;
        public override void PlayerCutRelease() => bInCutScene = false;

        /// <summary>hgame.Bowtruckle.Tick: near home and with Harry in sight, while idling or wandering: from beyond
        /// startExcited a taunt (TauntProbability) or a throw, from beyond startAttack a throw, closer it runs at him.</summary>
        public override void Global_Tick(float deltaT)
        {
            base.Global_Tick(deltaT);
            if (IsInState("stateHitBySpell") || bInCutScene) return;
            if (VSize(vHome - Location) > startExcited) return;
            float d = VSize(PlayerHarry.Location - Location);
            if (d > SightRadius) return;
            if (!IsInState("stateIdle") && !IsInState("stateGoSomeWhere")) return;
            if (d > startExcited)
            {
                GotoState(FRand() < TauntProbability ? "stateTaunt" : "stateThrow");
                return;
            }
            GotoState(d > startAttack ? "stateThrow" : "stateGotoHarry");
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            /// <summary>Begin: stop; with Harry in sight poll every 0.01 s (home if it strayed); else idle 2–3 s, then home or a
            /// wander.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Bowtruckle)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        if (!self.FarFromHarry())
                        {
                            self.Sleep(0.01f);
                            return 1;
                        }
                        self.LoopAnim("Idle");
                        self.Sleep(self.RandRange(2.0f, 3.0f));
                        return 2;
                    case 1:
                        if (VSize(self.vHome - self.Location) > self.startExcited) { self.GotoState("stateGoHome"); return Stop; }
                        goto case 0;
                    case 2:
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.GotoState(self.CloseToHome() ? "stateGoSomeWhere" : "stateGoHome");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        /// <summary>Walk anim, turn to the point, keep that yaw, walk there, idle.</summary>
        static int WalkTo(Bowtruckle self, int pc, Name anim, Func<Vector> dest)
        {
            switch (pc)
            {
                case 0:
                    self.LoopAnim(anim);
                    self.TurnTo(dest());
                    return 1;
                case 1:
                    self.DesiredRotation.Yaw = self.Rotation.Yaw;
                    self.MoveTo(dest());
                    return 2;
                case 2:
                    self.GotoState("stateIdle");
                    return StateNode.Stop;
            }
            return StateNode.Stop;
        }

        public partial class stateGoHome
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { var s = (Bowtruckle)a; return WalkTo(s, pc, "Walk", () => s.vHome); }
        }

        public partial class stateGoSomeWhere
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var s = (Bowtruckle)a;
                if (pc == 0)
                {
                    s.vNewPos = s.vHome + VRand(s) * s.travelFromHome;
                    s.vNewPos.Z = s.vHome.Z;
                }
                return WalkTo(s, pc, "Walk", () => s.vNewPos);
            }
        }

        public partial class stateGotoHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { var s = (Bowtruckle)a; return WalkTo(s, pc, "walkexcited", () => s.PlayerHarry.Location); }
        }

        /// <summary>Core.Object.VRand (UObject::execVRand, Core.dll!0x3dda0): appFrand cube samples inside the unit sphere,
        /// normalised (as GNOME's).</summary>
        static Vector VRand(Actor a)
        {
            float x, y, z;
            do
            {
                x = a.FRand() * 2f - 1f;
                y = a.FRand() * 2f - 1f;
                z = a.FRand() * 2f - 1f;
            } while (x * x + y * y + z * z > 1f);
            double inv = 1.0 / Math.Sqrt(x * x + y * y + z * z);
            return new Vector((float)(inv * x), (float)(inv * y), (float)(inv * z));
        }

        public partial class stateThrow
        {
            public override string[] Labels => _begin;
            /// <summary>Begin: stop, face Harry, a twig in hand, the surprise sound, the Attack anim; 0.5 s later throw it to
            /// reach him in ThrowTime (gravity −256), spread by the accuracy for his distance; wait ThrowDelay (or the anim),
            /// idle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Bowtruckle)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.TurnTo(self.PlayerHarry.Location);
                        return 1;
                    case 1:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.GetObjectToThrow();
                        self.PlaySoundSurprise();
                        self.PlayAnim("Attack");
                        self.Sleep(0.5f);
                        return 2;
                    case 2:
                        {
                            var from = self.objectToThrow != null ? self.objectToThrow.Location : self.Location;
                            self.vNewPos = self.ComputeTrajectoryByTime(from, self.PlayerHarry.Location, self.ThrowTime, -256.0f);
                            self.ftemp = VSize(self.PlayerHarry.Location - self.Location);
                            if (self.ftemp > self.startExcited) self.vNewPos = self.RandomPosition(self.vNewPos, Math.Clamp(self.Accuracy.Far, 0f, 1f));
                            else if (self.ftemp > self.startAttack) self.vNewPos = self.RandomPosition(self.vNewPos, Math.Clamp(self.Accuracy.Close, 0f, 1f));
                            self.ObjectThrow(self.vNewPos, true, true);
                            if (self.ThrowDelay > 1.5f) { self.FinishAnim(); return 3; }
                            self.Sleep(self.ThrowDelay);
                            return 4;
                        }
                    case 4:
                        self.AnimRate = 0f;
                        goto case 3;
                    case 3:
                        self.GotoState("stateIdle");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        public partial class stateTaunt
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Bowtruckle)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.TurnTo(self.PlayerHarry.Location);
                        return 1;
                    case 1:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.PlaySoundTaunt();
                        self.PlayAnim("Taunt");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.GotoState("stateIdle");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        public partial class stateAttackHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Bowtruckle)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.TurnTo(self.PlayerHarry.Location);
                        return 1;
                    case 1:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.PlaySoundAttack();
                        self.PlayAnim("React");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        {
                            var away = self.Location - self.PlayerHarry.Location;
                            self.vNewPos = self.Location + away * 4f / VSize(away);
                            self.MoveTo(self.vNewPos);
                            return 3;
                        }
                    case 3:
                        self.GotoState("stateIdle");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }

        public partial class stateHitBySpell
        {
            public override string[] Labels => _begin;
            /// <summary>Begin: ouch, stop, spell-proof, hit particles, bark, the held twig gone, hidden; after the ouch sound
            /// it is destroyed (the lines after DestroyActor never run).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Bowtruckle)a;
                switch (pc)
                {
                    case 0:
                        self.SoundDuration = self.PlaySoundOuch();
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.Spawn(self.Particles.Hit, null, default, self.Location, new Rotator(0, 0, 0));
                        self.DropBark(self.Location, self.CollisionHeight);
                        self.aHolding?.Destroy();
                        self.bHidden = true;
                        self.Sleep(self.SoundDuration);
                        return 1;
                    case 1:
                        self.DestroyActor(self);
                        if (self.bDeleteMe) return Stop;
                        self.eVulnerableToSpell = ESpellType.SPELL_Diffindo;
                        self.GotoState("stateIdle");
                        return StateNode.Stop;
                }
                return StateNode.Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.BowTruckleTwig.</summary>
    public partial class BowTruckleTwig
    {
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (!CoopIsPartyHarry(Other)) return;   // Not the original (co-op, O2 round 3b): the party Harry touched (Coop.cs)
            ((Pawn)Other).TakeDamage(Damage, this, Location, Vector.Zero, Name.None);
            DestroyTwig();
        }

        public virtual void DestroyTwig()
        {
            var p = Spawn(Particles, null, default, Location, new Rotator(0, 0, 0));
            PlaySoundMiss(p);
            Destroy();
        }

        public virtual float PlaySoundMiss(Actor p)
        {
            int r = Rand(3);
            var snd = new ObjRef("HPSounds.Critters_sfx.BOW_miss_0" + (r + 1));
            float d = GetSoundDuration(snd);
            p?.PlaySound(snd);
            return d;
        }

        public partial class twigno
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BowTruckleTwig)a;
                self.MaxLiveTime -= DeltaTime;
                if (self.MaxLiveTime < 0f) self.DestroyTwig();
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => ((BowTruckleTwig)a).DestroyTwig();

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1.0f);
                return 1;
            }
        }
    }
}
