using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPMenu;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.Harry (work/hp1/src/HarryPotter/Harry.uc), magic agent's part (docs/specs/hp1-magic.md
    /// §3): the wand and HUD at begin play, casting (AltFire → state playeraiming → anim 'cast' notify Cast → wand
    /// CastSpell), the aiming reticle (makeTarget) and AdjustAim. Holding the cast button aims; releasing it plays
    /// 'cast' at double speed and returns to PlayerWalking once the animation is 95 % through.
    /// </summary>
    public partial class Harry
    {
        // ------------------------------------------------------------------------------------------
        // Begin play (called from Harry.PostBeginPlay in Harry.cs at the original's points)

        /// <summary>
        /// HarryPotter.Harry.PostBeginPlay, the wand part: with an empty inventory spawn a baseWand, make it the
        /// carried item, add it to the inventory and make it the weapon; no mana. Engine.Weapon.WeaponSet/GiveAmmo are
        /// reduced to "Weapon = wand" (Pawn.ChangedWeapon/ammo are not modelled; the wand has no ammo).
        /// </summary>
        internal void MagicPostBeginPlay_Wand()
        {
            if (Weapon == null)
            {
                var weap = (baseWand)Spawn(typeof(baseWand));
                if (weap == null) return;
                weap.BecomeItem();
                weap.SetOwner(this);          // Engine.Pawn.AddInventory
                // Engine.Weapon.WeaponSet (no weapon yet) → PendingWeapon = wand, Engine.Pawn.ChangedWeapon: Weapon =
                // PendingWeapon, Inventory.ChangedWeapon (empty chain), Weapon.RaiseUp(old) → BringUp → setHand(Handedness).
                Weapon = weap;
                weap.RaiseUp(null);
                weap.bUseMana = false;
            }
        }

        /// <summary>
        /// HarryPotter.Harry.PostBeginPlay, the HUD and spell part: HUDType = HPMenu.HPHud; the HUD is spawned now
        /// (see baseHarry.myHUD); the wand starts with spellDud.
        /// </summary>
        internal void MagicPostBeginPlay_HudAndSpells()
        {
            HUDType = typeof(HPHud);
            SpawnHUD();
            (Weapon as baseWand)?.addSpell(typeof(spelldud));
        }

        // ------------------------------------------------------------------------------------------
        // Input

        /// <summary>
        /// HarryPotter.Harry.Fire (exec): point the wand once per press (the wave animation is commented out).
        /// </summary>
        public override void Global_Fire(float F)
        {
            if (Weapon is HP.Game.HP1.Engine.Weapon w && !bJustFired) w.bPointing = true;
            bJustFired = true;
        }

        /// <summary>
        /// HarryPotter.Harry.AltFire (exec): the cast button. Not while frozen, falling or in cut-scene mode; in a boss
        /// fight without casting it throws the carried actor (the anim channel's throw, M4.1); otherwise, with the
        /// wand and nothing carried, start aiming (state playeraiming).
        /// </summary>
        public override void Global_AltFire(float F)
        {
            if (IsInState("HarryFrozen") || Physics == EPhysics.PHYS_Falling || (myHUD as baseHud)?.bCutSceneMode == true) return;
            if (BossTarget != null && !bCanCast)
            {
                if (!bThrow && CarryingActor is Projectile && IsInState("PlayerWalking"))
                {
                    this.ClientMessage("Throw!");
                    HarryAnimChannel?.GotoStateThrow();   // the channel calls ThrowCarryingActor at the release
                    bThrow = true;
                }
            }
            else if (Weapon is HP.Game.HP1.Engine.Weapon w && !bJustAltFired && CarryingActor == null)
            {
                w.bPointing = true;
                bJustAltFired = true;
                GotoState("playeraiming");
            }
        }

        // ------------------------------------------------------------------------------------------
        // Casting

        /// <summary>
        /// HarryPotter.Harry.Cast (anim notify of 'cast' at 0.1): fire at the reticle's victim (or the reticle itself
        /// when nothing is locked); under attack the attacker's vulnerability picks the spell (forcespell); then the
        /// reticle is destroyed. In a boss fight Actor.Target is set to the boss.
        /// </summary>
        public virtual void Cast()
        {
            if (BossTarget != null) Target = BossTarget;
            var wand = Weapon as baseWand;
            if (wand == null || rectarget == null || rectarget.bDeleteMe) return; // accessed none in the original
            Actor aim = rectarget.Victim != null ? rectarget.Victim : rectarget;
            if (underAttack && attacker != null)
            {
                wand.ChooseSpell(attacker.eVulnerableToSpell);
                wand.forcespell(aim);
            }
            else wand.CastSpell(aim);
            rectarget.Destroy();
        }

        /// <summary>
        /// HarryPotter.Harry.makeTarget: spawn the aiming reticle 50 units ahead along the view; on failure go back to
        /// walking. Not the original (co-op): the reticle's Harry is its owner (the original's startup takes the first
        /// player Harry, then this function overwrites p with self; identical with one player).
        /// </summary>
        public virtual void makeTarget()
        {
            Vector tloc = Rot(new Vector(50f, 0f, 0f), ViewRotation) + Location;
            rectarget = (Target)Spawn(typeof(Target), this, default, tloc);
            if (rectarget == null) rectarget = (Target)Spawn(typeof(Target), this, default, tloc);
            if (rectarget == null)
            {
                GotoState("playerwalking");
                return;
            }
            rectarget.P = this;
            rectarget.TargetOffset.Y = 0f;
            rectarget.TargetOffset.X = 100f;
            rectarget.TargetOffset.Z = 0f;
        }

        /// <summary>
        /// HarryPotter.Harry.AdjustAim: the spell flies horizontally along Harry's yaw, but takes the Z of the direction
        /// to the reticle's victim (or, with none, to the visible projectile target nearest in yaw) when that target is
        /// within 8000 yaw units of Harry's facing.
        /// </summary>
        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            // Not the original (modern controls, owner 2026-11-13): launched along the crosshair ray (Harry.Modern.cs).
            if (ModernActive) return ModernAdjustAim(projStart);
            Rotator defaultAngle = Rotation;
            defaultAngle.Pitch = 0;
            int defaultYaw = defaultAngle.Yaw & 0xffff;
            Vector fireDir = Normal(ToVector(defaultAngle));
            Actor bestTarget = null;
            int bestYaw = 0;
            float bestZ = 0f;
            if (rectarget == null || rectarget.Victim == null)
            {
                foreach (var hitactor in VisibleActors())
                {
                    // Not the original (co-op, owner 2026-11-13): another player's Harry is not a spell target.
                    if (hitactor.bProjTarget && hitactor != this && !(hitactor is BaseCam) && !CoopTargets.IsCoopPartner(this, hitactor))
                    {
                        Vector objectdir = Normal(hitactor.Location - projStart);
                        Rotator checkAngle = ToRotator(objectdir);
                        int tempYaw = checkAngle.Yaw & 0xffff;
                        if (bestTarget == null || Math.Abs(tempYaw - defaultYaw) < Math.Abs(bestYaw - defaultYaw))
                        {
                            bestYaw = tempYaw;
                            bestTarget = hitactor;
                            bestZ = objectdir.Z;
                        }
                    }
                }
            }
            else
            {
                bestTarget = rectarget.Victim;
                Vector objectdir = Normal(rectarget.Victim.Location - projStart);
                bestYaw = ToRotator(objectdir).Yaw & 0xffff;
                bestZ = objectdir.Z;
            }
            if (bestTarget != null && Math.Abs(bestYaw - defaultYaw) < 8000) fireDir.Z = bestZ;
            return ToRotator(fireDir);
        }

        // ------------------------------------------------------------------------------------------
        // state playeraiming

        /// <summary>HarryPotter.Harry state playeraiming (ignores SeePlayer, HearNoise, Bump).</summary>
        public partial class playeraiming
        {
            /// <summary>HarryPotter.Harry.playeraiming.StartSoundFX: build-up (SLOT_Misc) and the aiming loop (SLOT_Interact).</summary>
            public override void StartSoundFX(Harry self)
            {
                self.PlaySound("HPSounds.magic_sfx.pickups.spell_build_nl2", SoundSlot.Misc);
                self.PlaySound("HPSounds.magic_sfx.pickups.spell_loop_nl", SoundSlot.Interact);
            }

            /// <summary>HarryPotter.Harry.playeraiming.StopSoundFX.</summary>
            public override void StopSoundFX(Harry self)
            {
                self.StopSound("HPSounds.magic_sfx.pickups.spell_build_nl2", SoundSlot.Misc);
                self.StopSound("HPSounds.magic_sfx.pickups.spell_loop_nl", SoundSlot.Interact);
            }

            /// <summary>HarryPotter.Harry.playeraiming.BeginState: fTimeToStop = 0, aiming sounds.</summary>
            public override void BeginState(Actor a)
            {
                var self = (Harry)a;
                self.DebugState();
                self.fTimeToStop = 0f;
                self.StartSoundFX();
            }

            /// <summary>
            /// HarryPotter.Harry.playeraiming.EndState: sounds off, no bob/crouch, the reticle goes, AnimEnd disabled,
            /// both fire latches cleared.
            /// </summary>
            public override void EndState(Actor a)
            {
                var self = (Harry)a;
                self.StopSoundFX();
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
                if (self.rectarget != null) self.rectarget.Destroy();
                self.ModernEndAimChannel();   // Not the original (modern controls, owner 2026-11-13): no-op unless a modern cast
                self.Disable("AnimEnd");
                self.bJustFired = false;
                self.bJustAltFired = false;
            }

            /// <summary>HarryPotter.Harry.playeraiming.AltFire: nothing (already aiming).</summary>
            public override void AltFire(baseHarry self, float F) { }

            /// <summary>HarryPotter.Harry.playeraiming.AnimEnd: nothing.</summary>
            public override void AnimEnd(Actor self) { }

            /// <summary>HarryPotter.Harry.playeraiming.PlayerTick: PlayerMove (network position updates not modelled).</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime) => p.PlayerMove(DeltaTime);

            /// <summary>
            /// HarryPotter.Harry.playeraiming.PlayerMove: Harry may turn (aTurn·0.24) but not move unless locked on a
            /// target (strafe·0.4); no pitching; acceleration only while fTimeToStop is positive (it starts at 0).
            /// </summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (Harry)p;
                // Not the original (modern controls, owner 2026-11-13): Harry keeps moving while he aims (Harry.Modern.cs).
                if (self.ModernActive) { self.ModernAimingMove(DeltaTime); return; }
                GetAxes(self.Rotation, out var X, out var Y, out var Z);
                self.aForward *= 0.08f;
                if (self.Physics == EPhysics.PHYS_Falling || self.bLockedOnTarget)
                {
                    self.aStrafe *= 0.4f;
                    self.aTurn = 0f;
                }
                else
                {
                    self.aStrafe = 0f;
                    self.aTurn *= 0.24f;
                }
                self.aLookUp *= 0f;
                Vector NewAccel;
                if (self.bLockedOnTarget) NewAccel = self.aForward * X + self.aStrafe * Y;
                else
                {
                    self.fTimeToStop -= DeltaTime;
                    if (self.fTimeToStop < 0f) NewAccel = Vector.Zero;
                    else
                    {
                        NewAccel = self.aForward * X + self.aStrafe * Y;
                        NewAccel.Z = 0f;
                    }
                }
                // AnimGroupName and Speed2D are computed but unused in the original.
                Rotator OldRotation = self.Rotation;
                self.UpdateRotation(DeltaTime, 1f);
                if (self.bLockedOnTarget) self.UpdateRotationToTarget();
                self.ProcessMove(DeltaTime, NewAccel, EDodgeDir.DODGE_None, OldRotation - self.Rotation);
            }

            /// <summary>
            /// HarryPotter.Harry.playeraiming.ProcessMove: sets the acceleration; while a fire latch is set (always, in
            /// this state) nothing else happens; the walking/waiting animation switch below it is kept as written.
            /// </summary>
            public override void ProcessMove(PlayerPawn p, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
            {
                var self = (Harry)p;
                self.Acceleration = NewAccel;
                self.bIsTurning = Abs(DeltaRot.Yaw / DeltaTime) > 5000f;
                if (self.bJustAltFired || self.bJustFired) return;
                if (self.Physics == EPhysics.PHYS_Walking && !self.bIsCrouching)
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
                            if (self.GetAnimGroup(self.AnimSequence) != "Waiting")
                            {
                                self.bAnimTransition = true;
                                self.TweenToWaiting(0.2f);
                            }
                        }
                    }
                }
            }

            /// <summary>HarryPotter.Harry.playeraiming.moveForward: nothing.</summary>
            public override void moveForward(Harry self) { }

            static readonly string[] _labels = { "begin", "loopaim" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.Harry.playeraiming code: clear popups, spawn the reticle, loop 'wave', sparkles on; poll the
            /// cast button every 0.001 s (i.e. every tick); on release play 'cast' (×2 speed; fast spells start at frame
            /// 0.09 at rate 3), wait until frame 0.95, sparkles off, back to PlayerWalking. The console's space-bar flags
            /// are presentation (not modelled).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (Harry)a;
                switch (pc)
                {
                    case 0: // begin:
                        self.ClearMessages = true;
                        self.DebugState();
                        self.makeTarget();
                        if (self.GetStateName() != "playeraiming") return Stop; // makeTarget failed → PlayerWalking
                        // Not the original (modern controls, owner 2026-11-13): the wave runs on the upper-body channel.
                        if (!self.ModernBeginAimChannel()) self.LoopAnim("wave", 1f, 0.2f);
                        if (self.Weapon is baseWand w) w.bCasting = true;
                        goto case 1;
                    case 1: // loopaim:
                        if (self.bAltFire == 0)
                        {
                            self.StopSoundFX();
                            if (self.bModernAimChannel)
                            {
                                // Not the original (modern controls, owner 2026-11-13): 'cast' on the upper-body channel.
                                self.ModernReleaseCast();
                                goto case 20;
                            }
                            self.PlayAnim("cast", 2.0f, 0.1f);
                            if (self.bCastFastSpells)
                            {
                                self.AnimFrame = 0.09f;
                                self.AnimRate = 3f;
                            }
                            goto case 10;
                        }
                        self.Sleep(0.001f);
                        return 1;
                    case 10:
                        if (self.AnimFrame < 0.95f) { self.Sleep(0.001f); return 10; }
                        if (self.Weapon is baseWand w2) w2.bCasting = false;
                        self.GotoState("PlayerWalking");
                        return Stop;
                    case 20:
                        // Not the original (modern controls, owner 2026-11-13): the Cast notify polled on the channel,
                        // then the original's end (frame 0.95 → bCasting off → PlayerWalking).
                        if (!self.ModernCastStep()) { self.Sleep(0.001f); return 20; }
                        if (self.Weapon is baseWand w3) w3.bCasting = false;
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
