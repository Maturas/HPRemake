using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hog2
{
    /// <summary>
    /// Hand port of Hog2.DevilsSnare (work/hp1/src/Hog2/DevilsSnare.uc), one of the Herbology Devil's Snare plants
    /// (Lev2_Inc_A, M4.2): stateGrowing ('extend', the first time from a random frame) → Incendio → stateReceding (a hit
    /// sound Rand(7), 'retract' from the mirrored frame, 'hold') → stateWilted for fWiltedTime / fOverAllSnareSpeed
    /// (a further Incendio restarts the count) → stateGrowing. When every other plant is wilted as one recedes, the
    /// encounter is won: all plants wilt for good and the DevilsSnareEncounter sends its defeated event.
    /// Not the original (co-op, owner 2026-11-12: the Devil's Snare is a co-op boss): the win releases every player
    /// Harry from the encounter (the original: playerHarry).
    /// </summary>
    public partial class DevilsSnare
    {
        /// <summary>Hog2.DevilsSnare.PreBeginPlay (no Super): _iTimeSpentWiltedSound = _TimeSpentWiltedSound.</summary>
        public override void Global_PreBeginPlay()
        {
            _iTimeSpentWiltedSound = (int)_TimeSpentWiltedSound;
        }

        /// <summary>auto state Hog2.DevilsSnare.stateGrowing.</summary>
        public partial class stateGrowing
        {
            /// <summary>Hog2.DevilsSnare.stateGrowing.HandleIncendioSpell: recede.</summary>
            public override void HandleIncendioSpell(baseChar self) => self.GotoState("stateReceding");

            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.DevilsSnare.stateGrowing code: 'extend' at fGrowSpeedMultiplier·fOverAllSnareSpeed (tween 0.1), the
            /// first time from frame 0.1 + FRand()·0.8; at its end a projectile target, loop 'idle'; sleep forever.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DevilsSnare)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("extend", self.fGrowSpeedMultiplier * self.fOverAllSnareSpeed, 0.1f);
                        if (!self.bDidFirstGrow)
                        {
                            self.AnimFrame = 0.1f + self.FRand() * 0.8f;
                            self.bDidFirstGrow = true;
                        }
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.bProjTarget = true;
                        self.LoopAnim("idle", 1.0f, 0.1f);
                        goto case 1;
                    case 1: self.Sleep(5f); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.DevilsSnare.stateReceding.</summary>
        public partial class stateReceding
        {
            /// <summary>Hog2.DevilsSnare.stateReceding.HandleIncendioSpell: nothing.</summary>
            public override void HandleIncendioSpell(baseChar self) { }

            /// <summary>Hog2.DevilsSnare.stateReceding.PlayRecedingAnim: 'retract' at fRecedeSpeedMultiplier·fOverAllSnareSpeed (tween 1), from frame 1 − the current frame.</summary>
            public override void PlayRecedingAnim(DevilsSnare self)
            {
                float t = self.AnimFrame;
                self.PlayAnim("retract", self.fRecedeSpeedMultiplier * self.fOverAllSnareSpeed, 1.0f);
                self.AnimFrame = 1f - t;
            }

            /// <summary>
            /// Hog2.DevilsSnare.stateReceding.CheckForGameWin: when every other DevilsSnare is in stateWilted, Harry leaves
            /// the encounter, every plant wilts for good and each DevilsSnareEncounter sends its defeated trigger.
            /// </summary>
            public override void CheckForGameWin(DevilsSnare self)
            {
                bool bAllDSWilted = true;
                foreach (var a in self.AllActors<DevilsSnare>())
                {
                    if (!a.IsInState("stateWilted") && a != self)
                    {
                        bAllDSWilted = false;
                        break;
                    }
                }
                if (bAllDSWilted)
                {
                    self.PlayerHarry?.ClientMessage("!!!!!!! All wilted");
                    // Not the original (co-op boss): every player Harry leaves the encounter.
                    foreach (var h in CoopTargets.PlayerHarrys(self)) h.StopBossEncounter();
                    foreach (var a in self.AllActors<DevilsSnare>()) a.GotoState("stateWiltedForGood");
                    foreach (var dse in self.AllActors<DevilsSnareEncounter>()) dse.SendDefeatedTrigger();
                }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hog2.DevilsSnare.stateReceding code: (bTargetOnlyWhenFullyGrown: no longer a target) a hit sound (Rand(7));
            /// the receding anim to its end; loop 'hold'; the win check; stateWilted.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DevilsSnare)a;
                switch (pc)
                {
                    case 0:
                        if (self.bTargetOnlyWhenFullyGrown) self.bProjTarget = false;
                        switch (self.Rand(7))
                        {
                            case 0: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_01"); break;
                            case 1: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_02"); break;
                            case 2: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_03"); break;
                            case 3: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_04"); break;
                            case 4: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_05_Long"); break;
                            case 5: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_06"); break;
                            case 6: self.PlaySound("HPSounds.Hub5_sfx.DS_Hit_07"); break;
                        }
                        self.PlayRecedingAnim();
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.LoopAnim("hold", 1.0f, 0.1f);
                        self.CheckForGameWin();
                        if (!self.IsInState("stateReceding")) return Stop;
                        self.GotoState("stateWilted");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hog2.DevilsSnare.stateWilted.</summary>
        public partial class stateWilted
        {
            /// <summary>Hog2.DevilsSnare.stateWilted.HandleIncendioSpell: the wilted time starts again.</summary>
            public override void HandleIncendioSpell(baseChar self) => ((DevilsSnare)self).fWiltedTimer = 0f;

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            /// <summary>Hog2.DevilsSnare.stateWilted code: count 0.1 s steps; at fWiltedTime / fOverAllSnareSpeed grow again.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (DevilsSnare)a;
                switch (pc)
                {
                    case 0: self.fWiltedTimer = 0f; goto case 1;
                    case 1: self.Sleep(0.1f); return 100;
                    case 100:
                        self.fWiltedTimer += 0.1f;
                        if (self.fWiltedTimer >= self.fWiltedTime / self.fOverAllSnareSpeed)
                        {
                            self.GotoState("stateGrowing");
                            return Stop;
                        }
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of Hog2.DevilsSnareEncounter (work/hp1/src/Hog2/DevilsSnareEncounter.uc), the Devil's Snare boss timer
    /// vine (M4.2): triggered, it puts Harry into a boss encounter (no boss, kept fixed, may cast) and plays its 'grow'
    /// timer; while growing, its 1 s timer kills Harry when the anim passes frame 0.975; the plants' win freezes it and
    /// sends TrigEventWhenDefeated. On Lev2_Inc_A fTimeLimit is 300000 and bRandomizePlants false.
    /// Not the original (co-op, owner 2026-11-12: co-op boss, no solo section): every player Harry enters the encounter
    /// and dies at the timer's end (the original: playerHarry).
    /// </summary>
    public partial class DevilsSnareEncounter
    {
        /// <summary>
        /// Hog2.DevilsSnareEncounter.PostBeginPlay (no Super): 'grow' at rate 0.0001, a 1 s repeating timer; a master
        /// encounter with bRandomizePlants shuffles the speed/wilt settings of the first five DevilsSnares (Rand(5) until
        /// a free slot).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            var ds = new DevilsSnare[5];
            var fOverAllSnareSpeed = new float[5];
            var fGrowSpeedMultiplier = new float[5];
            var fRecedeSpeedMultiplier = new float[5];
            var fWiltedTime = new float[5];
            var _iTimeSpentWiltedSound = new int[5];
            int i, count = 0;
            PlayAnim("grow", 0.0001f);
            SetTimer(1.0f, true);
            if (!bSlaveSnare && bRandomizePlants)
            {
                foreach (var a in AllActors<DevilsSnare>())
                {
                    if (count == 5) break;
                    fGrowSpeedMultiplier[count] = a.fGrowSpeedMultiplier;
                    fRecedeSpeedMultiplier[count] = a.fRecedeSpeedMultiplier;
                    fWiltedTime[count] = a.fWiltedTime;
                    fOverAllSnareSpeed[count] = a.fOverAllSnareSpeed;
                    _iTimeSpentWiltedSound[count] = a._iTimeSpentWiltedSound;
                    do { i = Rand(5); } while (ds[i] != null);
                    ds[i] = a;
                    count++;
                }
                for (count = 0; count < 5; count++)
                {
                    if (ds[count] == null) continue; // Accessed None: the assignment does nothing
                    ds[count].fGrowSpeedMultiplier = fGrowSpeedMultiplier[count];
                    ds[count].fRecedeSpeedMultiplier = fRecedeSpeedMultiplier[count];
                    ds[count].fWiltedTime = fWiltedTime[count];
                    ds[count].fOverAllSnareSpeed = fOverAllSnareSpeed[count];
                    ds[count]._iTimeSpentWiltedSound = _iTimeSpentWiltedSound[count];
                }
            }
        }

        /// <summary>
        /// Hog2.DevilsSnareEncounter.Timer: not growing → 'grow' at rate 0.0001 again; growing (master) → Harry dies once
        /// the anim is past frame 0.975 (KillHarry, immediate).
        /// </summary>
        public override void Global_Timer()
        {
            if (!bGrowing)
            {
                PlayAnim("grow", 0.0001f);
            }
            else if (!bSlaveSnare && AnimFrame > 0.975f)
            {
                // Not the original (co-op boss): every player Harry in the snare dies (original: playerHarry).
                foreach (var h in CoopTargets.PlayerHarrys(this))
                    if (h is HarryPotter.Harry hp) hp.KillHarry(true);
            }
        }

        /// <summary>
        /// Hog2.DevilsSnareEncounter.Trigger: a master encounter starts the boss encounter for Harry (no boss, no lock-on,
        /// kept fixed, may cast); 'grow' with tween time 30 / fTimeLimit (rate omitted: 1); growing.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (!bSlaveSnare)
            {
                PlayerHarry?.ClientMessage("DevilsSnareEncounter - Trigger");
                // Not the original (co-op boss): every player Harry enters the encounter (original: playerHarry).
                foreach (var h in CoopTargets.PlayerHarrys(this))
                    if (h is HarryPotter.Harry hp)
                        hp.StartBossEncounter(null, false, false, true, true, Vector.Zero, ESpellType.SPELL_None, false);
            }
            PlayAnim("grow", 1f, 30f / fTimeLimit);
            bGrowing = true;
        }

        /// <summary>Hog2.DevilsSnareEncounter.SendDefeatedTrigger: freeze the anim (AnimRate 0); a master sends baseBoss's defeated trigger.</summary>
        public override void SendDefeatedTrigger()
        {
            AnimRate = 0f;
            if (!bSlaveSnare) base.SendDefeatedTrigger();
        }
    }
}

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.JumpLineTrigger (work/hp1/src/HPBase/JumpLineTrigger.uc): a line trigger that makes a player
    /// pawn crossing it forward (facing it within MinCosTrigger) jump at GroundSpeed·fHorizSpeedMultiplier, the direction
    /// blended toward the trigger's facing by ForceJumpForward.
    /// </summary>
    public partial class JumpLineTrigger
    {
        /// <summary>HPBase.JumpLineTrigger.GetFacing (static): (1, 0, 0) turned by A's rotation.</summary>
        public static Vector GetFacing(Actor A) => Rot(Vec(1f, 0f, 0f), A.Rotation);

        /// <summary>HPBase.JumpLineTrigger.MakeJump: the horizontal jump velocity, then PlayerPawn.Jump.</summary>
        public virtual void MakeJump(Actor Actor)
        {
            Vector dir = Normal(Actor.Velocity) * (1f - ForceJumpForward) + GetFacing(this) * ForceJumpForward;
            float gs = (Actor as Pawn)?.GroundSpeed ?? 0f;
            Actor.Velocity = gs * Normal(dir) * fHorizSpeedMultiplier;
            (Actor as PlayerPawn)?.Jump();
        }

        /// <summary>
        /// HPBase.JumpLineTrigger.Tick: when enabled, every touching PlayerPawn whose location crossed the trigger's
        /// plane forward since its OldLocation and that faces the trigger's way (dot ≥ MinCosTrigger) jumps.
        /// </summary>
        public override void Global_Tick(float T)
        {
            if (!bEnabled) return;
            for (int i = 0; i < Touching.Length; i++)
            {
                Vector facing = GetFacing(this);
                if (Touching[i] is PlayerPawn p)
                {
                    if (Dot(p.Location - Location, facing) >= 0f && Dot(p.OldLocation - Location, facing) < 0f)
                    {
                        Vector other_facing = GetFacing(p);
                        if (Dot(other_facing, facing) >= MinCosTrigger) MakeJump(p);
                    }
                }
            }
        }
    }
}
