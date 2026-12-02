using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.Hub4
{
    /// <summary>
    /// Hand port of Hub4.PotionPuzzleControler (work/hp1/src/Hub4/PotionPuzzleControler.uc), the potion puzzle on
    /// Lev5_Final (M4.5): each trigger runs one shuffle round (levels 1–5: the round's cut-scene event, the bottles flash
    /// blue, 5 s, then 8·level swaps of three neighbouring bottles — fewer from level 4 on — with a shuffle sound each,
    /// the round's end event); Flipendo on the magic bottle starts the next round, at level 6 wins; on a dummy it loses.
    /// Sound and mesh names follow the shipped Hub4.u imports.
    /// Co-op (M4.5 §0.3, AD1): the puzzle is player 1's — its first round starts a solo section ("PotionPuzzle"), ended by
    /// the win or the lose.
    /// </summary>
    public partial class PotionPuzzleControler
    {
        /// <summary>The player-1-only section the potion puzzle runs as (co-op AD1, not the original).</summary>
        public static readonly Name SoloPotion = "PotionPuzzle";

        /// <summary>Hub4.PotionPuzzleControler.findcam: the first BaseCam.</summary>
        public virtual void findcam()
        {
            pcam = null;
            foreach (var c in AllActors<BaseCam>()) { pcam = c; break; }
        }

        /// <summary>Hub4.PotionPuzzleControler.FinishGame: level 6 → 7 (the win). Not the original (co-op): the solo section ends.</summary>
        public virtual void FinishGame()
        {
            if (nComplexityLevel == 6)
            {
                nComplexityLevel = 7;
                XLevel.EndSoloSection(SoloPotion);
            }
        }

        static DummyPotionBottle Named(PotionPuzzleControler self, string name)
        {
            DummyPotionBottle last = null;
            foreach (var b in self.AllActors<DummyPotionBottle>())
            {
                last = b;
                if (b.ObjectName == name) return b;
            }
            return null;   // the loop ran out: UE1 leaves the iterator variable None
        }

        /// <summary>
        /// Hub4.PotionPuzzleControler.PreBeginPlay: Super, level 1, the magic bottle and the five dummies by object name,
        /// the six bottle places (dummy 4, 3, 2, 1, magic, dummy 0) and who stands where, tick measuring off.
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            nComplexityLevel = 1;
            RealBottle = null;
            foreach (var b in AllActors<MagicPotionBottle>()) { RealBottle = b; break; }
            DummyBottle0 = Named(this, "DummyPotionBottle0");
            DummyBottle1 = Named(this, "DummyPotionBottle1");
            DummyBottle2 = Named(this, "DummyPotionBottle2");
            DummyBottle3 = Named(this, "DummyPotionBottle3");
            DummyBottle4 = Named(this, "DummyPotionBottle4");
            BottleLocation[0] = DummyBottle4?.Location ?? Vector.Zero;
            BottleLocation[1] = DummyBottle3?.Location ?? Vector.Zero;
            BottleLocation[2] = DummyBottle2?.Location ?? Vector.Zero;
            BottleLocation[3] = DummyBottle1?.Location ?? Vector.Zero;
            BottleLocation[4] = RealBottle?.Location ?? Vector.Zero;
            BottleLocation[5] = DummyBottle0?.Location ?? Vector.Zero;
            Position1Bottle = DummyBottle4;
            Position2Bottle = DummyBottle3;
            Position3Bottle = DummyBottle2;
            Position4Bottle = DummyBottle1;
            Position5Bottle = RealBottle;
            Position6Bottle = DummyBottle0;
            fLargestTick = 0.0f;
            bMeasureTick = false;
            bUsingHighPerformace = false;
        }

        /// <summary>Hub4.PotionPuzzleControler.Trigger: start a shuffle round.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("BeginShuffle");

        /// <summary>Hub4.PotionPuzzleControler.SetBottleCollisions: all six bottles collide/block and are spell targets, or not.</summary>
        public virtual void SetBottleCollisions(bool Value)
        {
            foreach (var b in new DummyPotionBottle[] { DummyBottle4, DummyBottle3, DummyBottle2, DummyBottle1, DummyBottle0, RealBottle })
            {
                if (b == null) continue;
                b.SetCollision(Value, Value, Value);
                b.bProjTarget = Value;
            }
        }

        static void Go(DummyPotionBottle b) => b?.GotoState("MoveToNewLocation");

        /// <summary>Hub4.PotionPuzzleControler.Swap123: rotate the bottles on places 1–3 (0 clockwise, else counter-clockwise).</summary>
        public virtual void Swap123(int nDirection)
        {
            if (nDirection == 0)
            {
                Position1Bottle.NewLocation = BottleLocation[1];
                Position2Bottle.NewLocation = BottleLocation[2];
                Position3Bottle.NewLocation = BottleLocation[0];
            }
            else
            {
                Position1Bottle.NewLocation = BottleLocation[2];
                Position2Bottle.NewLocation = BottleLocation[0];
                Position3Bottle.NewLocation = BottleLocation[1];
            }
            Go(Position1Bottle); Go(Position2Bottle); Go(Position3Bottle);
            DummyPotionBottle temp;
            if (nDirection == 0)
            {
                temp = Position2Bottle;
                Position2Bottle = Position1Bottle;
                Position1Bottle = Position3Bottle;
                Position3Bottle = temp;
            }
            else
            {
                temp = Position1Bottle;
                Position1Bottle = Position2Bottle;
                Position2Bottle = Position3Bottle;
                Position3Bottle = temp;
            }
        }

        /// <summary>Hub4.PotionPuzzleControler.Swap456: rotate places 4–6.</summary>
        public virtual void Swap456(int nDirection)
        {
            if (nDirection == 0)
            {
                Position4Bottle.NewLocation = BottleLocation[4];
                Position5Bottle.NewLocation = BottleLocation[5];
                Position6Bottle.NewLocation = BottleLocation[3];
            }
            else
            {
                Position4Bottle.NewLocation = BottleLocation[5];
                Position5Bottle.NewLocation = BottleLocation[3];
                Position6Bottle.NewLocation = BottleLocation[4];
            }
            Go(Position4Bottle); Go(Position5Bottle); Go(Position6Bottle);
            DummyPotionBottle temp;
            if (nDirection == 0)
            {
                temp = Position6Bottle;
                Position6Bottle = Position5Bottle;
                Position5Bottle = Position4Bottle;
                Position4Bottle = temp;
            }
            else
            {
                temp = Position6Bottle;
                Position6Bottle = Position4Bottle;
                Position4Bottle = Position5Bottle;
                Position5Bottle = temp;
            }
        }

        /// <summary>Hub4.PotionPuzzleControler.Swap234: rotate places 2–4.</summary>
        public virtual void Swap234(int nDirection)
        {
            if (nDirection == 0)
            {
                Position2Bottle.NewLocation = BottleLocation[2];
                Position3Bottle.NewLocation = BottleLocation[3];
                Position4Bottle.NewLocation = BottleLocation[1];
            }
            else
            {
                Position2Bottle.NewLocation = BottleLocation[3];
                Position3Bottle.NewLocation = BottleLocation[1];
                Position4Bottle.NewLocation = BottleLocation[2];
            }
            Go(Position2Bottle); Go(Position3Bottle); Go(Position4Bottle);
            DummyPotionBottle temp;
            if (nDirection == 0)
            {
                temp = Position3Bottle;
                Position3Bottle = Position2Bottle;
                Position2Bottle = Position4Bottle;
                Position4Bottle = temp;
            }
            else
            {
                temp = Position2Bottle;
                Position2Bottle = Position3Bottle;
                Position3Bottle = Position4Bottle;
                Position4Bottle = temp;
            }
        }

        /// <summary>Hub4.PotionPuzzleControler.Swap345: rotate places 3–5.</summary>
        public virtual void Swap345(int nDirection)
        {
            if (nDirection == 0)
            {
                Position3Bottle.NewLocation = BottleLocation[3];
                Position4Bottle.NewLocation = BottleLocation[4];
                Position5Bottle.NewLocation = BottleLocation[2];
            }
            else
            {
                Position3Bottle.NewLocation = BottleLocation[4];
                Position4Bottle.NewLocation = BottleLocation[2];
                Position5Bottle.NewLocation = BottleLocation[3];
            }
            Go(Position3Bottle); Go(Position4Bottle); Go(Position5Bottle);
            DummyPotionBottle temp;
            if (nDirection == 0)
            {
                temp = Position4Bottle;
                Position4Bottle = Position3Bottle;
                Position3Bottle = Position5Bottle;
                Position5Bottle = temp;
            }
            else
            {
                temp = Position3Bottle;
                Position3Bottle = Position4Bottle;
                Position4Bottle = Position5Bottle;
                Position5Bottle = temp;
            }
        }

        /// <summary>Hub4.PotionPuzzleControler.Tick: while measuring, the largest frame time (at most 0.1).</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bMeasureTick)
            {
                if (fLargestTick < DeltaTime) fLargestTick = DeltaTime;
                if (fLargestTick > 0.1f) fLargestTick = 0.1f;
            }
        }

        /// <summary>auto state Hub4.PotionPuzzleControler.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.PotionPuzzleControler.idle code: Trigger enabled, then wait.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Enable("Trigger");
                        goto case 1;
                    case 1:
                        a.Sleep(1f);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.PotionPuzzleControler.BeginShuffle.</summary>
        public partial class BeginShuffle
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.PotionPuzzleControler.BeginShuffle code: past level 5 back to idle; else the round's start event
            /// (PotionShuffeStart1..5), the bottles flash (dummies turn blue), the magic one sparkles, at level 1 the start
            /// sound; 5 s; the swap count (8·level, minus the level from 4 on; 18/15 at levels 4/5 on a slow machine), no
            /// bottle collisions, high-performance speeds (900) at level 4 when no frame took 0.1 s; each swap: a choice
            /// different from the last (Rand(3): 123+456, 234 or 345, directions Rand(2)), a shuffle sound different from
            /// the last (Rand(4)), the level's pause; the round's end event, next level, collisions back, idle.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (PotionPuzzleControler)a;
                switch (pc)
                {
                    case 0:
                        if (self.nComplexityLevel >= 6)
                        {
                            self.GotoState("idle");
                            return Stop;
                        }
                        // Not the original (co-op, M4.5 §0.3): the puzzle is played by player 1 alone.
                        if (self.nComplexityLevel == 1) self.XLevel.BeginSoloSection(SoloPotion);
                        switch (self.nComplexityLevel)
                        {
                            case 1: self.TriggerEvent("PotionShuffeStart1", self, null); break;
                            case 2: self.TriggerEvent("PotionShuffeStart2", self, null); break;
                            case 3: self.TriggerEvent("PotionShuffeStart3", self, null); break;
                            case 4: self.TriggerEvent("PotionShuffeStart4", self, null); break;
                            case 5: self.TriggerEvent("PotionShuffeStart5", self, null); break;
                        }
                        if (self.RealBottle != null) self.RealBottle.bEmitParticles = true;
                        self.DummyBottle4?.GotoState("Bottleflash");
                        self.DummyBottle3?.GotoState("Bottleflash");
                        self.DummyBottle2?.GotoState("Bottleflash");
                        self.DummyBottle1?.GotoState("Bottleflash");
                        self.DummyBottle0?.GotoState("Bottleflash");
                        if (self.nComplexityLevel == 1) self.PlaySound("HPSounds.Hub5_sfx.potion_start1");
                        self.Sleep(5f);
                        return 1;
                    case 1:
                        if (self.RealBottle != null) self.RealBottle.bEmitParticles = false;
                        self.nNumSwitches = self.nComplexityLevel * 8;
                        if (self.nComplexityLevel >= 4) self.nNumSwitches = self.nNumSwitches - self.nComplexityLevel;
                        self.SetBottleCollisions(false);
                        self.LastRandVal = -1;
                        self.LastSoundRandVal = -1;
                        self.bMeasureTick = true;
                        if (self.nComplexityLevel == 4 && self.fLargestTick < 0.1f)
                        {
                            foreach (var b in new DummyPotionBottle[] { self.DummyBottle0, self.DummyBottle1, self.DummyBottle2, self.DummyBottle3, self.DummyBottle4, self.RealBottle })
                            {
                                if (b == null) continue;
                                b.GroundSpeed = 900.0f;
                                b.AccelRate = 900.0f;
                            }
                            self.bUsingHighPerformace = true;
                        }
                        if (self.nComplexityLevel >= 4 && !self.bUsingHighPerformace)
                            self.nNumSwitches = self.nComplexityLevel == 4 ? 18 : 15;
                        goto case 2;
                    case 2:
                        if (self.nNumSwitches > 0)
                        {
                            while (self.RandVal == self.LastRandVal) self.RandVal = self.Rand(3);
                            self.LastRandVal = self.RandVal;
                            switch (self.RandVal)
                            {
                                case 0:
                                    self.Swap123(self.Rand(2));
                                    self.Swap456(self.Rand(2));
                                    break;
                                case 1:
                                    self.Swap234(self.Rand(2));
                                    break;
                                default:
                                    self.Swap345(self.Rand(2));
                                    break;
                            }
                            while (self.LastSoundRandVal == self.SoundRandVal) self.SoundRandVal = self.Rand(4);
                            self.LastSoundRandVal = self.SoundRandVal;
                            int n = self.SoundRandVal >= 3 ? 4 : self.SoundRandVal + 1;
                            string speed = self.nComplexityLevel == 1 ? "potion_shuffle" : self.nComplexityLevel == 2 ? "potion_shuffle_fast" : "potion_shuffle_faster";
                            self.PlaySound("HPSounds.Hub5_sfx." + speed + n);
                            self.nNumSwitches--;
                            switch (self.nComplexityLevel)
                            {
                                case 1: self.Sleep(0.75f); return 2;
                                case 2: self.Sleep(0.60f); return 2;
                                case 3: self.Sleep(0.45f); return 2;
                                case 4: self.Sleep(self.bUsingHighPerformace ? 0.40f : 0.45f); return 2;
                                case 5: self.Sleep(self.bUsingHighPerformace ? 0.37f : 0.45f); return 2;
                            }
                            goto case 2;
                        }
                        self.bMeasureTick = false;
                        switch (self.nComplexityLevel)
                        {
                            case 1: self.TriggerEvent("PotionShuffeEnd1", self, null); break;
                            case 2: self.TriggerEvent("PotionShuffeEnd2", self, null); break;
                            case 3: self.TriggerEvent("PotionShuffeEnd3", self, null); break;
                            case 4: self.TriggerEvent("PotionShuffeEnd4", self, null); break;
                            case 5: self.TriggerEvent("PotionShuffeEnd5", self, null); break;
                        }
                        self.nComplexityLevel++;
                        self.SetBottleCollisions(true);
                        self.GotoState("idle");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub4.DummyPotionBottle (work/hp1/src/Hub4/DummyPotionBottle.uc): a wrong bottle of the potion puzzle.
    /// During rounds 2–6 Flipendo on it loses the puzzle (PotionLose: Harry drinks the wrong potion); it flashes blue at
    /// the first shuffle and walks (MoveTo) to its new place at each swap.
    /// </summary>
    public partial class DummyPotionBottle
    {
        internal static PotionPuzzleControler Controller(Actor self)
        {
            foreach (var c in self.AllActors<PotionPuzzleControler>()) return c;
            return null;
        }

        /// <summary>
        /// Hub4.DummyPotionBottle.TakeSpellEffect: between a shuffle and the win (level 2..6): Flipendo → PotionLose and
        /// the drinking sounds; another spell → baseChar's. Not the original (co-op): the lose ends the puzzle's solo section.
        /// </summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            var c = Controller(this);
            int level = c != null ? c.nComplexityLevel : 0;
            if (level > 1 && level < 7)
            {
                if (Spell != null && Spell.GetType() == typeof(spellFlip))
                {
                    TriggerEvent("PotionLose", this, null);
                    XLevel.EndSoloSection(PotionPuzzleControler.SoloPotion);
                    GotoState("DrinkingPotion");
                }
                else base.Global_TakeSpellEffect(Spell);
            }
            return false;
        }

        /// <summary>state Hub4.DummyPotionBottle.DrinkingPotion.</summary>
        public partial class DrinkingPotion
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.DummyPotionBottle.DrinkingPotion code: 10 s, a wipe-mouth sound (Rand(4)), 4 s, a bad-potion sound (Rand(2)).</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(10f);
                        return 1;
                    case 1:
                        a.PlaySound("HPSounds.Har_Emotes.wipe_mouth" + (a.Rand(4) + 1));
                        a.Sleep(4f);
                        return 2;
                    case 2:
                        a.PlaySound("HPSounds.Har_Emotes.potion_bad" + (a.Rand(2) + 1));
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.DummyPotionBottle.Bottleflash.</summary>
        public partial class Bottleflash
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.DummyPotionBottle.Bottleflash code: the first time: flash sound and particles, 1 s, the blue bottle
            /// mesh, 0.5 s, the particles go; then PotionIdle.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DummyPotionBottle)a;
                switch (pc)
                {
                    case 0:
                        if (!self.ChangedToBlue)
                        {
                            self.PlaySound("HPSounds.magic_sfx.spawn_flash");
                            self.potionparticle = self.Spawn(typeof(HP.Game.HP1.HPParticle.Potion_flash), self, default, self.Location);
                            self.Sleep(1f);
                            return 1;
                        }
                        goto case 3;
                    case 1:
                        self.Mesh = "HProps.PotionBottleBlueMesh";
                        self.Sleep(0.5f);
                        return 2;
                    case 2:
                        self.ChangedToBlue = true;
                        self.potionparticle?.Destroy();
                        goto case 3;
                    case 3:
                        self.GotoState("PotionIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>auto state Hub4.DummyPotionBottle.PotionIdle.</summary>
        public partial class PotionIdle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.DummyPotionBottle.PotionIdle code: wait.</summary>
            public override int Code(Actor a, int pc)
            {
                a.Sleep(1f);
                return 1;
            }
        }

        /// <summary>state Hub4.DummyPotionBottle.MoveToNewLocation.</summary>
        public partial class MoveToNewLocation
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.DummyPotionBottle.MoveToNewLocation code: MoveTo the new place, 1 s, PotionIdle.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DummyPotionBottle)a;
                switch (pc)
                {
                    case 0:
                        self.MoveTo(self.NewLocation);
                        return 1;
                    case 1:
                        self.Sleep(1f);
                        return 2;
                    case 2:
                        self.GotoState("PotionIdle");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hub4.MagicPotionBottle (work/hp1/src/Hub4/MagicPotionBottle.uc): the right bottle. Its sparkles show
    /// while bEmitParticles; Flipendo on it during rounds 2–6 starts the next round, at level 6 wins (PotionWin).
    /// </summary>
    public partial class MagicPotionBottle
    {
        /// <summary>Hub4.MagicPotionBottle.PreBeginPlay: Super; sparkles when bEmitParticles.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (bEmitParticles)
            {
                potionparticle = Spawn(typeof(HP.Game.HP1.HPParticle.Potion_sparkle));
                bParticlesActive = true;
            }
        }

        /// <summary>Hub4.MagicPotionBottle.Tick: sparkles on/off following bEmitParticles, then Super.Tick.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            if (bEmitParticles && !bParticlesActive)
            {
                potionparticle = Spawn(typeof(HP.Game.HP1.HPParticle.Potion_sparkle));
                bParticlesActive = true;
            }
            else if (!bEmitParticles && bParticlesActive)
            {
                potionparticle?.Destroy();
                bParticlesActive = false;
            }
            base.Global_Tick(DeltaTime);
        }

        /// <summary>
        /// Hub4.MagicPotionBottle.TakeSpellEffect: between a shuffle and the win: Flipendo → the correct sound; at level 6
        /// PotionWin, drinking, FinishGame; else the controller's next round. Another spell → DummyPotionBottle's.
        /// </summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            var c = Controller(this);
            int level = c != null ? c.nComplexityLevel : 0;
            if (level > 1 && level < 7)
            {
                if (Spell != null && Spell.GetType() == typeof(spellFlip))
                {
                    PlaySound("HPSounds.magic_sfx.spell_trace_correct");
                    if (c.nComplexityLevel == 6)
                    {
                        TriggerEvent("PotionWin", this, null);
                        GotoState("DrinkingPotion");
                        c.FinishGame();
                    }
                    else c.Trigger(c, this);
                }
                else base.Global_TakeSpellEffect(Spell);
            }
            return false;
        }

        /// <summary>state Hub4.MagicPotionBottle.DrinkingPotion.</summary>
        public new partial class DrinkingPotion
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.MagicPotionBottle.DrinkingPotion code: 10 s, a wipe-mouth sound (Rand(4)).</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Sleep(10f);
                        return 1;
                    case 1:
                        a.PlaySound("HPSounds.Har_Emotes.wipe_mouth" + (a.Rand(4) + 1));
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
