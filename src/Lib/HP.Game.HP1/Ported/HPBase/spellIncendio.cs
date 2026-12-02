using HP.Sim;
using HP.Sim.Engine;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spellIncendio (work/hp1/src/HPBase/spellIncendio.uc): Incendio (M4.2). It flies like every
    /// baseSpell (Speed 500, Incend_fly trail, Incend_hit on a hit); creatures with eVulnerableToSpell = SPELL_Incendio
    /// are chosen by the reticle (baseWand.ChooseSpell) and react through baseChar.TakeSpellEffect → HandleIncendioSpell.
    /// </summary>
    public partial class spellIncendio
    {
        /// <summary>HPBase.spellIncendio.PlayIncantateSound: one of 3 whispered takes (sneaking) or one of 3 spoken takes (Rand(3)).</summary>
        public override void PlayIncantateSound(bool bSneaking)
        {
            if (bSneaking)
            {
                switch (Rand(3))
                {
                    case 0: PlaySound("HPSounds.Har_inc.QSpells9_a_q"); break;
                    case 1: PlaySound("HPSounds.Har_inc.QSpells9_b_q"); break;
                    case 2: PlaySound("HPSounds.Har_inc.QSpells9_c_q"); break;
                }
            }
            else
            {
                switch (Rand(3))
                {
                    case 0: PlaySound("HPSounds.Har_inc.Spells5"); break;
                    case 1: PlaySound("HPSounds.Har_inc.Spells5_a"); break;
                    case 2: PlaySound("HPSounds.Har_inc.Spells5_b"); break;
                }
            }
        }
    }
}
