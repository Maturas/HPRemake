using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;
using static HP.Sim.StateNode;

// H2.5: de-gnoming — hgame.GNOME (wanders its garden, eats Horklumps, collects beans, steals them from Harry; Flipendo
// knocks it down, a dizzy gnome can be picked up and thrown), and Harry's carrying (hgame.harry Bump → PickupActor →
// statePickupItem, AltFire → throw; cHarryAnimChannel statePickupItem / stateThrow). Golden: h2_4 hub_gnome
// (H25CreatureTests).

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>hgame.harry.Bump: Pawn's, then a pick-up try.</summary>
        public override void Global_Bump(Actor Other)
        {
            base.Global_Bump(Other);
            PickupActor(Other);
        }

        /// <summary>hgame.harry.PickupActor: walking, empty-handed, the pawn pick-up-able and the arm free → statePickupItem.</summary>
        public virtual void PickupActor(Actor Other)
        {
            if (Physics == EPhysics.PHYS_Walking && IsInState("PlayerWalking") && CarryingActor == null && Other is HPawn hp
                && hp.bObjectCanBePickedUp && HarryAnimChannel != null && HarryAnimChannel.CanPickSomethingUp())
            {
                ActorToCarry = Other;
                GotoState("statePickupItem");
            }
        }

        /// <summary>hgame.harry.SetCarryingActor: held on a bone (WeaponRight by default: the wand hides), no collision.</summary>
        public virtual void SetCarryingActor(Actor A, Name nameBone)
        {
            if (nameBone.IsNone) nameBone = new Name("WeaponRight");
            CarryingActor = A;
            if (CarryingActor != null)
            {
                if (nameBone == "WeaponRight" && Weapon != null) Weapon.bHidden = true;
                HarryAnimType = EAnimType.AT_Combine;
                CarryingActor.SetCollision(false, false, false);
                CarryingActor.SetOwner(this);
                HChar.AttachToOwner(CarryingActor, nameBone);
                CarryingActor.bRotateToDesired = false;
            }
            else if (Weapon != null) Weapon.bHidden = false;
            bThrow = false;
        }

        public virtual void AttachCarryActor(Name nameBone = default)
        {
            if (ActorToCarry != null) SetCarryingActor(ActorToCarry, nameBone);
            else DropCarryingActor();
        }

        /// <summary>hgame.harry.DropCarryingActor: the held actor falls (125 up), colliding again; the arm back to idle unless
        /// a throw follows.</summary>
        public virtual void DropCarryingActor(bool bLatentDrop = false)
        {
            if (CarryingActor != null)
            {
                CarryingActor.SetPhysics(EPhysics.PHYS_Falling);
                CarryingActor.SetOwner(null);
                CarryingActor.Velocity = new Vector(0f, 0f, 125f);
                CarryingActor.Instigator = this;
                CarryingActor.bRotateToDesired = true;
                CarryingActor.SetCollision(true, true, true);
                CarryingActor = null;
            }
            if (IsInState("statePickupItem")) GotoState("PlayerWalking");
            if (!bLatentDrop)
            {
                HarryAnimChannel?.GotoState("stateIdle");
                HarryAnimType = EAnimType.AT_Replace;
            }
            if (Weapon != null) Weapon.bHidden = false;
        }

        /// <summary>hgame.harry.FindClosestTargetPoint: the nearest TargetPoint in front of Harry.</summary>
        public virtual Actor FindClosestTargetPoint()
        {
            Actor best = null;
            float bestD = 999999f;
            foreach (var tp in AllActors<Sim.Engine.Actor>())
            {
                if (!(tp is TargetPoint)) continue;
                if (!InFrontOfHarry(tp)) continue;
                float d = VSize(tp.Location - Location);
                if (d < bestD) { best = tp; bestD = d; }
            }
            return best;
        }

        public virtual Actor AccurateThrowing(Actor A) => A is HPawn hp && hp.bAccurateThrowing ? FindClosestTargetPoint() : null;

        /// <summary>hgame.harry.HarryAccurateThrowObject: a 0.5 s lob onto the target point.</summary>
        public virtual void HarryAccurateThrowObject(Actor A, Actor Target, bool bCollideActors, bool bCollideWorld)
        {
            A.SetPhysics(EPhysics.PHYS_Falling);
            A.SetCollision(bCollideActors, A.bBlockActors, A.bBlockPlayers);
            A.bCollideWorld = bCollideWorld;
            A.Velocity = ComputeTrajectoryByTime(A.Location, Target.Location, 0.5f);
            A.GotoState("stateBeingThrown");
            if (A is HPawn hp) Despawner.NoteThrowAt(hp, Target);   // L59 (FB1119), not the original: see Despawner.SuckIn
        }

        /// <summary>hgame.harry.ThrowCarryingActor: the throw notify — drop, then lob onto a target point in front, or throw
        /// along the camera (+0.5 up) at the pawn's fThrowVelocity (400 for other actors).</summary>
        public virtual void ThrowCarryingActor()
        {
            if (!bThrow || CarryingActor == null) return;
            bThrow = false;
            var A = CarryingActor;
            DropCarryingActor(true);
            var Target = AccurateThrowing(A);
            if (Target != null) { HarryAccurateThrowObject(A, Target, true, true); return; }
            var fwd = Cam != null ? Cam.vForward : Rotation.Vector();
            var V = Normal(fwd + new Vector(0f, 0f, 0.5f));
            float ThrowVelocity;
            if (A is HPawn hp)
            {
                ThrowVelocity = hp.fThrowVelocity;
                A.GotoState("stateBeingThrown");
            }
            else ThrowVelocity = 400f;
            A.Velocity = V * ThrowVelocity;
        }

        /// <summary>state statePickupItem: face the actor, the arm picks it up, the pick-up anim, 0.5 s, walking.</summary>
        public partial class statePickupItem
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void BeginState(Actor a)
            {
                a.Velocity = new Vector(0f, 0f, a.Velocity.Z);
                a.Acceleration = new Vector(0f, 0f, a.Acceleration.Z);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                switch (pc)
                {
                    case 0:
                        self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                        self.PlayAnim(self.CurrIdleAnimName, 1f, 0.4f, self.HarryAnimType);
                        if (self.ActorToCarry != null)
                        {
                            var t = self.ActorToCarry.Location;
                            self.TurnTo(new Vector(t.X, t.Y, self.Location.Z));
                            return 1;
                        }
                        goto case 1;
                    case 1:
                        self.HarryAnimType = EAnimType.AT_Combine;
                        self.HarryAnimChannel?.GotoState("statePickupItem");
                        self.PlayAnim(new Name("Pickup"), 1f, 0.15f, self.HarryAnimType);
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.Sleep(0.5f);
                        return 3;
                    case 3:
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    public partial class cHarryAnimChannel
    {
        public virtual bool CanPickSomethingUp() => ((cHarryAnimChannelState)StateNode).CanPickSomethingUp(this);

        /// <summary>state statePickupItem: the pick-up anim; the actor is attached 0.2 s in; then the hold loop.</summary>
        public partial class statePickupItem
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override bool CanPickSomethingUp(cHarryAnimChannel self) => false;
            public override void BeginState(Actor a) => a.PlayAnim(new Name("Pickup"), 1f, 0.15f);

            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        self.H?.AttachCarryActor();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.LoopAnim(new Name("throwhold"), 1f, 0.1f);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateThrow: the throw anim (1.5×); the release 0.225 s in; idle.</summary>
        public partial class stateThrow
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override bool CanPickSomethingUp(cHarryAnimChannel self) => false;

            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(new Name("throw"), 1.5f);
                        self.Sleep(0.3375f / 1.5f);
                        return 1;
                    case 1:
                        self.H?.ThrowCarryingActor();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.H != null) self.H.HarryAnimType = EAnimType.AT_Replace;
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.GNOME (debug messages and the potion branch, never used by the script, left out).</summary>
    public partial class GNOME
    {
        static readonly Name nmBone = new Name("GNOME R Hand");

        static Vector VRand(Actor a)
        {
            // Core.dll UObject::execVRand (!0x3dda0): three appFrand in a cube until inside the unit sphere, normalised.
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

        public override void PlayerCutCapture()
        {
            Velocity = Vector.Zero;
            Acceleration = Vector.Zero;
            LoopAnim(new Name("tauntass"), 1f, 2f);
            GotoState("stateJustStandThere");
        }

        public override void PlayerCutRelease() => GotoState("stateIdle");

        public virtual bool VeryCloseToPatrolPoint() => VSize2D(Location - pPLoc) < 10f;

        /// <summary>hgame.GNOME.MyLineOfSightTo: the first actor along the line is the target (itself skipped; the level or a
        /// blocking actor in between fails).</summary>
        public virtual bool MyLineOfSightTo(Actor End)
        {
            foreach (var hit in TraceActors(End.Location, Location))
            {
                if (hit.Actor == End) return true;
                if (hit.Actor == this) continue;
                if (hit.Actor is LevelInfo) return false;
                if (hit.Actor.bBlockActors) return false;
            }
            return false;
        }

        /// <summary>hgame.GNOME.FindClosestPP: the nearest patrol point in sight (else stay).</summary>
        public virtual bool FindClosestPP()
        {
            Engine.PatrolPoint closest = null;
            float best = 999999f;
            foreach (var cur in AllActors<Engine.PatrolPoint>())
            {
                if (!LineOfSightTo(cur)) continue;
                float d = VSize(cur.Location - Location);
                if (d < best) { closest = cur; best = d; }
            }
            if (closest != null) { pP = closest; pPLoc = closest.Location; return true; }
            pP = null;
            pPLoc = Location;
            return false;
        }

        public virtual Type FindClassType(EObject otype) => otype == EObject.OBJECT_BEAN ? typeof(Jellybean) : otype == EObject.OBJECT_MUSHROOM ? typeof(Horklumps) : null;
        public virtual Type FindPotionClassType() => typeof(WWellBlueBottle);

        /// <summary>hgame.GNOME.FindClosestObject: the nearest ownerless object of the kind within sight radius and in sight.</summary>
        public virtual Actor FindClosestObject(EObject otype)
        {
            var t = FindClassType(otype);
            Actor closest = null;
            float best = 999999f;
            foreach (var a in AllActors<Actor>())
            {
                if (!t.IsInstanceOfType(a)) continue;
                float d = VSize(a.Location - Location);
                if (d < SightRadius && d < best && MyLineOfSightTo(a) && a.Owner == null) { closest = a; best = d; }
            }
            return closest;
        }

        public virtual bool HasTooManyGoodies() => iBeans >= MaxGoodies;
        public virtual Actor FindClosestMushroom() => FindClosestObject(EObject.OBJECT_MUSHROOM);

        /// <summary>hgame.GNOME.FindClosestGoody: a mushroom when the hands are free, else a bean.</summary>
        public virtual Actor FindClosestGoody()
        {
            var M = FindClosestMushroom();
            if (M != null && aHolding == null) { aTargetGoody = M; return aTargetGoody; }
            var jb = FindClosestObject(EObject.OBJECT_BEAN);
            aTargetGoody = jb;
            return aTargetGoody;
        }

        /// <summary>hgame.GNOME.PlaySoundAndSetDuration: one sound at a time, not in cut scenes, Harry within sight radius.</summary>
        public virtual void PlaySoundAndSetDuration(ObjRef snd)
        {
            if (!bCurrentSoundOver) return;
            if ((PlayerHarry?.myHUD as baseHUD)?.bCutSceneMode ?? false) return;
            if (VSize(PlayerHarry.Location - Location) > SightRadius) return;
            PlaySound(snd);
            SoundDuration = GetSoundDuration(snd);
            bCurrentSoundOver = false;
        }

        void PlayCritter(string prefix, int n, int r) => PlaySoundAndSetDuration(new ObjRef("HPSounds.Critters_sfx." + prefix + (r + 1).ToString("00")));
        public virtual void PlaySoundGetOff() => PlayCritter("gnome_talk", 3, Rand(3));
        public virtual void PlaySoundOuch() => PlayCritter("gnome_ouch", 8, Rand(8));
        public virtual void PlaySoundTalk() => PlayCritter("gnome_talk", 16, Rand(16));
        public virtual void PlaySoundDie() => PlayCritter("gnome_die", 6, Rand(6));
        public virtual void PlaySoundGetsThrown() => PlayCritter("gnome_gets_thrown", 10, Rand(10));
        public virtual void PlaySoundEat() => PlayCritter("gnome_eat", 4, Rand(4));
        public virtual void PlaySoundCrash() => PlaySoundAndSetDuration(new ObjRef("HPSounds.Critters_sfx.GNO_crash" + (Rand(5) + 1)));

        /// <summary>hgame.GNOME.DropGoodies: objects popped up from a point (40 uu toward Harry when backward), random
        /// directions (backward: away from the gnome's motion).</summary>
        public virtual void DropGoodies(EObject otype, int nums, Vector Loc, float Height, bool backward)
        {
            var sloc = backward ? Loc + (PlayerHarry.Location - Loc) * 40f / VSize(PlayerHarry.Location - Loc) : Loc;
            sloc.Z += Height + 30;
            while (nums > 0)
            {
                var A = Spawn(FindClassType(otype), null, default, sloc, RotRand());
                if (A is HPawn hp) hp.bDespawnable = false;
                float angle = RandRange(0f, 6.2832f);
                float Length = RandRange(50f, 100f);
                var v = new Vector(Length * (float)Math.Cos(angle), Length * (float)Math.Sin(angle), 100f + FRand() * 100);
                if (backward)
                {
                    var v2 = new Vector(-Velocity.X, -Velocity.Y, 0f);
                    while (true)
                    {
                        angle = RandRange(0f, 6.2832f);
                        var v1 = new Vector((float)Math.Cos(angle), (float)Math.Sin(angle), 0f);
                        if (v2.X == 0f && v2.Y == 0f) break;
                        if (Vector.Dot(v1, v2) > 0f) break;
                    }
                    v.X = Length * (float)Math.Cos(angle);
                    v.Y = Length * (float)Math.Sin(angle);
                }
                if (A != null) A.Velocity = v;   // Accessed None in the original when the spawn fails
                nums--;
            }
        }

        public virtual void GnomeDropBeans()
        {
            if (iBeans == 0) return;
            DropGoodies(EObject.OBJECT_BEAN, iBeans, Location, CollisionHeight, false);
            iBeans = 0;
        }

        public virtual void HarryDropBeans(int beans)
        {
            if (beans == 0) return;
            DropGoodies(EObject.OBJECT_BEAN, beans, PlayerHarry.Location, PlayerHarry.CollisionHeight, false);
        }

        /// <summary>hgame.GNOME.GnomePickupObject: a mushroom is eaten (gone); else the gnome chats, counts a bean and holds it.</summary>
        public virtual void GnomePickupObject(Actor A)
        {
            if (A == null) return;
            if (A is Horklumps) { A.Destroy(); return; }
            PlaySoundTalk();
            if (A is Jellybean) iBeans++;
            if (aHolding != null) { aHolding.Destroy(); aHolding = null; }
            ObjectPickup(A, nmBone);
        }

        public virtual bool HarryHasSomeStuff() => PlayerHarry.CoopPartyStatus.GetBeanCount() > 0;   // Not the original (co-op, O2 round 3b): the party's beans (Coop.cs)

        /// <summary>hgame.GNOME.PreBeginPlay: random size and fatness, the nearest patrol point, home, Harry's starting goodies,
        /// Flipendo-pushable, spell lock.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            bJustCreated = true;
            bHome = true;
            DrawScale = RandRange(1.0f, 1.5f);
            Fatness = (byte)RandRange(112f, 160f);
            FindClosestPP();
            vHome = Location;
            if (HarryBeans != 0) PlayerHarry?.CoopPartyStatus?.AddBeans(HarryBeans);   // Not the original (co-op, O2 round 3b): the party's beans (Coop.cs)
            if (HarryPotions != 0) Unported.Call("hgame.harry.AddPotionsPoints");
            savedCollisionRadius = CollisionRadius;
            savedCollisionHeight = CollisionHeight;
            bFlipPushable = true;
            lockSpell = true;
            LoopAnim(new Name("runnormal"));
        }

        /// <summary>hgame.GNOME.Bump: Harry running into a gnome that goes for him gives up some beans.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other != PlayerHarry) return;
            if (GetStateName() != "stateGotoHarry") return;
            GetSomethingFromHarry(PlayerHarry.CoopPartyStatus.GetBeanCount(), 0);   // Not the original (co-op, O2 round 3b): the party's beans (Coop.cs)
            GotoState("stateGoSomeWhere");
        }

        /// <summary>hgame.GNOME.Touch: beans → pick up (unless down); a mushroom with free hands → eat (unless getting up).</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (Other is Jellybean || Other is WiggenWell)
            {
                if (GetStateName() != "stateGettingUp" && GetStateName() != "stateDied") GotoState("statePickupTargetObject");
            }
            if (aHolding == null && Other is Horklumps)
            {
                if (GetStateName() != "stateGettingUp") GotoState("stateEatMushroom");
            }
        }

        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation)
        {
            base.Global_HandleSpellFlipendo(spell, vHitLocation);
            GotoState("stateHitByFlip");
            return true;
        }

        /// <summary>hgame.GNOME.Tick: Flipendo timer, sound slot, despawnable while thrown/flipped, die when despawned, held
        /// by Harry → stateWasHoldingByHarry.</summary>
        public override void Global_Tick(float Delta)
        {
            base.Global_Tick(Delta);
            if (HitByFlipendoTime > 0f) HitByFlipendoTime -= Delta;
            SoundPlayTime += Delta;
            if (SoundPlayTime > SoundDuration) { bCurrentSoundOver = true; SoundPlayTime = 0f; }
            bDespawnable = GetStateName() == "stateBeingThrown" || HitByFlipendoTime > 0f;
            if (bDespawned)
            {
                bDespawnable = true;
                if (GetStateName() != "stateDied") GotoState("stateDied");
            }
            if (Owner == PlayerHarry && GetStateName() != "stateWasHoldingByHarry") GotoState("stateWasHoldingByHarry");
        }

        /// <summary>hgame.GNOME.Landed: stop, HChar's landing, collision back, getting up (unless dying).</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            Acceleration = Vector.Zero;
            Velocity = Vector.Zero;
            base.Global_Landed(HitNormal);
            SetCollisionSize(savedCollisionRadius, savedCollisionHeight);
            if (GetStateName() != "stateDied") GotoState("stateGettingUp");
        }

        /// <summary>hgame.GNOME.HitWall: outside the busy states, step 5 uu off the wall (stateHitWall).</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            foreach (var s in new[] { "stateWasHoldingByHarry", "stateBeingThrown", "stateHitByFlip", "stateGettingUp", "statePickupTargetObject",
                "stateThrowMushroomLump", "stateEatMushroom", "stateHitWall" })
                if (IsInState(s)) return;
            vNewLoc = Location + 5 * HitNormal / VSize(HitNormal);
            vNewLoc.Z = Location.Z;
            GotoState("stateHitWall");
        }

        public virtual void FindTargetLocation() => vTargetLocation = aTargetGoody != null ? aTargetGoody.Location : Vector.Zero;

        public virtual void ShrinkActor(Actor A, float coeff)
        {
            if (A == null) return;
            A.DrawScale *= coeff;
            A.SetCollisionSize(A.CollisionRadius * coeff, A.CollisionHeight * coeff);
        }

        /// <summary>hgame.GNOME.GetSomethingFromHarry: Harry knocked back, 1–5 of his beans dropped.</summary>
        public virtual void GetSomethingFromHarry(int beans, int potions)
        {
            PlaySoundTalk();
            PlayerHarry.HarryKnockBack();
            if (beans == 0 && potions == 0) return;
            int howManyBeans = beans > 0 ? Rand(5) + 1 : 0;
            if (howManyBeans > beans) howManyBeans = beans;
            int howManyPotions = potions > 0 ? Rand(2) + 1 : 0;
            if (howManyPotions > potions) howManyPotions = potions;
            if (howManyPotions == 0 && howManyBeans == 0) return;
            if (howManyPotions == 0)
            {
                HarryDropBeans(howManyBeans);
                PlayerHarry.CoopPartyStatus.AddBeans(-howManyBeans);   // Not the original (co-op, O2 round 3b): the party's beans (Coop.cs)
            }
        }

        public virtual void DestroyHolding()
        {
            if (aHolding == null) return;
            aHolding.SetOwner(null);
            aHolding.Destroy();
            aHolding = null;
        }

        public virtual void DestroyHoldingAndTakeAwayAllGoodies()
        {
            iBeans = 0;
            DestroyHolding();
        }

        /// <summary>hgame.GNOME.PlayIdleAnim: chat, then a random taunt (carrying ones when holding something).</summary>
        public override void PlayIdleAnim()
        {
            PlaySoundTalk();
            int o = Rand(7);
            if (aHolding != null)
            {
                PlayAnim(new Name(o <= 1 ? "idlecarryobject" : o <= 3 ? "carry_taunt2" : "carry_taunt1"));
                return;
            }
            o = Rand(7);
            PlayAnim(new Name(o == 0 ? "sidestep" : o == 1 ? "Look" : o <= 3 ? "tauntjump" : "tauntass"));
        }

        public virtual void LoopRunAnimNormal() { PlaySoundTalk(); LoopAnim(new Name(aHolding != null ? "runcarryobject" : "runnormal")); }
        public virtual void LoopRunAnimAttack() { PlaySoundTalk(); LoopAnim(new Name(aHolding != null ? "runcarryobject" : "runattack")); }
        public virtual void LoopRunAnimAttackBite() { PlaySoundTalk(); LoopAnim(new Name(aHolding != null ? "runcarryobject" : "runattackbite")); }

        static Vector Flat(GNOME g, Vector v) => new Vector(v.X, v.Y, g.Location.Z);

        public partial class stateJustStandThere
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(self.RandRange(1.0f, 2.0f));
                        return 1;
                    case 1:
                        string[] anims = { "Look", "sidestep", "introangry", "tauntass", "eat", "idlecarryobject", "carry_taunt1" };
                        self.PlayAnim(new Name(anims[self.Rand(7)]), 1f, 0.5f);
                        self.FinishAnim();
                        return 0;
                }
                return Stop;
            }
        }

        /// <summary>state stateIdle (auto): stop (not on the first run), an idle taunt; from home → the patrol point, else patrol.</summary>
        public new partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        if (!self.bJustCreated) { self.Acceleration = Vector.Zero; self.Velocity = Vector.Zero; }
                        else self.bJustCreated = false;
                        self.PlayIdleAnim();
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.bHome)
                        {
                            self.bHome = false;
                            self.DestroyHoldingAndTakeAwayAllGoodies();
                            self.GotoState("stateGotoPatrolPointForce");
                        }
                        else self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateWasHoldingByHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim(new Name("Pickup"), 1.5f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PlaySoundGetOff();
                        return 0;
                }
                return Stop;
            }
        }

        /// <summary>The run-to-a-point states: anim, MoveTo, stop, a taunt, then the next state.</summary>
        static int RunTo(GNOME self, int pc, Action anim, Func<Vector> dest, Func<string> next, bool stopAndTaunt = true)
        {
            switch (pc)
            {
                case 0:
                    anim();
                    self.MoveTo(dest());
                    return 1;
                case 1:
                    if (!stopAndTaunt) { self.GotoState(next()); return Stop; }
                    self.Acceleration = Vector.Zero;
                    self.Velocity = Vector.Zero;
                    self.PlayIdleAnim();
                    self.FinishAnim();
                    return 2;
                case 2:
                    self.GotoState(next());
                    return Stop;
            }
            return Stop;
        }

        public partial class stateGotoPatrolPointForce
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                return RunTo(self, pc, self.LoopRunAnimNormal, () => self.pPLoc, () => self.VeryCloseToPatrolPoint() ? "statePatrol" : "stateGoHome");
            }
        }

        public partial class stateGotoPatrolPointBack
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                return RunTo(self, pc, self.LoopRunAnimAttack, () => self.pPLoc, () => self.bHasHome && self.iBeans > 0 ? "stateGoHome" : "statePatrol");
            }
        }

        public partial class stateGoHome
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                return RunTo(self, pc, self.LoopRunAnimAttack, () => self.vHome, () => { self.bHome = true; return "stateIdle"; }, false);
            }
        }

        /// <summary>state stateBeingThrown: small collision, the thrown sound, knocked back, 1 s, getting up (or when it lands).</summary>
        public new partial class stateBeingThrown
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void Landed(Actor a, Vector HitNormal) => a.Global_Landed(HitNormal);
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.SetCollisionSize(10f, 13f);
                        self.PlaySoundGetsThrown();
                        self.SoundDuration = 0f;
                        self.Lives = 2;
                        self.PlayAnim(new Name("KnockBack"), 1.5f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.Sleep(1.0f);
                        return 2;
                    case 2:
                        self.SetCollisionSize(self.savedCollisionRadius, self.savedCollisionHeight);
                        self.GotoState("stateGettingUp");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>The wander states: a point 100 (20) uu off in a random direction (VRand), turn, run there, then on.</summary>
        static int Wander(GNOME self, int pc, float dist, Action anim, bool taunt, string next)
        {
            switch (pc)
            {
                case 0:
                    var v = VRand(self);
                    self.vNewLoc = self.Location + dist * v;
                    self.vNewLoc.Z = self.Location.Z;
                    anim();
                    self.TurnTo(self.vNewLoc);
                    return 1;
                case 1:
                    self.MoveTo(self.vNewLoc);
                    return 2;
                case 2:
                    self.DesiredRotation.Yaw = self.Rotation.Yaw;
                    if (!taunt) goto case 3;
                    self.PlayIdleAnim();
                    self.FinishAnim();
                    return 3;
                case 3:
                    self.GotoState(next);
                    return Stop;
            }
            return Stop;
        }

        public partial class stateRunAway
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                return Wander(self, pc, 100f, () => self.LoopAnim(new Name("runscared")), true, "statePatrol");
            }
        }

        public partial class stateGoSomeWhere
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                return Wander(self, pc, 100f, self.LoopRunAnimNormal, true, "statePatrol");
            }
        }

        /// <summary>state stateHitByFlip: a life lost, its beans and held object dropped, ouch, knocked back facing Harry, 2 s
        /// of Flipendo time (it lands → getting up).</summary>
        public partial class stateHitByFlip
        {
            public override void BeginState(Actor a)
            {
                var self = (GNOME)a;
                if (self.Lives > 0) self.Lives--;
                self.GnomeDropBeans();
                self.DestroyHolding();
                self.PlaySoundOuch();
                self.PlayAnim(new Name("KnockBack"));
                self.vTargetDir = Normal(self.PlayerHarry.Location - self.Location);
                self.DesiredRotation = self.vTargetDir.Rotation();
                self.HitByFlipendoTime = 2.0f;
            }
        }

        /// <summary>state stateGettingUp: dizzy on the ground (pick-up-able) 3 s + anim + 2 s + anim, then up and away (a
        /// despawned or lifeless gnome stays down).</summary>
        public partial class stateGettingUp
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.DestroyHoldingAndTakeAwayAllGoodies();
                        self.SetCollisionSize(self.savedCollisionRadius, self.savedCollisionHeight);
                        if (!self.bDespawned) { self.PlaySoundDie(); self.bObjectCanBePickedUp = true; }
                        else self.bObjectCanBePickedUp = false;
                        self.LoopAnim(new Name("downbreath"));
                        self.Sleep(3.0f);
                        return 1;
                    case 1:
                        self.PlayAnim(new Name("downdizzy"));
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.LoopAnim(new Name("downbreath"));
                        self.Sleep(2.0f);
                        return 3;
                    case 3:
                        self.PlayAnim(new Name("downdizzy"));
                        self.FinishAnim();
                        return 4;
                    case 4:
                        if (self.bDespawned || self.Lives == 0) goto case 0;
                        self.PlayAnim(new Name("GetUp"));
                        self.FinishAnim();
                        return 5;
                    case 5:
                        self.bObjectCanBePickedUp = false;
                        self.GotoState("stateRunAway");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state statePatrol: too many goodies → back to the patrol point (or wander); a goody in sight → fetch it;
        /// Harry with beans (or a coin flip) in sight and range → go for him; else the patrol point or wander.</summary>
        public partial class statePatrol
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                var h = self.PlayerHarry;
                // GotoState in state code ends the code (as the rest of the port): the first branch taken wins.
                int Go(string st) { self.GotoState(st); return Stop; }
                if (self.HasTooManyGoodies()) return Go(self.LineOfSightTo(self.pP) ? "stateGotoPatrolPointBack" : "stateGoSomeWhere");
                if (self.FindClosestGoody() != null)
                {
                    self.vTargetDir = Normal(self.aTargetGoody.Location - self.Location);
                    self.DesiredRotation = self.vTargetDir.Rotation();
                    return Go("stateGotoTargetObject");
                }
                if (self.HarryHasSomeStuff())
                {
                    if (!self.MyLineOfSightTo(h)) return Go("stateGoSomeWhere");
                    self.vTargetDir = h.Location - self.Location;
                    if (VSize(self.vTargetDir) >= self.SightRadius) return Go("stateGoSomeWhere");
                    self.vNewLoc = self.Location + 20 * self.vTargetDir / VSize(self.vTargetDir);
                    return Go("stateGotoHarry");
                }
                if (self.Rand(2) == 0)
                {
                    if (!self.MyLineOfSightTo(h)) return Go("stateGoSomeWhere");
                    self.vTargetDir = h.Location - self.Location;
                    if (VSize(self.vTargetDir) >= self.SightRadius) return Go("stateGoSomeWhere");
                    self.vNewLoc = h.Location;
                    return Go("stateGotoHarry");
                }
                return Go(self.LineOfSightTo(self.pP) ? "stateGotoPatrolPointBack" : "stateGoSomeWhere");
            }
        }

        public partial class stateGotoHarry
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.LoopRunAnimAttackBite();
                        self.TurnTo(self.vNewLoc);
                        return 1;
                    case 1:
                        self.MoveTo(self.vNewLoc);
                        return 2;
                    case 2:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateGotoTargetObject
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        var v = VRand(self);
                        self.vNewLoc = self.Location + 20 * v;
                        self.vNewLoc.Z = self.Location.Z;
                        self.LoopRunAnimAttack();
                        self.TurnTo(self.vNewLoc);
                        return 1;
                    case 1:
                        self.MoveTo(self.vNewLoc);
                        return 2;
                    case 2:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.FindTargetLocation();
                        self.LoopRunAnimAttack();
                        self.MoveTo(self.vTargetLocation);
                        return 3;
                    case 3:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateEatMushroom: the mushroom shrinks each tick while it is eaten, then gone; 1–2 beans pop out.</summary>
        public partial class stateEatMushroom
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void Tick(Actor a, float dtime)
            {
                var self = (GNOME)a;
                self.Global_Tick(dtime);
                self.ShrinkActor(self.aTargetGoody, self.hunger);   // Accessed None (no-op) when nothing is targeted
            }

            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        if (self.aTargetGoody == null) { self.GotoState("statePatrol"); return Stop; }
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        if (!(self.aTargetGoody is Horklumps)) { self.GotoState("statePatrol"); return Stop; }
                        self.PlaySoundEat();
                        self.PlayAnim(new Name("eatloop"));
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.aTargetGoody?.Destroy();
                        self.aTargetGoody = null;
                        self.DropGoodies(EObject.OBJECT_BEAN, self.Rand(2) + 1, self.Location, self.CollisionHeight, false);
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class statePickupTargetObject
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        var g = self.aTargetGoody;
                        if (g == null || g is Horklumps || g.Owner != null) { self.GotoState("statePatrol"); return Stop; }
                        self.TurnTo(g.Location);
                        return 1;
                    case 1:
                        self.GnomePickupObject(self.aTargetGoody);
                        self.PlayIdleAnim();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.vTargetDir = self.PlayerHarry.Location - self.Location;
                        if (VSize(self.vTargetDir) < 50)
                        {
                            self.vNewLoc = self.Location - 50 * self.vTargetDir / VSize(self.vTargetDir);
                            self.GotoState("stateGotoHarry");
                            return Stop;
                        }
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class stateHitWall
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.LoopRunAnimNormal();
                        self.TurnTo(self.vNewLoc);
                        return 1;
                    case 1:
                        self.MoveTo(self.vNewLoc);
                        return 2;
                    case 2:
                        self.DesiredRotation.Yaw = self.Rotation.Yaw;
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateDied: a crash, dust, 1–3 beans thrown back toward Harry, gone.</summary>
        public partial class stateDied
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GNOME)a;
                self.PlaySoundCrash();
                if (self.Rand(2) == 0) self.Spawn(typeof(HPParticle.DustCloud01_tiny), self, default, self.Location, self.Rotation);
                else self.Spawn(typeof(HPParticle.DustCloud02_small), self, default, self.Location, self.Rotation);
                self.DropGoodies(EObject.OBJECT_BEAN, self.Rand(3) + 1, self.Location, 0f, true);
                self.Destroy();
                return Stop;
            }
        }
    }
}
