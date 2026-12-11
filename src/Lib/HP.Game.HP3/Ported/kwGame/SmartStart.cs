using System;
using HP.Sim;
using HP.Sim.Engine;

// hp3content18 (H3.26): the hero's arrival point after a level change — kwGame.KWHeroController.PreClientTravel /
// TravelPostAccept and kwGame.SmartStart (work/hp3/src/kwGame/KWHeroController.uc). Before travelling, the hero pawn's
// travel field PreviousLevelName takes the level's name; after the next level accepted the traveller, the first SmartStart
// whose PreviousLevelName matches moves the hero there (RelocatePawn: the trailing companions behind it), adds its
// TagOfCharToFollowMainPlayer companions and retargets the camera. Without this every hub entered by a door started at its
// game state's PlayerStart — HP3_GroundsHub's PlayerStarts stand in a closed holding box under the castle (the level-start
// scenes of GState040/100 teleport the hero out; GState060/070/090 do not), so the grounds were unreachable after 040.
// **Not the original (labelled):**
// * Level.LevelEnterText (the URL the level was loaded by, cut at the first '.') is the world's level id (as HP2's
//   harry.PreClientTravel port).
// * The UE2 travel of the pawn's `travel` fields is the session's TravelData ("prev", Hp3Simulation.CaptureTravel /
//   ApplyTravel), which calls TravelPostAccept on the new level's hero controller before its first tick.
// * CutFactory.OnTravelPostAccept (ConsoleCommand "DisableSound" until the factory has made its scenes) and
//   Super.TravelPostAccept (PlayerController: nothing the simulation models) are not called.
namespace HP.Game.HP3.kwGame
{
    public partial class KWHeroController
    {
        /// <summary>KWHeroController.PreClientTravel: the pawn's PreviousLevelName = the level's name (the original skips it
        /// while a save is queued — PlayerController.bQueuedToSaveGame, not modelled on the UE2 controller: a save is written
        /// at once by the session).</summary>
        public virtual void PreClientTravel()
        {
            string TS = XLevel?.LevelId ?? "";
            int i;
            while ((i = TS.IndexOfAny(new[] { '\\', '/' })) >= 0) TS = TS.Substring(i + 1);
            int TI = TS.IndexOf('.');
            if (TI >= 0) TS = TS.Substring(0, TI);
            if (Pawn is KWPawn kp) kp.PreviousLevelName = TS;
        }

        /// <summary>KWHeroController.TravelPostAccept (the SmartStart part, see the file note): the SmartStart for the
        /// level the hero came from — its companions follow, the hero is moved there and the camera retargeted; the
        /// camera takes the pawn's rotation.</summary>
        public virtual void TravelPostAccept()
        {
            bool bFoundSmartStart = false;
            var kp = Pawn as KWPawn;
            if (kp != null && !string.IsNullOrEmpty(kp.PreviousLevelName))
                foreach (var startPoint in AllActors<SmartStart>())
                {
                    if (string.IsNullOrEmpty(startPoint.PreviousLevelName) || !string.Equals(startPoint.PreviousLevelName, kp.PreviousLevelName, StringComparison.OrdinalIgnoreCase)) continue;
                    for (int i = 0; i < 2; i++)
                        if (!startPoint.TagOfCharToFollowMainPlayer[i].IsNone) (KWPawn ?? kp).AddTrailingCharBasedOnTag(startPoint.TagOfCharToFollowMainPlayer[i]);
                    Pawn.SetRotation(startPoint.Rotation);
                    kp.RelocatePawn(startPoint.Location);
                    (KWPawn ?? kp).GetBaseCam()?.InitTarget(KWPawn ?? kp);
                    CutLog.Add(XLevel, "***Found SmartStart from:" + kp.PreviousLevelName);
                    bFoundSmartStart = true;
                    break;
                }
            if (Pawn != null) Camera?.SetRotation(Pawn.Rotation);
            if (!bFoundSmartStart) CutLog.Add(XLevel, "***Failed to find SmartStart from:" + kp?.PreviousLevelName);
        }
    }

    public partial class KWPawn
    {
        /// <summary>KWPawn.AddTrailingCharBasedOnTag: the first KW pawn with the tag (not this one) trails this one.</summary>
        public virtual void AddTrailingCharBasedOnTag(Name inTag)
        {
            if (inTag.IsNone) return;
            foreach (var TC in AllActors<KWPawn>(inTag))
            {
                if (TC == this) return;
                AddTrailingChar(TC);
                return;
            }
        }
    }
}
