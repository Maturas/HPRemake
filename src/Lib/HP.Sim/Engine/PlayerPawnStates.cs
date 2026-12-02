namespace HP.Sim.Engine
{
    public partial class PlayerPawn
    {
        /// <summary>Engine.PlayerPawn auto state InvalidState: PlayerTick → PlayerMove (which only replicates on clients).</summary>
        [State(Auto = true)]
        public class InvalidState : PlayerPawnState
        {
            public override void PlayerTick(PlayerPawn self, float DeltaTime) => self.PlayerMove(DeltaTime);
            public override void PlayerMove(PlayerPawn self, float DeltaTime) { }
        }

        /// <summary>
        /// Engine.PlayerPawn state Dying (extends Engine.Pawn's Dying; the parts a single-player HP1 game reaches): on entry
        /// the player is hidden at once (Pawn.Dying.Timer: HidePlayer) and frozen for a second (bFrozen, SetTimer 1.0);
        /// Timer unfreezes it. Its Fire/AltFire (standalone: ShowLoadMenu once unfrozen) are dispatched by the game's
        /// input code (HP.Game.HP1 baseHarry.ReadInput), as HP.Sim's PlayerPawn has no Fire exec. Not modelled: view
        /// (FindGoodView, bBehindView, eye height), the saved network moves, ServerReStartPlayer (multiplayer).
        /// </summary>
        [State]
        public class Dying : PlayerPawnState
        {
            /// <summary>Engine.PlayerPawn.Dying.BeginState.</summary>
            public override void BeginState(Actor a)
            {
                var self = (PlayerPawn)a;
                self.bFrozen = true;
                self.bPressedJump = false;
                if (self.Role == ENetRole.ROLE_Authority && !self.bHidden && Super is ActorState s) s.Timer(self);   // Super.Timer(): Pawn.Dying's
                self.SetTimer(1.0f, false);
            }

            /// <summary>Engine.PlayerPawn.Dying.Timer: unfreeze.</summary>
            public override void Timer(Actor a)
            {
                var self = (PlayerPawn)a;
                self.bFrozen = false;
                self.bShowScores = true;
                self.bPressedJump = false;
            }

            /// <summary>Engine.PlayerPawn.Dying.TakeDamage: only while visible (then Pawn.Dying's).</summary>
            public override void TakeDamage(Actor a, int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
            {
                if (!a.bHidden && Super is ActorState s) s.TakeDamage(a, Damage, instigatedBy, hitlocation, momentum, damageType);
            }
        }

        /// <summary>
        /// Engine.PlayerPawn state PlayerWalking (PlayerPawn.uc:3382), ignores SeePlayer, HearNoise, Bump.
        /// FeignDeath/swimming transitions are kept only where they touch movement.
        /// </summary>
        [State]
        public class PlayerWalking : PlayerPawnState
        {
            // ignores Bump
            public override void Bump(Actor self, Actor Other) { }

            /// <summary>PlayerWalking.ZoneChange: water zones switch to swimming physics.</summary>
            public override void ZoneChange(Actor a, ZoneInfo NewZone)
            {
                var self = (PlayerPawn)a;
                if (NewZone != null && NewZone.bWaterZone)
                {
                    self.SetPhysics(EPhysics.PHYS_Swimming);
                    self.GotoState("PlayerSwimming");
                }
            }

            /// <summary>PlayerWalking.AnimEnd.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (PlayerPawn)a;
                self.bAnimTransition = false;
                if (self.Physics == EPhysics.PHYS_Walking)
                {
                    if (self.bIsCrouching)
                    {
                        if (!self.bIsTurning && (self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y) < 1000f) self.PlayDuck();
                        else self.PlayCrawling();
                    }
                    else
                    {
                        Name g = self.GetAnimGroup(self.AnimSequence);
                        if ((self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y) < 1000f)
                        {
                            if (g == "Waiting") self.PlayWaiting();
                            else { self.bAnimTransition = true; self.TweenToWaiting(0.2f); }
                        }
                        else if (self.bIsWalking)
                        {
                            if (g == "Waiting" || g == "Landing" || g == "Gesture" || g == "TakeHit") { self.TweenToWalking(0.1f); self.bAnimTransition = true; }
                            else self.PlayWalking();
                        }
                        else
                        {
                            if (g == "Waiting" || g == "Landing" || g == "Gesture" || g == "TakeHit") { self.bAnimTransition = true; self.TweenToRunning(0.1f); }
                            else self.PlayRunning();
                        }
                    }
                }
                else self.PlayInAir();
            }

            /// <summary>PlayerWalking.Landed: Global.Landed, then dodge bookkeeping.</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (PlayerPawn)a;
                self.Global_Landed(HitNormal);
                if (self.DodgeDir == EDodgeDir.DODGE_Active)
                {
                    self.DodgeDir = EDodgeDir.DODGE_Done;
                    self.DodgeClickTimer = 0f;
                    self.Velocity = self.Velocity * 0.1f;
                }
                else self.DodgeDir = EDodgeDir.DODGE_None;
            }

            /// <summary>PlayerWalking.Dodge.</summary>
            public override void Dodge(PlayerPawn self, EDodgeDir DodgeMove)
            {
                if (self.bIsCrouching || self.Physics != EPhysics.PHYS_Walking) return;
                var c = Coords.FromRotation(self.Rotation);
                Vector X = c.XAxis, Y = c.YAxis;
                if (DodgeMove == EDodgeDir.DODGE_Forward) self.Velocity = 1.5f * self.GroundSpeed * X + Vector.Dot(self.Velocity, Y) * Y;
                else if (DodgeMove == EDodgeDir.DODGE_Back) self.Velocity = -1.5f * self.GroundSpeed * X + Vector.Dot(self.Velocity, Y) * Y;
                else if (DodgeMove == EDodgeDir.DODGE_Left) self.Velocity = 1.5f * self.GroundSpeed * Y + Vector.Dot(self.Velocity, X) * X;
                else if (DodgeMove == EDodgeDir.DODGE_Right) self.Velocity = -1.5f * self.GroundSpeed * Y + Vector.Dot(self.Velocity, X) * X;
                self.Velocity.Z = 160f;
                self.PlayOwnedSound(self.JumpSound, 5, 1f, true, 800f, 1f);
                self.PlayDodge(DodgeMove);
                self.DodgeDir = EDodgeDir.DODGE_Active;
                self.SetPhysics(EPhysics.PHYS_Falling);
            }

            /// <summary>PlayerWalking.ProcessMove.</summary>
            public override void ProcessMove(PlayerPawn self, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
            {
                var OldAccel = self.Acceleration;
                self.Acceleration = NewAccel;
                self.bIsTurning = System.Math.Abs(DeltaRot.Yaw / DeltaTime) > 5000f;
                if (DodgeMove == EDodgeDir.DODGE_Active && self.Physics == EPhysics.PHYS_Falling) self.DodgeDir = EDodgeDir.DODGE_Active;
                else if (DodgeMove != EDodgeDir.DODGE_None && DodgeMove < EDodgeDir.DODGE_Active) self.Dodge(DodgeMove);

                if (self.bPressedJump) self.DoJump();
                if (self.Physics == EPhysics.PHYS_Walking && self.GetAnimGroup(self.AnimSequence) != "Dodge")
                {
                    if (!self.bIsCrouching)
                    {
                        if (self.bDuck != 0) { self.bIsCrouching = true; self.PlayDuck(); }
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
                                Name g = self.GetAnimGroup(self.AnimSequence);
                                if (g == "Waiting" || g == "Gesture" || g == "TakeHit") { self.bAnimTransition = true; self.TweenToRunning(0.1f); }
                            }
                            else if ((self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y < 1000f) && self.GetAnimGroup(self.AnimSequence) != "Gesture")
                            {
                                if (self.GetAnimGroup(self.AnimSequence) == "Waiting")
                                {
                                    if (self.bIsTurning && self.AnimFrame >= 0f) { self.bAnimTransition = true; self.PlayTurning(); }
                                }
                                else if (!self.bIsTurning) { self.bAnimTransition = true; self.TweenToWaiting(0.2f); }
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

            /// <summary>PlayerWalking.PlayerTick: PlayerMove(DeltaTime).</summary>
            public override void PlayerTick(PlayerPawn self, float DeltaTime) => self.PlayerMove(DeltaTime);

            /// <summary>PlayerWalking.PlayerMove (PlayerPawn.uc:3587).</summary>
            public override void PlayerMove(PlayerPawn self, float DeltaTime)
            {
                var c = Coords.FromRotation(self.Rotation);
                Vector X = c.XAxis, Y = c.YAxis;
                self.aForward *= 0.4f;
                self.aStrafe *= 0.4f;
                self.aLookUp *= 0.24f;
                self.aTurn *= 0.24f;

                var NewAccel = self.aForward * X + self.aStrafe * Y;
                NewAccel.Z = 0f;
                EDodgeDir DodgeMove = self.DodgeDir == EDodgeDir.DODGE_Active ? EDodgeDir.DODGE_Active : EDodgeDir.DODGE_None;
                if (self.DodgeClickTime > 0f)
                {
                    if (self.DodgeDir < EDodgeDir.DODGE_Active)
                    {
                        var OldDodge = self.DodgeDir;
                        self.DodgeDir = EDodgeDir.DODGE_None;
                        if (self.bEdgeForward && self.bWasForward) self.DodgeDir = EDodgeDir.DODGE_Forward;
                        if (self.bEdgeBack && self.bWasBack) self.DodgeDir = EDodgeDir.DODGE_Back;
                        if (self.bEdgeLeft && self.bWasLeft) self.DodgeDir = EDodgeDir.DODGE_Left;
                        if (self.bEdgeRight && self.bWasRight) self.DodgeDir = EDodgeDir.DODGE_Right;
                        if (self.DodgeDir == EDodgeDir.DODGE_None) self.DodgeDir = OldDodge;
                        else if (self.DodgeDir != OldDodge) self.DodgeClickTimer = self.DodgeClickTime + 0.5f * DeltaTime;
                        else DodgeMove = self.DodgeDir;
                    }
                    if (self.DodgeDir == EDodgeDir.DODGE_Done)
                    {
                        self.DodgeClickTimer -= DeltaTime;
                        if (self.DodgeClickTimer < -0.35f) { self.DodgeDir = EDodgeDir.DODGE_None; self.DodgeClickTimer = self.DodgeClickTime; }
                    }
                    else if (self.DodgeDir != EDodgeDir.DODGE_None && self.DodgeDir != EDodgeDir.DODGE_Active)
                    {
                        self.DodgeClickTimer -= DeltaTime;
                        if (self.DodgeClickTimer < 0f) { self.DodgeDir = EDodgeDir.DODGE_None; self.DodgeClickTimer = self.DodgeClickTime; }
                    }
                }

                Name AnimGroupName = self.GetAnimGroup(self.AnimSequence);
                if (self.Physics == EPhysics.PHYS_Walking && AnimGroupName != "Dodge")
                {
                    if (!self.bKeyboardLook && self.bLook == 0)
                    {
                        if (self.bLookUpStairs) { /* FindStairRotation not ported (bLookUpStairs is false in HP1) */ }
                        else if (self.bCenterView)
                        {
                            self.ViewRotation.Pitch = self.ViewRotation.Pitch & 65535;
                            if (self.ViewRotation.Pitch > 32768) self.ViewRotation.Pitch -= 65536;
                            self.ViewRotation.Pitch = UMath.Ftol(self.ViewRotation.Pitch * (1f - 12f * UMath.FMin(0.0833f, DeltaTime)));
                            if (System.Math.Abs(self.ViewRotation.Pitch) < 1000) self.ViewRotation.Pitch = 0;
                        }
                    }
                    float Speed2D = UMath.Sqrt(self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y);
                    if (!self.bShowMenu) self.CheckBob(DeltaTime, Speed2D, Y);
                }
                else if (!self.bShowMenu)
                {
                    self.bobtime = 0f;
                    self.WalkBob = self.WalkBob * (1f - UMath.FMin(1f, 8f * DeltaTime));
                }

                var OldRotation = self.Rotation;
                self.UpdateRotation(DeltaTime, 1f);
                bool bSaveJump;
                if (self.bPressedJump && AnimGroupName == "Dodge") { bSaveJump = true; self.bPressedJump = false; }
                else bSaveJump = false;
                self.ProcessMove(DeltaTime, NewAccel, DodgeMove, OldRotation - self.Rotation);
                self.bPressedJump = bSaveJump;
            }

            public override void BeginState(Actor a)
            {
                var self = (PlayerPawn)a;
                self.WalkBob = Vector.Zero;
                self.DodgeDir = EDodgeDir.DODGE_None;
                self.bIsCrouching = false;
                self.bIsTurning = false;
                self.bPressedJump = false;
                if (self.Physics != EPhysics.PHYS_Falling) self.SetPhysics(EPhysics.PHYS_Walking);
                if (!self.IsAnimating()) self.PlayWaiting();
            }

            public override void EndState(Actor a)
            {
                var self = (PlayerPawn)a;
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
            }
        }
    }
}
