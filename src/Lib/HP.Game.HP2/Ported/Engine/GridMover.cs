using HP.Sim;

using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.GridMover (Engine.u bytecode; work/hp2/src/Engine/GridMover.uc, defaults
    /// work/hp2/defaults/Engine/GridMover.txt): the Flipendo push blocks (L24 — without this class the 24 placed GridMovers
    /// of HP2 fell back to a plain Mover and never moved). Bumped by a relevant actor (bProjTarget: a projectile whose
    /// IsRelevantToMover, i.e. Flipendo/Spongify) it moves MoveIncrement along the dominant horizontal axis away from the
    /// bumper; the omni-grid variant moves straight away from the bumper, snapped to OmniGridSize. HP2 adds over HP1:
    /// eVulnerableToSpell Flipendo (the spell cursor locks on), the Tick that ends the move as soon as the interpolation
    /// stops (a blocked move), and the omni continuation (state ContinueMove / NextMove / GetNewLocation).
    /// </summary>
    public partial class GridMover : Mover
    {
        public float MoveIncrement;
        public float OmniGridSize;
        public bool bOmniGridMover;
        public bool bDoingInterpolation;
        public bool bContinueMove;
        public float NewMoveIncrement;
        public Vector NewStartPosition;
        public Vector SavedNormal;

        public GridMover()
        {
            MoveIncrement = 64.0f;                              // Engine.GridMover.default.MoveIncrement
            OmniGridSize = 2.0f;                                // Engine.GridMover.default.OmniGridSize
            StayOpenTime = 0.0f;                                // Engine.GridMover.default.StayOpenTime
            InitialState = "BumpMove";                          // Engine.GridMover.default.InitialState
            eVulnerableToSpell = ESpellType.SPELL_Flipendo;     // Engine.GridMover.default.eVulnerableToSpell
            CollisionRadius = 55.0f;                            // Engine.GridMover.default.CollisionRadius
            CollisionHeight = 48.0f;                            // Engine.GridMover.default.CollisionHeight
            bCollideWorld = true;                               // Engine.GridMover.default.bCollideWorld
            bProjTarget = true;                                 // Engine.GridMover.default.bProjTarget
        }

        static bool VectorIsZero(Vector V) => V.X == 0f && V.Y == 0f && V.Z == 0f;

        /// <summary>
        /// Engine.GridMover.Tick: a move whose interpolation has stopped (reached or blocked) goes to BumpMove.DoneMoving;
        /// an omni mover stopped with a hit normal continues along it. Not the original (L24): HP.Sim's moving-brush
        /// physics does not record the mover's HitNormal (a native write in the original), so the omni continuation never
        /// starts here; no shipped HP2 map sets bOmniGridMover (work/hp2/levels/*_actors.csv).
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bDoingInterpolation && !bInterpolating)
            {
                if (bOmniGridMover && !VectorIsZero(HitNormal))
                {
                    SavedNormal = HitNormal;
                    HitNormal = Vector.Zero;
                    bContinueMove = true;
                }
                GotoState("BumpMove", "DoneMoving");
            }
        }

        /// <summary>Engine.GridMover.myRound: float → int conversion (truncation, as the script's int cast).</summary>
        static int myRound(float F) => (int)F;

        /// <summary>Engine.GridMover.GetNewLocation: the slide along the wall of the omni continuation (rest length kept).</summary>
        public Vector GetNewLocation(Vector OldLoc, Vector HitLoc, Vector N)
        {
            Vector W = default;
            var V = OldLoc - HitLoc;
            V.Z = 0f;
            float lv = 0f, T = 0f;
            if (VectorIsZero(V))
            {
                W.X = NewMoveIncrement * N.X;
                W.Y = NewMoveIncrement * N.Y;
                W.Z = 0f;
            }
            else
            {
                float lv2 = V.X * V.X + V.Y * V.Y;
                lv = (float)System.Math.Sqrt(lv2);
                T = (float)System.Math.Sqrt(NewMoveIncrement * NewMoveIncrement / lv2 - 1);
                NewMoveIncrement -= lv;
                V.X /= lv;
                V.Y /= lv;
                float vn = N.X * V.X + N.Y * V.Y;
                W.Z = 0f;
                if (N.Y != 0f)
                {
                    float c1 = vn / N.Y, c2 = N.X / N.Y;
                    float A = 1f + c2 * c2, B = c1 * c2, C = c1 * c1 - 1f;
                    float D = (float)System.Math.Sqrt(B * B - A * C);
                    float x1 = (B + D) / A, x2 = (B - D) / A;
                    W.X = Abs(V.X - x1) < 0.01f ? x2 : x1;
                    W.Y = (vn - W.X * N.X) / N.Y;
                }
                else
                {
                    W.X = vn / N.X;
                    W.Y = (float)System.Math.Sqrt(1f - W.X * W.X);
                    if (V.Y > 0f) W.Y = -W.Y;
                }
            }
            W.X = W.X * lv * T;
            W.Y = W.Y * lv * T;
            return W;
        }

        /// <summary>Engine.GridMover.NextMove: the omni continuation's next key (the original's two debug Log lines dropped).</summary>
        public void NextMove()
        {
            var W = GetNewLocation(NewStartPosition, Location, SavedNormal);
            KeyPos[1] = Location - BasePos;
            NewStartPosition = Location;
            KeyPos[1].X += W.X;
            KeyPos[1].Y += W.Y;
            Disable("Bump");
            bDoingInterpolation = true;
            DoOpen();
        }

        /// <summary>state() Engine.GridMover.BumpMove.</summary>
        [State]
        public class BumpMove : ActorState
        {
            /// <summary>Engine.GridMover.BumpMove.Bump: Super.Bump (Mover's events), then the move key away from the bumper.</summary>
            public override void Bump(Actor a, Actor Other)
            {
                var self = (GridMover)a;
                self.Global_Bump(Other);
                if (!self.IsRelevant(Other)) return;
                self.SavedTrigger = Other;
                self.Instigator = Other as Pawn;
                self.KeyPos[1] = self.Location - self.BasePos;
                self.NewStartPosition = self.Location;
                self.NewMoveIncrement = self.MoveIncrement;
                var Offset = Other.Location - self.Location;
                float Length = (float)System.Math.Sqrt(Offset.X * Offset.X + Offset.Y * Offset.Y);
                if (Length > 1f)
                {
                    if (!self.bOmniGridMover)
                    {
                        if (Abs(Offset.X) > Abs(Offset.Y))
                        {
                            if (Offset.X > 0f) self.KeyPos[1].X -= self.MoveIncrement;
                            else self.KeyPos[1].X += self.MoveIncrement;
                        }
                        else if (Offset.Y > 0f) self.KeyPos[1].Y -= self.MoveIncrement;
                        else self.KeyPos[1].Y += self.MoveIncrement;
                    }
                    else
                    {
                        self.KeyPos[1].X -= Offset.X * self.MoveIncrement / Length;
                        self.KeyPos[1].Y -= Offset.Y * self.MoveIncrement / Length;
                        self.KeyPos[1].X = self.OmniGridSize * myRound(self.KeyPos[1].X / self.OmniGridSize);
                        self.KeyPos[1].Y = self.OmniGridSize * myRound(self.KeyPos[1].Y / self.OmniGridSize);
                    }
                }
                self.GotoState("BumpMove", "Move");
            }

            static readonly string[] _labels = { "Move", "DoneMoving" };
            public override string[] Labels => _labels;

            /// <summary>
            /// BumpMove code. Move: no bumps, interpolating, optional delay, open to key 1, wait. DoneMoving: the ambient
            /// sound off, FinishedOpening (Event), key 0 again (the new position is the base), StayOpenTime, once-only stop,
            /// bumps again, the omni continuation.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (GridMover)a;
                switch (pc)
                {
                    case 0:
                        self.Disable("Bump");
                        self.bDoingInterpolation = true;
                        if (self.DelayTime > 0f) { self.bDelaying = true; self.Sleep(self.DelayTime); return 100; }
                        goto case 100;
                    case 100: self.DoOpen(); self.FinishInterpolation(); return 1;
                    case 1:
                        self.bDoingInterpolation = false;
                        self.StopSound(self.MoveAmbientSound, SoundSlot.Misc);
                        self.FinishedOpening();
                        return 102;
                    case 102:
                        self.KeyNum = 0; self.PrevKeyNum = 0;
                        self.Sleep(self.StayOpenTime); return 103;
                    case 103:
                        if (self.bTriggerOnceOnly) { self.GotoState(Name.None); return Stop; }
                        self.Enable("Bump");
                        if (self.bContinueMove)
                        {
                            self.bContinueMove = false;
                            self.GotoState("ContinueMove");
                        }
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Engine.GridMover.ContinueMove: NextMove, wait for the interpolation.</summary>
        [State]
        public class ContinueMove : ActorState
        {
            public override int Code(Actor a, int pc)
            {
                var self = (GridMover)a;
                switch (pc)
                {
                    case 0: self.NextMove(); self.FinishInterpolation(); return 1;
                }
                return Stop;
            }
        }
    }
}
