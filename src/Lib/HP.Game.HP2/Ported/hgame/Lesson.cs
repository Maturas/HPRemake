using System;
using HP.Game.HP2.Engine;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

// H2.5: the spell lessons — hgame.SpellLessonTrigger (an arrow-key rhythm game: a wand runs along a spline of
// SpellLessonInterpolationPoints; each point active in the round is hit by its arrow when the wand is within reach),
// hgame.SpellLessonWand, hgame.SpellLessonInterpolationPoint and harry's SpellLearning state. Drawing (round text, arrow
// textures, hit indicators) is presentation. Golden: h2_3 lesson_rictusempra (H25LessonTests).

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>
        /// Engine.PlayerPawn.Difficulty (HP2: globalconfig EDifficulty, DefUser.ini [Engine.PlayerPawn]
        /// Difficulty=DifficultyEasy = 0; the lesson wand runs at fWandSpeed + 10·Difficulty). Not in HP.Sim (HP1 has none).
        /// </summary>
        public int Difficulty;

        /// <summary>The configured difficulty (DefUser.ini [Engine.PlayerPawn] Difficulty=DifficultyEasy → 0; the front end's
        /// difficulty option is H2.8).</summary>
        public const int DifficultyFromConfig = 0;

        /// <summary>hgame.harry.StartSpellLearning.</summary>
        public virtual void StartSpellLearning(SpellLessonTrigger SpellLesson)
        {
            CurrSpellLesson = SpellLesson;
            GotoState("SpellLearning");
        }

        /// <summary>hgame.harry.EndSpellLearning.</summary>
        public virtual void EndSpellLearning()
        {
            CurrSpellLesson = null;
            GotoState("PlayerWalking");
        }

        /// <summary>Engine.PlayerPawn.PlayerInput (the Super call of harry's state SpellLearning).</summary>
        internal void PlayerPawnPlayerInput(float DeltaTime) => base.Global_PlayerInput(DeltaTime);

        /// <summary>
        /// DefUser.ini: Up/Down/Left/Right = ... | Button bSpellLessonUp/Down/Left/Right (with the broom buttons). Not the
        /// original: the device-normalised input has no separate arrow keys, so the lesson buttons follow the same axes as
        /// HP.Sim's broom buttons (forward/back, turn or strafe from |v| ≥ 0.5): W/S/A/D play the lesson too. The joystick
        /// axes aSpellLessonX/Y (JoyX/JoyY) stay 0.
        /// </summary>
        void ReadSpellLessonButtons(in InputFrame f)
        {
            bSpellLessonUp = f.bBroomPitchUp;
            bSpellLessonDown = f.bBroomPitchDown;
            bSpellLessonLeft = f.bBroomYawLeft;
            bSpellLessonRight = f.bBroomYawRight;
        }

        /// <summary>state hgame.harry.SpellLearning: no movement, no AltFire; the lesson reads the input every tick.</summary>
        public partial class SpellLearning
        {
            public override void PlayerInput(PlayerPawn a, float DeltaTime)
            {
                var self = (harry)a;
                self.PlayerPawnPlayerInput(DeltaTime);
                self.CurrSpellLesson?.PlayerInput(DeltaTime);
            }
        }
    }

    public partial class HPHud
    {
        /// <summary>hgame.HPHud.RegisterSpellLesson (the HUD draws the lesson's round text / house points).</summary>
        public virtual void RegisterSpellLesson(SpellLessonTrigger SpellLesson) => managerSpellLesson = SpellLesson;
    }

    /// <summary>Hand port of hgame.SpellLessonTrigger (drawing excluded).</summary>
    public partial class SpellLessonTrigger
    {
        /// <summary>
        /// Not the original (owner's option "Lesson attempts: one", shared with HP1's World option name scheme): each round
        /// gets one pass of the wand instead of nMaxLoops (5/4/3); a round with an arrow missed ends the lesson as the
        /// original does after the last loop (the "move on anyway" line, no points for that round, the spell is learnt).
        /// </summary>
        public const string LessonOneAttemptOption = "hp2.lesson.oneAttempt";
        static readonly Name SoloLesson = new Name("SpellLesson");

        int MaxLoops(int level)
        {
            if (XLevel != null && XLevel.HasOption(LessonOneAttemptOption)) return 1;
            return nMaxLoops[level];
        }

        /// <summary>hgame.SpellLessonTrigger.Activate: dialog ids, lesson actors, arrow rotation, Harry learning, cut-scene
        /// camera, the HUD, everyone else frozen, GameIntro.</summary>
        public override void Activate(Actor Other, Pawn EventInstigator)
        {
            InitDialogStrings();
            FindLessonActors();
            InitHitPointRotation();
            PlayerHarry.StartSpellLearning(this);
            XLevel.BeginSoloSection(SoloLesson);
            PlayerHarry.Cam.SetCameraMode(BaseCam.ECamMode.CM_CutScene);
            (PlayerHarry.myHUD as HPHud)?.RegisterSpellLesson(this);
            ForceStasis(true);
            GotoState("GameIntro");
        }

        /// <summary>hgame.SpellLessonTrigger.ForceStasis: every HChar and HProp (not) frozen.</summary>
        public virtual void ForceStasis(bool bOn)
        {
            foreach (var c in AllActors<HChar>()) { c.bForceStasis = bOn; c.bStasis = bOn; }
            foreach (var p in AllActors<HProp>()) { p.bForceStasis = bOn; p.bStasis = bOn; }
        }

        /// <summary>hgame.SpellLessonTrigger.CheckForMissedArrows: a passed, still active arrow the wand has left by more
        /// than 17 uu (+ this tick's wand travel) is missed.</summary>
        public virtual void CheckForMissedArrows()
        {
            for (I = 0; I < 3; I++)
            {
                var ip = IPPassedArrow[I];
                if (ip == null) continue;
                if (ip.IsActive(nLevel))
                {
                    float fDist = VSize(ip.Location - GameWand.Location);
                    float fAdjustedMissRange = fHITPOINT_PREV_MISS_RANGE + VSize(GameWand.Location - vectLastWandLoc) + 0.01f;
                    if (fDist > fAdjustedMissRange)
                    {
                        ip.OnPlayerMissed(nLevel);
                        IPPassedArrow[I] = null;
                    }
                }
                else IPPassedArrow[I] = null;
            }
        }

        public virtual void Global_PlayerInput(float DeltaTime) { }

        /// <summary>hgame.SpellLessonTrigger.InitDialogStrings: the professor's line ids per lesson shape.</summary>
        public virtual void InitDialogStrings()
        {
            string[] t;
            switch (LessonShape)
            {
                case ELessonShape.LessonShape_Skurge:
                    t = new[] { "PC_Flt_CharmSkurgTeach_02", "PC_Flt_CharmSkurgTeach_08", "PC_Flt_CharmSkurgTeach_09", "PC_Flt_CharmSkurgTeach_22",
                        "PC_Flt_CharmSkurgTeach_07", "", "PC_Flt_CharmSkurgTeach_06", "", "PC_Flt_CharmSkurgTeach_04", "PC_Flt_CharmSkurgTeach_05", "",
                        "", "", "PC_Flt_CharmSkurgTeach_15", "PC_Flt_CharmSkurgTeach_14", "PC_Flt_CharmSkurgTeach_13", "PC_Flt_CharmSkurgTeach_12",
                        "PC_Flt_CharmSkurgTeach_23", "PC_Flt_CharmSkurgTeach_26", "PC_Flt_CharmSkurgTeach_17", "PC_Flt_CharmSkurgTeach_18", "PC_Flt_CharmSkurgTeach_19" };
                    break;
                case ELessonShape.LessonShape_Diffindo:
                    t = new[] { "PC_Spr_HerbDiffTeach_03", "PC_Spr_HerbDiffTeach_13", "PC_Spr_HerbDiffTeach_11", "PC_Spr_HerbDiffTeach_12",
                        "PC_Spr_HerbDiffTeach_06", "", "PC_Spr_HerbDiffTeach_04", "PC_Spr_HerbDiffTeach_07", "PC_Spr_HerbDiffTeach_29", "PC_Spr_HerbDiffTeach_31", "PC_Spr_HerbDiffTeach_33",
                        "PC_Spr_HerbDiffTeach_30", "PC_Spr_HerbDiffTeach_32", "PC_Spr_HerbDiffTeach_16", "PC_Spr_HerbDiffTeach_17", "PC_Spr_HerbDiffTeach_09", "PC_Spr_HerbDiffTeach_10",
                        "PC_Spr_HerbDiffTeach_25", "PC_Spr_HerbDiffTeach_28", "PC_Spr_HerbDiffTeach_20", "PC_Spr_HerbDiffTeach_21", "PC_Spr_HerbDiffTeach_22" };
                    break;
                case ELessonShape.LessonShape_Spongify:
                    t = new[] { "PC_Gil_SpongeTeach_03", "PC_Gil_SpongeTeach_17", "PC_Gil_SpongeTeach_11", "PC_Gil_SpongeTeach_12",
                        "PC_Gil_SpongeTeach_30", "", "", "", "PC_Gil_SpongeTeach_32", "PC_Gil_SpongeTeach_33", "PC_Gil_SpongeTeach_34",
                        "PC_Gil_SpongeTeach_35", "", "PC_Gil_DADARictaTeach_00", "PC_Gil_SpongeTeach_21", "PC_Gil_SpongeTeach_22", "PC_Gil_SpongeTeach_23",
                        "PC_Gil_SpongeTeach_25", "PC_Gil_SpongeTeach_28", "PC_Gil_DADARictaTeach_14", "PC_Gil_DADARictaTeach_15", "PC_Gil_DADARictaTeach_16" };
                    break;
                default:   // Rictusempra (and an unset shape, which the original also reads as Rictusempra)
                    t = new[] { "PC_Gil_DADARictaTeach_09", "PC_Gil_DADARictaTeach_08", "PC_Gil_DADARictaTeach_19", "PC_Gil_DADARictaTeach_20",
                        "PC_Gil_DADARictaTeach_23", "PC_Gil_DADARictaTeach_24", "", "", "PC_Gil_DADARictaTeach_28", "PC_Gil_DADARictaTeach_29", "",
                        "PC_Gil_DADARictaTeach_30", "", "PC_Gil_DADARictaTeach_00", "PC_Gil_DADARictaTeach_01", "PC_Gil_DADARictaTeach_02", "PC_Gil_DADARictaTeach_04",
                        "PC_Gil_DADARictaTeach_12", "PC_Gil_DADARictaTeach_13", "PC_Gil_DADARictaTeach_14", "PC_Gil_DADARictaTeach_15", "PC_Gil_DADARictaTeach_16" };
                    break;
            }
            strIntroDialogId = t[0]; strTutorial1aId = t[1]; strTutorial1bId = t[2]; strTutorial1cId = t[3];
            strEncourageDoingGood[0] = t[4]; strEncourageDoingGood[1] = t[5];
            strEncourageAny[0] = t[6]; strEncourageAny[1] = t[7];
            strTryAgain[0] = t[8]; strTryAgain[1] = t[9]; strTryAgain[2] = t[10];
            strTryOneLastTime[0] = t[11]; strTryOneLastTime[1] = t[12];
            strLevelCompleteId = t[13]; str5PointsAwardedId = t[14]; str10PointsAwardedId = t[15]; str15PointsAwardedId = t[16];
            strAllLevelsCompleteId = t[17]; strMoveOnAnywayId = t[18];
            strRound1Id = t[19]; strRound2Id = t[20]; strRound3Id = t[21];
        }

        /// <summary>hgame.SpellLessonTrigger.FindLessonActors: player 1's Harry and camera, the shape, the spline ends, the
        /// cut camera spot, the professor.</summary>
        public virtual void FindLessonActors()
        {
            PlayerHarry = null;
            foreach (var h in AllActors<harry>()) { PlayerHarry = h; if (h.bIsPlayer) break; }
            Cam = PlayerHarry.Cam;
            GameShape = GetLessonActor(typeof(SpellLessonShape), nameShape) as SpellLessonShape;
            GameIPStart = GetLessonActor(typeof(InterpolationPoint), nameIPStart) as InterpolationPoint;
            GameIPEnd = GetLessonActor(typeof(InterpolationPoint), nameIPEnd) as InterpolationPoint;
            GameCutCam = GetLessonActor(typeof(CutCameraPos), nameCutCam) as CutCameraPos;
            Professor = GetLessonProfessor();
        }

        public virtual Actor GetLessonActor(Type classActor, Name nameActor)
        {
            foreach (var a in AllActors<Actor>())
                if (classActor.IsInstanceOfType(a) && a.ObjectName == nameActor) return a;
            return null;
        }

        /// <summary>hgame.SpellLessonTrigger.GetLessonProfessor: the lesson's professor class nearest to Harry (2D).</summary>
        public virtual Characters GetLessonProfessor()
        {
            Type classProf;
            switch (LessonShape)
            {
                case ELessonShape.LessonShape_Rictusempra: case ELessonShape.LessonShape_Spongify: classProf = typeof(ProfLockhart); break;
                case ELessonShape.LessonShape_Skurge: classProf = typeof(ProfFlitwick); break;
                case ELessonShape.LessonShape_Diffindo: classProf = typeof(ProfSprout); break;
                default: return null;
            }
            Actor closest = null;
            float best = 0f;
            foreach (var a in AllActors<Actor>())
            {
                if (!classProf.IsInstanceOfType(a)) continue;
                float d = VSize2D(a.Location - PlayerHarry.Location);
                if (closest == null || d < best) { closest = a; best = d; }
            }
            return closest as Characters;
        }

        /// <summary>hgame.SpellLessonTrigger.SetupCamera.</summary>
        public virtual void SetupCamera(ECameraSettings CameraSettings)
        {
            switch (CameraSettings)
            {
                case ECameraSettings.CS_GameShape:
                    if (Cam.CameraMode != BaseCam.ECamMode.CM_CutScene) Cam.SetCameraMode(BaseCam.ECamMode.CM_CutScene);
                    Cam.SetTargetActor(nameShape);
                    Cam.SetSyncPosWithTarget(false);
                    break;
                case ECameraSettings.CS_BackToNormal:
                    if (Cam.CameraMode != BaseCam.ECamMode.CM_Standard) Cam.SetCameraMode(BaseCam.ECamMode.CM_Standard);
                    Cam.CamTarget.SetAttachedTo(PlayerHarry);
                    break;
            }
        }

        /// <summary>
        /// hgame.SpellLessonTrigger.WandAtInterpolationPoint: the end point stops the wand and ends the loop (round over
        /// after nMaxLoops or with every arrow hit, else the next loop with a "try again" line); an inner point of the
        /// round counts as passed — older passed arrows still active are missed — and an active one is remembered.
        /// </summary>
        public virtual bool WandAtInterpolationPoint(InterpolationPoint IPoint, InterpolationManager IManager)
        {
            if (!nameIPEnd.IsNone && nameIPEnd == IPoint.ObjectName)
            {
                GameWand.StopWand();
                nCurrTimesAround++;
                if (nCurrTimesAround >= MaxLoops(nLevel) || nHitPointsInLevel == nHitPointHits) GotoState("LevelOver");
                else
                {
                    ResetForNextLoop();
                    SayTryAgain(nCurrTimesAround == MaxLoops(nLevel) - 1);
                    GameWand.StartWand(fWandSpeed + 10 * PlayerHarry.Difficulty);
                }
                return false;
            }
            var sip = IPoint as SpellLessonInterpolationPoint;
            if (sip != null && sip.IsInLevel(nLevel))
            {
                ++nHitPointsPassed;
                for (I = 0; I < 3; I++)
                {
                    if (IPPassedArrow[I] == null) continue;
                    if (IPPassedArrow[I].IsActive(nLevel)) IPPassedArrow[I].OnPlayerMissed(nLevel);
                    IPPassedArrow[I] = null;
                }
                if (sip.IsActive(nLevel))
                    for (I = 0; I < 3; I++)
                        if (IPPassedArrow[I] == null) { IPPassedArrow[I] = sip; break; }
                if (nCurrTimesAround % 2 != 0 && nHitPointsPassed == nHitPointsInLevel / 2) SayEncouragement();
            }
            return true;
        }

        /// <summary>hgame.SpellLessonTrigger.InitHitPointRotation: the path's arrows face as the shape.</summary>
        public virtual void InitHitPointRotation()
        {
            foreach (var ip in AllActors<SpellLessonInterpolationPoint>())
                if (ip.Tag == GameIPStart.Tag) ip.SetRotation(GameShape.Rotation);
        }

        public virtual void HideHitPoints()
        {
            foreach (var ip in AllActors<SpellLessonInterpolationPoint>())
                if (ip.Tag == GameIPStart.Tag) ip.bHidden = true;
        }

        /// <summary>hgame.SpellLessonTrigger.ResetHitPoints: counters cleared, the path's arrows reset for the round and
        /// counted.</summary>
        public virtual void ResetHitPoints()
        {
            nHitPointsInLevel = 0;
            nHitPointHits = 0;
            nHitPointsPassed = 0;
            foreach (var ip in AllActors<SpellLessonInterpolationPoint>())
            {
                if (ip.Tag != GameIPStart.Tag) continue;
                ip.Reset(nLevel);
                if (ip.IsInLevel(nLevel)) nHitPointsInLevel++;
            }
        }

        /// <summary>
        /// hgame.SpellLessonTrigger.DoArrowKeyPressed: the nearest active arrow behind the wand (else ahead of it); within
        /// 14 uu (+ this tick's wand travel) the right key hits it, a wrong key misses it; a key just out of reach (up to
        /// 17 uu behind, 26 ahead) misses it too.
        /// </summary>
        public virtual void DoArrowKeyPressed(ELessonKey LessonKey)
        {
            float fAdjustedHitRange = fHITPOINT_RANGE + VSize(GameWand.Location - vectLastWandLoc) + 0.01f;
            SpellLessonInterpolationPoint IPPrev = null, IPNext = null, IPClosest = null;
            var tmp = (GameWand.SplineManager as SplineManager)?.Dest?.Prev as SpellLessonInterpolationPoint;
            int nLast = tmp?.Position ?? 0;
            while (tmp != null)
            {
                if (tmp.Position > nLast) break;
                if (tmp.IsActive(nLevel)) { IPPrev = tmp; break; }
                nLast = tmp.Position;
                tmp = tmp.Prev as SpellLessonInterpolationPoint;
            }
            tmp = (GameWand.SplineManager as SplineManager)?.Dest as SpellLessonInterpolationPoint;
            nLast = tmp?.Position ?? 0;
            while (tmp != null)
            {
                if (tmp.Position < nLast) break;
                if (tmp.IsActive(nLevel)) { IPNext = tmp; break; }
                nLast = tmp.Position;
                tmp = tmp.Next as SpellLessonInterpolationPoint;
            }
            float fClosest = 0f;
            if (IPPrev != null) { fClosest = VSize(IPPrev.Location - GameWand.Location); IPClosest = IPPrev; }
            else if (IPNext != null) { fClosest = VSize(IPNext.Location - GameWand.Location); IPClosest = IPNext; }
            if (IPClosest == null) return;
            float fAdjustedMissRange = IPClosest == IPNext
                ? fAdjustedHitRange + (fHITPOINT_NEXT_MISS_RANGE - fHITPOINT_RANGE)
                : fAdjustedHitRange + (fHITPOINT_PREV_MISS_RANGE - fHITPOINT_RANGE);
            if (KeyMatchesIPArrow(LessonKey, IPClosest) && fClosest <= fAdjustedHitRange)
            {
                IPClosest.OnPlayerHit(nLevel);
                ++nHitPointHits;
            }
            else if (fClosest <= fAdjustedHitRange) IPClosest.OnPlayerMissed(nLevel);
            else if (fClosest > fAdjustedHitRange && fClosest < fAdjustedMissRange) IPClosest.OnPlayerMissed(nLevel);
        }

        public virtual bool KeyMatchesIPArrow(ELessonKey LessonKey, SpellLessonInterpolationPoint IP)
        {
            switch (LessonKey)
            {
                case ELessonKey.LessonKey_Up: return IP.IsDirectionArrowUp(nLevel);
                case ELessonKey.LessonKey_Down: return IP.IsDirectionArrowDown(nLevel);
                case ELessonKey.LessonKey_Left: return IP.IsDirectionArrowLeft(nLevel);
                case ELessonKey.LessonKey_Right: return IP.IsDirectionArrowRight(nLevel);
                default: return false;
            }
        }

        public virtual void Global_RenderHudItems(Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }
        /// <summary>hgame.SpellLessonTrigger.DrawRoundText: presentation.</summary>
        public virtual void DrawRoundText(Canvas Canvas) { }

        public virtual void StartCutSequence()
        {
            PlayerHarry.bIsCaptured = true;
            PlayerHarry.myHUD?.StartCutScene();
        }

        public virtual void EndCutSequence()
        {
            PlayerHarry.myHUD?.EndCutScene();
            PlayerHarry.bIsCaptured = false;
        }

        /// <summary>
        /// hgame.SpellLessonTrigger.SayLessonDialog: the professor's voice line (radius 10000, 2D), its length + 0.5 s (no
        /// sound: Len·0.01 + 3), the facial expression, the subtitle if wanted; returns the length.
        /// </summary>
        public virtual float SayLessonDialog(string strDialogID, bool bDisplayText)
        {
            string strDialog = XLevel.Localize("all", strDialogID, "HPdialog");
            strDialog = HandleFacialExpression(strDialog, 0, true);
            float fSoundLen;
            if (XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + strDialogID, out var snd, out float dur))
            {
                fSoundLen = dur + 0.5f;
                // Not the original: Disable3D (KW PlaySound option) is not modelled by the sound event (presentation).
                if (Professor != null) Professor.PlaySound(snd, SoundSlot.Misc, null, false, 10000f);
            }
            else fSoundLen = Len(strDialog) * 0.01f + 3.0f;
            strDialog = Professor != null ? Professor.HandleFacialExpression(strDialog, UMath.Ftol(fSoundLen)) : HandleFacialExpression(strDialog, UMath.Ftol(fSoundLen));
            if (bDisplayText) PlayerHarry.HudSetSubtitleText(strDialog, fSoundLen);
            return fSoundLen;
        }

        /// <summary>hgame.SpellLessonTrigger.SayTryAgain: a random "one last time" line on the last loop (if the shape has
        /// one), else a random "try again" line.</summary>
        public virtual void SayTryAgain(bool bLastTimeAround)
        {
            int nLast = 0, nAgain = 0;
            if (bLastTimeAround)
                for (int i = 0; i < 2; i++) { if (strTryOneLastTime[i] != "") ++nLast; else break; }
            if (bLastTimeAround && nLast > 0)
            {
                I = (int)RandRange(0f, nLast - 1);
                SayLessonDialog(strTryOneLastTime[I], false);
                return;
            }
            for (int i = 0; i < 3; i++) { if (strTryAgain[i] != "") ++nAgain; else break; }
            if (nAgain > 0)
            {
                I = (int)RandRange(0f, nAgain - 1);
                SayLessonDialog(strTryAgain[I], false);
            }
        }

        /// <summary>hgame.SpellLessonTrigger.SayEncouragement: "doing good" (all but one passed arrow hit) or any line.</summary>
        public virtual void SayEncouragement()
        {
            bool bDoingGood = nHitPointsPassed > 1 && nHitPointHits >= nHitPointsPassed - 1;
            int nGood = 0, nAny = 0;
            if (bDoingGood)
                for (int i = 0; i < 2; i++) { if (strEncourageDoingGood[i] != "") ++nGood; else break; }
            if (bDoingGood && nGood > 0)
            {
                I = (int)RandRange(0f, nGood - 1);
                SayLessonDialog(strEncourageDoingGood[I], false);
                return;
            }
            for (int i = 0; i < 2; i++) { if (strEncourageAny[i] != "") ++nAny; else break; }
            if (nAny > 0)
            {
                I = (int)RandRange(0f, nAny - 1);
                SayLessonDialog(strEncourageAny[I], false);
            }
        }

        public virtual void ResetForNextLevel()
        {
            ResetHitPoints();
            nCurrTimesAround = 0;
            GameWand.SetLocation(GameIPStart.Location);
            GameWand.bHidden = false;
        }

        public virtual void ResetForNextLoop()
        {
            ResetHitPoints();
            GameWand.SetLocation(GameIPStart.Location);
        }

        /// <summary>hgame.SpellLessonTrigger.EndLesson: hide the game, the spell into Harry's book, unfreeze, the camera
        /// back (when no Event takes over), Harry walking, the Event, Idle.</summary>
        public virtual void EndLesson()
        {
            GameWand.bHidden = true;
            GameShape.bHidden = true;
            HideHitPoints();
            GameWand.Destroy();
            var spell = LessonShape switch
            {
                ELessonShape.LessonShape_Rictusempra => typeof(spellRictusempra),
                ELessonShape.LessonShape_Skurge => typeof(spellSkurge),
                ELessonShape.LessonShape_Diffindo => typeof(spellDiffindo),
                ELessonShape.LessonShape_Spongify => typeof(spellSpongify),
                _ => null,
            };
            if (spell != null)
            {
                PlayerHarry.AddToSpellBook(spell);
                foreach (var partner in AllActors<harry>())
                    if (partner.PlayerIndex > 0) partner.AddToSpellBook(spell);
            }
            ForceStasis(false);
            if (Event.IsNone) SetupCamera(ECameraSettings.CS_BackToNormal);
            PlayerHarry.EndSpellLearning();
            (PlayerHarry.myHUD as HPHud)?.RegisterSpellLesson(null);
            XLevel.EndSoloSection(SoloLesson);
            TriggerEvent(Event, null, null);
            GotoState("Idle");
        }

        public virtual bool IsJoyPressed(ELessonKey LessonKey, float fAxisX, float fAxisY)
        {
            switch (LessonKey)
            {
                case ELessonKey.LessonKey_Up: return fAxisY > 0f && Math.Abs(fAxisY) > Math.Abs(fAxisX);
                case ELessonKey.LessonKey_Down: return fAxisY < 0f && Math.Abs(fAxisY) > Math.Abs(fAxisX);
                case ELessonKey.LessonKey_Left: return fAxisX < 0f && Math.Abs(fAxisX) > Math.Abs(fAxisY);
                case ELessonKey.LessonKey_Right: return fAxisX > 0f && Math.Abs(fAxisX) > Math.Abs(fAxisY);
                default: return false;
            }
        }

        public partial class Idle
        {
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => ((SpellLessonTrigger)self).Activate(Other, EventInstigator);
        }

        /// <summary>state GameIntro: the shape shown, the camera flies to the lesson spot (3 s), the intro and tutorial
        /// lines (the wand appears after the intro), round 1.</summary>
        public partial class GameIntro
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (SpellLessonTrigger)a;
                switch (pc)
                {
                    case 0:
                        self.GameShape.bHidden = false;
                        self.SetupCamera(ECameraSettings.CS_GameShape);
                        self.Cam.DoFlyTo(self.GameCutCam.Location, enumMoveType.MOVE_TYPE_EASE_TO, 3.0f);
                        self.Sleep(3.0f);
                        return 1;
                    case 1:
                        self.StartCutSequence();
                        self.Sleep(self.SayLessonDialog(self.strIntroDialogId, true));
                        return 2;
                    case 2:
                        self.GameWand = self.FancySpawn(typeof(SpellLessonWand), null, default, self.GameIPStart.Location, self.GameShape.Rotation) as SpellLessonWand;
                        self.GameWand.SetParentLessonTrigger(self);
                        self.Sleep(self.SayLessonDialog(self.strTutorial1aId, true));
                        return 3;
                    case 3:
                        self.ResetHitPoints();
                        self.Sleep(self.SayLessonDialog(self.strTutorial1bId, true));
                        return 4;
                    case 4:
                        self.Sleep(self.SayLessonDialog(self.strTutorial1cId, true));
                        return 5;
                    case 5:
                        self.EndCutSequence();
                        self.ResetForNextLevel();
                        self.GotoState("DeclareNewRound");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state DeclareNewRound: "Round N" (text drawn by the HUD) with its line, then PlayGame.</summary>
        public partial class DeclareNewRound
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void RenderHudItems(SpellLessonTrigger self, Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }
            public override void BeginState(Actor self) => ((SpellLessonTrigger)self).strCurrRound = "";

            public override int Code(Actor a, int pc)
            {
                var self = (SpellLessonTrigger)a;
                switch (pc)
                {
                    case 0:
                        string id = self.nLevel == 0 ? self.strRound1Id : self.nLevel == 1 ? self.strRound2Id : self.nLevel == 2 ? self.strRound3Id : null;
                        if (id != null)
                        {
                            self.strCurrRound = self.HandleFacialExpression(self.XLevel.Localize("all", id, "HPdialog"), 0, true);
                            self.Sleep(self.SayLessonDialog(id, false));
                        }
                        return 1;
                    case 1:
                        self.GotoState("PlayGame");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state PlayGame: the arrow keys (one press per key down), missed arrows, the wand's last position; the
        /// lesson music and the wand loop; the wand starts at fWandSpeed + 10·Difficulty.</summary>
        public partial class PlayGame
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override void PlayerInput(SpellLessonTrigger self, float fDeltaTime)
            {
                var h = self.PlayerHarry;
                Key(self, 0, h.bSpellLessonUp != 0 || self.IsJoyPressed(ELessonKey.LessonKey_Up, h.aSpellLessonX, h.aSpellLessonY), ELessonKey.LessonKey_Up);
                Key(self, 1, h.bSpellLessonDown != 0 || self.IsJoyPressed(ELessonKey.LessonKey_Down, h.aSpellLessonX, h.aSpellLessonY), ELessonKey.LessonKey_Down);
                Key(self, 2, h.bSpellLessonLeft != 0 || self.IsJoyPressed(ELessonKey.LessonKey_Left, h.aSpellLessonX, h.aSpellLessonY), ELessonKey.LessonKey_Left);
                Key(self, 3, h.bSpellLessonRight != 0 || self.IsJoyPressed(ELessonKey.LessonKey_Right, h.aSpellLessonX, h.aSpellLessonY), ELessonKey.LessonKey_Right);
                self.CheckForMissedArrows();
                self.vectLastWandLoc = self.GameWand.Location;
            }

            static void Key(SpellLessonTrigger self, int i, bool down, ELessonKey k)
            {
                if (down)
                {
                    if (self.nKeyNeedsReset[i] == 0) self.DoArrowKeyPressed(k);
                    self.nKeyNeedsReset[i] = 1;
                }
                else self.nKeyNeedsReset[i] = 0;
            }

            public override void EndState(Actor a)
            {
                var self = (SpellLessonTrigger)a;
                self.PlayerHarry.StopAllMusic(0.5f);
                self.GameWand?.StopSound(self.soundWand, SoundSlot.Interact);
            }

            public override int Code(Actor a, int pc)
            {
                var self = (SpellLessonTrigger)a;
                if (pc != 0) return Stop;
                self.PlayerHarry.StopAllMusic(0f);
                switch (self.LessonShape)
                {
                    case ELessonShape.LessonShape_Rictusempra: case ELessonShape.LessonShape_Diffindo: self.PlayerHarry.PlayMusic(strRICTU_DIFF_GAME_MUSIC, 0.5f); break;
                    case ELessonShape.LessonShape_Skurge: case ELessonShape.LessonShape_Spongify: self.PlayerHarry.PlayMusic(strSKURGE_SPONG_GAME_MUSIC, 0.5f); break;
                }
                self.GameWand.PlaySound(self.soundWand, SoundSlot.Interact, 1f, true, self.GameWand.TransientSoundRadius, 1f);
                self.GameWand.StartWand(self.fWandSpeed + 10 * self.PlayerHarry.Difficulty);
                return Stop;
            }
        }

        /// <summary>
        /// state LevelOver: every arrow hit → the round's line (the last round: the reward music and the all-done line),
        /// 5/10/15 Gryffindor points one per 0.01 s halfway through the points line, the next round or the end; a round
        /// not passed after its loops → the "move on anyway" line and the end (the spell is learnt either way).
        /// </summary>
        public partial class LevelOver
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override void RenderHudItems(SpellLessonTrigger self, Canvas Canvas, bool bMenuMode, bool bFullCutMode, bool bHalfCutMode) { }

            public override void BeginState(Actor a)
            {
                var self = (SpellLessonTrigger)a;
                self.sgHousePts = self.PlayerHarry.managerStatus.GetStatusGroup(typeof(StatusGroupHousePoints));
                self.siGryffPts = self.sgHousePts.GetStatusItem(typeof(StatusItemGryffindorPts));
                self.sgHousePts.SetCutSceneRenderMode(true);
            }

            public override void EndState(Actor a) => ((SpellLessonTrigger)a).sgHousePts.SetCutSceneRenderModeToNormal();

            public override int Code(Actor a, int pc)
            {
                var self = (SpellLessonTrigger)a;
                var h = self.PlayerHarry;
                switch (pc)
                {
                    case 0:
                        self.GameWand.bHidden = true;
                        self.StartCutSequence();
                        if (self.nHitPointHits < self.nHitPointsInLevel) goto case 20;
                        if (self.nLevel < nNUM_LEVELS - 1)
                        {
                            self.Sleep(self.SayLessonDialog(self.strLevelCompleteId, true));
                            return 3;
                        }
                        h.PlayMusic(strWON_MUSIC, 0.5f);
                        self.fMusicSleep = fWON_MUSIC_LEN;
                        self.fDialogSleep = self.SayLessonDialog(self.strAllLevelsCompleteId, true);
                        if (self.fMusicSleep + 0.5f < self.fDialogSleep) { self.Sleep(self.fMusicSleep - 0.5f); return 1; }
                        self.Sleep(self.fDialogSleep);
                        return 2;
                    case 1:
                        h.StopAllMusic(0.5f);
                        self.Sleep(self.fDialogSleep - (self.fMusicSleep - 0.5f));
                        return 3;
                    case 2:
                        h.StopAllMusic(0.5f);
                        self.Sleep(0.5f);
                        return 3;
                    case 3:
                        self.sgHousePts.SetEffectTypeToPermanent();
                        switch (self.nLevel)
                        {
                            case 0: self.nAddHousePts = 5; self.fDialogSleep = self.SayLessonDialog(self.str5PointsAwardedId, true); break;
                            case 1: self.nAddHousePts = 10; self.fDialogSleep = self.SayLessonDialog(self.str10PointsAwardedId, true); break;
                            case 2: self.nAddHousePts = 15; self.fDialogSleep = self.SayLessonDialog(self.str15PointsAwardedId, true); break;
                            default: self.fDialogSleep = 0f; self.nAddHousePts = 0; break;
                        }
                        self.fDialogSleep /= 2.0f;
                        self.Sleep(self.fDialogSleep);
                        return 4;
                    case 4:
                        // Not the original: Pitch 10000 / Disable3D of the tally sound are presentation.
                        h.PlaySound(self.soundAddHousePts, SoundSlot.Misc);
                        goto case 5;
                    case 5:
                        if (self.nAddHousePts-- > 0)
                        {
                            self.siGryffPts.IncrementCount(1);
                            self.Sleep(0.01f);
                            return 5;
                        }
                        h.StopSound(self.soundAddHousePts);
                        self.Sleep(self.fDialogSleep);
                        return 6;
                    case 6:
                        self.EndCutSequence();
                        ++self.nLevel;
                        if (self.nLevel < nNUM_LEVELS)
                        {
                            self.ResetForNextLevel();
                            self.GotoState("DeclareNewRound");
                        }
                        else self.EndLesson();
                        return Stop;
                    case 20:
                        h.PlayMusic(strFAIL_MUSIC, 0.5f);
                        self.fMusicSleep = fFAIL_MUSIC_LEN;
                        self.fDialogSleep = self.SayLessonDialog(self.strMoveOnAnywayId, true);
                        if (self.fMusicSleep + 0.5f < self.fDialogSleep) { self.Sleep(self.fMusicSleep - 0.5f); return 21; }
                        self.Sleep(self.fDialogSleep);
                        return 22;
                    case 21:
                        h.StopAllMusic(0.5f);
                        self.Sleep(self.fDialogSleep - (self.fMusicSleep - 0.5f));
                        return 23;
                    case 22:
                        h.StopAllMusic(0.5f);
                        self.Sleep(0.5f);
                        return 23;
                    case 23:
                        self.EndCutSequence();
                        self.EndLesson();
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.SpellLessonWand: follows the lesson's spline; each point it reaches is the lesson's.</summary>
    public partial class SpellLessonWand
    {
        public virtual void SetParentLessonTrigger(SpellLessonTrigger Trigger) => LessonTrigger = Trigger;

        public virtual void StartWand(float fSetSpeed)
        {
            fWandSpeed = fSetSpeed;
            GotoState("PlayGame");
        }

        public virtual void StopWand()
        {
            DestroyControllers();
            GotoState("Idle");
        }

        /// <summary>Outside PlayGame: Engine.Pawn.PawnAtInterpolationPoint.</summary>
        public virtual bool Global_PawnAtInterpolationPoint(InterpolationPoint IPoint, InterpolationManager IManager) =>
            Hp2Splines.PawnAtInterpolationPoint(this, IPoint, IManager);

        public partial class PlayGame
        {
            public override bool PawnAtInterpolationPoint(SpellLessonWand self, InterpolationPoint IPoint, InterpolationManager IManager) =>
                self.LessonTrigger.WandAtInterpolationPoint(IPoint, IManager);

            public override void BeginState(Actor a)
            {
                var self = (SpellLessonWand)a;
                self.killAttachedParticleFX(0f);
                self.CreateAttachedParticleFX();
                var t = self.LessonTrigger;
                self.FollowSplinePath(t.nameSplinePath, self.fWandSpeed, 0f, t.nameIPStart, t.nameIPEnd, false, enumMoveType.MOVE_TYPE_LINEAR, true);
            }

            public override void EndState(Actor a) => ((SpellLessonWand)a).killAttachedParticleFX(0f);
        }
    }

    /// <summary>Hand port of hgame.SpellLessonInterpolationPoint (arrow textures are presentation; MultiSkins not set).</summary>
    public partial class SpellLessonInterpolationPoint
    {
        public override void Global_PostBeginPlay() { base.Global_PostBeginPlay(); }

        /// <summary>hgame.SpellLessonInterpolationPoint.OnPlayerHit: deactivated, the hit particles and the arrow's sound.</summary>
        public virtual void OnPlayerHit(int nLevel)
        {
            bDeactivated = true;
            FancySpawn(typeof(HPParticle.SpellLessonHit));
            ObjRef s;
            switch (DirectionArrow[nLevel])
            {
                case EDirectionArrow.Arrow_Up: s = soundHitArrowUp; break;
                case EDirectionArrow.Arrow_Down: s = soundHitArrowDown; break;
                case EDirectionArrow.Arrow_Left: s = soundHitArrowLeft; break;
                case EDirectionArrow.Arrow_Right: s = soundHitArrowRight; break;
                default: return;
            }
            PlaySound(s, SoundSlot.Misc, null, false, 10000f);
        }

        public virtual void OnPlayerMissed(int nLevel)
        {
            bDeactivated = true;
            FancySpawn(typeof(HPParticle.SpellLessonMiss));
            PlaySound(soundMissed, SoundSlot.None);
        }

        public virtual void Reset(int nLevel)
        {
            bDeactivated = false;
            if (IsInLevel(nLevel)) bHidden = false;
            else { bHidden = true; bDeactivated = true; }
        }

        public virtual bool VerifyLevel(int nLevel) => nLevel >= 0 && nLevel < 3;
        public virtual bool IsInLevel(int nLevel) => VerifyLevel(nLevel) && DirectionArrow[nLevel] != EDirectionArrow.Arrow_None;
        public virtual bool IsActive(int nLevel) => VerifyLevel(nLevel) && DirectionArrow[nLevel] != EDirectionArrow.Arrow_None && !bDeactivated;
        public virtual bool IsDirectionArrowUp(int nLevel) => VerifyLevel(nLevel) && DirectionArrow[nLevel] == EDirectionArrow.Arrow_Up;
        public virtual bool IsDirectionArrowDown(int nLevel) => VerifyLevel(nLevel) && DirectionArrow[nLevel] == EDirectionArrow.Arrow_Down;
        public virtual bool IsDirectionArrowLeft(int nLevel) => VerifyLevel(nLevel) && DirectionArrow[nLevel] == EDirectionArrow.Arrow_Left;
        public virtual bool IsDirectionArrowRight(int nLevel) => VerifyLevel(nLevel) && DirectionArrow[nLevel] == EDirectionArrow.Arrow_Right;
        /// <summary>Arrow textures: presentation.</summary>
        public virtual void SetArrowTexture(int nIdx, int nLevel) { }
    }
}
