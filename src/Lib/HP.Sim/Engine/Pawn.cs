using System;
namespace HP.Sim.Engine
{
    /// <summary>
    /// Engine.Pawn (HP1 work/hp1/src/Engine/Pawn.uc): the movement-relevant variables and functions; AI, inventory and
    /// damage logic are left to generated ports. Native APawn physics is in Physics/PawnPhysics.cs.
    /// </summary>
    public partial class Pawn : Actor
    {
        // Pawn.uc bools (bitfield at +0x25c in this order: bit 1 bIsPlayer, 4 bIsWalking, 5 bHitSlopedWall, 12 bCanJump,
        // 15 bCanFly, 20 bFromWall, 22 bAvoidLedges, 23 bStopAtLedges; +0x260 bit 0 bViewTarget).
        public bool bBehindView;
        public bool bIsPlayer;
        public bool bJustLanded;
        public bool bUpAndOut;
        public bool bIsWalking;
        public bool bHitSlopedWall;
        public bool bNeverSwitchOnPickup;
        public bool bWarping;
        public bool bUpdatingDisplay;
        public bool bCanStrafe;
        public bool bFixedStart;
        public bool bReducedSpeed;
        public bool bCanJump;
        public bool bCanWalk;
        public bool bCanSwim;
        public bool bCanFly;
        public bool bCanOpenDoors;
        public bool bCanDoSpecial;
        public bool bDrowning;
        public bool bLOSflag;
        public bool bFromWall;
        public bool bHunting;
        public bool bAvoidLedges;
        public bool bStopAtLedges;
        public bool bJumpOffPawn;
        public bool bShootSpecial;
        public bool bAutoActivate;
        public bool bIsHuman;
        public bool bIsFemale;
        public bool bIsMultiSkinned;
        public bool bCountJumps;
        public bool bAdvancedTactics;
        public bool bViewTarget;

        public float SightCounter;
        public float PainTime;
        public float SpeechTime;
        public float AvgPhysicsTime = 0.1f;
        public PointRegion FootRegion;
        public PointRegion HeadRegion;
        public float MoveTimer;
        public Actor MoveTarget;
        public Actor FaceTarget;
        public Vector Destination;
        public Vector Focus;
        public float DesiredSpeed;
        public float MaxDesiredSpeed = 1f;
        public float MeleeRange;

        public float GroundSpeed = 320f;
        public float WaterSpeed = 200f;
        public float AirSpeed;
        public float AccelRate = 500f;
        public float JumpZ = 325f;
        public float MaxStepHeight = 25f;
        public float MaxMountHeight;
        public float AirControl = 0.05f;
        public float MinHitWall;
        public byte Visibility = 128;
        public float Alertness;
        public float Stimulus;
        public float SightRadius;
        public float PeripheralVision;
        public float HearingThreshold = 1f;
        public Vector LastSeenPos;
        public Vector LastSeeingPos;
        public float LastSeenTime;
        public Pawn Enemy;
        public Actor Weapon;
        public Actor PendingWeapon;
        /// <summary>Engine.Pawn.WeaponLoc / WeaponRot (KW, "updated at every frame (read only)"): see <see cref="UpdateWeaponCoords"/>.</summary>
        public Vector WeaponLoc;
        public Rotator WeaponRot;
        public Actor SelectedItem;

        public Rotator ViewRotation;
        public Vector WalkBob;
        public float BaseEyeHeight;
        public float EyeHeight;
        /// <summary>Normal of the floor (const, set by physics).</summary>
        public Vector Floor;
        public float SplashTime;
        public float OrthoZoom = 40000f;
        public float FovAngle = 90f;
        public int DieCount, ItemCount, KillCount, SecretCount, Spree;
        public int Health = 100;
        public Name ReducedDamageType;
        public float ReducedDamagePct;
        public float UnderWaterTime;
        public float Skill;
        public Actor SpecialGoal;
        public float SpecialPause;
        public ObjRef HitSound1, HitSound2, Land, Die, WaterStep;
        public float SoundDampening = 1f;
        public float DamageScaling = 1f;
        public Name AlarmTag, SharedAlarmTag;
        public Actor carriedDecoration;
        public Name PlayerReStartState;
        public Name NextState, NextLabel;

        public Pawn()
        {
            bIsPawn = true;
            bCollideActors = true;
            bCollideWorld = true;
            bBlockActors = true;
            bBlockPlayers = true;
            bProjTarget = true;
            bRotateToDesired = true;
            bCanTeleport = true;
            bDirectional = true;
            RotationRate = new Rotator(4096, 50000, 3072);
            RemoteRole = ENetRole.ROLE_SimulatedProxy;
            SoundRadius = 9;
            SoundVolume = 240;
            TransientSoundVolume = 2f;
            Texture = "Engine.S_Pawn";
            AnimSequence = "Fighter";
        }

        /// <summary>
        /// Engine.Pawn.PreBeginPlay: (AddPawn: Level.PawnList is <see cref="World.PawnList"/>) Super; Instigator = self,
        /// DesiredRotation = Rotation (placed NPCs keep facing their placed yaw under rotating physics: flipbarrel1 at
        /// tut1b_barrel@1 has DesiredRotation = Rotation), SightCounter = 0.2·FRand (the draw is kept), Skill clamped
        /// (Level.Game.Difficulty: no GameInfo in HP.Sim, adds 0), PreSetMovement; a non-player gets BaseEyeHeight
        /// 0.8·CollisionHeight when unset and Fatness 120 + Rand(8) + Rand(8) when 0. Not modelled: the player's
        /// PlayerReplicationInfo (network), menuname/SelectionMesh (UI strings).
        /// </summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (bDeleteMe) return;
            Instigator = this;
            DesiredRotation = Rotation;
            SightCounter = 0.2f * FRand();
            Skill = UMath.Clamp(Skill, 0f, 3f);
            PreSetMovement();
            if (!bIsPlayer)
            {
                if (BaseEyeHeight == 0f) BaseEyeHeight = 0.8f * CollisionHeight;
                EyeHeight = BaseEyeHeight;
                if (Fatness == 0) Fatness = (byte)(120 + Rand(8) + Rand(8));
            }
        }

        /// <summary>
        /// Engine.Pawn.PreSetMovement: walk, jump when JumpZ &gt; 0, no swim/fly, MinHitWall −0.6. The Intelligence
        /// tests (bCanOpenDoors/bCanDoSpecial, AI navigation) are not modelled (HP.Sim has no Intelligence field).
        /// </summary>
        public virtual void PreSetMovement()
        {
            if (JumpZ > 0f) bCanJump = true;
            bCanWalk = true;
            bCanSwim = false;
            bCanFly = false;
            MinHitWall = -0.6f;
        }

        [StateBase]
        public partial class PawnState : ActorState
        {
            public virtual void Mount(Pawn self, Vector Delta) { if (Super is PawnState s) s.Mount(self, Delta); else self.Global_Mount(Delta); }
            public virtual void MayFall(Pawn self) { if (Super is PawnState s) s.MayFall(self); else self.Global_MayFall(); }
            public virtual void HeadZoneChange(Pawn self, ZoneInfo newHeadZone) { if (Super is PawnState s) s.HeadZoneChange(self, newHeadZone); else self.Global_HeadZoneChange(newHeadZone); }
            public virtual void FootZoneChange(Pawn self, ZoneInfo newFootZone) { if (Super is PawnState s) s.FootZoneChange(self, newFootZone); else self.Global_FootZoneChange(newFootZone); }
            public virtual void PainTimer(Pawn self) { if (Super is PawnState s) s.PainTimer(self); else self.Global_PainTimer(); }
            public virtual void SpeechTimer(Pawn self) { if (Super is PawnState s) s.SpeechTimer(self); else self.Global_SpeechTimer(); }
            public virtual void UpdateEyeHeight(Pawn self, float DeltaTime) { if (Super is PawnState s) s.UpdateEyeHeight(self, DeltaTime); else self.Global_UpdateEyeHeight(DeltaTime); }
            public virtual void PlayWaiting(Pawn self) { if (Super is PawnState s) s.PlayWaiting(self); else self.Global_PlayWaiting(); }
            public virtual void PlayRunning(Pawn self) { if (Super is PawnState s) s.PlayRunning(self); else self.Global_PlayRunning(); }
            public virtual void PlayWalking(Pawn self) { if (Super is PawnState s) s.PlayWalking(self); else self.Global_PlayWalking(); }
            public virtual void PlayInAir(Pawn self) { if (Super is PawnState s) s.PlayInAir(self); else self.Global_PlayInAir(); }
            public virtual void PlayLanded(Pawn self, float impactVel) { if (Super is PawnState s) s.PlayLanded(self, impactVel); else self.Global_PlayLanded(impactVel); }
            public virtual void PlayTurning(Pawn self) { if (Super is PawnState s) s.PlayTurning(self); else self.Global_PlayTurning(); }
            public virtual void PlayDuck(Pawn self) { if (Super is PawnState s) s.PlayDuck(self); else self.Global_PlayDuck(); }
            public virtual void PlayCrawling(Pawn self) { if (Super is PawnState s) s.PlayCrawling(self); else self.Global_PlayCrawling(); }
            public virtual void TweenToRunning(Pawn self, float tweentime) { if (Super is PawnState s) s.TweenToRunning(self, tweentime); else self.Global_TweenToRunning(tweentime); }
            public virtual void TweenToWalking(Pawn self, float tweentime) { if (Super is PawnState s) s.TweenToWalking(self, tweentime); else self.Global_TweenToWalking(tweentime); }
            public virtual void TweenToWaiting(Pawn self, float tweentime) { if (Super is PawnState s) s.TweenToWaiting(self, tweentime); else self.Global_TweenToWaiting(tweentime); }
            public virtual void SetMovementPhysics(Pawn self) { if (Super is PawnState s) s.SetMovementPhysics(self); else self.Global_SetMovementPhysics(); }
            /// <summary>Engine.Pawn.Died (M4.0, PawnDying.cs).</summary>
            public virtual void Died(Pawn self, Pawn Killer, Name damageType, Vector HitLocation) { if (Super is PawnState s) s.Died(self, Killer, damageType, HitLocation); else self.Global_Died(Killer, damageType, HitLocation); }
        }

        PawnState PS => (PawnState)StateNode;
        /// <summary>event Mount(vector Delta): physics found a mountable ledge (APawn::Mount).</summary>
        public void Mount(Vector Delta) => PS.Mount(this, Delta);
        public void MayFall() => PS.MayFall(this);
        public void HeadZoneChange(ZoneInfo newHeadZone) => PS.HeadZoneChange(this, newHeadZone);
        public void FootZoneChange(ZoneInfo newFootZone) => PS.FootZoneChange(this, newFootZone);
        public void PainTimer() => PS.PainTimer(this);
        public void SpeechTimer() => PS.SpeechTimer(this);
        public void UpdateEyeHeight(float DeltaTime) => PS.UpdateEyeHeight(this, DeltaTime);
        public void PlayWaiting() => PS.PlayWaiting(this);
        public void PlayRunning() => PS.PlayRunning(this);
        public void PlayWalking() => PS.PlayWalking(this);
        public void PlayInAir() => PS.PlayInAir(this);
        public void PlayLanded(float impactVel) => PS.PlayLanded(this, impactVel);
        public void PlayTurning() => PS.PlayTurning(this);
        public void PlayDuck() => PS.PlayDuck(this);
        public void PlayCrawling() => PS.PlayCrawling(this);
        public void TweenToRunning(float tweentime) => PS.TweenToRunning(this, tweentime);
        public void TweenToWalking(float tweentime) => PS.TweenToWalking(this, tweentime);
        public void TweenToWaiting(float tweentime) => PS.TweenToWaiting(this, tweentime);
        public void SetMovementPhysics() => PS.SetMovementPhysics(this);

        // Engine.Pawn global bodies
        public virtual void Global_Mount(Vector Delta) { }
        public virtual void Global_MayFall() { }
        /// <summary>
        /// Engine.Pawn.HeadZoneChange (pain/drowning part): leaving water stops drowning (a player who has been under
        /// for under 8 s gasps — Gasp is empty in HP1 — and the pain clock stops unless the feet are in a pain zone);
        /// entering water starts the UnderWaterTime clock unless the feet are in a pain zone. Inventory is not modelled.
        /// </summary>
        public virtual void Global_HeadZoneChange(ZoneInfo newHeadZone)
        {
            if (newHeadZone == null) return;
            var head = HeadRegion.Zone;
            bool footPain = FootRegion.Zone != null && FootRegion.Zone.bPainZone;
            if (head != null && head.bWaterZone)
            {
                if (!newHeadZone.bWaterZone)
                {
                    bDrowning = false;
                    if (!footPain) PainTime = -1f;
                }
            }
            else if (newHeadZone.bWaterZone)
            {
                if (!footPain) PainTime = UnderWaterTime;
            }
        }

        /// <summary>
        /// Engine.Pawn.FootZoneChange (pain part): feet leaving a pain zone (head not in water) stop the pain clock;
        /// feet entering one start it (PainTime 0.01: PainTimer on the next pawn tick). Not modelled: the splash part
        /// (MakeNoise, water entry/exit sounds and actors — no water zones on the ported maps reach it).
        /// </summary>
        public virtual void Global_FootZoneChange(ZoneInfo newFootZone)
        {
            if (newFootZone == null) return;
            SplashTime = Level != null ? Level.TimeSeconds : SplashTime;
            var foot = FootRegion.Zone;
            if (foot != null && foot.bPainZone)
            {
                if (!newFootZone.bPainZone && !(HeadRegion.Zone != null && HeadRegion.Zone.bWaterZone)) PainTime = -1f;
            }
            else if (newFootZone.bPainZone) PainTime = 0.01f;
        }

        static readonly System.Collections.Generic.Dictionary<Type, int> _defHealth = new System.Collections.Generic.Dictionary<Type, int>();

        /// <summary>
        /// Engine.Pawn.PainTimer (HP1): feet in a pain zone → damage DamagePerSec × depth (0.4 feet, +0.4 body, +0.2
        /// head), damage type the zone's or 'ZonePain' when it has none (HP1's addition for the pits); a negative
        /// DamagePerSec heals up to the class default Health; while alive the clock restarts at 1 s. Head in water →
        /// 5 'Drowned' damage every 2 s. Dead pawns (Health &lt; 0) feel nothing.
        /// </summary>
        public virtual void Global_PainTimer()
        {
            if (Health < 0) return;
            var foot = FootRegion.Zone;
            if (foot != null && foot.bPainZone)
            {
                float depth = 0.4f;
                if (Region.Zone != null && Region.Zone.bPainZone) depth += 0.4f;
                if (HeadRegion.Zone != null && HeadRegion.Zone.bPainZone) depth += 0.2f;
                if (foot.DamagePerSec > 0)
                {
                    Name type = foot.DamageType.IsNone ? (Name)"ZonePain" : foot.DamageType;
                    TakeDamage((int)(foot.DamagePerSec * depth), null, Location, Vector.Zero, type);
                }
                else
                {
                    int def;
                    lock (_defHealth)
                        if (!_defHealth.TryGetValue(GetType(), out def))
                            _defHealth[GetType()] = def = ((Pawn)Activator.CreateInstance(GetType())).Health;
                    if (Health < def) Health = Math.Min(def, (int)(Health - depth * foot.DamagePerSec));
                }
                if (Health > 0) PainTime = 1f;
            }
            else if (HeadRegion.Zone != null && HeadRegion.Zone.bWaterZone)
            {
                TakeDamage(5, null, Location + new Vector(0f, 0f, CollisionHeight * 0.5f), Vector.Zero, "Drowned");
                if (Health > 0) PainTime = 2f;
            }
        }
        public virtual void Global_SpeechTimer() { }
        public virtual void Global_UpdateEyeHeight(float DeltaTime) { }
        public virtual void Global_PlayWaiting() { }
        public virtual void Global_PlayRunning() { }
        /// <summary>Engine.Pawn.PlayWalking: PlayRunning().</summary>
        public virtual void Global_PlayWalking() => PlayRunning();
        public virtual void Global_PlayInAir() { }
        /// <summary>Engine.Pawn.PlayLanded: land sound volume 0.005*Mass*(impactVel/JumpZ)^2 (presentation event).</summary>
        public virtual void Global_PlayLanded(float impactVel)
        {
            float landVol = impactVel / JumpZ;
            landVol = 0.005f * Mass * landVol * landVol;
            PlaySound(Land, 3, UMath.FMin(20f, landVol));
        }
        public virtual void Global_PlayTurning() => TweenToFighter(0.1f);
        public virtual void Global_PlayDuck() { }
        public virtual void Global_PlayCrawling() { }
        public virtual void TweenToFighter(float tweentime) { }
        public virtual void Global_TweenToRunning(float tweentime) => TweenToFighter(0.1f);
        public virtual void Global_TweenToWalking(float tweentime) => TweenToRunning(tweentime);
        public virtual void Global_TweenToWaiting(float tweentime) => TweenToFighter(tweentime);
        public virtual void Global_SetMovementPhysics() { }

        /// <summary>Engine.Pawn.Landed: SetMovementPhysics; PlayLanded if not animating; bJustLanded (noise not modelled).</summary>
        public override void Global_Landed(Vector HitNormal)
        {
            SetMovementPhysics();
            if (!IsAnimating()) PlayLanded(Velocity.Z);
            bJustLanded = true;
        }

        /// <summary>Engine.Pawn.Falling: PlayInAir().</summary>
        public override void Global_Falling() => PlayInAir();

        /// <summary>
        /// Pawn part of AActor::Tick after physics (Engine.dll!0xb3520 tail): players update ViewRotation/eye height,
        /// the Weapon follows; PainTimer/SpeechTimer countdowns. AI sight checks are not modelled.
        /// </summary>
        protected override void PostTickPawn(float DeltaSeconds, ELevelTick TickType)
        {
            if (bIsPlayer && Role > ENetRole.ROLE_SimulatedProxy)
            {
                if (!bViewTarget) ViewRotation = Rotation;
                else UpdateEyeHeight(DeltaSeconds);
            }
            if (Weapon != null) XLevel.FarMoveActor(Weapon, Location, false, true);
            if (Role == ENetRole.ROLE_Authority && TickType == ELevelTick.LEVELTICK_All)
            {
                if (0f < PainTime)
                {
                    float p = PainTime;
                    PainTime = p - DeltaSeconds;
                    if (p - DeltaSeconds < 0.001f) { PainTime = 0f; PainTimer(); }
                }
                if (0f < SpeechTime)
                {
                    float s = SpeechTime;
                    SpeechTime = s - DeltaSeconds;
                    if (s - DeltaSeconds < 0.001f) { SpeechTime = 0f; SpeechTimer(); }
                }
            }
        }

        /// <summary>Pawn latent functions: WaitForLanding, TurnTo (others not ported yet, they end immediately).</summary>
        protected override void PollLatentExtra(float DeltaSeconds)
        {
            if (LatentAction == Latent.WaitForLanding)
            {
                if (Physics != EPhysics.PHYS_Falling) LatentAction = 0;
                return;
            }
            if (LatentAction == Latent.TurnTo)
            {
                // APawn::execPollTurnTo (Engine.dll!0xd9210)
                TurnToAccel();
                if (rotateToward(Focus)) LatentAction = 0;
                return;
            }
            if (PollMoveLatent()) return;
            LatentAction = 0;
        }

        /// <summary>
        /// Latent TurnTo(NewFocus) (APawn::execTurnTo, Engine.dll!0xd90d0): MoveTarget = None, LatentAction = 0x1fd
        /// (execPollTurnTo), Focus = NewFocus, flying/swimming pawns
        /// that cannot strafe accelerate along their facing; then rotateToward(Focus). Added by the gameplay port
        /// (HarryPotter.Harry states Mounting/FallingMount).
        /// </summary>
        public void TurnTo(Vector NewFocus)
        {
            MoveTarget = null;
            LatentAction = Latent.TurnTo;
            Focus = NewFocus;
            TurnToAccel();
            rotateToward(Focus);
        }

        internal void TurnToAccel()
        {
            if (!bCanStrafe && (Physics == EPhysics.PHYS_Flying || Physics == EPhysics.PHYS_Swimming))
                Acceleration = Rotation.Vector() * AccelRate;
        }

        /// <summary>
        /// APawn::rotateToward (Engine.dll!0xd9b70): DesiredRotation = (FocalPoint - Location).Rotation() with the yaw
        /// masked to 16 bits (walking pawns not focused on a Pawn keep pitch 0); true when the yaw is within 100 units
        /// (also across the wrap). PHYS_Spider always succeeds.
        /// </summary>
        public bool rotateToward(Vector FocalPoint)
        {
            if (Physics == EPhysics.PHYS_Spider) return true;
            var dir = new Vector(FocalPoint.X - Location.X, FocalPoint.Y - Location.Y, FocalPoint.Z - Location.Z);
            DesiredRotation = dir.Rotation();
            DesiredRotation.Yaw = DesiredRotation.Yaw & 0xffff;
            if (Physics == EPhysics.PHYS_Walking && !(MoveTarget is Pawn)) DesiredRotation.Pitch = 0;
            int d = DesiredRotation.Yaw - (Rotation.Yaw & 0xffff);
            int ad = d < 0 ? -d : d;
            return ad < 100 || ad > 0xff9b;
        }

        /// <summary>StopWaiting() (APawn::execStopWaiting): ends a pending Sleep (LatentFloat = -1).</summary>
        public void StopWaiting()
        {
            if (LatentAction == Latent.Sleep) LatentFloat = -1f;
        }

        /// <summary>WaitForLanding() (native 527): wait while falling.</summary>
        public void WaitForLanding()
        {
            if (Physics == EPhysics.PHYS_Falling) LatentAction = Latent.WaitForLanding;
        }

        /// <summary>
        /// Recomputes <see cref="WeaponLoc"/>/<see cref="WeaponRot"/> from the current animation (M4.1). In the original
        /// USkeletalMesh::GetFrame sets them while the mesh is drawn (once per rendered frame, after the tick); here the
        /// caller (Harry before his carried actor follows the hand) asks for it. World = Location + PrePivot + the
        /// actor rotation applied to the actor-local attachment (<see cref="IWeaponBoneData"/>).
        /// The bAlignBottom drop of GetMeshCoords is applied (<see cref="Actor.MeshAlignOffsetZ"/>). **uncertain**:
        /// RotOrigin and the Fatness X/Y scale of USkeletalMesh::GetMeshCoords (Engine.dll!0x11aba0) are not applied, and
        /// animation tweens are not blended (the target sequence's pose is used). Returns false (values unchanged)
        /// without skeletal data.
        /// </summary>
        public bool UpdateWeaponCoords(Name overlaySequence = default, float overlayFrame = 0f, Name overlayRootBone = default)
        {
            if (!(XLevel?.Anims is IWeaponBoneData wb)) return false;
            if (!wb.TryGetWeaponLocal(Mesh, AnimSequence, AnimFrame, overlaySequence, overlayFrame, overlayRootBone, DrawScale,
                    out var o, out var x, out var y, out var z)) return false;
            var c = Coords.FromRotation(Rotation);
            Vector W(Vector v) => new Vector(
                (float)((double)v.X * c.XAxis.X + (double)v.Y * c.YAxis.X + (double)v.Z * c.ZAxis.X),
                (float)((double)v.X * c.XAxis.Y + (double)v.Y * c.YAxis.Y + (double)v.Z * c.ZAxis.Y),
                (float)((double)v.X * c.XAxis.Z + (double)v.Y * c.YAxis.Z + (double)v.Z * c.ZAxis.Z));
            WeaponLoc = Location + PrePivot + new Vector(0f, 0f, MeshAlignOffsetZ()) + W(o);
            if (XLevel.IsKwV79)
            {
                // H2.6 (HP2 golden: reflauncher2 WeaponLoc/WeaponRot of Harry's idle_1 pose in Ch2Skurge): the location
                // matches to 0.001 uu, the rotation has the opposite roll and pitch/yaw one unit nearer zero. The
                // original's frame is right-handed after the mirror (Z flipped back) and FCoords::OrthoRotation truncates
                // ((INT) casts). HP1 keeps the rounded, unflipped form until checked against an HP1 recording.
                WeaponRot = OrthoRotationTrunc(W(x), W(y), -W(z));
                return true;
            }
            WeaponRot = OrthoRotation(W(x), W(y), W(z));
            return true;
        }

        /// <summary>FCoords::OrthoRotation with the (INT) truncation of the UE1 source (H2.6, used by HP2).</summary>
        public static Rotator OrthoRotationTrunc(Vector X, Vector Y, Vector Z)
        {
            const double K = 32768.0 / Math.PI;
            int pitch = (int)(Math.Atan2(X.Z, Math.Sqrt((double)X.X * X.X + (double)X.Y * X.Y)) * K);
            int yaw = (int)(Math.Atan2(X.Y, X.X) * K);
            var r = new Rotator(pitch, yaw, 0);
            var s = Coords.FromRotation(r);
            r.Roll = (int)(Math.Atan2(Vector.Dot(Z, s.YAxis), Vector.Dot(Y, s.YAxis)) * K);
            return r;
        }

        /// <summary>FCoords::OrthoRotation (UE1 UnMath): yaw/pitch from the X axis, roll from Y/Z against the unrolled frame.</summary>
        public static Rotator OrthoRotation(Vector X, Vector Y, Vector Z)
        {
            const double K = 32768.0 / Math.PI;
            int pitch = (int)Math.Round(Math.Atan2(X.Z, Math.Sqrt((double)X.X * X.X + (double)X.Y * X.Y)) * K);
            int yaw = (int)Math.Round(Math.Atan2(X.Y, X.X) * K);
            var r = new Rotator(pitch, yaw, 0);
            var s = Coords.FromRotation(r);
            int roll = (int)Math.Round(Math.Atan2(Vector.Dot(Z, s.YAxis), Vector.Dot(Y, s.YAxis)) * K);
            r.Roll = roll;
            return r;
        }
    }
}
