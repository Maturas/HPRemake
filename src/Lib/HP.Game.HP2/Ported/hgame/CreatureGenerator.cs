using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.CreatureGenerator (H2.3): a hidden spawner that, every MinDelay..MaxDelay seconds, destroys the
    /// creatures that lived their life out of the camera's sight and spawns a new random base creature on its first patrol
    /// point (unseen by the camera), sending it on the patrol-point walk (hgame.HPawn.patrol). PrivetDr's Diagon Alley
    /// crowd, the hub students. RNG draws (RandRange for the delay, Rand for the class) in the original's order.
    /// </summary>
    public partial class CreatureGenerator
    {
        /// <summary>hgame.CreatureGenerator.PostBeginPlay: camera, first patrol point by object name, count of base classes.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var cam in AllActors<BaseCam>()) Camera = cam;
            FirstPP = null;
            foreach (var p in AllActors<PatrolPoint>())
                if (p.ObjectName == FirstPatrolPoint_ObjectName) { FirstPP = p; break; }
            int i;
            for (i = 0; i < NUM_BASE_CHARS; i++)
                if (BaseCreatureToSpawn[i] == null) break;
            HowManyBaseCreatures = i;
        }

        /// <summary>hgame.CreatureGenerator.Tick: every fWaitTime seconds age the creatures, pick the next wait, destroy, generate.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            fCurrTime += DeltaTime;
            if (fCurrTime < fWaitTime) return;
            UpdateCreaturesLife(fWaitTime);
            fCurrTime = 0f;
            if (MinDelayInSeconds >= MaxDelayInSeconds) fWaitTime = MinDelayInSeconds;
            else fWaitTime = RandRange(MinDelayInSeconds, MaxDelayInSeconds);
            DestroyCreatures();
            GenerateCreature();
        }

        /// <summary>hgame.CreatureGenerator.OnResolveGameState: out of the GState → hidden, no collision, off.</summary>
        public override void Global_OnResolveGameState()
        {
            if (!bInCurrentGameState)
            {
                bHidden = true;
                SetCollision(false, false, false);
                bOff = true;
            }
        }

        /// <summary>hgame.CreatureGenerator.TooFarFromHarry.</summary>
        public virtual bool TooFarFromHarry(Vector Loc) => (Loc - PlayerHarry.Location).Size() > TooFar;

        /// <summary>hgame.CreatureGenerator.CameraCanSeeYou: near Harry and in front of the camera.</summary>
        public virtual bool CameraCanSeeYou(Vector Loc)
        {
            if (TooFarFromHarry(Loc)) return false;
            return Camera.CameraCanSeeYou(Loc);
        }

        /// <summary>hgame.CreatureGenerator.UpdateCreatureLife.</summary>
        public virtual void UpdateCreatureLife(int Index, float DeltaTime)
        {
            if (Live(Index) != null) Lifes[Index] += DeltaTime;
        }

        /// <summary>hgame.CreatureGenerator.UpdateCreaturesLife.</summary>
        public virtual void UpdateCreaturesLife(float DeltaTime)
        {
            for (int i = 0; i < MAX_CREATURES; i++) UpdateCreatureLife(i, DeltaTime);
        }

        /// <summary>hgame.CreatureGenerator.DestroyCreature: life over and out of sight → destroyed.</summary>
        public virtual void DestroyCreature(int Index)
        {
            var creature = Live(Index);
            if (creature == null) return;
            if (Lifes[Index] < TotalLifes[Index]) return;
            if (CameraCanSeeYou(creature.Location)) return;
            creature.Destroy();
            NumCreatures--;
        }

        /// <summary>hgame.CreatureGenerator.DestroyCreatures.</summary>
        public virtual void DestroyCreatures()
        {
            for (int i = 0; i < MAX_CREATURES; i++) DestroyCreature(i);
        }

        /// <summary>
        /// The slot's creature, None once destroyed: UE1 clears object references to deleted actors (the original's
        /// <c>creature = None</c> after Destroy only clears a local; the array slot reads None afterwards).
        /// </summary>
        HPawn Live(int i)
        {
            var c = Creatures[i];
            if (c != null && c.bDeleteMe) Creatures[i] = c = null;
            return c;
        }

        /// <summary>hgame.CreatureGenerator.GenerateCreature: limits, unseen first point, random base class (not the
        /// previous one), spawn facing the next point, patrol-point walk with the class's speed/anim/bump lines.</summary>
        public virtual void GenerateCreature()
        {
            bool IsSoftRendering = PlayerHarry.IsSoftwareRendering();
            MaxCreatures = IsSoftRendering ? MaxCreaturesOnSlowMachine : MaxCreaturesOnFastMachine;
            if (bOff) return;
            if (TriggerWaitingTime != 0f && !bGenerateCreature) return;
            if (NumCreatures >= MaxCreatures) return;
            if (FirstPP == null) return;
            if (CameraCanSeeYou(FirstPP.Location)) return;
            if (HowManyBaseCreatures == 0) return;
            int I;
            if (HowManyBaseCreatures == 1) I = 0;
            else
            {
                while (true)
                {
                    I = Rand(HowManyBaseCreatures);
                    if (I != PreviousBaseCreatureIndex) { PreviousBaseCreatureIndex = I; break; }
                }
            }
            var next = FirstPP.NextPatrolPoint;
            var rot = next != null ? (next.Location - FirstPP.Location).Rotation() : new Rotator();
            var A = Spawn(BaseCreatureToSpawn[I], null, default, FirstPP.Location, rot) as HPawn;
            if (A == null) return;
            A.DesiredRotation = A.Rotation;
            A.ePatrolType = enumPatrolType.PATROLTYPE_PATROL_POINTS;
            A.firstPatrolPointObjectName = FirstPP.ObjectName;
            if (BaseCreatureGroundSpeed[I] != 0f) A.GroundSpeed = BaseCreatureGroundSpeed[I];
            A.bPlayRunAnim = BaseCreatureAnim[I] == new Name("run");
            if (A is HChar H)
            {
                H.bUseBumpLine = true;
                H.bBumpCaptureHarry = bCaptureHarry;
                H.BumpLineSet = BaseBumpLineSet[I];
            }
            for (int J = 0; J < MAX_CREATURES; J++)
            {
                if (Live(J) == null)
                {
                    Creatures[J] = A;
                    TotalLifes[J] = BaseCreatureLife[I];
                    Lifes[J] = 0f;
                    NumCreatures++;
                    A.GotoState("patrol");
                    return;
                }
            }
        }

        /// <summary>state hgame.CreatureGenerator.TriggerOpenTimed (initial state): a trigger toggles generation, then
        /// ignores triggers for TriggerWaitingTime seconds.</summary>
        public partial class TriggerOpenTimed
        {
            static readonly string[] _labels = { "Start" };
            public override string[] Labels => _labels;

            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("TriggerOpenTimed", "Start");

            public override int Code(Actor a, int pc)
            {
                var self = (CreatureGenerator)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Trigger");
                        self.bGenerateCreature = !self.bGenerateCreature;
                        self.Sleep(self.TriggerWaitingTime);
                        return 1;
                    case 1:
                        self.Enable("Trigger");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
