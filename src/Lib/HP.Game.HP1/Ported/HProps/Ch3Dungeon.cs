using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Engine;
using static HP.Game.HP1.UScript;

// M4.3 Chapter 3 dungeons (Lev3_Dungeon, Lev3_DungeonB) and the small classes of Lev3_Intro / Lev3_PreDungeon:
// potion ingredients, the potions master cauldron, house points, the Bloody Baron, wind, teleporter destination,
// grid-mover reset, destroy trigger, the idle H202 characters.

namespace HP.Game.HP1.HProps
{
    /// <summary>
    /// Hand port of HProps.Dittany (work/hp1/src/HProps/Dittany.uc): a potion ingredient; Harry's touch takes it
    /// (bHasDittany, travel). Not the original (co-op): any player Harry may take it; the flag lands on player 1's Harry
    /// (the original's playerHarry, which is the only one the later levels read).
    /// </summary>
    public partial class Dittany
    {
        /// <summary>HProps.Dittany.Touch: Harry → killdittany.</summary>
        public override void Global_Touch(Actor other)
        {
            if (CoopTargets.IsPlayerHarry(this, other)) GotoState("killdittany");
        }

        /// <summary>state HProps.Dittany.killdittany.</summary>
        public partial class killdittany
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.Dittany.killdittany code: squish sound, bHasDittany, destroyed.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Dittany)a;
                if (pc != 0) return Stop;
                self.PlaySound("HPSounds.hub3_sfx.troll_booger_squish");
                if (self.PlayerHarry != null) self.PlayerHarry.bHasDittany = true;
                self.Destroy();
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HProps.Molly (work/hp1/src/HProps/Molly.uc): ingredient → bHasMoly (co-op as Dittany).</summary>
    public partial class Molly
    {
        /// <summary>HProps.Molly.Touch: Harry → killmolly.</summary>
        public override void Global_Touch(Actor other)
        {
            if (CoopTargets.IsPlayerHarry(this, other)) GotoState("killmolly");
        }

        /// <summary>state HProps.Molly.killmolly.</summary>
        public partial class killmolly
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.Molly.killmolly code: squish sound, bHasMoly, destroyed.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Molly)a;
                if (pc != 0) return Stop;
                self.PlaySound("HPSounds.hub3_sfx.troll_booger_squish");
                if (self.PlayerHarry != null) self.PlayerHarry.bHasMoly = true;
                self.Destroy();
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HProps.WiggentreeBark (work/hp1/src/HProps/WiggentreeBark.uc): ingredient → bHasBark (co-op as Dittany).</summary>
    public partial class WiggentreeBark
    {
        /// <summary>HProps.WiggentreeBark.Touch: Harry → killwiggentreebark.</summary>
        public override void Global_Touch(Actor other)
        {
            if (CoopTargets.IsPlayerHarry(this, other)) GotoState("killwiggentreebark");
        }

        /// <summary>state HProps.WiggentreeBark.killwiggentreebark.</summary>
        public partial class killwiggentreebark
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.WiggentreeBark.killwiggentreebark code: squish sound, bHasBark, destroyed.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (WiggentreeBark)a;
                if (pc != 0) return Stop;
                self.PlaySound("HPSounds.hub3_sfx.troll_booger_squish");
                if (self.PlayerHarry != null) self.PlayerHarry.bHasBark = true;
                self.Destroy();
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HProps.FlobberwormMucus (work/hp1/src/HProps/FlobberwormMucus.uc): ingredient → bHasMucus (co-op as Dittany).</summary>
    public partial class FlobberwormMucus
    {
        /// <summary>HProps.FlobberwormMucus.Touch: Harry → killflobberwormmucus.</summary>
        public override void Global_Touch(Actor other)
        {
            if (CoopTargets.IsPlayerHarry(this, other)) GotoState("killflobberwormmucus");
        }

        /// <summary>state HProps.FlobberwormMucus.killflobberwormmucus.</summary>
        public partial class killflobberwormmucus
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HProps.FlobberwormMucus.killflobberwormmucus code: bHasMucus, squish sound, destroyed.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (FlobberwormMucus)a;
                if (pc != 0) return Stop;
                if (self.PlayerHarry != null) self.PlayerHarry.bHasMucus = true;
                self.PlaySound("HPSounds.hub3_sfx.troll_booger_squish");
                self.Destroy();
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HProps.PotionsMasterCauldron (work/hp1/src/HProps/PotionsMasterCauldron.uc): Snape's cauldron in
    /// both dungeons. It bubbles through colour states blue → green → orange → purple → win, advanced by a bump while
    /// Harry holds the matching bottle as his quick-inventory item (wrong bottle → failed → blue). In the shipped maps
    /// nothing gives Harry a quick-inventory item (HPBase.giveTrigger is not placed), so a bump does nothing and the
    /// cauldron stays blue; the path is kept for tests. Harry's 'potionPour' state does not exist in HP1: GotoState to
    /// an unknown state leaves Harry in no state (sim-core §4), as in the original.
    /// </summary>
    public partial class PotionsMasterCauldron
    {
        /// <summary>HProps.PotionsMasterCauldron.PostBeginPlay: the parent's (its timer is commented out in the original).</summary>
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();

        /// <summary>
        /// HProps.PotionsMasterCauldron.Bump: with a quick-inventory item Harry pours; in win nothing more; the right
        /// bottle for the colour advances the state, anything else fails; the item is used up.
        /// </summary>
        public override void Global_Bump(Actor other)
        {
            var h = PlayerHarry;
            if (h == null || h.quickInventory == null) return;
            h.GotoState("potionPour");
            Name curState = GetStateName();
            if (curState == "winState") return;
            var item = h.quickInventory;
            if (curState == "blueState" && item.IsA("PotionBottleBlue")) GotoState("greenState");
            else if (curState == "greenState" && item.IsA("PotionBottleGreen")) GotoState("orangeState");
            else if (curState == "orangeState" && item.IsA("PotionBottleOrange")) GotoState("purpleState");
            else if (curState == "purpleState" && item.IsA("PotionBottlePurple")) GotoState("winState");
            else GotoState("failed");
            h.quickInventory.Destroy();
            h.quickInventory = null;
        }

        /// <summary>The "poof" particle over the cauldron (spawned at the attached offset, the class's default rotation).</summary>
        void Poof(System.Type cls)
        {
            secondParticle = (Engine.ParticleFX)Spawn(cls, null, default, Location + attachedParticleOffset);
            if (secondParticle != null) secondParticle.SetRotation(MagicNatives.ClassDefault(cls).Rotation);
        }

        /// <summary>The shared code of green/orange/purple: fizz out 4.5 s, 2 s, poof (Potion_correct), 2.5 s, new colour, idle.</summary>
        static int ColourCode(PotionsMasterCauldron self, int pc, System.Type colour)
        {
            const int Stop = StateNode.Stop;
            switch (pc)
            {
                case 0:
                    self.killAttachedParticleFX(4.5f);
                    self.Sleep(2.0f);
                    return 100;
                case 100:
                    self.Poof(typeof(HPParticle.Potion_correct));
                    self.Sleep(2.5f);
                    return 101;
                case 101:
                    self.changeAttachedParticleFX(colour);
                    goto case 1;
                case 1:
                    self.Sleep(1.0f);
                    return 1;
            }
            return Stop;
        }

        static readonly string[] _colourLabels = { "begin", "loop" };

        /// <summary>auto state HProps.PotionsMasterCauldron.blueState.</summary>
        public partial class blueState
        {
            public override string[] Labels => _colourLabels;

            /// <summary>HProps.PotionsMasterCauldron.blueState code: fizz out 3 s, 3 s, blue particles, idle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (PotionsMasterCauldron)a;
                switch (pc)
                {
                    case 0:
                        self.killAttachedParticleFX(3.0f);
                        self.Sleep(3.0f);
                        return 100;
                    case 100:
                        self.changeAttachedParticleFX(typeof(HPParticle.Cauldron_Blue));
                        goto case 1;
                    case 1:
                        self.Sleep(1.0f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HProps.PotionsMasterCauldron.greenState.</summary>
        public partial class greenState
        {
            public override string[] Labels => _colourLabels;
            /// <summary>HProps.PotionsMasterCauldron.greenState code (green particles).</summary>
            public override int Code(Actor a, int pc) => ColourCode((PotionsMasterCauldron)a, pc, typeof(HPParticle.Cauldron_Green));
        }

        /// <summary>state HProps.PotionsMasterCauldron.orangeState.</summary>
        public partial class orangeState
        {
            public override string[] Labels => _colourLabels;
            /// <summary>HProps.PotionsMasterCauldron.orangeState code (orange particles).</summary>
            public override int Code(Actor a, int pc) => ColourCode((PotionsMasterCauldron)a, pc, typeof(HPParticle.Cauldron_Orange));
        }

        /// <summary>state HProps.PotionsMasterCauldron.purpleState.</summary>
        public partial class purpleState
        {
            public override string[] Labels => _colourLabels;
            /// <summary>HProps.PotionsMasterCauldron.purpleState code (violet particles).</summary>
            public override int Code(Actor a, int pc) => ColourCode((PotionsMasterCauldron)a, pc, typeof(HPParticle.Cauldron_Violet));
        }

        /// <summary>state HProps.PotionsMasterCauldron.winState.</summary>
        public partial class winState
        {
            public override string[] Labels => _colourLabels;

            /// <summary>HProps.PotionsMasterCauldron.winState code: fizz out 6 s, 2 s, victory poof, 2.5 s, Snape's line, idle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (PotionsMasterCauldron)a;
                switch (pc)
                {
                    case 0:
                        self.killAttachedParticleFX(6.0f);
                        self.Sleep(2.0f);
                        return 100;
                    case 100:
                        self.Poof(typeof(HPParticle.Cauldron_Victory));
                        self.Sleep(2.5f);
                        return 101;
                    case 101:
                        self.PlayerHarry?.ReceiveIconMessage(ObjRef.None, "Snape: You did it! You may go now.", 3.0f);
                        goto case 1;
                    case 1:
                        self.Sleep(30.0f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HProps.PotionsMasterCauldron.failed.</summary>
        public partial class failed
        {
            public override string[] Labels => _colourLabels;

            /// <summary>HProps.PotionsMasterCauldron.failed code: Snape's line, fizz out 3 s, 3 s, back to blue.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (PotionsMasterCauldron)a;
                switch (pc)
                {
                    case 0:
                        self.PlayerHarry?.ReceiveIconMessage(ObjRef.None, "Snape: You failed! Start over.", 3.0f);
                        self.killAttachedParticleFX(3.0f);
                        goto case 1;
                    case 1:
                        self.Sleep(3.0f);
                        return 100;
                    case 100:
                        self.GotoState("blueState");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.GiveHousePoints (work/hp1/src/HPBase/GiveHousePoints.uc): triggered, the first baseHarry gets
    /// HousePoints (negative on Lev3_DungeonB: Snape's RemoveHousePoints, −3). Touch does nothing.
    /// </summary>
    public partial class GiveHousePoints
    {
        /// <summary>HPBase.GiveHousePoints.Trigger.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => ProcessTrigger();

        /// <summary>HPBase.GiveHousePoints.Touch: nothing (the original's body is commented out).</summary>
        public override void Global_Touch(Actor other) { }

        /// <summary>HPBase.GiveHousePoints.ProcessTrigger: the first baseHarry's AddHousePoints(HousePoints).</summary>
        public virtual void ProcessTrigger()
        {
            baseHarry a = null;
            foreach (var h in AllActors<baseHarry>()) { a = h; break; }
            if (a == null) return;
            a.AddHousePoints(HousePoints);
        }
    }

    /// <summary>
    /// Hand port of HPBase.DestroyTrigger (work/hp1/src/HPBase/DestroyTrigger.uc): a Trigger that destroys every actor
    /// tagged with one of its Events[8] when a relevant actor touches it (then itself), or when triggered with
    /// bActivatedByTrigger.
    /// </summary>
    public partial class DestroyTrigger
    {
        void DestroyEvents()
        {
            for (int i = 0; i < 8; i++)
                if (!Events[i].IsNone)
                    foreach (var A in AllActors<Actor>(Events[i])) A.Destroy();
        }

        /// <summary>HPBase.DestroyTrigger.Trigger: with bActivatedByTrigger, destroy the Events' actors.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bActivatedByTrigger) DestroyEvents();
        }

        /// <summary>HPBase.DestroyTrigger.PassThru: destroy the Events' actors, the message to the instigator, destroy self.</summary>
        public virtual void PassThru(Actor Other)
        {
            DestroyEvents();
            if (!string.IsNullOrEmpty(Message)) Other.Instigator?.ClientMessage(Message);
            Destroy();
        }

        /// <summary>HPBase.DestroyTrigger.Touch: a relevant toucher → destroy the Events' actors and self.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (IsRelevant(Other))
            {
                DestroyEvents();
                Destroy();
            }
        }
    }
}

namespace HP.Game.HP1.Hub3
{
    /// <summary>
    /// Hand port of Hub3.BloodyBaron (work/hp1/src/Hub3/BloodyBaron.uc): the ghost of the dungeons. Floats along its
    /// patrol points (PHYS_Flying, fray splines) once triggered (bWaitForTrigger); touching/bumping Harry costs him
    /// nGhostDamage and stuns the ghost for its reaction anim.
    /// Not the original (co-op): every player Harry is checked (original: playerHarry only), the one hit takes the damage.
    /// </summary>
    public partial class BloodyBaron
    {
        /// <summary>The first patrol point (by firstPatrolPointTag, else by object name), as baseChar.patrol.startup's search.</summary>
        internal NavigationPoint BaronFirstPatrolNode()
        {
            if (!firstPatrolPointTag.IsNone)
            {
                foreach (var n in AllActors<NavigationPoint>(firstPatrolPointTag)) return n;
                return null;
            }
            foreach (var n in AllActors<NavigationPoint>()) if (n.ObjectName == firstPatrolPointObjectName) return n;
            return null;
        }

        /// <summary>Hub3.BloodyBaron.Bump: a player Harry takes nGhostDamage ('exploded'); stunned.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (CoopTargets.IsPlayerHarry(this, Other))
            {
                ((Pawn)Other).TakeDamage(UMath.Ftol(nGhostDamage), this, Location, Location * 0f, "exploded");
                GotoState("stunned");
            }
        }

        /// <summary>Hub3.BloodyBaron.PostBeginPlay: Bump enabled (no Super call in the original).</summary>
        public override void Global_PostBeginPlay() => Enable("Bump");

        /// <summary>Hub3.BloodyBaron.Trigger: waiting for a trigger → patrol.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (bWaitForTrigger) GotoState("patrol");
        }

        /// <summary>auto state Hub3.BloodyBaron.startstate.</summary>
        public partial class StartState
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub3.BloodyBaron.startstate code: patrol at once, or idle until triggered.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BloodyBaron)a;
                if (pc == 0) self.GotoState(!self.bWaitForTrigger ? "patrol" : "idle");
                return Stop;
            }
        }

        /// <summary>state Hub3.BloodyBaron.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "looppoint" };
            public override string[] Labels => _labels;

            /// <summary>Hub3.BloodyBaron.idle code: loop 'float', sleep 1 forever.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.LoopAnim("float");
                        goto case 1;
                    case 1:
                        a.Sleep(1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub3.BloodyBaron.patrol (redeclares baseChar.patrol: flying, no PHYS_Walking, no fray MoveTo).</summary>
        public new partial class patrol
        {
            /// <summary>
            /// Hub3.BloodyBaron.patrol.Tick: baseChar.patrol's Tick, then a Harry within CollisionRadius takes
            /// nGhostDamage and the ghost is stunned.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BloodyBaron)a;
                base.Tick(a, DeltaTime);
                if (!self.IsInState("patrol")) return;
                foreach (var h in CoopTargets.PlayerHarrys(self))
                {
                    if (VSize(self.Location - h.Location) < self.CollisionRadius)
                    {
                        h.TakeDamage(UMath.Ftol(self.nGhostDamage), self, self.Location, self.Location * 0f, "exploded");
                        self.GotoState("stunned");
                        return;
                    }
                }
            }

            /// <summary>
            /// Hub3.BloodyBaron.patrol.startup: as baseChar.patrol.startup (first player Harry, the first patrol point once;
            /// station/first path otherwise; the original omits the station null check — the baron follows patrol points).
            /// </summary>
            public override void startup(baseChar self)
            {
                self.P = StoryEngine.FirstPlayerHarry(self);
                if (self.bFollowPatrolPoints)
                {
                    if (self.navP == null)
                    {
                        self.navP = ((BloodyBaron)self).BaronFirstPatrolNode();
                        self.PatrolPointLinkTag = (self.navP as PatrolPoint)?.PatrolPointLinkTag ?? Name.None;
                        self.LastNavP = self.navP;
                    }
                }
                else
                {
                    if (!self.stationDestination.IsNone)
                    {
                        self.destP = null;
                        foreach (var n in self.AllActors<NavigationPoint>())
                        {
                            var st = n as baseStation;
                            self.navP = n; self.destP = st;
                            if (st != null && st.ObjectName == self.stationDestination) break;
                        }
                    }
                    if (!self.firstPath.IsNone)
                    {
                        self.navP = null;
                        foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                    }
                }
            }

            /// <summary>Hub3.BloodyBaron.patrol.EndState: reset the fray-move clock.</summary>
            public override void EndState(Actor a) => ((baseChar)a).LastLevelTime = 0f;

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub3.BloodyBaron.patrol code: baseChar.patrol's walk along the patrol points without SetPhysics(PHYS_Walking)
            /// and without the MoveTo_Fray branch (splines when the point has them, else MoveTo + 0.005 s until within
            /// fNavPointColRadius; PawnAtPatrolPoint/PostPawnAtPatrolPoint; idle loop at the end of the chain).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (baseChar)a;
                switch (pc)
                {
                    case 0:
                        self.Enable("Tick");
                        { int fv = self.FrameVersion; self.startup(); if (Left(self, fv)) return Stop; }
                        if (!self.bFollowPatrolPoints && self.firstPath.IsNone) goto case 2;
                        self.patrolPlayWalkAnim();
                        goto case 1;
                    case 1:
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
                        self.MoveTo(self.navP.Location);
                        return 15;
                    case 15:
                        self.Sleep(0.005f);
                        return 16;
                    case 16:
                        if (!(VSize(self.Location - self.navP.Location) < self.fNavPointColRadius)) goto case 13;
                        goto case 20;
                    case 20:
                        self.impartInformation();
                        {
                            int fv = self.FrameVersion;
                            if (self.bFollowPatrolPoints) self._PawnAtPatrolPoint(self.navP as PatrolPoint);
                            else if (self.destP == self.navP) self.PawnAtStation();
                            if (Left(self, fv)) return Stop;
                        }
                        if (self.bFollowPatrolPoints)
                        {
                            self.tempNavP = self.navP;
                            var pp = self.navP as PatrolPoint;
                            if (pp == null || pp.NextPatrolPoint == null) self.navP = self.FindClosestPatrolPoint(self.LastNavP, self.navP);
                            else self.navP = pp.NextPatrolPoint;
                            self.LastNavP = self.tempNavP;
                            { int fv = self.FrameVersion; self._PostPawnAtPatrolPoint(self.LastNavP as PatrolPoint, self.navP as PatrolPoint); if (Left(self, fv)) return Stop; }
                        }
                        else self.navP = self.Next as NavigationPoint;
                        if (self.navP == null) goto case 2;
                        goto case 30;
                    case 2:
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
                            if (self.bFollowPatrolPoints) self.navP = ((BloodyBaron)self).BaronFirstPatrolNode();
                            else
                            {
                                self.navP = null;
                                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                            }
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

        /// <summary>state Hub3.BloodyBaron.stunned.</summary>
        public partial class stunned
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub3.BloodyBaron.stunned code: stop in place (yaw rate 0 while it moves to its own location), the reaction
            /// anim to its end, loop 'Float', back to patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BloodyBaron)a;
                switch (pc)
                {
                    case 0:
                        self.OldYaw = self.RotationRate.Yaw;
                        { var r = self.RotationRate; r.Yaw = 0; self.RotationRate = r; }
                        self.MoveTo(self.Location);
                        return 100;
                    case 100:
                        { var r = self.RotationRate; r.Yaw = UMath.Ftol(self.OldYaw); self.RotationRate = r; }
                        self.PlayAnim("Reaction2Harry");
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.LoopAnim("Float");
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.Hog1
{
    /// <summary>Hand port of Hog1.H202Ron (work/hp1/src/Hog1/H202Ron.uc): Ron standing by (Lev3_PreDungeon, Lev3_Dungeon).</summary>
    public partial class H202Ron
    {
        /// <summary>Hog1.H202Ron.PostBeginPlay: baseChar's, loop 'breathe'.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("breathe", 1.0f, 0.0f);
        }

        /// <summary>auto state Hog1.H202Ron.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hog1.H202Ron.idle code: loop 'breathe' and wait for its end, forever.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0 || pc == 1)
                {
                    a.LoopAnim("breathe", 1.0f, 0.0f);
                    a.FinishAnim();
                    return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of Hog1.H202Draco (work/hp1/src/Hog1/H202Draco.uc): Draco standing by (Lev3_Intro).</summary>
    public partial class H202Draco
    {
        /// <summary>Hog1.H202Draco.PostBeginPlay: baseChar's, loop 'breath'.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("breath", 1.0f, 0.0f);
        }

        /// <summary>auto state Hog1.H202Draco.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hog1.H202Draco.idle code: loop 'breath' and wait for its end, forever.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0 || pc == 1)
                {
                    a.LoopAnim("breath", 1.0f, 0.0f);
                    a.FinishAnim();
                    return 1;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.Engine
{
    /// <summary>
    /// Hand port of Engine.GridResetTrigger (work/hp1/src/Engine/GridResetTrigger.uc): activated like a Trigger, it
    /// resets every GridMover to its start key at once (Mover.InstantReset).
    /// </summary>
    public partial class GridResetTrigger : Trigger
    {
        /// <summary>Engine.GridResetTrigger.Activate.</summary>
        public override void Activate(Actor Other, Pawn Instigator)
        {
            foreach (var M in AllActors<GridMover>()) M.InstantReset();
        }
    }

    /// <summary>
    /// Hand port of Engine.TriggerWind (work/hp1/src/Engine/TriggerWind.uc): a Wind whose WindSpeed ramps between 0 and
    /// its initial speed over ChangeTime when triggered (TriggerTurnsOn/Off/Toggles/Control; NormalWind does nothing).
    /// The wind's effect itself is native (Wind.GetWind, native 425, used by the particle code): not ported — the
    /// dungeons' winds blow torch/candle particles (presentation), no gameplay actor reads them.
    /// </summary>
    public partial class TriggerWind : Wind
    {
        public float ChangeTime;
        public bool bInitiallyOn;
        public bool bDelayFullOn;
        public bool bWindOn;
        public float InitialWindSpeed;
        public float Alpha;
        public float Direction;

        /// <summary>Engine.TriggerWind.BeginPlay: Tick off; remember the speed; on (α 1, up) or off (speed 0, α 0, down).</summary>
        public override void Global_BeginPlay()
        {
            Disable("Tick");
            InitialWindSpeed = WindSpeed;
            if (bInitiallyOn)
            {
                Alpha = 1.0f;
                Direction = 1.0f;
            }
            else
            {
                WindSpeed = 0f;
                Alpha = 0.0f;
                Direction = -1.0f;
            }
        }

        /// <summary>Engine.TriggerWind.Tick: α moves by dt/ChangeTime in Direction, clamped (Tick off at either end); speed = α·initial (bDelayFullOn: 0 until fully on).</summary>
        public override void Global_Tick(float DeltaTime)
        {
            Alpha += Direction * (DeltaTime / ChangeTime);
            if (Alpha > 1.0f)
            {
                Alpha = 1.0f;
                Disable("Tick");
            }
            else if (Alpha < 0.0f)
            {
                Alpha = 0.0f;
                Disable("Tick");
            }
            WindSpeed = Alpha * InitialWindSpeed;
            if (!bDelayFullOn) WindSpeed = Alpha * InitialWindSpeed;
            else if ((Direction > 0f && Alpha != 1f) || Alpha == 0f) WindSpeed = 0f;
            else WindSpeed = InitialWindSpeed;
        }

        /// <summary>state() Engine.TriggerWind.TriggerTurnsOn.</summary>
        [State]
        public class TriggerTurnsOn : ActorState
        {
            /// <summary>Engine.TriggerWind.TriggerTurnsOn.Trigger: ramp up.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerWind)a;
                self.Direction = 1.0f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerWind.TriggerTurnsOff.</summary>
        [State]
        public class TriggerTurnsOff : ActorState
        {
            /// <summary>Engine.TriggerWind.TriggerTurnsOff.Trigger: ramp down.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerWind)a;
                self.Direction = -1.0f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerWind.TriggerToggles.</summary>
        [State]
        public class TriggerToggles : ActorState
        {
            /// <summary>Engine.TriggerWind.TriggerToggles.Trigger: reverse the ramp.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerWind)a;
                self.Direction *= -1f;
                self.Enable("Tick");
            }
        }

        /// <summary>state() Engine.TriggerWind.NormalWind (empty).</summary>
        [State]
        public class NormalWind : ActorState { }

        /// <summary>state() Engine.TriggerWind.TriggerControl.</summary>
        [State]
        public class TriggerControl : ActorState
        {
            /// <summary>Engine.TriggerWind.TriggerControl.Trigger: towards the opposite of the initial setting.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerWind)a;
                self.Direction = self.bInitiallyOn ? -1.0f : 1.0f;
                self.Enable("Tick");
            }

            /// <summary>Engine.TriggerWind.TriggerControl.UnTrigger: back towards the initial setting.</summary>
            public override void UnTrigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (TriggerWind)a;
                self.Direction = self.bInitiallyOn ? 1.0f : -1.0f;
                self.Enable("Tick");
            }
        }
    }

    /// <summary>
    /// Hand port of Engine.Teleporter (work/hp1/src/Engine/Teleporter.uc) (stock UE1): only a destination on Lev3_Dungeon
    /// (PitTarget, no URL → no collision). Touch teleports to a same-level teleporter whose tag matches URL (Rand among
    /// several); level/net URLs are not supported (none in HP1's maps). Accept moves the incoming actor here.
    /// Not ported: SpecialHandling (AI path finding, as Engine.Mover's HandleDoor), the game's teleport effect
    /// (Level.Game.PlayTeleportEffect — HP1's game info draws nothing), replication.
    /// </summary>
    public partial class Teleporter : NavigationPoint
    {
        public string URL = "";
        public Name ProductRequired;
        public bool bChangesVelocity;
        public bool bChangesYaw;
        public bool bReversesX;
        public bool bReversesY;
        public bool bReversesZ;
        public bool bEnabled = true;
        public Vector TargetVelocity;
        public Actor TriggerActor;
        public Actor TriggerActor2;
        public float LastFired;

        /// <summary>Engine.Teleporter.PostBeginPlay: no URL → destination only (no collision); disabled → find the trigger actors.</summary>
        public override void Global_PostBeginPlay()
        {
            if (string.Equals(URL, "", System.StringComparison.OrdinalIgnoreCase)) SetCollision(false, false, false);
            if (!bEnabled) FindTriggerActor();
            base.Global_PostBeginPlay();
        }

        /// <summary>Engine.Teleporter.FindTriggerActor: the (up to two) actors whose Event is this tag (a Counter stops the search).</summary>
        public virtual void FindTriggerActor()
        {
            TriggerActor = null;
            TriggerActor2 = null;
            foreach (var A in AllActors<Actor>())
            {
                if (A.Event == Tag)
                {
                    if (A is Counter) return;
                    if (TriggerActor == null) TriggerActor = A;
                    else { TriggerActor2 = A; return; }
                }
            }
        }

        /// <summary>
        /// Engine.Teleporter.Accept: move the incoming actor here (pawns: location, rotation and view rotation, move timer
        /// −1 toward this point; others: SetLocation, rotation if bChangesYaw); new velocity or turned/reversed velocity.
        /// </summary>
        public virtual bool Accept(Actor Incoming, Actor Source)
        {
            Disable("Touch");
            Rotator newRot = Incoming.Rotation;
            Rotator oldRot = default;
            if (bChangesYaw)
            {
                oldRot = Incoming.Rotation;
                newRot.Yaw = Rotation.Yaw;
                if (Source != null) newRot.Yaw += 32768 + Incoming.Rotation.Yaw - Source.Rotation.Yaw;
            }
            if (Incoming is Pawn p)
            {
                foreach (var P in AllActors<Pawn>())
                    if (P.Enemy == Incoming) P.LastSeenPos = Incoming.Location; // Level.PawnList walk (same pawns)
                p.SetLocation(Location);
                p.SetRotation(newRot);
                p.ViewRotation = newRot;
                LastFired = Level.TimeSeconds;
                p.MoveTimer = -1.0f;
                p.MoveTarget = this;
                PlayTeleportEffect(Incoming, false);
            }
            else
            {
                if (!Incoming.SetLocation(Location))
                {
                    Enable("Touch");
                    return false;
                }
                if (bChangesYaw) Incoming.SetRotation(newRot);
            }
            Enable("Touch");
            if (bChangesVelocity) Incoming.Velocity = TargetVelocity;
            else
            {
                if (bChangesYaw)
                {
                    if (Incoming.Physics == EPhysics.PHYS_Walking) oldRot.Pitch = 0;
                    Vector oldDir = ToVector(oldRot);
                    float mag = Dot(Incoming.Velocity, oldDir);
                    Incoming.Velocity = Incoming.Velocity - mag * oldDir + mag * ToVector(Incoming.Rotation);
                }
                var v = Incoming.Velocity;
                if (bReversesX) v.X *= -1.0f;
                if (bReversesY) v.Y *= -1.0f;
                if (bReversesZ) v.Z *= -1.0f;
                Incoming.Velocity = v;
            }
            return true;
        }

        /// <summary>Engine.Teleporter.PlayTeleportEffect: a pawn makes a noise (the game info's effect: none in HP1).</summary>
        public virtual void PlayTeleportEffect(Actor Incoming, bool bOut)
        {
            // A pawn's MakeNoise(1.0) only feeds AI hearing (not ported; nothing in HP1 listens) and the game info adds no effect.
        }

        /// <summary>Engine.Teleporter.Trigger: toggle bEnabled; when enabled, teleport whoever already touches it.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            bEnabled = !bEnabled;
            if (bEnabled)
                for (int i = 0; i < 4; i++)
                    if (Touching[i] != null) Touch(Touching[i]);
        }

        /// <summary>
        /// Engine.Teleporter.Touch: when enabled and the toucher may teleport (PreTeleport false), a random same-level
        /// teleporter tagged URL accepts it; the Event fires for pawns.
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (!bEnabled) return;
            if (Other.bCanTeleport /* && Actor.PreTeleport: false for every HP1 class */)
            {
                if (URL.IndexOf('/') >= 0 || URL.IndexOf('#') >= 0) return; // level / net URL: not in HP1
                int i = 0;
                foreach (var D in AllActors<Teleporter>())
                    if (string.Equals(D.Tag.Text, URL, System.StringComparison.OrdinalIgnoreCase) && D != this) i++;
                i = Rand(i);
                Teleporter Dest = null;
                foreach (var D in AllActors<Teleporter>())
                    if (string.Equals(D.Tag.Text, URL, System.StringComparison.OrdinalIgnoreCase) && D != this && i-- == 0) { Dest = D; break; }
                if (Dest != null)
                {
                    if (Other is Pawn) PlayTeleportEffect(Other, false);
                    Dest.Accept(Other, this);
                    if (!Event.IsNone && Other is Pawn)
                        foreach (var A in AllActors<Actor>(Event)) A.Trigger(Other, Other.Instigator);
                }
                else (Other as Pawn)?.ClientMessage("Teleport destination for " + ObjectName.Text + " not found!");
            }
        }
    }
}

namespace HP.Game.HP1.Tut1
{
    /// <summary>
    /// Hand port of Tut1.tut1gnomegeneric's own state (work/hp1/src/Tut1/tut1gnomegeneric.uc): the stunned gnome of
    /// Lev3_Troll's end group (its other behaviour is Tut1Gnome's, ported in M4.2).
    /// </summary>
    public partial class tut1gnomegeneric
    {
        /// <summary>state Tut1.tut1gnomegeneric.stunned.</summary>
        public partial class stunned
        {
            /// <summary>Tut1.tut1gnomegeneric.stunned.causetrigger: trigger every actor tagged Event (instigator: its Instigator).</summary>
            public override void causetrigger(Tut1Gnome self)
            {
                foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self, self.Instigator);
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut1.tut1gnomegeneric.stunned code: no longer a spell target; 'downdizzy' to its end; loop: dizzy again when
            /// Harry is within 200, then 'downbreath' and 2 s, forever.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut1gnomegeneric)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = false;
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.PlayAnim("downdizzy");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.PlayerHarry != null && System.Math.Abs(VSize(self.Location - self.PlayerHarry.Location)) < 200f)
                        {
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
