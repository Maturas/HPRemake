using HP.Sim;
using HP.Sim.Engine;

// H2.6: hgame.harry.TakeDamage (difficulty scaling, flashes, knock-back, hurt emotes, health, Wiggenwell auto-quaff) and
// the knock-back arm state. Death itself (KillHarry, stateDead) and the Wiggenwell drink are later chunks (stubs).
// Golden: h2_4 hub_gnome (poison clouds, Health 100 → 94; H26HorklumpsTests).

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>Reacts to a gnome's theft without applying damage.</summary>
        public virtual void HarryKnockBack()
        {
            PlayHurtEmoteSound();
            if (CarryingActor != null) DropCarryingActor();
            HarryAnimChannel?.DoKnockBack();
            Acceleration *= new Vector(0f, 0f, 1f);
        }

        /// <summary>hgame.harry.TakeDamage. The two debug ClientMessage lines ("argghhh I'm HIT") are left out.</summary>
        public override void Global_TakeDamage(int Damage, Pawn InstigatedBy, Vector HitLocation, Vector Momentum, Name DamageType)
        {
            if (CarryingActor != null && CarryingActor == InstigatedBy) return;
            bool bPlayHurtSound = true, bFallDamage = false;
            float fDamageScaled = Damage;
            switch (Difficulty)
            {
                case 0: fDamageScaled *= fDamageMultiplier_Easy; break;     // DifficultyEasy
                case 1: fDamageScaled *= fDamageMultiplier_Medium; break;   // DifficultyMedium
                case 2: fDamageScaled *= fDamageMultiplier_Hard; break;     // DifficultyHard
            }
            int FinalDamage = UScript.Int(UMath.FMax(fDamageScaled, fMinDamageScalar));
            float fFlashScale = UMath.Clamp(FinalDamage, 20.0f, 60.0f);
            if (DamageType == "Falling") ClientFlash(-0.02f * fFlashScale, new Vector(20f, 20f, 20f) * fFlashScale);
            else if (DamageType == "Ectoplasma")
            {
                if (!bEctoFlashed)
                {
                    bEctoFlashed = true;
                    ClientFlash(-0.03f * fFlashScale, new Vector(9.375f, 14.0625f, 4.6875f) * fFlashScale);
                }
            }
            else if (DamageType == "PoisonCloud") ClientFlash(-0.01171875f * fFlashScale, new Vector(7.8f, 11.718f, 11.718f) * fFlashScale);

            if (!HarryIsDead())
            {
                if (CarryingActor != null) DropCarryingActor();
                bThrow = false;
                if (DamageType == "ZonePain" || DamageType == "pit" || DamageType == "Crushed" || DamageType == "RolledOver")
                {
                    bPlayHurtSound = false;
                    if ((DamageType == "Crushed" || DamageType == "RolledOver") && GetHealthCount() > 0) bPlayHurtSound = true;
                    if (DamageType == "ZonePain" || DamageType == "pit") bInstantDeath = true;
                    if (DamageType == "Crushed" || DamageType == "RolledOver") bClubDeath = true;
                    if (DamageType == "RolledOver") bSlowDeath = true;
                    FinalDamage = 1000;
                    if (DamageType == "ZonePain" || DamageType == "pit") bHidden = true;
                }
                else
                {
                    if (DamageType == "Falling" && FinalDamage > 20) bFallDamage = true;
                    if (iEctoRefCount > 0)
                    {
                        if (!bPlayedEctoKnockBack || ++iEctoHurtSoundCount >= 6) iEctoHurtSoundCount = 0;
                        else bPlayHurtSound = false;
                    }
                    if (DamageType == "AcidHit")
                    {
                        if (fTimeSinceLastAcidHit < 0.333f) FinalDamage = 0;
                        else fTimeSinceLastAcidHit = 0f;
                    }
                    if (iWebAnimRefCount > 0)
                    {
                        if (!bPlayedEctoKnockBack || ++iEctoHurtSoundCount >= 6) iEctoHurtSoundCount = 0;
                        else bPlayHurtSound = false;
                    }
                    bool bPlayKnockBack = true;
                    // The original tests iEctoRefCount twice in a row (same body); the second test is a no-op after the first.
                    for (int i = 0; i < 2; i++)
                    {
                        if (iEctoRefCount > 0)
                        {
                            if (bPlayedEctoKnockBack) bPlayKnockBack = false;
                            bPlayedEctoKnockBack = true;
                        }
                    }
                    if (bPlayKnockBack) HarryAnimChannel?.DoKnockBack();
                    Acceleration *= new Vector(0f, 0f, 1f);
                }
                if (bPlayHurtSound) PlayHurtEmoteSound();
            }
            if (GetHealthCount() > 0 && !bFraserMode)
            {
                AddHealth(-FinalDamage);
                if (GetHealthCount() <= 0.0f)
                {
                    // Not the original (co-op, O2): a partner's auto-quaff draws on the party's potions (player 1's, Coop.cs).
                    var siWiggenPotion = (managerStatus != null ? CoopPartyStatus : null)?.GetStatusItem(typeof(StatusGroupPotions), typeof(StatusItemWiggenwell));
                    if (bAutoQuaff && !bFallDamage && !bInstantDeath && !bClubDeath && siWiggenPotion != null && siWiggenPotion.nCount >= 1)
                    {
                        AddHealth(1);
                        DoDrinkWiggenwell();
                    }
                    else bHarryKilled = true;
                }
                if (BossTarget != null) BossTarget.OnEvent(bHarryKilled ? "HarryWasKilled" : "HarryWasHurt");
                if (bHarryKilled) KillHarry(true);
            }
        }

        /// <summary>hgame.harry.PlayHurtEmoteSound: one of 15 ouches (Goyle: his 26 lines; the original's switch also has
        /// two unreachable duplicate cases).</summary>
        public virtual void PlayHurtEmoteSound()
        {
            if (bIsGoyle)
            {
                int r = Rand(26);
                string s = r switch
                {
                    0 => "PC_AsG_Adv7aSlyth_26", 1 => "PC_AsG_Adv7aSlyth_26a", 2 => "PC_AsG_Adv7aSlyth_26b",
                    3 => "PC_AsG_Emote_13", 4 => "PC_AsG_Emote_13a", 5 => "PC_AsG_Emote_13b",
                    6 => "PC_AsG_Adv7aSlyth_25", 7 => "PC_AsG_Adv7aSlyth_25a", 8 => "PC_AsG_Adv7aSlyth_25b", 9 => "PC_AsG_Adv7aSlyth_25c",
                    10 => "PC_AsG_Emote_14", 11 => "PC_AsG_Emote_14a", 12 => "PC_AsG_Emote_14b",
                    13 => "PC_AsG_Emote_15", 14 => "PC_AsG_Emote_15a", 15 => "PC_AsG_Emote_15b",
                    16 => "PC_AsG_Adv7aSlyth_27", 17 => "PC_AsG_Adv7aSlyth_27a", 18 => "PC_AsG_Adv7aSlyth_27b",
                    19 => "PC_AsG_Adv7aSlyth_28", 20 => "PC_AsG_Adv7aSlyth_28a", 21 => "PC_AsG_Adv7aSlyth_28b",
                    22 => "PC_AsG_Emote_16", 23 => "PC_AsG_Emote_16a", 24 => "PC_AsG_Emote_16b", _ => "PC_AsG_Emote_17",
                };
                PlaySound(new ObjRef("HPSounds.Har_Emotes." + s), SoundSlot.Talk);
            }
            else PlaySound(HurtSound[Rand(15)], SoundSlot.Talk);
        }
    }

    public partial class cHarryAnimChannel
    {
        /// <summary>hgame.cHarryAnimChannel.DoKnockBack.</summary>
        public virtual void DoKnockBack()
        {
            if (!IsInState("stateKnockBack") && !IsInState("stateEctoJump")) GotoState("stateKnockBack");
        }

        /// <summary>state stateKnockBack: the KnockBack anim combined over the legs; back to casting or idle.</summary>
        public partial class stateKnockBack
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override bool CanPickSomethingUp(cHarryAnimChannel self) => false;
            public override void BeginState(Actor a)
            {
                var self = (cHarryAnimChannel)a;
                if (self.H != null) self.H.HarryAnimType = EAnimType.AT_Combine;
            }

            public override int Code(Actor a, int pc)
            {
                var self = (cHarryAnimChannel)a;
                var h = self.H;
                switch (pc)
                {
                    case 0:
                        if (h != null && h.bHarryUsingSword && h.Weapon is baseWand w && w.ChargingLevel() > 0)
                        {
                            w.CastSpell(w, default, typeof(spellSwordFire));   // Adv12Chamber's sword (H2.10, Basilisk.cs)
                            h.StopAiming();
                        }
                        self.PlayAnim(new Name("KnockBack"), 1f, 0.3f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (h != null) h.HarryAnimType = EAnimType.AT_Replace;
                        self.GotoState(h != null && h.PlayerIsAiming() ? "stateCasting" : "stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
