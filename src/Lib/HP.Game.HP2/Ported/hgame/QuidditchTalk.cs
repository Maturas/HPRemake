using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP2.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.12 (hp2quid): the Quidditch voices — hgame.QuidditchCommentator (Lee Jordan's 42 comment types × 6 house variants
// from QuidSet.int), QuidditchPlayerDialogMgr (the players' shouts), QuidditchCrowdDialogMgr (the stands), QuidditchTauntMgr
// (Harry and Draco against Slytherin) and OliverWoodCommentMgr (the lesson). Each picks a variant weighted by how long ago
// it was said (unsaid 300, said: age past the repeat time, capped at 300), voices it (AllDialog.<id>) and keeps the next
// line back by its length plus a random gap. work/hp2/src/hgame/*.uc.

namespace HP.Game.HP2.hgame
{
    internal static class QuidDialog
    {
        /// <summary>DynamicLoadObject("AllDialog." + id, class'Sound') (None when it does not exist).</summary>
        public static ObjRef Load(Actor a, string id)
            => a.XLevel?.GameText != null && a.XLevel.GameText.TryGetSound("AllDialog." + id, out var snd, out _) ? snd : ObjRef.None;

        /// <summary>Localize(Key, "line"+Variant, File) with the engine's "&lt;?...?&gt;" marker for a missing key → "".</summary>
        public static string LineId(Actor a, string section, int variant, string file)
        {
            string Id = a.XLevel != null ? a.XLevel.Localize(section, "line" + variant, file) : "<";
            return InStr(Id, "<") > -1 ? "" : Id;
        }

        /// <summary>The candidates' weight: unsaid 300, else the age past the repeat time (capped at 300).</summary>
        public static float Age(bool said, float timeLastSaid, float now, float repeat)
        {
            if (!said) return 300.0f;
            float fAge = now - (timeLastSaid + repeat);
            return fAge > 300f ? 300.0f : fAge;
        }

        /// <summary>The weighted pick (one FRand): the first candidate whose weight exceeds what is left of the choice.</summary>
        public static int Pick(Actor a, float[] weights, int n, float total)
        {
            int i = 0;
            float fChoice = a.FRand() * total;
            while (i < n - 1)
            {
                if (weights[i] > fChoice) break;
                fChoice -= weights[i];
                ++i;
            }
            return i;
        }
    }

    /// <summary>Hand port of hgame.QuidditchCommentator.</summary>
    public partial class QuidditchCommentator
    {
        const int HA_Neutral = 4, HA_Opponent = 5;

        static VarCommentInfo NewVar() => new VarCommentInfo { Variant = new CommentInfo[QC_MAX_COMMENT_VARIANTS] };

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            fNextTimeACommentCanBeSaid = 0f;
            fGapTime = FRand() * (fMaxGapTimeBetweenComments - fMinGapTimeBetweenComments) + fMinGapTimeBetweenComments;
            bMute = false;
            fVolume = 1.0f;
            fillCommentArray();
        }

        public virtual void SetOpponent(HouseAffiliation eNewOpponent) => eOpponent = eNewOpponent;
        public virtual void SetMute(bool bNewMute) => bMute = bNewMute;
        public virtual void SetVolume(float fNewVolume) => fVolume = fNewVolume;

        public virtual float TimeLeftUntilSafeToSayAComment(bool bNoGap = false)
        {
            float fTimeLeft = fNextTimeACommentCanBeSaid - Level.TimeSeconds + fNoGapTimeBetweenComments;
            fTimeLeft += bNoGap ? fNoGapTimeBetweenComments : fGapTime;
            return fTimeLeft;
        }

        public virtual bool CommentHasBeenSaidBefore(QuidComment eComment) => Comments[(int)eComment].bHasBeenSaid;

        /// <summary>
        /// hgame.QuidditchCommentator.SayComment: not muted, not before the last line (+ the gap); candidates of the team's
        /// house, then (a named house) the opponent's set, then the neutral set; a weighted pick voiced at 20000 radius.
        /// </summary>
        public virtual bool SayComment(QuidComment eComment, TeamAffiliation eTeam = default, bool bNoGap = false)
        {
            if (eComment == QuidComment.QC_None || bMute) return false;
            if (bNoGap) { if (Level.TimeSeconds < fNextTimeACommentCanBeSaid + fNoGapTimeBetweenComments) return false; }
            else if (Level.TimeSeconds < fNextTimeACommentCanBeSaid + fGapTime) return false;
            int eTeamHouse = 0;
            switch (eTeam)
            {
                case TeamAffiliation.TA_Gryffindor: eTeamHouse = 0; break;
                case TeamAffiliation.TA_Opponent: eTeamHouse = (int)eOpponent; break;
                case TeamAffiliation.TA_Neutral: eTeamHouse = HA_Neutral; break;
            }
            int c = (int)eComment, eHouse = eTeamHouse, iCandidate = 0;
            float fTotalWeight = 0f;
            var w = new float[Candidates.Length];
            bool bDone = false;
            do
            {
                var house = Comments[c].House[eHouse];
                for (int Variant = 0; Variant < house.Variations; ++Variant)
                {
                    float fAge = QuidDialog.Age(house.Variant[Variant].bHasBeenSaid, house.Variant[Variant].fTimeLastSaid, Level.TimeSeconds, fMinTimeBeforeCommentRepeat);
                    if (fAge > 0f && iCandidate < Candidates.Length)
                    {
                        Candidates[iCandidate].eHouse = (HouseAffiliation)eHouse;
                        Candidates[iCandidate].Variant = Variant;
                        Candidates[iCandidate].fWeight = fAge;
                        w[iCandidate] = fAge;
                        fTotalWeight += fAge;
                        ++iCandidate;
                    }
                }
                switch (eHouse)
                {
                    case HA_Neutral: bDone = true; break;
                    case 0: case HA_Opponent: eHouse = HA_Neutral; break;
                    default: eHouse = HA_Opponent; break;
                }
            }
            while (!bDone);
            NumCandidates = iCandidate;
            if (NumCandidates <= 0) return false;
            iCandidate = QuidDialog.Pick(this, w, NumCandidates, fTotalWeight);
            int h = (int)Candidates[iCandidate].eHouse, v = Candidates[iCandidate].Variant;
            ref var hv = ref Comments[c].House[h];
            var dlgSound = hv.Variant[v].dlgSound;
            bool bSaid = false;
            if (!dlgSound.IsNone)
            {
                PlaySound(dlgSound, SoundSlot.Talk, fVolume, false, 20000f);
                bSaid = true;
            }
            hv.Variant[v].fTimeLastSaid = Level.TimeSeconds;
            hv.fTimeLastSaid = Level.TimeSeconds;
            Comments[c].fTimeLastSaid = Level.TimeSeconds;
            hv.Variant[v].bHasBeenSaid = true;
            hv.bHasBeenSaid = true;
            Comments[c].bHasBeenSaid = true;
            if (!dlgSound.IsNone)
            {
                fNextTimeACommentCanBeSaid = Level.TimeSeconds + GetSoundDuration(dlgSound);
                fGapTime = FRand() * (fMaxGapTimeBetweenComments - fMinGapTimeBetweenComments) + fMinGapTimeBetweenComments;
            }
            return bSaid;
        }

        public virtual string EventNumToEventName(int Num) => QuidCommentNames[Num] ?? "";

        /// <summary>hgame.QuidditchCommentator.GetCommentId: QuidSet.int [QCx_EventName] lineN.</summary>
        public virtual string GetCommentId(int eventNum, int House, int Variant)
            => QuidDialog.LineId(this, (QuidCommentHouseNames[House] ?? "") + "_" + EventNumToEventName(eventNum), Variant, "QuidSet");

        /// <summary>hgame.QuidditchCommentator.fillCommentArray: every comment type and house's lines (until the first
        /// missing one) and their voices.</summary>
        public virtual void fillCommentArray()
        {
            for (int C = 0; C < MAX_QUID_COMMENT_NAMES; C++)
                if (Comments[C].House == null)
                {
                    Comments[C].House = new VarCommentInfo[MAX_QUID_COMMENT_HOUSE_NAMES];
                    for (int H = 0; H < MAX_QUID_COMMENT_HOUSE_NAMES; H++) Comments[C].House[H] = NewVar();
                }
            for (int H = 0; H < MAX_QUID_COMMENT_HOUSE_NAMES; H++) Comments[0].House[H].Variations = 0;
            for (int C = 1; C < MAX_QUID_COMMENT_NAMES; C++)
                for (int H = 0; H < MAX_QUID_COMMENT_HOUSE_NAMES; H++)
                {
                    ref var hv = ref Comments[C].House[H];
                    hv.Variations = QC_MAX_COMMENT_VARIANTS;
                    for (int V = 0; V < QC_MAX_COMMENT_VARIANTS; V++)
                    {
                        string sndId = GetCommentId(C, H, V);
                        if (sndId == "")
                        {
                            hv.Variations = V;
                            break;
                        }
                        hv.Variant[V].DlgName = sndId;
                        hv.Variant[V].dlgSound = QuidDialog.Load(this, sndId);
                    }
                }
        }
    }

    /// <summary>Hand port of hgame.QuidditchPlayerDialogMgr: the non-Seeker players shout (male/female, their house).</summary>
    public partial class QuidditchPlayerDialogMgr
    {
        const int HA_Neutral = 4, HA_Opponent = 5;

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            SpeakingPlayers = null;
            NumSpeakingPlayers = 0;
            foreach (var Player in AllActors<QuidditchPlayer>())
                if ((int)Player.Team != 2 && !(Player is Seeker))
                {
                    Player.NextSpeakingPlayer = SpeakingPlayers;
                    SpeakingPlayers = Player;
                    ++NumSpeakingPlayers;
                }
            CurrentSpeakingPlayer = SpeakingPlayers;
            PickNextSpeakingPlayer();
            fNextTimeALineCanBeSaid = 0f;
            fGapTime = FRand() * (fMaxGapTimeBetweenLines - fMinGapTimeBetweenLines) + fMinGapTimeBetweenLines;
            fillDialogArray();
        }

        public virtual void SetOpponent(QuidditchCommentator.HouseAffiliation eNewOpponent) => eOpponent = eNewOpponent;

        public virtual void StartDialog()
        {
            fNextTimeALineCanBeSaid = Level.TimeSeconds + FRand() * 1.0f + 1.0f;
            SetTimer(fNextTimeALineCanBeSaid + fGapTime - Level.TimeSeconds, false);
        }

        public virtual void StopDialog() => SetTimer(0f, false);

        public override void Global_Timer()
        {
            SayADialogLine();
            SetTimer(Math.Max(0.1f, fNextTimeALineCanBeSaid + fGapTime - Level.TimeSeconds), false);
        }

        /// <summary>hgame.QuidditchPlayerDialogMgr.PickNextSpeakingPlayer: 1..N−1 players on (one Rand).</summary>
        public virtual void PickNextSpeakingPlayer()
        {
            if (CurrentSpeakingPlayer == null || NumSpeakingPlayers <= 1) return;
            for (int nSkip = Rand(NumSpeakingPlayers - 1) + 1; nSkip > 0; --nSkip)
            {
                CurrentSpeakingPlayer = CurrentSpeakingPlayer.NextSpeakingPlayer;
                if (CurrentSpeakingPlayer == null) CurrentSpeakingPlayer = SpeakingPlayers;
            }
        }

        public virtual void SayADialogLine()
        {
            PickNextSpeakingPlayer();
            SayDialogLine(true);
        }

        public virtual float TimeLeftUntilSafeToSayALine(bool bNoGap = false)
        {
            float fTimeLeft = fNextTimeALineCanBeSaid - Level.TimeSeconds + fNoGapTimeBetweenLines;
            fTimeLeft += bNoGap ? fNoGapTimeBetweenLines : fGapTime;
            return fTimeLeft;
        }

        public virtual bool DialogLineHasBeenSaidBefore(QuidditchPlayer.Sex eSex)
            => (int)eSex == 2 ? Dialog[0].bHasBeenSaid || Dialog[1].bHasBeenSaid : Dialog[(int)eSex].bHasBeenSaid;

        /// <summary>hgame.QuidditchPlayerDialogMgr.SayDialogLine: the current speaker's sex and house (then the opponent's
        /// and the neutral set), a weighted pick at a third of the volume. Not the original (guard): a neutral-sex speaker
        /// (out of the two-sex table's bounds) says nothing.</summary>
        public virtual bool SayDialogLine(bool bNoGap = false)
        {
            if (bNoGap) { if (Level.TimeSeconds < fNextTimeALineCanBeSaid + fNoGapTimeBetweenLines) return false; }
            else if (Level.TimeSeconds < fNextTimeALineCanBeSaid + fGapTime) return false;
            var sp = CurrentSpeakingPlayer;
            if (sp == null || (int)sp.eSex > 1) return false;
            int eSex = (int)sp.eSex, ePlayerHouse = Math.Min((int)sp.eHouse, 3), eHouse = ePlayerHouse, iCandidate = 0;
            float fTotalWeight = 0f;
            var w = new float[Candidates.Length];
            bool bDone = false;
            do
            {
                var house = Dialog[eSex].House[eHouse];
                for (int Variant = 0; Variant < house.Variations; ++Variant)
                {
                    float fAge = QuidDialog.Age(house.Variant[Variant].bHasBeenSaid, house.Variant[Variant].fTimeLastSaid, Level.TimeSeconds, fMinTimeBeforeLineRepeat);
                    if (fAge > 0f && iCandidate < Candidates.Length)
                    {
                        Candidates[iCandidate].eHouse = (QuidditchCommentator.HouseAffiliation)eHouse;
                        Candidates[iCandidate].Variant = Variant;
                        Candidates[iCandidate].fWeight = fAge;
                        w[iCandidate] = fAge;
                        fTotalWeight += fAge;
                        ++iCandidate;
                    }
                }
                switch (eHouse)
                {
                    case HA_Neutral: bDone = true; break;
                    case 0: case HA_Opponent: eHouse = HA_Neutral; break;
                    default: eHouse = HA_Opponent; break;
                }
            }
            while (!bDone);
            NumCandidates = iCandidate;
            if (NumCandidates <= 0) return false;
            iCandidate = QuidDialog.Pick(this, w, NumCandidates, fTotalWeight);
            int h = (int)Candidates[iCandidate].eHouse, v = Candidates[iCandidate].Variant;
            ref var hv = ref Dialog[eSex].House[h];
            var dlgSound = hv.Variant[v].dlgSound;
            bool bSaid = false;
            if (!dlgSound.IsNone)
            {
                sp.PlaySound(dlgSound, SoundSlot.Talk, 0.333f, false, 5000f);
                bSaid = true;
            }
            hv.Variant[v].fTimeLastSaid = Level.TimeSeconds;
            hv.fTimeLastSaid = Level.TimeSeconds;
            Dialog[eSex].fTimeLastSaid = Level.TimeSeconds;
            hv.Variant[v].bHasBeenSaid = true;
            hv.bHasBeenSaid = true;
            Dialog[eSex].bHasBeenSaid = true;
            if (!dlgSound.IsNone)
            {
                fNextTimeALineCanBeSaid = Level.TimeSeconds + GetSoundDuration(dlgSound);
                fGapTime = FRand() * (fMaxGapTimeBetweenLines - fMinGapTimeBetweenLines) + fMinGapTimeBetweenLines;
            }
            return bSaid;
        }

        /// <summary>hgame.QuidditchPlayerDialogMgr.GetDialogLineId: QuidSet.int [G&lt;M|F&gt;&lt;house&gt;_QuidPlayer] lineN.</summary>
        public virtual string GetDialogLineId(int Sex, int House, int Variant)
            => QuidDialog.LineId(this, "G" + QuidDialogSexNames[Sex] + QuidDialogHouseNames[House] + "_QuidPlayer", Variant, "QuidSet");

        public virtual void fillDialogArray()
        {
            for (int S = 0; S < MAX_QUID_DIALOG_SEX_NAMES; S++)
            {
                if (Dialog[S].House == null)
                {
                    Dialog[S].House = new VarDialogInfo[MAX_QUID_DIALOG_HOUSE_NAMES];
                    for (int H = 0; H < MAX_QUID_DIALOG_HOUSE_NAMES; H++) Dialog[S].House[H].Variant = new DialogInfo[QC_MAX_DIALOG_VARIANTS];
                }
                for (int H = 0; H < MAX_QUID_DIALOG_HOUSE_NAMES; H++)
                {
                    ref var hv = ref Dialog[S].House[H];
                    hv.Variations = QC_MAX_DIALOG_VARIANTS;
                    for (int V = 0; V < QC_MAX_DIALOG_VARIANTS; V++)
                    {
                        string sndId = GetDialogLineId(S, H, V);
                        if (sndId == "") { hv.Variations = V; break; }
                        hv.Variant[V].DlgName = sndId;
                        hv.Variant[V].dlgSound = QuidDialog.Load(this, sndId);
                    }
                }
            }
        }
    }

    /// <summary>Hand port of hgame.QuidditchCrowdDialogMgr: the stands shout (the match-specific lines first).</summary>
    public partial class QuidditchCrowdDialogMgr
    {
        const int HA_Neutral = 4, HA_Opponent = 5;

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            SpeakingCrowds = null;
            NumSpeakingCrowds = 0;
            foreach (var Crowd in AllActors<QuidditchCrowd>())
            {
                Crowd.NextSpeakingCrowd = SpeakingCrowds;
                SpeakingCrowds = Crowd;
                ++NumSpeakingCrowds;
            }
            CurrentSpeakingCrowd = SpeakingCrowds;
            PickNextSpeakingCrowd();
            fNextTimeALineCanBeSaid = 0f;
            fGapTime = FRand() * (fMaxGapTimeBetweenLines - fMinGapTimeBetweenLines) + fMinGapTimeBetweenLines;
        }

        public virtual void SetOpponent(QuidditchCommentator.HouseAffiliation eNewOpponent)
        {
            eOpponent = eNewOpponent;
            fillDialogArray();
        }

        public virtual void StartDialog()
        {
            fNextTimeALineCanBeSaid = Level.TimeSeconds + FRand() * 1.0f + 1.0f;
            SetTimer(fNextTimeALineCanBeSaid + fGapTime - Level.TimeSeconds, false);
        }

        public virtual void StopDialog() => SetTimer(0f, false);

        public override void Global_Timer()
        {
            SayADialogLine();
            SetTimer(Math.Max(0.1f, fNextTimeALineCanBeSaid + fGapTime - Level.TimeSeconds), false);
        }

        public virtual void PickNextSpeakingCrowd()
        {
            if (CurrentSpeakingCrowd == null || NumSpeakingCrowds <= 1) return;
            for (int nSkip = Rand(NumSpeakingCrowds - 1) + 1; nSkip > 0; --nSkip)
            {
                CurrentSpeakingCrowd = CurrentSpeakingCrowd.NextSpeakingCrowd;
                if (CurrentSpeakingCrowd == null) CurrentSpeakingCrowd = SpeakingCrowds;
            }
        }

        public virtual void SayADialogLine()
        {
            PickNextSpeakingCrowd();
            SayDialogLine(true);
        }

        public virtual float TimeLeftUntilSafeToSayALine(bool bNoGap = false)
        {
            float fTimeLeft = fNextTimeALineCanBeSaid - Level.TimeSeconds + fNoGapTimeBetweenLines;
            fTimeLeft += bNoGap ? fNoGapTimeBetweenLines : fGapTime;
            return fTimeLeft;
        }

        public virtual bool DialogLineHasBeenSaidBefore() => Dialog.bHasBeenSaid;

        /// <summary>hgame.QuidditchCrowdDialogMgr.SayDialogLine: the crowd's house (a neutral crowd counts as Gryffindor: the
        /// switch leaves the house at 0), then the opponent's or neutral set; a weighted pick at 0.28 volume.</summary>
        public virtual bool SayDialogLine(bool bNoGap = false)
        {
            if (bNoGap) { if (Level.TimeSeconds < fNextTimeALineCanBeSaid + fNoGapTimeBetweenLines) return false; }
            else if (Level.TimeSeconds < fNextTimeALineCanBeSaid + fGapTime) return false;
            var cr = CurrentSpeakingCrowd;
            if (cr == null || Dialog.House == null) return false;
            int a = (int)cr.Affiliation, eCrowdHouse = a <= 3 ? a : 0, eHouse = eCrowdHouse, iCandidate = 0;
            float fTotalWeight = 0f;
            var w = new float[Candidates.Length];
            bool bDone = false;
            do
            {
                var house = Dialog.House[eHouse];
                for (int Variant = 0; Variant < house.Variations; ++Variant)
                {
                    float fAge = QuidDialog.Age(house.Variant[Variant].bHasBeenSaid, house.Variant[Variant].fTimeLastSaid, Level.TimeSeconds, fMinTimeBeforeLineRepeat);
                    if (fAge > 0f && iCandidate < Candidates.Length)
                    {
                        Candidates[iCandidate].eHouse = (QuidditchCommentator.HouseAffiliation)eHouse;
                        Candidates[iCandidate].Variant = Variant;
                        Candidates[iCandidate].fWeight = fAge;
                        w[iCandidate] = fAge;
                        fTotalWeight += fAge;
                        ++iCandidate;
                    }
                }
                switch (eHouse)
                {
                    case HA_Neutral: bDone = true; break;
                    case 0: case HA_Opponent: eHouse = HA_Neutral; break;
                    default: eHouse = eHouse == (int)eOpponent ? HA_Opponent : HA_Neutral; break;
                }
            }
            while (!bDone);
            NumCandidates = iCandidate;
            if (NumCandidates <= 0) return false;
            iCandidate = QuidDialog.Pick(this, w, NumCandidates, fTotalWeight);
            int h = (int)Candidates[iCandidate].eHouse, v = Candidates[iCandidate].Variant;
            ref var hv = ref Dialog.House[h];
            var dlgSound = hv.Variant[v].dlgSound;
            bool bSaid = false;
            if (!dlgSound.IsNone)
            {
                cr.PlaySound(dlgSound, SoundSlot.Talk, 0.28f, false, 5000f);
                bSaid = true;
            }
            hv.Variant[v].fTimeLastSaid = Level.TimeSeconds;
            hv.fTimeLastSaid = Level.TimeSeconds;
            Dialog.fTimeLastSaid = Level.TimeSeconds;
            hv.Variant[v].bHasBeenSaid = true;
            hv.bHasBeenSaid = true;
            Dialog.bHasBeenSaid = true;
            if (!dlgSound.IsNone)
            {
                fNextTimeALineCanBeSaid = Level.TimeSeconds + GetSoundDuration(dlgSound);
                fGapTime = FRand() * (fMaxGapTimeBetweenLines - fMinGapTimeBetweenLines) + fMinGapTimeBetweenLines;
            }
            return bSaid;
        }

        public virtual string GetDialogLineId(int Sex, int House, int Variant, bool bMatchSpecific)
        {
            string Key = "G" + QuidDialogSexNames[Sex] + QuidDialogHouseNames[House] + "_QuidCrowd";
            if (bMatchSpecific) Key += QuidDialogMatchNames[Math.Min((int)eOpponent, 3)] + "Mat";
            return QuidDialog.LineId(this, Key, Variant, "QuidSet");
        }

        /// <summary>hgame.QuidditchCrowdDialogMgr.fillDialogArray: per house, the match-specific lines then the general ones,
        /// both sexes, into one list. Not the original (guard): the list is cut at the array's 30 entries.</summary>
        public virtual void fillDialogArray()
        {
            if (Dialog.House == null)
            {
                Dialog.House = new VarDialogInfo[MAX_QUID_DIALOG_HOUSE_NAMES];
                for (int H = 0; H < MAX_QUID_DIALOG_HOUSE_NAMES; H++) Dialog.House[H].Variant = new DialogInfo[QC_MAX_DIALOG_VARIANTS];
            }
            for (int H = 0; H < MAX_QUID_DIALOG_HOUSE_NAMES; H++)
            {
                int V = 0;
                bool B = true;
                do
                {
                    for (int S = 0; S < MAX_QUID_DIALOG_SEX_NAMES; S++)
                        for (int L = 0; L < QC_MAX_DIALOG_VARIANTS; L++)
                        {
                            string sndId = GetDialogLineId(S, H, L, B);
                            if (sndId == "") break;
                            if (V < QC_MAX_DIALOG_VARIANTS)
                            {
                                Dialog.House[H].Variant[V].DlgName = sndId;
                                Dialog.House[H].Variant[V].dlgSound = QuidDialog.Load(this, sndId);
                            }
                            ++V;
                        }
                    B = !B;
                }
                while (!B);
                Dialog.House[H].Variations = Math.Min(V, QC_MAX_DIALOG_VARIANTS);
            }
        }
    }

    /// <summary>Hand port of hgame.QuidditchTauntMgr (Slytherin matches): Harry and the Seeker taunt each other when close.</summary>
    public partial class QuidditchTauntMgr
    {
        const int HA_Neutral = 4;

        // hgame.QuidditchTauntMgr.default.Taunts (the scaffold keeps no nested arrays): [taunt][house][variant] DlgName.
        static readonly string[][][] DefaultTaunts =
        {
            null,
            new[] { new[] { "PC_Hry_QuidTaunts_16" }, null, null, new[] { "PC_Drc_QuidTaunts_03", "PC_Drc_QuidTaunts_05", "PC_Drc_QuidTaunts_07", "PC_Drc_QuidTaunts_10", "PC_Drc_QuidTaunts_11" }, null, null },
            new[] { new[] { "PC_Hry_QuidTaunts_13", "PC_Hry_QuidTaunts_14" }, null, null, new[] { "PC_Drc_QuidTaunts_12", "PC_Drc_QuidTaunts_15" }, null, null },
            new[] { null, null, null, new[] { "PC_Drc_QuidTaunts_01", "PC_Drc_QuidTaunts_08" }, null, null },
        };

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            Seeker = null;
            foreach (var s in AllActors<Seeker>()) if ((int)s.Team == 1) { Seeker = s; break; }
            foreach (var c in AllActors<QuidditchCommentator>()) { Commentator = c; break; }
            fNextTimeALineCanBeSaid = 0f;
            fGapTime = FRand() * (fMaxGapTimeBetweenLines - fMinGapTimeBetweenLines) + fMinGapTimeBetweenLines;
            bSeekersInRange = false;
            fTimeInRange = -1.0f;
            InitTauntArray();
        }

        public virtual void SetOpponent(QuidditchCommentator.HouseAffiliation eNewOpponent) => eOpponent = eNewOpponent;

        public virtual void StartTaunts()
        {
            bSeekersInRange = false;
            fTimeInRange = -1.0f;
            fNextTimeALineCanBeSaid = Level.TimeSeconds + FRand() * 2.0f;
            SetTimer(Math.Max(0.2f, TimeLeftUntilSafeToSayALine(true)), false);
        }

        public virtual void StopTaunts()
        {
            SetTimer(0f, false);
            if (Commentator != null && Commentator.fVolume > 0.6f) Commentator.SetVolume(1.0f);
        }

        public override void Global_Timer()
        {
            SayATaunt();
            SetTimer(Math.Max(0.2f, TimeLeftUntilSafeToSayALine(true)), false);
        }

        /// <summary>
        /// hgame.QuidditchTauntMgr.SayATaunt: seekers within 200: the commentator quieter; after 2 s side by side (the
        /// Seeker healthy, Harry above 10 health): Draco on a potion just drunk, then on a recent kick (whoever was kicked
        /// last is taunted), else an idle taunt from either (one Rand).
        /// </summary>
        public virtual bool SayATaunt()
        {
            if (harry == null || Seeker == null) return false;
            if (VSize(harry.Location - Seeker.Location) < harry.TrackingOffsetRange_Horz * 2.0f)
            {
                if (!bSeekersInRange)
                {
                    bSeekersInRange = true;
                    fTimeInRange = Level.TimeSeconds;
                    if (Commentator != null && Commentator.fVolume > 0.6f) Commentator.SetVolume(0.65f);
                }
            }
            else if (bSeekersInRange)
            {
                bSeekersInRange = false;
                if (Commentator != null && Commentator.fVolume > 0.6f) Commentator.SetVolume(1.0f);
                float fTimeLeft = Commentator != null ? Commentator.TimeLeftUntilSafeToSayAComment(true) : 0f;
                if (fTimeLeft > 0.1f)
                {
                    fNextTimeALineCanBeSaid = Level.TimeSeconds + fTimeLeft;
                    return false;
                }
            }
            if (!bSeekersInRange || fTimeInRange < 2.0f || Seeker.bStunned || Seeker.fHealth < 25f || Seeker.fHealth > 95f || harry.Health <= 10) return false;
            bool bSaid = false;
            float fTimeSinceDrank = Level.TimeSeconds - harry.fTimeLastDrank;
            if (fTimeSinceDrank > 0.75f && fTimeSinceDrank < 3.0f)
            {
                bSaid = SayTaunt(QuidTaunt.QT_Potion, QuidditchCommentator.TeamAffiliation.TA_Opponent, true);
                if (bSaid) harry.fTimeLastDrank = -1.0f;
            }
            if (!bSaid && Level.TimeSeconds - fNextTimeALineCanBeSaid > 4.0f)
            {
                float fHarryTimeSinceKicked = Level.TimeSeconds - harry.fTimeLastKicked;
                float fSeekerTimeSinceKicked = Level.TimeSeconds - Seeker.fTimeLastKicked;
                if ((fHarryTimeSinceKicked > 0.75f && fHarryTimeSinceKicked < 3.0f) || (fSeekerTimeSinceKicked > 0.75f && fSeekerTimeSinceKicked < 3.0f))
                {
                    if (fHarryTimeSinceKicked <= fSeekerTimeSinceKicked)
                    {
                        bSaid = SayTaunt(QuidTaunt.QT_Kicked, QuidditchCommentator.TeamAffiliation.TA_Opponent, true);
                        if (bSaid) harry.fTimeLastKicked = -1.0f;
                    }
                    else
                    {
                        bSaid = SayTaunt(QuidTaunt.QT_Kicked, QuidditchCommentator.TeamAffiliation.TA_Gryffindor, true);
                        if (bSaid) Seeker.fTimeLastKicked = -1.0f;
                    }
                }
            }
            if (!bSaid && TimeLeftUntilSafeToSayALine(false) <= 0f)
                bSaid = SayTaunt(QuidTaunt.QT_Idle, Rand(2) == 0 ? QuidditchCommentator.TeamAffiliation.TA_Opponent : QuidditchCommentator.TeamAffiliation.TA_Gryffindor, true);
            return bSaid;
        }

        public virtual float TimeLeftUntilSafeToSayALine(bool bNoGap = false)
        {
            float fTimeLeft = fNextTimeALineCanBeSaid - Level.TimeSeconds + fNoGapTimeBetweenLines;
            fTimeLeft += bNoGap ? fNoGapTimeBetweenLines : fGapTime;
            return fTimeLeft;
        }

        public virtual bool TauntHasBeenSaidBefore(QuidTaunt eTaunt) => Taunts[(int)eTaunt].bHasBeenSaid;

        /// <summary>hgame.QuidditchTauntMgr.SayTaunt: Harry (Gryffindor) or the Seeker (opponent) says a weighted pick.</summary>
        public virtual bool SayTaunt(QuidTaunt eTaunt, QuidditchCommentator.TeamAffiliation eTeam = default, bool bNoGap = false)
        {
            if (bNoGap) { if (Level.TimeSeconds < fNextTimeALineCanBeSaid + fNoGapTimeBetweenLines) return false; }
            else if (Level.TimeSeconds < fNextTimeALineCanBeSaid + fGapTime) return false;
            int eHouse = 0;
            Pawn Speaker = null;
            switch (eTeam)
            {
                case QuidditchCommentator.TeamAffiliation.TA_Gryffindor: eHouse = 0; Speaker = harry; break;
                case QuidditchCommentator.TeamAffiliation.TA_Opponent: eHouse = (int)eOpponent; Speaker = Seeker; break;
                case QuidditchCommentator.TeamAffiliation.TA_Neutral: eHouse = HA_Neutral; Speaker = null; break;
            }
            int t = (int)eTaunt, iCandidate = 0;
            if (Taunts[t].House == null) return false;
            float fTotalWeight = 0f;
            var w = new float[Candidates.Length];
            var house = Taunts[t].House[eHouse];
            for (int Variant = 0; Variant < house.Variations; ++Variant)
            {
                float fAge = QuidDialog.Age(house.Variant[Variant].bHasBeenSaid, house.Variant[Variant].fTimeLastSaid, Level.TimeSeconds, fMinTimeBeforeLineRepeat);
                if (fAge > 0f && iCandidate < Candidates.Length)
                {
                    Candidates[iCandidate].Variant = Variant;
                    Candidates[iCandidate].fWeight = fAge;
                    w[iCandidate] = fAge;
                    fTotalWeight += fAge;
                    ++iCandidate;
                }
            }
            NumCandidates = iCandidate;
            if (NumCandidates <= 0) return false;
            iCandidate = QuidDialog.Pick(this, w, NumCandidates, fTotalWeight);
            int v = Candidates[iCandidate].Variant;
            ref var hv = ref Taunts[t].House[eHouse];
            var dlgSound = hv.Variant[v].dlgSound;
            bool bSaid = false;
            if (!dlgSound.IsNone && Speaker != null)
            {
                Speaker.PlaySound(dlgSound, SoundSlot.Talk, 1.0f);
                bSaid = true;
            }
            hv.Variant[v].fTimeLastSaid = Level.TimeSeconds;
            hv.fTimeLastSaid = Level.TimeSeconds;
            Taunts[t].fTimeLastSaid = Level.TimeSeconds;
            hv.Variant[v].bHasBeenSaid = true;
            hv.bHasBeenSaid = true;
            Taunts[t].bHasBeenSaid = true;
            if (!dlgSound.IsNone)
            {
                fNextTimeALineCanBeSaid = Level.TimeSeconds + GetSoundDuration(dlgSound);
                fGapTime = FRand() * (fMaxGapTimeBetweenLines - fMinGapTimeBetweenLines) + fMinGapTimeBetweenLines;
            }
            return bSaid;
        }

        /// <summary>hgame.QuidditchTauntMgr.InitTauntArray: the defaults' line names, their voices, the variations.</summary>
        public virtual void InitTauntArray()
        {
            for (int C = 0; C < MAX_QUID_TAUNT_NAMES; C++)
            {
                Taunts[C].House = new VarDialogInfo[MAX_QUID_TAUNT_HOUSE_NAMES];
                for (int H = 0; H < MAX_QUID_TAUNT_HOUSE_NAMES; H++)
                {
                    Taunts[C].House[H].Variant = new DialogInfo[QT_MAX_TAUNT_VARIANTS];
                    var names = DefaultTaunts[C]?[H];
                    if (names != null) for (int V = 0; V < names.Length; V++) Taunts[C].House[H].Variant[V].DlgName = names[V];
                }
            }
            for (int H = 0; H < MAX_QUID_TAUNT_HOUSE_NAMES; H++) Taunts[0].House[H].Variations = 0;
            for (int C = 1; C < MAX_QUID_TAUNT_NAMES; C++)
                for (int H = 0; H < MAX_QUID_TAUNT_HOUSE_NAMES; H++)
                {
                    ref var hv = ref Taunts[C].House[H];
                    hv.Variations = QT_MAX_TAUNT_VARIANTS;
                    for (int V = 0; V < QT_MAX_TAUNT_VARIANTS; V++)
                    {
                        if (string.IsNullOrEmpty(hv.Variant[V].DlgName)) { hv.Variations = V; break; }
                        hv.Variant[V].dlgSound = QuidDialog.Load(this, hv.Variant[V].DlgName);
                    }
                }
        }
    }

    /// <summary>Hand port of hgame.OliverWoodCommentMgr: Oliver's advice during the lesson (spoken by the set speaker).</summary>
    public partial class OliverWoodCommentMgr
    {
        // hgame.OliverWoodCommentMgr.default.Comments (the scaffold keeps no nested arrays): [comment][variant] DlgName.
        static readonly string[][] DefaultComments =
        {
            null,
            new[] { "PC_OWd_QuidIntro_06" },
            new[] { "PC_OWd_QuidIntro_22", "PC_OWd_QuidTut1_28", "PC_OWd_QuidTut1_29", "PC_OWd_QuidTut1_31", "PC_OWd_QuidTut1_32", "PC_OWd_QuidTut1_33" },
            new[] { "PC_OWd_QuidIntro_21", "PC_OWd_QuidIntro_24", "PC_OWd_QuidIntro_25" },
            new[] { "PC_OWd_QuidIntro_13", "PC_OWd_QuidIntro_14" },
            new[] { "PC_OWd_QuidTut1_35" },
            new[] { "PC_OWd_QuidTut1_34" },
            new[] { "PC_OWd_QuidIntro_11", "PC_OWd_QuidIntro_12" },
        };

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var h in AllActors<BroomHarry>()) { harry = h; break; }
            fNextTimeACommentCanBeSaid = 0f;
            fGapTime = FRand() * (fMaxGapTimeBetweenComments - fMinGapTimeBetweenComments) + fMinGapTimeBetweenComments;
            bMute = false;
            fVolume = 0.7f;
            InitCommentArray();
        }

        public virtual void SetSpeaker(HChar NewSpeaker) => Speaker = NewSpeaker;
        public virtual void SetMute(bool bNewMute) => bMute = bNewMute;
        public virtual void SetVolume(float fNewVolume) => fVolume = fNewVolume;

        public virtual float TimeLeftUntilSafeToSayAComment(bool bNoGap = false)
        {
            float fTimeLeft = fNextTimeACommentCanBeSaid - Level.TimeSeconds + fNoGapTimeBetweenComments;
            fTimeLeft += bNoGap ? fNoGapTimeBetweenComments : fGapTime;
            return fTimeLeft;
        }

        public virtual bool CommentHasBeenSaidBefore(WoodComment eComment) => Comments[(int)eComment].bHasBeenSaid;

        /// <summary>hgame.OliverWoodCommentMgr.SayComment: a weighted pick (the Quidditch advice never twice), voiced by the
        /// speaker at radius 8200.</summary>
        public virtual bool SayComment(WoodComment eComment, bool bNoGap = false)
        {
            if (eComment == WoodComment.WC_None || bMute || Speaker == null) return false;
            if (bNoGap) { if (Level.TimeSeconds < fNextTimeACommentCanBeSaid + fNoGapTimeBetweenComments) return false; }
            else if (Level.TimeSeconds < fNextTimeACommentCanBeSaid + fGapTime) return false;
            int c = (int)eComment, iCandidate = 0;
            if (Comments[c].Variant == null) return false;
            float fTotalWeight = 0f;
            var w = new float[Candidates.Length];
            for (int Variant = 0; Variant < Comments[c].Variations; ++Variant)
            {
                float fAge;
                var vi = Comments[c].Variant[Variant];
                if (!vi.bHasBeenSaid) fAge = 300.0f;
                else if (eComment == WoodComment.WC_QuidAdvice) fAge = -1.0f;
                else fAge = QuidDialog.Age(true, vi.fTimeLastSaid, Level.TimeSeconds, fMinTimeBeforeCommentRepeat);
                if (fAge > 0f && iCandidate < Candidates.Length)
                {
                    Candidates[iCandidate].Variant = Variant;
                    Candidates[iCandidate].fWeight = fAge;
                    w[iCandidate] = fAge;
                    fTotalWeight += fAge;
                    ++iCandidate;
                }
            }
            NumCandidates = iCandidate;
            if (NumCandidates <= 0) return false;
            iCandidate = QuidDialog.Pick(this, w, NumCandidates, fTotalWeight);
            int v = Candidates[iCandidate].Variant;
            var dlgSound = Comments[c].Variant[v].dlgSound;
            bool bSaid = false;
            if (!dlgSound.IsNone)
            {
                Speaker.PlaySound(dlgSound, SoundSlot.Talk, fVolume, false, 8200f);
                bSaid = true;
            }
            Comments[c].Variant[v].fTimeLastSaid = Level.TimeSeconds;
            Comments[c].fTimeLastSaid = Level.TimeSeconds;
            Comments[c].Variant[v].bHasBeenSaid = true;
            Comments[c].bHasBeenSaid = true;
            if (!dlgSound.IsNone)
            {
                fNextTimeACommentCanBeSaid = Level.TimeSeconds + GetSoundDuration(dlgSound);
                fGapTime = FRand() * (fMaxGapTimeBetweenComments - fMinGapTimeBetweenComments) + fMinGapTimeBetweenComments;
            }
            return bSaid;
        }

        public virtual void InitCommentArray()
        {
            for (int C = 0; C < MAX_WOOD_COMMENT_NAMES; C++)
            {
                Comments[C].Variant = new CommentInfo[WC_MAX_COMMENT_VARIANTS];
                var names = DefaultComments[C];
                if (names != null) for (int V = 0; V < names.Length; V++) Comments[C].Variant[V].DlgName = names[V];
            }
            Comments[0].Variations = 0;
            for (int C = 1; C < MAX_WOOD_COMMENT_NAMES; C++)
            {
                Comments[C].Variations = WC_MAX_COMMENT_VARIANTS;
                for (int V = 0; V < WC_MAX_COMMENT_VARIANTS; V++)
                {
                    if (string.IsNullOrEmpty(Comments[C].Variant[V].DlgName)) { Comments[C].Variations = V; break; }
                    Comments[C].Variant[V].dlgSound = QuidDialog.Load(this, Comments[C].Variant[V].DlgName);
                }
            }
        }
    }
}
