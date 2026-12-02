using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// Hand port of state HarryPotter.Harry.harryfrozen (ignores SeePlayer, HearNoise, Bump — generated) (M4.4: the
        /// sneak levels' caught sequence freezes Harry here): Harry keeps his walking animations and may turn, but the
        /// movement input never accelerates him (PlayerMove zeroes the horizontal acceleration).
        /// </summary>
        public partial class harryfrozen
        {
            /// <summary>HarryPotter.Harry.harryfrozen.AltFire: nothing (no casting while frozen).</summary>
            public override void AltFire(baseHarry self, float F) { }

            /// <summary>HarryPotter.Harry.harryfrozen.ZoneChange: water zones switch to swimming.</summary>
            public override void ZoneChange(Actor a, ZoneInfo NewZone)
            {
                var self = (Harry)a;
                if (NewZone != null && NewZone.bWaterZone)
                {
                    self.SetPhysics(EPhysics.PHYS_Swimming);
                    self.GotoState("PlayerSwimming");
                }
            }

            /// <summary>HarryPotter.Harry.harryfrozen.AnimEnd: the same body as PlayerWalking.AnimEnd.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (Harry)a;
                self.bAnimTransition = false;
                self.bJustFired = false;
                self.bJustAltFired = false;
                foreach (var p in self.AllActors<baseArea>())
                {
                    var hid = p as HiddenArea;
                    if (hid != null && (int)hid.actorInBox(self) == 1)
                    {
                        self.bIsCrouching = true;
                        self.hidden = true;
                        self.stillDistance = hid.stillDistance;
                        self.movingDistance = hid.movingDistance;
                        self.hiddenDistance = self.stillDistance;
                        break;
                    }
                    self.bIsCrouching = false;
                    self.hidden = false;
                }
                if (self.Physics == EPhysics.PHYS_Walking)
                {
                    if (self.bIsCrouching)
                    {
                        if (!self.bIsTurning && (self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y) < 1000f) self.PlayDuck();
                        else self.PlayCrawling();
                    }
                    else
                    {
                        Name MyAnimGroup = self.GetAnimGroup(self.AnimSequence);
                        if ((self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y) < 1000f)
                        {
                            if (MyAnimGroup == "Waiting") self.PlayWaiting();
                            else
                            {
                                self.bAnimTransition = true;
                                self.TweenToWaiting(0.2f);
                            }
                        }
                        else if (self.bIsWalking)
                        {
                            if (MyAnimGroup == "Waiting" || MyAnimGroup == "Landing")
                            {
                                self.TweenToWalking(0.1f);
                                self.bAnimTransition = true;
                            }
                            else self.PlayWalking();
                        }
                        else
                        {
                            if (MyAnimGroup == "Waiting" || MyAnimGroup == "Landing")
                            {
                                self.bAnimTransition = true;
                                self.TweenToRunning(0.1f);
                            }
                            else self.PlayRunning();
                        }
                    }
                }
                else self.PlayInAir();
            }

            /// <summary>HarryPotter.Harry.harryfrozen.Landed: the landing sound, then Global.Landed.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (Harry)a;
                self.ClientMessage("landed");
                self.PlayLandedSound();
                self.Global_Landed(HitNormal);
            }

            /// <summary>HarryPotter.Harry.harryfrozen.ProcessMove: the PlayerWalking body (jump, duck, run/wait tweens).</summary>
            public override void ProcessMove(PlayerPawn p, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
            {
                var self = (Harry)p;
                Vector OldAccel = self.Acceleration;
                self.Acceleration = NewAccel;
                self.bIsTurning = Abs(DeltaRot.Yaw / DeltaTime) > 5000f;
                if (self.bJustAltFired || self.bJustFired)
                {
                    self.Velocity = Vector.Zero;
                    return;
                }
                if (self.bPressedJump)
                {
                    self.DoJump();
                    self.bPressedJump = false;
                }
                if (self.Physics == EPhysics.PHYS_Walking)
                {
                    if (!self.bIsCrouching)
                    {
                        if (self.bDuck != 0)
                        {
                            self.bIsCrouching = true;
                            self.PlayDuck();
                        }
                    }
                    else if (self.bDuck == 0)
                    {
                        OldAccel = Vector.Zero;
                        self.bIsCrouching = false;
                        self.TweenToRunning(0.1f);
                    }
                    if (!self.bIsCrouching)
                    {
                        if ((!self.bAnimTransition || self.AnimFrame > 0f) && self.GetAnimGroup(self.AnimSequence) != "Landing")
                        {
                            if (self.Acceleration != Vector.Zero)
                            {
                                if (self.GetAnimGroup(self.AnimSequence) == "Waiting")
                                {
                                    self.bAnimTransition = true;
                                    self.TweenToRunning(0.1f);
                                }
                            }
                            else if (self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y < 1000f)
                            {
                                if (!self.bIsTurning && self.GetAnimGroup(self.AnimSequence) != "Waiting")
                                {
                                    self.bAnimTransition = true;
                                    self.TweenToWaiting(0.2f);
                                }
                            }
                        }
                    }
                    else
                    {
                        if (OldAccel == Vector.Zero && self.Acceleration != Vector.Zero) self.PlayCrawling();
                        else if (!self.bIsTurning && self.Acceleration == Vector.Zero && self.AnimFrame > 0.1f) self.PlayDuck();
                    }
                }
            }

            /// <summary>HarryPotter.Harry.harryfrozen.PlayerTick: PlayerMove (network position updates not modelled).</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime) => p.PlayerMove(DeltaTime);

            /// <summary>
            /// HarryPotter.Harry.harryfrozen.PlayerMove: the axes are scaled as when walking, but the acceleration's X and Y
            /// are cleared (Harry cannot move); he still turns (UpdateRotation).
            /// </summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                GetAxes(self.Rotation, out var X, out var Y, out _);
                self.aForward *= 0.08f;
                self.aStrafe *= 0.4f;
                self.aLookUp *= 0f;
                self.aTurn *= 0.24f;
                Vector NewAccel = self.aForward * X + self.aStrafe * Y;
                NewAccel.X = 0f;
                NewAccel.Y = 0f;
                NewAccel.Z = 0f;
                // AnimGroupName and Speed2D are computed but unused in the original.
                Rotator OldRotation = self.Rotation;
                self.UpdateRotation(DeltaTime, 1f);
                self.ProcessMove(DeltaTime, NewAccel, EDodgeDir.DODGE_None, OldRotation - self.Rotation);
            }

            /// <summary>HarryPotter.Harry.harryfrozen.BeginState: as PlayerWalking's (no camera look-up).</summary>
            public override void BeginState(Actor a)
            {
                var self = (Harry)a;
                self.DebugState();
                // Mesh == None → SetMesh(): content selection, not needed (Harry always has his mesh).
                self.WalkBob = Vector.Zero;
                self.DodgeDir = EDodgeDir.DODGE_None;
                self.bIsCrouching = false;
                self.bIsTurning = false;
                self.bPressedJump = false;
                if (self.Physics != EPhysics.PHYS_Falling) self.SetPhysics(EPhysics.PHYS_Walking);
                if (!self.IsAnimating()) self.PlayWaiting();
            }

            /// <summary>HarryPotter.Harry.harryfrozen.EndState.</summary>
            public override void EndState(Actor a)
            {
                var self = (Harry)a;
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
            }
        }
    }
}
