using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.HPParticle;
using static HP.Sim.UScript;
using static HP.Sim.UStr;

// H2.9 (agent hp2duel): the wizard duels — the duel club (Duel01–Duel10, bought from a ranked duel vendor in the hubs) and
// the story duel against Draco (Arena, GSTATE070). Ported: hgame.Duellist (opponent AI: follow Harry sideways, charge,
// cast Rictusempra/Mimblewimble, shield with Expelliarmus, taunt; comments; damage; won/lost events), cAnimChannel (the
// opponent's upper-body channel), DuelTrigger, the three duel spells, harry's duel mode (TurnOn/OffDuelingMode, keys 1–3 /
// cycle, the duel cast and shield, damage, ranks), cHarryAnimChannel's duel states, baseSpell.Reflect (Expelliarmus),
// SpellSelector (the HUD's 1–3 spell icons; drawn by the presentation), Characters.SetEverythingForTheDuel (duel vendors
// in the hubs), JarBeans (the prize beans), BaseCam.StateDuelingCam / SetFOV.
// Sources: work/hp2/src/hgame/{Duellist,cAnimChannel,DuelTrigger,spellDuelRictusempra,spellDuelMimblewimble,
// spellDuelExpelliarmus,SpellSelector,JarBeans,Characters,cHarryAnimChannel,harry,BaseCam}.uc, disassembly
// work/hp2/script/disasm_hgame/*.txt for the implicit casts. Not ported: WizDuelKiosk (opens the menu book's DUEL page —
// the front end, agent hp2ui) and hgame.FEDuelPage.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// hgame.harry.TurnOnDuelingMode: the duel camera (facing +X, pitch −3500, FOV 50), Harry faces +X, his health is
        /// saved and filled; the opponent gets the same maximum; the duel animation set, the invisible cursor, the wand glows
        /// with the selected spell, the HUD spell selector, the opponent's health bar.
        /// </summary>
        public virtual void TurnOnDuelingMode(HPawn PawnOpponent)
        {
            bDuelIsOver = false;
            bInDuelingMode = true;
            DuelOpponent = PawnOpponent;
            Cam.SetCameraMode(BaseCam.ECamMode.CM_Dueling);
            Cam.SetYaw(0f);
            Cam.SetPitch(-3500f);
            Cam.SetFOV(50f);
            var R = Rotation;
            R.Yaw = 0;
            SetRotation(R);
            DesiredRotation = R;
            nHealthSave = managerStatus.GetHealthCount();
            int nMaxHealth = managerStatus.GetHealthPotentialCount();
            managerStatus.SetHealthCount(nMaxHealth);
            ((Duellist)DuelOpponent).nMaxHealth = nMaxHealth;
            DuelOpponent.Health = nMaxHealth;
            HarryAnimSet = enumHarryAnimSet.HARRY_ANIM_SET_DUEL;
            SpellCursor.bInvisibleCursor = true;
            Wand?.StartGlowingWand(DuelSpells[CurrentDuelSpell]);
            if (HudSpellSelector == null) HudSpellSelector = FancySpawn(typeof(SpellSelector)) as SpellSelector;
            ((Duellist)DuelOpponent).SetHealthBar();
            CoopDuelMode(true);   // Not the original (co-op, O2/HD1): partners spectate (Coop.cs)
        }

        /// <summary>hgame.harry.TurnOffDuelingMode: the opponent idles at 0 health; standard camera, FOV 90, the saved
        /// health back, the main animation set, the visible cursor, the wand stops glowing, the spell selector goes.</summary>
        public virtual void TurnOffDuelingMode()
        {
            bInDuelingMode = false;
            ((Duellist)DuelOpponent).TurnOffSpellCursor();
            DuelOpponent.GotoState("stateIdle");
            DuelOpponent.Health = 0;
            Cam.SetCameraMode(BaseCam.ECamMode.CM_Standard);
            Cam.SetFOV(90f);
            managerStatus.SetHealthCount(nHealthSave);
            HarryAnimSet = enumHarryAnimSet.HARRY_ANIM_SET_MAIN;
            SpellCursor.bInvisibleCursor = false;
            Wand?.StopGlowingWand();
            HudSpellSelector?.Destroy();   // Accessed None in the original without a selector
            HudSpellSelector = null;
            CoopDuelMode(false);   // Not the original (co-op, O2/HD1): partners back beside player 1 (Coop.cs)
        }

        static readonly ObjRef[] _duelKeySounds =
        {
            new ObjRef("HPSounds.Magic_sfx.Dueling_switch2RIC"), new ObjRef("HPSounds.Magic_sfx.Dueling_switch2MIM"),
            new ObjRef("HPSounds.Magic_sfx.Dueling_switch2EXP"),
        };

        /// <summary>
        /// hgame.harry.HandleDuelPlayerInput (not while charging): the cycle key steps the spell on release; keys 1–3 pick
        /// Rictusempra / Mimblewimble / Expelliarmus (the wand glows with it, a switch sound); the HUD selector follows.
        /// </summary>
        public virtual void HandleDuelPlayerInput()
        {
            if (bDuelCycleSpell == 1) bSpellCyclePressed = true;
            else if (bSpellCyclePressed)
            {
                bSpellCyclePressed = false;
                CurrentDuelSpell = CurrentDuelSpell + 1;
                if (CurrentDuelSpell > NUM_DUEL_SPELLS - 1) CurrentDuelSpell = 0;
                Wand?.StartGlowingWand(DuelSpells[CurrentDuelSpell]);
                PlaySound(DuelSpellSwitchSounds[CurrentDuelSpell]);
            }
            else if (bDuelRictusempra == 1) SelectDuelSpell(0);
            else if (bDuelMimblewimble == 1) SelectDuelSpell(1);
            else if (bDuelExpelliarmus == 1) SelectDuelSpell(2);
            if (CurrentDuelSpell >= 0 && CurrentDuelSpell <= 2)
                HudSpellSelector?.SetSelection((SpellSelector.ESpellSelection)CurrentDuelSpell);   // Accessed None without a selector
        }

        void SelectDuelSpell(int n)
        {
            CurrentDuelSpell = n;
            Wand?.StartGlowingWand(DuelSpells[CurrentDuelSpell]);
            PlaySound(_duelKeySounds[n]);
        }

        /// <summary>hgame.harry.CheckIfHarryLostDuel: out of health → the duel is over (ranks, the opponent's win comment,
        /// the lost event); else the opponent may gloat (DuelOpp).</summary>
        public virtual void CheckIfHarryLostDuel()
        {
            if (PvpRival != null) { PvpCheckLost(); return; }   // Not the original (experimental PvP, H2.11): Pvp/PvpDuel.cs
            var d = (Duellist)DuelOpponent;
            if (managerStatus.GetHealthCount() <= 0 && !bDuelIsOver)
            {
                bDuelIsOver = true;
                UpdateDuelingRanks(false);
                d.SayComment(Duellist.DuelComment.DC_DuelLose, d.eHouse, true);
                d.SentEvent(d.LostEventName);
            }
            else d.SayComment(Duellist.DuelComment.DC_DuelOpp, d.eHouse, true);
        }

        static readonly string[] _shieldLines = { "PC_Hry_SpellCast_09a", "PC_Hry_SpellCast_09b", "PC_Hry_SpellCast_09c" };

        /// <summary>The shield branch of harry.HandleSpellDuelRictusempra / Mimblewimble: a line, the smack, the spell flies
        /// back faster and stronger, the shield flash.</summary>
        bool ReboundDuelSpell(baseSpell spell)
        {
            string SpellIncantation = _shieldLines[Rand(3)];
            if (XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + SpellIncantation, out var snd, out _))
                PlaySound(snd, SoundSlot.Talk);
            PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_EXP_smack"), SoundSlot.Misc);
            spell.Reflect(this, Math.Min(5.0f, spell.SpellCharge + (5f - spell.SpellCharge) * 0.1f), Math.Min(1000.0f, spell.Speed + (1000f - spell.Speed) * 0.25f));
            Wand?.FlashChargeParticles(typeof(Exep_Shield));
            fTimeAfterShield = 1.0f;
            if (PvpRival != null) PvpDuel.Find(XLevel)?.Count(this, false, false, true);   // Not the original (experimental PvP, H2.11)
            return false;
        }

        /// <summary>
        /// hgame.harry.HandleSpellDuelRictusempra: not after the duel; shielded → rebound; else damage (the opponent's
        /// DeltaHealth, ×(Difficulty+1) above easy), lost check, ouch, the react animation, at least 1 s of hit time.
        /// </summary>
        public virtual bool HandleSpellDuelRictusempra(baseSpell spell = null, Vector vHitLocation = default)
        {
            if (bDuelIsOver) return false;
            if (bReboundingSpells) return ReboundDuelSpell(spell);
            int iDamage;
            if (PvpRival != null) iDamage = PvpDuel.Damage(this, 0, spell.SpellCharge);   // Not the original (experimental PvP, H2.11)
            else
            {
                iDamage = ((Duellist)DuelOpponent).DeltaHealth(true, 0, spell.SpellCharge);
                if (Difficulty > 0) iDamage *= Difficulty + 1;   // DifficultyEasy 0, DifficultyMedium 1
            }
            AddHealth(-iDamage);
            if (PvpRival != null) PvpDuel.Find(XLevel)?.Count(this, false, true, false);
            CheckIfHarryLostDuel();
            PlayHurtEmoteSound();
            HarryAnimChannel?.DoReactRictusempra();
            float fTimeAfterHitNew = 1.0f;
            if (fTimeAfterHitNew > fTimeAfterHit) fTimeAfterHit = fTimeAfterHitNew;
            return true;
        }

        /// <summary>hgame.harry.HandleSpellDuelMimblewimble: as Rictusempra, but a coin flip decides the damage (the
        /// opponent's Mimblewimble share); tongue-tied for 2 + 2·Intellect s.</summary>
        public virtual bool HandleSpellDuelMimblewimble(baseSpell spell = null, Vector vHitLocation = default)
        {
            if (bDuelIsOver) return false;
            if (bReboundingSpells) return ReboundDuelSpell(spell);
            PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_MIM_hit"));
            if (Rand(2) == 0)
            {
                int iDamage;
                if (PvpRival != null) iDamage = PvpDuel.Damage(this, 1, spell.SpellCharge);   // Not the original (experimental PvP, H2.11)
                else
                {
                    iDamage = ((Duellist)DuelOpponent).DeltaHealth(true, 1, spell.SpellCharge);
                    if (Difficulty > 0) iDamage *= Difficulty + 1;
                }
                AddHealth(-iDamage);
                PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_MIM_self_damage"), SoundSlot.Misc);
            }
            else PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_MIM_self_lucky"), SoundSlot.Misc);
            if (PvpRival != null) PvpDuel.Find(XLevel)?.Count(this, false, true, false);
            CheckIfHarryLostDuel();
            HarryAnimChannel?.DoReactMimbleWimble();
            fTimeAfterHit = PvpRival != null ? PvpDuel.TongueTiedTime(this) : 2.0f + 2f * ((Duellist)DuelOpponent).Intellect;
            return true;
        }

        public virtual bool HandleSpellDuelExpelliarmus(baseSpell spell = null, Vector vHitLocation = default) => false;

        /// <summary>hgame.harry.UpdateDuelingRanks: beating the opponent of Harry's rank raises it (the duel list's rank
        /// pointer moves up, not below 0). A loss changes nothing.</summary>
        public virtual void UpdateDuelingRanks(bool bWon)
        {
            if (!bWon) return;
            if (DuelRankHarry == DuelRankOppon)
            {
                DuelRankHarry++;
                curWizardDuelRank--;
                if (curWizardDuelRank < 0) curWizardDuelRank = 0;
            }
        }
    }

    /// <summary>The duel states of hgame.cHarryAnimChannel (the channel's other states: Spells.cs, Potions.cs).</summary>
    public partial class cHarryAnimChannel
    {
        static readonly string[] _duelBegin = { "Begin" };
        const int Stop = StateNode.Stop;

        public virtual void DoReactRictusempra() { if (!IsInState("stateReactRictusempra")) GotoState("stateReactRictusempra"); }
        public virtual void DoReactMimbleWimble() { if (!IsInState("stateReactMimbleWimble")) GotoState("stateReactMimbleWimble"); }

        /// <summary>After a duel cast: still holding the button → aim again (charge restarts), else stop aiming.</summary>
        static void AfterDuelCast(harry h)
        {
            if (h.bAltFire == 0) h.StopAiming();
            else
            {
                h.TurnOffCastingVars();
                h.TurnOffSpellCursor();
                h.StartAiming(false);
            }
        }

        /// <summary>state stateDuelingCast: cast at once, the duel_cast animation (combined), then aim again or stop.</summary>
        public partial class stateDuelingCast
        {
            public override string[] Labels => _duelBegin;
            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                var h = self.H;
                if (h == null) return Stop;
                switch (pc)
                {
                    case 0:
                        h.Cast();
                        h.HarryAnimType = EAnimType.AT_Combine;
                        self.PlayAnim("duel_cast", 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        AfterDuelCast(h);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateDefenceCast: the shield (rebounding unless Harry was just hit) while the Expelliarmus
        /// animation plays, then aim again or stop.</summary>
        public partial class stateDefenceCast
        {
            public override string[] Labels => _duelBegin;
            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                var h = self.H;
                if (h == null) return Stop;
                switch (pc)
                {
                    case 0:
                        h.bReboundingSpells = !(h.fTimeAfterHit > 0f);
                        h.Cast();
                        h.HarryAnimType = EAnimType.AT_Combine;
                        self.PlayAnim("cast_Expelliarmus", 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        h.bReboundingSpells = false;
                        AfterDuelCast(h);
                        return Stop;
                }
                return Stop;
            }
        }

        static int React(cHarryAnimChannel self, int pc, Name anim)
        {
            var h = self.H;
            if (h == null) return Stop;
            switch (pc)
            {
                case 0:
                    self.PlayAnim(anim, 1f, 0.3f);
                    self.FinishAnim();
                    return 1;
                case 1:
                    h.HarryAnimType = EAnimType.AT_Replace;
                    if (h.PlayerIsAiming()) h.StopAiming();
                    self.GotoState("stateIdle");
                    return Stop;
            }
            return Stop;
        }

        /// <summary>state stateReactRictusempra: the tickle reaction (combined), then idle (aiming stops).</summary>
        public partial class stateReactRictusempra
        {
            public override void BeginState(Actor a) { if (((cHarryAnimChannel)a).H is harry h) h.HarryAnimType = EAnimType.AT_Combine; }
            public override string[] Labels => _duelBegin;
            public override int Code(Actor a, int pc) => React((cHarryAnimChannel)a, pc, "react_rictusempra");
        }

        /// <summary>state stateReactMimbleWimble: the tongue-tied reaction (combined), then idle (aiming stops).</summary>
        public partial class stateReactMimbleWimble
        {
            public override void BeginState(Actor a) { if (((cHarryAnimChannel)a).H is harry h) h.HarryAnimType = EAnimType.AT_Combine; }
            public override string[] Labels => _duelBegin;
            public override int Code(Actor a, int pc) => React((cHarryAnimChannel)a, pc, "mimblewimble");
        }
    }

    /// <summary>
    /// Hand port of hgame.Duellist: the duel opponent. It keeps level with Harry sideways (Y), now and then steps forward or
    /// back (X), charges a random spell (Rictusempra or Mimblewimble; Rictusempra while Harry is reeling) and casts when
    /// charged enough and in line; it raises Expelliarmus when Harry's spell heads its way and rebounds it if the spell
    /// arrives while the shield is up; it taunts a reeling Harry; it comments (house-dependent lines, Duelset.int).
    /// Intellect (0..1) sets how quick and accurate it is.
    /// </summary>
    public partial class Duellist
    {
        static readonly string[] _begin = { "Begin" };
        const int Stop = StateNode.Stop;

        /// <summary>The comment table's variant arrays (fixed arrays inside the struct, allocated here).</summary>
        partial void OnConstructed()
        {
            for (int i = 0; i < Comments.Length; i++) Comments[i].House.Variant = new CommentInfo[MAX_DUEL_COMMENT_VARIANTS];
        }

        baseWand DWand => Weapon as baseWand;

        /// <summary>The wand hand from the current pose (the channel's when it combines), as harry.UpdateHandCoords.</summary>
        public void UpdateHandCoords()
        {
            var ch = DuellistAnimChannel;
            if (ch != null && !ch.bDeleteMe && DuellistAnimType == EAnimType.AT_Combine && !ch.AnimSequence.IsNone)
                UpdateWeaponCoords(ch.AnimSequence, ch.AnimFrame, ch.RootBoneName);
            else UpdateWeaponCoords();
        }

        /// <summary>hgame.Duellist.HarrySpellAboutToHitMe: one of Harry's flying spells within (2 + 3·Intellect) radii.</summary>
        public virtual bool HarrySpellAboutToHitMe()
        {
            if (fTimeAfterHit > 0f) return false;
            var w = PlayerHarry.Weapon as baseWand;
            for (int I = 0; I < w.NumCastedSpells; I++)
            {
                var s = w.CastedSpellList[I];
                if (VSize(s.Location - Location) < CollisionRadius * (2f + 3f * Intellect)) return true;
            }
            return false;
        }

        /// <summary>hgame.Duellist.HarrySpellGoesInMyDirection: one of Harry's flying spells will cross this X within
        /// (1 + Intellect/2) radii of this Y (not while charging the shield or reeling).</summary>
        public virtual bool HarrySpellGoesInMyDirection()
        {
            if (fTimeAfterHit > 0f) return false;
            if (CurrentSpellClass == typeof(spellDuelExpelliarmus)) return false;
            var w = PlayerHarry.Weapon as baseWand;
            for (int I = 0; I < w.NumCastedSpells; I++)
            {
                var s = w.CastedSpellList[I];
                var Loc = s.Location;
                var Vel = s.Velocity;
                if (Vel.X == 0f) continue;
                float t = (Location.X - Loc.X) / Vel.X;
                if (t < 0f) continue;
                float Y = Loc.Y + Vel.Y * t;
                if (Math.Abs(Y - Location.Y) < CollisionRadius * (1f + Intellect * 0.5f)) return true;
            }
            return false;
        }

        /// <summary>hgame.Duellist.StartCharging: Rictusempra while Harry reels, else a coin flip with Mimblewimble.</summary>
        public virtual void StartCharging()
        {
            if (PlayerHarry.bDuelIsOver) return;
            if (fTimeAfterHit > 0f) return;
            if (PlayerHarry.fTimeAfterHit > 0f) CurrentSpellClass = typeof(spellDuelRictusempra);
            else CurrentSpellClass = Rand(2) == 1 ? typeof(spellDuelMimblewimble) : typeof(spellDuelRictusempra);
            DWand.StartChargingSpell(true, false, CurrentSpellClass);
            DuellistAnimChannel.DoCharging();
        }

        /// <summary>hgame.Duellist.StartChargingDefence: Expelliarmus.</summary>
        public virtual void StartChargingDefence()
        {
            CurrentSpellClass = typeof(spellDuelExpelliarmus);
            DWand.StartChargingSpell(true, false, CurrentSpellClass);
            DuellistAnimChannel.DoCharging();
        }

        public virtual void StopCharging() => DWand.StopChargingSpell();

        public virtual void TurnOffSpellCursor()
        {
            SpellCursor.TurnTargetingOff();
            DWand.StopChargingSpell();
        }

        /// <summary>hgame.Duellist.Cast (the channel's cast frame): the charged spell at Harry.</summary>
        public virtual void Cast()
        {
            DWand.CastSpell(PlayerHarry, default, CurrentSpellClass);
            TurnOffSpellCursor();
        }

        /// <summary>hgame.Duellist.Defence: the swoosh and the Expelliarmus spell.</summary>
        public virtual void Defence()
        {
            PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_EXP_swoosh"));
            DWand.CastSpell(PlayerHarry, default, typeof(spellDuelExpelliarmus));
            TurnOffSpellCursor();
        }

        public virtual float TimeLeftUntilSafeToSayAComment(bool bNoGap = false)
        {
            float fTimeLeft = fNextTimeACommentCanBeSaid - Level.TimeSeconds + 0.1f;
            if (bNoGap) fTimeLeft += 0.1f;
            else fTimeLeft += fGapTime;
            return fTimeLeft;
        }

        public virtual bool CommentHasBeenSaidBefore(DuelComment eComment) => Comments[(int)eComment].bHasBeenSaid;

        /// <summary>
        /// hgame.Duellist.SayComment: Hry/Opp comments only half the time; not before the previous line (+ the random gap,
        /// or 0.1 s with bNoGap) ended; a variant never said (chosen uniformly among those) or else the oldest, unless said
        /// in the last 30 s; its voice (through Snape when he is in the level), else its subtitle.
        /// </summary>
        public virtual bool SayComment(DuelComment eComment, QuidditchCommentator.HouseAffiliation eHouse = default, bool bNoGap = false)
        {
            bool bSaid = false;
            if (eComment == DuelComment.DC_None) return false;
            if (eComment == DuelComment.DC_DuelHry || eComment == DuelComment.DC_DuelOpp)
                if (Rand(2) == 0) return false;
            if (bNoGap)
            {
                if (Level.TimeSeconds < fNextTimeACommentCanBeSaid + 0.1f) return false;
            }
            else if (Level.TimeSeconds < fNextTimeACommentCanBeSaid + fGapTime) return false;
            int c = (int)eComment;
            ref var house = ref Comments[c].House;
            int OldestVariant = 0;
            float OldestTime = Level.TimeSeconds;
            int Tied = 0;
            int Variant;
            for (Variant = 0; Variant < MAX_DUEL_COMMENT_VARIANTS && !string.IsNullOrEmpty(house.Variant[Variant].DlgName); ++Variant)
            {
                if (house.Variant[Variant].bHasBeenSaid)
                {
                    if (house.Variant[Variant].fTimeLastSaid < OldestTime)
                    {
                        OldestVariant = Variant;
                        OldestTime = house.Variant[Variant].fTimeLastSaid;
                    }
                }
                else
                {
                    ++Tied;
                    if (FRand() <= 1.0f / Tied)
                    {
                        OldestVariant = Variant;
                        OldestTime = -1.0f;
                    }
                }
            }
            house.Variations = Variant;
            Variant = OldestVariant;
            if (!house.Variant[Variant].bHasBeenSaid || Level.TimeSeconds > house.Variant[Variant].fTimeLastSaid + 30.0f)
            {
                var dlgSound = house.Variant[Variant].dlgSound;
                house.Variant[Variant].fTimeLastSaid = Level.TimeSeconds;
                house.fTimeLastSaid = Level.TimeSeconds;
                Comments[c].fTimeLastSaid = Level.TimeSeconds;
                house.Variant[Variant].bHasBeenSaid = true;
                house.bHasBeenSaid = true;
                Comments[c].bHasBeenSaid = true;
                fGapTime = FRand() * (fMaxGapTimeBetweenComments - fMinGapTimeBetweenComments) + fMinGapTimeBetweenComments;
                if (!dlgSound.IsNone)
                {
                    // Not the original: the KW PlaySound option Disable3D is not modelled by the sound event (presentation).
                    if (pSnape != null) pSnape.PlaySound(dlgSound, SoundSlot.Talk, 2.0f, false, 10000f);
                    else PlaySound(dlgSound, SoundSlot.Talk, 2.0f, false, 10000f);
                    bSaid = true;
                    fNextTimeACommentCanBeSaid = Level.TimeSeconds + GetSoundDuration(dlgSound);
                }
                else
                {
                    float duration = Hp2Dialog.DeliverLocalizedDialog(this, house.Variant[Variant].DlgName, true, 0f);
                    bSaid = false;
                    fNextTimeACommentCanBeSaid = Level.TimeSeconds + duration;
                }
            }
            return bSaid;
        }

        public virtual string EventNumToEventName(int Num) => DuelCommentNames[Num] ?? "";

        /// <summary>hgame.Duellist.GetCommentId: Duelset.int [house_event] lineN (a missing key → "").</summary>
        public virtual string GetCommentId(int eventNum, int House, int Variant)
        {
            string EventName = EventNumToEventName(eventNum);
            string Key = (DuelCommentHouseNames[House] ?? "") + "_" + EventName;
            string Id = XLevel != null ? XLevel.Localize(Key, "line" + Variant, "DuelSet") : "<";
            return InStr(Id, "<") > -1 ? "" : Id;
        }

        /// <summary>hgame.Duellist.fillCommentArray: this house's lines and their voices (AllDialog.ID). Only events 1–5
        /// have names; the loop's events 6–9 find no line (event 9 would be past the array: never written).</summary>
        public virtual void fillCommentArray()
        {
            int H = (int)eHouse;
            for (int C = 0; C < 10; C++)
                for (int V = 0; V < 10; V++)
                {
                    string sndId = GetCommentId(C, H, V);
                    if (sndId == "") continue;
                    Comments[C].House.Variant[V].DlgName = sndId;
                    Comments[C].House.Variant[V].dlgSound = XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + sndId, out var snd, out _) ? snd : ObjRef.None;
                }
        }

        /// <summary>
        /// hgame.Duellist.PostBeginPlay: Characters', Intellect clamped to 0..1, its own wand (BecomeItem/WeaponSet/GiveAmmo,
        /// Inventory.cs), the upper-body channel from 'bip01 Spine1', a spell cursor, duel mode at
        /// once with bGoToDuelMode, the comments, Snape (who voices them when present).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (Intellect < 0f) Intellect = 0f;
            if (Intellect > 1f) Intellect = 1f;
            baseWand.GiveToOwner(this, Spawn<baseWand>(this));   // H2.12: BecomeItem, AddInventory, WeaponSet, GiveAmmo
            DuellistAnimChannel = CreateDuellistAnimChannel(new Name("bip01 Spine1"));
            DuellistAnimChannel?.SetOwner(this);
            SpellCursor = Spawn<SpellCursor>();
            if (bGoToDuelMode) PlayerHarry.TurnOnDuelingMode(this);
            fNextTimeACommentCanBeSaid = 0f;
            fGapTime = 0f;
            fillCommentArray();
            foreach (var s in AllActors<ProfSnape>()) { pSnape = s; break; }
            bRotateToDesired = new Duellist().bRotateToDesired;   // Default.bRotateToDesired
        }

        /// <summary>
        /// Engine.Actor.CreateAnimChannel (native 265, AT_Replace) as Duellist.PostBeginPlay uses it: the channel spawned
        /// owned by the duellist with its mesh, DT_None, not colliding. **uncertain**: the native's spawn details (as
        /// harry.CreateHarryAnimChannel).
        /// </summary>
        cAnimChannel CreateDuellistAnimChannel(Name RootBone)
        {
            var ch = Spawn(typeof(cAnimChannel), this, default, Location, Rotation) as cAnimChannel;
            if (ch == null) return null;
            ch.Mesh = Mesh;
            ch.DrawType = EDrawType.DT_None;
            ch.SetCollision(false, false, false);
            ch.RootBoneName = RootBone;
            return ch;
        }

        /// <summary>hgame.Duellist.SetHealthBar: an enemy health manager for this duellist.</summary>
        public virtual void SetHealthBar()
        {
            var EHealth = FancySpawn(typeof(EnemyHealthManager)) as EnemyHealthManager;
            EHealth.Start(this);
        }

        /// <summary>
        /// hgame.Duellist.DeltaHealth: the damage of a spell (0 Rictusempra: the full health as base; else a fifth). On
        /// Harry a quarter of it × the charge (at least 1); on the duellist (0.25·I² − 0.625·I + 0.5) of it × the charge;
        /// at least 1, at most half the health, 0 for an uncharged spell; truncated.
        /// </summary>
        public virtual int DeltaHealth(bool HarryHealth, int SpellType, float SpellCharge) => DuelDamage(HarryHealth, SpellType, SpellCharge, nMaxHealth, Intellect);

        /// <summary>The body of hgame.Duellist.DeltaHealth with the duellist's nMaxHealth and Intellect as arguments (shared
        /// with the experimental PvP duel, Pvp/PvpDuel.cs).</summary>
        public static int DuelDamage(bool HarryHealth, int SpellType, float SpellCharge, int nMaxHealth, float Intellect)
        {
            float MaxHealthRict = nMaxHealth;
            float MaxHealthMimb = nMaxHealth / 5f;
            float Charge = SpellCharge;
            if (HarryHealth && Charge < 1f) Charge = 1f;
            float MaxHealth = SpellType == 0 ? MaxHealthRict : MaxHealthMimb;
            float fDelta = HarryHealth ? MaxHealth / 4f : (0.25f * Intellect * Intellect - 0.625f * Intellect + 0.5f) * MaxHealth;
            fDelta *= Charge;
            if (fDelta < 1f) fDelta = 1f;
            if (fDelta > nMaxHealth / 2f) fDelta = nMaxHealth / 2f;
            if (SpellCharge == 0f) fDelta = 0f;
            return (int)fDelta;
        }

        /// <summary>hgame.Duellist.GetHealth: the health fraction (the health bar).</summary>
        public override float GetHealth() => (float)Health / nMaxHealth;

        /// <summary>hgame.Duellist.PlayIdle: the duel idle on the duellist's animation type.</summary>
        public virtual void PlayIdle() => LoopAnim("duel_idle", 0.8f, 0.25f, 0f, DuellistAnimType);

        public override bool HandleSpellDuelExpelliarmus(baseSpell spell, Vector vHitLocation) => false;

        /// <summary>hgame.Duellist.DuellistSex: true for the male meshes (genmale1/2, Draco).</summary>
        public virtual bool DuellistSex() =>
            Mesh == new ObjRef("HPModels.skhp2_genmale1Mesh") || Mesh == new ObjRef("HPModels.skhp2_genmale2Mesh") || Mesh == new ObjRef("HPModels.skDracoMesh");

        /// <summary>hgame.Duellist.PlaySoundOuch: one of eight seeker ouches (male/female).</summary>
        public virtual void PlaySoundOuch()
        {
            int n = Rand(8) + 1;
            PlaySound(new ObjRef("HPSounds.Quidditch_sfx.Q_" + (DuellistSex() ? "m" : "f") + "seeker_ouch0" + n), SoundSlot.Talk, 2.0f, false, 100000f);
        }

        /// <summary>hgame.Duellist.HarryWonDuel: cursor off, the duel is over, ranks, the won event (duel mode off), idle.</summary>
        public virtual void HarryWonDuel()
        {
            if (PlayerHarry.bDuelIsOver) return;
            TurnOffSpellCursor();
            PlayerHarry.bDuelIsOver = true;
            PlayerHarry.UpdateDuelingRanks(true);
            SentEvent(WonEventName);
            GotoState("stateIdle");
            DuellistAnimChannel.GotoState("stateIdle");
        }

        /// <summary>The shield branch of HandleSpellDuelRictusempra / Mimblewimble: the smack, the spell back, the flash.</summary>
        bool ReboundDuelSpell(baseSpell spell)
        {
            PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_EXP_smack"), SoundSlot.Misc);
            spell.Reflect(this, Math.Min(5.0f, spell.SpellCharge + (5f - spell.SpellCharge) * 0.1f), Math.Min(1000.0f, spell.Speed + (1000f - spell.Speed) * 0.25f));
            DWand.FlashChargeParticles(typeof(Exep_Shield));
            return false;
        }

        /// <summary>hgame.Duellist.HandleSpellDuelRictusempra: shielded → rebound; else stop, damage, ouch; a comment and the
        /// react animation, or Harry wins; 1 s of hit time.</summary>
        public override bool HandleSpellDuelRictusempra(baseSpell spell, Vector vHitLocation)
        {
            if (bReboundingSpells) return ReboundDuelSpell(spell);
            Acceleration = default;
            Velocity = default;
            PlayIdle();
            Health -= DeltaHealth(false, 0, spell.SpellCharge);
            PlaySoundOuch();
            if (Health > 0)
            {
                SayComment(DuelComment.DC_DuelHry, eHouse, true);
                DuellistAnimChannel.DoReactRictusempra();
            }
            else
            {
                SayComment(DuelComment.DC_DuelWin, eHouse, true);
                HarryWonDuel();
            }
            fTimeAfterHit = 1.0f;
            return true;
        }

        /// <summary>hgame.Duellist.HandleSpellDuelMimblewimble: as Rictusempra with a coin flip for the damage; tongue-tied
        /// 4 − 2·Intellect s.</summary>
        public override bool HandleSpellDuelMimblewimble(baseSpell spell, Vector vHitLocation)
        {
            if (bReboundingSpells) return ReboundDuelSpell(spell);
            Acceleration = default;
            Velocity = default;
            PlayIdle();
            PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_MIM_hit"), SoundSlot.Misc);
            if (Rand(2) == 0)
            {
                Health -= DeltaHealth(false, 1, spell.SpellCharge);
                PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_MIM_self_damage"), SoundSlot.Misc);
            }
            else PlaySound(new ObjRef("HPSounds.Magic_sfx.Dueling_MIM_self_lucky"), SoundSlot.Misc);
            if (Health > 0)
            {
                SayComment(DuelComment.DC_DuelHry, eHouse, true);
                DuellistAnimChannel.DoReactMimbleWimble();
            }
            else
            {
                SayComment(DuelComment.DC_DuelWin, eHouse, true);
                HarryWonDuel();
            }
            fTimeAfterHit = 4.0f - 2f * Intellect;
            return true;
        }

        /// <summary>hgame.Duellist.CouldTauntHarry: Harry reeling long enough (1 + 4·Intellect s), not taunting, channel idle.</summary>
        public virtual bool CouldTauntHarry()
        {
            if (PlayerHarry.fTimeAfterHit < 1f + 4f * Intellect) return false;
            if (IsInState("stateTaunt")) return false;
            if (!DuellistAnimChannel.IsInState("stateIdle")) return false;
            return true;
        }

        /// <summary>
        /// hgame.Duellist.Tick: the hit timer (on expiry charge again and patrol); out of Harry's sight → stay; a full
        /// shield charge drops back to attacking; Harry's spell heading here → charge the shield; the shield charged
        /// (0.2·(1 − Intellect)) and the spell close → defend.
        /// </summary>
        public override void Global_Tick(float deltaT)
        {
            base.Global_Tick(deltaT);
            float savedTimeAfterHit = fTimeAfterHit;
            if (fTimeAfterHit > 0f) fTimeAfterHit -= deltaT;
            if (savedTimeAfterHit > 0f && fTimeAfterHit <= 0f)
            {
                StartCharging();
                if (!PlayerHarry.bDuelIsOver) GotoState("statePatrol");
            }
            if (PlayerHarry.bInDuelingMode && !LineOfSightTo(PlayerHarry))
            {
                if (!IsInState("stateStay") && !IsInState("stateShot") && !IsInState("stateDefence") && !IsInState("stateStartDuel"))
                    GotoState("stateStay");
            }
            if (CurrentSpellClass == typeof(spellDuelExpelliarmus) && DWand.ChargingLevel() >= 1f)
            {
                TurnOffSpellCursor();
                StartCharging();
                if (!PlayerHarry.bDuelIsOver) GotoState("statePatrol");
            }
            if (HarrySpellGoesInMyDirection()) StartChargingDefence();
            if (CurrentSpellClass == typeof(spellDuelExpelliarmus) && DWand.ChargingLevel() > 0.2f * (1f - Intellect) && HarrySpellAboutToHitMe())
                GotoState("stateDefence");
        }

        /// <summary>hgame.Duellist.SentEvent: only during the duel; the event (the win/lose cut scene), duel mode off.</summary>
        public virtual void SentEvent(Name EName)
        {
            if (!PlayerHarry.bInDuelingMode) return;
            if (EName.IsNone) return;
            TriggerEvent(EName, null, null);
            PlayerHarry.TurnOffDuelingMode();
        }

        /// <summary>state stateIdle: with bGoToDuelMode start the duel; else the 'Idle' animation over and over.</summary>
        public new partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                switch (pc)
                {
                    case 0:
                        if (self.bGoToDuelMode)
                        {
                            self.PlayerHarry.TurnOnDuelingMode(self);
                            self.GotoState("stateStartDuel");
                            return Stop;
                        }
                        self.PlayAnim("Idle");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.Sleep(0.001f);
                        return 0;
                }
                return Stop;
            }
        }

        static int ShotOrDefence(Duellist self, int pc, bool defence)
        {
            switch (pc)
            {
                case 0:
                    self.Acceleration = default;
                    self.Velocity = default;
                    if (self.AnimSequence != "duel_idle")
                    {
                        self.Sleep(0.001f);
                        return 1;
                    }
                    goto case 2;
                case 1:
                    self.AnimRate = 0f;
                    self.LoopAnim("duel_idle");
                    goto case 2;
                case 2:
                    if (defence) self.DuellistAnimChannel.DoDefence();
                    else self.DuellistAnimChannel.DoCast();
                    return Stop;
            }
            return Stop;
        }

        /// <summary>After the channel's cast/defence: charge again and patrol.</summary>
        static void ShotTick(Duellist self, float dtime)
        {
            self.Global_Tick(dtime);
            if (self.DuellistAnimChannel.bCasting) return;
            self.StartCharging();
            self.GotoState("statePatrol");
        }

        /// <summary>state stateShot: stand still in the duel idle; the channel casts.</summary>
        public partial class stateShot
        {
            public override void BeginState(Actor a) => ((Duellist)a).DuellistAnimChannel.bCasting = true;
            public override void Tick(Actor a, float dtime) => ShotTick((Duellist)a, dtime);
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => ShotOrDefence((Duellist)a, pc, false);
        }

        /// <summary>state stateDefence: stand still in the duel idle; the channel raises the shield.</summary>
        public partial class stateDefence
        {
            public override void BeginState(Actor a) => ((Duellist)a).DuellistAnimChannel.bCasting = true;
            public override void Tick(Actor a, float dtime) => ShotTick((Duellist)a, dtime);
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => ShotOrDefence((Duellist)a, pc, true);
        }

        /// <summary>state stateStay: stop, the duel idle, 0.05 s, patrol.</summary>
        public partial class stateStay
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = default;
                        self.Velocity = default;
                        self.PlayIdle();
                        self.Sleep(0.05f);
                        return 1;
                    case 1:
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>Strafe/run to vNewLoc with the animation (started frozen after a tick unless already playing; the
        /// forward/backward runs always restart), then patrol.</summary>
        static int MoveState(Duellist self, int pc, Name anim, bool always, bool stopAfter)
        {
            switch (pc)
            {
                case 0:
                    if (always || self.AnimSequence != anim)
                    {
                        self.Sleep(0.001f);
                        return 1;
                    }
                    goto case 2;
                case 1:
                    self.AnimRate = 0f;
                    self.LoopAnim(anim);
                    goto case 2;
                case 2:
                    self.MoveTo(self.vNewLoc);
                    return 3;
                case 3:
                    if (stopAfter)
                    {
                        self.Acceleration = default;
                        self.Velocity = default;
                    }
                    self.GotoState("statePatrol");
                    return Stop;
            }
            return Stop;
        }

        /// <summary>stateGoRight / stateGoLeft HitWall: step back 10 instead.</summary>
        static void SideHitWall(Duellist self)
        {
            self.vNewLoc.Y = self.Location.Y;
            self.vNewLoc.Z = self.Location.Z;
            self.vNewLoc.X = self.Location.X + 10f;
            self.GotoState("stateGoBackward");
        }

        public partial class stateGoRight
        {
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => SideHitWall((Duellist)a);
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => MoveState((Duellist)a, pc, "strafe_right", false, false);
        }

        public partial class stateGoLeft
        {
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => SideHitWall((Duellist)a);
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => MoveState((Duellist)a, pc, "strafe_left", false, false);
        }

        public partial class stateGoForward
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => MoveState((Duellist)a, pc, "duel_run", true, true);
        }

        public partial class stateGoBackward
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => MoveState((Duellist)a, pc, "duel_runback", true, true);
        }

        /// <summary>state stateFollowHarry_In_Y_Dir: strafe to Harry's Y (left = +Y).</summary>
        public partial class stateFollowHarry_In_Y_Dir
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                self.vNewLoc = self.PlayerHarry.Location;
                self.vNewLoc.X = self.Location.X;
                self.vNewLoc.Z = self.Location.Z;
                if (self.vNewLoc.Y > self.Location.Y) self.GotoState("stateGoLeft");
                else if (self.vNewLoc.Y < self.Location.Y) self.GotoState("stateGoRight");
                else self.GotoState("statePatrol");
                return Stop;
            }
        }

        /// <summary>state stateFollowHarry_In_X_Dir: step forward (from at/after the start X) or back by ½..1 of
        /// fLimitInXDirection.</summary>
        public partial class stateFollowHarry_In_X_Dir
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                self.vNewLoc.Y = self.Location.Y;
                self.vNewLoc.Z = self.Location.Z;
                if (self.Location.X >= self.StartLocation.X)
                {
                    self.vNewLoc.X = self.Location.X - self.RandRange(self.fLimitInXDirection / 2f, self.fLimitInXDirection);
                    self.GotoState("stateGoForward");
                }
                else
                {
                    self.vNewLoc.X = self.Location.X + self.RandRange(self.fLimitInXDirection / 2f, self.fLimitInXDirection);
                    self.GotoState("stateGoBackward");
                }
                return Stop;
            }
        }

        /// <summary>state stateRunFromHarry (while reeling): stay when already 25·(1 + Intellect) off Harry's line; else
        /// strafe to that offset on the side away from Harry's start line.</summary>
        public partial class stateRunFromHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                var h = self.PlayerHarry;
                float off = 25f * (1f + self.Intellect);
                if (Math.Abs(h.Location.Y - self.Location.Y) > off) { self.GotoState("stateStay"); return Stop; }
                self.vNewLoc = self.Location;
                if (h.Location.Y > self.HarryStartLocation.Y) self.vNewLoc.Y = h.Location.Y - off;
                else self.vNewLoc.Y = h.Location.Y + off;
                if (self.vNewLoc.Y > self.Location.Y) self.GotoState("stateGoLeft");
                else if (self.vNewLoc.Y < self.Location.Y) self.GotoState("stateGoRight");
                else self.GotoState("statePatrol");
                return Stop;
            }
        }

        /// <summary>
        /// state statePatrol: reeling → run from Harry; in line with Harry (within his radius in Y): taunt if he reels long
        /// enough, else cast when seen, not shielding, charged 0.25·(2 − Intellect) and not reeling, else one in five a step
        /// in X, else stay; out of line → follow him in Y.
        /// </summary>
        public partial class statePatrol
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                var h = self.PlayerHarry;
                if (self.fTimeAfterHit > 0f) { self.GotoState("stateRunFromHarry"); return Stop; }
                self.ftemp = h.Location.Y - self.Location.Y;
                if (Math.Abs(self.ftemp) < h.CollisionRadius)
                {
                    if (self.CouldTauntHarry()) self.GotoState("stateTaunt");
                    else if (self.LineOfSightTo(h) && self.CurrentSpellClass != typeof(spellDuelExpelliarmus)
                             && self.DWand.ChargingLevel() > 0.25f * (2f - self.Intellect) && self.fTimeAfterHit <= 0f)
                        self.GotoState("stateShot");
                    else if (self.Rand(5) == 0) self.GotoState("stateFollowHarry_In_X_Dir");
                    else self.GotoState("stateStay");
                }
                else self.GotoState("stateFollowHarry_In_Y_Dir");
                return Stop;
            }
        }

        /// <summary>state stateTaunt: stop, cursor off, one of two taunts, then charge and patrol.</summary>
        public partial class stateTaunt
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = default;
                        self.Velocity = default;
                        self.TurnOffSpellCursor();
                        self.Sleep(0.001f);
                        return 1;
                    case 1:
                        self.AnimRate = 0f;
                        self.PlayAnim(self.Rand(2) == 0 ? "taunt_1" : "taunt_2");
                        self.FinishAnim();
                        return 2;
                    case 2:
                        self.StartCharging();
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateStartDuel: remember both start places, the intro comment, the duel idle once, charge, patrol.</summary>
        public partial class stateStartDuel
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Duellist)a;
                switch (pc)
                {
                    case 0:
                        self.StartLocation = self.Location;
                        self.HarryStartLocation = self.PlayerHarry.Location;
                        self.SayComment(DuelComment.DC_DuelIntro, self.eHouse, true);
                        self.PlayAnim("duel_idle");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.StartCharging();
                        self.GotoState("statePatrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateDead (not entered by the duel code): stop; the game restarts (Level.Game.RestartGame, not
        /// modelled: nothing).</summary>
        public partial class stateDead
        {
            public override void BeginState(Actor a)
            {
                a.Velocity = default;
                a.Acceleration = default;
            }
        }
    }

    /// <summary>Hand port of hgame.cAnimChannel: the duellist's upper-body channel (charge, cast at frame 20/33, shield,
    /// knock-back, the two reactions — each reaction at most 2 s).</summary>
    public partial class cAnimChannel
    {
        static readonly string[] _begin = { "Begin" };
        const int Stop = StateNode.Stop;

        /// <summary>The channel's root bone (CreateAnimChannel's RootBone; native data, not a script variable).</summary>
        public Name RootBoneName;   // in the snapshot: the hand coords read it (H2.12: Duel maps round trip)

        Duellist D => Owner as Duellist;

        public virtual void Cast() => D?.Cast();
        public virtual void DoCast() { if (!IsInState("stateCast")) GotoState("stateCast"); }
        public virtual void DoCharging() { if (!IsInState("stateCharging")) GotoState("stateCharging"); }
        public virtual void DoDefence() { if (!IsInState("stateDefence")) GotoState("stateDefence"); }
        public virtual void DoKnockBack() { if (!IsInState("stateKnockBack")) GotoState("stateKnockBack"); }
        public virtual void DoReactRictusempra() { if (!IsInState("stateReactRictusempra")) GotoState("stateReactRictusempra"); }
        public virtual void DoReactMimbleWimble() { if (!IsInState("stateReactMimbleWimble")) GotoState("stateReactMimbleWimble"); }

        /// <summary>hgame.cAnimChannel.QuitThisState: the duellist patrols (charging again after Rictusempra), channel idle.</summary>
        public virtual void QuitThisState(bool rictusempra)
        {
            D.GotoState("statePatrol");
            if (rictusempra) D.StartCharging();
            GotoState("stateIdle");
        }

        public partial class stateIdle
        {
            public override void BeginState(Actor a) => ((cAnimChannel)a).D?.PlayIdle();
        }

        /// <summary>state stateCast: combined 'Cast' (0.3 tween); the spell leaves at frame 20 of 33.</summary>
        public partial class stateCast
        {
            public override void BeginState(Actor a)
            {
                var self = (cAnimChannel)a;
                self.bCasting = true;
                self.D.DuellistAnimType = EAnimType.AT_Combine;
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (cAnimChannel)a;
                self.Global_Tick(dtime);
                int Frame = (int)(self.AnimFrame * 33f);
                if (Frame >= 20 && self.LastAnimFrame < 20) self.D.Cast();
                self.LastAnimFrame = Frame;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (cAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("Cast", 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.D.DuellistAnimType = EAnimType.AT_Replace;
                        self.bCasting = false;
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateCharging: combined charge loop, then back to idle (the loop keeps playing).</summary>
        public partial class stateCharging
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (cAnimChannel)a;
                self.D.DuellistAnimType = EAnimType.AT_Combine;
                self.LoopAnim("duel_charge", 1f, 0.3f);
                self.GotoState("stateIdle");
                return Stop;
            }
        }

        /// <summary>state stateDefence: rebounding while the Expelliarmus animation plays (the Defence spell first).</summary>
        public partial class stateDefence
        {
            public override void BeginState(Actor a)
            {
                var self = (cAnimChannel)a;
                self.bCasting = true;
                self.D.bReboundingSpells = true;
                self.D.DuellistAnimType = EAnimType.AT_Combine;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (cAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.D.Defence();
                        self.PlayAnim("cast_Expelliarmus", 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.D.DuellistAnimType = EAnimType.AT_Replace;
                        self.D.bReboundingSpells = false;
                        self.bCasting = false;
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateKnockBack: the backfire reaction (combined).</summary>
        public partial class stateKnockBack
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (cAnimChannel)a;
                switch (pc)
                {
                    case 0:
                        self.D.DuellistAnimType = EAnimType.AT_Combine;
                        self.PlayAnim("react_backfire", 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.D.DuellistAnimType = EAnimType.AT_Replace;
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }

        static int React(cAnimChannel self, int pc, Name anim, bool rictusempra)
        {
            switch (pc)
            {
                case 0:
                    self.D.StopCharging();
                    self.PlayAnim(anim, 1f, 0.3f);
                    self.Sleep(0.1f);
                    return 1;
                case 1:
                    self.FinishAnim();
                    return 2;
                case 2:
                    self.D.DuellistAnimType = EAnimType.AT_Replace;
                    self.QuitThisState(rictusempra);
                    return Stop;
            }
            return Stop;
        }

        /// <summary>state stateReactRictusempra: the tickle reaction; at most 2 s; then charge and patrol.</summary>
        public partial class stateReactRictusempra
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (cAnimChannel)a;
                self.fTimeInRictusempra += dtime;
                if (self.fTimeInRictusempra > 2f) self.QuitThisState(true);
            }

            public override void BeginState(Actor a)
            {
                var self = (cAnimChannel)a;
                self.D.DuellistAnimType = EAnimType.AT_Combine;
                self.fTimeInRictusempra = 0f;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => React((cAnimChannel)a, pc, "react_rictusempra", true);
        }

        /// <summary>state stateReactMimbleWimble: the tongue-tied reaction; at most 2 s; then patrol.</summary>
        public partial class stateReactMimbleWimble
        {
            public override void Tick(Actor a, float dtime)
            {
                var self = (cAnimChannel)a;
                self.fTimeInMimbleWimble += dtime;
                if (self.fTimeInMimbleWimble > 2f) self.QuitThisState(false);
            }

            public override void BeginState(Actor a)
            {
                var self = (cAnimChannel)a;
                self.D.DuellistAnimType = EAnimType.AT_Combine;
                self.fTimeInMimbleWimble = 0f;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => React((cAnimChannel)a, pc, "mimblewimble", false);
        }
    }

    /// <summary>Hand port of hgame.DuelTrigger: triggered (the level-load cut scene's "Trigger DuelTrigger"), it sends its
    /// event (bSendEventOnEvent) — overridden: Harry's duel mode against the level's duellist, which starts the duel.</summary>
    public partial class DuelTrigger
    {
        /// <summary>hgame.DuelTrigger.PostBeginPlay (no Super call): the first harry and the first duellist.</summary>
        public override void Global_PostBeginPlay()
        {
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; break; }
            // Not the original (co-op, O2 round 3, owner HD1): the duel is player 1's whichever seat's Harry comes first in
            // the actor list (a partner's pawn never precedes the level's own Harry today; this keeps it so). One player:
            // the first harry is player 1's.
            if (Level?.PlayerHarryActor is harry lead) PlayerHarry = lead;
            foreach (var d in AllActors<Duellist>()) { DuelOpponent = d; break; }
        }

        public override void TriggerEvent(Name EventName, Actor Other, Pawn EventInstigator)
        {
            // Not the original (experimental PvP, H2.11): in a PvP duel the trigger starts the duel between the players.
            var pvp = PvpDuel.Find(XLevel);
            if (pvp != null) { pvp.OnDuelTrigger(); return; }
            if (PlayerHarry == null || DuelOpponent == null) return;
            PlayerHarry.TurnOnDuelingMode(DuelOpponent);
            DuelOpponent.GotoState("stateStartDuel");
        }

        public partial class stateAuto
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("NormalTrigger"); return Stop; }
        }
    }

    /// <summary>hgame.HPawn's duel spell handlers: not affected.</summary>
    public partial class HPawn
    {
        public virtual bool HandleSpellDuelRictusempra(baseSpell spell = null, Vector vHitLocation = default) => false;
        public virtual bool HandleSpellDuelMimblewimble(baseSpell spell = null, Vector vHitLocation = default) => false;
        public virtual bool HandleSpellDuelExpelliarmus(baseSpell spell = null, Vector vHitLocation = default) => false;
    }

    /// <summary>Hand port of hgame.spellDuelRictusempra: flies straight (SeekSpeed 0); the victim decides.</summary>
    public partial class spellDuelRictusempra
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellDuelRictusempra(this, vHitLocation);
        public override bool Global_OnSpellHitHarry(Actor aHit, Vector vHitLocation) => ((harry)aHit).HandleSpellDuelRictusempra(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                a.Velocity = a.Rotation.Vector() * ((baseSpell)a).Speed;
                a.Acceleration = a.Velocity;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellDuelRictusempra)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.spellDuelMimblewimble (speed 400): as Rictusempra.</summary>
    public partial class spellDuelMimblewimble
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellDuelMimblewimble(this, vHitLocation);
        public override bool Global_OnSpellHitHarry(Actor aHit, Vector vHitLocation) => ((harry)aHit).HandleSpellDuelMimblewimble(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                a.Velocity = a.Rotation.Vector() * ((baseSpell)a).Speed;
                a.Acceleration = a.Velocity;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellDuelMimblewimble)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.spellDuelExpelliarmus: no flight (speed 0) — it sits on the wand tip for its 1 s life.</summary>
    public partial class spellDuelExpelliarmus
    {
        public override void Global_PostBeginPlay() => base.Global_PostBeginPlay();
        public override void OnSpellInit() { }
        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellDuelExpelliarmus(this, vHitLocation);
        public override bool Global_OnSpellHitHarry(Actor aHit, Vector vHitLocation) => ((harry)aHit).HandleSpellDuelExpelliarmus(this, vHitLocation);

        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a) { }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellDuelExpelliarmus)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                if (self.SpellWand != null) self.SetLocation(self.SpellWand.GetWandEndPoint());   // Accessed None without a wand
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.SpellSelector (the duel HUD's spell icons, keys 1–3): it registers with player 1's HUD
    /// (polling every 0.2 s until there is one) and keeps the selection; the drawing is the presentation's.</summary>
    public partial class SpellSelector
    {
        /// <summary>hgame.SpellSelector.PostBeginPlay (the icon textures are the presentation's).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetTimer(0.2f, true);
        }

        public override void Global_Destroyed()
        {
            ((Level?.PlayerHarryActor as harry)?.myHUD as HPHud)?.RegisterSpellSelector(null);
            base.Global_Destroyed();
        }

        public override void Global_Timer()
        {
            if ((Level?.PlayerHarryActor as harry)?.myHUD is HPHud hud)
            {
                hud.RegisterSpellSelector(this);
                SetTimer(0f, false);
            }
        }

        public virtual void SetSelection(ESpellSelection SSelection) => CurrSelection = SSelection;
    }

    public partial class HPHud
    {
        /// <summary>hgame.HPHud.RegisterSpellSelector.</summary>
        public virtual void RegisterSpellSelector(SpellSelector RegSpellSelector) => managerSpellSelector = RegSpellSelector;
    }

    public partial class Characters
    {
        static readonly (int beans, string level, string mesh, string skin)[] _duels =
        {
            (10, "Duel01", "skhp2_genmale2Mesh", "skhp2_genmale1_1"), (15, "Duel02", "skhp2_genfemale1Mesh", "skhp2_genfemale1_6"),
            (20, "Duel03", "skhp2_genfemale1Mesh", "skhp2_genfemale1_4"), (25, "Duel04", "skhp2_genmale2Mesh", "skhp2_genmale1_3"),
            (35, "Duel05", "skhp2_genmale1Mesh", "skhp2_genmale1_0"), (50, "Duel06", "skhp2_genfemale2Mesh", "skhp2_genfemale1_3"),
            (70, "Duel07", "skhp2_genmale2Mesh", "skhp2_genmale1_7"), (100, "Duel08", "skhp2_genfemale1Mesh", "skhp2_genfemale1_2"),
            (150, "Duel09", "skhp2_genfemale1Mesh", "skhp2_genfemale1_0"), (200, "Duel10", "skhp2_genmale1Mesh", "skhp2_genmale1_2"),
        };

        /// <summary>
        /// hgame.Characters.SetEverythingForTheDuel (harry.TravelPostAccept, every character): a duel vendor of a rank Harry
        /// has reached appears (from GSTATE080 on, not in 120/150/160/170, not while Harry is Goyle) with its duel's look,
        /// prize and level; its level trigger (spawned once) is not touchable.
        /// </summary>
        public virtual void SetEverythingForTheDuel()
        {
            var h = PlayerHarry;
            if (h == null) return;   // Accessed None in the original reads 0 for DuelRankHarry: the rank test returns
            if (h.bIsGoyle) return;
            if (DuelRank <= 0 || DuelRank > 10) return;
            if (DuelRank > h.DuelRankHarry) return;
            int nGameState = h.ConvertGameStateToNumber();
            if (nGameState < 80 || nGameState == 120 || nGameState == 150 || nGameState == 160 || nGameState == 170) return;
            bHidden = false;
            SetCollision(true, true, true);
            var d = _duels[DuelRank - 1];
            DuelBeans = d.beans;
            string DuelLevelName = d.level;
            Mesh = new ObjRef("HPModels." + d.mesh);
            MultiSkins[0] = new ObjRef("HPModels.Skins." + d.skin + "Tex0");
            MultiSkins[1] = new ObjRef("HPModels.Skins." + d.skin + "Tex1");
            if (DuelLevelTrigger == null) DuelLevelTrigger = Spawn<TriggerChangeLevel>();
            if (DuelLevelTrigger != null)
            {
                DuelLevelTrigger.NewMapName = DuelLevelName;
                DuelLevelTrigger.SetCollision(false, false, false);
            }
        }
    }

    /// <summary>Hand port of hgame.JarBeans (the duel prize jar): "AddBeans" gives 2 × the duel's beans, one jellybean
    /// flying to the HUD every 0.1 s (at most 30, the rest in the last), or at once when fast-forwarding.</summary>
    public partial class JarBeans
    {
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string sActualCommand = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(sActualCommand, "Capture") || EqI(sActualCommand, "Release")) return true;
            if (EqI(sActualCommand, "AddBeans"))
            {
                nAddBeans = 2 * PlayerHarry.DuelRankBeans;
                if (bFastFlag)
                {
                    sgJBeans = PlayerHarry.managerStatus.GetStatusGroup(typeof(StatusGroupJellybeans));
                    siJBeans = sgJBeans.GetStatusItem(typeof(StatusItemJellybeans));
                    siJBeans.IncrementCount(nAddBeans);
                    if (cue != "") Global_CutCue(cue);
                }
                else
                {
                    strCueAddBeansDone = cue;
                    bCutBypass = false;
                    fWaitAfterDone = 0f;
                    GotoState("GiveHarryBeans");
                }
                return true;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        public partial class GiveHarryBeans
        {
            public override void CutBypass(Actor a)
            {
                a.Global_CutBypass();
                a.GotoState("Idle");
            }

            public override void Tick(Actor a, float fDelta)
            {
                var self = (JarBeans)a;
                if (self.bCutBypass) return;
                if (self.nAddBeans > 0)
                {
                    if (self.fTimeBetweenBeans >= 0.1f)
                    {
                        self.fTimeBetweenBeans = 0f;
                        if (self.nAddBeans < self.nPointsPerBean) self.nPointsPerBean = self.nAddBeans;
                        self.NewJellybean = self.FancySpawn(typeof(Jellybean), null, default, self.vTopOfJar) as Jellybean;
                        if (self.NewJellybean != null)   // Accessed None in the original if the spawn failed
                        {
                            self.NewJellybean.SetPhysics(EPhysics.PHYS_Walking);
                            self.NewJellybean.nPickupIncrement = self.nPointsPerBean;
                            self.NewJellybean.DoPickupProp();
                        }
                        self.nAddBeans -= self.nPointsPerBean;
                    }
                    else self.fTimeBetweenBeans += fDelta;
                }
                else if (self.fWaitAfterDone < 0.5f) self.fWaitAfterDone += fDelta;
                else self.GotoState("Idle");
            }

            public override void BeginState(Actor a)
            {
                var self = (JarBeans)a;
                self.vTopOfJar = self.Location;
                self.vTopOfJar.Z += self.CollisionHeight;
                self.nPointsPerBean = self.nAddBeans > 30 ? self.nAddBeans / 30 : 1;
                self.sgJBeans = self.PlayerHarry.managerStatus.GetStatusGroup(typeof(StatusGroupJellybeans));
                self.siJBeans = self.sgJBeans.GetStatusItem(typeof(StatusItemJellybeans));
                self.sgJBeans.SetEffectTypeToPermanent();
                self.sgJBeans.SetCutSceneRenderMode(true);
                self.fTimeBetweenBeans = 0.1f;
            }

            public override void EndState(Actor a)
            {
                var self = (JarBeans)a;
                if (self.nAddBeans > 0) self.siJBeans.IncrementCount(self.nAddBeans);
                self.sgJBeans.SetEffectTypeToNormal();
                self.sgJBeans.SetCutSceneRenderModeToNormal();
                if (self.strCueAddBeansDone != "") self.Global_CutCue(self.strCueAddBeansDone);
            }
        }
    }

    public partial class BaseCam
    {
        /// <summary>hgame.BaseCam.SetFOV: a FOV controller to the angle over the time.</summary>
        public virtual void SetFOV(float fFOV, float fTime = 0f, bool bEaseTo = false) => Spawn<FOVController>()?.Init(fFOV, fTime, bEaseTo);

        /// <summary>state hgame.BaseCam.StateDuelingCam: the duel settings on Harry, placed at once; distance, rotation and
        /// position follow.</summary>
        public partial class StateDuelingCam
        {
            public override void BeginState(Actor a)
            {
                var self = (BaseCam)a;
                self.InitSettings(self.CamSetDueling, true, false);
                self.InitTarget(self.PlayerHarry);
                self.InitPositionAndRotation(true);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (BaseCam)a;
                self.UpdateDistance(fTimeDelta);
                self.UpdateRotation(fTimeDelta);
                self.UpdatePosition(fTimeDelta);
            }
        }
    }
}

namespace HP.Game.HP2.HPParticle
{
    /// <summary>Hand port of HPParticle.duelRictusempra_hit: the hit sparkle stays on the hit actor.</summary>
    public partial class duelRictusempra_hit
    {
        public override void Global_Tick(float t)
        {
            base.Global_Tick(t);
            if (HitActor == null) return;
            SetLocation(HitActor.Location);
        }
    }

    /// <summary>Hand port of HPParticle.duelMimblewimble_hit: the hit sparkle stays on the hit actor.</summary>
    public partial class duelMimblewimble_hit
    {
        public override void Global_Tick(float t)
        {
            base.Global_Tick(t);
            if (HitActor == null) return;
            SetLocation(HitActor.Location);
        }
    }
}
