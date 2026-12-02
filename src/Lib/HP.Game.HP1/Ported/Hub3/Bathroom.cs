using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using static HP.Game.HP1.UScript;

// M4.3: the girls' bathroom fight at the end of Lev3_Troll (StartTrollBossCutScene → trigger bathroomron and
// BTrollEncounterTrigger): the troll throws the bathroom at Harry and Ron while Ron levitates its club over it; Harry
// knocks the thrown objects out of the air with (fast) Flipendo; the club reaches its spot over the troll's head after
// TimeToHit seconds (pushed back each time Ron is hit), falls, and the troll is knocked out → VictoryCutscene.

namespace HP.Game.HP1.Hub3
{
    /// <summary>
    /// Hand port of Hub3.BathroomTroll (work/hp1/src/Hub3/BathroomTroll.uc): Initial (boss target, breathe), Combat
    /// (the throw cycle), Concussed (knock-out, Event at 70 % of 'knockout').
    /// Not the original (co-op boss, AD1): every player Harry enters the encounter, and "Harry" as a throw target is the
    /// player Harry nearest to the troll (the 80/20 Harry/Ron draw is unchanged; with one player it is playerHarry).
    /// </summary>
    public partial class BathroomTroll
    {
        /// <summary>Hub3.BathroomTroll.TakeDamage: nothing (the troll only falls to the club).</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>
        /// Not the original (co-op): the class has no Trigger in HP1 (Actor's empty one runs when BTrollEncounterTrigger
        /// triggers it); here it also starts the encounter on the other player Harrys.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            base.Global_Trigger(Other, EventInstigator);
            StartCoopEncounterForOtherHarrys();
        }

        /// <summary>The player Harry a throw aims at (see the class summary). Not the original (co-op).</summary>
        baseHarry ThrowTargetHarry()
        {
            baseHarry best = null;
            float bd = float.MaxValue;
            int n = 0;
            foreach (var h in CoopTargets.PlayerHarrys(this))
            {
                n++;
                float d = VSize(h.Location - Location);
                if (d < bd) { bd = d; best = h; }
            }
            return n <= 1 ? PlayerHarry : (best ?? PlayerHarry);
        }

        /// <summary>auto state Hub3.BathroomTroll.Initial.</summary>
        public partial class Initial
        {
            /// <summary>Hub3.BathroomTroll.Initial.BeginState: Ron (the first BathroomRon); Harry's boss target is this troll; breathe.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomTroll)a;
                self.CastingRon = null;
                foreach (var r in self.AllActors<BathroomRon>()) { self.CastingRon = r; break; }
                if (self.PlayerHarry != null) self.PlayerHarry.BossTarget = self;
                self.LoopAnim("breathe");
            }
        }

        /// <summary>state Hub3.BathroomTroll.Combat.</summary>
        public partial class Combat
        {
            /// <summary>Hub3.BathroomTroll.Combat.BeginState.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomTroll)a;
                self.TimeRemaining = 4f;
                self.bThrowing = false;
            }

            /// <summary>
            /// Hub3.BathroomTroll.Combat.AnimEnd: after a throw, a roar one time in 4 (Rand(4), only while the club is far:
            /// ThrowRate &lt; 1.5; one of 3 roars); otherwise the next throw: 'throw' at ThrowRate and the next object of
            /// pipe → toilet → sink → stone → wood spawned in the troll's hand (WeaponLoc), with its carry offset.
            /// </summary>
            public override void AnimEnd(Actor a)
            {
                var self = (BathroomTroll)a;
                if (!self.bLastAnimWasRoar && self.Rand(4) == 0 && self.ThrowRate < 1.5f)
                {
                    self.bLastAnimWasRoar = true;
                    self.PlayAnim("roar", 1.5f);
                    switch (self.Rand(3))
                    {
                        case 0: self.PlaySound("HPSounds.critters2_sfx.troll_roar1", SoundSlot.None); break;
                        case 1: self.PlaySound("HPSounds.critters2_sfx.troll_roar2", SoundSlot.None); break;
                        case 2: self.PlaySound("HPSounds.critters2_sfx.troll_roar3", SoundSlot.None); break;
                    }
                }
                else
                {
                    self.bLastAnimWasRoar = false;
                    self.PlayAnim("throw", self.ThrowRate);
                    self.bPlayedFirstThrowSound = false;
                    self.bPlayedPickedUpObjectSound = false;
                    self.bThrowing = true;
                    self.vThrowObjectOffset = Vector.Zero;
                    switch (self.iCurrentObject)
                    {
                        case 0:
                            self.ThrownObject = self.Spawn<TrollThrowPipe>(self, default, self.WeaponLoc);
                            self.vThrowObjectOffset = Vector.Zero;
                            break;
                        case 1:
                            self.ThrownObject = self.Spawn<TrollThrowToilet>(self, default, self.WeaponLoc);
                            self.vThrowObjectOffset = new Vector(0f, 0f, -10f);
                            break;
                        case 2:
                            self.ThrownObject = self.Spawn<TrollThrowSink>(self, default, self.WeaponLoc);
                            self.vThrowObjectOffset = new Vector(0f, 0f, -20f);
                            break;
                        case 3:
                            self.ThrownObject = self.Spawn<TrollThrowStone>(self, default, self.WeaponLoc);
                            self.vThrowObjectOffset = new Vector(0f, 0f, 10f);
                            break;
                        case 4:
                            self.ThrownObject = self.Spawn<TrollThrowWood>(self, default, self.WeaponLoc);
                            break;
                    }
                    self.iCurrentObject = (self.iCurrentObject + 1) % 5;
                    // The original also writes WeaponLoc into the HUD's debug values (not drawn): omitted.
                }
            }

            /// <summary>
            /// Hub3.BathroomTroll.Combat.Tick: during 'throw', the grab sound at 7.5 %, the whoosh at 52.5 %, and at 60 % the
            /// release (FRand &lt; 0.8 → at Harry, else at Ron; one of 3 attack sounds; the object flies); while throwing the
            /// object follows the hand (offset rotated by WeaponRot).
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (BathroomTroll)a;
                if (self.AnimSequence == "throw")
                {
                    if (!self.bPlayedPickedUpObjectSound && self.AnimFrame > 0.075f)
                    {
                        self.bPlayedPickedUpObjectSound = true;
                        self.PlaySound("HPSounds.critters2_sfx.troll_grabs_object1", SoundSlot.None, Volume: self.RandRange(0.5f, 0.6f), Radius: 100000f, Pitch: self.RandRange(0.7f, 1.2f));
                    }
                    if (!self.bPlayedFirstThrowSound && self.AnimFrame > 0.525f)
                    {
                        self.bPlayedFirstThrowSound = true;
                        self.PlaySound("HPSounds.Hub5_sfx.whoosh2", SoundSlot.None, Volume: self.RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: self.RandRange(0.9f, 1.1f));
                    }
                    if (self.AnimFrame > 0.6f && self.bThrowing)
                    {
                        if (self.FRand() < 0.8f) self.ThrownObject?.ThrowObject(self.ThrowTargetHarry());
                        else self.ThrownObject?.ThrowObject(self.CastingRon);
                        switch (self.Rand(3))
                        {
                            case 0: self.PlaySound("HPSounds.critters2_sfx.troll_attack1", SoundSlot.None); break;
                            case 1: self.PlaySound("HPSounds.critters2_sfx.troll_attack2", SoundSlot.None); break;
                            case 2: self.PlaySound("HPSounds.critters2_sfx.troll_attack3", SoundSlot.None); break;
                        }
                        self.ThrownObject?.GotoState("FlyingState");
                        self.bThrowing = false;
                    }
                }
                if (self.bThrowing && self.ThrownObject != null && !self.ThrownObject.bDeleteMe)
                {
                    Vector v = Rot(self.vThrowObjectOffset, self.WeaponRot);
                    self.ThrownObject.Move((self.WeaponLoc + v) - self.ThrownObject.Location);
                    self.ThrownObject.SetRotation(self.WeaponRot);
                }
                // WeaponLoc/WeaponRot: the original's skeletal mesh sets them when the troll is drawn (after the tick), so
                // the next tick and AnimEnd read this frame's hand pose (HP.Sim recomputes on request: Pawn.UpdateWeaponCoords).
                self.UpdateWeaponCoords();
            }
        }

        /// <summary>state Hub3.BathroomTroll.Concussed.</summary>
        public partial class Concussed
        {
            /// <summary>
            /// Hub3.BathroomTroll.Concussed.BeginState: turn 45° away, the club hit and defeat sounds, 'knockout', the held
            /// object destroyed.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomTroll)a;
                var lrot = self.Rotation;
                lrot.Yaw -= 0x1fff;
                self.DesiredRotation = lrot;
                self.PlaySound("HPSounds.hub3_sfx.troll_club_hit", SoundSlot.None, Radius: 100000f, Pitch: self.RandRange(0.7f, 1.2f));
                self.PlaySound("HPSounds.critters2_sfx.troll_defeated", SoundSlot.Talk, Radius: 100000f, Pitch: self.RandRange(0.7f, 1.2f));
                self.PlayAnim("knockout");
                self.ThrownObject?.Destroy();
                self.bKnockedOut = false;
            }

            /// <summary>Hub3.BathroomTroll.Concussed.Tick: at 70 % of 'knockout' the collapse sound and the Event (once).</summary>
            public override void Tick(Actor a, float fDeltaTime)
            {
                var self = (BathroomTroll)a;
                if (self.AnimSequence == "knockout" && self.AnimFrame > 0.70f && !self.bKnockedOut)
                {
                    self.PlaySound("HPSounds.hub5_sfx.Vold_bridge_collapse2");
                    if (!self.Event.IsNone)
                        foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self, self);
                    self.bKnockedOut = true;
                }
            }

            /// <summary>Hub3.BathroomTroll.Concussed.AnimEnd: 'knockout' done → loop 'Knockedout'.</summary>
            public override void AnimEnd(Actor a)
            {
                if (a.AnimSequence == "knockout") a.LoopAnim("Knockedout");
            }
        }
    }

    /// <summary>
    /// Hand port of Hub3.BathroomClub (work/hp1/src/Hub3/BathroomClub.uc): the troll's club Ron levitates. Levitating:
    /// 2 s, then the trail and the rise at LevitatingSpeed (not while Ron is hurt) to 50 below the target height
    /// (the troll's half height + own height + 125 above it); MovingState: toward the spot over TimeToHit seconds
    /// (bobbing, turning), pushed back at fMoveBackwardsSpeed for TimeBackwards when Ron is hit; it feeds the troll's
    /// ThrowRate (1 → 2 as it gets closer); FallingState: drops on the troll → Concussed.
    /// </summary>
    public partial class BathroomClub
    {
        /// <summary>Hub3.BathroomClub.PostBeginPlay: HProps', no trail yet, Ron, state Start.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LevFX = null;
            RON = null;
            foreach (var r in AllActors<BathroomRon>()) { RON = r; break; }
            GotoState("Start");
        }

        /// <summary>Hub3.BathroomClub.MoveBackwards: while moving, back off for TimeBackwards.</summary>
        public virtual void MoveBackwards()
        {
            if (IsInState("MovingState"))
            {
                bGoBackwards = true;
                TimeRemainingBackwards = TimeBackwards;
            }
        }

        /// <summary>The club's slow spin and pitch bob (both states): yaw + 0x1fff·dt (truncated), pitch = start + 0x1fff·sin(1.5·t).</summary>
        void Spin(float deltatime)
        {
            var lrot = Rotation;
            lrot.Yaw += UMath.Ftol(0x1fff * deltatime);
            lrot.Pitch = UMath.Ftol(OriginalPitch + 0x1fff * (float)System.Math.Sin(6f * BobTime / 4f));
            SetRotation(lrot);
        }

        /// <summary>state Hub3.BathroomClub.Levitating.</summary>
        public partial class Levitating
        {
            /// <summary>
            /// Hub3.BathroomClub.Levitating.BeginState: the levitation loop sound; the target spot over ClubTarget (None:
            /// (0,0,60), Accessed None); start here; Ron casts.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomClub)a;
                self.PlaySound("HPSounds.hub3_sfx.levitate_club_loop");
                self.BobTime = 0f;
                self.OriginalPitch = self.Rotation.Pitch;
                if (self.ClubTarget != null)
                    self._TargetLoc = self.ClubTarget.Location + new Vector(0f, 0f, self.ClubTarget.CollisionHeight / 2f + self.CollisionHeight + 125f);
                else
                    self._TargetLoc = new Vector(0f, 0f, 60f);
                self.StartingLoc = self.Location;
                self.RON?.GotoState("casting");
                self.LevWaitTime = 0f;
            }

            /// <summary>
            /// Hub3.BathroomClub.Levitating.Tick: nothing for 2 s; then (once) the PeevesTrail particles on the club; spin;
            /// at 50 below the target height → MovingState, else rise LevitatingSpeed·dt unless Ron is hurt.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (BathroomClub)a;
                self.LevWaitTime += deltatime;
                if (self.LevWaitTime < 2f) return;
                if (self.LevFX == null)
                {
                    self.LevFX = self.Spawn<HPParticle.PeevesTrail>(null, default, self.Location);
                    if (self.LevFX != null)
                    {
                        self.LevFX.SourceWidth.Base = 70f;
                        self.LevFX.SourceHeight.Base = 30f;
                        self.LevFX.SourceDepth.Base = 30f;
                        self.LevFX.SetPhysics(EPhysics.PHYS_Trailer);
                        self.LevFX.SetOwner(self);
                        // AttachToOwner(): KW native bone attachment; the trail follows through PHYS_Trailer.
                    }
                }
                self.BobTime += deltatime;
                self.Spin(deltatime);
                if (self.Location.Z >= self._TargetLoc.Z - 50f) self.GotoState("movingState");
                else if (self.RON == null || !self.RON.IsInState("stateHurt"))
                    self.Move(new Vector(0f, 0f, self.LevitatingSpeed * deltatime));
            }
        }

        /// <summary>state Hub3.BathroomClub.MovingState.</summary>
        public partial class MovingState
        {
            /// <summary>Hub3.BathroomClub.MovingState.BeginState: from here, the distance to the spot, clock 0, forward.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomClub)a;
                self.StartingLoc = self.Location;
                self.fDistance = VSize(self._TargetLoc - self.StartingLoc);
                self.RemainingTimeToHit = 0f;
                self.bGoBackwards = false;
            }

            /// <summary>
            /// Hub3.BathroomClub.MovingState.Tick: bob (sin(1.5 t)·fBobAmount) and spin; the clock runs forward to
            /// TimeToHit (then FallingState), or backward at fMoveBackwardsSpeed while pushed back; the club sits at
            /// StartingLoc + (spot − start)·clock/TimeToHit + bob; the troll's ThrowRate = 2 − remaining/initial 2D distance.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (BathroomClub)a;
                self.BobTime += deltatime;
                float height = (float)System.Math.Sin(6f * self.BobTime / 4f) * self.fBobAmount;
                self.Spin(deltatime);
                Vector TargetLoc = self._TargetLoc;
                if (self.bGoBackwards)
                {
                    self.TimeRemainingBackwards -= deltatime;
                    if (self.TimeRemainingBackwards > 0f)
                    {
                        self.RemainingTimeToHit -= self.fMoveBackwardsSpeed * deltatime / self.fDistance * self.TimeToHit;
                        if (self.RemainingTimeToHit < 0f) self.RemainingTimeToHit = 0f;
                    }
                    else self.bGoBackwards = false;
                }
                else if (self.RemainingTimeToHit < self.TimeToHit)
                {
                    self.RemainingTimeToHit += deltatime;
                    if (self.RemainingTimeToHit > self.TimeToHit) self.RemainingTimeToHit = self.TimeToHit;
                }
                else
                {
                    self.RemainingTimeToHit = self.TimeToHit;
                    self.GotoState("FallingState");
                }
                TargetLoc = self.StartingLoc + (TargetLoc - self.StartingLoc) * self.RemainingTimeToHit / self.TimeToHit;
                TargetLoc += new Vector(0f, 0f, height);
                self.Move(TargetLoc - self.Location);
                Vector tv1 = self.Location - self._TargetLoc;
                Vector tv2 = self.StartingLoc - self._TargetLoc;
                tv1.Z = 0f;
                tv2.Z = 0f;
                if (self.ClubTarget is BathroomTroll t) t.ThrowRate = 1f + (1f - VSize(tv1) / VSize(tv2));
            }
        }

        /// <summary>state Hub3.BathroomClub.FallingState.</summary>
        public partial class FallingState
        {
            /// <summary>Hub3.BathroomClub.FallingState.BeginState: loop sound off, trail shut down, colliding, falling; Ron releases.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomClub)a;
                self.StopSound();
                self.LevFX?.Shutdown();
                self.SetCollision(true, true, true);
                self.bCollideWorld = true;
                self.SetPhysics(EPhysics.PHYS_Falling);
                self.RON?.GotoState("endcast");
            }

            /// <summary>
            /// Hub3.BathroomClub.FallingState.HitWall: bounce (quarter speed, mirrored); on the troll, a sideways kick if
            /// it would bounce straight up (200–224 each way, random signs) and the troll is concussed.
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (BathroomClub)a;
                self.Velocity *= 0.25f;
                self.Velocity = MirrorVectorByNormal(self.Velocity, HitNormal);
                if (Wall == self.ClubTarget)
                {
                    if (self.Velocity.X == 0f && self.Velocity.Y == 0f)
                    {
                        var v = self.Velocity;
                        v.X = self.Rand(25) + 200;
                        if (self.Rand(2) == 1) v.X = -v.X;
                        v.Y = self.Rand(25) + 200;
                        if (self.Rand(2) == 1) v.Y = -v.Y;
                        self.Velocity = v;
                    }
                    if (self.ClubTarget.IsA("BathroomTroll")) self.ClubTarget.GotoState("Concussed");
                }
            }
        }
    }

    /// <summary>
    /// Hand port of Hub3.BathroomRon (work/hp1/src/Hub3/BathroomRon.uc): Ron in the bathroom. His trigger starts the
    /// fight; he levitates the club (casting), is knocked back by thrown objects (stateHurt → the club backs off) and lets
    /// go when the club falls (EndCast).
    /// </summary>
    public partial class BathroomRon
    {
        /// <summary>
        /// Hub3.BathroomRon.PostBeginPlay: the club, the first baseHarry, Hermione; the troll nearest the club becomes the
        /// club's target; baseChar's PostBeginPlay; a wand of his own without mana.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            CLUB = null;
            foreach (var c in AllActors<BathroomClub>()) { CLUB = c; break; }
            Player = null;
            foreach (var h in AllActors<baseHarry>()) { Player = h; break; }
            Hermy = null;
            foreach (var h in AllActors<HarryPotter.HERMIONE>()) { Hermy = h; break; }
            float fDistance = 99999999f;
            BathroomTroll closest = null;
            foreach (var t in AllActors<BathroomTroll>())
            {
                if (CLUB != null && VSize(CLUB.Location - t.Location) < fDistance)
                {
                    fDistance = VSize(CLUB.Location - t.Location);
                    closest = t;
                }
            }
            TRoll = closest;
            if (CLUB != null) CLUB.ClubTarget = TRoll;
            base.Global_PostBeginPlay();
            var weap = (baseWand)Spawn(typeof(baseWand));
            if (weap != null)
            {
                weap.BecomeItem();
                weap.SetOwner(this);          // Engine.Pawn.AddInventory
                if (Weapon == null)           // Engine.Weapon.WeaponSet (no weapon yet): it becomes his weapon
                {
                    Weapon = weap;
                    weap.RaiseUp(null);
                }
                weap.GiveAmmo(this);
                weap.bUseMana = false;
            }
        }

        /// <summary>
        /// Hub3.BathroomRon.Trigger: the fight starts — Harry's wand casts again, Hermione idles, the troll fights, the
        /// club rises, Harry's earlier encounter stops and his camera uses the battle offsets.
        /// Not the original (co-op): every player Harry's camera uses the battle offsets.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (Player?.Weapon is baseWand w) w.bUseNoSpell = false;
            Hermy?.GotoState("idle");
            TRoll?.GotoState("combat");
            CLUB?.GotoState("Levitating");
            Player?.StopBossEncounter();
            if (Player?.Cam != null) Player.Cam.bUseBattleCam = true;
            foreach (var h in CoopTargets.PlayerHarrys(this))
                if (h != Player && h.Cam != null) h.Cam.bUseBattleCam = true;
        }

        /// <summary>Hub3.BathroomRon.TakeDamage: hurt; the club backs off.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            GotoState("stateHurt");
            CLUB?.MoveBackwards();
        }

        /// <summary>Hub3.BathroomRon.Touch: only a log line in the original.</summary>
        public override void Global_Touch(Actor Other) { }

        /// <summary>Hub3.BathroomRon.PlayHurtSound: his EmotiveRon3 emote, random volume and pitch.</summary>
        public virtual void PlayHurtSound()
        {
            ObjRef snd = ObjRef.None;
            FindEmote("EmotiveRon3", ref snd);
            PlaySound(snd, SoundSlot.None, Volume: RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: RandRange(0.7f, 1.2f));
        }

        /// <summary>auto state Hub3.BathroomRon.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub3.BathroomRon.idle code: loop 'breathe'.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) a.LoopAnim("breathe");
                return Stop;
            }
        }

        /// <summary>state Hub3.BathroomRon.casting.</summary>
        public partial class casting
        {
            /// <summary>Hub3.BathroomRon.casting.AnimEnd: 'cast' done → loop 'levitate'.</summary>
            public override void AnimEnd(Actor a)
            {
                if (a.AnimSequence == "cast") a.LoopAnim("levitate");
            }

            /// <summary>Hub3.BathroomRon.casting.BeginState: his line ron_new_21 (talk slot) when it has a sound; 'cast'.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BathroomRon)a;
                ObjRef dlgSound = ObjRef.None;
                string text = "";
                self.Player?.theNarrator?.FindDialog("ron_new_21", ref dlgSound, ref text);
                if (!dlgSound.IsNone) self.PlaySound(dlgSound, SoundSlot.Talk);
                self.PlayAnim("cast");
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub3.BathroomRon.casting code: turn toward the club.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BathroomRon)a;
                switch (pc)
                {
                    case 0: self.TurnToward(self.CLUB); return 100;
                }
                return Stop;
            }
        }

        /// <summary>state Hub3.BathroomRon.stateHurt.</summary>
        public partial class stateHurt
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub3.BathroomRon.stateHurt code: 'land1', the hurt emote, to the anim's end, back to casting.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BathroomRon)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("land1", 1.0f, 0.15f);
                        self.PlayHurtSound();
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.GotoState("casting");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub3.BathroomRon.EndCast (ignores TakeDamage).</summary>
        public partial class EndCast
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub3.BathroomRon.EndCast code: 'release' to its end, loop 'breathe'.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.PlayAnim("release");
                        a.FinishAnim();
                        return 100;
                    case 100:
                        a.LoopAnim("breathe");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hub3.BathroomHermione (work/hp1/src/Hub3/BathroomHermione.uc): Hermione shivering in the corner.</summary>
    public partial class BathroomHermione
    {
        /// <summary>auto state Hub3.BathroomHermione.idle.</summary>
        public new partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub3.BathroomHermione.idle code: 9 times in 10 'shiver1' → 'trans2shiver2' → 'shiver2', else 'shiver2' alone,
            /// each to its end, forever.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                    case 1:
                        if (a.FRand() < 0.9f)
                        {
                            a.PlayAnim("shiver1");
                            a.FinishAnim();
                            return 100;
                        }
                        a.PlayAnim("shiver2");
                        a.FinishAnim();
                        return 1;
                    case 100:
                        a.PlayAnim("trans2shiver2");
                        a.FinishAnim();
                        return 101;
                    case 101:
                        a.PlayAnim("shiver2");
                        a.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.BaseToiletObject (work/hp1/src/HProps/BaseToiletObject.uc): what the bathroom troll throws
    /// (pipe, toilet, sink, stone block, wood). Held in the troll's hand, then thrown (falling physics toward 70 % of the
    /// way to the target, ±15 sideways, random spin); flying, it damages a character or Harry it hits (iDamage) and
    /// breaks on anything but the troll; a spell (Harry's Flipendo) breaks it in the air. Breaking spawns six fragments
    /// (TrollThrowFrag1–3) flying off the mirrored velocity, a ChessExplo puff and the class's crash sound.
    /// </summary>
    public partial class BaseToiletObject
    {
        /// <summary>
        /// HProps.BaseToiletObject.ThrowObject: thrown at TA — falling, horizontal velocity 70 % of the way (x and y each
        /// −15 + Rand(30)), random spin rates (Rand(0x8000) − 0x4000 for pitch, yaw, roll).
        /// </summary>
        public virtual void ThrowObject(Actor TA)
        {
            TargetActor = TA;
            bThrown = true;
            SetPhysics(EPhysics.PHYS_Falling);
            Vector TargetVector = (TargetActor != null ? TargetActor.Location : Vector.Zero) - Location;
            TargetVector *= 0.7f;
            TargetVector.X = TargetVector.X - 15 + Rand(30);
            TargetVector.Y = TargetVector.Y - 15 + Rand(30);
            Velocity = new Vector(TargetVector.X, TargetVector.Y, 0f);
            var rr = RotationRate;
            rr.Pitch = Rand(0x8000) - 0x4000;
            rr.Yaw = Rand(0x8000) - 0x4000;
            rr.Roll = Rand(0x8000) - 0x4000;
            RotationRate = rr;
        }

        /// <summary>HProps.BaseToiletObject.TakeSpellEffect: break against the flight direction.</summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            Explode(Normal(-Velocity));
            return false;
        }

        /// <summary>One fragment of the break: spawned here, falling, off the mirrored velocity plus a random kick.</summary>
        protected void Fragment(System.Type cls, Vector HitNormal)
        {
            var f = (HProps)Spawn(cls, null, default, Location);
            // Each kick's three RandRange draws happen even when the spawn failed (the original then reads None).
            Vector vel = MirrorVectorByNormal(Velocity, HitNormal);
            float kx = RandRange(-RandRangexy, RandRangexy);
            float ky = RandRange(-RandRangexy, RandRangexy);
            float kz = RandRange(-RandRangez, RandRangez);
            if (f == null) return;
            f.SetPhysics(EPhysics.PHYS_Falling);
            f.Velocity = vel + new Vector(kx, ky, kz);
        }

        /// <summary>
        /// HProps.BaseToiletObject.explode: ChessExplo, half speed, frags 1-2-3-1-2-3, the class's crash sound (pipe,
        /// sink, stone, toilet, wood; none for others), destroyed.
        /// </summary>
        public virtual void Explode(Vector HitNormal)
        {
            ExplosionFX = Spawn<HPParticle.ChessExplo>(null, default, Location);
            Velocity *= 0.5f;
            Fragment(typeof(TrollThrowFrag1), HitNormal);
            Fragment(typeof(TrollThrowFrag2), HitNormal);
            Fragment(typeof(TrollThrowFrag3), HitNormal);
            Fragment(typeof(TrollThrowFrag1), HitNormal);
            Fragment(typeof(TrollThrowFrag2), HitNormal);
            Fragment(typeof(TrollThrowFrag3), HitNormal);
            ObjRef snd = ObjRef.None;
            if (this is TrollThrowPipe) snd = "HPSounds.hub3_sfx.hit_pipe";
            else if (this is TrollThrowSink) snd = "HPSounds.hub3_sfx.hit_sink";
            else if (this is TrollThrowStone) snd = "HPSounds.hub3_sfx.hit_stone";
            else if (this is TrollThrowToilet) snd = "HPSounds.hub3_sfx.hit_toilet";
            else if (this is TrollThrowWood) snd = "HPSounds.hub3_sfx.hit_wood";
            PlaySound(snd, SoundSlot.None, Volume: RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: RandRange(0.7f, 1.2f));
            Destroy();
        }

        /// <summary>auto state HProps.BaseToiletObject.HoldingState.</summary>
        public partial class HoldingState
        {
            /// <summary>HProps.BaseToiletObject.HoldingState.BeginState: the first troll and the first baseHarry.</summary>
            public override void BeginState(Actor a)
            {
                var self = (BaseToiletObject)a;
                self.TRoll = null;
                foreach (var t in self.AllActors<BaseTroll>()) { self.TRoll = t; break; }
                self.Player = null;
                foreach (var h in self.AllActors<baseHarry>()) { self.Player = h; break; }
            }
        }

        /// <summary>state HProps.BaseToiletObject.FlyingState.</summary>
        public partial class FlyingState
        {
            /// <summary>HProps.BaseToiletObject.FlyingState.BeginState.</summary>
            public override void BeginState(Actor a) => ((BaseToiletObject)a).fTimeToBecomeValid = 0.5f;

            /// <summary>
            /// HProps.BaseToiletObject.FlyingState.Tick: once thrown, spin by RotationRate·dt while it moves; stopped (same
            /// location as last tick) → destroyed.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (BaseToiletObject)a;
                if (!self.bThrown) return;
                if (self.fTimeToBecomeValid < 0f) self.fTimeToBecomeValid = 9999f;
                else self.fTimeToBecomeValid -= deltatime;
                if (self.PreviousLocation != self.Location) self.SetRotation(AddRot(self.Rotation, MulRot(self.RotationRate, deltatime)));
                else self.Destroy();
                self.PreviousLocation = self.Location;
            }

            /// <summary>HProps.BaseToiletObject.FlyingState.Touch: anything but itself and a BlockPlayer counts as a wall hit from above.</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (BaseToiletObject)a;
                self.PlayerHarry?.ClientMessage("*touch:" + Other?.ObjectName.Text);
                if (Other != self && !Other.IsA("BlockPlayer")) self.HitWall(new Vector(0f, 0f, 1f), Other);
            }

            /// <summary>HProps.BaseToiletObject.FlyingState.Bump: only a message.</summary>
            public override void Bump(Actor a, Actor Other)
            {
                ((BaseToiletObject)a).PlayerHarry?.ClientMessage("*bump:" + Other?.ObjectName.Text);
            }

            /// <summary>
            /// HProps.BaseToiletObject.FlyingState.HitWall: a character or Harry takes iDamage (momentum velocity / 10);
            /// anything but the bathroom troll breaks it.
            /// </summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (BaseToiletObject)a;
                self.PlayerHarry?.ClientMessage("*HitWall:" + Wall?.ObjectName.Text);
                if (Wall is baseChar || Wall is baseHarry)
                    Wall.TakeDamage(self.iDamage, null, self.Location, self.Velocity / 10f, Name.None);
                if (!(Wall != null && Wall.IsA("bathroomtroll"))) self.Explode(HitNormal);
            }
        }

        /// <summary>Rotator + rotator (component-wise int addition).</summary>
        internal static Rotator AddRot(Rotator a, Rotator b) => new Rotator(a.Pitch + b.Pitch, a.Yaw + b.Yaw, a.Roll + b.Roll);

        /// <summary>Rotator * float (native 287: each component multiplied on the x87 and truncated).</summary>
        internal static Rotator MulRot(Rotator r, float s) =>
            new Rotator(UMath.Ftol((float)((double)r.Pitch * s)), UMath.Ftol((float)((double)r.Yaw * s)), UMath.Ftol((float)((double)r.Roll * s)));
    }

    /// <summary>Hand port of HProps.TrollThrowStone.explode: ChessExplo, half speed, six stone shards, no crash sound.</summary>
    public partial class TrollThrowStone
    {
        /// <summary>HProps.TrollThrowStone.explode.</summary>
        public override void Explode(Vector HitNormal)
        {
            ExplosionFX = Spawn<HPParticle.ChessExplo>(null, default, Location);
            Velocity *= 0.5f;
            for (int i = 0; i < 6; i++) Fragment(typeof(TrollThrowStoneShard), HitNormal);
            Destroy();
        }
    }

    /// <summary>Hand port of HProps.TrollThrowToilet.explode: ChessExplo, 3/4 speed, the two broken toilet halves, no crash sound.</summary>
    public partial class TrollThrowToilet
    {
        /// <summary>HProps.TrollThrowToilet.explode.</summary>
        public override void Explode(Vector HitNormal)
        {
            ExplosionFX = Spawn<HPParticle.ChessExplo>(null, default, Location);
            Velocity *= 0.75f;
            Fragment(typeof(TrollThrowToiletBroken1), HitNormal);
            Fragment(typeof(TrollThrowToiletBroken2), HitNormal);
            Destroy();
        }
    }

    /// <summary>Hand port of HProps.TrollThrowWood.explode: ChessExplo, half speed, six wood bits, no crash sound.</summary>
    public partial class TrollThrowWood
    {
        /// <summary>HProps.TrollThrowWood.explode.</summary>
        public override void Explode(Vector HitNormal)
        {
            ExplosionFX = Spawn<HPParticle.ChessExplo>(null, default, Location);
            Velocity *= 0.5f;
            for (int i = 0; i < 6; i++) Fragment(typeof(TrollThrowWoodBit), HitNormal);
            Destroy();
        }
    }

    /// <summary>
    /// Hand port of HProps.TrollThrowBaseFragment (work/hp1/src/HProps/TrollThrowBaseFragment.uc): a broken piece. It
    /// spins (random spin ±1000 per tick), bounces off walls (3/4 speed, mirrored) and, once at rest, puffs a little smoke,
    /// plays its class's falling-pieces sound and disappears.
    /// </summary>
    public partial class TrollThrowBaseFragment
    {
        /// <summary>auto state() HProps.TrollThrowBaseFragment.Flying.</summary>
        public partial class Flying
        {
            /// <summary>HProps.TrollThrowBaseFragment.Flying.BeginState: random spin (RandRange ±1000, truncated) per axis.</summary>
            public override void BeginState(Actor a)
            {
                var self = (TrollThrowBaseFragment)a;
                var fs = self.FragSpin;
                fs.Pitch = UMath.Ftol(self.RandRange(-1000f, 1000f));
                fs.Yaw = UMath.Ftol(self.RandRange(-1000f, 1000f));
                fs.Roll = UMath.Ftol(self.RandRange(-1000f, 1000f));
                self.FragSpin = fs;
            }

            /// <summary>
            /// HProps.TrollThrowBaseFragment.Flying.Tick: at rest → smoke (10 particles), the pieces sound by class
            /// (sink/toilet frags: FRand &lt; 0.5 sink else toilet; stone; toilet halves; wood; else pipe), destroyed;
            /// else spin.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (TrollThrowBaseFragment)a;
                if (self.PreviousLocation == self.Location)
                {
                    self.Smoke = self.Spawn<HPParticle.FireSeedSmoke>(null, default, self.Location);
                    if (self.Smoke != null) self.Smoke.ParticlesMax = 10;
                    ObjRef snd;
                    if (self is TrollThrowFrag1 || self is TrollThrowFrag2 || self is TrollThrowFrag3)
                        snd = self.FRand() < 0.5f ? "HPSounds.hub3_sfx.fall_sink_pieces" : "HPSounds.hub3_sfx.fall_toilet_pieces";
                    else if (self is TrollThrowStoneShard) snd = "HPSounds.hub3_sfx.fall_stone_pieces";
                    else if (self is TrollThrowToiletBroken1 || self is TrollThrowToiletBroken2) snd = "HPSounds.hub3_sfx.fall_toilet_pieces";
                    else if (self is TrollThrowWoodBit) snd = "HPSounds.hub3_sfx.fall_wood_pieces";
                    else snd = "HPSounds.hub3_sfx.fall_pipe_pieces";
                    self.PlaySound(snd, SoundSlot.None, Volume: self.RandRange(0.8f, 1.0f), Radius: 100000f, Pitch: self.RandRange(0.7f, 1.2f));
                    self.Destroy();
                }
                else self.SetRotation(BaseToiletObject.AddRot(self.Rotation, self.FragSpin));
                self.PreviousLocation = self.Location;
            }

            /// <summary>HProps.TrollThrowBaseFragment.Flying.HitWall: 3/4 speed, mirrored.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                a.Velocity *= 0.75f;
                a.Velocity = MirrorVectorByNormal(a.Velocity, HitNormal);
            }
        }
    }
}
