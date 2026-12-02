using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;
using static HP.Sim.UStr;

namespace HP.Game.HP3.kwGame
{
    /// <summary>
    /// H3.7 T5 (owner feedback FB1119: the spell name is not spoken): hand port of kwGame.KWPawn's own dialogue —
    /// DeliverLocalizedDialog (the pawn plays AllDialog.&lt;DlgID&gt; on itself, Radius 100000, not attenuated; the
    /// duration from ScriptTimes.int; the subtitle on the hero's HUD), DeliverRandomDialog (one random line of a list,
    /// not in a cut scene) and HandleFacialExpression (the leading "[emotion]" stripped).
    /// **Not ported (presentation, labelled):** the FacialAnimManager HandleFacialExpression spawns for an emotion
    /// (a facial animation), ClientMessage, the Log line.
    /// </summary>
    public partial class KWPawn
    {
        public virtual float Global_DeliverLocalizedDialog(string DlgID, bool bPlaySound, float fDisplayDuration, string IntFileName, string ExplicitString,
                                                           bool No3D, float fVolume, bool bNoSubtitle, bool bUseSlotIn, global::HP.Game.HP3.Core.Object.ESoundSlot SlotIn)
        {
            string dlgString;
            bool haveSound = false;
            float sndLen;
            if (fVolume == 0f) fVolume = 1.4f;
            if (string.IsNullOrEmpty(ExplicitString))
            {
                dlgString = XLevel.Localize("all", DlgID, string.IsNullOrEmpty(IntFileName) ? "HPdialog" : IntFileName);
                if (bPlaySound) haveSound = XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + DlgID, out _, out _);
            }
            else dlgString = ExplicitString;
            if (haveSound)
            {
                var slot = bUseSlotIn ? SlotIn : global::HP.Game.HP3.Core.Object.ESoundSlot.SLOT_Talk;
                string tstr = XLevel.Localize("all", DlgID, "scripttimes");
                sndLen = InStr(tstr, "<?") > -1 ? Hp3Game.SoundDuration(XLevel, "AllDialog." + DlgID) : ToFloat(tstr);
                // PlaySound(DialogSound, slot, fVolume, Radius 100000, Attenuate false, No3D): a presentation event.
                PlaySound(new ObjRef("AllDialog." + DlgID), (byte)slot, fVolume, false, 100000f, null, false, No3D);
            }
            else sndLen = Math.Max(Len(dlgString) * 3 / 20, 3f);
            if (fDisplayDuration > 0f) sndLen = fDisplayDuration;
            dlgString = HandleFacialExpression(ref dlgString, (int)sndLen);
            if (!bNoSubtitle)
            {
                var hud = Hp3Game.HudOf(Level.PlayerHeroActor?.Controller as PlayerController);
                hud?.SetSubtitleText(dlgString, sndLen);
            }
            return sndLen;
        }

        public virtual string HandleFacialExpression(ref string dlgString, int sndLen, bool bDONTdoFacialAnim = default)
        {
            if (Left(dlgString, 1) == "[")
            {
                int i = InStr(dlgString, "]");
                if (i != -1)
                {
                    // FacialAnimManager.PlayFacialAnim(Mid(dlgString, 1, i - 1), sndLen + 1, 0.5): not ported (presentation).
                    dlgString = Mid(dlgString, i + 1);
                }
            }
            return dlgString;
        }

        /// <summary>kwGame.KWPawn.IsTired: false.</summary>
        public virtual bool IsTired() => false;

        /// <summary>kwGame.KWPawn.GetIdleAnimName: IdleTiredAnimName when tired, else IdleAnimName (H3.7).</summary>
        public virtual Name GetIdleAnimName() => IsTired() ? IdleTiredAnimName : IdleAnimName;

        /// <summary>kwGame.KWPawn.IsAnIdleAnim: one of IdleAnims (the fidgets), or (not fidgets only) the idle (H3.7).</summary>
        public virtual bool IsAnIdleAnim(Name AnimName, bool bFidgetsOnly = false)
        {
            if (IdleAnims != null) foreach (var n in IdleAnims) if (AnimName == n) return true;
            return !bFidgetsOnly && AnimName == GetIdleAnimName();
        }

        public virtual void DeliverRandomDialog(List<string> StringArray, bool bNoSubtitles = default)
        {
            var hc = Hp3Game.GetHeroController(XLevel);
            if ((hc != null && hc.bInCutScene()) || (Controller != null && Controller.IsA("KWCutController"))) return;
            if (StringArray != null && StringArray.Count > 0)
                DeliverLocalizedDialog(StringArray[Rand(StringArray.Count)], true, 0f, null, null, false, 0f, bNoSubtitles, true,
                                       global::HP.Game.HP3.Core.Object.ESoundSlot.SLOT_Interact);
        }
    }
}
