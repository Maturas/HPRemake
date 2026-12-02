using System.Collections.Generic;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Optional, read-only views of simulation state that presentation needs beyond actor poses (M3: audio, music,
    /// HUD/save metadata, level flow). Implemented by the real simulation (HPSimulation); the stub and the network
    /// client do not provide it. Presentation reads these every frame instead of keeping its own copy, so a load or
    /// rewind leaves sound/music right (handover §4.3).
    /// </summary>
    public interface IPresentationSource
    {
        /// <summary>Every live actor with an AmbientSound (Engine.Actor.AmbientSound/SoundRadius/SoundVolume/SoundPitch).</summary>
        void ReadAmbientSounds(List<AmbientSoundState> into);

        /// <summary>The music state of a player's pawn (Engine.PlayerPawn.Song/SongSection/Transition/PercentMusicVolume/bDontLoopSong).</summary>
        bool TryReadMusic(int slot, out MusicState music);

        /// <summary>Progress counters shown in the save slot list (Engine.GameSaveInfo equivalent).</summary>
        SaveInfo ReadSaveInfo();

        /// <summary>
        /// The screen flash/fade of a player's view: KnowWonder's PlayerPawn.FlashFog plane (X/Y/Z = colour added, W = scene
        /// brightness: 1 normal, 0 black), driven by PlayerPawn.ViewFlash from ClientFadeIn/ClientFadeOut (cut-scene
        /// FADEIN/FADEOUT). False when the pawn has no such field.
        /// </summary>
        bool TryReadViewFlash(int slot, out float r, out float g, out float b, out float w);

        /// <summary>A cut scene has a player's HUD in cut-scene mode (HPBase.baseHud.bCutSceneMode, set by CutScene CAPTURE).</summary>
        bool InCutScene(int slot);

        /// <summary>
        /// A player-1-only section is running (M4 AD1: spell lessons now; broom levels, Quidditch and puzzles later):
        /// players 2/3 are frozen by the simulation and their views spectate player 1 (GameSession.FollowSlotFor).
        /// </summary>
        bool InPlayer1OnlySection();
    }

    /// <summary>One AmbientSound source (UE1 ambient sound of any actor, played by the audio subsystem's Update).</summary>
    public struct AmbientSoundState
    {
        public int ActorId;
        public string Sound;
        public float X, Y, Z;
        /// <summary>Raw Actor bytes: SoundRadius, SoundVolume, SoundPitch (radius (r+1)·25 UU, pitch p/64).</summary>
        public byte SoundRadius, SoundVolume, SoundPitch;
        /// <summary>H3.8, HP3 (UE2): the float SoundRadius, bFullVolume, SoundOcclusion, and LightBrightness/255 when the
        /// actor has a LightType (1 otherwise) — UALAudioSubsystem's ambient rules (HP.Sim.Ue2AudioDevice).</summary>
        public float RadiusUe2, LightScale;
        public bool FullVolume;
        public byte Occlusion;
    }

    /// <summary>EMusicTransition (Engine.Object): MTRAN_None, Instant, Segue, Fade, FastFade, SlowFade.</summary>
    public enum MusicTransition : byte { None, Instant, Segue, Fade, FastFade, SlowFade }

    public struct MusicState
    {
        /// <summary>Music object path ("happy_hogwarts_mxlp1.happy_hogwarts_mxlp1"), null = silence.</summary>
        public string Song;
        /// <summary>255 = silence (MusicEvent.bSilence).</summary>
        public byte SongSection;
        public MusicTransition Transition;
        /// <summary>KnowWonder music boost (MusicEvent.PercentMusicVolume, 0..255).</summary>
        public byte PercentMusicVolume;
        public bool DontLoop;
    }

    /// <summary>
    /// Slot metadata the original kept in Engine.GameSaveInfo (numBeans, numStars, numPoints, savePointID,
    /// currentLevelString; written by HPConsole.SaveSelectedSlot through native SaveGameSaveInfo, Engine.dll!0x1139f0).
    /// </summary>
    [System.Serializable]
    public struct SaveInfo
    {
        public int NumBeans, NumStars, NumPoints, SavePointId;
        public string CurrentLevel;
    }

    /// <summary>
    /// Level flow (M3 §2.9): the simulation asks to change level (Level.ServerTravel / CutScene CHANGELEVEL / HPConsole
    /// ChangeLevel) and carries the players' `travel` properties into the next level. Implemented by HPSimulation.
    /// </summary>
    public interface ILevelFlow
    {
        /// <summary>URL of a requested level change ("Lev_Tut1b", "Lev_tut1b.unr?…"), null when none is pending.</summary>
        string PendingTravel { get; }
        /// <summary>A save request raised by the game (savepoint book, auto-save on the first tick of a level), null if none.</summary>
        string PendingSave { get; }
        /// <summary>Clears <see cref="PendingTravel"/> / <see cref="PendingSave"/> after the session handled them.</summary>
        void AcknowledgeTravel();
        void AcknowledgeSave();
        /// <summary>The game asked to load the selected save slot (HPBase.baseConsole.LoadSelectedSlot: Harry died).</summary>
        bool PendingLoad { get; }
        void AcknowledgeLoad();
        /// <summary>The `travel` properties (CPF_Travel) of a player's pawn, by property name.</summary>
        TravelData CaptureTravel(int slot);
        /// <summary>Applies captured travel properties to a player's pawn in this (new) level.</summary>
        void ApplyTravel(int slot, TravelData data);
    }

    /// <summary>Travel properties of one pawn (UE1 sends them as text: GameInfo travel strings; here: typed values by name).</summary>
    public sealed class TravelData
    {
        public string FromClass;
        public readonly Dictionary<string, object> Values = new Dictionary<string, object>();
    }
}
