using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.baseDialog (work/hp1/src/HPBase/baseDialog.uc): dialog line lookup (text + voice) and
    /// delivery (voice on Harry, subtitle through his HUD). Content comes from <see cref="Hp1Content.DialogOf"/>.
    /// </summary>
    public partial class baseDialog
    {
        /// <summary>HPBase.baseDialog.Spawned: remember the first baseHarry.</summary>
        public override void Global_Spawned()
        {
            if (PlayerHarry == null)
                foreach (var h in AllActors<baseHarry>()) { PlayerHarry = h; break; }
        }

        /// <summary>
        /// HPBase.baseDialog.FindDialog: text = Localize("all", ID, "HPdialog"), sound = DynamicLoadObject("AllDialog."$ID);
        /// a missing sound prefixes the text with '*'. Always returns true.
        /// </summary>
        public virtual bool FindDialog(string dialogID, ref ObjRef dlgSound, ref string dlgText)
        {
            var src = Hp1Content.DialogOf(XLevel);
            dlgText = src != null ? src.LocalizeDialog(dialogID) : "";
            dlgSound = ObjRef.None;
            if (src != null && src.TryGetDialogSound(dialogID, out var snd, out _)) dlgSound = snd;
            if (dlgSound.IsNone) dlgText = "*" + dlgText;
            return true;
        }

        /// <summary>HPBase.baseDialog.TranslateString: identity.</summary>
        public virtual string TranslateString(string S) => S;

        /// <summary>
        /// HPBase.baseDialog.DeliverDialog: duration 3.0, or GetSoundDuration + 0.5 when the line has a voice (played on
        /// Harry, SLOT_Interact, volume 3.2, radius 20000); the subtitle goes to Harry's HUD unless the ID is an
        /// "EMOTIV" line. Returns the duration (the cut-scene waits that long).
        /// </summary>
        public virtual float DeliverDialog(string dialogID)
        {
            ObjRef dlgSound = ObjRef.None;
            string dlgText = "";
            float duration = 3.0f;
            if (PlayerHarry.theNarrator.FindDialog(dialogID, ref dlgSound, ref dlgText))
            {
                if (!dlgSound.IsNone)
                {
                    duration = GetSoundDuration(dlgSound);
                    duration += 0.5f;
                    PlayerHarry.PlaySound(dlgSound, Hp1Slot.Interact, 3.2f, false, 20000f, 1.0f);
                }
                if (UStr.InStr(UStr.Caps(dialogID), "EMOTIV") == -1)
                    PlayerHarry.ReceiveIconMessage(ObjRef.None, dlgText, duration);
            }
            else PlayerHarry.ReceiveIconMessage(ObjRef.None, dlgText, duration);
            return duration;
        }

        /// <summary>HPBase.baseDialog.DeliverEmote: like DeliverDialog without text; 1.0 s when there is no voice.</summary>
        public virtual float DeliverEmote(string dialogID)
        {
            ObjRef dlgSound = ObjRef.None;
            string dlgText = "";
            float duration = 1.0f;
            if (FindDialog(dialogID, ref dlgSound, ref dlgText))
            {
                if (!dlgSound.IsNone)
                {
                    duration = GetSoundDuration(dlgSound);
                    duration += 0.5f;
                    PlayerHarry.PlaySound(dlgSound, Hp1Slot.Interact, 3.2f, false, 20000f, 1.0f);
                }
            }
            else PlayerHarry.ClientMessage("*****DeliverEmote cant find emote:" + dialogID);
            return duration;
        }
    }

    /// <summary>
    /// Hand port of HPBase.baseNarrator (work/hp1/src/HPBase/baseNarrator.uc): owns the language's dialog object.
    /// </summary>
    public partial class baseNarrator
    {
        /// <summary>
        /// HPBase.baseNarrator.Spawned: SetLanguage(CurLanguageName, default "ENGLISH").
        /// Not the original: the globalconfig CurLanguageName (User.ini) is not read; the simulation always uses the
        /// English dialog object (voice durations drive cut-scene timing and must not depend on the player's language;
        /// subtitles of other languages are a presentation overlay) (owner's call pending; handover §4.4).
        /// </summary>
        public override void Global_Spawned()
        {
            if (string.IsNullOrEmpty(CurLanguageName)) SetLanguage("ENGLISH");
            else SetLanguage(CurLanguageName);
        }

        /// <summary>HPBase.baseNarrator.LoadDialogObject: defined in the subclass (log only here).</summary>
        public virtual void LoadDialogObject() { }

        /// <summary>HPBase.baseNarrator.SetLanguage (exec): caps, SaveConfig (not modelled: no config in the sim), load.</summary>
        public virtual void SetLanguage(string Name)
        {
            CurLanguageName = UStr.Caps(Name);
            LoadDialogObject();
        }

        /// <summary>HPBase.baseNarrator.FindDialog: CurDialog.FindDialog.</summary>
        public virtual bool FindDialog(string dialogID, ref ObjRef dlgSound, ref string dlgText) =>
            CurDialog.FindDialog(dialogID, ref dlgSound, ref dlgText);

        /// <summary>HPBase.baseNarrator.DeliverDialog: CurDialog.DeliverDialog.</summary>
        public virtual float DeliverDialog(string dialogName)
        {
            NoteDelivered(dialogName);
            return CurDialog.DeliverDialog(dialogName);
        }

        // Not the original (presentation only; modern option "Speaker names", owner feedback 2026-11-14, genfix).
        // HP1 plays every line on Harry and stores no speaker; the IDs of the Weasley twins' lines name both
        // (FRED_GEORGE_*, fred_george_new_*), while the scene that says them knows which twin talks (CutScene TALK<n>:
        // cast member n; a bump/emote line: the bumped baseChar). The callers name that actor just before delivering;
        // the presentation reads it (HPSimulation.ReadTalker). Not part of snapshots; changes nothing in the simulation.
        [NonSnapshot] Actor _nextTalker;
        [NonSnapshot] string _nextTalkerLine;
        /// <summary>The actor that says the last delivered line (null: not known, e.g. CutScene SAY), presentation only.</summary>
        [NonSnapshot] public Actor PresentationTalker;
        /// <summary>The dialogue ID of the last delivered line.</summary>
        [NonSnapshot] public string PresentationTalkerLine;
        /// <summary>Delivery order over all narrators (the latest record wins).</summary>
        [NonSnapshot] public long PresentationTalkerSerial;
        static long _talkerSerial;

        /// <summary>The next delivery of <paramref name="dialogID"/> is said by <paramref name="talker"/> (presentation only).</summary>
        public void NoteTalker(Actor talker, string dialogID)
        {
            _nextTalker = talker;
            _nextTalkerLine = dialogID;
        }

        void NoteDelivered(string dialogName)
        {
            PresentationTalker = _nextTalker != null && string.Equals(_nextTalkerLine, dialogName, System.StringComparison.OrdinalIgnoreCase) ? _nextTalker : null;
            PresentationTalkerLine = dialogName;
            PresentationTalkerSerial = System.Threading.Interlocked.Increment(ref _talkerSerial);
            _nextTalker = null;
            _nextTalkerLine = null;
        }

        /// <summary>HPBase.baseNarrator.FindEmote: FindDialog, text discarded.</summary>
        public virtual bool FindEmote(string dialogID, ref ObjRef dlgSound)
        {
            string dlgText = "";
            return FindDialog(dialogID, ref dlgSound, ref dlgText);
        }

        /// <summary>HPBase.baseNarrator.DeliverEmote: the voice from the narrator itself; 0 when there is none.</summary>
        public virtual float DeliverEmote(string dialogName)
        {
            float duration = 0f;
            ObjRef dlgSound = ObjRef.None;
            string dlgText = "";
            FindDialog(dialogName, ref dlgSound, ref dlgText);
            if (!dlgSound.IsNone)
            {
                duration = GetSoundDuration(dlgSound);
                duration += 0.5f;
                PlaySound(dlgSound, Hp1Slot.Interact, 3.2f, false, 20000f, 1.0f);
            }
            return duration;
        }
    }
}

namespace HP.Game.HP1.HPDialog
{
    using HP.Game.HP1.HPBase;

    /// <summary>Hand port of HPDialog.Narrator (work/hp1/src/HPDialog/Narrator.uc).</summary>
    public partial class Narrator
    {
        /// <summary>HPDialog.Narrator.LoadDialogObject: destroy the old dialog object, spawn the language's one.</summary>
        public override void LoadDialogObject()
        {
            if (CurDialog != null) CurDialog.Destroy();
            switch (CurLanguageName)
            {
                case "SPANISH": CurDialog = Spawn<SpaDialog>(); CurLanguageName = "SPANISH"; break;
                case "GERMAN": CurDialog = Spawn<GerDialog>(); CurLanguageName = "GERMAN"; break;
                case "PORTUGUESE": CurDialog = Spawn<PorDialog>(); CurLanguageName = "PORTUGUESE"; break;
                case "FRENCH": CurDialog = Spawn<FreDialog>(); CurLanguageName = "FRENCH"; break;
                case "ITALIAN": CurDialog = Spawn<ItaDialog>(); CurLanguageName = "ITALIAN"; break;
                default:
                    CurDialog = Spawn<EngDialog>();
                    CurEmotes = Spawn<EngEmote>();
                    CurLanguageName = "ENGLISH";
                    break;
            }
        }
    }

    /// <summary>Hand port of HPDialog.Tut1Dialog (work/hp1/src/HPDialog/Tut1Dialog.uc): a table of its own lines.</summary>
    public partial class Tut1Dialog
    {
        /// <summary>HPDialog.Tut1Dialog.FindDialog: exact (caps) match in Tut1DlgLineNames; else text ":" + ID, false.</summary>
        public override bool FindDialog(string dialogID, ref ObjRef dlgSound, ref string dlgText)
        {
            string tstr = UStr.Caps(dialogID);
            for (int i = 0; i < MAX_LINES; i++)
            {
                if ((Tut1DlgLineNames[i] ?? "") == tstr)
                {
                    dlgSound = Tut1DlgLineSounds[i];
                    dlgText = Tut1DlgLineText[i];
                    return true;
                }
            }
            dlgSound = ObjRef.None;
            dlgText = ":" + dialogID;
            return false;
        }
    }
}
