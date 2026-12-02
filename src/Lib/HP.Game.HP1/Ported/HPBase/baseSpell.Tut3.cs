using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellAloho (work/hp1/src/HPBase/spellAloho.uc): Alohomora. Flies like every baseSpell; the
    /// chests, padlocks' spell triggers and bAlohoTarget props react to its exact class (M4.1).
    /// </summary>
    public partial class spellAloho
    {
        /// <summary>HPBase.spellAloho.PostBeginPlay: Super, loop 'all' at rate 2.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
        }

        /// <summary>HPBase.spellAloho.PlayIncantateSound: the whispered take (sneaking, no draw) or one of 3 spoken takes (Rand(3)).</summary>
        public override void PlayIncantateSound(bool bSneaking)
        {
            if (bSneaking)
            {
                PlaySound("HPSounds.Har_inc.QSpells4_q");
            }
            else
            {
                switch (Rand(3))
                {
                    case 0: PlaySound("HPSounds.Har_inc.Spells3"); break;
                    case 1: PlaySound("HPSounds.Har_inc.Spells3_a"); break;
                    case 2: PlaySound("HPSounds.Har_inc.Spells3_e"); break;
                }
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.SPELLLEV (work/hp1/src/HPBase/SPELLLEV.uc): Wingardium Leviosa. baseProps with bCanLevitate
    /// start levitating when it touches them (baseProps.startLevitate, M4.1).
    /// </summary>
    public partial class SPELLLEV
    {
        /// <summary>
        /// HPBase.SPELLLEV.PlayIncantateSound: 2 whispered takes (Rand(2)) or Rand(7) over 6 spoken takes — case 4 has no
        /// line in the original, so a draw of 4 plays nothing (kept).
        /// </summary>
        public override void PlayIncantateSound(bool bSneaking)
        {
            if (bSneaking)
            {
                switch (Rand(2))
                {
                    case 0: PlaySound("HPSounds.Har_inc.QSpells7_1_q"); break;
                    case 1: PlaySound("HPSounds.Har_inc.QSpells7_3_q"); break;
                }
            }
            else
            {
                switch (Rand(7))
                {
                    case 0: PlaySound("HPSounds.Har_inc.Spells2"); break;
                    case 1: PlaySound("HPSounds.Har_inc.Spells2_a"); break;
                    case 2: PlaySound("HPSounds.Har_inc.Spells2_b"); break;
                    case 3: PlaySound("HPSounds.Har_inc.Spells2_c"); break;
                    case 5: PlaySound("HPSounds.Har_inc.Spells2_f"); break;
                    case 6: PlaySound("HPSounds.Har_inc.Spells2_g"); break;
                }
            }
        }
    }

    /// <summary>
    /// Hand port of HPBase.SPELLPostLEV (work/hp1/src/HPBase/SPELLPostLEV.uc): the "sustain" spell chosen for a prop that
    /// is already levitating (eVulnerableToSpell = SPELL_WingSustain).
    /// </summary>
    public partial class SPELLPostLEV
    {
        /// <summary>
        /// HPBase.SPELLPostLEV.Tick: remembers the direction from its target (rot = rotator(Location − Target.Location);
        /// the SetRotation after it is commented out in the original), then Super (the trail follows).
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            Rot = ToRotator(Location - LocationOf(Target));
            base.Global_Tick(DeltaTime);
        }
    }
}
