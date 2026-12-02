// Not the original (cheats, owner 2026-11-13)
using System;
using System.Collections.Generic;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1
{
    /// <summary>
    /// **Not the original (cheats, owner 2026-11-13):** the remake's cheats page acts on the player Harrys through the
    /// game's own functions where it has them (baseHarry.AddBeans / AddHousePoints show the HUD counters as a pick-up
    /// does; a spawned WC* card falls, bounces and is collected as one from HPBase.SpawnThingy). Health is the
    /// original's lifePotions, filled to MaxLifePotions (baseHarry.AddHealth's clamp). Called between simulation ticks
    /// on the machine that runs the simulation (offline, online host).
    /// </summary>
    public static class Hp1Cheats
    {
        /// <summary>The 25 card classes and their IDs (HProps.WC&lt;Name&gt;.PostBeginPlay, WizzardCardIcon.cs), in baseHarry.WizardCards order.</summary>
        public static readonly (Type type, int id)[] Cards =
        {
            (typeof(WCDumbldore), 101), (typeof(WCMerlin), 1), (typeof(WCToke), 28), (typeof(WCMuldoon), 10), (typeof(WCWaffling), 24),
            (typeof(WCOddball), 18), (typeof(WCShimpling), 8), (typeof(WCAgrippa), 2), (typeof(WCScamander), 19), (typeof(WCStroulger), 47),
            (typeof(WCWright), 35), (typeof(WCGriffindor), 41), (typeof(WCFay), 17), (typeof(WCBott), 69), (typeof(WCSlytherin), 48),
            (typeof(WCVablatsky), 37), (typeof(WCWildsmith), 62), (typeof(WCOllerton), 57), (typeof(WCKetteridge), 49), (typeof(WCWoodcroft), 96),
            (typeof(WCHufflepuff), 72), (typeof(WCRavenclaw), 82), (typeof(WCPlumpton), 83), (typeof(WCHerpo), 11), (typeof(WCPotter), 100),
        };

        /// <summary>Full health (lifePotions = MaxLifePotions).</summary>
        public static void Heal(baseHarry h)
        {
            if (h == null) return;
            h.lifePotions = h.MaxLifePotions;
        }

        /// <summary>baseHarry.AddBeans (the bean counter shows as on a pick-up).</summary>
        public static void AddBeans(baseHarry h, int n) => h?.AddBeans(n);

        /// <summary>baseHarry.AddHousePoints (Harry's points become Gryffindor's; the other houses follow as in the original).</summary>
        public static void AddHousePoints(baseHarry h, int n) => h?.AddHousePoints(n);

        /// <summary>
        /// Spawns, in front of <paramref name="h"/>, the first card (WizardCards order) that none of
        /// <paramref name="players"/> has and that is not already lying in the level. Returns the card's class name, or
        /// null when every card is collected (or none could be placed).
        /// </summary>
        public static string SpawnUncollectedCard(baseHarry h, IEnumerable<baseHarry> players)
        {
            if (h == null) return null;
            var all = players?.Where(p => p != null).ToList() ?? new List<baseHarry> { h };
            var lying = new HashSet<Type>(h.AllActors<WizzardCardIcon>().Where(c => !c.bDeleteMe).Select(c => c.GetType()));
            foreach (var (type, id) in Cards)
            {
                if (lying.Contains(type) || all.Any(p => HasCard(p, id))) continue;
                Vector ahead = ToVector(new Rotator(0, h.Rotation.Yaw, 0));
                foreach (var loc in new[] { h.Location + ahead * 96f + Vec(0, 0, 32), h.Location + ahead * 48f + Vec(0, 0, 32), h.Location + Vec(0, 0, 64) })
                {
                    var card = h.Spawn(type, null, default, loc);
                    if (card != null) return type.Name;
                }
                return null;
            }
            return null;
        }

        public static bool HasCard(baseHarry h, int id)
        {
            if (h?.WizardCards == null) return false;
            foreach (var c in h.WizardCards) if (c.ID == id && c.bHasCard) return true;
            return false;
        }
    }
}
