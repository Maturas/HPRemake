using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HarryPotter;
using Unreal.Formats.Script;

namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.QuidCommentator (work/hp1/src/Hub2/QuidCommentator.uc) (M4.10): the match commentary's line
    /// selection. A comment kind has per-house variant lists (dialog names in the class defaults); SayComment picks the
    /// house list (opponent → generic opponent → generic), the oldest-said variant (random among never-said ones, the
    /// running 1/n draw), blocks repeats for 45 s and waits for the last line plus a 1.0–2.4 s gap.
    /// The comment table: the scaffold does not carry the nested struct defaults (Comments[i].House[h].Variant[v]),
    /// so it is read at run time from the class defaults (<see cref="LoadCommentTable"/>; a placed commentator gets
    /// them from the level loader). Without them every SayComment returns false (as a commentator with no lines).
    /// </summary>
    public partial class QuidCommentator
    {
        /// <summary>Script-default comment table (dialog names per comment/house/variant) read once from the packages.</summary>
        static string[,,] _table;
        static readonly object _tableLock = new object();

        /// <summary>
        /// Reads Hub2.QuidCommentator.default.Comments[*].House[*].Variant[*].DlgName from the class defaults
        /// (<see cref="Hp1Classes.LoadLevel"/> calls it). Later commentators get these names.
        /// </summary>
        public static void LoadCommentTable(ClassRegistry reg)
        {
            if (reg == null) return;
            lock (_tableLock)
            {
                if (_table != null) return;
                ClassDefaults defs;
                try { defs = reg.GetDefaults("QuidCommentator"); } catch (Exception) { return; }
                if (defs == null) return;
                var t = new string[(int)QuidComment.QC_NumComments, 4, QC_MAX_COMMENT_VARIANTS];
                for (int c = 0; c < (int)QuidComment.QC_NumComments; c++)
                {
                    var cv = defs[c == 0 ? "Comments" : "Comments[" + c + "]"];
                    if (cv == null) continue;
                    for (int h = 0; h < 4; h++)
                        for (int v = 0; v < QC_MAX_COMMENT_VARIANTS; v++)
                            t[c, h, v] = Unquote(cv["House"]?[h]?["Variant"]?[v]?["DlgName"]?.ToText());
                }
                _table = t;
            }
        }

        /// <summary>For tests: sets the comment table (comment, house, variant → dialog name).</summary>
        public static void SetCommentTable(string[,,] t) { lock (_tableLock) _table = t; }

        static string Unquote(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2);
            return s;
        }

        partial void OnConstructed()
        {
            // Allocate the nested arrays the generated constructor leaves unallocated.
            for (int c = 0; c < Comments.Length; c++)
            {
                if (Comments[c].House == null) Comments[c].House = new VarCommentInfo[4];
                for (int h = 0; h < 4; h++)
                    if (Comments[c].House[h].Variant == null) Comments[c].House[h].Variant = new CommentInfo[QC_MAX_COMMENT_VARIANTS];
            }
            ApplyCommentTable();
        }

        /// <summary>Fills empty dialog names from the loaded table (the class defaults).</summary>
        void ApplyCommentTable()
        {
            string[,,] t;
            lock (_tableLock) t = _table;
            if (t == null) return;
            for (int c = 0; c < Comments.Length && c < t.GetLength(0); c++)
                for (int h = 0; h < 4; h++)
                    for (int v = 0; v < QC_MAX_COMMENT_VARIANTS; v++)
                        if (string.IsNullOrEmpty(Comments[c].House[h].Variant[v].DlgName))
                            Comments[c].House[h].Variant[v].DlgName = t[c, h, v] ?? "";
        }

        /// <summary>Hub2.QuidCommentator.PostBeginPlay: finds the BroomHarry; nothing said yet.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            ApplyCommentTable();
            Harry = null;
            foreach (var h in AllActors<BroomHarry>()) { Harry = h; break; }
            fNextTimeACommentCanBeSaid = 0f;
            fGapTime = 0f;
        }

        /// <summary>Hub2.QuidCommentator.SetOpponent.</summary>
        public virtual void SetOpponent(HouseAffiliation eNewOpponent) { eOpponent = eNewOpponent; }

        /// <summary>Hub2.QuidCommentator.TimeLeftUntilSafeToSayAComment: next-safe time − now + 0.1, plus 0.1 (no gap) or the gap.</summary>
        public virtual float TimeLeftUntilSafeToSayAComment(bool bNoGap = default)
        {
            float fTimeLeft = fNextTimeACommentCanBeSaid - Level.TimeSeconds + 0.1f;
            fTimeLeft += bNoGap ? fNoGapTimeBetweenComments : fGapTime;
            return fTimeLeft;
        }

        /// <summary>Hub2.QuidCommentator.CommentHasBeenSaidBefore.</summary>
        public virtual bool CommentHasBeenSaidBefore(QuidComment eComment) => Comments[(int)eComment].bHasBeenSaid;

        /// <summary>The dialog name of the last line said (presentation/tests; not in the original).</summary>
        public string LastDlgName;

        /// <summary>
        /// Hub2.QuidCommentator.SayComment: see the class summary. The dialog sound comes from HPBase.baseDialog's
        /// FindDialog lookup (the narrator's, Hp1Content); its duration sets the next safe time.
        /// </summary>
        public virtual bool SayComment(QuidComment eComment, TeamAffiliation eTeam = default, bool bNoGap = default)
        {
            bool bSaid = false;
            if (eComment == QuidComment.QC_None) return false;
            float now = Level.TimeSeconds;
            if (bNoGap) { if (now < fNextTimeACommentCanBeSaid + fNoGapTimeBetweenComments) return false; }
            else { if (now < fNextTimeACommentCanBeSaid + fGapTime) return false; }

            HouseAffiliation eHouse = HouseAffiliation.HA_Gryffindor;
            switch (eTeam)
            {
                case TeamAffiliation.TA_Gryffindor: eHouse = HouseAffiliation.HA_Gryffindor; break;
                case TeamAffiliation.TA_Opponent: eHouse = eOpponent; break;
                case TeamAffiliation.TA_Neutral: eHouse = HouseAffiliation.HA_Gryffindor; break;
            }
            ref var com = ref Comments[(int)eComment];
            if (string.IsNullOrEmpty(com.House[(int)eHouse].Variant[0].DlgName))
            {
                if (eTeam != TeamAffiliation.TA_Opponent) return false;
                eHouse = HouseAffiliation.HA_Ravenclaw;
                if (string.IsNullOrEmpty(com.House[(int)eHouse].Variant[0].DlgName))
                {
                    eHouse = HouseAffiliation.HA_Gryffindor;
                    if (string.IsNullOrEmpty(com.House[(int)eHouse].Variant[0].DlgName)) return false;
                }
            }
            ref var house = ref com.House[(int)eHouse];

            int OldestVariant = 0, Tied = 0, Variant = 0;
            float OldestTime = now;
            while (Variant < QC_MAX_COMMENT_VARIANTS && !string.IsNullOrEmpty(house.Variant[Variant].DlgName))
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
                    if (FRand() <= 1f / Tied)
                    {
                        OldestVariant = Variant;
                        OldestTime = -1f;
                    }
                }
                ++Variant;
            }
            house.Variations = Variant;
            Variant = OldestVariant;

            ref var v = ref house.Variant[Variant];
            if (!v.bHasBeenSaid || now > v.fTimeLastSaid + fMinTimeBeforeCommentRepeat)
            {
                float duration = 0f;
                if (v.DlgSound.IsNone)
                {
                    // Harry.TheNarrator.FindDialog(name, out sound, out text): the HP1 dialog data (Hp1Content).
                    var src = Hp1Content.DialogOf(XLevel);
                    if (src != null)
                    {
                        v.DlgText = src.LocalizeDialog(v.DlgName);
                        if (src.TryGetDialogSound(v.DlgName, out var snd, out duration)) v.DlgSound = snd;
                    }
                }
                else duration = GetSoundDuration(v.DlgSound);
                if (!v.DlgSound.IsNone)
                {
                    PlaySound(v.DlgSound, Hp1Slot.Talk, 1f, false, 10000f);
                    bSaid = true;
                    v.fTimeLastSaid = now;
                    house.fTimeLastSaid = now;
                    com.fTimeLastSaid = now;
                    v.bHasBeenSaid = true;
                    house.bHasBeenSaid = true;
                    com.bHasBeenSaid = true;
                    LastDlgName = v.DlgName;
                    fNextTimeACommentCanBeSaid = now + (duration > 0f ? duration : GetSoundDuration(v.DlgSound));
                    fGapTime = FRand() * (fMaxGapTimeBetweenComments - fMinGapTimeBetweenComments) + fMinGapTimeBetweenComments;
                }
            }
            return bSaid;
        }
    }
}
