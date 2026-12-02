using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    // Hand port of Harry's ledge climb: event Mount (Harry.cs) → FallingMount (caught in the air) → Mounting (turn to
    // the ledge, pick the climb animation) → MountFinish (play it with RootBone 'move', add MountDelta, back to walking).
    // The climb animations move Harry through their root bone (USkeletalMesh::GetRootMovement); see
    // root motion is HP.Sim Actor.ApplyRootMotion (docs/specs/hp1-harry-port.md §2).
    public partial class Harry
    {
        /// <summary>state HarryPotter.Harry.FallingMount: fall until the catch height 82 below the ledge.</summary>
        public partial class FallingMount
        {
            /// <summary>HarryPotter.Harry.FallingMount.PlayerTick.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                self.Global_PlayerTick(DeltaTime);
                // Adjust destination by player and base movement.
                self.Destination.X += self.Location.X - self.OldLocation.X;
                self.Destination.Y += self.Location.Y - self.OldLocation.Y;
                if (self.MountBase is Mover) self.Destination += self.MountBase.Location - self.MountBase.OldLocation;
                // Wait till we fall to the catch point, then move to the exact height.
                if (self.Location.Z <= self.Destination.Z - 82f)
                {
                    self.Move(Vec(0f, 0f, self.Destination.Z - 82f - self.Location.Z));
                    self.GotoState("Mounting");
                }
            }

            /// <summary>HarryPotter.Harry.FallingMount.Mount: update the destination.</summary>
            public override void Mount(Pawn p, Vector Delta)
            {
                var self = (Harry)p;
                self.Destination = self.Location + Delta;
                self.MountBase = self.Base;
            }

            /// <summary>HarryPotter.Harry.FallingMount.Landed.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (Harry)a;
                self.PlaySound("HPSounds.HAR_emotes.landing5", Hp1Slot.Interact, 1f, false, 1000f, 0.9f);
                self.GotoState("Mounting");
            }

            /// <summary>HarryPotter.Harry.FallingMount.BeginState: tween towards climb96end.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Harry)a;
                self.DebugState();
                self.PlayAnim("climb96end", 0f, 0.5f, EAnimType.AT_Replace, "move");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.Harry.FallingMount state code: Begin: TurnTo(Destination at the current height).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                switch (pc)
                {
                    case 0: self.TurnTo(Vec(self.Destination.X, self.Destination.Y, self.Location.Z)); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.Harry.Mounting (ignores Mount, AltFire — generated).</summary>
        public partial class Mounting
        {
            /// <summary>HarryPotter.Harry.Mounting.ProcessMove: ignore acceleration.</summary>
            public override void ProcessMove(PlayerPawn self, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
                => self.Global_ProcessMove(DeltaTime, Vector.Zero, DodgeMove, DeltaRot);

            /// <summary>HarryPotter.Harry.Mounting.BeginState: physics off for the climb, keep the ledge as base.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Harry)a;
                self.DebugState();
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                self.SetPhysics(EPhysics.PHYS_Projectile);
                self.SetBase(self.MountBase);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.Harry.Mounting state code: finish turning, choose the climb by height, go to MountFinish.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                switch (pc)
                {
                    case 0:
                        self.TurnTo(Vec(self.Destination.X, self.Destination.Y, self.Location.Z));
                        return 1;
                    case 1:
                        self.MountDelta = self.Destination - self.Location;
                        // Subtract the animation's own movement.
                        self.MountDelta -= Rot(new Vector(30f, 0f, 0f), self.Rotation);
                        if (self.bFallingMount)
                        {
                            self.MountDelta.Z -= 82f;
                            self.PlayAnim("climb96end", 1f, -1f, EAnimType.AT_Replace, "move");
                            self.PlaySound("HPSounds.HAR_emotes.pull_up3", Volume: 0.5f);
                        }
                        else if (self.MountDelta.Z < 48f)
                        {
                            self.MountDelta.Z -= 32f;
                            self.PlayAnim("climb32", 1f, -1f, EAnimType.AT_Replace, "move");
                            self.PlaySound("HPSounds.HAR_emotes.EmotiveHarry5_b_pullup6", Volume: 0.5f);
                        }
                        else if (self.MountDelta.Z < 80f)
                        {
                            self.MountDelta.Z -= 64f;
                            self.PlayAnim("climb64", 1f, -1f, EAnimType.AT_Replace, "move");
                            self.PlaySound("HPSounds.HAR_emotes.EmotiveHarry5_a_pullup5", Volume: 0.5f);
                        }
                        else
                        {
                            self.MountDelta.Z -= 96f;
                            self.PlayAnim("climb96start", 1f, -1f, EAnimType.AT_Replace, "move");
                        }
                        self.GotoState("MountFinish");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.Harry.MountFinish (ignores Mount, AltFire — generated).</summary>
        public partial class MountFinish
        {
            /// <summary>HarryPotter.Harry.MountFinish.ProcessMove: ignore acceleration.</summary>
            public override void ProcessMove(PlayerPawn self, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
                => self.Global_ProcessMove(DeltaTime, Vector.Zero, DodgeMove, DeltaRot);

            /// <summary>HarryPotter.Harry.MountFinish.PlayerTick: add the mount offset proportionally to the animation.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                Vector v = self.MountDelta * DeltaTime * self.AnimRate;
                self.Move(v);
                self.ViewRotation = self.Rotation;
                self.Global_PlayerTick(DeltaTime);
            }

            /// <summary>HarryPotter.Harry.MountFinish.BeginState: half-size collision while climbing.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Harry)a;
                self.DebugState();
                self.SetCollisionSize(self.CollisionRadius * 0.5f, self.CollisionHeight * 0.5f, self.CollisionHeight * 0.5f);
                self.PrePivot.Z -= self.CollisionHeight;
            }

            /// <summary>HarryPotter.Harry.MountFinish.EndState: restore the collision size.</summary>
            public override void EndState(Actor a)
            {
                var self = (Harry)a;
                self.PrePivot.Z += self.CollisionHeight;
                self.SetCollisionSize(self.CollisionRadius * 2f, self.CollisionHeight * 2f, 0f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.Harry.MountFinish state code: (climb96start → climb96end), finish, walk.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                switch (pc)
                {
                    case 0:
                        if (self.AnimSequence == "climb96start")
                        {
                            // Split the delta movement in two.
                            self.MountDelta *= 0.5f;
                            self.FinishAnim();
                            return 1;
                        }
                        goto case 2;
                    case 1:
                        self.PlayAnim("climb96end", 1f, -1f, EAnimType.AT_Replace, "move");
                        self.PlaySound("HPSounds.HAR_emotes.EmotiveHarry5_a_pullup5", Volume: 0.5f);
                        goto case 2;
                    case 2:
                        self.FinishAnim();
                        return 3;
                    case 3:
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        // Idle anim in case nothing is happening.
                        self.PlayAnim("breath");
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
