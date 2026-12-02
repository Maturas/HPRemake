using System;
using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.SpellLearnTrigger (work/hp1/src/HPBase/SpellLearnTrigger.uc): the spell lesson (Flipendo with
    /// Quirrell in Lev_Tut1). Triggered (by the cut scene), it freezes Harry (state SpellLearning), turns the camera to a
    /// spot in front of the trigger, teaches the spell (added to the wand), then loops:
    /// <list type="bullet">
    /// <item>Template: the teacher speaks (random intro / repeat line), the gesture is drawn by sparkles, then the score
    /// popup appears;</item>
    /// <item>Draw: the wand follows the mouse (SmoothMouseX/Y·30·dt/64000, plus the strafe/forward axes); while the cast
    /// button is held the wand position is stored into 500 time slots of DrawTime; releasing ends the attempt (or
    /// DrawTime runs out);</item>
    /// <item>Judge: Gesture.CompareGesture scores the stroke (HP.Fx, Engine.dll!0xa3c40); the stroke is replayed at
    /// double speed with per-point accuracy sounds; pass (score ≥ PassMark[level]) → praise + house points
    /// (iNumHousePoints) and the next level, four passes end the lesson; fail on level 0 → repeat, fail later → end.</item>
    /// </list>
    /// When it ends (Destroyed) the camera and Harry are released and the trigger's Event fires (CUTFLIPBEGIN).
    /// The lesson state is fully in the simulation (deterministic); the particle templates are presentation.
    /// </summary>
    public partial class SpellLearnTrigger
    {
        static bool Alive(Actor a) => a != null && !a.bDeleteMe;

        /// <summary>
        /// Not the original: owner's option "Lesson attempts: one" (World option, default off; docs/specs/hp1-tut3-sim.md
        /// §4f). A lesson ends after its first passed round: the stroke is graded against the four pass marks (the
        /// highest level k with Success ≥ PassMark[k]), Harry gets iNumHousePoints[k], LessonLevel/iLevelReached = k + 1
        /// and the lesson ends with the original's last-round flow (points line, final score popup, Destroy). A failed
        /// round repeats, as the original's first round does.
        /// </summary>
        public const string LessonOneAttemptOption = "hp1.lesson.oneAttempt";

        /// <summary>The level a one-attempt stroke earns: the highest k (0..3) with Success ≥ PassMark[k] (0 when none).</summary>
        public int OneAttemptGrade()
        {
            int k = 0;
            for (int i = 1; i <= 3; i++) if (Success >= PassMark[i]) k = i;
            return k;
        }
        /// <summary>The player-1-only section a lesson runs as (co-op AD1, HP.Sim World.BeginSoloSection).</summary>
        public static readonly Name SoloLesson = "SpellLesson";
        baseHud Hud => Player?.myHUD as baseHud;

        /// <summary>
        /// HPBase.SpellLearnTrigger.Trigger: set the lesson up (see the class summary) and go to Template at Init.
        /// Not the original (co-op, owner decision AD1): spell lessons are player 1 only — the lesson is played by player
        /// 1's Harry (PlayerIndex 0) and is a player-1-only section (players 2/3 spectate until Destroyed); without a
        /// player 1 Harry, as in the original, the first player baseHarry.
        /// </summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            Player = null;
            foreach (var h in AllActors<baseHarry>())
                if (h.bIsPlayer && h.PlayerIndex == 0) { Player = h; break; }
            if (Player == null)
                foreach (var h in AllActors<baseHarry>())
                {
                    Player = h;
                    if (h.bIsPlayer && (Actor)h != this) break;
                }
            if (Player == null) return;
            XLevel.BeginSoloSection(SoloLesson);
            Cam = Player.Cam;
            Cam?.SaveState();
            SpellGesture = Spell != null ? ((baseSpell)MagicNatives.ClassDefault(Spell)).Gesture : ObjRef.None;
            bSaveSmoothing = Player.bMaxMouseSmoothing;
            Player.bMaxMouseSmoothing = false;
            var wand = Player.Weapon as baseWand;
            wand?.addSpell(Spell);   // the lesson cannot be failed: the spell is learnt now
            wand?.SelectSpell(Spell);
            Player.GotoState("SpellLearning");
            Player.Velocity = Vector.Zero;
            Player.Acceleration = Vector.Zero;
            Player.PlayAnim("breathe");

            TempActor = (CamTarget)Spawn(typeof(CamTarget));
            TempActor.GotoState("Free");
            TempActor.SetLocation(Location + Rot(new Vector(TemplateDist, 0f, 0f), Rotation));
            if (Cam != null)
            {
                Cam.DirectionActor = TempActor;
                Cam.PositionActor = null;
            }
            CameraDist = 20f;
            if (Cam != null)
            {
                Cam.GotoState("CutState");
                Cam.SetLocation(Location + Rot(new Vector(CameraDist, 0f, 0f), Rotation));
                Cam.SetRotation(ToRotator(TempActor.Location - Location));
            }
            SpellLevel = 0;
            TemplateDrawTime = DrawTime / 4f;
            LessonLevel = 0;
            TotalHousePointScore = 0;
            LessonBlackboard = (SpellBlackboard)Spawn(typeof(SpellBlackboard), null, default, Location + Rot(new Vector(TemplateDist + 50f, 0f, 0f), Rotation));
            if (Teacher != null) Teacher.GotoState("idle");
            bFirstTime = true;
            GotoState("Template", "Init");
        }

        /// <summary>HPBase.SpellLearnTrigger.TriggerNext: trigger every actor tagged with Event.</summary>
        public virtual void TriggerNext()
        {
            if (Event.IsNone) return;
            foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, Instigator);
        }

        /// <summary>
        /// HPBase.SpellLearnTrigger.Destroyed: restore the camera and Harry (PlayerWalking, smoothing), remove the wand,
        /// template, camera target and blackboard, the teacher breathes, fire the next trigger.
        /// </summary>
        public override void Global_Destroyed()
        {
            Cam?.RestoreState();
            if (Player != null)
            {
                Player.GotoState("PlayerWalking");
                Player.bSkipKeyPressed = false;
                Player.bMaxMouseSmoothing = bSaveSmoothing;
            }
            DestroyWand();
            DestroyTemplate();
            if (TempActor != null) TempActor.Destroy();
            TempActor = null;
            if (Cam != null) Cam.DirectionActor = null;
            if (LessonBlackboard != null) LessonBlackboard.Destroy();
            if (Teacher != null) Teacher.LoopAnim("breathe", 1f, 1f);
            XLevel.EndSoloSection(SoloLesson);   // co-op AD1 (not the original): the spectators come back beside player 1
            TriggerNext();
            base.Global_Destroyed();
        }

        /// <summary>HPBase.SpellLearnTrigger.DestroyWand.</summary>
        public virtual void DestroyWand()
        {
            Wand?.Destroy(); WandFX?.Destroy(); DrawFX?.Destroy(); ReDrawFX?.Destroy();
        }

        /// <summary>HPBase.SpellLearnTrigger.DestroyTemplate.</summary>
        public virtual void DestroyTemplate() { TemplateFX?.Destroy(); }

        /// <summary>HPBase.SpellLearnTrigger.ClearArray: 500 unused points (Z = -1).</summary>
        public virtual void ClearArray()
        {
            for (int n = 0; n < 500; n++)
            {
                var v = new Vector(0f, 0f, -1f);
                if (n < DrawnPoints.Count) DrawnPoints[n] = v; else DrawnPoints.Add(v);
            }
        }

        /// <summary>HPBase.SpellLearnTrigger.DrawTemplate: a SpellLearnFX in front of the camera draws the gesture.</summary>
        public virtual void DrawTemplate(int SpellLevel)
        {
            if (Cam == null) return;
            TemplateFX = (SpellLearnFX)Cam.Spawn(typeof(SpellLearnFX), null, default, Cam.Location + Rot(new Vector(TemplateDist, 0f, 0f), Cam.Rotation));
            TemplateFX?.DrawSpell(SpellGesture, TemplateDist * FOVRatio, TemplateDrawTime, SpellLevel, fAccuracy, fDecayTime);
        }

        /// <summary>HPBase.SpellLearnTrigger.DrawWinFX: the spell's hit effect and WinFXClass[2] along the gesture.</summary>
        public virtual void DrawWinFX()
        {
            if (Cam == null || Spell == null) return;
            Vector loc = Cam.Location + Rot(new Vector(TemplateDist, 0f, 0f), Cam.Rotation);
            foreach (var cls in new[] { ((baseSpell)MagicNatives.ClassDefault(Spell)).hitParticleEffectClass, WinFXClass[2] })
            {
                var Winfx = cls != null ? (ParticleFX)Cam.Spawn(cls, null, default, loc) : null;
                if (Winfx == null) continue;
                Winfx.DrawScale = TemplateDist * FOVRatio;
                Winfx.Pattern = SpellGesture;
                Winfx.Period.Base = 0f;
                Winfx.Period.Rand = 1f;
                Winfx.SizeWidth.Base = 12.0f;
                Winfx.SizeLength.Base = 12.0f;
                Winfx.Lifetime.Base = 3.0f;
            }
        }

        /// <summary>HPBase.SpellLearnTrigger.DrawLoseFX: RewardFail along the gesture.</summary>
        public virtual void DrawLoseFX()
        {
            if (Cam == null) return;
            var Losefx = (ParticleFX)Cam.Spawn(typeof(RewardFail), null, default, Cam.Location + Rot(new Vector(TemplateDist, 0f, 0f), Cam.Rotation));
            if (Losefx == null) return;
            Losefx.DrawScale = TemplateDist * FOVRatio;
            Losefx.Pattern = SpellGesture;
            Losefx.Period.Base = 0f;
            Losefx.Period.Rand = 1f;
        }

        /// <summary>HPBase.SpellLearnTrigger.TeacherSpeaks: 'talk' loop.</summary>
        public virtual void TeacherSpeaks() { Teacher?.LoopAnim("talk", 1f, 1f); }

        /// <summary>HPBase.SpellLearnTrigger.TeacherDrawsSpell: the teacher's demonstration animation per spell.</summary>
        public virtual void TeacherDrawsSpell()
        {
            if (Teacher == null || Spell == null) return;
            if (Spell == typeof(spellAloho)) Teacher.GotoState("SpellLesson");
            else if (Spell == typeof(spellFlip)) Teacher.PlayAnim("flipendo");
            else if (Spell == typeof(spellIncendio)) Teacher.PlayAnim("Incendio");
            else if (Spell == typeof(SPELLLEV)) Teacher.PlayAnim("Wingardium");
            else if (Spell == typeof(spelllumas)) Teacher.PlayAnim("Lumos");
        }

        /// <summary>
        /// The common body of the Say* functions: a random line of the list (Rand over the non-empty prefix), its
        /// dialog sound on SLOT_Talk (duration + 1 s) or 5 s without a sound, and the subtitle for that long.
        /// </summary>
        float SayLine(string id)
        {
            ObjRef dlgSound = default;
            string text = "";
            Player?.theNarrator?.FindDialog(id ?? "", ref dlgSound, ref text);
            if (!dlgSound.IsNone)
            {
                PlaySound(dlgSound, HP.Sim.SoundSlot.Talk);
                fSoundDuration = GetSoundDuration(dlgSound) + 1f;
            }
            else fSoundDuration = 5.0f;
            Player?.ReceiveIconMessage(ObjRef.None, text ?? "", fSoundDuration);
            return fSoundDuration;
        }

        float SayRandom(string[] lines)
        {
            int iNumber = 0;
            while (iNumber < 10 && !string.IsNullOrEmpty(lines[iNumber])) iNumber++;
            int iString = Rand(iNumber);
            // Golden replays only (never set in play): the original's pick, read from its event log, replaces the draw's
            // result (the draw itself is kept). HP.Sim has no RNG parity with the original's load-time draws.
            // A queued line that is not in this list stays queued (a pick the log did not cover was made by the draw).
            if (ReplayPicks != null && ReplayPicks.Count > 0)
                for (int k = 0; k < iNumber; k++)
                    if (string.Equals(lines[k], ReplayPicks.Peek(), StringComparison.OrdinalIgnoreCase)) { iString = k; ReplayPicks.Dequeue(); break; }
            return SayLine(lines[iString]);
        }

        /// <summary>
        /// Golden-replay hook (tests only; null in play): the dialog ids the original's SayRandom picked, in order.
        /// </summary>
        [HP.Sim.NonSnapshot] public System.Collections.Generic.Queue<string> ReplayPicks;

        /// <summary>HPBase.SpellLearnTrigger.SayIntro.</summary>
        public virtual float SayIntro() => SayRandom(LessonIntro);
        /// <summary>HPBase.SpellLearnTrigger.SayPoints: LessonPoints[iLevel].</summary>
        public virtual float SayPoints(int iLevel) => SayLine(iLevel >= 0 && iLevel < LessonPoints.Length ? LessonPoints[iLevel] : "");
        /// <summary>HPBase.SpellLearnTrigger.SayJudgeVBad.</summary>
        public virtual float SayJudgeVBad() => SayRandom(LessonJudgeVBad);
        /// <summary>HPBase.SpellLearnTrigger.SayJudgeFailure.</summary>
        public virtual float SayJudgeFailure() => SayRandom(LessonJudgeFailure);
        /// <summary>HPBase.SpellLearnTrigger.SayJudgeSuccess.</summary>
        public virtual float SayJudgeSuccess() => SayRandom(LessonJudgeSuccess);
        /// <summary>HPBase.SpellLearnTrigger.SayJudgeVGood.</summary>
        public virtual float SayJudgeVGood() => SayRandom(LessonJudgeVGood);
        /// <summary>HPBase.SpellLearnTrigger.SayRepeatFailure.</summary>
        public virtual float SayRepeatFailure() => SayRandom(LessonRepeatFailure);
        /// <summary>HPBase.SpellLearnTrigger.SayRepeatSuccess.</summary>
        public virtual float SayRepeatSuccess() => SayRandom(LessonRepeatSuccess);

        /// <summary>HPBase.SpellLearnTrigger.RewardSequence (unused): four Reward01 bursts around the template.</summary>
        public virtual void RewardSequence()
        {
            if (Cam == null) return;
            for (int k = 0; k < 4; k++)
            {
                int y = Rand(50) - 25, z = Rand(50) - 25;
                Cam.Spawn(typeof(Reward01), null, default, Cam.Location + Rot(new Vector(TemplateDist, y, z), Cam.Rotation));
            }
        }

        // ------------------------------------------------------------------------------------------

        /// <summary>HPBase.SpellLearnTrigger state Template (labels Init, begin).</summary>
        public partial class Template
        {
            static readonly string[] _labels = { "Begin", "Init" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (SpellLearnTrigger)a;
                var player = self.Player;
                switch (pc)
                {
                    case 1: // Init:
                        player?.MoveSmooth(self.Location - player.Location);
                        self.Sleep(2.0f);
                        return 10;
                    case 10:
                        // Latent TurnToward on other pawns: their latent action is set and they turn by physics; the
                        // trigger's code does not wait.
                        player?.TurnToward(self.TempActor);
                        if (self.Teacher != null) self.Teacher.TurnToward(self.Cam);
                        self.TemplateDist = Math.Max((int)self.TemplateDist, (int)(self.WandDist + 5f)); // Max(int, int)
                        goto case 0;
                    case 0: // begin:
                    {
                        if (player != null)
                        {
                            player.LessonScore = -1f;
                            player.LessonPass = self.PassMark[self.LessonLevel];
                        }
                        self.Cam?.SetLocation(self.Location + Rot(new Vector(self.CameraDist, 0f, 0f), self.Rotation));
                        self.ClearArray();
                        self.Hud?.DestroyPopup();
                        if (self.Hud != null) self.Hud.bCutSceneMode = true;
                        self.TeacherSpeaks();
                        if (self.LessonLevel == 0) self.fSoundDuration = self.bFirstTime ? self.SayIntro() : self.SayRepeatFailure();
                        else self.fSoundDuration = self.SayRepeatSuccess();
                        self.bFirstTime = false;
                        self.TeacherDrawsSpell();
                        self.DrawTemplate(self.SpellLevel);
                        self.Sleep(self.fSoundDuration);
                        return 20;
                    }
                    case 20:
                        self.Teacher?.LoopAnim("breathe", 1f, 1f);
                        if (self.Hud != null) self.Hud.bCutSceneMode = false;
                        self.Hud?.ShowPopup(typeof(SpellLessonScore));
                        self.GotoState("Draw");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>HPBase.SpellLearnTrigger state Draw.</summary>
        public partial class Draw
        {
            /// <summary>
            /// HPBase.SpellLearnTrigger.Draw.Tick: move the wand (mouse and strafe/forward axes), start the countdown on
            /// the first tick; while the cast button is held (within DrawTime) emit drawing particles and record the
            /// point (WandX + 0.5, 0.5 − WandY) in slot 500·TimeDrawn/DrawTime; a release after drawing, or DrawTime
            /// elapsing, goes to Judge. The HUD debug values are not kept.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellLearnTrigger)a;
                var P = self.Player;
                if (P == null) return;
                self.WandX = UScriptMath.FClamp(self.WandX + (P.SmoothMouseX * 30f * DeltaTime) / 64000.0f, -1.0f, 1.0f);
                self.WandY = UScriptMath.FClamp(self.WandY + (P.SmoothMouseY * 30f * DeltaTime) / 64000.0f, -1.0f, 1.0f);
                self.WandX = UScriptMath.FClamp(self.WandX + (P.aSideMove * 20f * DeltaTime) / 64000.0f, -1.0f, 1.0f);
                self.WandY = UScriptMath.FClamp(self.WandY + (P.aForMove * 20f * DeltaTime) / 64000.0f, -1.0f, 1.0f);
                Vector d = new Vector(1f, self.WandX * self.FOVRatio, self.WandY * self.FOVRatio) * self.WandDist;
                if (self.Cam != null && Alive(self.Wand))
                {
                    self.Wand.SetLocation(self.Cam.Location + Rot(d, self.Rotation));
                    if (Alive(self.WandFX)) self.WandFX.SetLocation(self.Wand.Location);
                    if (Alive(self.DrawFX)) self.DrawFX.SetLocation(self.Wand.Location);
                }
                if (self.TimeDrawn == 0f) self.Hud?.StartCountdown(self.DrawTime);
                if (P.bAltFire != 0 && self.TimeDrawn <= self.DrawTime)
                {
                    if (!self.bStartedDrawing)
                    {
                        self.bStartedDrawing = true;
                        self.PlaySound("HPSounds.magic_sfx.pickups.spell_learn_begin_02");
                        self.Wand?.PlaySound("HPSounds.magic_sfx.pickups.spell_learn_trace_08", HP.Sim.SoundSlot.Interact);
                    }
                    if (Alive(self.DrawFX)) self.DrawFX.ParticlesPerSec = ((ParticleFX)MagicNatives.ClassDefault(self.DrawFX.GetType())).ParticlesPerSec;
                    int n = Int(500f * self.TimeDrawn / self.DrawTime);
                    if (n < 500) self.DrawnPoints[n] = new Vector(self.WandX + 0.5f, 0.5f - self.WandY, 0f);
                }
                else if ((self.TimeDrawn > 0.0f && self.bStartedDrawing) || self.TimeDrawn > self.DrawTime)
                {
                    self.GotoState("judge");
                }
                else if (Alive(self.DrawFX))
                {
                    self.DrawFX.ParticlesPerSec.Base = 0f;
                    self.DrawFX.LastEmitLocation = self.DrawFX.Location;
                }
                self.TimeDrawn += DeltaTime;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.SpellLearnTrigger.Draw code: the wand at the gesture's first point, its effects, timing reset.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SpellLearnTrigger)a;
                if (pc != 0) return Stop;
                self.bStartedDrawing = false;
                Vector p0 = GestureLibrary.Point(self.SpellGesture, 0);
                self.WandX = p0.X - 0.5f;
                self.WandY = 0.5f - p0.Y;
                if (self.Cam != null)
                {
                    self.Wand = self.WandClass != null ? self.Cam.Spawn(self.WandClass, null, default,
                        self.Cam.Location + Rot(new Vector(self.WandDist, self.WandX * self.WandDist, self.WandY * self.WandDist), self.Cam.Rotation),
                        new Rotator(-5000, 0, 5000)) : null;
                    Vector wl = self.Wand != null ? self.Wand.Location : self.Cam.Location;
                    var wfx = self.WandFXClass[self.SpellLevel];
                    var dfx = self.DrawFXClass[self.SpellLevel];
                    self.WandFX = wfx != null ? (ParticleFX)self.Cam.Spawn(wfx, null, default, wl) : null;
                    self.DrawFX = dfx != null ? (ParticleFX)self.Cam.Spawn(dfx, null, default, wl) : null;
                }
                self.TimeDrawn = 0.0f;
                if (self.SpellLevel > 0) self.DrawTime *= 0.95f;
                if (self.DrawFX != null)
                {
                    self.DrawFX.SizeWidth.Base = 5.0f;
                    self.DrawFX.SizeLength.Base = 5.0f;
                }
                return Stop;
            }
        }

        /// <summary>HPBase.SpellLearnTrigger state Judge.</summary>
        public partial class Judge
        {
            /// <summary>
            /// HPBase.SpellLearnTrigger.Judge.Tick: replay the stroke at double speed: for each recorded point passed
            /// this tick, CompareGesturePoint against fAccuracy switches between the "bad" (ReDrawFX) and good (DrawFX)
            /// trails with an error / trace sound on each switch; the wand follows. Done (Tick disabled) when the replay
            /// reaches the drawing time, or at once when nothing was drawn.
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellLearnTrigger)a;
                if (!self.bStartedDrawing)
                {
                    self.bCountedUp = true;
                    self.Disable("Tick");
                    return;
                }
                int Startn = Int(500f * self.TotalDrawnTime / (self.DrawTime / 2f));
                int Endn = Int(500f * (self.TotalDrawnTime + DeltaTime) / (self.DrawTime / 2f));
                if (Startn < 500)
                {
                    while (Startn < 500 && Startn < Endn)
                    {
                        var pt = self.DrawnPoints[Startn];
                        if (pt.Z != -1f)
                        {
                            self.WandX = pt.X - 0.5f;
                            self.WandY = 0.5f - pt.Y;
                            self.fDist = GestureLibrary.CompareGesturePoint(self.SpellGesture, pt, self.fAccuracy);
                            if (self.fDist > self.fAccuracy)
                            {
                                if (Alive(self.ReDrawFX) && self.ReDrawFX.ParentBlend != 0f)
                                {
                                    self.ReDrawFX.ParentBlend = 0f;
                                    if (Alive(self.DrawFX)) self.DrawFX.ParentBlend = 1f;
                                    self.Wand?.PlaySound("HPSounds.magic_sfx.pickups.spell_learn_error_02", HP.Sim.SoundSlot.Interact, null, false, null, 0.7f);
                                }
                            }
                            else if (Alive(self.ReDrawFX) && self.ReDrawFX.ParentBlend != 1f)
                            {
                                self.ReDrawFX.ParentBlend = 1f;
                                if (Alive(self.DrawFX)) self.DrawFX.ParentBlend = 0f;
                                self.Wand?.PlaySound("HPSounds.magic_sfx.pickups.spell_learn_trace_08", HP.Sim.SoundSlot.Interact, null, false, null, 1.0f);
                            }
                        }
                        Startn++;
                    }
                }
                Vector d = new Vector(1f, self.WandX * self.FOVRatio, self.WandY * self.FOVRatio) * self.WandDist;
                if (self.Cam != null)
                {
                    Vector TargetPoint = self.Cam.Location + Rot(d, self.Rotation);
                    if (Alive(self.Wand))
                    {
                        self.Wand.SetLocation(TargetPoint);
                        if (Alive(self.WandFX)) self.WandFX.SetLocation(self.Wand.Location);
                        if (Alive(self.ReDrawFX)) self.ReDrawFX.SetLocation(self.Wand.Location);
                        if (Alive(self.DrawFX)) self.DrawFX.SetLocation(self.Wand.Location);
                    }
                }
                if (self.TotalDrawnTime >= self.TimeDrawn)
                {
                    self.bCountedUp = true;
                    self.Disable("Tick");
                }
                self.TotalDrawnTime += DeltaTime;
            }

            static readonly string[] _labels = { "Begin", "CountLoop" };
            public override string[] Labels => _labels;

            /// <summary>HPBase.SpellLearnTrigger.Judge code (see the class summary).</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (SpellLearnTrigger)a;
                var player = self.Player;
                var hud = self.Hud;
                switch (pc)
                {
                    case 0: // begin:
                    {
                        hud?.StopCountdown();
                        self.PlaySound("HPSounds.magic_sfx.pickups.spell_learn_end_03");
                        self.Wand?.PlaySound("HPSounds.magic_sfx.pickups.spell_learn_trace_08", HP.Sim.SoundSlot.Interact, 0f);
                        self.TotalDrawnTime = 0f;
                        self.TimeDrawn = self.TimeDrawn / 2f;
                        self.Success = GestureLibrary.CompareGesture(self.SpellGesture, self.DrawnPoints, self.fAccuracy);
                        if (player != null) player.LessonScore = self.Success;
                        if (self.bStartedDrawing)
                        {
                            self.iFirstPoint = 0;
                            while (self.iFirstPoint < 500 && self.DrawnPoints[self.iFirstPoint].Z == -1f) self.iFirstPoint++;
                            self.iLastPoint = 499;
                            while (self.iLastPoint > 0 && self.DrawnPoints[self.iLastPoint].Z == -1f) self.iLastPoint--;
                            self.iLastPoint++;
                        }
                        Vector p0 = GestureLibrary.Point(self.SpellGesture, 0);
                        self.WandX = p0.X - 0.5f;
                        self.WandY = 0.5f - p0.Y;
                        if (self.Cam != null && Alive(self.Wand))
                            self.Wand.SetLocation(self.Cam.Location + Rot(new Vector(self.WandDist, self.WandX * self.FOVRatio * self.WandDist, self.WandY * self.FOVRatio * self.WandDist), self.Cam.Rotation));
                        self.DrawFX?.Destroy();
                        if (self.Cam != null)
                        {
                            Vector wl = Alive(self.Wand) ? self.Wand.Location : self.Cam.Location;
                            self.ReDrawFX = (ParticleFX)self.Cam.Spawn(typeof(BadDrawPoint), null, default, wl);
                            self.DrawFX = (ParticleFX)self.Cam.Spawn(typeof(TemplateSparkle01), null, default, wl);
                        }
                        hud?.SetScoreCountTime(self.TimeDrawn);
                        if (hud != null) hud.bScoreCountup = true;
                        self.bCountedUp = false;
                        goto case 1;
                    }
                    case 1: // CountLoop:
                        if (!self.bCountedUp) { self.Sleep(1.0f); return 1; }
                        self.Sleep(1.0f);
                        return 10;
                    case 10:
                        self.DestroyWand();
                        if (self.Success >= self.PassMark[self.LessonLevel])
                        {
                            ObjRef snd = default; string txt = "";
                            var def = self.Spell != null ? (baseSpell)MagicNatives.ClassDefault(self.Spell) : null;
                            if (player?.theNarrator != null && def != null && player.theNarrator.FindDialog(def.SpellIncantation, ref snd, ref txt))
                                player.PlaySound(snd, HP.Sim.SoundSlot.Talk);
                            self.outSound = snd; self.OutText = txt;
                            // The wand was destroyed this tick; in UE1 the reference stays valid until the end of the
                            // tick (ULevel::CleanupDestroyed), so the sound still plays.
                            self.Wand?.PlaySound("HPSounds.magic_sfx.spell_trace_correct", HP.Sim.SoundSlot.Interact, 2.0f);
                            self.DrawWinFX();
                            self.Teacher?.LoopAnim("talk_pos", 1f, 1f);
                            self.Sleep(3.0f);
                            return 20;
                        }
                        else
                        {
                            self.Wand?.PlaySound("HPSounds.magic_sfx.spell_trace_incorrect", HP.Sim.SoundSlot.Interact, 2.0f);
                            self.DrawLoseFX();
                            self.Teacher?.LoopAnim("talk_neg", 1f, 1f);
                            self.Sleep(3.0f);
                            return 40;
                        }
                    case 20: // pass: judgement
                        self.Teacher?.LoopAnim("breathe", 1f, 1f);
                        hud?.DestroyPopup();
                        if (hud != null) hud.bCutSceneMode = true;
                        if (self.Success >= 1.0f)
                        {
                            ObjRef snd = default; string txt = "";
                            player?.theNarrator?.FindDialog(self.LessonFullMarks ?? "", ref snd, ref txt);
                            self.outSound = snd; self.OutText = txt;
                            if (!snd.IsNone)
                            {
                                self.PlaySound(snd, HP.Sim.SoundSlot.Talk);
                                self.fSoundDuration = self.GetSoundDuration(snd) + 1f;
                            }
                            else self.fSoundDuration = 3.0f;
                            player?.ReceiveIconMessage(ObjRef.None, txt ?? "", self.fSoundDuration);
                        }
                        else if (self.Success > self.fVGoodThreshold) self.fSoundDuration = self.SayJudgeVGood();
                        else self.fSoundDuration = self.SayJudgeSuccess();
                        self.Sleep(self.fSoundDuration);
                        return 21;
                    case 21:
                        // Not the original: owner's option "Lesson attempts: one" (see LessonOneAttemptOption).
                        bool oneAttempt = self.XLevel != null && self.XLevel.HasOption(LessonOneAttemptOption);
                        if (oneAttempt) self.LessonLevel = self.OneAttemptGrade() + 1;
                        else self.LessonLevel++;
                        if (self.LessonLevel > 3 || oneAttempt)
                        {
                            self.DestroyWand();
                            self.DestroyTemplate();
                            hud?.DestroyPopup();
                            if (player != null) player.iLevelReached = self.LessonLevel;
                            player?.AddHousePoints(self.iNumHousePoints[self.LessonLevel - 1]);
                            self.TotalHousePointScore += self.iNumHousePoints[self.LessonLevel - 1];
                            if (hud != null) hud.bCutSceneMode = true;
                            self.Sleep(self.SayPoints(self.LessonLevel - 1));
                            return 22;
                        }
                        self.Teacher?.LoopAnim("breathe", 1f, 1f);
                        if (hud != null) hud.bCutSceneMode = false;
                        if (self.Cam != null) self.Cam.DirectionActor = self.TempActor;
                        self.DestroyWand();
                        self.DestroyTemplate();
                        player?.AddHousePoints(self.iNumHousePoints[self.LessonLevel - 1]);
                        self.TotalHousePointScore += self.iNumHousePoints[self.LessonLevel - 1];
                        if (hud != null) hud.bCutSceneMode = true;
                        self.Sleep(self.SayPoints(self.LessonLevel - 1));
                        return 25;
                    case 22: // four passes: final score popup
                        if (hud != null) hud.bCutSceneMode = false;
                        if (player != null) player.iLessonPoints = self.TotalHousePointScore;
                        hud?.ShowPopup(typeof(SpellLessonFinalScore));
                        self.Sleep(5f);
                        return 23;
                    case 23:
                        hud?.DestroyPopup();
                        self.Destroy();
                        return Stop;
                    case 25: // next level
                        if (hud != null) hud.bCutSceneMode = false;
                        self.GotoState("Template");
                        return Stop;
                    case 40: // fail: judgement
                        hud?.DestroyPopup();
                        if (hud != null) hud.bCutSceneMode = true;
                        self.fSoundDuration = self.Success > self.fVBadThreshold ? self.SayJudgeFailure() : self.SayJudgeVBad();
                        self.Sleep(self.fSoundDuration);
                        return 41;
                    case 41:
                        self.Teacher?.LoopAnim("breathe", 1f, 1f);
                        if (hud != null) hud.bCutSceneMode = false;
                        if (self.Cam != null) self.Cam.DirectionActor = self.TempActor;
                        if (self.LessonLevel == 0)
                        {
                            self.DestroyWand();
                            self.DestroyTemplate();
                            self.GotoState("Template");
                            return Stop;
                        }
                        self.DestroyWand();
                        self.DestroyTemplate();
                        hud?.DestroyPopup();
                        if (player != null)
                        {
                            player.iLevelReached = self.LessonLevel;
                            player.iLessonPoints = self.TotalHousePointScore;
                        }
                        hud?.ShowPopup(typeof(SpellLessonFinalScore));
                        self.Sleep(5f);
                        return 23;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HPParticle
{
    using HP.Game.HP1.HPBase;

    /// <summary>
    /// Hand port of HPParticle.SpellLearnFX: draws a gesture template by sweeping a SilverSparkle01 system's Period
    /// along the pattern over TotalTime (the particle system's Pattern + Period drive the emission position).
    /// </summary>
    public partial class SpellLearnFX
    {
        /// <summary>HPParticle.SpellLearnFX.Destroyed.</summary>
        public override void Global_Destroyed()
        {
            Sparkle?.Destroy();
            base.Global_Destroyed();
        }

        /// <summary>HPParticle.SpellLearnFX.SetupFX: always a SilverSparkle01 (the per-level variants are commented out).</summary>
        public virtual void SetupFX(int iType)
        {
            Sparkle = (Engine.ParticleFX)Spawn(typeof(SilverSparkle01), null, default, Location);
            if (Sparkle == null) return;
            Sparkle.Lifetime.Base = 99999999f;
            Sparkle.Lifetime.Rand = 0f;
            Sparkle.SizeWidth.Base = 3.0f * FXSize;
            Sparkle.SizeLength.Base = 3.0f * FXSize;
        }

        /// <summary>HPParticle.SpellLearnFX.DrawSpell: needs at least two points; then DrawState sweeps the pattern.</summary>
        public virtual void DrawSpell(ObjRef Gesture, float inSize, float inTime, int iType, float fAccuracy, float fDecayTime)
        {
            if (GestureLibrary.NumPoints(Gesture) < 2) return;
            SpellGesture = Gesture;
            OrigLoc = Location;
            TotalTime = inTime;
            FXSize = fAccuracy / 0.01f;
            fFXDecayTime = fDecayTime;
            SetupFX(iType);
            if (Sparkle != null)
            {
                Sparkle.Pattern = Gesture;
                Sparkle.DrawScale = inSize;
                Sparkle.Period.Base = 0f;
                Sparkle.Period.Rand = 0f;
            }
            GotoState("DrawState");
        }

        /// <summary>HPParticle.SpellLearnFX state DrawState.</summary>
        public partial class DrawState
        {
            /// <summary>HPParticle.SpellLearnFX.DrawState.Tick: Period.Base advances by the previous tick's dt/TotalTime up to 1.</summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpellLearnFX)a;
                var s = self.Sparkle;
                if (s == null) return;
                s.Period.Base += s.Period.Rand;
                if (s.Period.Base > 1.0f)
                {
                    s.Period.Rand = 0f;
                    return;
                }
                s.Period.Rand = DeltaTime / self.TotalTime;
            }
        }
    }
}
