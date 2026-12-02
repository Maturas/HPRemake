using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.HPParticle;
using static HP.Sim.UScript;

// H2.3: casting — aim (LeftMouse = AltFire), the spell cursor's lock-on, release → the Harry anim channel's 'Cast' animation
// whose notify casts, the wand's spell projectile seeking the target, spell triggers. Ported from hgame.harry (aiming part),
// hgame.cHarryAnimChannel, hgame.SpellCursor, hgame.baseWand, hgame.baseSpell, hgame.spellFlipendo, hgame.spellTrigger.
// Presentation-only pieces (particle sizes/colours, the gesture sprite's texture, sounds' volumes) are kept as data or
// skipped where the simulation does not read them; noted per function.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// Engine.Actor.CreateAnimChannel (native 265) as harry.PostBeginPlay uses it: spawn the channel (owner Harry, his
        /// location/rotation, his mesh, DT_None, not colliding) animating the bones from RootBone down; its animation
        /// notifies call the channel (the 'Cast' animation's notify casts). **uncertain**: the native's spawn details (as
        /// HP1's port); only the channel's animation state is used.
        /// </summary>
        public cHarryAnimChannel CreateHarryAnimChannel(Name RootBone)
        {
            var ch = (cHarryAnimChannel)Spawn(typeof(cHarryAnimChannel), this, default, Location, Rotation);
            if (ch == null) return null;
            ch.Mesh = Mesh;
            ch.DrawType = EDrawType.DT_None;
            ch.SetCollision(false, false, false);
            ch.bAnimNotify = true;
            ch.RootBoneName = RootBone;
            return ch;
        }

        /// <summary>
        /// Engine.PlayerPawn TravelPostAccept, hgame.harry's: a Harry without inventory gets a baseWand as his weapon
        /// (BecomeItem / AddInventory / WeaponSet / GiveAmmo: Inventory.cs, H2.12); the travelled HUD
        /// counters back into the status manager (CopyAllStatusFromHarryToManager); cards he owns leave
        /// the level; the arrival SmartStart for PreviousLevelName (place, rotation, optional level save). The loading
        /// screen flag is presentation. Called by the host after possession (UE1 ULevel::SpawnPlayActor does it after login).
        /// </summary>
        public virtual void TravelPostAccept()
        {
            if (Weapon == null) baseWand.GiveToOwner(this, Spawn<baseWand>(this));   // H2.12: BecomeItem, AddInventory, WeaponSet, GiveAmmo
            if (managerStatus != null) CopyAllStatusFromHarryToManager();
            if (managerStatus != null)
                ((StatusGroupWizardCards)managerStatus.GetStatusGroup(typeof(StatusGroupWizardCards))).RemoveHarryOwnedCardsFromLevel(null);
            Director?.OnPlayerTravelPostAccept();   // H2.12
            foreach (var Ch in AllActors<Characters>()) Ch.SetEverythingForTheDuel();   // H2.9: the duel vendors
            if (!string.IsNullOrEmpty(PreviousLevelName))
            {
                foreach (var sp in AllActors<SmartStart>())
                {
                    if (!string.IsNullOrEmpty(sp.PreviousLevelName) && string.Equals(sp.PreviousLevelName, PreviousLevelName, StringComparison.OrdinalIgnoreCase))
                    {
                        RegisterLoadOverlaps();
                        SetLocation(sp.Location);
                        SetRotation(sp.Rotation);
                        if (sp.bDoLevelSave) ((harry)Level.PlayerHarryActor).SaveGame();
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Not the original (engine rule not RE'd, **uncertain**): the actors Harry's placed spot already overlaps when he
        /// arrives count as touching without a Touch event, so the SmartStart move (FarMoveActor → CheckEncroachment with
        /// touch notify, Engine.dll!0x103b3840) does not "enter" them. Golden hub_transition_a: Grounds_hub's placed Harry
        /// and its SmartStart from Entryhall_hub both lie in Trigger7 (TT_PlayerProximity, event → the TriggerChangeLevel
        /// back to Entryhall_hub); the original arrives without firing it. Where UGameEngine::LoadMap (!0x103a5430) or
        /// SpawnPlayActor sets this up is open.
        /// </summary>
        void RegisterLoadOverlaps()
        {
            if (XLevel == null || !bCollideActors) return;
            foreach (var a in XLevel.Actors)
            {
                if (a == null || a == this || a.bDeleteMe || !a.bCollideActors || a == Level || !IsOverlapping(a)) continue;
                int mine = Array.IndexOf(Touching, null), theirs = Array.IndexOf(a.Touching, null);
                if (mine < 0 || theirs < 0 || Array.IndexOf(Touching, a) >= 0) continue;
                Touching[mine] = a;
                a.Touching[theirs] = this;
            }
        }

        baseWand Wand => Weapon as baseWand;

        /// <summary>
        /// Pawn.WeaponLoc/WeaponRot (the hand bone) with the anim channel's upper-body pose while Harry combines with it. Not
        /// the original: the engine computes these while drawing the previous frame; here when the script reads them (as
        /// HP1's baseHarry.UpdateHandCoords).
        /// </summary>
        /// <summary>The upper-body channel's pose for bone queries (the bone trailer), as <see cref="UpdateHandCoords"/>.</summary>
        public override void GetAnimOverlay(out Name sequence, out float frame, out Name rootBone)
        {
            var ch = HarryAnimChannel;
            if (ch != null && !ch.bDeleteMe && HarryAnimType == EAnimType.AT_Combine && !ch.AnimSequence.IsNone)
            {
                sequence = ch.AnimSequence; frame = ch.AnimFrame; rootBone = ch.RootBoneName;
                return;
            }
            base.GetAnimOverlay(out sequence, out frame, out rootBone);
        }

        public void UpdateHandCoords()
        {
            var ch = HarryAnimChannel;
            if (ch != null && !ch.bDeleteMe && HarryAnimType == EAnimType.AT_Combine && !ch.AnimSequence.IsNone)
                UpdateWeaponCoords(ch.AnimSequence, ch.AnimFrame, ch.RootBoneName);
            else UpdateWeaponCoords();
        }

        /// <summary>hgame.harry.AltFire (exec, LeftMouse): throw a carried actor, else start aiming with the wand.</summary>
        public virtual void Global_AltFire(float f)
        {
            if (HarryAnimChannel != null && HarryAnimChannel.IsCarryingActor())
            {
                if (!bThrow && IsInState("PlayerWalking"))
                {
                    HarryAnimChannel.GotoStateThrow();
                    bThrow = true;
                }
            }
            else if (Wand != null && CarryingActor == null && !bIsAiming)
            {
                Wand.bPointing = true;
                StartAiming(bHarryUsingSword);
            }
        }

        /// <summary>hgame.harry.StartAiming (global): nothing (PlayerWalking aims).</summary>
        public virtual void Global_StartAiming(bool in_bHarryUsingSword) { }

        /// <summary>hgame.harry.StopAiming: channel idle, replace animations, casting vars and cursor off.</summary>
        public virtual void StopAiming()
        {
            if (CarryingActor != null) return;
            HarryAnimChannel?.GotoState("stateIdle");
            HarryAnimType = EAnimType.AT_Replace;
            TurnOffCastingVars();
            TurnOffSpellCursor();
            if (bHarryUsingSword) StopSound("HPSounds.Magic_sfx.sword_buildup");
        }

        /// <summary>hgame.harry.TurnOffCastingVars.</summary>
        public virtual void TurnOffCastingVars()
        {
            bIsAiming = false;
            bIsAimingWithCharge = false;
        }

        /// <summary>hgame.harry.TurnOffSpellCursor: charge off, cursor off, run speed back.</summary>
        public virtual void TurnOffSpellCursor()
        {
            bIsAimingWithCharge = false;
            Wand?.StopChargingSpell();
            SpellCursor?.TurnTargetingOff();
            GroundSpeed = GroundRunSpeed;
        }

        /// <summary>hgame.harry.TurnOnCastingVars: aiming; the wand charges only in duels (Rictusempra/Mimblewimble).</summary>
        public virtual void TurnOnCastingVars(bool in_bHarryUsingSword)
        {
            bIsAiming = true;
            bIsAimingWithCharge = true;
            if (bInDuelingMode)
                Wand?.StartChargingSpell(CurrentDuelSpell != 2, in_bHarryUsingSword, DuelSpells[CurrentDuelSpell]);
            else Wand?.StartChargingSpell(false, in_bHarryUsingSword);
        }

        /// <summary>hgame.harry.makeTarget: the spell cursor starts seeking.</summary>
        public virtual void makeTarget()
        {
            if (SpellCursor == null) { GotoState("PlayerWalking"); return; }
            SpellCursor.TurnTargetingOn();
        }

        /// <summary>hgame.harry.StartAimSoundFX.</summary>
        public virtual void StartAimSoundFX()
        {
            if (bInDuelingMode && CurrentDuelSpell == 2) return;
            PlaySound("HPSounds.Magic_sfx.Spell_aim");
            PlaySound(bInDuelingMode && CurrentDuelSpell == 1 ? "HPSounds.Magic_sfx.Dueling_MIM_buildup" : "HPSounds.Magic_sfx.spell_loop_nl");
        }

        /// <summary>hgame.harry.StopAimSoundFX.</summary>
        public virtual void StopAimSoundFX()
        {
            StopSound("HPSounds.Magic_sfx.spell_dud");
            StopSound(bInDuelingMode && CurrentDuelSpell == 1 ? "HPSounds.Magic_sfx.Dueling_MIM_buildup" : "HPSounds.Magic_sfx.spell_loop_nl");
        }

        /// <summary>
        /// hgame.harry.Cast (from the channel's 'Cast' notify): at the cursor's locked target (a boss / sword cast is a later
        /// chunk), then the cursor off. H2.9 duels: hit recently (fTimeAfterHit) → no spell, only (after 1 s) one of
        /// Harry's duel lines for the selected spell; else the duel spell at the opponent, aimed along the invisible cursor.
        /// </summary>
        public virtual void Cast()
        {
            if (fTimeAfterHit > 0f)
            {
                if (fTimeAfterHit > 1.0f && bInDuelingMode)
                {
                    string SpellIncantation = "";
                    if (CurrentDuelSpell == 0) SpellIncantation = new[] { "04", "05", "12", "13", "14", "15" }[Rand(6)];
                    else if (CurrentDuelSpell == 1) SpellIncantation = new[] { "06", "07", "08", "09", "10", "11" }[Rand(6)];
                    else if (CurrentDuelSpell == 2) SpellIncantation = new[] { "01", "02", "03" }[Rand(3)];
                    if (SpellIncantation != "") SpellIncantation = "PC_Hry_HryDuelMW_" + SpellIncantation;
                    if (SpellIncantation != "" && XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + SpellIncantation, out var snd, out _))
                        PlaySound(snd, SoundSlot.Talk, 0.75f, true);
                }
                return;
            }
            if (BossTarget != null) Target = BossTarget;
            // Not the original (L69): a modern boss fight casts where the crosshair is (no auto-aim at the boss).
            if (BossTarget != null && ModernActive) { ModernBossCast(); return; }
            var w = Wand;
            if (w == null) return;
            if (!w.bAutoSelectSpell)
            {
                w.CastSpell(BossTarget, Vector.Zero);
                if (w.LastCastedSpell != null) w.LastCastedSpell.SeekSpeed *= 0.25f;   // Accessed None if the spawn failed
            }
            else if (bInDuelingMode)
            {
                // Not the original (experimental PvP, H2.11): in a PvP duel the spell is cast at the other player.
                w.CastSpell(PvpRival != null ? (Actor)PvpRival : DuelOpponent, default, DuelSpells[CurrentDuelSpell]);
                w.LastCastedSpell?.SetSpellDirection(SpellCursor.Location - w.LastCastedSpell.Location);   // Accessed None if the spawn failed
                if (PvpRival != null && DuelSpells[CurrentDuelSpell] != typeof(spellDuelExpelliarmus)) PvpDuel.Find(XLevel)?.Count(this, true, false, false);
            }
            else if (bHarryUsingSword) w.CastSpell(null, default, typeof(spellSwordFire));   // H2.10 (Basilisk.cs)
            else if (SpellCursor.IsLockedOn()) w.CastSpell(SpellCursor.aCurrentTarget, SpellCursor.vTargetOffset);
            TurnOffSpellCursor();
        }

        /// <summary>
        /// hgame.harry.HandleSpellIncantationSound: Harry says the spell (PlayIncantationEmoteSound) and its cast sound plays
        /// (PlaySpellCastSound). Owner feedback L30 (2026-11-14): this was an empty stub, so Harry never said the spell's
        /// name. In a duel Harry stays quiet while the opponent may still be talking (H2.9).
        /// </summary>
        public virtual void HandleSpellIncantationSound(ESpellType SpellType)
        {
            if (bInDuelingMode && DuelOpponent is Duellist d && d.TimeLeftUntilSafeToSayAComment(true) > 0f) return;
            PlayIncantationEmoteSound(SpellType);
            PlaySpellCastSound(SpellType);
        }

        /// <summary>
        /// hgame.harry.PlayIncantationEmoteSound: one of the spell's lines (Rand(3) of PC_Hry_SpellCast_0Na..c; as Goyle
        /// Rand(2) of his lines — the third case label of each Goyle switch repeats 1 and is unreachable, kept so), played
        /// on SLOT_Talk at volume 0.75 without override. Expelliarmus picks a line, then clears it (silent), as written.
        /// </summary>
        public virtual void PlayIncantationEmoteSound(ESpellType SpellType)
        {
            string id = "";
            if (bIsGoyle)
            {
                string[] g = null;
                switch (SpellType)
                {
                    case ESpellType.SPELL_Alohomora: g = new[] { "PC_AsG_Adv7aSlyth_20", "PC_AsG_Emote_12" }; break;
                    case ESpellType.SPELL_Flipendo: g = new[] { "PC_AsG_Adv7aSlyth_19", "PC_AsG_Emote_08" }; break;
                    case ESpellType.SPELL_Lumos: g = new[] { "PC_AsG_Adv7aSlyth_21", "PC_AsG_Emote_09" }; break;
                    case ESpellType.SPELL_Skurge: g = new[] { "PC_AsG_Adv7aSlyth_23", "PC_AsG_Emote_10" }; break;
                    case ESpellType.SPELL_Diffindo: g = new[] { "PC_AsG_Adv7aSlyth_22", "PC_AsG_Emote_11" }; break;
                    case ESpellType.SPELL_Rictusempra:
                    case ESpellType.SPELL_DuelRictusempra: g = new[] { "PC_AsG_Adv7aSlyth_18", "PC_AsG_Emote_07" }; break;
                }
                if (g != null) id = g[Rand(2)];
            }
            else
            {
                int n = 0;
                switch (SpellType)
                {
                    case ESpellType.SPELL_Alohomora: n = 1; break;
                    case ESpellType.SPELL_Flipendo: n = 2; break;
                    case ESpellType.SPELL_Lumos: n = 3; break;
                    case ESpellType.SPELL_Skurge: n = 4; break;
                    case ESpellType.SPELL_Diffindo: n = 5; break;
                    case ESpellType.SPELL_Rictusempra:
                    case ESpellType.SPELL_DuelRictusempra: n = 6; break;
                    case ESpellType.SPELL_Spongify: n = 7; break;
                    case ESpellType.SPELL_DuelMimblewimble: n = 8; break;
                    case ESpellType.SPELL_DuelExpelliarmus: n = 9; break;
                }
                if (n > 0) id = "PC_Hry_SpellCast_0" + n + (char)('a' + Rand(3));
                if (SpellType == ESpellType.SPELL_DuelExpelliarmus) id = "";
            }
            if (id != "" && XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + id, out var snd, out _))
                PlaySound(snd, SoundSlot.Talk, 0.75f, true);
        }

        /// <summary>hgame.harry.PlaySpellCastSound: the spell's cast sound (Magic_sfx.cast_*) on SLOT_None.</summary>
        public virtual void PlaySpellCastSound(ESpellType SpellType)
        {
            string s = null;
            switch (SpellType)
            {
                case ESpellType.SPELL_Alohomora: s = "cast_Alohomora"; break;
                case ESpellType.SPELL_Flipendo: s = "cast_Flipendo"; break;
                case ESpellType.SPELL_Lumos: s = "cast_Lumos"; break;
                case ESpellType.SPELL_Skurge: s = "cast_Skurge"; break;
                case ESpellType.SPELL_Diffindo: s = "cast_Diffindo"; break;
                case ESpellType.SPELL_Spongify: s = "cast_Spongify"; break;
                case ESpellType.SPELL_Rictusempra:
                case ESpellType.SPELL_DuelRictusempra: s = "cast_Rictusempra"; break;
                case ESpellType.SPELL_DuelMimblewimble: s = "cast_Mimblewimble"; break;
            }
            if (s != null) PlaySound(new ObjRef("HPSounds.Magic_sfx." + s), SoundSlot.None);
        }

        /// <summary>
        /// hgame.harry.PlayerWalking.PlayerTick, the aiming block: LeftMouse released while the channel aims → stop the aim
        /// sounds; in a duel the duel cast (Expelliarmus: the swoosh and stateDefenceCast; else stateDuelingCast); locked on →
        /// the channel's cast (stateCast), else cancel (stateCancelCasting + StopAiming).
        /// </summary>
        internal void PlayerTickAiming()
        {
            if (!(bIsAiming && HarryAnimChannel != null && HarryAnimChannel.IsInState("stateCasting") && bAltFire == 0)) return;
            StopAimSoundFX();
            if (bInDuelingMode)
            {
                if (DuelSpells[CurrentDuelSpell] == typeof(spellDuelExpelliarmus))
                {
                    PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_EXP_swoosh"));
                    HarryAnimChannel.GotoState("stateDefenceCast");
                }
                else HarryAnimChannel.GotoState("stateDuelingCast");
                return;
            }
            if (SpellCursor.IsLockedOn() || (bHarryUsingSword && Wand.SwordChargedUpEnough()) || !Wand.bAutoSelectSpell)
            {
                HarryAnimChannel.GotoState("stateCast");
                if (bCastFastSpells)
                {
                    AnimFrame = 0.09f;
                    AnimRate = 3.0f;
                }
            }
            else
            {
                HarryAnimChannel.GotoState("stateCancelCasting");
                StopAiming();
            }
        }

        /// <summary>hgame.harry.PlayerWalking.StartAiming: casting vars, aim sound, cursor seeking, channel aims, combine.</summary>
        internal void PlayerWalkingStartAiming(bool in_bHarryUsingSword)
        {
            if (bIsAiming || CarryingActor != null) return;
            TurnOnCastingVars(in_bHarryUsingSword);
            bJustFired = false;
            bJustAltFired = false;
            if (in_bHarryUsingSword) PlaySound("HPSounds.Magic_sfx.sword_buildup");
            else
            {
                StartAimSoundFX();
                makeTarget();
            }
            HarryAnimChannel?.GotoStateCasting(in_bHarryUsingSword);
            HarryAnimType = EAnimType.AT_Combine;
        }
    }

    /// <summary>Hand port of hgame.cHarryAnimChannel (idle / aim / cast / cancel; the other reactions are later chunks).</summary>
    public partial class cHarryAnimChannel
    {
        /// <summary>The channel's root bone (CreateAnimChannel's RootBone; native data, not a script variable).</summary>
        public Name RootBoneName;   // in the snapshot: the hand coords read it (H2.12: Duel maps round trip)

        harry H => Owner as harry;

        public virtual void GotoStateThrow() => GotoState("stateThrow");
        public virtual bool GotoStateCasting(bool in_bHarryUsingSword) { GotoState("stateCasting"); return false; }
        public virtual bool IsCarryingActor() => IsInState("statePickupItem") || IsInState("stateThrow");
        public virtual bool Global_CanPickSomethingUp() => true;
        public virtual bool Global_PlayHarryMovementAnims() => true;

        /// <summary>hgame.cHarryAnimChannel.Cast (the 'Cast' animation's notify).</summary>
        public virtual void Cast() => H?.Cast();

        /// <summary>state stateIdle (auto): Harry plays his idle.</summary>
        public partial class stateIdle
        {
            public override void BeginState(Actor a) => ((cHarryAnimChannel)a).H?.PlayIdle();
        }

        /// <summary>state stateCasting: combine; loop the aim animation (sword / duel / CastAim).</summary>
        public partial class stateCasting
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                var h = self.H;
                if (h == null) return Stop;
                h.HarryAnimType = EAnimType.AT_Combine;
                if (h.bHarryUsingSword) self.LoopAnim("swordaim", 1f, 0.2f);
                else if (h.bInDuelingMode) self.LoopAnim("duel_charge", 1f, 0.2f);
                else self.LoopAnim("CastAim", 1f, 0.2f);
                return Stop;
            }
        }

        /// <summary>state stateCancelCasting: a random idle, then StopAiming.</summary>
        public partial class stateCancelCasting
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                var h = self.H;
                switch (pc)
                {
                    case 0:
                        h.CurrIdleAnimName = h.GetCurrIdleAnimName();
                        self.PlayAnim(h.CurrIdleAnimName, 1f, 0.25f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        h.StopAiming();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateCast: the 'Cast' animation at rate 2 (its notify casts), then StopAiming.</summary>
        public partial class stateCast
        {
            public override void BeginState(Actor a)
            {
                var self = (cHarryAnimChannel)a;
                if (self.H != null && self.H.bHarryUsingSword) self.PlayAnim("SwordCast", 1.5f, 0.1f);
                else self.PlayAnim("Cast", 2.0f, 0.1f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.H?.StopAiming();
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.SpellCursor: the line from the camera target along the camera's forward (look-at distance +
    /// fLOS_Distance), stopped by the world; the first Pawn / GridMover / spellTrigger on it with a spell Harry knows is the
    /// possible target; seeking locks on (the wand chooses the target's spell); a lock holds while it is still found or in
    /// the camera's ±60° view. The sparkle look (colours, sizes) is presentation.
    /// </summary>
    public partial class SpellCursor
    {
        /// <summary>hgame.SpellCursor.PreBeginPlay: player 1's Harry, the gesture sprite.</summary>
        public override void Global_PreBeginPlay()
        {
            PlayerHarry = Level.PlayerHarryActor as harry;
            // Not the original (co-op, owner 2026-11-12): a partner's cursor aims from its own Harry and camera.
            if (Owner is harry own && own.PlayerIndex >= 1) PlayerHarry = own;
            SpellGesture = Spawn<GestureSprite>();
        }

        /// <summary>hgame.SpellCursor.Destroyed.</summary>
        public override void Global_Destroyed()
        {
            SpellGesture?.Destroy();
            base.Global_Destroyed();
        }

        public virtual bool IsLockedOn() => aCurrentTarget != null;

        /// <summary>hgame.SpellCursor.CanCameraSeeYouInFOV: within 1.25 × fLOS_Distance and ±rOutsideFOV of the camera's yaw.</summary>
        public virtual bool CanCameraSeeYouInFOV(int rOutsideFOV, Vector Pos)
        {
            var cam = PlayerHarry.Cam;
            var Dir = Pos - cam.Location;
            if (aCurrentTarget is spellTrigger st && st.bHitJustFromFront && !IsHarryFacingTarget(aCurrentTarget)) return false;
            if (Dir.Size() > fLOS_Distance * 1.25f) return false;
            var r = new Rotator(0, cam.Rotation.Yaw - rOutsideFOV, 0);
            if (Vector.Dot(r.Vector(), Dir) > 0f)
            {
                r.Yaw = cam.Rotation.Yaw + rOutsideFOV;
                if (Vector.Dot(r.Vector(), Dir) > 0f) return true;
            }
            return false;
        }

        /// <summary>hgame.SpellCursor.IsHarryFacingTarget: the camera looks against the target's facing.</summary>
        public virtual bool IsHarryFacingTarget(Actor aTarget)
        {
            var X = aTarget.Rotation.Vector();
            return Vector.Dot(PlayerHarry.Cam.vForward, X) < 0f;
        }

        /// <summary>hgame.SpellCursor.UpdateCursor.</summary>
        public virtual void UpdateCursor(bool bJustStopAtClosestPawnOrWall = false)
        {
            // A cursor without a Harry (the front-end map Entry.unr): every PlayerHarry read is Accessed None in the
            // original (none / false, the trace goes nowhere); the port stops here instead of throwing.
            if (PlayerHarry == null) return;
            // Not the original (modern controls, L17): the line from the shoulder pivot along the view; the sparkles hidden
            // (the presentation draws a crosshair), the spell sign stays.
            bool modern = PlayerHarry.ModernActive;
            // Sword aiming leaves the cursor idle after a cast, while the modern crosshair still needs a live trace.
            if (PlayerHarry.bHarryUsingSword && bSpellCursorAlwaysOn) bEmit = !modern && !bInvisibleCursor;
            else if (modern && (PlayerHarry.bHarryUsingSword || !IsInState("stateIdle"))) bEmit = false;
            else if (!bEmit && !bInvisibleCursor) return;
            var cam = PlayerHarry.Cam;
            aPossibleTarget = null;
            bHitSomething = false;
            vLOS_Start = cam.CamTarget.Location;
            Vector vTraceStart = cam.Location;
            if (modern)
            {
                vLOS_Start = PlayerHarry.ModernPivot();
                vTraceStart = vLOS_Start;
                vLOS_End = vLOS_Start + PlayerHarry.ModernAimDir() * (fLOS_Distance + ModernAim.ShoulderRight);
            }
            else if (PlayerHarry.bInDuelingMode) vLOS_End = PlayerHarry.Location + PlayerHarry.Rotation.Vector() * fLOS_Distance;
            else if (PlayerHarry.bHarryUsingSword) vLOS_End = cam.Location + (cam.Rotation + PlayerHarry.AimRotOffset).Vector() * (cam.CurrentSet.fLookAtDistance + fLOS_Distance);
            else vLOS_End = cam.Location + cam.vForward * (cam.CurrentSet.fLookAtDistance + fLOS_Distance);
            vLOS_Dir = Normal(vLOS_End - vLOS_Start);
            var HitActor = Trace(out vHitLocation, out vHitNormal, vLOS_End, vTraceStart, bCollideActors);
            if (HitActor != null && !(HitActor is harry))
            {
                bHitSomething = true;
                vLOS_End = vHitLocation + vLOS_Dir * 5.0f;
            }
            bool bHitActor = false;
            Vector vFirstHitPos = default;
            foreach (var h in TraceActors(vLOS_End, vLOS_Start))
            {
                var A = h.Actor;
                vHitLocation = h.Location;
                vHitNormal = h.Normal;
                if (A == Owner || A is harry || (!(A is Pawn) && !A.IsA("GridMover") && !(A is spellTrigger))) continue;
                if (!bHitActor && !A.bHidden)
                {
                    bHitSomething = true;
                    bHitActor = true;
                    vFirstHitPos = vHitLocation;
                }
                if (A.eVulnerableToSpell == ESpellType.SPELL_None) continue;
                if (PlayerHarry.IsInSpellBook(A.eVulnerableToSpell) || bJustStopAtClosestPawnOrWall)
                {
                    if (A is spellTrigger st)
                    {
                        if (!st.bInitiallyActive) continue;
                        if (st.bHitJustFromFront && !IsHarryFacingTarget(A)) continue;
                    }
                    if (!bJustStopAtClosestPawnOrWall)
                    {
                        aPossibleTarget = A;
                        vTargetOffset = vHitLocation - A.Location;
                    }
                    vLastValidHitPos = vHitLocation;
                }
                vLOS_End = vHitLocation;
                break;
            }
            if (aPossibleTarget == null && bHitActor) vLOS_End = vFirstHitPos;
            if (aCurrentTarget == null)
            {
                MoveSmooth(vLOS_End - vLOS_Dir * 8.0f - Location);
                if (aPossibleTarget != null) SpellGesture?.SetLocation(vLOS_End);
            }
        }

        /// <summary>hgame.SpellCursor.LookForTarget.</summary>
        public virtual bool LookForTarget()
        {
            if (aPossibleTarget == null) return false;
            if (aPossibleTarget == aCurrentTarget) return true;
            LockOn(aPossibleTarget);
            return true;
        }

        /// <summary>hgame.SpellCursor.UnLock.</summary>
        public virtual void UnLock()
        {
            if (aCurrentTarget == null) return;
            StopLockedOnSoundLoop();
            aPossibleTarget = null;
            aCurrentTarget = null;
            if (SpellGesture != null) SpellGesture.bHidden = true;
        }

        /// <summary>hgame.SpellCursor.LockOn: gesture distance from the target's size, the wand chooses its spell.</summary>
        public virtual void LockOn(Actor TargetActor)
        {
            if (TargetActor == null || PlayerHarry == null || PlayerHarry.Weapon == null) return;
            Vector dwh = TargetActor.CollideType == ECollideType.CT_AlignedCylinder || TargetActor.CollideType == ECollideType.CT_OrientedCylinder || TargetActor.CollisionWidth == 0f
                ? new Vector(TargetActor.CollisionRadius, TargetActor.CollisionRadius, TargetActor.CollisionHeight)
                : new Vector(TargetActor.CollisionRadius, TargetActor.CollisionWidth, TargetActor.CollisionHeight);
            float depth = dwh.X * 2.2f * TargetActor.SizeModifier;
            float width = dwh.Y * 2.2f * TargetActor.SizeModifier;
            fFinalGestureDistance = (depth < width ? depth : width) * 0.5f + 2.0f + TargetActor.GestureDistance;
            ((baseWand)PlayerHarry.Weapon).ChooseSpell(TargetActor.eVulnerableToSpell);
            aCurrentTarget = TargetActor;
            if (aCurrentTarget.bGestureFaceHorizOnly)
            {
                vGestureOffset = -new Vector(fFinalGestureDistance, 0f, 0f);
                TurnOnSpellGestureFX(TargetActor.eVulnerableToSpell, TargetActor.Location + TargetActor.CentreOffset + Rot(vGestureOffset, PlayerHarry.Rotation), fFinalGestureDistance * TargetActor.SizeModifier);
            }
            else
            {
                vGestureOffset = Normal(PlayerHarry.Location - aCurrentTarget.Location) * fFinalGestureDistance;
                TurnOnSpellGestureFX(TargetActor.eVulnerableToSpell, vLOS_End, fFinalGestureDistance * TargetActor.SizeModifier);
            }
            SetSparklesLockedOn(width, dwh.Z * 2.2f * TargetActor.SizeModifier, depth);
            SetRotation(TargetActor.Rotation);
            StartLockedOnSoundLoop();
        }

        public virtual void StartLockedOnSoundLoop()
        {
            PlaySound("HPSounds.Magic_sfx.spell_target_nl3");
            PlaySound("HPSounds.Magic_sfx.spell_targetloop");
        }

        public virtual void StopLockedOnSoundLoop() => StopSound("HPSounds.Magic_sfx.spell_targetloop");

        public virtual void Global_TurnTargetingOn() { }

        /// <summary>hgame.SpellCursor.TurnTargetingOff.</summary>
        public virtual void TurnTargetingOff()
        {
            UnLock();
            GotoState("stateIdle");
        }

        /// <summary>state stateIdle (auto): the cursor follows the line (only when emitting); TurnTargetingOn → seeking.</summary>
        public partial class stateIdle
        {
            public override void BeginState(Actor a)
            {
                var self = (SpellCursor)a;
                self.SetSparklesIdle();
                if (!self.bSpellCursorAlwaysOn || self.bInvisibleCursor) self.bEmit = false;   // EnableEmission(false)
            }
            public override void Tick(Actor a, float dt)
            {
                var self = (SpellCursor)a;
                self.UpdateCursor(self.PlayerHarry != null && self.PlayerHarry.bHarryUsingSword);   // Accessed None reads false
                self.SetStartColour(self.bHitSomething);
            }
            public override void TurnTargetingOn(SpellCursor self) => self.GotoState("stateSeeking");
        }

        /// <summary>state stateSeeking: emit, update, lock on to a found target.</summary>
        public partial class stateSeeking
        {
            public override void BeginState(Actor a)
            {
                var self = (SpellCursor)a;
                if (!self.bInvisibleCursor) self.bEmit = true;   // EnableEmission(true)
                self.SetSparklesSeeking();
            }
            public override void EndState(Actor a) { }
            public override void Tick(Actor a, float dt)
            {
                var self = (SpellCursor)a;
                self.UpdateCursor(self.PlayerHarry.bHarryUsingSword);
                self.SetStartColour(self.bHitSomething);
                if (self.LookForTarget()) self.GotoState("stateLockedOn");
            }
        }

        /// <summary>state stateLockedOn: keep the lock while found or in view (±60°), sit on the target; gesture follows.</summary>
        public partial class stateLockedOn
        {
            public override void Tick(Actor a, float dt)
            {
                var self = (SpellCursor)a;
                self.UpdateCursor();
                if (!self.LookForTarget() && !self.CanCameraSeeYouInFOV(10923, self.aCurrentTarget.Location))
                {
                    self.UnLock();
                    self.GotoState("stateSeeking");
                }
                if (self.aCurrentTarget == null) return;
                self.SetLocation(self.aCurrentTarget.Location);
                var g = self.SpellGesture;
                if (g == null) return;
                if (self.aCurrentTarget.bGestureFaceHorizOnly)
                {
                    g.SetLocation(self.aCurrentTarget.Location + self.aCurrentTarget.CentreOffset + Rot(self.vGestureOffset, self.PlayerHarry.Rotation));
                    g.bHidden = false;
                }
                else if (self.aPossibleTarget != null)
                {
                    if (g.bHidden && self.aPossibleTarget == self.aCurrentTarget) { g.SetLocation(self.vLOS_End); g.bHidden = false; }
                    else g.MoveSmooth((self.vLOS_End - g.Location) * 10.0f * dt);
                    self.vTargetOffset = g.Location - self.Location;
                }
                else
                {
                    self.vGestureOffset = Normal(self.PlayerHarry.Location - self.aCurrentTarget.Location) * self.fFinalGestureDistance;
                    g.MoveSmooth((self.aCurrentTarget.Location + self.aCurrentTarget.CentreOffset + self.vGestureOffset - g.Location) * 8.0f * dt);
                    self.vTargetOffset = g.Location - self.Location;
                }
                self.SetStartColour(self.bHitSomething || self.aCurrentTarget != null);
            }
        }

        // ---- the look (owner feedback L17, 2026-11-14: the spell sign never appeared) ----

        /// <summary>hgame.SpellCursor.GetGestureTexture: the spell's wet sign texture (SpellShapes.SpellFX.*Wet1).</summary>
        public static ObjRef GetGestureTexture(ESpellType SpellType)
        {
            switch (SpellType)
            {
                case ESpellType.SPELL_Flipendo: return new ObjRef("SpellShapes.SpellFX.FlipendoWet1");
                case ESpellType.SPELL_Lumos: return new ObjRef("SpellShapes.SpellFX.LumosWet1");
                case ESpellType.SPELL_Alohomora: return new ObjRef("SpellShapes.SpellFX.AlohomoraWet1");
                case ESpellType.SPELL_Skurge: return new ObjRef("SpellShapes.SpellFX.SkurgeWet1");
                case ESpellType.SPELL_Rictusempra: return new ObjRef("SpellShapes.SpellFX.RictusWet1");
                case ESpellType.SPELL_Diffindo: return new ObjRef("SpellShapes.SpellFX.DiffindoWet1");
                case ESpellType.SPELL_Spongify: return new ObjRef("SpellShapes.SpellFX.SpongifyWet1");
                default: return default;
            }
        }

        /// <summary>hgame.SpellCursor.TurnOnSpellGestureFX: the sign at the point, facing as Harry, the spell's texture
        /// (the size clamp to 50..100 is computed but unused by the original; DrawScale is 1).</summary>
        public virtual void TurnOnSpellGestureFX(ESpellType SpellType, Vector vLocation, float fFXSize)
        {
            if (aCurrentTarget == null || SpellGesture == null) return;
            SpellGesture.SetLocation(vLocation);
            SpellGesture.SetRotation(PlayerHarry.Rotation);
            SpellGesture.Texture = GetGestureTexture(SpellType);
            SpellGesture.DrawScale = 1.0f;
        }

        /// <summary>The states' Tick colour: yellow when the line hits something (or a target is locked), else red.</summary>
        internal void SetStartColour(bool yellow)
        {
            ColorStart.Base.R = 255;
            ColorStart.Base.G = (byte)(yellow ? 255 : 0);
            ColorStart.Base.B = 0;
        }

        /// <summary>hgame.SpellCursor.SetSparklesIdle.</summary>
        public virtual void SetSparklesIdle()
        {
            ParticlesPerSec.Base = 20f; SourceWidth.Base = 3f; SourceHeight.Base = 3f; SourceDepth.Base = 3f;
            Speed.Base = 0f; Lifetime.Base = 0.3f; SizeWidth.Base = 4f; SizeLength.Base = 4f; SizeEndScale.Base = 0.75f;
            SpinRate.Base = 4f; SpinRate.Rand = -8f; ParticlesAlive = 10;
            ColorStart.Base.R = 255; ColorStart.Base.G = 0; ColorStart.Base.B = 0;
            ColorEnd.Base.R = 255; ColorEnd.Base.G = 255; ColorEnd.Base.B = 255;
        }

        /// <summary>hgame.SpellCursor.SetSparklesSeeking.</summary>
        public virtual void SetSparklesSeeking()
        {
            ParticlesPerSec.Base = 20f; SourceWidth.Base = 10f; SourceHeight.Base = 10f; SourceDepth.Base = 10f;
            AngularSpreadWidth.Base = 2f; AngularSpreadHeight.Base = 2f; Speed.Base = 5f; Lifetime.Base = 2f;
            SizeWidth.Base = 8f; SizeWidth.Rand = 10f; SizeLength.Base = 8f; SizeLength.Rand = 10f; SizeEndScale.Base = -0.5f;
            SpinRate.Base = 1f; SpinRate.Rand = 20f; Attraction.X = 10f; Attraction.Y = 10f; ParticlesAlive = 10;
            ColorStart.Base.R = 255; ColorStart.Base.G = 255; ColorStart.Base.B = 255;
            ColorEnd.Base.R = 255; ColorEnd.Base.G = 255; ColorEnd.Base.B = 0;
        }

        /// <summary>hgame.SpellCursor.SetSparklesLockedOn: a box of sparkles the target's size (the cm() debug line dropped).</summary>
        public virtual void SetSparklesLockedOn(float fTargetWidth, float fTargetHeight, float fTargetDepth)
        {
            ParticlesPerSec.Base = 60f; SourceWidth.Base = fTargetWidth; SourceHeight.Base = fTargetHeight; SourceDepth.Base = fTargetDepth;
            AngularSpreadWidth.Base = 2f; AngularSpreadHeight.Base = 2f; Speed.Base = 5f; Lifetime.Base = 2f;
            SizeWidth.Base = 2f; SizeWidth.Rand = 10f; SizeLength.Base = 2f; SizeLength.Rand = 10f; SizeEndScale.Base = -0.5f;
            SpinRate.Base = 1f; SpinRate.Rand = 20f; Attraction.X = 10f; Attraction.Y = 10f; ParticlesAlive = 30;
            bRotateToDesired = true;
            ColorStart.Base.R = 255; ColorStart.Base.G = 0; ColorStart.Base.B = 255;
            ColorEnd.Base.R = 255; ColorEnd.Base.G = 0; ColorEnd.Base.B = 255;
        }
    }

    /// <summary>
    /// Hand port of hgame.baseWand: current spell (auto-selected from the target), charge (duels only), casting a seeking
    /// spell projectile from the wand tip toward the camera's direction, the casted-spell list. Particle sizes are
    /// presentation (ScaleParticles is not simulated).
    /// </summary>
    public partial class baseWand
    {
        /// <summary>hgame.baseWand.PreBeginPlay: the sword particles (off).</summary>
        public override void Global_PreBeginPlay()
        {
            fxSwordParticles = Spawn<SwordBlade2FX>();
            if (fxSwordParticles != null) fxSwordParticles.bEmit = false;
        }

        /// <summary>hgame.baseWand.PostBeginPlay: player 1's Harry, the Lumos light.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = Level.PlayerHarryActor as harry;
            TheLumosLight = Spawn<LumosLight>(this, default, Location);
        }

        /// <summary>hgame.baseWand.Destroyed.</summary>
        public override void Global_Destroyed()
        {
            fxChargeParticles?.Destroy();
            fxSwordParticles?.Destroy();
            TheLumosLight?.Destroy();
            base.Global_Destroyed();
        }

        public virtual float ChargingLevel() => bUsingSword ? (fxSwordParticles != null && fxSwordParticles.bEmit ? fSwordFXTime / fSwordFXTimeSpan : 0f) : fSpellCharge;

        /// <summary>hgame.baseWand.StartChargingSpell: fresh charge particles; the charge counts only when bChargeSpell.</summary>
        public virtual void StartChargingSpell(bool bChargeSpell, bool in_bHarryUsingSword = false, Type ChargeSpellClass = null)
        {
            bSpellCharges = bChargeSpell;
            if (in_bHarryUsingSword) { if (fxSwordParticles != null) fxSwordParticles.bEmit = true; }
            else
            {
                fxChargeParticles?.Destroy();
                fxChargeParticles = (Engine.ParticleFX)Spawn(ChargeSpellClass != null ? GetChargeParticleClass(ChargeSpellClass) : fxChargeParticleFXClass);
                if (fxChargeParticles != null) fxChargeParticles.bEmit = true;
            }
            fSpellChargeTime = 0f;
            fSpellCharge = 0f;
            fSwordFXTime = 0f;
        }

        /// <summary>hgame.baseWand.StopChargingSpell: the charge particles shut down (unless the wand glows).</summary>
        public virtual void StopChargingSpell()
        {
            bSpellCharges = false;
            fSpellChargeTime = 0f;
            fSpellCharge = 0f;
            if (!bGlowingWand && fxChargeParticles != null) fxChargeParticles.bEmit = false;   // ParticleFX.Shutdown
            if (fxSwordParticles != null) fxSwordParticles.bEmit = false;
        }

        /// <summary>hgame.baseWand.StartGlowingWand: the spell's charge particles stay on (duels: the selected spell).</summary>
        public virtual void StartGlowingWand(Type GlowSpellClass)
        {
            fxChargeParticles?.Destroy();
            fxChargeParticles = (Engine.ParticleFX)Spawn(GetChargeParticleClass(GlowSpellClass));
            if (fxChargeParticles != null) fxChargeParticles.bEmit = true;   // Accessed None in the original if the spawn failed
            bGlowingWand = true;
        }

        /// <summary>hgame.baseWand.StopGlowingWand.</summary>
        public virtual void StopGlowingWand()
        {
            bGlowingWand = false;
            fxChargeParticles?.Destroy();
        }

        /// <summary>hgame.baseWand.FlashChargeParticles: the charge particles replaced by the class (the Expelliarmus shield).</summary>
        public virtual void FlashChargeParticles(Type classFX)
        {
            fxChargeParticles?.Destroy();
            fxChargeParticles = (Engine.ParticleFX)Spawn(classFX);
        }

        /// <summary>hgame.baseWand.GetChargeParticleClass.</summary>
        public virtual Type GetChargeParticleClass(Type spellClass)
        {
            if (spellClass == typeof(spellLumos)) return typeof(Lumos_fly);
            if (spellClass == typeof(spellAlohomora)) return typeof(Aloh_Fly);
            if (spellClass == typeof(spellSkurge)) return typeof(Skurge_fly);
            if (spellClass == typeof(spellRictusempra)) return typeof(Rictusempra_fly);
            if (spellClass == typeof(spellDiffindo)) return typeof(Diffindo_Fly);
            if (spellClass == typeof(spellSpongify)) return typeof(Spongify_Fly);
            if (spellClass == typeof(spellDuelRictusempra)) return typeof(duelRictusempra_fly);
            if (spellClass == typeof(spellDuelMimblewimble)) return typeof(duelMimblewimble_fly);
            if (spellClass == typeof(spellDuelExpelliarmus)) return typeof(duelExpelliarmus_fly);
            return typeof(Flip_fly);
        }

        /// <summary>hgame.baseWand.GetClassFromSpellType.</summary>
        public virtual Type GetClassFromSpellType(ESpellType t)
        {
            switch (t)
            {
                case ESpellType.SPELL_Flipendo: return typeof(spellFlipendo);
                case ESpellType.SPELL_Lumos: return typeof(spellLumos);
                case ESpellType.SPELL_Alohomora: return typeof(spellAlohomora);
                case ESpellType.SPELL_Skurge: return typeof(spellSkurge);
                case ESpellType.SPELL_Rictusempra: return typeof(spellRictusempra);
                case ESpellType.SPELL_Diffindo: return typeof(spellDiffindo);
                case ESpellType.SPELL_Spongify: return typeof(spellSpongify);
                case ESpellType.SPELL_DuelRictusempra: return typeof(spellDuelRictusempra);
                case ESpellType.SPELL_DuelMimblewimble: return typeof(spellDuelMimblewimble);
                case ESpellType.SPELL_DuelExpelliarmus: return typeof(spellDuelExpelliarmus);
                default: return null;
            }
        }

        /// <summary>hgame.baseWand.GetClassFromSpellName.</summary>
        public virtual Type GetClassFromSpellName(string SpellName)
        {
            string enumName = "SPELL_" + SpellName;
            return Enum.TryParse<ESpellType>(enumName, out var type) && type.ToString() == enumName
                ? GetClassFromSpellType(type)
                : null;
        }

        /// <summary>hgame.baseWand.SetCurrentSpell: Harry's wand only takes spells in his book (unless forced).</summary>
        public virtual void SetCurrentSpell(Type spellClass, bool bForceSelection = false)
        {
            if (spellClass == null) return;
            if (Owner is harry h)
            {
                var d = (baseSpell)Activator.CreateInstance(spellClass);
                if (h.IsInSpellBook(d.SpellType) || bForceSelection) CurrentSpell = spellClass;
            }
            else CurrentSpell = spellClass;
        }

        public virtual void ChooseSpell(ESpellType t, bool bForceSelection = false) => SetCurrentSpell(GetClassFromSpellType(t), bForceSelection);

        public virtual float GetChargeParticleFXScale(float fCharge) =>
            fCharge > 1.0f ? fSpellChargeEndScale + fCharge : fSpellChargeStartScale + (fSpellChargeEndScale - fSpellChargeStartScale) * fCharge;

        /// <summary>hgame.baseWand.GetWandEndPoint: 20 uu down the weapon bone.</summary>
        public virtual Vector GetWandEndPoint()
        {
            var p = (Pawn)Owner;
            return p.WeaponLoc - Rot(new Vector(0f, 0f, 20f), p.WeaponRot);
        }

        public virtual void ScaleParticles(Engine.ParticleFX FX, float Scale) { }   // presentation (particle sizes)

        /// <summary>hgame.baseWand.Tick: the charge grows (duels) and the particles sit on the wand tip; the Lumos light
        /// follows the wand tip (H2.8; at the origin when this wand is not its owner's weapon, as the original's local).</summary>
        public override void Global_Tick(float fTimeDelta)
        {
            base.Global_Tick(fTimeDelta);
            Vector WandEndPoint = default;
            bool lumos = TheLumosLight != null && TheLumosLight.bLumosOn;
            if (Owner is Pawn sp && sp.Weapon == this && bUsingSword) SwordTick(sp, fTimeDelta);   // H2.10 (Basilisk.cs)
            if (Owner is Pawn p && p.Weapon == this && !bUsingSword && ((fxChargeParticles != null && fxChargeParticles.bEmit) || lumos))
            {
                if (bSpellCharges && fSpellCharge < 1.0f)
                {
                    fSpellChargeTime = Math.Min(fSpellChargeTime + fTimeDelta, fSpellChargeTimeSpan);
                    fSpellCharge = Math.Min(1.0f, fSpellChargeTime / fSpellChargeTimeSpan);
                }
                if (p is harry hh) hh.UpdateHandCoords();
                else (p as Duellist)?.UpdateHandCoords();   // the duellist's hand (rendered in the original, H2.9)
                WandEndPoint = GetWandEndPoint();
                fxChargeParticles?.SetLocation(WandEndPoint);
            }
            if (lumos) TheLumosLight.UpdateLocation(WandEndPoint);
        }

        /// <summary>hgame.baseWand.IsLumosOn.</summary>
        public virtual bool IsLumosOn() => PlayerHarry != null && PlayerHarry.bLumosOn;

        /// <summary>hgame.baseWand.LumosTurnOn.</summary>
        public virtual void LumosTurnOn() => TheLumosLight?.TurnOn();

        /// <summary>hgame.baseWand.AddToCastedSpellList (at most 7 kept).</summary>
        public virtual void AddToCastedSpellList(baseSpell spell)
        {
            if (spell == null) return;
            CastedSpellList[NumCastedSpells] = spell;
            LastCastedSpell = spell;
            NumCastedSpells++;
            if (NumCastedSpells > MAX_NUM_CASTED_SPELLS - 1) NumCastedSpells = MAX_NUM_CASTED_SPELLS - 1;
        }

        /// <summary>hgame.baseWand.SubtractFromCastedSpellList.</summary>
        public virtual void SubtractFromCastedSpellList(baseSpell spell)
        {
            int index = -1;
            for (int i = 0; i < NumCastedSpells; ++i)
                if (CastedSpellList[i] == spell) { index = i; CastedSpellList[i] = null; NumCastedSpells--; break; }
            if (index < 0) return;
            for (int i = index; i < MAX_NUM_CASTED_SPELLS - 1; ++i) CastedSpellList[i] = CastedSpellList[i + 1];
        }

        public virtual bool SwordChargedUpEnough() => fSwordFXTime >= fSwordFXTimeSpan / 2f;

        /// <summary>
        /// hgame.baseWand.CastSpell: the target's spell (auto-select), the projectile from the wand tip, InitSpell with the
        /// charge, the incantation; charge off; a near HPawn target (fAutoHitDistance) is hit at once.
        /// </summary>
        public virtual void CastSpell(Actor aTarget = null, Vector aTargetOffset = default, Type spellClass = null)
        {
            bool bUseWeaponForProjRot = false;
            if (aTarget == this) { bUseWeaponForProjRot = true; aTarget = null; }
            if (spellClass != null) CurrentSpell = spellClass;
            else if (bAutoSelectSpell && aTarget != null) ChooseSpell(aTarget.eVulnerableToSpell);
            if (CurrentSpell == null) return;
            if (!bUsingSword || SwordChargedUpEnough())
            {
                AddToCastedSpellList(ProjectileFire2(CurrentSpell, AltProjectileSpeed, false, bUseWeaponForProjRot, aTarget) as baseSpell);
                if (LastCastedSpell != null)
                {
                    LastCastedSpell.bUseDebugMode = bUseDebugMode;
                    LastCastedSpell.InitSpell(Owner, aTarget, aTargetOffset, fSpellCharge, this);
                    (LastCastedSpell as spellSwordFire)?.DamagePercent(fSwordFXTime / fSwordFXTimeSpan);   // H2.10
                    LastCastedSpell.PlayIncantationSound(Owner);
                }
            }
            StopChargingSpell();
            if (aTarget is HPawn && (Location - aTarget.Location).Size() < fAutoHitDistance)
                LastCastedSpell?.ProcessTouch(aTarget, aTarget.Location);
        }

        /// <summary>
        /// hgame.baseWand.ProjectileFire2 (wand part): spawned 20 uu up the weapon bone from the hand, facing the camera's
        /// rotation (Harry) or the pawn's. The hand position comes from the (channel-combined) pose of this tick.
        /// </summary>
        public virtual HP.Sim.Engine.Projectile ProjectileFire2(Type ProjClass, float ProjSpeed, bool bWarn, bool bUseWeaponForProjRot = false, Actor aTarget = null)
        {
            var p = (Pawn)Owner;
            if (bUsingSword) return SwordProjectileFire2(ProjClass, bUseWeaponForProjRot);   // H2.10 (Basilisk.cs)
            if (p is harry hh) hh.UpdateHandCoords();
            else (p as Duellist)?.UpdateHandCoords();   // H2.9: the duellist's hand
            var vStart = p.WeaponLoc + Rot(new Vector(0f, 0f, 20f), p.WeaponRot);
            Rotator R = bUseWeaponForProjRot ? p.WeaponRot : p is harry h ? h.Cam.Rotation : p.Rotation;
            var proj = Spawn(ProjClass, Owner, default, vStart, R) as HP.Sim.Engine.Projectile;
            if (proj == null)
            {
                vStart = p is PlayerPawn pp ? pp.Location + new Vector(0f, 0f, pp.EyeHeight) : p.Location;
                proj = Spawn(ProjClass, Owner, default, vStart, R) as HP.Sim.Engine.Projectile;
            }
            return proj;
        }
    }

    /// <summary>Hand port of hgame.baseSpell: a seeking projectile with a lifetime; hits pawns, spell triggers and walls.</summary>
    public partial class baseSpell
    {
        bool _inTouch;

        /// <summary>hgame.baseSpell.InitSpell.</summary>
        public virtual void InitSpell(Actor CastedBy, Actor CastedAt, Vector CastedAtOffset = default, float CastedChargeAmount = 0f, baseWand CastedFromWand = null)
        {
            SetOwner(CastedBy);
            TargetActor = CastedAt;
            TargetOffset = CastedAtOffset;
            SpellWand = CastedFromWand;
            if (fxFlyParticleEffect == null && fxFlyParticleEffectClass != null)
            {
                fxFlyParticleEffect = (Engine.ParticleFX)Spawn(fxFlyParticleEffectClass);
                fxFlyParticleEffect?.SetLocation(Location);
                fxFlyParticleEffect?.SetRotation(Rotation);
            }
            SetSpellCharge(CastedChargeAmount);
            OnSpellInit();
        }

        /// <summary>hgame.baseSpell.PostBeginPlay.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            PlayerHarry = Level.PlayerHarryActor as harry;
            CurrentDir = Rotation.Vector();
        }

        /// <summary>hgame.baseSpell.Destroyed.</summary>
        public override void Global_Destroyed()
        {
            SpellWand?.SubtractFromCastedSpellList(this);
            fxFlyParticleEffect?.Shutdown();
            OnSpellShutdown();
        }

        public virtual void OnSpellInit() { }
        public virtual void OnSpellShutdown() { }
        public override void Global_FellOutOfWorld() { }

        /// <summary>hgame.baseSpell.PlayIncantationSound (audio).</summary>
        public virtual void PlayIncantationSound(Actor Instigator)
        {
            if (Instigator is harry h) h.HandleSpellIncantationSound(SpellType);
        }

        /// <summary>hgame.baseSpell.Tick: lifetime.</summary>
        public override void Global_Tick(float fTimeDelta)
        {
            if ((SpellLifeTime -= fTimeDelta) < 0f)
            {
                OnSpellShutdown();
                Destroy();
            }
        }

        public virtual bool Global_OnSpellHitHarry(Actor aHit, Vector HitLocation) => false;
        public virtual bool OnSpellHitHPawn(Actor aHit, Vector HitLocation) => false;

        /// <summary>hgame.baseSpell.OnSpellHitWall: dust.</summary>
        public virtual bool Global_OnSpellHitWall(Actor aWall, Vector HitNormal)
        {
            fxHitWallParticleEffect = (Engine.ParticleFX)Spawn(fxHitWallParticleEffectClass, this, default, Location);
            return true;
        }

        /// <summary>hgame.baseSpell.HitWall: a grid mover gets the hit effects; else OnSpellHitWall decides; gone.</summary>
        public override void Global_HitWall(Vector HitNormal, Actor Wall)
        {
            if (Wall.IsA("GridMover")) CreateHitEffects(Wall, Location);
            else if (!OnSpellHitWall(Wall, HitNormal)) return;
            OnSpellShutdown();
            Destroy();
        }

        /// <summary>
        /// HP.Sim.Engine.Projectile.Touch (simulated singular): a projectile target or blocking actor gets ProcessTouch at the
        /// traced hit point. Pawn.AdjustHitLocation is not modelled (as HP1).
        /// </summary>
        public override void Global_Touch(Actor Other)
        {
            if (_inTouch) return;
            _inTouch = true;
            try
            {
                if (Other.bDoNotBlockProjectiles) return;
                if (Other.IsA("BlockAll")) { HitWall(Normal(Location - Other.Location), Other); return; }
                if (Other.bProjTarget || (Other.bBlockActors && Other.bBlockPlayers))
                {
                    var hit = Trace(out var HitLocation, out _, Location, OldLocation, true);
                    if (hit == Other) ProcessTouch(Other, HitLocation);
                    else ProcessTouch(Other, Other.Location + Other.CollisionRadius * Normal(Location - Other.Location));
                }
            }
            finally { _inTouch = false; }
        }

        /// <summary>hgame.baseSpell.ProcessTouch: not its caster/spells/particles; Harry/HPawn ask the spell; a spell trigger
        /// gets the hit effects; then the spell stops and is destroyed.</summary>
        public virtual void Global_ProcessTouch(Actor Other, Vector HitLocation)
        {
            if (Other == Owner || Other is baseSpell || Other is Engine.ParticleFX) return;
            if (Other is harry)
            {
                if (!OnSpellHitHarry(Other, HitLocation)) return;
                CreateHitEffects(Other, HitLocation);
            }
            else if (Other is HPawn hp)
            {
                // Not the original (co-op, O2 round 3, Coop.cs): the player whose spell reaches a boss (or one of its
                // collision objects) draws its attacks. Single player: player 1's hit leaves CoopVictim null.
                (Other as baseBoss ?? Other.Owner as baseBoss)?.CoopProvokedBy(Owner);
                if (!OnSpellHitHPawn(Other, HitLocation)) return;
                hp.OnSpellHit(this, HitLocation);
                CreateHitEffects(Other, HitLocation);
            }
            else if (Other is spellTrigger) CreateHitEffects(Other, HitLocation);
            SetPhysics(EPhysics.PHYS_None);
            OnSpellShutdown();
            Destroy();
        }

        public override bool IsRelevantToMover() => true;
        public virtual void ScaleParticles(Engine.ParticleFX FX, float Scale) { }   // presentation

        /// <summary>hgame.baseSpell.CreateHitEffects: impact sound, hit/react particles at the hit point (owned by the hit actor).</summary>
        public virtual void CreateHitEffects(Actor ActorHit, Vector vHitLocation)
        {
            if (!ImpactSound.IsNone) PlaySound(ImpactSound);
            if (fxHitParticleEffectClass != null)
            {
                fxHitParticleEffect = (Engine.ParticleFX)Spawn(fxHitParticleEffectClass);
                if (fxHitParticleEffect != null)
                {
                    fxHitParticleEffect.SetLocation(vHitLocation);
                    fxHitParticleEffect.SetOwner(ActorHit);
                    // H2.9 duels: the hit sparkle follows the hit actor and lasts the victim's reaction time (Max of ints)
                    if (fxHitParticleEffect is duelRictusempra_hit || fxHitParticleEffect is duelMimblewimble_hit)
                    {
                        if (fxHitParticleEffect is duelRictusempra_hit rh) rh.HitActor = ActorHit;
                        else if (fxHitParticleEffect is duelMimblewimble_hit mh) mh.HitActor = ActorHit;
                        float lTime = 0f;
                        if (ActorHit is harry) lTime = ((harry)ActorHit).PvpRival != null ? ((harry)ActorHit).fTimeAfterHit : PlayerHarry.fTimeAfterHit;   // PvP (H2.11, not the original): the hit player's
                        else if (ActorHit is Duellist) lTime = ((Duellist)PlayerHarry.DuelOpponent).fTimeAfterHit;
                        fxHitParticleEffect.Lifetime.Base = Math.Max(1, (int)lTime);
                    }
                }
            }
            if (fxReactParticleEffectClass != null)
            {
                fxReactParticleEffect = (Engine.ParticleFX)Spawn(fxReactParticleEffectClass);
                if (fxReactParticleEffect != null)
                {
                    fxReactParticleEffect.SetLocation(vHitLocation);
                    fxReactParticleEffect.SetOwner(ActorHit);
                }
            }
        }

        /// <summary>
        /// hgame.baseSpell.Reflect (the Expelliarmus shield, H2.9): the spell joins the reflector's wand list, now aims at its
        /// caster, with the new charge and speed and a fresh lifetime.
        /// </summary>
        public virtual void Reflect(Actor aNewOwner, float fNewCharge, float fNewSpeed)
        {
            SpellWand?.SubtractFromCastedSpellList(this);
            if (aNewOwner is Pawn PawnOwner && PawnOwner.Weapon is baseWand bw)
            {
                SpellWand = bw;
                SpellWand.AddToCastedSpellList(this);
            }
            TargetActor = Owner;
            SetOwner(aNewOwner);
            SetSpellCharge(fNewCharge);
            SetSpellDirection(GetTargetHitLocation() - Location);
            Speed = fNewSpeed;
            Velocity = CurrentDir * Speed;
            var def = (baseSpell)Activator.CreateInstance(GetType());   // Default.SpellLifeTime / Default.LifeSpan
            SpellLifeTime = def.SpellLifeTime;
            LifeSpan = def.LifeSpan;
        }

        /// <summary>hgame.baseSpell.SetSpellDirection.</summary>
        public virtual void SetSpellDirection(Vector Dir)
        {
            CurrentDir = Normal(Dir);
            DesiredRotation = CurrentDir.Rotation();
            SetRotation(DesiredRotation);
            fxFlyParticleEffect?.SetRotation(DesiredRotation);
        }

        public virtual Vector GetTargetHitLocation() => TargetActor.Location + TargetOffset;

        /// <summary>hgame.baseSpell.UpdateRotationWithSeeking: turn toward the target by SeekSpeed per second.</summary>
        public virtual void UpdateRotationWithSeeking(float fTimeDelta)
        {
            if (TargetActor == null || TargetActor.bDeleteMe) return;
            var TargetDir = Normal(GetTargetHitLocation() - Location);
            CurrentDir += (TargetDir - CurrentDir) * Math.Min(1.0f, SeekSpeed * fTimeDelta);
            CurrentDir = Normal(CurrentDir);
            DesiredRotation = CurrentDir.Rotation();
            SetRotation(DesiredRotation);
            Velocity = CurrentDir * Speed;
        }

        public virtual void SetSpellCharge(float fNewCharge) => SpellCharge = fNewCharge;
    }

    /// <summary>Hand port of hgame.spellFlipendo: flies, seeks; an HPawn decides with HandleSpellFlipendo.</summary>
    public partial class spellFlipendo
    {
        public override void Global_BeginEvent() { }
        public override void Global_EndEvent() { }
        public override void Global_KilledBy(Pawn EventInstigator) { }
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellFlipendo(this, vHitLocation);
        public override bool IsRelevantToMover() => true;

        /// <summary>state stateIdle (auto): fly.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        /// <summary>state StateFlying: speed along the rotation; seek each tick; the fly particles follow.</summary>
        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellFlipendo)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellFlipendo)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.spellTrigger: a trigger shot by its spell (TT_Shoot); an inactive one wakes on any touch.</summary>
    public partial class spellTrigger
    {
        public override void Global_BeginPlay() => base.Global_BeginPlay();

        /// <summary>hgame.spellTrigger.IsRelevant: only its own spell; while inactive, a touch makes it active (not relevant).</summary>
        public override bool IsRelevant(Actor Other)
        {
            if (!bInitiallyActive)
            {
                if (!(Other is baseSpell s) || s.SpellType != eVulnerableToSpell) bInitiallyActive = true;
                return false;
            }
            return Other is baseSpell sp && sp.SpellType == eVulnerableToSpell;
        }

        /// <summary>hgame.spellTrigger.Touch: a once-only trigger stops colliding and being a projectile target; Trigger's.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (IsRelevant(Other) && bTriggerOnceOnly)
            {
                SetCollision(false, bBlockActors, bBlockPlayers);
                bProjTarget = false;
            }
            base.Global_Touch(Other);
        }

        /// <summary>state OtherTriggerToggles: Trigger's, then toggles being a target.</summary>
        public partial class OtherTriggerToggles
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                base.Trigger(a, Other, EventInstigator);
                a.bProjTarget = !a.bProjTarget;
            }
        }

        public partial class OtherTriggerTurnsOn
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                base.Trigger(a, Other, EventInstigator);
                a.bProjTarget = true;
            }
        }

        public partial class OtherTriggerTurnsOff
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                base.Trigger(a, Other, EventInstigator);
                a.bProjTarget = false;
            }
        }
    }
}
