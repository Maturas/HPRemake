using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPParticle;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.Doxie1 (work/hp1/src/Hog2/Doxie1.uc), the flying doxie (M4.2): it hovers (idlehover) or
    /// "patrols" (bMoveAround, the default: idle in place unless it has a path); with bAttackOnSight it attacks when it
    /// sees Harry, else when triggered: PreMovePrep (optional delay facing Harry) → MoveToScowl (fly at Harry) →
    /// SwoopAttacking (fly through where Harry was; a bump hurts him nDoxieDamage) → Backoff (fly home) → MoveToScowl …
    /// Flipendo costs a strength point and knocks it back (KnockBack: spin, sounds); at 0 it flies into the camera and is
    /// destroyed (KillDoxie). A doxie_fx trail follows it.
    /// Not the original (co-op, M4.2 §0): the doxie deals with one Harry at a time (<see cref="DealingWith"/>): the
    /// first player Harry it sees (player 1 first; with one player the original's playerHarry), and a bump hurts the
    /// player Harry it bumps.
    /// </summary>
    public partial class Doxie1
    {
        /// <summary>
        /// Not the original (co-op): the Harry this doxie attacks (the original: playerHarry). Set when it sees one or is
        /// triggered; None reads as player 1's Harry.
        /// </summary>
        public baseHarry CoopTarget;

        /// <summary>The Harry this doxie deals with (co-op target, else player 1's Harry = the original's playerHarry).</summary>
        public baseHarry DealingWith => CoopTarget != null && !CoopTarget.bDeleteMe ? CoopTarget : PlayerHarry;

        /// <summary>
        /// Hog2.Doxie1.PostBeginPlay: Super; flying, colliding and blocking; the doxie_fx trail (Lifetime.Base =
        /// fParticleTrailLife); the wing loop sound (volume 3.2, no override, radius 2000, pitch 1); home and start here;
        /// strength = startstrength.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetPhysics(EPhysics.PHYS_Flying);
            SetCollision(true, true, true);
            ParticleFXActor = (ParticleFX)Spawn(typeof(Doxie_fx), null, default, Location);
            if (ParticleFXActor != null) ParticleFXActor.Lifetime.Base = fParticleTrailLife;
            PlaySound("HPSounds.critters2_sfx.doxy_wing_loop", SoundSlot.Misc, 3.2f, true, 2000f, 1.0f);
            home = Location;
            startposition = Location;
            strength = startstrength;
            OldAirSpeed = AirSpeed;
        }

        /// <summary>Hog2.Doxie1.GetHealth: strength / startstrength.</summary>
        public override float GetHealth() => strength / startstrength;

        /// <summary>Hog2.Doxie1.Tick: Super (baseChar), the trail follows.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            ParticleFXActor?.SetLocation(Location);
        }

        /// <summary>baseChar.Tick then the trail (the states' Super.Tick + ParticleFXActor.SetLocation).</summary>
        void SuperTickAndTrail(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            ParticleFXActor?.SetLocation(Location);
        }

        /// <summary>Hog2.Doxie1.Trigger: attack (PreMovePrep). Not the original (co-op): the trigger's instigator Harry, else player 1's.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (CoopTargets.IsPlayerHarry(this, EventInstigator)) CoopTarget = (baseHarry)EventInstigator;
            GotoState("PreMovePrep");
        }

        /// <summary>
        /// The bAttackOnSight check of idlehover/patrol: CanSee(playerharry) → PreMovePrep. Not the original (co-op): each
        /// player Harry in turn (player 1 first), the first seen becomes the target. CanSee flips bLOSflag per call, as
        /// the original's single call does with one player.
        /// </summary>
        void AttackOnSight()
        {
            if (!bAttackOnSight) return;
            foreach (var h in CoopTargets.PlayerHarrys(this))
            {
                if (CanSee(h))
                {
                    CoopTarget = h;
                    GotoState("PreMovePrep");
                    return;
                }
            }
        }

        /// <summary>
        /// The Flipendo reaction shared by patrol/PreMovePrep/MoveToScowl/SwoopAttacking.TakeSpellEffect: exactly
        /// spellFlip costs a strength point (message), EndState is called, KnockBack; anything else goes to the super
        /// version. No return statement: false.
        /// </summary>
        internal static bool FlipHit(Doxie1 self, baseSpell Spell, System.Func<bool> super)
        {
            if (Spell != null && Spell.GetType() == typeof(spellFlip))
            {
                self.strength = self.strength - 1f;
                self.DealingWith?.ClientMessage("Doxie Hit.  Strength: " + self.strength.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture));
                self.EndState();
                self.GotoState("KnockBack");
            }
            else super();
            return false;
        }

        /// <summary>auto state Hog2.Doxie1.startstate: patrol with bMoveAround, else idlehover.</summary>
        public partial class StartState
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                if (pc == 0) self.GotoState(self.bMoveAround ? "patrol" : "idlehover");
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.idlehover.</summary>
        public partial class idlehover
        {
            /// <summary>Hog2.Doxie1.idlehover.Tick: Super.Tick, the trail; with bAttackOnSight attack once Harry is seen.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Doxie1)a;
                self.SuperTickAndTrail(DeltaTime);
                self.AttackOnSight();
            }

            static readonly string[] _labels = { "begin", "loophere" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.LoopAnim("hover"); goto case 1;
                    case 1: a.Sleep(1.0f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.patrol (redeclares baseChar.patrol).</summary>
        public new partial class patrol
        {
            /// <summary>
            /// Hog2.Doxie1.patrol.Tick: Super.Tick (baseChar.patrol.Tick: the global Tick and a pending fray move), the
            /// trail, the attack-on-sight check.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Doxie1)a;
                self.Global_Tick(DeltaTime);
                if (self.bMoveRequest)
                {
                    self.bMoveRequest = false;
                    self.vLastLocation = self.Location;
                    self.MoveSmooth(self.vMoveRequest);
                }
                self.ParticleFXActor?.SetLocation(self.Location);
                self.AttackOnSight();
            }

            /// <summary>Hog2.Doxie1.patrol.TakeSpellEffect: Flipendo knocks it back, else Super.</summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell Spell)
                => FlipHit((Doxie1)a, Spell, () => base.TakeSpellEffect(a, Spell));

            /// <summary>
            /// Hog2.Doxie1.patrol.startup: Harry (the first player baseHarry), the first patrol point (bFollowPatrolPoints,
            /// only while navP is unset), else the station destination and first path node — as baseChar.patrol.startup
            /// (the doxie's copy keeps destP from the last NavigationPoint scanned when no station matches; ported as the
            /// base version, **uncertain** on that corner).
            /// </summary>
            public override void startup(baseChar self) => base.startup(self);

            /// <summary>Hog2.Doxie1.patrol.EndState: reset the fray clock.</summary>
            public override void EndState(Actor a) => ((baseChar)a).LastLevelTime = 0f;

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.Doxie1.patrol code: as baseChar.patrol's without the walking physics and the fray MoveTo branch
            /// (a doxie keeps flying).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.Enable("Tick");
                        self.startup();
                        if (!self.bFollowPatrolPoints && self.firstPath.IsNone) goto case 2;
                        self.patrolPlayWalkAnim();
                        goto case 1;
                    case 1: // moveLoop:
                        if (!self.bFollowPatrolPoints) self.Next = self.FindPath(self.navP, self.stationDestination);
                        if (self.bFollowPatrolPoints && self.bUseFraySplines && !self.bGoBackToLastNavPoint && ((PatrolPoint)self.navP).bHasSplineInfo)
                            goto case 11;
                        goto case 13;
                    case 11:
                        if (!self.MoveTo_FraySpline()) { self.Sleep(0.005f); return 11; }
                        goto case 20;
                    case 13:
                        if (self.bFollowPatrolPoints && self.bGoBackToLastNavPoint)
                        {
                            self.navP = self.LastNavP;
                            self.bGoBackToLastNavPoint = false;
                        }
                        self.MoveTo(LocationOf(self.navP));
                        return 15;
                    case 15:
                        self.Sleep(0.005f);
                        return 16;
                    case 16:
                        if (!(VSize(self.Location - LocationOf(self.navP)) < self.fNavPointColRadius)) goto case 13;
                        goto case 20;
                    case 20:
                        self.impartInformation();
                        {
                            string st = self.GetStateName().Text;
                            if (self.bFollowPatrolPoints) self._PawnAtPatrolPoint(self.navP as PatrolPoint);
                            else if (self.destP == self.navP) self.PawnAtStation();
                            if (self.GetStateName().Text != st) return Stop;
                        }
                        if (self.bFollowPatrolPoints)
                        {
                            self.tempNavP = self.navP;
                            var pp = self.navP as PatrolPoint;
                            if (pp == null || pp.NextPatrolPoint == null) self.navP = self.FindClosestPatrolPoint(self.LastNavP, self.navP);
                            else self.navP = pp.NextPatrolPoint;
                            self.LastNavP = self.tempNavP;
                            self._PostPawnAtPatrolPoint(self.LastNavP as PatrolPoint, self.navP as PatrolPoint);
                            if (!self.IsInState("patrol")) return Stop;
                        }
                        else self.navP = self.Next as NavigationPoint;
                        if (self.navP == null) goto case 2;
                        goto case 30;
                    case 2: // idleLoop:
                        self.LoopAnim(self.idleAnimName);
                        self.impartInformation();
                        self.Sleep(self.SpeechTime);
                        return 21;
                    case 21:
                        self.SpeechTime = 0f;
                        self.Sleep(0.5f);
                        return 22;
                    case 22:
                        if (self.bLoopPath)
                        {
                            self.navP = null;
                            if (self.bFollowPatrolPoints)
                            {
                                if (!self.firstPatrolPointTag.IsNone) { foreach (var n in self.AllActors<NavigationPoint>(self.firstPatrolPointTag)) { self.navP = n; break; } }
                                else foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPatrolPointObjectName) { self.navP = n; break; }
                            }
                            else foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                            goto case 30;
                        }
                        goto case 2;
                    case 30:
                        self.Next = null;
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.PreMovePrep.</summary>
        public partial class PreMovePrep
        {
            /// <summary>Hog2.Doxie1.PreMovePrep.TakeSpellEffect: Flipendo knocks it back, else Super.</summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell Spell)
                => FlipHit((Doxie1)a, Spell, () => base.TakeSpellEffect(a, Spell));

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.Doxie1.PreMovePrep code: with nAttackDelay turn toward Harry and hover that long; 'hover_to_fly'; MoveToScowl.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0:
                        if (self.nAttackDelay > 0f)
                        {
                            self.TurnToward(self.DealingWith);
                            return 100;
                        }
                        goto case 102;
                    case 100:
                        self.LoopAnim("hover");
                        self.Sleep(self.nAttackDelay);
                        return 102;
                    case 102:
                        self.PlayAnim("hover_to_fly");
                        self.FinishAnim();
                        return 103;
                    case 103:
                        self.GotoState("MoveToScowl");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.MoveToScowl.</summary>
        public partial class MoveToScowl
        {
            /// <summary>Hog2.Doxie1.MoveToScowl.TakeSpellEffect: Flipendo knocks it back, else Super.</summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell Spell)
                => FlipHit((Doxie1)a, Spell, () => base.TakeSpellEffect(a, Spell));

            /// <summary>
            /// Hog2.Doxie1.MoveToScowl.Tick: Super.Tick, the trail; within 128 uu of Harry → SwoopAttacking, otherwise
            /// GotoState('MoveToScowl') (re-entering the state restarts its code at Begin every tick, as written).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (Doxie1)a;
                self.SuperTickAndTrail(DeltaTime);
                if (VSize(self.Location - LocationOf(self.DealingWith)) < 128f) self.GotoState("SwoopAttacking");
                else self.GotoState("MoveToScowl");
            }

            /// <summary>
            /// Hog2.Doxie1.MoveToScowl.Bump: Harry takes nDoxieDamage ('exploded'), the doxie backs off. Not the original
            /// (co-op): any player Harry it bumps.
            /// </summary>
            public override void Bump(Actor a, Actor other)
            {
                var self = (Doxie1)a;
                if (CoopTargets.IsPlayerHarry(self, other))
                {
                    other.TakeDamage((int)self.nDoxieDamage, self, self.Location, self.Location * 0f, "exploded");
                    self.GotoState("Backoff");
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.Doxie1.MoveToScowl code: (message) Harry's wand may cast again (bUseNoSpell off); loop 'fly'; fly to Harry; SwoopAttacking.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0:
                    {
                        var h = self.DealingWith;
                        h?.ClientMessage("Entered State Move To Scowl");
                        if (h?.Weapon is baseWand wand) wand.bUseNoSpell = false;
                        self.LoopAnim("fly");
                        self.MoveTo(LocationOf(h));
                        return 100;
                    }
                    case 100:
                        self.GotoState("SwoopAttacking");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.SwoopAttacking.</summary>
        public partial class SwoopAttacking
        {
            /// <summary>
            /// Hog2.Doxie1.SwoopAttacking.Bump: bumps off; Harry takes nDoxieDamage ('exploded'); Backoff. Not the original
            /// (co-op): any player Harry it bumps.
            /// </summary>
            public override void Bump(Actor a, Actor other)
            {
                var self = (Doxie1)a;
                if (CoopTargets.IsPlayerHarry(self, other))
                {
                    self.Disable("bump");
                    other.TakeDamage((int)self.nDoxieDamage, self, self.Location, self.Location * 0f, "exploded");
                    self.GotoState("Backoff");
                }
            }

            /// <summary>Hog2.Doxie1.SwoopAttacking.TakeSpellEffect: Flipendo knocks it back, else Super.</summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell Spell)
                => FlipHit((Doxie1)a, Spell, () => base.TakeSpellEffect(a, Spell));

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.Doxie1.SwoopAttacking code: remember where Harry is; finish the anim, 'hover_to_fly', loop 'fly';
            /// bumps on; fly there; the attack sound; Backoff.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0:
                        self.harryat = LocationOf(self.DealingWith);
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.PlayAnim("hover_to_fly");
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.LoopAnim("fly");
                        self.Enable("bump");
                        self.MoveTo(self.harryat);
                        return 102;
                    case 102:
                        self.PlaySound("HPSounds.critters2_sfx.doxy_attack3", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f);
                        self.GotoState("Backoff");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.KnockBack.</summary>
        public partial class KnockBack
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.Doxie1.KnockBack code: velocity reversed and 160 up; 'hover_to_spin'; then loop 'spin'; the defeated
            /// sound at 0 strength, else an ouch (Rand(3): 1, 2, other); a stunned sound (Rand(3)); after 1 s and the anim
            /// a new home here, hover; KillDoxie at 0 strength, else Backoff.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0:
                        self.DealingWith?.ClientMessage("Doxie entered state Knockback");
                        self.tempvelocity = -1f * self.Velocity;
                        self.tempvelocity.Z += 160.0f;
                        self.PlayAnim("hover_to_spin");
                        self.Velocity = self.tempvelocity;
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.LoopAnim("spin");
                        if (self.strength <= 0f)
                        {
                            self.PlaySound("HPSounds.critters2_sfx.doxy_defeated", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f);
                        }
                        else
                        {
                            switch (self.Rand(3))
                            {
                                case 1: self.PlaySound("HPSounds.critters2_sfx.doxy_ouch1", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f); break;
                                case 2: self.PlaySound("HPSounds.critters2_sfx.doxy_ouch2", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f); break;
                                default: self.PlaySound("HPSounds.critters2_sfx.doxy_ouch3", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f); break;
                            }
                        }
                        switch (self.Rand(3))
                        {
                            case 1: self.PlaySound("HPSounds.critters2_sfx.doxy_stunned1", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f); break;
                            case 2: self.PlaySound("HPSounds.critters2_sfx.doxy_stunned2", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f); break;
                            default: self.PlaySound("HPSounds.critters2_sfx.doxy_stunned3", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f); break;
                        }
                        self.Sleep(1.0f);
                        return 101;
                    case 101:
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.home = self.Location;
                        self.LoopAnim("hover");
                        if (self.strength <= 0f)
                        {
                            self.EndState();
                            self.GotoState("KillDoxie");
                        }
                        else self.GotoState("Backoff");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.Backoff: (message) bumps off, hover, fly home, MoveToScowl.</summary>
        public partial class Backoff
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0:
                        self.DealingWith?.ClientMessage("Doxie entered state Backoff");
                        self.Disable("bump");
                        self.LoopAnim("hover");
                        self.MoveTo(self.home);
                        return 100;
                    case 100:
                        self.GotoState("MoveToScowl");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.Doxie1.KillDoxie.</summary>
        public partial class KillDoxie
        {
            /// <summary>
            /// Hog2.Doxie1.KillDoxie.Tick: fDestroyFlyTime −= dt; move by (the camera point (0.1, 0.1, 32) − location) /
            /// (fDestroyFlyTime / dt). Not the original (co-op): the camera of the Harry it dealt with.
            /// </summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (Doxie1)a;
                self.fDestroyFlyTime -= delta;
                var h = self.DealingWith;
                Vector target = h != null ? h.CameraToWorld(new Vector(0.1f, 0.1f, 32f)) : Vector.Zero;
                self.Move((target - self.Location) / (self.fDestroyFlyTime / delta));
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.Doxie1.KillDoxie code: (message) Harry's wand stops choosing spells (bUseNoSpell); the first BaseCam;
            /// loop 'fly', turn toward the camera; no touches, no target, no world collision; the run-away sound; fly for
            /// 0.25 s (polled every 0.1 s); destroy the trail and itself.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Doxie1)a;
                switch (pc)
                {
                    case 0:
                    {
                        var h = self.DealingWith;
                        h?.ClientMessage("Doxie entered state KillDoxie");
                        if (h?.Weapon is baseWand wand) wand.bUseNoSpell = true;
                        self.pcam = null;
                        foreach (var c in self.AllActors<BaseCam>()) { self.pcam = c; break; }
                        self.LoopAnim("fly");
                        self.TurnToward(self.pcam);
                        return 100;
                    }
                    case 100:
                        self.Disable("touch");
                        self.bProjTarget = false;
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.bCollideWorld = false;
                        self.PlaySound("HPSounds.critters2_sfx.doxy_run_away", SoundSlot.Talk, 3.2f, true, 2000f, 1.0f);
                        self.fDestroyFlyTime = 0.25f;
                        goto case 101;
                    case 101:
                        if (self.fDestroyFlyTime > 0f) { self.Sleep(0.1f); return 101; }
                        self.ParticleFXActor?.Destroy();
                        self.Destroy();
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
