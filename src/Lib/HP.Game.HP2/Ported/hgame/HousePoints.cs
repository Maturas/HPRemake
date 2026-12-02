using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.StatusGroupHousePoints (H2.4, data side; the HUD layout functions are the presentation's): the
    /// "Housepoints" cut subject of the Transition days (UpdateHousepoints &lt;letter&gt; adds random points to the three other
    /// houses), the Quidditch match update, tie resolution and the "Is&lt;House&gt;Ahead" cut questions.
    /// </summary>
    public partial class StatusGroupHousePoints
    {
        /// <summary>hgame.StatusGroupHousePoints.PostBeginPlay: the cut name the Transition scripts capture.</summary>
        public override void Global_PostBeginPlay() => CutName = strCUT_NAME;

        // hgame.StatusGroupHousePoints.GetGroupFinalXY / GetGroupFinalXY_2 / GetGroupFlyOriginXY: HUD layout (presentation).
        public override void GetGroupFinalXY(bool bMenuMode, HP.Game.HP2.Engine.Canvas Canvas, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY) { }
        public override void GetGroupFinalXY_2(bool bMenuMode, int nCanvasSizeX, int nCanvasSizeY, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY)
        {
            float f = GetScaleFactor(nCanvasSizeX);
            nOutX = (int)(nCanvasSizeX - f * nIconWidth - f * 4);
            nOutY = (int)(f * 4);
        }
        public override void GetGroupFlyOriginXY(bool bMenuMode, HP.Game.HP2.Engine.Canvas Canvas, int nIconWidth, int nIconHeight, ref int nOutX, ref int nOutY) { }

        int R(float a, float b) => (int)RandRange(a, b);   // UnrealScript float → int: truncation

        /// <summary>
        /// hgame.StatusGroupHousePoints.TransitionUpdateHousepoints: per Transition day letter A–F a random amount for
        /// Ravenclaw, Hufflepuff, Slytherin (in that RandRange order); another letter is an error message only (adds 0).
        /// </summary>
        public virtual void TransitionUpdateHousepoints(string strTransitionLetter)
        {
            int r = 0, h = 0, s = 0;
            switch (strTransitionLetter?.ToUpperInvariant())
            {
                case "A": r = R(15, 50); h = R(15, 50); s = R(40, 80); break;
                case "B": r = R(35, 70); h = R(40, 75); s = R(60, 110); break;
                case "C": r = R(50, 70); h = R(50, 70); s = R(70, 130); break;
                case "D": r = R(100, 150); h = R(80, 160); s = R(190, 230); break;
                case "E": r = R(50, 130); h = R(20, 40); s = R(40, 70); break;
                case "F": r = R(160, 220); h = R(160, 220); s = R(180, 250); break;
                default: break;   // ClientMessage (error text) only
            }
            AddThree(r, h, s);
        }

        /// <summary>hgame.StatusGroupHousePoints.QuidditchUpdateHousepoints: per match 0–5 (same pattern).</summary>
        public virtual void QuidditchUpdateHousepoints(int nMatch)
        {
            int r = 0, h = 0, s = 0;
            switch (nMatch)
            {
                case 0: r = R(0, 10); h = R(0, 10); s = R(5, 10); break;
                case 1: r = R(10, 50); h = R(10, 50); s = R(25, 50); break;
                case 2: r = R(50, 100); h = R(50, 100); s = R(75, 100); break;
                case 3: r = R(100, 150); h = R(100, 150); s = R(125, 150); break;
                case 4: r = R(150, 200); h = R(150, 200); s = R(175, 200); break;
                case 5: r = R(200, 250); h = R(200, 250); s = R(225, 250); break;
                default: break;   // ClientMessage (error text) only
            }
            AddThree(r, h, s);
        }

        void AddThree(int r, int h, int s)
        {
            GetStatusItem(typeof(StatusItemRavenclawPts)).IncrementCount(r);
            GetStatusItem(typeof(StatusItemHufflePuffPts)).IncrementCount(h);
            GetStatusItem(typeof(StatusItemSlytherinPts)).IncrementCount(s);
            ResolveTies();
        }

        /// <summary>hgame.StatusGroupHousePoints.CutCommand: Capture/Release accepted; UpdateHousepoints &lt;letter&gt; then the cue.</summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture") || EqI(c, "Release")) return true;
            if (EqI(c, "UpdateHousepoints"))
            {
                TransitionUpdateHousepoints(ParseDelimitedString(Command, " ", 2, false));
                CutCue(cue);
                return true;
            }
            return false;
        }

        /// <summary>hgame.StatusGroupHousePoints.CutQuestion: Is{Gryffindor,Slytherin,Hufflepuff,Ravenclaw}Ahead.</summary>
        public override bool CutQuestion(string question)
        {
            CutErrorString = "";
            if (EqI(question, "IsGryffindorAhead")) return IsHouseAhead(typeof(StatusItemGryffindorPts));
            if (EqI(question, "IsSlytherinAhead")) return IsHouseAhead(typeof(StatusItemSlytherinPts));
            if (EqI(question, "IsHufflepuffAhead")) return IsHouseAhead(typeof(StatusItemHufflePuffPts));
            if (EqI(question, "IsRavenclawAhead")) return IsHouseAhead(typeof(StatusItemRavenclawPts));
            return base.CutQuestion(question);
        }

        /// <summary>hgame.StatusGroupHousePoints.ResolveTies: unless all four are 0, Ravenclaw, Hufflepuff, Slytherin in turn
        /// move off any tie.</summary>
        public virtual void ResolveTies()
        {
            var g = GetStatusItem(typeof(StatusItemGryffindorPts));
            var s = GetStatusItem(typeof(StatusItemSlytherinPts));
            var h = GetStatusItem(typeof(StatusItemHufflePuffPts));
            var r = GetStatusItem(typeof(StatusItemRavenclawPts));
            if (g.GetCount() == 0 && s.GetCount() == 0 && h.GetCount() == 0 && r.GetCount() == 0) return;
            AdjustIfTie(ref r, g, h, s);
            AdjustIfTie(ref h, r, g, s);
            AdjustIfTie(ref s, h, r, g);
        }

        /// <summary>hgame.StatusGroupHousePoints.AdjustIfTie: step down while tied (not below 0), then up while tied.</summary>
        public virtual void AdjustIfTie(ref StatusItem siAdjust, StatusItem siCompare1, StatusItem siCompare2, StatusItem siCompare3)
        {
            bool Tied(StatusItem a) => a.nCount == siCompare1.nCount || a.nCount == siCompare2.nCount || a.nCount == siCompare3.nCount;
            while (siAdjust.nCount > 0)
            {
                if (Tied(siAdjust)) --siAdjust.nCount;
                else return;
            }
            while (true)
            {
                if (Tied(siAdjust)) ++siAdjust.nCount;
                else return;
            }
        }

        /// <summary>hgame.StatusGroupHousePoints.IsHouseAhead: the strict leader in the order G, S, H, R is that house.</summary>
        public virtual bool IsHouseAhead(Type classItem)
        {
            var g = GetStatusItem(typeof(StatusItemGryffindorPts));
            var r = GetStatusItem(typeof(StatusItemRavenclawPts));
            var h = GetStatusItem(typeof(StatusItemHufflePuffPts));
            var s = GetStatusItem(typeof(StatusItemSlytherinPts));
            var win = g;
            if (s.nCount > win.nCount) win = s;
            if (h.nCount > win.nCount) win = h;
            if (r.nCount > win.nCount) win = r;
            return classItem == win.GetType();
        }

        /// <summary>hgame.StatusGroupHousePoints.PutGryffInLead: R ≤ H ≤ S ≤ G made strict with 1–10 random steps.</summary>
        public virtual void PutGryffInLead()
        {
            int g = GetStatusItem(typeof(StatusItemGryffindorPts)).GetCount();
            int r = GetStatusItem(typeof(StatusItemRavenclawPts)).GetCount();
            int h = GetStatusItem(typeof(StatusItemHufflePuffPts)).GetCount();
            int s = GetStatusItem(typeof(StatusItemSlytherinPts)).GetCount();
            if (h <= r) h = (int)(r + RandRange(1, 10));
            if (s <= h) s = (int)(h + RandRange(1, 10));
            if (g <= s) g = (int)(s + RandRange(1, 10));
            GetStatusItem(typeof(StatusItemRavenclawPts)).SetCount(r);
            GetStatusItem(typeof(StatusItemHufflePuffPts)).SetCount(h);
            GetStatusItem(typeof(StatusItemSlytherinPts)).SetCount(s);
            GetStatusItem(typeof(StatusItemGryffindorPts)).SetCount(g);
        }
    }
}
