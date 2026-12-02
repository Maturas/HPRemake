using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Tut1
{
    /// <summary>
    /// Hand port of Tut1.Tut1Gnome (work/hp1/src/Tut1/Tut1Gnome.uc), the garden gnome (M4.2; placed from Lev_Tut1 on):
    /// waitforTrigger (turns toward Harry) → triggered → hide (runs to its safespot) → waitforAttack (side-steps, looks
    /// out; when it sees Harry it may jump-taunt and attacks) → attackHarry (chases Harry or his last seen spot, records
    /// its path; a bump hurts Harry iDamageCaused and spills up to 3 of his beans) → PickupBeans (eats nearby beans,
    /// taunts) → FindHide (runs its recorded path back) → hide … Flipendo knocks it down (knockback: a strength point;
    /// it gets up and runs back), at 0 strength it is stunned for good (no collision, its Event sent, dazed sounds).
    /// Not the original (co-op, M4.2 §0): the gnome deals with one Harry at a time (<see cref="DealingWith"/>): the
    /// first player Harry it sees (player 1 first), the Harry it bumps, the caster of a Flipendo that hits it; with one
    /// player always the original's playerHarry.
    /// </summary>
    public partial class Tut1Gnome
    {
        /// <summary>Not the original (co-op): the Harry this gnome deals with; None reads as player 1's Harry.</summary>
        public baseHarry CoopTarget;

        /// <summary>The Harry this gnome deals with (co-op target, else player 1's Harry = the original's playerHarry).</summary>
        public baseHarry DealingWith => CoopTarget != null && !CoopTarget.bDeleteMe ? CoopTarget : PlayerHarry;

        /// <summary>
        /// GnomeCanSee(playerHarry) for the Harry the gnome deals with; Not the original (co-op): when it cannot see that
        /// one, any other player Harry it can see becomes its target.
        /// </summary>
        bool CanSeeAHarry()
        {
            var cur = DealingWith;
            if (GnomeCanSee(cur)) return true;
            foreach (var h in CoopTargets.PlayerHarrys(this))
            {
                if (h == cur) continue;
                if (GnomeCanSee(h)) { CoopTarget = h; return true; }
            }
            return false;
        }

        /// <summary>Tut1.Tut1Gnome.GetHealth: strength / startstrength.</summary>
        public override float GetHealth() => strength / startstrength;

        /// <summary>
        /// Tut1.Tut1Gnome.GnomeCanSee: along TraceActors from the gnome to Target, the first blocking actor (or the
        /// level); visible unless that is found and stands elsewhere than Target.
        /// </summary>
        public virtual bool GnomeCanSee(Actor Target)
        {
            if (Target == null) return false; // Accessed None: Target.Location reads zero — the trace still runs in the original
            bool bCanSeeTarget = true;
            Actor PossibleVictim = null;
            foreach (var hit in TraceActors(Target.Location, Location))
            {
                var HitActor = hit.Actor;
                if (HitActor.bBlockActors || HitActor.IsA("levelinfo"))
                {
                    PossibleVictim = HitActor;
                    break;
                }
            }
            if (PossibleVictim != null && PossibleVictim.Location != Target.Location) bCanSeeTarget = false;
            return bCanSeeTarget;
        }

        /// <summary>Tut1.Tut1Gnome.TakeDamage: nothing.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>
        /// Tut1.Tut1Gnome.TakeSpellEffect: Flipendo (exact class) → EndState, knockback; else baseChar's. No return: false.
        /// Not the original (co-op): the casting Harry becomes the gnome's target.
        /// </summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            if (Spell != null && Spell.GetType() == typeof(spellFlip))
            {
                if (CoopTargets.IsPlayerHarry(this, Spell.Instigator)) CoopTarget = (baseHarry)Spell.Instigator;
                EndState();
                GotoState("knockback");
            }
            else base.Global_TakeSpellEffect(Spell);
            return false;
        }

        /// <summary>
        /// Tut1.Tut1Gnome.DropBeans: up to 3 (and at most Harry's numBeans) beans leave Harry (AddBeans(−n), the HUD's
        /// bean item shows): the 3rd from the gnome 75 up, the 1st/2nd from Harry 65 up turned ±8000 yaw, each with
        /// velocity (dir·30 + up)·(1 + Rand(10)/10) + 70 up, the colour by Rand(5).
        /// </summary>
        public virtual void DropBeans(Vector Direction, int iNumber)
        {
            var h = DealingWith;
            if (iNumber > 3) iNumber = 3;
            int beans = h?.PartyInventoryOwner.numBeans ?? 0;
            if (iNumber > beans) iNumber = beans;
            if (iNumber > 0)
            {
                h.AddBeans(-iNumber);
                var SpawnDirection = new Rotator(0, 8000, 0);
                var hud = h.myHUD as baseHud;
                if (hud?.BeanItem != null) hud.BeanItem.Show();
                while (iNumber > 0)
                {
                    Vector SpawnPoint = Normal(Direction) * 30f;
                    SpawnPoint.Z = 0f;
                    float fDist = (float)Rand(10) / 10.0f;
                    Vector Vel = Vector.Zero;
                    if (iNumber == 3)
                    {
                        SpawnPoint = SpawnPoint + new Vector(0f, 0f, 75f);
                        Vel = SpawnPoint * (fDist + 1f) + new Vector(0f, 0f, 70f);
                        SpawnPoint = SpawnPoint + Location;
                    }
                    else if (iNumber == 1)
                    {
                        SpawnPoint = Rot(SpawnPoint + new Vector(0f, 0f, 65f), SpawnDirection);
                        Vel = SpawnPoint * (fDist + 1f) + new Vector(0f, 0f, 70f);
                        SpawnPoint = SpawnPoint + h.Location;
                    }
                    else if (iNumber == 2)
                    {
                        SpawnPoint = Unrot(SpawnPoint + new Vector(0f, 0f, 65f), SpawnDirection);
                        Vel = SpawnPoint * (fDist + 1f) + new Vector(0f, 0f, 70f);
                        SpawnPoint = SpawnPoint + h.Location;
                    }
                    System.Type transformInto = null;
                    switch (Rand(5))
                    {
                        case 0: transformInto = typeof(BlueJellyBean); break;
                        case 1: transformInto = typeof(GreenJellyBean); break;
                        case 2: transformInto = typeof(SpottedJellyBean); break;
                        case 3: transformInto = typeof(GreenPurpleCheckerBean); break;
                        case 4: transformInto = typeof(RedBlackStripeBean); break;
                    }
                    var DroppedBean = Spawn(transformInto, null, default, SpawnPoint);
                    if (DroppedBean != null) DroppedBean.Velocity = Vel;
                    iNumber--;
                }
            }
        }

        static void PlayOneOf(Actor a, int n, byte slot, params string[] sounds)
        {
            int r = a.Rand(n);
            if (r < sounds.Length && sounds[r] != null) a.PlaySound(sounds[r], slot);
        }

        /// <summary>state Tut1.Tut1Gnome.PickupBeans.</summary>
        public partial class PickupBeans
        {
            /// <summary>Tut1.Tut1Gnome.PickupBeans.AnimEnd: after the taunt, run again.</summary>
            public override void AnimEnd(Actor a)
            {
                if (a.AnimSequence == "tauntass") a.LoopAnim("runnormal");
            }

            /// <summary>
            /// Tut1.Tut1Gnome.PickupBeans.Tick: the first second faces away from Harry; then (not while taunting) after 3 s
            /// it leaves (hide or findhide); it runs at GroundSpeed to the nearest bean within 150 uu (Jellybean.Touch lets
            /// it eat it); none left: one taunt (Rand(4) sound, 'tauntass'), then it leaves.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (Tut1Gnome)a;
                var h = self.DealingWith;
                self.TimeToTaunt -= deltatime;
                if (self.TimeToTaunt > 0f)
                {
                    self.DesiredRotation = ToRotator(self.Location - LocationOf(h));
                    return;
                }
                if (self.AnimSequence == "tauntass") return;
                self.TimeInPickupBeans -= deltatime;
                if (self.TimeInPickupBeans < 0f)
                {
                    self.GotoState(self.TimeIndex < 0 ? "hide" : "findhide");
                }
                Jellybean ClosestBean = null;
                float fClosestDist = 0f;
                foreach (var Bean in self.AllActors<Jellybean>())
                {
                    float fDist = VSize(Bean.Location - self.Location);
                    if (fDist < 150f)
                    {
                        if (ClosestBean == null || fDist < fClosestDist)
                        {
                            ClosestBean = Bean;
                            fClosestDist = fDist;
                        }
                    }
                }
                if (ClosestBean == null)
                {
                    if (self.bCanTaunt)
                    {
                        self.DesiredRotation = ToRotator(self.Location - LocationOf(h));
                        PlayOneOf(self, 4, SoundSlot.Talk, "HPSounds.gnome_sfx.taunt1", "HPSounds.gnome_sfx.taunt2", "HPSounds.gnome_sfx.taunt3", "HPSounds.gnome_sfx.taunt4");
                        self.PlayAnim("tauntass");
                        self.bCanTaunt = false;
                        return;
                    }
                    self.GotoState(self.TimeIndex < 0 ? "hide" : "findhide");
                }
                else
                {
                    self.bCanTaunt = true;
                    Vector offset = ClosestBean.Location - self.Location;
                    if (VSize(offset) > (deltatime * self.GroundSpeed)) offset = Normal(offset) * deltatime * self.GroundSpeed;
                    self.DesiredRotation = ToRotator(offset);
                    self.MoveSmooth(offset);
                }
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut1.Tut1Gnome.PickupBeans code: a laugh (Rand(4)); 1 s before eating, 3 s to eat; run; bumps on.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                if (pc != 0) return Stop;
                PlayOneOf(self, 4, SoundSlot.Talk, "HPSounds.gnome_sfx.laugh1", "HPSounds.gnome_sfx.laugh2", "HPSounds.gnome_sfx.laugh3", "HPSounds.gnome_sfx.laugh5");
                self.TimeToTaunt = 1f;
                self.TimeInPickupBeans = 3f;
                self.bCanTaunt = false;
                self.LoopAnim("runnormal");
                self.Enable("bump");
                return Stop;
            }
        }

        /// <summary>auto state Tut1.Tut1Gnome.waitforTrigger.</summary>
        public partial class waitforTrigger
        {
            /// <summary>Tut1.Tut1Gnome.waitforTrigger.Trigger: hide.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator)
            {
                var g = (Tut1Gnome)self;
                if (CoopTargets.IsPlayerHarry(g, EventInstigator)) g.CoopTarget = (baseHarry)EventInstigator; // Not the original (co-op)
                self.GotoState("hide");
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.waitforTrigger code: home here, full strength, the hide spot (actor named safespot) and the
            /// look spot (named lookSpot, else home); breathe; every 0.4 s turn toward Harry. Not the original (co-op):
            /// toward the nearest player Harry.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0:
                        self.sleepmin = 0.5f;
                        self.sleepmax = 1.0f;
                        self.home = self.Location;
                        self.strength = self.startstrength;
                        self.hactor = null;
                        foreach (var x in self.AllActors<Actor>())
                            if (x.ObjectName == self.safespot) { self.hactor = x; self.hidespot = x.Location; break; }
                        self.focusspot = self.home;
                        self.focusActor = null;
                        foreach (var x in self.AllActors<Actor>())
                            if (x.ObjectName == self.lookSpot) { self.focusActor = x; self.focusspot = x.Location; break; }
                        self.LoopAnim("breath");
                        goto case 1;
                    case 1:
                        self.Sleep(0.4f);
                        return 100;
                    case 100:
                        self.TurnToward(CoopTargets.Nearest(self));
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.waitforAttack.</summary>
        public partial class waitforAttack
        {
            /// <summary>Tut1.Tut1Gnome.waitforAttack.Tick: every second a new random side-step direction (4·VRand); move by it·dt.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (Tut1Gnome)a;
                self.dancetime = self.dancetime + deltatime;
                if (self.dancetime > 1f)
                {
                    self.randdir = 4f * self.VRand();
                    self.dancetime = 0f;
                }
                self.Move(self.randdir * deltatime);
            }

            /// <summary>Tut1.Tut1Gnome.waitforAttack.Trigger: attack.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("attackharry");

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.waitforAttack code: a target again; face home, side-step; after 0.5 s a timer, a random
            /// direction; loop: face the look spot; when it sees Harry: a spot sound, wait fAttackDelayTime, if still seen
            /// maybe (Rand(3) == 0) a jump taunt, a pant sound, attack; else every 0.8 s look again.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = true;
                        self.dancetime = 0f;
                        self.TurnTo(self.home);
                        return 100;
                    case 100:
                        self.LoopAnim("sidestep");
                        self.Sleep(0.5f);
                        return 101;
                    case 101:
                        self.SetTimer(0.1f + (self.FRand() * self.sleepmax), false);
                        self.LoopAnim("sidestep");
                        self.randdir = 40f * self.VRand();
                        goto case 1;
                    case 1: // loop:
                        self.TurnTo(self.focusspot);
                        return 102;
                    case 102:
                        if (self.CanSeeAHarry())
                        {
                            PlayOneOf(self, 4, SoundSlot.Misc, "HPSounds.gnome_sfx.spoth1", "HPSounds.gnome_sfx.spoth2", "HPSounds.gnome_sfx.spoth3", "HPSounds.gnome_sfx.spoth4");
                            self.Sleep(self.fAttackDelayTime);
                            return 103;
                        }
                        goto case 106;
                    case 103:
                        if (self.GnomeCanSee(self.DealingWith))
                        {
                            if (self.Rand(3) == 0)
                            {
                                PlayOneOf(self, 3, SoundSlot.Talk, "HPSounds.gnome_sfx.jump1", "HPSounds.gnome_sfx.jump2", "HPSounds.gnome_sfx.jump3");
                                self.PlayAnim("tauntjump");
                                self.FinishAnim();
                                return 104;
                            }
                            goto case 104;
                        }
                        goto case 106;
                    case 104:
                        PlayOneOf(self, 4, SoundSlot.Misc, "HPSounds.gnome_sfx.pant2", "HPSounds.gnome_sfx.pant4", "HPSounds.gnome_sfx.pant5", "HPSounds.gnome_sfx.pant6");
                        self.GotoState("attackharry");
                        return Stop;
                    case 106:
                        self.Sleep(0.8f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.FindHide.</summary>
        public partial class FindHide
        {
            /// <summary>Tut1.Tut1Gnome.FindHide.AnimEnd: after the taunt, run again.</summary>
            public override void AnimEnd(Actor a)
            {
                if (a.AnimSequence == "tauntass") a.LoopAnim("runnormal");
            }

            /// <summary>
            /// Tut1.Tut1Gnome.FindHide.Tick: (not while taunting) more than 1 s without reaching a path point → attack
            /// again (label TimeoutAttack); run back along the recorded PathTrace at GroundSpeed (hide when it is used up).
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (Tut1Gnome)a;
                if (self.AnimSequence == "tauntass") return;
                self.fTimeSinceLastPoint += deltatime;
                if (self.fTimeSinceLastPoint > 1f)
                {
                    self.GotoState("attackharry", "TimeoutAttack");
                }
                Vector offset = self.PathTrace[Clamp(self.TimeIndex)] - self.Location;
                if (VSize(offset) < (deltatime * self.GroundSpeed))
                {
                    self.fTimeSinceLastPoint = 0f;
                    self.TimeIndex--;
                    if (self.TimeIndex < 0) self.GotoState("hide");
                    else offset = self.PathTrace[Clamp(self.TimeIndex)] - self.Location;
                }
                if (VSize(offset) > (deltatime * self.GroundSpeed)) offset = Normal(offset) * deltatime * self.GroundSpeed;
                self.DesiredRotation = ToRotator(offset);
                self.MoveSmooth(offset);
            }

            /// <summary>Out-of-range static array reads in UnrealScript clamp to the array (with a log): PathTrace[160].</summary>
            static int Clamp(int i) => i < 0 ? 0 : (i > 159 ? 159 : i);

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut1.Tut1Gnome.FindHide code: run; bumps on; restart the point clock; step back one path point (hide when none).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                if (pc != 0) return Stop;
                self.LoopAnim("runnormal");
                self.Enable("bump");
                self.fTimeSinceLastPoint = 0f;
                self.TimeIndex--;
                if (self.TimeIndex < 0) self.GotoState("hide");
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.attackHarry.</summary>
        public partial class attackHarry
        {
            /// <summary>Tut1.Tut1Gnome.attackHarry.HitWall: nothing (body commented out).</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            /// <summary>
            /// Tut1.Tut1Gnome.attackHarry.Bump: Harry → a hit sound (Rand(6), 2 silent), iDamageCaused ('exploded', 9 up),
            /// three of his beans spilled, bumps off, PickupBeans. Not the original (co-op): any player Harry it bumps.
            /// </summary>
            public override void Bump(Actor a, Actor other)
            {
                var self = (Tut1Gnome)a;
                if (!CoopTargets.IsPlayerHarry(self, other)) return;
                self.CoopTarget = (baseHarry)other;
                PlayOneOf(self, 6, SoundSlot.Misc, "HPSounds.gnome_sfx.hit1", "HPSounds.gnome_sfx.hit2", null, "HPSounds.gnome_sfx.hit4", "HPSounds.gnome_sfx.hit5", "HPSounds.gnome_sfx.hit6");
                other.TakeDamage(self.iDamageCaused, self, self.Location, new Vector(0f, 0f, 1f) * 9f, "exploded");
                self.DropBeans(Normal(self.Location - other.Location), 3);
                self.Disable("bump");
                self.GotoState("PickupBeans");
            }

            /// <summary>
            /// Tut1.Tut1Gnome.attackHarry.Tick: stuck (moved less than 1 uu from OldPosition) → FindHide; every 1/8 s the
            /// location is recorded in PathTrace (160 max, then FindHide); seeing Harry: a spot sound (Rand(4)) and chase
            /// him, else his last seen spot, at GroundSpeed.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (Tut1Gnome)a;
                self.TimeFollowing = self.TimeFollowing + deltatime;
                if (VSize(self.OldPosition - self.Location) < 1f) self.GotoState("Findhide");
                if (self.TimeFollowing - ((float)self.TimeIndex / 8f) > 0.125f)
                {
                    if (self.TimeIndex < 160)
                    {
                        self.PathTrace[self.TimeIndex] = self.Location;
                        self.TimeIndex++;
                    }
                    else self.GotoState("Findhide");
                }
                Vector offset;
                var h = self.DealingWith;
                if (self.GnomeCanSee(h))
                {
                    PlayOneOf(self, 4, SoundSlot.Talk, "HPSounds.gnome_sfx.spoth1", "HPSounds.gnome_sfx.spoth2", "HPSounds.gnome_sfx.spoth3", "HPSounds.gnome_sfx.spoth4");
                    offset = LocationOf(h) - self.Location;
                    self.harryat = LocationOf(h);
                }
                else offset = self.harryat - self.Location;
                if (VSize(offset) > (deltatime * self.GroundSpeed)) offset = Normal(offset) * deltatime * self.GroundSpeed;
                self.MoveSmooth(offset);
            }

            static readonly string[] _labels = { "begin", "TimeoutAttack", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.attackHarry code: path from the start; (TimeoutAttack:) turn toward Harry, 'runattack' to its
            /// end with bumps on, loop 'runattackbite'; loop: turn toward Harry, 0.01 s, lost him at his last spot → FindHide.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0:
                        self.TimeIndex = 0;
                        goto case 1;
                    case 1: // TimeoutAttack:
                        self.TurnToward(self.DealingWith);
                        return 100;
                    case 100:
                        self.LoopAnim("runattack");
                        self.Enable("bump");
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.LoopAnim("runattackbite");
                        self.TimeFollowing = 0f;
                        goto case 2;
                    case 2: // loop:
                        self.TurnToward(self.DealingWith);
                        return 102;
                    case 102:
                        self.Sleep(0.01f);
                        return 103;
                    case 103:
                        if (!self.GnomeCanSee(self.DealingWith) && VSize(self.Location - self.harryat) < 1f)
                        {
                            self.GotoState("Findhide");
                            return Stop;
                        }
                        goto case 2;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.hide.</summary>
        public partial class hide
        {
            /// <summary>Tut1.Tut1Gnome.hide.HitWall: nothing.</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.hide code: path and clock reset; home = Harry's location; run to the hide spot; within
            /// 100 uu look around toward home for 1 s and wait for an attack (polled every 0.1 s).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0:
                        self.TimeIndex = 0;
                        self.TimeFollowing = 0f;
                        self.home = LocationOf(self.DealingWith);
                        self.LoopAnim("runnormal");
                        self.DealingWith?.ClientMessage("hide");
                        self.MoveTo(self.hidespot);
                        return 100;
                    case 100:
                        self.Sleep(0.1f);
                        return 1;
                    case 1: // loop:
                        if (System.Math.Abs(VSize(self.Location - self.hidespot)) < 100f)
                        {
                            self.LoopAnim("look");
                            self.TurnTo(self.home);
                            return 101;
                        }
                        goto case 103;
                    case 101:
                        self.Sleep(1f);
                        return 102;
                    case 102:
                        self.GotoState("waitforattack");
                        return Stop;
                    case 103:
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.rehome (no script enters it): run home, then hide.</summary>
        public partial class rehome
        {
            /// <summary>Tut1.Tut1Gnome.rehome.HitWall: nothing.</summary>
            public override void HitWall(Actor self, Vector HitNormal, Actor Wall) { }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("runnormal"); goto case 1;
                    case 1:
                        self.DealingWith?.ClientMessage("rehome");
                        self.MoveTo(self.home);
                        return 100;
                    case 100:
                        if (System.Math.Abs(VSize(self.Location - self.home)) < 100f) { self.GotoState("hide"); return Stop; }
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.runback.</summary>
        public partial class runback
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.runback code: run home in serpentine steps (a quarter of the way, its direction turned
            /// ±10000·serpentineScale by FRand, mirrored about the gnome — as written), the last 150 uu straight; within
            /// 100 uu wait for an attack.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("runnormal"); goto case 1;
                    case 1:
                        self.DealingWith?.ClientMessage("runback");
                        self.randdir = self.home - self.Location;
                        self.tempRot = ToRotator(self.randdir);
                        if (self.FRand() < 0.5f) self.tempRot.Yaw = (int)(self.tempRot.Yaw + (10000f * self.serpentineScale));
                        else self.tempRot.Yaw = (int)(self.tempRot.Yaw - (10000f * self.serpentineScale));
                        if (VSize(self.randdir) > 150f)
                        {
                            self.randdir = self.randdir / 4f;
                            self.randdir = Unrot(self.randdir, self.tempRot);
                            self.randdir = self.Location - self.randdir;
                            self.MoveTo(self.randdir);
                        }
                        else self.MoveTo(self.home);
                        return 100;
                    case 100:
                        if (System.Math.Abs(VSize(self.Location - self.home)) < 100f) { self.GotoState("waitforattack"); return Stop; }
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.knockback.</summary>
        public partial class KnockBack
        {
            /// <summary>Tut1.Tut1Gnome.knockback.TakeSpellEffect: ignored (no return: false).</summary>
            public override bool TakeSpellEffect(baseChar self, baseSpell Spell) => false;

            /// <summary>Tut1.Tut1Gnome.knockback.HitWall: EndState, (message) runback.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (Tut1Gnome)a;
                self.EndState();
                self.DealingWith?.ClientMessage("hitwall knockback");
                self.GotoState("runback");
            }

            /// <summary>Tut1.Tut1Gnome.knockback.Timer: EndState, runback.</summary>
            public override void Timer(Actor a)
            {
                a.EndState();
                a.GotoState("runback");
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.knockback code: timer off; no turning; stop (MoveTo here); a strength point; a fall sound
            /// (Rand(5)); 'knockback', loop 'downbreath'; at 0 strength Harry is no longer under attack and it is stunned;
            /// else after 1 s 'getup', run scared away from Harry, after 1 s runback.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("timer");
                        self.tempRot = self.RotationRate;
                        self.RotationRate.Yaw = 0;
                        self.MoveTo(self.Location);
                        return 100;
                    case 100:
                        self.strength = self.strength - 1f;
                        PlayOneOf(self, 5, SoundSlot.Talk, "HPSounds.gnome_sfx.fall1", "HPSounds.gnome_sfx.fall2", "HPSounds.gnome_sfx.fall3", "HPSounds.gnome_sfx.fall4", "HPSounds.gnome_sfx.fall5");
                        self.PlayAnim("knockback");
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.LoopAnim("downbreath");
                        if (self.strength <= 0f)
                        {
                            self.EndState();
                            if (self.DealingWith != null) self.DealingWith.underAttack = false;
                            self.GotoState("stunned");
                            return Stop;
                        }
                        self.Sleep(1f);
                        return 102;
                    case 102:
                        self.PlayAnim("getup");
                        self.FinishAnim();
                        return 103;
                    case 103:
                        self.LoopAnim("runscared");
                        self.RotationRate = self.tempRot;
                        self.MoveTo(self.Location - (500f * (LocationOf(self.DealingWith) - self.Location)));
                        return 104;
                    case 104:
                        self.Sleep(1f);
                        return 105;
                    case 105:
                        self.GotoState("runback");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.Tut1Gnome.stunned.</summary>
        public partial class stunned
        {
            /// <summary>Tut1.Tut1Gnome.stunned.TakeSpellEffect: ignored (no return: false).</summary>
            public override bool TakeSpellEffect(baseChar self, baseSpell Spell) => false;

            /// <summary>Tut1.Tut1Gnome.stunned.causetrigger: trigger every actor tagged Event (instigator: its Instigator).</summary>
            public override void causetrigger(Tut1Gnome self)
            {
                if (!self.Event.IsNone)
                    foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self, self.Instigator);
            }

            /// <summary>Tut1.Tut1Gnome.stunned.PlayDazedSound: dazed 1–3 (Rand(6), 3–5 silent).</summary>
            public override void PlayDazedSound(Tut1Gnome self)
                => PlayOneOf(self, 6, SoundSlot.Talk, "HPSounds.gnome_sfx.dazed1", "HPSounds.gnome_sfx.dazed2", "HPSounds.gnome_sfx.dazed3");

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.Tut1Gnome.stunned code: no target, no collision, not vulnerable; its Event; dazed sound, 'downdizzy';
            /// loop: within 200 uu of Harry dazed again; 'downbreath' 2 s. Not the original (co-op): the nearest Harry.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Tut1Gnome)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = false;
                        self.SetCollision(false, false, false);
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.causetrigger();
                        self.PlayDazedSound();
                        self.PlayAnim("downdizzy");
                        self.FinishAnim();
                        return 1;
                    case 1: // loop:
                        if (System.Math.Abs(VSize(self.Location - LocationOf(CoopTargets.Nearest(self)))) < 200f)
                        {
                            self.PlayDazedSound();
                            self.PlayAnim("downdizzy");
                            self.FinishAnim();
                            return 100;
                        }
                        goto case 100;
                    case 100:
                        self.LoopAnim("downbreath");
                        self.Sleep(2f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
