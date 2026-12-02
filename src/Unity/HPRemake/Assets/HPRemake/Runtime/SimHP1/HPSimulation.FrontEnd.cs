using HP.Game.HP1.FrontEnd;
using HP.Game.HP1.HPBase;

namespace HPRemake.Simulation
{
    /// <summary>The book menu's view of a player's Harry (FEReportPage numbers, story book 6's card check).</summary>
    public sealed partial class HPSimulation
    {
        /// <summary>The front end's player (null without a baseHarry in that slot).</summary>
        public IFrontEndPlayer FrontEndPlayer(int slot) => Host.PawnOf(slot) is baseHarry h ? new HarryView(h) : null;

        sealed class HarryView : IFrontEndPlayer, IFrontEndCards
        {
            readonly baseHarry _h;
            public HarryView(baseHarry h) { _h = h; }
            public int numBeans => _h.numBeans;
            public int numStars => _h.numStars;
            public int NumCards => _h.getNumCards();
            public int maxPointsPerHouse => _h.maxPointsPerHouse;
            public int HousePointsGryffindor => _h.getNumHousePointsGryffindor();
            public int HousePointsSlytherin => _h.getNumHousePointsSlytherin();
            public int HousePointsHufflepuff => _h.getNumHousePointsHufflePuff();
            public int HousePointsRavenclaw => _h.getNumHousePointsRavenclaw();
            public int HousePointsHarry => _h.getNumHousePointsHarry();
            /// <summary>Not the original timing: a simulation write from presentation (story book 6, end of the game only).</summary>
            public void AddCard(int id) => _h.addcard(id);
            /// <summary>baseHarry.WizardCards[i] for the folio (FEFolioPage).</summary>
            public bool WizardCard(int i, out int id)
            {
                id = -1;
                if (_h.WizardCards == null || i < 0 || i >= _h.WizardCards.Length) return false;
                id = _h.WizardCards[i].ID;
                return _h.WizardCards[i].bHasCard;
            }
        }
    }
}
