using System;

// H2.1: the KnowWonder v79 (HP2) additions to the ported Engine classes (docs/specs/hp2-engine-diff.md §1). Every member
// here is [KwV79]: HP1's scaffold does not see it, HP1 maps never set it. Fields keep their script names (the level
// loader applies map/default properties by name). Defaults are the HP2 class defaults (Engine.<Class>.default.<Prop>,
// work\hp2\defaults); placed actors get the original values from the packages anyway.
namespace HP.Sim.Engine
{
    /// <summary>Engine.Actor.ESoundOcclusion (v79).</summary>
    [KwV79] public enum ESoundOcclusion : byte { OCCLUSION_Default, OCCLUSION_None, OCCLUSION_BSP, OCCLUSION_StaticMeshes }

    /// <summary>Engine.Pawn.enumMoveType (v79, spline following).</summary>
    [KwV79] public enum enumMoveType : byte { MOVE_TYPE_LINEAR, MOVE_SNAP, MOVE_TYPE_EASE_FROM, MOVE_TYPE_EASE_TO, MOVE_TYPE_EASE_FROM_AND_TO }

    /// <summary>Engine.Trigger.ETellOtherTrigger (v79).</summary>
    [KwV79] public enum ETellOtherTrigger : byte { TOT_TurnOn, TOT_TurnOff }

    public partial class Actor
    {
        // ---- Engine.Actor variables new in v79 ----
        [KwV79] public string CutErrorString = "";
        [KwV79] public string CutName = "";
        [KwV79] public Actor CutNotifyActor;
        /// <summary>GState names (comma list) in which this actor is screened out (ULevel::ScreenActorsByGameState).</summary>
        [KwV79] public string ExcludeGameStates = "";
        [KwV79] public float GestureDistance;
        [KwV79] public float SavedPrePivotZ;
        [KwV79] public ESoundOcclusion SoundOcclusion;
        [KwV79] public Actor TickParent;
        [KwV79] public Actor TickParent2;
        [KwV79] public bool bAlignBottomAlways;
        [KwV79] public bool bAnimNotReplaceable;
        [KwV79] public bool bBlockCamera;
        [KwV79] public bool bDoNotBlockProjectiles;
        [KwV79] public bool bGestureFaceHorizOnly = true;      // Engine.Actor.default.bGestureFaceHorizOnly
        /// <summary>Set natively at map load by <see cref="World.ScreenActorsByGameState"/> (default true).</summary>
        [KwV79] public bool bInCurrentGameState = true;        // Engine.Actor.default.bInCurrentGameState
        [KwV79] public bool bInterpolating_IgnoreRot;
        [KwV79] public bool bLabel;
        [KwV79] public bool bPersistent;
        [KwV79] public bool bRelevantInSoftwareRenderer = true; // Engine.Actor.default.bRelevantInSoftwareRenderer
        /// <summary>Engine.Actor.playerHarryHud (var HUD; HUD is not ported in HP.Sim, so typed Actor).</summary>
        [KwV79] public Actor playerHarryHud;
        [KwV79] public string sCutNotifyCue = "";

        // ---- new natives ----

        /// <summary>Engine.Actor.IsOSVer2kOrXP, native 327 (Engine.dll!0x122a00 → IsOSVer2kOrXP()): true on NT 5+;
        /// every system the remake runs on qualifies.</summary>
        [KwV79] public bool IsOSVer2kOrXP() => true;

        /// <summary>Engine.Actor.IsSoftwareRendering, native 329 (Engine.dll!0x122a50): Engine.Engine GameRenderDevice
        /// equals SoftDrv.SoftwareRenderDevice. The remake has no software renderer → false.</summary>
        [KwV79] public bool IsSoftwareRendering() => false;

        /// <summary>
        /// Engine.Actor.GetCurrentKeyState, native 330 (Engine.dll!0x122c60): the first viewport's input key-down table
        /// (Key clamped to 0..254), false without a viewport. The simulation's input is device-normalised
        /// (<see cref="InputFrame"/>), so raw key state comes from <see cref="World.KeyStateOf"/> (player 1's frame);
        /// none is provided yet → false. **Open (H2.2)**: hgame.harry reads it for the spell-cast keys.
        /// </summary>
        [KwV79] public bool GetCurrentKeyState(byte Key)
        {
            int k = Key < 0 ? 0 : (Key > 0xfe ? 0xfe : Key);
            return XLevel?.KeyStateOf != null && XLevel.KeyStateOf(k);
        }

        /// <summary>
        /// Engine.Actor.BoneRot, native 328 (Engine.dll!0x118350): a skeletal mesh's bone coords' OrthoRotation, else the
        /// actor's Rotation. Bone poses are presentation-side here (no skeletal evaluation in the simulation) → the
        /// actor's Rotation. **uncertain** for skeletal meshes (no HP2 script reads it in gameplay-relevant code yet).
        /// </summary>
        [KwV79] public Rotator BoneRot(Name Bone) => Rotation;

        /// <summary>
        /// Engine.Actor.PlayMusic (native, Engine.dll!0x118ee0 → UALAudioSubsystem::PlayMusic): streams an Ogg song by
        /// file name with a fade-in; returns the device's source index + 1 (0 without audio). Emits
        /// <see cref="SimEventKind.StreamMusic"/> (Asset = song, A = FadeInTime, Id = handle).
        /// Not the original: the handle is a deterministic per-level counter (the device's voice index is not
        /// simulation state); 0 when the world has no sound device, as the original.
        /// </summary>
        [KwV79] public int PlayMusic(string Song, float FadeInTime)
        {
            if (XLevel == null || XLevel.bNoSoundDevice || Level == null) return 0;
            int h = ++Level.KwMusicHandles;
            XLevel.Emit(new SimEvent(SimEventKind.StreamMusic, this, Song, FadeInTime, 0f, 0f, 0, h, 0f, false));
            return h;
        }

        /// <summary>Engine.Actor.StopMusic (native, !0x119140 → UALAudioSubsystem::StopMusic): fade out (time &gt; 0) or
        /// stop the song with this handle. Emits <see cref="SimEventKind.StopStreamMusic"/> (Id = handle, A = fade).</summary>
        [KwV79] public void StopMusic(int SongHandle, float FadeOutTime)
        {
            if (XLevel == null || XLevel.bNoSoundDevice) return;
            XLevel.Emit(new SimEvent(SimEventKind.StopStreamMusic, this, null, FadeOutTime, 0f, 0f, 0, SongHandle, 0f, false));
        }

        /// <summary>Engine.Actor.StopAllMusic (native, !0x119210): every streamed song (StopStreamMusic with Id 0).</summary>
        [KwV79] public void StopAllMusic(float FadeOutTime)
        {
            if (XLevel == null || XLevel.bNoSoundDevice) return;
            XLevel.Emit(new SimEvent(SimEventKind.StopStreamMusic, this, null, FadeOutTime, 0f, 0f, 0, 0, 0f, false));
        }

        // ---- new script functions (plain) ----

        /// <summary>Engine.Actor.StringToAnimName: the name if this actor's mesh has that sequence, else None.</summary>
        [KwV79] public virtual Name StringToAnimName(string AnimName) => HasAnim(new Name(AnimName)) ? new Name(AnimName) : Name.None;

        /// <summary>Engine.Actor.SetLocation2: SetLocation at the point, then raised in steps up to 50 uu (the loop
        /// counter is an int stepped by 2.5 → +2 each time: 0, 2, 4 … 50) until one fits.</summary>
        [KwV79] public virtual bool SetLocation2(Vector V)
        {
            for (int i = 0; i <= 50; i = UMath.Ftol(i + 2.5f))
                if (SetLocation(V + new Vector(0f, 0f, i))) return true;
            return false;
        }

        /// <summary>Engine.Actor.ParseDelimitedString: the Count-th (1-based) field of Text split at any character of
        /// Delimiter (or from it to the end with bToEndOfLine); "" when there are fewer fields.</summary>
        [KwV79] public virtual string ParseDelimitedString(string Text, string Delimiter, int Count, bool bToEndOfLine = false)
        {
            Text ??= ""; Delimiter ??= "";
            var result = new System.Text.StringBuilder();
            int found = 1;
            for (int i = 0; i < Text.Length; i++)
            {
                char c = Text[i];
                if (Delimiter.IndexOf(c) != -1)
                {
                    if (found == Count) return bToEndOfLine ? result + Text.Substring(i) : result.ToString();
                    found++;
                }
                else if (found >= Count) result.Append(c);
            }
            return result.ToString();
        }

        /// <summary>Engine.Actor.ComputeTrajectoryByTime: the launch velocity reaching vPosEnd after fTimeEnd under the
        /// zone gravity (or AlternateZAccel when non-zero).</summary>
        [KwV79] public virtual Vector ComputeTrajectoryByTime(Vector vPosStart, Vector vPosEnd, float fTimeEnd, float AlternateZAccel = 0f)
        {
            float zAccel = AlternateZAccel != 0f ? AlternateZAccel : (Region.Zone != null ? Region.Zone.ZoneGravity.Z : 0f);
            fTimeEnd = Math.Max(0.0001f, fTimeEnd);
            var d = vPosEnd - vPosStart;
            var v = new Vector(d.X / fTimeEnd, d.Y / fTimeEnd, d.Z / fTimeEnd);
            v.Z = (vPosEnd.Z - vPosStart.Z - 0.5f * zAccel * (fTimeEnd * fTimeEnd)) / fTimeEnd;
            return v;
        }

        // ---- new events (state-dispatched, sim-core §4) ----

        public partial class ActorState
        {
            [KwV79] public virtual void OnResolveGameState(Actor self) { if (Super is ActorState s) s.OnResolveGameState(self); else self.Global_OnResolveGameState(); }
            [KwV79] public virtual void OnLumosOn(Actor self) { if (Super is ActorState s) s.OnLumosOn(self); else self.Global_OnLumosOn(); }
            [KwV79] public virtual void OnLumosOff(Actor self) { if (Super is ActorState s) s.OnLumosOff(self); else self.Global_OnLumosOff(); }
            [KwV79] public virtual void PreSaveGame(Actor self) { if (Super is ActorState s) s.PreSaveGame(self); else self.Global_PreSaveGame(); }
            [KwV79] public virtual void PostSaveGame(Actor self) { if (Super is ActorState s) s.PostSaveGame(self); else self.Global_PostSaveGame(); }
            [KwV79] public virtual void TriggerDisable(Actor self) { if (Super is ActorState s) s.TriggerDisable(self); else self.Global_TriggerDisable(); }
        }

        /// <summary>Engine.Actor.OnResolveGameState (event; sent to every actor by ULevel::ScreenActorsByGameState).</summary>
        [KwV79] public void OnResolveGameState() => AS.OnResolveGameState(this);
        [KwV79] public virtual void Global_OnResolveGameState() { }
        /// <summary>Engine.Actor.OnLumosOn (empty in Actor).</summary>
        [KwV79] public void OnLumosOn() => AS.OnLumosOn(this);
        [KwV79] public virtual void Global_OnLumosOn() { }
        /// <summary>Engine.Actor.OnLumosOff (empty in Actor).</summary>
        [KwV79] public void OnLumosOff() => AS.OnLumosOff(this);
        [KwV79] public virtual void Global_OnLumosOff() { }
        /// <summary>Engine.Actor.PreSaveGame (event, empty).</summary>
        [KwV79] public void PreSaveGame() => AS.PreSaveGame(this);
        [KwV79] public virtual void Global_PreSaveGame() { }
        /// <summary>Engine.Actor.PostSaveGame (event, empty).</summary>
        [KwV79] public void PostSaveGame() => AS.PostSaveGame(this);
        [KwV79] public virtual void Global_PostSaveGame() { }
        /// <summary>Engine.Actor.TriggerDisable (empty in Actor).</summary>
        [KwV79] public void TriggerDisable() => AS.TriggerDisable(this);
        [KwV79] public virtual void Global_TriggerDisable() { }
    }

    public partial class Triggers
    {
        /// <summary>Engine.Triggers.OnResolveGameState: a trigger screened out of the current GState hides, stops
        /// colliding and ignores Trigger.</summary>
        public override void Global_OnResolveGameState()
        {
            if (!bInCurrentGameState)
            {
                bHidden = true;
                SetCollision(false, false, false);
                Disable("Trigger");
            }
        }
    }

    public partial class Trigger
    {
        [KwV79] public ETellOtherTrigger TellOtherTrigger;
        [KwV79] public bool bDoActionWhenTriggered;
        [KwV79] public bool bSendEventOnEvent;
    }

    public partial class SpecialEvent
    {
        [KwV79] public new byte SoundPitch = 64;              // Engine.SpecialEvent.default.SoundPitch
        [KwV79] public new byte SoundRadius = 32;             // Engine.SpecialEvent.default.SoundRadius
        [KwV79] public float SoundRadiusMultiplier = 32f; // Engine.SpecialEvent.default.SoundRadiusMultiplier
        [KwV79] public new byte SoundVolume = 128;            // Engine.SpecialEvent.default.SoundVolume
        [KwV79] public bool UseSoundParameters = true;    // Engine.SpecialEvent.default.UseSoundParameters
    }

    public partial class Counter
    {
        [KwV79] public bool bResetWhenDone;
    }

    public partial class LevelInfo
    {
        /// <summary>Engine.LevelInfo.PlayerHarryActor (set by hgame.harry).</summary>
        [KwV79] public PlayerPawn PlayerHarryActor;
        /// <summary>Not the original: the deterministic music handle counter of <see cref="Actor.PlayMusic"/>.</summary>
        [KwV79] public int KwMusicHandles;
    }

    public partial class ZoneInfo
    {
        /// <summary>Engine.ZoneInfo.ZoneEffect (var I3DL2Listener: an EAX reverb preset object, presentation only).</summary>
        [KwV79] public ObjRef ZoneEffect;
    }

    public partial class Mover
    {
        [KwV79] public Vector HitNormal;
        [KwV79] public Vector HitPosition;
        // Also serialized by UE2, whose movers have 24 entries.
        public float[] MoveTimes = new float[24];
        [KwV79] public byte MoverFluctuations = 1;      // Engine.Mover.default.MoverFluctuations
        [KwV79] public float MoverMaxAmplitude = 0.1f;  // Engine.Mover.default.MoverMaxAmplitude
        [KwV79] public byte MoverPitch = 64;            // Engine.Mover.default.MoverPitch
        [KwV79] public float MoverRadius = 1024f;       // Engine.Mover.default.MoverRadius
        [KwV79] public float MoverSpringTime = 1f;      // Engine.Mover.default.MoverSpringTime
        [KwV79] public byte MoverVolume = 192;          // Engine.Mover.default.MoverVolume
        [KwV79] public bool bCorralMover;
        [KwV79] public bool bCorraledFlag;
        [KwV79] public bool bKeepRotationDirection;
    }

    public partial class Pawn
    {
        // ---- Engine.Pawn variables new in v79 (cutscene animation, spline following, move-to, anim channels) ----
        [KwV79] public Name CutAnimName;
        [KwV79] public Name DestSplinePoint;
        /// <summary>var cEyeBlinkAnimChannel (an HP2 Engine actor class not ported in HP.Sim → Actor).</summary>
        [KwV79] public Actor EyeBlinkAnimChannel;
        [KwV79] public Actor FacialAnimChannel;
        [KwV79] public Name FirstSplinePoint;
        [KwV79] public float GroundRunSpeed = 210f;     // Engine.Pawn.default.GroundRunSpeed
        [KwV79] public float GroundWalkSpeed = 80f;     // Engine.Pawn.default.GroundWalkSpeed
        [KwV79] public Actor HeadLookAnimChannel;
        [KwV79] public Name IdleAnimName = "Idle";      // Engine.Pawn.default.IdleAnimName
        /// <summary>var InterpolationPoint (not ported in HP.Sim → Actor).</summary>
        [KwV79] public Actor LastIPoint;
        [KwV79] public int MoveToLocIdx;
        [KwV79] public Name RotateLeftAnimName = "Idle";  // Engine.Pawn.default.RotateLeftAnimName
        [KwV79] public Name RotateRightAnimName = "Idle"; // Engine.Pawn.default.RotateRightAnimName
        [KwV79] public Name RunAnimName = "run";        // Engine.Pawn.default.RunAnimName
        [KwV79] public float SplineAccel;
        /// <summary>var SplineManager (not ported in HP.Sim → Actor).</summary>
        [KwV79] public Actor SplineManager;
        [KwV79] public Name SplinePathName;
        [KwV79] public Rotator SplineRotSave;
        [KwV79] public float SplineSpeed;
        /// <summary>Engine.Pawn.StepHeight (16). **uncertain** whether APawn::stepUp (HP2 Engine.dll!0xf94d0, step height
        /// read at Pawn+0x320) uses it or MaxStepHeight — the walking diff is H2.2's (Harry movement goldens).</summary>
        [KwV79] public float StepHeight = 16f;          // Engine.Pawn.default.StepHeight
        [KwV79] public float StepWidth = 32f;           // Engine.Pawn.default.StepWidth
        [KwV79] public Name TalkAnimName = "Talk";      // Engine.Pawn.default.TalkAnimName
        [KwV79] public Name TalkEndAnimName;
        [KwV79] public Name TalkLoopAnimName;
        [KwV79] public Name TalkStartAnimName;
        [KwV79] public Actor TurnTo_TargetActor;
        [KwV79] public Name WalkAnimName = "Walk";      // Engine.Pawn.default.WalkAnimName
        [KwV79] public bool bCutAnimLoop;
        [KwV79] public bool bDoEyeBlinks;
        [KwV79] public bool bDoingWalk;
        [KwV79] public bool bNoZoneFriction;
        [KwV79] public bool bSendQWhenDone;
        [KwV79] public bool bSnapToLocIfYouDontMakeIt;
        [KwV79] public bool bTurnTo_FollowActor;
        [KwV79] public enumMoveType eSplineMoveType;
        [KwV79] public float fCutAnimRate;
        [KwV79] public float fCutAnimTween;
        [KwV79] public float fMoveToSpeed;
        [KwV79] public Name nCutAnimBone;
        [KwV79] public Vector[] vMoveToLoc = new Vector[5];
    }

    public partial class PlayerPawn
    {
        // ---- Engine.PlayerPawn variables new in v79 (GState progression, Lumos, saving) ----
        /// <summary>Engine.PlayerPawn.CurrentGameState (travel): the GState token, e.g. "GSTATE020", or "None".</summary>
        [KwV79] public string CurrentGameState = "None"; // Engine.PlayerPawn.default.CurrentGameState
        /// <summary>Engine.PlayerPawn.GameStateMasterList: the comma list of valid GState tokens (class default; the
        /// constructor leaves it empty, the level loader applies the package default).</summary>
        [KwV79] public string GameStateMasterList = "";
        [KwV79] public int GameStateTokenLen = 9;        // Engine.PlayerPawn.default.GameStateTokenLen
        [KwV79] public int TotalGameStateTokens = 25;    // Engine.PlayerPawn.default.TotalGameStateTokens
        [KwV79] public bool bCorraledByMover;
        [KwV79] public bool bIsCaptured;
        [KwV79] public byte bKeyAltFire;
        [KwV79] public bool bLumosOn;
        [KwV79] public byte bMouseAltFire;
        [KwV79] public bool bQueuedToSaveGame;
        [KwV79] public bool bShowLoadingScreen;
        [KwV79] public float fLumosRadius = 512f;        // Engine.PlayerPawn.default.fLumosRadius
        [KwV79] public float fSavedGroundSpeed;

        /// <summary>Engine.PlayerPawn.InLumosRadius.</summary>
        [KwV79] public virtual bool InLumosRadius(Vector Pos) => (Location - Pos).Size() < fLumosRadius;

        /// <summary>Engine.PlayerPawn.GetGameStateMasterListToken: the Index-th token of the master list ("" past the
        /// end; Mid clamps like UnrealScript).</summary>
        [KwV79] public virtual string GetGameStateMasterListToken(int Index)
        {
            if (Index > TotalGameStateTokens) return "";
            return UMid(GameStateMasterList, Index * (GameStateTokenLen + 1), GameStateTokenLen);
        }

        /// <summary>
        /// Engine.PlayerPawn.SetGameState: upper-cases the token; wrong length → false; already current → true; contained
        /// in the master list → becomes CurrentGameState, true; else false (the original's log/ClientMessage lines are
        /// debugging output and are not emitted).
        /// </summary>
        [KwV79] public virtual bool SetGameState(string NewGameState)
        {
            NewGameState = (NewGameState ?? "").ToUpperInvariant();
            if (NewGameState.Length != GameStateTokenLen) return false;
            if (string.Equals(CurrentGameState, NewGameState, StringComparison.OrdinalIgnoreCase)) return true;
            if ((GameStateMasterList ?? "").IndexOf(NewGameState, StringComparison.Ordinal) >= 0)
            {
                CurrentGameState = NewGameState;
                return true;
            }
            return false;
        }

        /// <summary>Engine.PlayerPawn.SaveGame: queues a save (the engine saves at the end of the frame).</summary>
        [KwV79] public virtual void SaveGame() { bQueuedToSaveGame = true; }

        /// <summary>Engine.PlayerPawn.MoveWhileCasting (true in PlayerPawn; harry overrides).</summary>
        [KwV79] public virtual bool MoveWhileCasting() => true;
        /// <summary>Engine.PlayerPawn.TurnWhileStrafingMult (0 in PlayerPawn).</summary>
        [KwV79] public virtual float TurnWhileStrafingMult() => 0f;
        /// <summary>Engine.PlayerPawn.InputIsDisabled (false in PlayerPawn).</summary>
        [KwV79] public virtual bool InputIsDisabled() => false;
        /// <summary>Engine.PlayerPawn.PlayerIsAiming (false in PlayerPawn).</summary>
        [KwV79] public virtual bool PlayerIsAiming() => false;

        /// <summary>UnrealScript Mid(S, i, n): clamps i to ≥ 0 and the count to the string.</summary>
        static string UMid(string s, int i, int n)
        {
            s ??= "";
            if (i < 0) { n += i; i = 0; }
            if (i >= s.Length || n <= 0) return "";
            return s.Substring(i, Math.Min(n, s.Length - i));
        }
    }
}
