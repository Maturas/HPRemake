using System;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP3.HGame
{
    /// <summary>
    /// H3.3 step 4: HGame.HPCharacter casting (work/hp3/src/HGame/HPCharacter.uc): StartCasting (StateCasting: aiming,
    /// the wand charges), playLockedOn (bLockedOn: the main player can cast only while locked on), castSpell (the release
    /// animation; StateCast), finalizeSpell (the 'Cast1' anim notify at fAnimFrameSpellRelease → WeaponWand.castSpell),
    /// StopCasting. The cast channels 12/14 (H3.9 T8, CastChannels.cs): castaim readied and Cast1 released on them over
    /// channel 0's movement animation, as the original. Companions' OnLeadChar* reactions: CompanionCasting.cs.
    /// </summary>
    public partial class HPCharacter
    {
        /// <summary>Not the original: the wand normally comes through the inventory (RequiredEquipment[0] →
        /// PostPersistentDataRestored FindInventoryType); the simulation spawns the hero's wand class on first use.</summary>
        public WeaponWand EnsureWand()
        {
            if (Wand != null && !Wand.bDeleteMe) return Wand;
            Type cls = this is harry ? typeof(HarryWand) : this is Ron ? typeof(RonWand) : this is Hermione ? typeof(HermioneWand) : typeof(WeaponWand);
            Wand = Spawn(cls, this, default, Location) as WeaponWand;
            if (Wand != null)
            {
                Wand.Instigator = this;
                // H3.4: HPCharacter.PostPersistentDataRestored's tail — Weapon = Wand; Wand.AttachToPawn(self).
                Weapon = Wand;
                Wand.AttachToPawn(this);
            }
            return Wand;
        }

        public virtual bool IsUnderCutControl() => Controller != null && Controller.IsA("KWCutController");

        /// <summary>HGame.HPCharacter.canCast: always under cut-scene control; otherwise only a non-main pawn (the main
        /// player casts through StateCasting.canCast = bLockedOn).</summary>
        public virtual bool Global_canCast()
        {
            if (IsUnderCutControl()) return true;
            return !bIsMainPlayer;
        }

        /// <summary>HGame.HPCharacter.CanCastAim: the pawn state is interruptible and KWGame.TicksSinceLastSaveGame is at
        /// least 8 (KWGame.Tick counts it up, HPHeroController.SaveSlottedGame zeroes it).
        /// FB1126 T21 (hp3polish): the count starts at 0 with the level (KWGame's default; HPHeroController.SaveToSlot0OnMapLoad
        /// saves on map load besides), so the first 8 ticks cannot aim. Without it a fire button held from the first frame
        /// put harry in StateCasting at tick 1, the intro's StateStayInactive (tick 2) left StateCasting without
        /// StopCasting's blend-out, and the cast channels ('castaim') stayed on through the whole 0010 intro.
        /// **Not the original (labelled):** KWGame is not spawned, so the count is the world's frame count since the level
        /// started; in-level saves (the save book) do not reset it.</summary>
        public virtual bool Global_CanCastAim() => StateIsInterruptible() && XLevel.FrameCount >= 8;

        public virtual void StartCasting(Type sClass = null, float f = 0f, Name AlternateState = default)
        {
            if (!CanCastAim()) return;
            if (AlternateState.IsNone) AlternateState = "StateCasting";
            GotoState(AlternateState);
            ShowWeapon(true);
            EnsureWand()?.StartCasting(sClass);
        }

        public virtual void Global_StopCasting()
        {
            if (Controller is HPHeroController hc && hc.Cursor is SpellCursor sc) sc.OnFinishedCast();
            Wand?.StopCasting();
        }

        /// <summary>HGame.HPCharacter.ShowWeapon: the wand's third-person attachment shown/hidden.</summary>
        public override void ShowWeapon(bool bShow)
        {
            if (Wand == null || Wand.ThirdPersonActor == null) return;
            Wand.ThirdPersonActor.bHidden = !bShow;
        }

        public virtual bool IsAimingOrCasting(bool bEntireProcess = false)
            => bEntireProcess ? IsInState("StateCasting") || IsInState("StateCast") : IsInState("StateCasting") || (IsInState("StateCast") && !bJustCast);

        public virtual bool ChooseSpell(Type classToChoose, bool bForceSelection = false) => EnsureWand() != null && Wand.ChooseSpell(classToChoose, bForceSelection);
        public virtual bool HasSpell(Type spellClass) => EnsureWand() != null && Wand.HasSpell(spellClass);

        public virtual void Global_castSpell(Actor aTarget, Vector aTargetOffset, Type spellClass)
        {
            if (!canCast()) return;
            spellTarget = aTarget;
            currentSpell = spellClass;
            EnsureWand()?.OnEvent("OnChargeEnd");
            currentTargetOffset = aTargetOffset;
            playCast(aTarget, aTargetOffset, spellClass);
            if (IsLeadChar() && bIsMainPlayer)
                for (int i = 0; i < 2; i++) (TrailingChar[i]?.KWAIController as HPAIController)?.OnLeadCharCast();   // H3.3 part 5
        }

        public virtual void Global_finalizeSpell() { }

        public virtual void playLockedOn(bool bLocked, Actor aLockTarget)
        {
            bLockedOn = bLocked;
            // Companions: OnLeadCharCursorLock (CompanionSpellTrigger labels) — companion casting, not ported here.
        }

        /// <summary>HGame.HPCharacter.playCast: castReleaseAnim on both cast channels (its finalizeSpell notify casts),
        /// then the incantation: DeliverRandomDialog(GetSpellSound(spellClass), true) (H3.7 T5: "Alohomora!" etc. on
        /// SLOT_Interact, no subtitle). Not the original (labelled): AddAnimNotifys is repeated here (the original adds
        /// the notifies at spawn); a pawn without the release animation casts at once.</summary>
        public virtual void playCast(Actor aTarget = null, Vector aTargetOffset = default, Type spellClass = null)
        {
            AddAnimNotifys();
            if (HasAnim(castReleaseAnim))
            {
                CastPlayAnim(castChannel, castReleaseAnim, castReleaseAnimRate, false);
                CastPlayAnim(castChannel2, castReleaseAnim, castReleaseAnimRate, false);
            }
            else finalizeSpell();   // no animation: cast at once
            var lines = GetSpellSound(spellClass);
            if (this is HPHeroPawn hero) lines = hero.CoopSpellVoiceLines(lines);
            DeliverRandomDialog(lines, true);
        }

        /// <summary>HGame.HPCharacter.GetSpellSound: none.</summary>
        public virtual System.Collections.Generic.List<string> GetSpellSound(Type spellClass = default) => new System.Collections.Generic.List<string>();

        /// <summary>HGame.HPCharacter.blendOutCast: both cast channels freeze where they are and blend to alpha 0 over
        /// fTime, uncovering channel 0 (the idle/walk) again (H3.9 T8: the channels themselves, CastChannels.cs).</summary>
        public virtual void blendOutCast(float fTime)
        {
            float timeAt1 = CastGetAnimTime(castChannel);
            float timeAt2 = CastGetAnimTime(castChannel2);
            CastFreezeAnimAt(timeAt1, castChannel);
            CastFreezeAnimAt(timeAt2, castChannel2);
            CastAnimBlendToAlpha(castChannel, 0f, fTime);
            CastAnimBlendToAlpha(castChannel2, 0f, fTime);
        }

        public override void Global_AnimEnd()
        {
            base.Global_AnimEnd();
        }

        public partial class StateCasting
        {
            /// <summary>StateCasting.BeginState: both cast channels on their bones, the whole-body one blended in only
            /// when standing, castaim looped on both (playCastAim). Companions' OnLeadCharStartAiming: not here.</summary>
            public override void BeginState(Actor a)
            {
                var self = (HPCharacter)a;
                self.CastAnimBlendParams(self.castChannel2, 1f);
                self.CastAnimBlendParams(self.castChannel, 1f);
                if (VSize2D(self.Velocity) == 0f) self.CastAnimBlendToAlpha(self.castChannel2, 1f, self.castHoldAnimTweenTime);
                self.CastAnimBlendToAlpha(self.castChannel, 1f, self.castHoldAnimTweenTime);
                self.playCastAim();
            }
            public override void EndState(Actor a) { }

            public override void castSpell(HPCharacter self, Actor aTarget, Vector aTargetOffset, Type spellClass)
            {
                self.Global_castSpell(aTarget, aTargetOffset, spellClass);
                self.GotoState("StateCast");
            }

            public override void StopCasting(HPCharacter self)
            {
                self.Global_StopCasting();
                self.blendOutCast(self.castUnblendTime);
                (self as KWPawn).OnEvent("StoppedCasting");
                self.GotoState(Name.None);
            }

            /// <summary>StateCasting.Tick: Global.Tick; the whole-body cast channel blends in while standing, out while moving.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HPCharacter)a;
                self.Global_Tick(DeltaTime);
                if (self.bDeleteMe) return;
                self.CastAnimBlendToAlpha(self.castChannel2, VSize2D(self.Velocity) == 0f ? 1f : 0f, self.castHoldAnimTweenTime);
            }

            public override bool canCast(HPCharacter self) => self.bIsMainPlayer && !self.IsUnderCutControl() ? self.bLockedOn : true;
            public override bool CanCastAim(HPCharacter self) => true;
            public override void AnimEnd(Actor a) { ((HPCharacter)a).Global_AnimEnd(); }
        }

        public partial class StateCast
        {
            public override void BeginState(Actor a) { ((HPCharacter)a).bJustCast = false; }

            public override void EndState(Actor a)
            {
                var self = (HPCharacter)a;
                self.blendOutCast(self.castUnblendTime);
                if (self.Controller is HPHeroController hc && hc.Cursor is SpellCursor sc) sc.OnFinishedCast();
            }

            public override bool canCast(HPCharacter self) => false;
            public override bool CanCastAim(HPCharacter self) => false;

            /// <summary>StateCast.Tick: Global.Tick; the whole-body channel by the acceleration (standing: in, moving:
            /// out); leaves (StopCasting) when channel castChannel2 no longer plays the release animation.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HPCharacter)a;
                self.Global_Tick(DeltaTime);
                if (self.bDeleteMe) return;
                self.CastAnimBlendToAlpha(self.castChannel2, VSize2D(self.Acceleration) == 0f ? 1f : 0f, self.castHoldAnimTweenTime);
                if (self.HasAnim(self.castReleaseAnim) && self.CastGetAnimSequence(self.castChannel2) != self.castReleaseAnim) self.StopCasting();
            }

            /// <summary>finalizeSpell (anim notify): the wand casts once.</summary>
            public override void finalizeSpell(HPCharacter self)
            {
                if (!self.bJustCast) self.EnsureWand()?.castSpell(self.spellTarget, self.currentTargetOffset, self.currentSpell);
                self.bJustCast = true;
            }

            /// <summary>StateCast.AnimEnd(0): nothing (the release plays on the cast channels; their end is
            /// HPCharacter.CastChannelAnimEnd).</summary>
            public override void AnimEnd(Actor a) { }

            public override void StopCasting(HPCharacter self)
            {
                self.Global_StopCasting();
                (self as KWPawn).OnEvent("StoppedCasting");
                self.GotoState(Name.None);
            }
        }

        public partial class Mounting
        {
            public override bool canCast(HPCharacter self) => false;
            public override bool CanCastAim(HPCharacter self) => false;
        }
    }

    public partial class HPPawn
    {
        public virtual bool IsDoingKnockBack() => bIsDoingKnockBack;
    }

    public partial class HPHeroPawn
    {
        internal bool HasCoopSpellAccess()
        {
            if (!(Controller is KWHeroController player) || player.PlayerIndex < 0) return false;
            foreach (var actor in XLevel.Actors)
                if (actor is KWHeroController other && other != player && !other.bDeleteMe && other.PlayerIndex >= 0)
                    return true;
            return false;
        }

        internal System.Collections.Generic.List<string> CoopSpellVoiceLines(System.Collections.Generic.List<string> lines)
        {
            if (lines == null || lines.Count == 0 || !HasCoopSpellAccess()) return lines;
            string prefix = this is harry ? "pc_hry_" : this is Ron ? "pc_ron_" : this is Hermione ? "pc_her_" : null;
            return prefix == null ? lines : lines.FindAll(line => line != null && line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>HGame.HPHeroPawn.AddAnimNotifys (event): AnimNotifyBlendOutLanding on LandAnims[1] at frame 1.8 (N10),
        /// finalizeSpell on the release animations and the pickup and throw actions on their prop animations.</summary>
        public override void AddAnimNotifys()
        {
            AddNotifyUe2(LandAnims[1], 1.8f, "AnimNotifyBlendOutLanding");
            AddNotifyUe2(castReleaseAnim, fAnimFrameSpellRelease, "finalizeSpell");
            AddNotifyUe2(FightStanceCastReleaseAnim, fAnimFrameSpellRelease, "finalizeSpell");
            AddNotifyUe2(PickupAnimName, 25f, "HPHeroObjectPickup");
            AddNotifyUe2(ThrowAnimName, 8f, "PlayerThrowCarryingActor");
            base.AddAnimNotifys();   // H3.8: Super (HPPawn: footstep notifies)
        }

        public override bool Global_CanCastAim()
        {
            if (IsDoingKnockBack()) return false;
            bool retvalue = base.Global_CanCastAim();
            if (aHolding != null) return false;
            return retvalue;
        }

        public override bool Global_canCast() => aHolding == null && !IsDoingKnockBack() && base.Global_canCast();

        /// <summary>HGame.HPHeroPawn.GetSpellSound: the hero's incantation lines for the spell class (H3.7 T5).</summary>
        public override System.Collections.Generic.List<string> GetSpellSound(Type spellClass = default)
        {
            bool Is<T>() => spellClass != null && typeof(T).IsAssignableFrom(spellClass);
            if (Is<AlohomoraSpell>()) return AlohomoraSounds_Talk_String;
            if (Is<RictusempraSpell>()) return RictusempraSounds_Talk_String;
            if (Is<LumosSpell>()) return LumosSounds_Talk_String;
            if (Is<SpongifySpell>()) return SpongifySounds_Talk_String;
            if (Is<RetractumSpell>()) return RetractumSounds_Talk_String;
            if (Is<PatronumSpell>()) return PatronumSounds_Talk_String;
            if (Is<LapiforsSpell>()) return LapiforsSounds_Talk_String;
            if (Is<GlaciusSpell>()) return GlaciusSounds_Talk_String;
            if (Is<DepulsoSpell>()) return DepulsoSounds_Talk_String;
            if (Is<VerdimillousSpell>()) return VerdSounds_Talk_String;
            if (Is<DraconisForsSpell>()) return DracoSounds_Talk_String;
            return new System.Collections.Generic.List<string>();
        }
    }

    /// <summary>
    /// Hand port of HGame.WeaponWand (work/hp3/src/HGame/WeaponWand.uc) and the hero wands' HasSpell (HarryWand, RonWand,
    /// HermioneWand): the chosen spell class, the charge spell spawned while aiming, castSpell (spawn/aim/InitSpell/Launch).
    /// **Not ported (presentation):** the lumos light actor, charge emitters and sounds. H3.10: the wand tip is the
    /// evaluated 'tip' bone (<see cref="GetAttachedWandTipLocation"/>).
    /// </summary>
    public partial class WeaponWand
    {
        public override void Global_PostBeginPlay() { }

        public virtual void CreateChosenSpell(bool bShouldCharge)
        {
            var spellClass = GetCurrentSpell() ?? typeof(baseSpell);
            if (currentSpell != null) currentSpell.Destroy();
            currentSpell = null;
            if (bShouldCharge)
            {
                currentSpell = Spawn(spellClass, this, default, Location) as baseSpell;
                currentSpell?.InitSpell(Owner, null, Vector.Zero, 0f, this);
            }
        }

        public virtual void ClientReset() { GotoState("Idle"); }

        /// <summary>
        /// HGame.WeaponWand.GetAttachedWandTipLocation: the origin of the hero's wand's tip bone (WandTipBoneName 'tip') on
        /// this wand's third-person attachment — WeaponAttachment(ThirdPersonActor).GetBoneCoords(...).Origin. H3.10 (owner
        /// feedback T11): the bone is evaluated (HP.Sim Actor.Ue2GetBoneCoords; the attachment brought up to date with its
        /// hand bone first, as UE2 keeps attachments with their base). Without an attachment or the bone, the earlier
        /// approximation stands in (**not the original**, labelled): in front of the caster at hand height.
        /// </summary>
        public virtual Vector GetAttachedWandTipLocation()
        {
            var att = ThirdPersonActor;
            Name tip = (Hp3Game.GetHeroController(XLevel)?.Pawn as HPHeroPawn)?.Wand?.WandTipBoneName ?? WandTipBoneName;
            if (tip.IsNone) tip = WandTipBoneName;
            if (att != null && !att.bDeleteMe)
            {
                att.Ue2UpdateAttachment();
                if (att.Ue2GetBoneCoords(tip, out var c)) return c.Origin;
            }
            if (!(Owner is Pawn p)) return Location;
            GetAxes(p.Rotation, out var X, out var Y, out _);
            return p.Location + X * (p.CollisionRadius + 8f) + Y * 10f + new Vector(0f, 0f, p.CollisionHeight * 0.35f);
        }

        /// <summary>HGame.WeaponWand.AttachActorToWeaponWandBone: A is owned by the third-person attachment and attached to
        /// its WandTipBoneName (H3.10: placed there at once; HP.Sim then keeps it on the evaluated bone every tick).
        /// Without an attachment (not the original): placed at <see cref="GetAttachedWandTipLocation"/>.</summary>
        public virtual bool AttachActorToWeaponWandBone(Actor A)
        {
            if (A == null) return false;
            var att = ThirdPersonActor;
            if (att == null || att.bDeleteMe) { A.SetLocation(GetAttachedWandTipLocation()); return false; }
            A.SetOwner(att);
            att.Ue2UpdateAttachment();
            bool ok = att.AttachToBone(A, WandTipBoneName);
            if (ok) A.Ue2UpdateAttachment();
            return ok;
        }

        public virtual bool ChooseSpell(Type spellClass, bool bForceSelection = false)
        {
            if (!bForceSelection && !HasSpell(spellClass)) return false;
            SetCurrentSpell(spellClass);
            return true;
        }

        public virtual void Global_SetCurrentSpell(Type spellClass)
        {
            if (CurrentSpellClass != spellClass)
            {
                CurrentSpellClass = spellClass;
                if (currentSpell != null) { currentSpell.Destroy(); currentSpell = null; }
            }
        }

        public virtual Type GetCurrentSpell() => CurrentSpellClass;

        public virtual bool HasSpell(Type spellClass)
        {
            if (spellClass == null) return false;
            if (typeof(DraconisForsFireSpell).IsAssignableFrom(spellClass)) return false;
            return true;
        }

        // Creature-only spells still require the creature's own casting path.
        protected bool AllowsCoopSpell(Type spellClass) => spellClass != null && typeof(baseSpell).IsAssignableFrom(spellClass)
            && !typeof(DraconisForsFireSpell).IsAssignableFrom(spellClass) && Owner is HPHeroPawn hero && hero.HasCoopSpellAccess();

        /// <summary>HGame.WeaponWand.castSpell: the current (charged) spell, or a new one of the chosen class, aimed at the
        /// target, initialised and launched.</summary>
        public virtual void castSpell(Actor aTarget = null, Vector aTargetOffset = default, Type spellClass = null)
        {
            var changeToClass = GetCurrentSpell() ?? spellClass;
            if (changeToClass == null) return;
            var R = aTarget != null ? (aTarget.Location + aTargetOffset - Location).Rotation() : Rotation;
            if (currentSpell == null || currentSpell.bDeleteMe) currentSpell = Spawn(changeToClass, this, default, Location, R) as baseSpell;
            else if (currentSpell.GetType() != changeToClass)
            {
                currentSpell.Destroy();
                currentSpell = Spawn(changeToClass, this, default, Location, R) as baseSpell;
            }
            else currentSpell.SetRotation(R);
            LastCastedSpell = currentSpell;
            currentSpell = null;
            if (LastCastedSpell == null) return;
            LastCastedSpell.InitSpell(Owner, aTarget, aTargetOffset, 0f, this);
            LastCastedSpell.Launch();
            GotoState(Name.None);
        }

        public virtual void StartCasting(Type newSpellClass = null)
        {
            ChooseSpell(newSpellClass, true);
            CreateChosenSpell(true);
            GotoState("StateFiring");
        }

        public virtual void StopCasting()
        {
            CreateChosenSpell(false);
            GotoState(Name.None);
        }

        public virtual void StopLastSpell()
        {
            if (currentSpell != null) currentSpell.CompleteDestroy();
            if (LastCastedSpell != null) LastCastedSpell.CompleteDestroy();
        }

        public virtual void ReleasedFire() { }
        public virtual void ReleasedAltFire() { }

        public partial class StateFiring
        {
            public override void BeginState(Actor a) { }
            public override void EndState(Actor a) { }

            public override void OnEvent(WeaponWand self, Name Event)
            {
                if (Event == "OnChargeEnd") { // currentSpell.OnEvent(OnChargeEnd): baseSpell has no OnChargeEnd handling (Actor.OnEvent).
                }
            }

            public override void SetCurrentSpell(WeaponWand self, Type spellClass)
            {
                if (self.CurrentSpellClass != spellClass)
                {
                    self.CurrentSpellClass = spellClass;
                    if (self.currentSpell != null) self.currentSpell.Destroy();
                    var cls = spellClass ?? typeof(baseSpell);
                    self.currentSpell = self.Spawn(cls, self, default, self.Location) as baseSpell;
                    self.currentSpell?.InitSpell(self.Owner, null, Vector.Zero, 0f, self);
                }
                else if (spellClass == null && self.currentSpell == null)
                {
                    self.currentSpell = self.Spawn(typeof(baseSpell), self, default, self.Location) as baseSpell;
                    self.currentSpell?.InitSpell(self.Owner, null, Vector.Zero, 0f, self);
                    self.CurrentSpellClass = null;
                }
            }
        }
    }

    public partial class HarryWand
    {
        public override bool HasSpell(Type spellClass)
        {
            if (spellClass != null && (typeof(DraconisForsSpell).IsAssignableFrom(spellClass) || typeof(LapiforsSpell).IsAssignableFrom(spellClass) || typeof(RetractumSpell).IsAssignableFrom(spellClass))) return AllowsCoopSpell(spellClass);
            return base.HasSpell(spellClass);
        }
    }

    public partial class HermioneWand
    {
        public override bool HasSpell(Type spellClass)
        {
            if (spellClass != null && typeof(RetractumSpell).IsAssignableFrom(spellClass)) return AllowsCoopSpell(spellClass);
            return base.HasSpell(spellClass);
        }
    }

    public partial class RonWand
    {
        public override bool HasSpell(Type spellClass)
        {
            if (spellClass != null && (typeof(DraconisForsSpell).IsAssignableFrom(spellClass) || typeof(LapiforsSpell).IsAssignableFrom(spellClass))) return AllowsCoopSpell(spellClass);
            return base.HasSpell(spellClass);
        }
    }

    /// <summary>
    /// Hand port of HGame.baseSpell (work/hp3/src/HGame/baseSpell.uc): charged on the wand (StateCharge), launched
    /// (StateFlying: PHYS_Projectile from the wand tip toward the camera's view for the player hero, seeking its target
    /// with SeekSpeed), touching: an HPPawn (HandleSpell), a spawner, an HPDecoration that blocks spells, a Trigger whose
    /// vulnerableToClass matches (ProcessTrigger(spell, caster)), else world geometry; SpellLifeTime 8 s.
    /// Effects (H3.4): the charge/fly/hit/hit-wall emitter actors are spawned and faded (drawn by the presentation).
    /// **Not ported (presentation):** cast and hit sounds (Bink audio, H3D3).
    /// </summary>
    public partial class baseSpell
    {
        public virtual void SetDebugMode(bool bOn) { bUseDebugMode = bOn; }

        public virtual void InitSpell(Actor castedBy, Actor CastedAt, Vector CastedAtOffset = default, float CastedChargeAmount = 0f, WeaponWand CastedFromWand = null)
        {
            if (CastedFromWand == null && castedBy != null) SetOwner(castedBy);
            spellCaster = castedBy as Pawn;
            TargetActor = CastedAt;
            TargetOffset = CastedAtOffset;
            SpellWand = CastedFromWand;
            CurrentDir = Rotation.Vector();
            OnSpellInit();
        }

        public virtual void OnSpellInit() { }
        public virtual void OnSpellShutdown() { }
        public override void Global_FellOutOfWorld() { }
        public virtual void PlayCastSound(Actor Instigator) { }

        public virtual bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation)
        {
            var c = GetType();
            if (aHit.vulnerableToClass != null && (aHit.vulnerableToClass.IsAssignableFrom(c) || c.IsAssignableFrom(aHit.vulnerableToClass)))
                return aHit.HandleSpell(this, vHitLocation, spellCaster);
            return false;
        }

        public virtual bool OnSpellHitTrigger(Trigger aHit, Vector vHitLocation) => true;
        /// <summary>baseSpell.OnSpellHitWall: the hit-wall effect (DoSetup, FadeOut 0.7 s).</summary>
        public virtual bool OnSpellHitWall(Actor aWall, Vector HitNormal)
        {
            fxHitWallParticleEffect = SpawnFx(fxHitWallParticleEffectClass);
            if (fxHitWallParticleEffect != null)
            {
                fxHitWallParticleEffect.DoSetup(this);
                fxHitWallParticleEffect.FadeOut(0.7f);
            }
            return true;
        }

        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (Wall != null && Wall.IsA("GridMover")) CreateHitEffects(Wall, Location);
            else if (!OnSpellHitWall(Wall, HitNormal)) return;
            if (fxChargeParticleEffect != null) fxChargeParticleEffect.LightBrightness = 0;
            if (fxFlyParticleEffect != null) fxFlyParticleEffect.LightBrightness = 0;
            OnSpellShutdown();
            Destroy();
        }

        public override void Global_Touch(Actor Other)
        {
            if (Other == null || Other.bDeleteMe) return;
            ProcessTouch(Other, Location);
        }

        static bool Related(Type a, Type b) => a != null && b != null && (b.IsAssignableFrom(a) || a.IsAssignableFrom(b));

        public virtual void Global_ProcessTouch(Actor Other, Vector HitLocation)
        {
            if (Other == Owner || Other == spellCaster || Other is baseSpell || Other.IsA("Emitter") || Other.IsA("ParticleEmitter") || Other is WeaponWand) return;
            if (Other is HPPawn hp)
            {
                if (!OnSpellHitHPawn(hp, HitLocation)) return;
                CreateHitEffects(Other, HitLocation);
            }
            else if (Other.IsA("Hpgenericspawner") && Other.vulnerableToClass != null && Other.vulnerableToClass.IsAssignableFrom(GetType()))
            {
                Other.GotoState("stateHitBySpell");
                CreateHitEffects(Other, HitLocation);
            }
            else if (Other is HPDecoration hd)
            {
                if (!hd.bBlocksSpells) return;
                CreateHitEffects(Other, HitLocation);
            }
            else if (Other is Trigger t && Related(GetType(), Other.vulnerableToClass))
            {
                if (!OnSpellHitTrigger(t, HitLocation)) return;
                CreateHitEffects(Other, HitLocation);
                t.ProcessTrigger(this, spellCaster);
            }
            else if (Other.IsA("GridMover") && Related(GetType(), Other.vulnerableToClass))
            {
                Other.Bump(this);
                CreateHitEffects(Other, HitLocation);
            }
            else
            {
                if (!Other.bBlockPlayers || !Other.bBlockActors) return;
                if (Other.bWorldGeometry) HitWall(-Velocity, Other);
            }
            if (bDeleteMe) return;
            SetPhysics(EPhysics.PHYS_None);
            OnSpellShutdown();
            Destroy();
        }

        public virtual void ScaleParticles(HP.Game.HP3.Engine.Emitter fx, float Scale) { }
        /// <summary>
        /// baseSpell.CreateHitEffects: the hit effect at the actor hit, based on it, turned to face the camera
        /// (Yaw = 16384 + the yaw from the hero camera's start to the spell), DoSetup; first the hit sound (FB1126,
        /// SpellSounds.cs). Not ported: the react effect (empty in the original).
        /// </summary>
        public virtual void CreateHitEffects(Actor ActorHit, Vector vHitLocation)
        {
            PlayHitSound(ActorHit);   // FB1126 T27: the hit sound (SpellSounds.cs)
            if (fxHitParticleEffectClass == null || ActorHit == null) return;
            var R = Rotation;
            R.Roll = 0;
            SetRotation(R);
            fxHitParticleEffect = Spawn(fxHitParticleEffectClass, null, default, ActorHit.Location) as AllSpells;
            if (fxHitParticleEffect == null) return;
            fxHitParticleEffect.SetLocation(ActorHit.Location);
            fxHitParticleEffect.SetBase(ActorHit);
            var hc = Hp3Game.GetHeroController(XLevel);
            if (hc != null) R.Yaw = 16384 + (hc.vCameraStart() - Location).Rotation().Yaw;
            R.Pitch = 0;
            fxHitParticleEffect.SetRotation(R);
            fxHitParticleEffect.DoSetup(this);
        }

        public virtual void SetSpellDirection(Vector Dir)
        {
            CurrentDir = Dir.SafeNormal();
            DesiredRotation = CurrentDir.Rotation();
            SetRotation(DesiredRotation);
            fxFlyParticleEffect?.SetRotation(DesiredRotation);
        }

        public virtual Vector GetTargetHitLocation() => TargetActor.Location + TargetOffset;

        public virtual void UpdateRotationWithSeeking(float fTimeDelta)
        {
            if (TargetActor == null || TargetActor.bDeleteMe) return;
            var TargetDir = (GetTargetHitLocation() - Location).SafeNormal();
            // Default.SpellLifeTime is 8 for every spell class; Default.SeekSpeed per class.
            if (SpellLifeTime < 8f * 0.8f) SeekSpeed += 2f * DefaultSeekSpeed(GetType()) * fTimeDelta;
            CurrentDir += (TargetDir - CurrentDir) * Math.Min(1f, SeekSpeed * fTimeDelta);
            CurrentDir = CurrentDir.SafeNormal();
            DesiredRotation = CurrentDir.Rotation();
            SetRotation(DesiredRotation);
            Velocity = CurrentDir * Speed;
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, float> _seekDefaults = new System.Collections.Concurrent.ConcurrentDictionary<Type, float>();
        static float DefaultSeekSpeed(Type t) => _seekDefaults.GetOrAdd(t, k => ((baseSpell)Activator.CreateInstance(k)).SeekSpeed);

        public virtual void Launch()
        {
            SetCollision(true, bBlockActors, bBlockPlayers);
            bCollideWorld = true;
            GotoState("StateFlying");
        }

        public virtual void CompleteDestroy()
        {
            Destroy();
            fxHitParticleEffect?.Kill();
            fxHitWallParticleEffect?.Kill();
            fxReactParticleEffect?.Kill();
        }

        /// <summary>baseSpell.Destroyed: the fly and charge effects fade out over FadeOutTime.</summary>
        public override void Global_Destroyed()
        {
            if (fxFlyParticleEffect != null && !fxFlyParticleEffect.bDeleteMe)
            {
                fxFlyParticleEffect.FadeOut(FadeOutTime);
                if (!bUseFlyFXForChargeFX) fxFlyParticleEffect.LightBrightness = 0;
            }
            if (fxChargeParticleEffect != null && !fxChargeParticleEffect.bDeleteMe) fxChargeParticleEffect.FadeOut(FadeOutTime);
        }

        public partial class StateCharge
        {
            /// <summary>baseSpell.StateCharge.BeginState: on the wand's tip bone, PHYS_Trailer, the charge (or fly) effect.</summary>
            public override void BeginState(Actor a)
            {
                var self = (baseSpell)a;
                // H3.10: PHYS_Trailer as the original; set before the attachment because HP.Sim's setPhysics drops the base
                // of a non-walking actor (UE2 keeps an attachment's base — order swapped, **labelled**). Owner WeaponWand:
                // attached to the wand's 'tip' bone (AttachActorToWeaponWandBone), else based on the owner.
                self.SetPhysics(EPhysics.PHYS_Trailer);
                if (self.Owner is WeaponWand w) w.AttachActorToWeaponWandBone(self);
                else self.SetBase(self.Owner);
                // H3.4: the charge effect (or the fly effect for bUseFlyFXForChargeFX spells).
                if (self.bUseFlyFXForChargeFX)
                {
                    if (self.fxFlyParticleEffect == null && self.fxFlyParticleEffectClass != null)
                    {
                        self.fxFlyParticleEffect = self.SpawnFx(self.fxFlyParticleEffectClass) as SpellFlyEmitter;
                        self.fxChargeParticleEffect?.DoSetup(self);   // as the original: the charge effect (None here)
                    }
                }
                else if (self.fxChargeParticleEffect == null && self.fxChargeParticleEffectClass != null)
                {
                    self.fxChargeParticleEffect = self.SpawnFx(self.fxChargeParticleEffectClass);
                    if (self.fxChargeParticleEffect != null)
                    {
                        self.fxChargeParticleEffect.DoSetup(self);
                        self.fxChargeParticleEffect.FadeIn(self.FadeOutTime);
                    }
                }
            }

            /// <summary>StateCharge.Tick: Global.Tick (H3.10: the spell stays on the wand tip through its bone attachment).</summary>
            public override void Tick(Actor a, float DeltaTime) => ((baseSpell)a).Global_Tick(DeltaTime);

            public override void EndState(Actor a)
            {
                var self = (baseSpell)a;
                if (!self.bUseFlyFXForChargeFX && self.fxChargeParticleEffect != null && !self.fxChargeParticleEffect.bDeleteMe)
                    self.fxChargeParticleEffect.FadeOut(self.FadeOutTime);
            }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (baseSpell)a;
                if (self.fxFlyParticleEffect == null && self.fxFlyParticleEffectClass != null)
                {
                    self.fxFlyParticleEffect = self.SpawnFx(self.fxFlyParticleEffectClass) as SpellFlyEmitter;
                    self.fxFlyParticleEffect?.DoSetup(self);
                }
                self.SetPhysics(EPhysics.PHYS_Projectile);
                if (self.SpellWand != null) self.SetLocation(self.SpellWand.GetAttachedWandTipLocation());
                if (self.TargetActor != null)
                {
                    var Player = Hp3Game.GetHeroController(self.XLevel);
                    if (self.spellCaster == self.XLevel.Level.PlayerHeroActor && Player != null && Player == self.spellCaster.Controller)
                        self.vOrigTargetDir = Player.rCameraRot().Vector();
                    else
                        self.vOrigTargetDir = (self.TargetActor.Location - self.Location).SafeNormal();
                    self.SetSpellDirection(self.vOrigTargetDir);
                    if (self.bAddPawnVel && self.spellCaster != null)
                        self.Speed += Math.Max(Vector.Dot(self.spellCaster.Velocity, self.vOrigTargetDir), 0f);
                }
                self.Velocity = self.Rotation.Vector() * self.Speed;
                self.PlayFlyingCastSound();   // FB1126 T27: PlaySound(CastSound, SLOT_None, 1.0) (SpellSounds.cs)
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (baseSpell)a;
                if ((self.SpellLifeTime -= DeltaTime) < 0f)
                {
                    self.OnSpellShutdown();
                    self.Destroy();
                    return;
                }
                self.UpdateRotationWithSeeking(DeltaTime);
            }
        }
    }

    /// <summary>HGame.AlohomoraSpell (work/hp3/src/HGame/AlohomoraSpell.uc): reacts only to pawns whose vulnerableToClass is
    /// exactly this class.</summary>
    public partial class AlohomoraSpell
    {
        public override void Global_PostBeginPlay() { base.Global_PostBeginPlay(); }
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(HPPawn aHit, Vector vHitLocation)
            => aHit.vulnerableToClass == GetType() && aHit.HandleSpell(this, vHitLocation, null);
    }

    /// <summary>Hand port of HGame.SpellTrigger (work/hp3/src/HGame/SpellTrigger.uc). Retractum (StateRetractum,
    /// HPHeroPawn.DoPreRetractum): H3.5, Retractum.cs.</summary>
    public partial class SpellTrigger
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (fSpellEndSize <= 0f) fSpellEndSize = CollisionRadius;
        }

        public override void Activate(Actor Other, Pawn Instigator)
        {
            if (bCallHandleSpellOnHPawnOwner && Owner is HPPawn hp && Other is baseSpell bs) hp.HandleSpell(bs, Other.Location, Instigator);
            if (vulnerableToClass != null && typeof(RetractumSpell).IsAssignableFrom(vulnerableToClass))
            {
                // H3.5: Carpe Retractum pulls the trigger (Retractum.cs: HPHeroPawn.StateRetractum 'prepare').
                GotoState("StateRetractum");
                TriggerOther = Other;
                TriggerInst = Instigator;
                (Instigator as HPHeroPawn)?.DoPreRetractum(this);
                if (!bTriggerAfterTime) base.Activate(TriggerOther, TriggerInst);
                return;
            }
            base.Activate(Other, Instigator);
        }

        /// <summary>Super.Activate (KWTrigger) for the state code of StateRetractum.</summary>
        internal void ActivateBase(Actor Other, Pawn Instigator) => base.Activate(Other, Instigator);

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (Other is baseSpell bs) EventInstigator = bs.spellCaster;
            base.Global_Trigger(Other, EventInstigator);
        }

        public override bool HandleReTriggerDelay(Actor Other)
        {
            bProjTarget = false;
            fHandleRetriggerDelayTime = Level.TimeSeconds;
            return base.HandleReTriggerDelay(Other);
        }

        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (fHandleRetriggerDelayTime != 0f && Level.TimeSeconds - fHandleRetriggerDelayTime >= ReTriggerDelay)
            {
                fHandleRetriggerDelayTime = 0f;
                bProjTarget = true;
            }
        }
    }
}
