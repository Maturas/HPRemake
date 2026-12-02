using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    public partial class Harry
    {
        /// <summary>
        /// Hand port of state HarryPotter.Harry.PlayerWalking (extends Engine.PlayerPawn.PlayerWalking; ignores SeePlayer,
        /// HearNoise, Bump — generated). Functions not redeclared here fall back to the PlayerPawn state (HP.Sim).
        /// </summary>
        public new partial class PlayerWalking
        {
            /// <summary>HarryPotter.Harry.PlayerWalking.ZoneChange: water zones switch to swimming.</summary>
            public override void ZoneChange(Actor a, ZoneInfo NewZone)
            {
                var self = (Harry)a;
                if (NewZone != null && NewZone.bWaterZone)
                {
                    self.SetPhysics(EPhysics.PHYS_Swimming);
                    self.GotoState("PlayerSwimming");
                }
            }

            /// <summary>HarryPotter.Harry.PlayerWalking.AnimEnd.</summary>
            public override void AnimEnd(Actor a) => WalkingAnimEnd((Harry)a);

            /// <summary>
            /// The body of HarryPotter.Harry.PlayerWalking.AnimEnd, shared with ChessMode.AnimEnd (identical code in the
            /// original).
            /// </summary>
            internal static void WalkingAnimEnd(Harry self)
            {
                self.bAnimTransition = false;
                self.bJustFired = false;
                self.bJustAltFired = false;

                foreach (var p in self.AllActors<baseArea>())
                {
                    var hid = p as HiddenArea;
                    // hid.actorInBox(Self): None for a non-HiddenArea (accessed none → 0 in the original).
                    if (hid != null && (int)hid.actorInBox(self) == 1)
                    {
                        self.bIsCrouching = true;
                        self.hidden = true;
                        self.stillDistance = hid.stillDistance;
                        self.movingDistance = hid.movingDistance;
                        self.hiddenDistance = self.stillDistance;
                        break;
                    }
                    else
                    {
                        self.bIsCrouching = false;
                        self.hidden = false;
                    }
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

            /// <summary>HarryPotter.Harry.PlayerWalking.Landed: Global.Landed, landing sound, 'land1'.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (Harry)a;
                self.Global_Landed(HitNormal);
                self.PlayLandedSound();
                self.PlayAnim("land1");
            }

            /// <summary>HarryPotter.Harry.PlayerWalking.PlayerTick.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                if (self.bTempKillHarry)
                {
                    self.bTempKillHarry = false;
                    self.KillHarry(true);
                }
                // bUpdatePosition → ClientUpdatePosition: network replay, never set offline.
                self.ProcessFalling(DeltaTime);
                self.PlayerMove(DeltaTime);
                if (self.CarryingActor != null)
                {
                    // The carried actor follows the hand (weaponLoc/weaponRot, computed here: see UpdateHandCoords);
                    // the space key throws (HPConsole.bSpacePressed).
                    self.UpdateHandCoords();
                    self.CarryingActor.SetLocation(self.WeaponLoc);
                    self.CarryingActor.SetRotation(self.WeaponRot);
                    if (self.bSpacePressed)
                    {
                        self.bSpacePressed = false;
                        self.AltFire(0f);
                    }
                }
            }

            /// <summary>HarryPotter.Harry.PlayerWalking.ProcessFalling: time in air and the height where the fall started.</summary>
            public override void ProcessFalling(Harry self, float DeltaTime)
            {
                if (self.Physics == EPhysics.PHYS_Falling)
                {
                    if (self.eLastPhysState != EPhysics.PHYS_Falling) self.fFallingZ = self.Location.Z;
                    self.fTimeInAir += DeltaTime;
                }
                else self.fTimeInAir = 0f;
                self.eLastPhysState = self.Physics;
            }

            /// <summary>HarryPotter.Harry.PlayerWalking.PlayerMove: Harry turns with the keys and only runs forward/back.</summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                // Not the original (modern controls, owner 2026-11-13): strafing + mouse look (Harry.Modern.cs).
                if (self.ModernActive) { self.ModernWalkingMove(DeltaTime); return; }
                Vector X, Y, Z, NewAccel = Vector.Zero;
                EDodgeDir DodgeMove = EDodgeDir.DODGE_None; // never assigned in the original (local default)

                if (self.bReverseInput)
                {
                    self.aForward = Abs(self.aForward * 2f);
                    self.aTurn = -self.aTurn;
                    self.aStrafe = -self.aStrafe;
                }
                self.aForward *= 0.08f;
                if (self.Physics == EPhysics.PHYS_Falling || self.bLockedOnTarget || self.bFixedFaceDirection)
                {
                    self.aStrafe *= 0.08f * 2f;
                    self.aTurn = 0f;
                }
                else
                {
                    self.aStrafe = 0f;
                    self.aTurn *= 0.24f;
                }
                self.aLookUp *= 0f;
                self.aSideMove *= 0.1f;
                if (self.bKeepStationary)
                {
                    self.aForward = 0f;
                    self.aStrafe = 0f;
                }

                if (self.bLockedOnTarget || self.bFixedFaceDirection)
                {
                    if (self.aForward < 0f) self.aForward *= 2f;
                    NewAccel = self.ProcessAccel();
                }
                else
                {
                    GetAxes(self.Rotation, out X, out Y, out Z);
                    if (self.bScreenRelativeMovement && self.Cam != null)
                    {
                        GetAxes(self.Cam.Rotation, out X, out Y, out Z);
                        NewAccel = self.aForward * X + self.aSideMove * Y;
                        if (NewAccel != Vector.Zero) self.ScreenRelativeMovementYaw = ToRotator(NewAccel).Yaw;
                    }
                    else NewAccel = self.aForward * X + self.aStrafe * Y;
                }
                NewAccel.Z = 0f;

                // AnimGroupName and Speed2D are computed but unused in the original.
                Rotator OldRotation = self.Rotation;
                if (!(self.bLockedOnTarget || self.bFixedFaceDirection)) self.UpdateRotation(DeltaTime, 1f);
                self.ProcessMove(DeltaTime, NewAccel, DodgeMove, OldRotation - self.Rotation);
            }

            /// <summary>HarryPotter.Harry.PlayerWalking.ProcessMove.</summary>
            public override void ProcessMove(PlayerPawn p, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
                => WalkingProcessMove((Harry)p, DeltaTime, NewAccel, DeltaRot);

            /// <summary>
            /// The body of HarryPotter.Harry.PlayerWalking.ProcessMove, shared with ChessMode.ProcessMove (identical code
            /// in the original).
            /// </summary>
            internal static void WalkingProcessMove(Harry self, float DeltaTime, Vector NewAccel, Rotator DeltaRot)
            {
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

            /// <summary>HarryPotter.Harry.PlayerWalking.BeginState.</summary>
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
                self.Cam = self.FirstCameraFor();   // first BaseCam; co-op: the Harry's own (see FirstCameraFor)
            }

            /// <summary>HarryPotter.Harry.PlayerWalking.EndState.</summary>
            public override void EndState(Actor a)
            {
                var self = (Harry)a;
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
            }
        }
    }
}
