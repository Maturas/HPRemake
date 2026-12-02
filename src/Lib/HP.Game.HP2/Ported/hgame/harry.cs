using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UStr;
using static HP.Sim.UScript;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.harry (work/hp2/src/hgame/harry.uc), H2.2 part: set-up, the cut-scene interface (capture/release,
    /// GState change, questions, input disable), walking/jumping/falling/mounting (PlayerWalking, Mounting, MountFinish,
    /// DoJump, Landed, Falling), animation choice, the skip key, level loading. Spells/duels/potions/status manager/vendors:
    /// later chunks (stubs). docs/milestones/H2.2.md §2.4.
    /// </summary>
    public partial class harry
    {
        /// <summary>Not the original (port seam): ExecCustom bit of the input frame that carries the cut-scene skip key
        /// (DefUser.ini binds it to the harry input byte bSkipCutScene).</summary>
        public const uint ExecSkipCutScene = InputFrame.ExecSkipCutScene;

        /// <summary>
        /// Engine.PlayerPawn.myHUD (HP.Sim's PlayerPawn does not model the HUD). Not the original: spawned by
        /// <see cref="SpawnHUD"/> in PostBeginPlay instead of by PlayerPawn.PostRender on the first rendered frame (as HP1's
        /// port, so the simulation never depends on rendering); one HUD per co-op Harry.
        /// </summary>
        public Engine.HUD myHUD;

        /// <summary>Engine.PlayerPawn.HUDType (harry.PostBeginPlay sets class'HPHud').</summary>
        public Type HUDType;

        /// <summary>Spawns <see cref="myHUD"/> of <see cref="HUDType"/> owned by this pawn (Engine.PlayerPawn.PostRender's spawn).</summary>
        public void SpawnHUD()
        {
            if (myHUD == null && HUDType != null)
            {
                myHUD = Spawn(HUDType, this) as Engine.HUD;
                if (myHUD != null) myHUD.PlayerOwner = this;
            }
        }

        HPHud Hud => myHUD as HPHud;

        /// <summary>harry.myHUD.SetSubtitleText (Engine.Actor's say lines): HPHud.SetSubtitleText.</summary>
        public override void HudSetSubtitleText(string Text, float Duration) => myHUD?.SetSubtitleText(Text, Duration);

        // ---- set-up ----

        /// <summary>hgame.harry.PreBeginPlay: Director, the spell cursor, the status manager with its start-up items (spawn
        /// order as the original: the HUD counters' actor names follow it), the three starting spells. The menu book
        /// (HPConsole.menuBook) is the front end's (H2.8).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            foreach (var d in AllActors<Director>()) { Director = d; break; }
            SpellCursor = Spawn<SpellCursor>();
            if (managerStatus == null)
            {
                managerStatus = Spawn<StatusManager>();
                managerStatus.PlayerHarry = this;
                managerStatus.CreateStartupItems();
            }
            AddToSpellBook(typeof(spellFlipendo));
            AddToSpellBook(typeof(spellLumos));
            AddToSpellBook(typeof(spellAlohomora));
            bNoSpellBookCheck = false;
        }

        /// <summary>hgame.harry.AddToSpellBook: by the spell's SpellType slot, if free.</summary>
        public virtual void AddToSpellBook(Type spellClass)
        {
            var d = (baseSpell)Activator.CreateInstance(spellClass);   // the class default object
            int t = (int)d.SpellType;
            if (t < 32 && SpellBook[t] == null) SpellBook[t] = spellClass;
        }

        /// <summary>hgame.harry.IsInSpellBook.</summary>
        public virtual bool IsInSpellBook(ESpellType type)
        {
            if ((int)type >= 32) return false;
            if (bNoSpellBookCheck) return true;
            return SpellBook[(int)type] != null;
        }

        // ---- status (hgame.harry, H2.3) ----

        /// <summary>hgame.harry.GetHealthStatusItem.</summary>
        public virtual StatusItem GetHealthStatusItem() => managerStatus?.GetStatusItem(typeof(StatusGroupHealth), typeof(StatusItemHealth));

        /// <summary>hgame.harry.SetHealth.</summary>
        public virtual void SetHealth(int iHealth) => GetHealthStatusItem()?.SetCount(iHealth);

        /// <summary>Changes health through its status group so damage also brings the HUD bar into view.</summary>
        public virtual void AddHealth(int iHealth) => managerStatus?.AddHealth(iHealth);

        /// <summary>hgame.harry.GetHealthCount.</summary>
        public virtual int GetHealthCount() => GetHealthStatusItem()?.nCount ?? 0;

        /// <summary>hgame.harry.AddGryffindorPoints.</summary>
        public virtual void AddGryffindorPoints(int iPoints) => managerStatus.IncrementCount(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts), iPoints);

        /// <summary>hgame.harry.JellyBeansCount.</summary>
        public virtual int JellyBeansCount() => managerStatus.GetStatusGroup(typeof(StatusGroupJellybeans)).GetStatusItem(typeof(StatusItemJellybeans)).nCount;

        /// <summary>hgame.harry.AddJellyBeansPoints: never below zero.</summary>
        public virtual void AddJellyBeansPoints(int iPoints)
        {
            if (iPoints == 0) return;
            if (iPoints < 0 && JellyBeansCount() == 0) return;
            managerStatus.IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), iPoints);
        }

        /// <summary>hgame.harry.managerStatus_PickupItem: the first bean may send the tutorial trigger once.</summary>
        public virtual void managerStatus_PickupItem(HProp Item)
        {
            if (Item is Jellybean && !TriggerToSendOnFirstBean.IsNone)
            {
                TriggerEvent(TriggerToSendOnFirstBean, this, this);
                TriggerToSendOnFirstBean = Name.None;
            }
            managerStatus.PickupItem(Item);
        }

        /// <summary>hgame.harry.IsMixingPotion.</summary>
        public virtual bool IsMixingPotion() => IsInState("statePotionMixingBegin") || IsInState("statePotionMixingStir") || IsInState("statePotionMixingIdle");

        /// <summary>hgame.harry.IsEngagedWithVendor.</summary>
        public virtual bool IsEngagedWithVendor() => CurrVendorManager != null;

        /// <summary>
        /// hgame.harry.PostBeginPlay: fidget/idle counts, HUD class, the level's BaseCam (spawned if none) as view target,
        /// shadow, 1 s timer, the travelled counters back into the status manager. Not ported: the Harry anim channel
        /// (presentation of the casting body blend; see <see cref="PlayHarryMovementAnims"/>).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Engine.EyeBlinks.PawnPostBeginPlay(this);   // Engine.Pawn.PostBeginPlay (H2.5)
            // Engine.PlayerPawn.Difficulty is globalconfig: the ini value (DefUser.ini DifficultyEasy) replaces the class
            // default (DifficultyMedium) when the class loads; the front end's setting is H2.8.
            Difficulty = DifficultyFromConfig;
            FidgetNums = 0;
            for (int i = 1; i <= 16; i++)
                if (StringToAnimName("fidget_" + i).IsNone) { FidgetNums = i - 1; break; }
            IdleNums = 0;
            for (int i = 1; i <= 16; i++)
                if (StringToAnimName("idle_" + i).IsNone) { IdleNums = i - 1; break; }
            bShowMenu = false;
            HUDType = typeof(HPHud);
            Cam = CameraFor();   // the first BaseCam (co-op partners: their own, Coop.cs)
            if (Cam == null) Cam = Spawn<BaseCam>();
            ViewTarget = Cam;   // Engine.PlayerPawn.ViewClass(class'BaseCam', true): the first BaseCam
            if (ShadowClass != null) Shadow = Spawn(ShadowClass, this);
            HarryAnimChannel = CreateHarryAnimChannel("bip01 Spine1");
            HarryAnimChannel?.SetOwner(this);
            fTimeLastDrank = -1.0f;
            SetTimer(1.0f, true);
            SpawnHUD();
            CopyAllStatusFromHarryToManager();   // the travelled HUD counters (H2.4, StatusTravel.cs)
        }

        /// <summary>
        /// cHarryAnimChannel.PlayHarryMovementAnims: false while the channel plays a casting/knock-back body animation. Not the
        /// original: the channel actor is not spawned (casting is a later chunk), so movement animations always play.
        /// </summary>
        public virtual bool PlayHarryMovementAnims() => HarryAnimChannel == null || HarryAnimChannel.PlayHarryMovementAnims();

        /// <summary>hgame.harry.DisablePlayerInput (cut-scene command).</summary>
        public virtual void DisablePlayerInput()
        {
            SendPlayerCaptureMessages(true);
            bIsCaptured = true;
            myHUD?.StartCutScene();
            bKeepStationary = true;
        }

        /// <summary>hgame.harry.EnablePlayerInput.</summary>
        public virtual void EnablePlayerInput()
        {
            bIsCaptured = false;
            myHUD?.EndCutScene();
            bKeepStationary = false;
            SendPlayerCaptureMessages(false);
        }

        /// <summary>hgame.harry.InputIsDisabled.</summary>
        public override bool InputIsDisabled() => bKeepStationary;

        /// <summary>hgame.harry.OnEvent: LumosOff (wand light, H2.3), then Pawn's.</summary>
        public override void Global_OnEvent(Name EventName)
        {
            if (EventName == "LumosOff") (Weapon as baseWand)?.TheLumosLight?.TurnOff();
        }

        /// <summary>hgame.harry.HarryIsDead: the StatusManager's health count ≤ 0.</summary>
        public virtual bool HarryIsDead() => GetHealthCount() <= 0;

        /// <summary>
        /// Engine.PlayerPawn.SloMo → ServerSetSloMo (standalone) → Engine.GameInfo.SetGameSpeed: GameSpeed = FMax(T, 0.1),
        /// Level.TimeDilation = GameSpeed (ULevel::Tick scales the frame time by it). H2.10: the cut scenes' SLOMO command
        /// (Adv9 lair, Adv12 stage two). Not the original (approximation): the simulation has no GameInfo, so its
        /// SetTimer(TimeDilation, true) and the GameSpeed config value are not kept.
        /// </summary>
        public virtual void SloMo(float T)
        {
            if (Level != null) Level.TimeDilation = Math.Max(T, 0.1f);
        }

        /// <summary>hgame.harry.SetObjectiveTextId.</summary>
        public virtual void SetObjectiveTextId(string strId) => strObjectiveId = strId;
        /// <summary>hgame.harry.HaveObjectiveText.</summary>
        public virtual bool HaveObjectiveText() => strObjectiveId != "";

        /// <summary>hgame.harry.ConvertGameStateToNumber: int(Right(CurrentGameState, 3)).</summary>
        public virtual int ConvertGameStateToNumber() => ToInt(Right(CurrentGameState, 3));

        /// <summary>hgame.harry.LoadLevel → HPConsole.ChangeLevel(level, true) → Level.ServerTravel. Persistent characters note
        /// their state, leading actor and navigation point by name, then the engine saves the level's persistent actors
        /// (ConsoleCommand("SavePActors") → <see cref="Hp2Persistence.Save"/>, H2.13); StopAllMusic(1) as the original. The
        /// menu book for "Startup" is the host's.</summary>
        public virtual void LoadLevel(string LevelName)
        {
            foreach (var c in AllActors<Characters>())
            {
                if (!c.bPersistent) continue;
                c.PersistentState = c.GetStateName();
                c.PersistentLeadingActor = c.LeadingActor != null ? c.LeadingActor.ObjectName : default;
                c.PersistentNavPName = c.navP != null ? c.navP.ObjectName : default;
            }
            StopAllMusic(1.0f);
            Hp2Persistence.Save(XLevel);
            Level?.ServerTravel(LevelName, true);
            if (InStr(Caps(LevelName), "STARTUP") > -1) Unported.Call("hgame.harry.LoadLevel(menu book)");
        }

        // ---- cut-scene interface ----

        /// <summary>hgame.harry.CutQuestion: the Director first (unless it leaves it "Unanswered", H2.12); GSTATEnnn = the current GState; EnoughBeans; the house/
        /// challenge/status questions are later chunks; else Actor's.</summary>
        public override bool CutQuestion(string question)
        {
            CutErrorString = "";
            if (Director != null)
            {
                bool bAnswer = Director.CutQuestion(question);
                if (!EqI(CutErrorString, "Unanswered")) return bAnswer;
                CutErrorString = "";
            }
            question = Caps(question);
            if (InStr(question, "GSTATE") > -1) return EqI(CurrentGameState, question);
            if (EqI(question, "EnoughBeans")) return true;
            if (EqI(question, "ChallengeIsFirstTime") || EqI(question, "ChallengePreviouslyBeaten") || EqI(question, "ChallengePreviouslyMastered")
                || EqI(question, "ChallengeWorseThanBefore") || EqI(question, "ChallengeJustWonFirstTime") || EqI(question, "ChallengeJustMastered")
                || EqI(question, "ChallengeMissedStars") || EqI(question, "ChallengeNewBestScore"))
            {
                // the level's challenge score manager answers (H2.5)
                foreach (var m in AllActors<ChallengeScoreManager>()) return m.CutQuestion(question);
                return base.CutQuestion(question);
            }
            if (EqI(question, "HaveAllSilverCards"))
                return managerStatus.GetStatusItem(typeof(StatusGroupWizardCards), typeof(StatusItemSilverCards)).nCount >= 40;
            if (EqI(question, "ReadyForTransitionE"))
                return bHub9CeremonyFlag && managerStatus.GetStatusItem(typeof(StatusGroupPolyIngr), typeof(StatusItemBoomslang)).nCount > 0
                    && managerStatus.GetStatusItem(typeof(StatusGroupPolyIngr), typeof(StatusItemBicorn)).nCount > 0;
            if (EqI(question, "IsGryffindorAhead") || EqI(question, "IsSlytherinAhead") || EqI(question, "IsHufflepuffAhead") || EqI(question, "IsRavenclawAhead"))
                return managerStatus.GetStatusGroup(typeof(StatusGroupHousePoints)).CutQuestion(question);
            return base.CutQuestion(question);
        }

        /// <summary>
        /// hgame.harry.CutCommand: Capture (not when dead: characters told, captured, HUD cut-scene mode, stateCutIdle),
        /// Release (HUD back, controllers dropped, PlayerWalking, default rotation rate), ChangeGameState, Hide/ShowWeapon;
        /// the ceremony flag, potion ingredients to Hermione, RunCredits (the host book), house points; else Pawn's.
        /// </summary>
        public override bool Global_CutCommand(string Command, string cue, bool bFastFlag)
        {
            string c = ParseDelimitedString(Command, " ", 1, false);
            if (EqI(c, "Capture"))
            {
                if (HarryIsDead()) return false;
                foreach (var ch in AllActors<Characters>()) ch.OnHarryCaptured();
                bIsCaptured = true;
                myHUD?.StartCutScene();
                SendPlayerCaptureMessages(true);
                GotoState("stateCutIdle");
                // Not the original (co-op, owner 2026-11-12): partners hidden at the capture tick (World.CoopSync).
                if (PlayerIndex == 0) XLevel?.CoopSync();
                return true;
            }
            if (EqI(c, "Release"))
            {
                myHUD?.EndCutScene();
                DestroyControllers();
                SendPlayerCaptureMessages(false);
                bIsCaptured = false;
                GotoState("PlayerWalking");
                RotationRate = DefaultRotationRate;
                // Not the original (co-op, owner 2026-11-12): partners placed beside Harry at the release tick.
                if (PlayerIndex == 0) XLevel?.CoopSync();
                return true;
            }
            if (EqI(c, "ChangeGameState"))
            {
                string gs = ParseDelimitedString(Command, " ", 2, false);
                if (!SetGameState(gs))
                {
                    CutErrorString = "GameState " + gs + " is not a valid GameState in the master list";
                    CutCue(cue);
                    return false;
                }
                CutCue(cue);
                return true;
            }
            if (EqI(c, "HideWeapon") || EqI(c, "ShowWeapon"))
            {
                if (Weapon != null) Weapon.bHidden = EqI(c, "HideWeapon");   // Accessed None without a wand (H2.3)
                CutCue(cue);
                return true;
            }
            if (EqI(c, "ResetLevel")) return CutCommand_ResetLevel(Command, cue);   // Sneak.cs (H2.8)
            if (EqI(c, "ToggleUseSword")) { ToggleUseSword(); CutCue(cue); return true; }   // H2.10 (Basilisk.cs)
            if (EqI(c, "SetHub9CeremonyFlag")) { bHub9CeremonyFlag = true; CutCue(cue); return true; }
            if (EqI(c, "GiveHermioneBicorn")) { managerStatus.AddBicorn(-1); CutCue(cue); return true; }
            if (EqI(c, "GiveHermioneBoomslang")) { managerStatus.AddBoomslang(-1); CutCue(cue); return true; }
            if (EqI(c, "RunCredits"))
            {
                // HPConsole(Player.Console).menuBook.RunTheCredits(): the book on the credits page — the host's front end
                // takes the request (Hp2MenuRequests "CREDITS"; a host without a book drops it). The original's menuBook is
                // never None in the game, so the cue always follows.
                Hp2MenuRequests.Request(XLevel, "CREDITS");
                CutCue(cue);
                return true;
            }
            if (EqI(c, "PutGryffInLead"))
            {
                ((StatusGroupHousePoints)managerStatus.GetStatusGroup(typeof(StatusGroupHousePoints))).PutGryffInLead();
                CutCue(cue);
                return true;
            }
            if (EqI(c, "AddHPointsG"))
            {
                managerStatus.AddHPointsG(ToInt(ParseDelimitedString(Command, " ", 2, false)));
                CutCue(cue);
                return true;
            }
            return base.Global_CutCommand(Command, cue, bFastFlag);
        }

        /// <summary>
        /// hgame.harry.ClientPlaySound: the volume level picks how many of the four slots (None, Interface, Misc, Talk) of
        /// the view target (or self) play the sound at volume 16: with 3D sound 1 (0 for announcer-controlled sounds with
        /// AnnouncerVolume 0), else AnnouncerVolume for announcer-controlled sounds, else all 4. b3DSound is the ini's
        /// AudioDevice Use3dHardware (Default.ini: False; the ini read of PostBeginPlay is not made here, so it keeps its
        /// default False); AnnouncerVolume is a globalconfig with no ini entry (0).
        /// </summary>
        public override void ClientPlaySound(ObjRef ASound, bool bInterrupt = false, bool bVolumeControl = false)
        {
            int Volume;
            if (b3DSound) Volume = bVolumeControl && AnnouncerVolume == 0 ? 0 : 1;
            else if (bVolumeControl) Volume = AnnouncerVolume;
            else Volume = 4;
            LastPlaySound = Level.TimeSeconds;
            Actor SoundPlayer = ViewTarget != null ? ViewTarget : this;
            if (Volume == 0) return;
            SoundPlayer.PlaySound(ASound, SoundSlot.None, 16f, bInterrupt);
            if (Volume == 1) return;
            SoundPlayer.PlaySound(ASound, SoundSlot.Interface, 16f, bInterrupt);
            if (Volume == 2) return;
            SoundPlayer.PlaySound(ASound, SoundSlot.Misc, 16f, bInterrupt);
            if (Volume == 3) return;
            SoundPlayer.PlaySound(ASound, SoundSlot.Talk, 16f, bInterrupt);
        }

        /// <summary>The class default RotationRate (<c>Default.RotationRate</c>), captured at construction.</summary>
        [NonSnapshot] Rotator _defaultRotationRate;
        bool _hasDefaultRotationRate;
        Rotator DefaultRotationRate => _hasDefaultRotationRate ? _defaultRotationRate : RotationRate;
        partial void OnConstructed() { SightRadius = 2500f; /* Engine.Pawn.default.SightRadius (H2.12, QuidditchHud.cs) */ _defaultRotationRate = RotationRate; _hasDefaultRotationRate = true; _defaultBaseEyeHeight = BaseEyeHeight; _defaultBaseEyeHeightSet = true; }

        /// <summary>hgame.harry.SetGameState: Engine's; from GState 180 on the silver cards go to the vendors (H2.4).</summary>
        public override bool SetGameState(string NewGameState)
        {
            bool ret = base.SetGameState(NewGameState);
            if (ret && ConvertGameStateToNumber() >= 180) ((StatusGroupWizardCards)managerStatus.GetStatusGroup(typeof(StatusGroupWizardCards))).AssignAllSilverToVendors();
            return ret;
        }

        /// <summary>hgame.harry.SendPlayerCaptureMessages: the first capture / last release tells every HPawn.</summary>
        public virtual void SendPlayerCaptureMessages(bool bCapture)
        {
            if (bCapture)
            {
                ++nPlayerCaptureCount;
                if (nPlayerCaptureCount == 1)
                    foreach (var p in AllActors<HPawn>()) { foreachActor = p; p.PlayerCutCapture(); }
            }
            else
            {
                --nPlayerCaptureCount;
                if (nPlayerCaptureCount <= 0)
                {
                    nPlayerCaptureCount = 0;
                    foreach (var p in AllActors<HPawn>()) { foreachActor = p; p.PlayerCutRelease(); }
                }
            }
        }

        /// <summary>hgame.harry.MoveWhileCasting.</summary>
        public override bool MoveWhileCasting() => bAltFire == 0 ? true : bMoveWhileCasting;

        /// <summary>hgame.harry.PlayerIsAiming.</summary>
        public override bool PlayerIsAiming() => bIsAiming;

        /// <summary>hgame.harry.TurnWhileStrafingMult (0 unless the Basilisk boss, H2.7).</summary>
        public override float TurnWhileStrafingMult() => 0f;

        // ---- input ----

        /// <summary>Input exec state: the skip key (harry input byte bSkipCutScene) from the frame (port seam, see
        /// <see cref="ExecSkipCutScene"/>).</summary>
        public override void ReadInput(float DeltaSeconds)
        {
            base.ReadInput(DeltaSeconds);
            if (DeltaSeconds == -1f || XLevel == null) return;
            var f = XLevel.GetInput(PlayerIndex);
            bSkipCutScene = (byte)((f.ExecCustom & ExecSkipCutScene) != 0 ? 1 : 0);
            // DefUser.ini Q (and Space) = Button bDrinkWiggenwell (H2.9)
            bDrinkWiggenwell = (byte)((f.ExecCustom & InputFrame.ExecDrinkPotion) != 0 ? 1 : 0);
            // DefUser.ini 1/2/3 = Button bDuelRictusempra/bDuelMimblewimble/bDuelExpelliarmus, Space/RightMouse = Button
            // bDuelCycleSpell (H2.9 duels)
            bDuelRictusempra = (byte)((f.ExecCustom & InputFrame.ExecDuelRictusempra) != 0 ? 1 : 0);
            bDuelMimblewimble = (byte)((f.ExecCustom & InputFrame.ExecDuelMimblewimble) != 0 ? 1 : 0);
            bDuelExpelliarmus = (byte)((f.ExecCustom & InputFrame.ExecDuelExpelliarmus) != 0 ? 1 : 0);
            bDuelCycleSpell = (byte)((f.ExecCustom & InputFrame.ExecDuelCycleSpell) != 0 ? 1 : 0);
            ModernReadInput(f, DeltaSeconds);   // Not the original (modern controls, L17)
            // DefUser.ini: LeftMouse=AltFire | Button bBroomAction | Button bVendorReply (held, as bAltFire).
            bVendorReply = bAltFire;
            ReadSpellLessonButtons(f);
            // Bound exec commands (UInput, Engine.dll!0xa5880): Fire / AltFire on the key's press edge, before PlayerTick
            // (HP.Sim's PlayerPawn only dispatches Jump; as HP1's baseHarry.ReadInput).
            if (f.ExecFire) Fire(0f);
            if (f.ExecAltFire) AltFire(0f);
        }

        /// <summary>
        /// hgame.harry.PlayerInput: Engine's, then in cut-scene mode the skip key starts the fast-forward
        /// (HPConsole.StartFastForward); the potion key (bDrinkWiggenwell) drinks while walking; duel/map keys are later chunks.
        /// </summary>
        public override void Global_PlayerInput(float DeltaTime)
        {
            if (bInDuelingMode) bStrafe = 1;
            base.Global_PlayerInput(DeltaTime);
            if (Hud != null && Hud.bCutSceneMode)
            {
                if (bSkipCutScene == 1) HPConsole.StartFastForward(this);
            }
            else if (bInDuelingMode)
            {
                if (!(Wand != null && Wand.ChargingLevel() > 0f)) HandleDuelPlayerInput();
            }
            else
            {
                // (the casting/map-key part of this branch is presentation or not ported)
                if (bDrinkWiggenwell == 1 && IsInState("PlayerWalking") && ((Physics == EPhysics.PHYS_Walking && !(this is BroomHarry)) || this is BroomHarry))
                    DoDrinkWiggenwell();
            }
            CurrVendorManager?.PlayerInput(DeltaTime);
        }

        /// <summary>
        /// hgame.harry.PlayerTick (global): timers, footsteps on the walk/run anim frames, view rotation from the camera.
        /// </summary>
        public override void Global_PlayerTick(float dtime)
        {
            if (fTimeAfterShield > 0f) fTimeAfterShield -= dtime;
            if (bInDuelingMode && fTimeAfterShield <= 0f && Wand?.fxChargeParticles is HPParticle.Exep_Shield)
                Wand.StartGlowingWand(DuelSpells[CurrentDuelSpell]);
            if (fTimeAfterHit > 0f) fTimeAfterHit -= dtime;
            fTimeSinceLastAcidHit += dtime;
            if (CurrentAnimHasFootStepSounds())
            {
                if (AnimSequence != "run")
                {
                    if ((AnimFrame >= 0.5f && LastAnimFrame < 0.5f) || AnimFrame < LastAnimFrame) PlayFootStep();
                }
                else if (AnimFrame < LastAnimFrame || (AnimFrame >= 0.25f && LastAnimFrame < 0.25f) || (AnimFrame >= 0.5f && LastAnimFrame < 0.5f) || (AnimFrame >= 0.75f && LastAnimFrame < 0.75f))
                    PlayFootStep();
            }
            LastAnimFrame = AnimFrame;
            if (ViewTarget is BaseCam vc) ViewRotation = vc.rCurrRotation;   // Accessed None reads a zero rotator
            else ViewRotation = Rotator.Zero;
            ViewShake(dtime);
            if (ViewTarget is BaseCam vc2) vc2.rExtraRotation = ViewRotation - vc2.rCurrRotation;
            bDisplayedFirstErrorMessages = true;
        }


        /// <summary>hgame.harry.CurrentAnimHasFootStepSounds.</summary>
        public virtual bool CurrentAnimHasFootStepSounds()
        {
            switch (AnimSequence.ToString().ToLowerInvariant())
            {
                case "run": case "runback": case "strafeleft": case "straferight": case "walk": case "ectowalk": case "ectowalkback":
                case "ectostraferight": case "ectostrafeleft": case "swordrun": case "swordrunback": case "swordstraferight":
                case "swordstrafeleft": case "duel_run": case "duel_runback": case "duel_strafe_right": case "duel_strafe_left":
                    return true;
                default: return false;
            }
        }

        /// <summary>hgame.harry.ViewFlash: a forced black screen (cut-scene skip) clears the flash.</summary>
        public override void ViewFlash(float DeltaTime)
        {
            if (bForceBlackScreen)
            {
                FlashFog = default;
                return;
            }
            base.ViewFlash(DeltaTime);
        }

        /// <summary>hgame.harry.PlayerCalcView: the view target's location/rotation (presentation).</summary>
        public virtual void PlayerCalcView(ref Actor ViewActor, ref Vector CameraLocation, ref Rotator CameraRotation)
        {
            if (ViewTarget != null)
            {
                ViewActor = ViewTarget;
                CameraLocation = ViewTarget.Location;
                CameraRotation = ViewTarget.Rotation;
            }
        }

        public override void Global_Timer() { if (iSleepyAnimTimer > 0) Unported.Call("hgame.harry.SleepyAnimTimerSub"); }

        // ---- movement ----

        /// <summary>hgame.harry.PreSetMovement.</summary>
        public override void PreSetMovement()
        {
            bCanJump = true; bCanWalk = true; bCanSwim = true; bCanFly = false; bCanOpenDoors = true; bCanDoSpecial = true;
        }

        /// <summary>hgame.harry.Landed (event, global): back to run speed.</summary>
        public override void Global_Landed(Vector HitNormal) => GroundSpeed = GroundRunSpeed;

        /// <summary>hgame.harry.Falling: horizontal speed capped to the jump speed.</summary>
        public override void Global_Falling()
        {
            float S = VSize2D(Velocity);
            if (S > GroundJumpSpeed) Velocity *= GroundJumpSpeed / S;
            GroundSpeed = GroundJumpSpeed;
        }

        /// <summary>
        /// hgame.harry.DoJump: not while stationary/duelling/corralled; ecto/sleepy jumps are later chunks; walking → jump
        /// anim (Jump2 when moving), horizontal speed capped to GroundJumpSpeed, Velocity.Z = 0.2·Vz + JumpZ (+ base
        /// velocity), falling.
        /// </summary>
        public override void Global_DoJump(float F)
        {
            if (bKeepStationary || bInDuelingMode || bCorraledByMover) return;
            if (iEctoRefCount > 0 || iSleepyAnimTimer > 0) { Unported.Call("hgame.harry.DoJump(ecto/sleepy)"); return; }
            if (Physics != EPhysics.PHYS_Walking) return;
            PlayJumpEmoteSound();
            MountDelta = Location;
            var anims = HarryAnims[(int)HarryAnimSet];
            PlayAnim(VSize2D(Velocity) > 0f ? anims.Jump2 : anims.Jump, 1f, 0.1f, HarryAnimType);
            float S = VSize2D(Velocity);
            if (S > GroundJumpSpeed) Velocity *= GroundJumpSpeed / S;
            GroundSpeed = GroundJumpSpeed;
            float TmpJumpZ = JumpZ;
            Velocity.Z = Velocity.Z * 0.2f + TmpJumpZ;
            if (Base != Level && Base != null) Velocity += Base.Velocity;
            SetPhysics(EPhysics.PHYS_Falling);
        }

        // hgame.harry.PlayJumpEmoteSound: RandomSounds.cs (L6).

        /// <summary>hgame.harry.Mount: drop what is carried, climb to the ledge (state Mounting).</summary>
        public override void Global_Mount(Vector Delta)
        {
            if (CarryingActor != null) Unported.Call("hgame.harry.DropCarryingActor");
            Destination = Location + Delta;
            MountBase = Base;
            GotoState("Mounting");
        }

        // ---- animation ----

        public override void Global_PlayTurning() => PlayAnim(HarryAnims[(int)HarryAnimSet].StrafeLeft, 1f, -1f, HarryAnimType);

        /// <summary>hgame.harry.TweenToRunning: run, back-run or strafe anim by the acceleration direction.</summary>
        public override void Global_TweenToRunning(float TweenTime)
        {
            BaseEyeHeight = DefaultBaseEyeHeight;
            if (!PlayHarryMovementAnims()) return;
            GetAxes(Rotation, out var X, out var Y, out _);
            var Dir = Normal(Acceleration);
            var a = HarryAnims[(int)HarryAnimSet];
            if (Dot(Dir, X) < 0.75f && !Dir.IsZero())
            {
                if (Dot(Dir, X) < -0.75f) { LoopAnim(a.WalkBack, 0.9f, TweenTime, 0f, HarryAnimType); bMovingBackwards = true; }
                else if (Dot(Dir, Y) > 0f) LoopAnim(a.StrafeRight, 0.9f, TweenTime, 0f, HarryAnimType);
                else LoopAnim(a.StrafeLeft, 0.9f, TweenTime, 0f, HarryAnimType);
            }
            else
            {
                LoopAnim(a.run, 0.9f, TweenTime, 0f, HarryAnimType);
                bMovingBackwards = false;
            }
        }

        public override void Global_PlayRunning() => TweenToRunning(0f);
        public override void Global_PlayInAir() => LoopAnim(AnimFalling, 1f, 0.4f, 0f, HarryAnimType);
        public override void Global_PlayDuck() { BaseEyeHeight = 0f; TweenAnim("SneakF", 0.25f); }
        public override void Global_PlayCrawling() { BaseEyeHeight = 0f; LoopAnim("SneakF"); }

        public virtual void PlayIdle()
        {
            if (Mesh.IsNone) return;
            CurrIdleAnimName = GetCurrIdleAnimName();
            LoopAnim(CurrIdleAnimName, 0.8f, 0.25f, 0f, HarryAnimType);
        }

        /// <summary>hgame.harry.PlayWaiting: idle anims, now and then a fidget (FRand draws as the original).</summary>
        public override void Global_PlayWaiting()
        {
            if (Mesh.IsNone) return;
            WaitingCount++;
            if (WaitingCount < 3)
            {
                CurrIdleAnimName = GetCurrIdleAnimName();
                LoopAnim(CurrIdleAnimName, 0.4f + 0.4f * FRand(), 0.25f, 0f, HarryAnimType);
                return;
            }
            if (FRand() < 0.5f)
            {
                CurrIdleAnimName = GetCurrIdleAnimName();
                LoopAnim(CurrIdleAnimName, 0.4f + 0.4f * FRand(), 0.25f, 0f, HarryAnimType);
            }
            else
            {
                WaitingCount = 0;
                CurrFidgetAnimName = GetCurrFidgetAnimName();
                if (bVeryAfraid) PlayAnim("look_frantic", 1.0f, 0.2f, HarryAnimType);
                else PlayAnim(CurrFidgetAnimName, 0.5f + 0.5f * FRand(), 0.3f, HarryAnimType);
            }
        }

        /// <summary>hgame.harry.TweenToWaiting: an idle anim unless a fidget or look_frantic is playing.</summary>
        public override void Global_TweenToWaiting(float TweenTime)
        {
            if (!PlayHarryMovementAnims()) return;
            if (PlayingFidgetAnimation(AnimSequence)) return;
            if (AnimSequence == "look_frantic") return;
            CurrIdleAnimName = GetCurrIdleAnimName();
            LoopAnim(CurrIdleAnimName, 1f, TweenTime, 0f, HarryAnimType);
        }

        public virtual bool PlayingIdleAnimation(Name animseqname)
        {
            for (int i = 1; i <= 16; i++) if (StringToAnimName("idle_" + i) == animseqname) return true;
            return false;
        }

        public virtual bool PlayingFidgetAnimation(Name animseqname)
        {
            for (int i = 1; i <= 16; i++) if (StringToAnimName("fidget_" + i) == animseqname) return true;
            return false;
        }

        /// <summary>hgame.harry.MyGetAnimGroup: 'Waiting' for idle/fidget/look_frantic, else None.</summary>
        public virtual Name MyGetAnimGroup(Name animseqname)
        {
            if (PlayingIdleAnimation(animseqname) || PlayingFidgetAnimation(animseqname) || AnimSequence == "look_frantic") return "Waiting";
            return Name.None;
        }

        /// <summary>hgame.harry.GetCurrIdleAnimName: a random idle_N (one Rand draw) of the main set.</summary>
        public virtual Name GetCurrIdleAnimName()
        {
            if (bInDuelingMode) IdleNums = 0;
            if (IdleNums == 0) return HarryAnims[(int)HarryAnimSet].Idle;
            if (HarryAnimSet == enumHarryAnimSet.HARRY_ANIM_SET_SLEEPY || HarryAnimSet == enumHarryAnimSet.HARRY_ANIM_SET_SWORD) return HarryAnims[(int)HarryAnimSet].Idle;
            return StringToAnimName("idle_" + (1 + Rand(IdleNums)));
        }

        /// <summary>hgame.harry.GetCurrFidgetAnimName.</summary>
        public virtual Name GetCurrFidgetAnimName()
        {
            if (bInDuelingMode) FidgetNums = 0;
            if (FidgetNums == 0) return GetCurrIdleAnimName();
            return StringToAnimName("fidget_" + (1 + Rand(FidgetNums)));
        }

        /// <summary>The class default BaseEyeHeight (<c>Default.BaseEyeHeight</c>).</summary>
        float DefaultBaseEyeHeight => _defaultBaseEyeHeightSet ? _defaultBaseEyeHeight : BaseEyeHeight;
        [NonSnapshot] float _defaultBaseEyeHeight;
        [NonSnapshot] bool _defaultBaseEyeHeightSet;

        // ---- states ----

        /// <summary>state hgame.harry.stateCutIdle: stand still in an idle anim while captured.</summary>
        public partial class stateCutIdle
        {
            public override void BeginState(Actor a)
            {
                var self = (harry)a;
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
                self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                self.LoopAnim(self.CurrIdleAnimName, 1.0f, 0.2f);
            }
        }

        /// <summary>state hgame.harry.PlayerWalking (H2.2 part; the Director hooks: H2.12).</summary>
        public new partial class PlayerWalking
        {
            public override void Touch(Actor a, Actor Other)
            {
                ((harry)a).Director?.OnTouchEvent((harry)a, Other);
                a.Global_Touch(Other);
            }

            public override void UnTouch(Actor a, Actor Other)
            {
                ((harry)a).Director?.OnUnTouchEvent((harry)a, Other);
                a.Global_UnTouch(Other);
            }

            public override void Bump(Actor a, Actor Other)
            {
                ((harry)a).Director?.OnBumpEvent((harry)a, Other);
                a.Global_Bump(Other);
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                ((harry)a).Director?.OnHitEvent((harry)a);
                a.Global_HitWall(HitNormal, Wall);
            }

            public override void TakeDamage(Actor a, int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType)
            {
                ((harry)a).Director?.OnTakeDamage((harry)a, Damage, EventInstigator, DamageType);
                a.Global_TakeDamage(Damage, EventInstigator, HitLocation, Momentum, DamageType);
            }

            public override void ZoneChange(Actor a, ZoneInfo NewZone)
            {
                if (NewZone != null && NewZone.bWaterZone)
                {
                    a.SetPhysics(EPhysics.PHYS_Swimming);
                    a.GotoState("PlayerSwimming");
                }
            }

            /// <summary>hgame.harry.PlayerWalking.AnimEnd: pick waiting/walking/running/in-air animations.</summary>
            public override void AnimEnd(Actor a)
            {
                var self = (harry)a;
                self.bAnimTransition = false;
                self.bJustFired = false;
                self.bJustAltFired = false;
                if (self.Physics == EPhysics.PHYS_Walking)
                {
                    var group = self.MyGetAnimGroup(self.AnimSequence);
                    if (self.Velocity.X * self.Velocity.X + self.Velocity.Y * self.Velocity.Y < 1000f)
                    {
                        if (group == "Waiting") self.PlayWaiting();
                        else { self.bAnimTransition = true; self.TweenToWaiting(0.4f); }
                    }
                    else if (self.bIsWalking)
                    {
                        if (group == "Waiting" || group == "Landing") { self.TweenToWalking(0.4f); self.bAnimTransition = true; }
                        else self.PlayWalking();
                    }
                    else if (group == "Waiting" || group == "Landing") { self.bAnimTransition = true; self.TweenToRunning(0.4f); }
                    else self.PlayRunning();
                }
                else self.PlayInAir();
            }

            /// <summary>hgame.harry.PlayerWalking.StartAiming (Spells.cs).</summary>
            public override void StartAiming(harry self, bool in_bHarryUsingSword) => self.PlayerWalkingStartAiming(in_bHarryUsingSword);

            /// <summary>hgame.harry.PlayerWalking.Landed: Pawn landing, land anim, fall damage over 512 uu (the damage handling
            /// itself, sounds and spongify pads are later chunks).</summary>
            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (harry)a;
                self.Global_Landed(HitNormal);
                self.PlayLandedSound();
                if (!self.bHidden) self.PlayLandedEmoteSound();   // L18 (owner feedback 2026-11-14: the gasp was missing)
                self.PlayAnim(self.HarryAnims[(int)self.HarryAnimSet].Land, 1f, 0.1f, self.HarryAnimType);
                // H2.7: an enabled Spongify pad he lands on is bounced from in PlayerTick; a spongify fall ends the long
                // spell sight (SpellCursor LOS 1024 while on a pad).
                if (!self.bExtendedTargetting && self.AnimFalling == self.SpongifyFallAnim) self.SpellCursor?.SetLOSDistance(0f);
                for (int i = 0; i < 4; i++)
                    if (self.Touching[i] is SpongifyPad pad && pad.IsEnabled())
                    {
                        self.HitSpongifyPad = pad;
                        if (!self.bExtendedTargetting) self.SpellCursor?.SetLOSDistance(1024f);
                    }
                self.StopSpongifyEffects();
                if (self.AnimFalling != self.SpongifyFallAnim && self.HitSpongifyPad == null && !self.bNoFallingDamage && self.NoFallingDamageTimer == 0f)
                {
                    float fall = self.fHighestZ - self.Location.Z;
                    if (fall > 512f)
                    {
                        int dmg = fall < 512f + 32f ? 20 : fall < 512f + 64f ? 30 : fall < 512f + 256f ? 50 : fall < 512f + 512f ? 100 : fall < 512f + 1024f ? 200 : 99999;
                        self.TakeDamage(dmg, self, self.Location, Vector.Zero, "Falling");
                    }
                }
                self.AnimFalling = self.HarryAnims[(int)self.HarryAnimSet].Fall;
                self.fHighestZ = -999999f; // hgame.harry.default.fHighestZ
                if (self.Fatness > 200) Unported.Call("hgame.harry.PlayerWalking.Landed(fat)");
            }

            /// <summary>hgame.harry.PlayerWalking.PlayerTick: global tick, level pitch, death check, falling, PlayerMove,
            /// carried actor, the camera's yaw as desired yaw.</summary>
            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (harry)p;
                if (self.PlayerIndex > 0 && (self.Level?.PlayerHarryActor as harry)?.BossTarget is Basilisk basilisk)
                    basilisk.JoinSwordFight(self);
                self.ModernBossCamera();   // Not the original (L69): no-op unless a modern boss fight
                self.Global_PlayerTick(DeltaTime);
                if (self.Physics == EPhysics.PHYS_Walking) self.DesiredRotation.Pitch = 0;
                // Not the original (experimental PvP, H2.11): the loser of a PvP duel does not die (the duel's end restores his health).
                if (self.HarryIsDead() && !self.IsInState("stateDead") && self.PvpRival == null)
                {
                    self.KillHarry(true);
                    return;
                }
                for (int i = 0; i < 2; i++)   // the original repeats this block
                    if (self.NoFallingDamageTimer > 0f)
                    {
                        self.NoFallingDamageTimer -= DeltaTime;
                        if (self.NoFallingDamageTimer < 0f) self.NoFallingDamageTimer = 0f;
                    }
                self.PlayerTickAiming();
                self.ProcessFalling(DeltaTime);
                self.PlayerMove(DeltaTime);
                if (self.CarryingActor != null)
                {
                    // Not the original (timing): WeaponLoc/WeaponRot are set while the engine draws the previous frame;
                    // here they are computed when read (H2.8: they were stale, and the held gnome jumped to them).
                    self.UpdateHandCoords();
                    self.CarryingActor.SetLocation(self.WeaponLoc);
                    self.CarryingActor.SetRotation(self.WeaponRot);
                }
                if (self.HitSpongifyPad != null && self.HitSpongifyPad.IsEnabled())
                {
                    // H2.7: hgame.harry.PlayerWalking.PlayerTick — jump, the pad sets the launch velocity, the spongify
                    // fall anim, camera pitched down.
                    self.DoJump(0f);
                    self.HitSpongifyPad.OnBounce(self);
                    self.AnimFalling = self.SpongifyFallAnim;
                    self.PlayInAir();
                    self.Cam?.SetPitch(-8000f);
                    self.HitSpongifyPad = null;
                    self.CreateSpongifyEffects();
                }
                if (self.Cam != null && self.Cam.IsInState("StateStandardCam")) self.DesiredRotation.Yaw = self.Cam.Rotation.Yaw & 65535;
                self.ModernAfterPlayerTick();   // Not the original (modern controls, L17): no-op with the scheme off
            }

            /// <summary>hgame.harry.PlayerWalking.ProcessFalling: highest point and time in the air.</summary>
            public override void ProcessFalling(harry self, float DeltaTime)
            {
                if (self.Physics == EPhysics.PHYS_Falling)
                {
                    if (self.eLastPhysState != EPhysics.PHYS_Falling)
                    {
                        self.fFallingZ = self.Location.Z;
                        self.fHighestZ = self.Location.Z;
                    }
                    else if (self.fHighestZ < self.Location.Z) self.fHighestZ = self.Location.Z;
                    float last = self.fTimeInAir;
                    self.fTimeInAir += DeltaTime;
                    if (!self.bPlayedFallSound && self.fTimeInAir > 1.5f)
                    {
                        self.bPlayedFallSound = true;
                        if (self.AnimFalling != self.SpongifyFallAnim) self.PlayFallDeepEmoteSound();
                    }
                    if (last <= 0.35f && self.fTimeInAir > 0.35f) self.PlayInAir();
                }
                else
                {
                    self.bPlayedFallSound = false;
                    self.fTimeInAir = 0f;
                }
                self.eLastPhysState = self.Physics;
            }

            public override void JumpOffPawn(harry self)
            {
                self.fTimeInAir = 0f;
                Unported.Call("Engine.Pawn.JumpOffPawn");
            }

            /// <summary>hgame.harry.PlayerWalking.PlayerMove: scale the axes (forward/strafe 0.08, turn 0.24), lock-outs,
            /// acceleration along Harry's axes (screen-relative and locked-on variants), ProcessMove.</summary>
            public override void PlayerMove(PlayerPawn p, float DeltaTime)
            {
                var self = (harry)p;
                if (self.bReverseInput)
                {
                    self.aForward = Abs(self.aForward * 2f);
                    self.aTurn = -self.aTurn;
                    self.aStrafe = -self.aStrafe;
                }
                self.aForward *= 0.08f;
                if (self.Physics == EPhysics.PHYS_Falling || self.bLockedOnTarget || self.bFixedFaceDirection)
                {
                    self.aStrafe *= 0.08f;
                    self.aTurn = 0f;
                }
                else
                {
                    self.aStrafe *= 0.08f;
                    self.aTurn *= 0.24f;
                }
                self.aLookUp *= 0f;
                self.aSideMove *= 0.1f;
                if (self.Adv1TutManager != null)   // H2.10: the Adv1Willow movement tutorial (Adv1TutManager)
                {
                    if (self.aForward > 0f) self.Adv1TutManager.ForwardPushed();
                    if (self.aForward < 0f) self.Adv1TutManager.BackwardPushed();
                    if (self.aStrafe < 0f) self.Adv1TutManager.StrafeLeftPushed();
                    if (self.aStrafe > 0f) self.Adv1TutManager.StrafeRightPushed();
                }
                if (self.bKeepStationary) { self.aForward = 0f; self.aStrafe = 0f; }
                if ((self.bLockOutForward && self.aForward > 0f) || (self.bLockOutBackward && self.aForward < 0f)) self.aForward = 0f;
                if ((self.bLockOutStrafeLeft && self.aStrafe < 0f) || (self.bLockOutStrafeRight && self.aStrafe > 0f)) self.aStrafe = 0f;
                Vector NewAccel;
                // Not the original (L69): a modern boss fight moves as elsewhere (ModernBossMove), with the arena kept.
                if ((self.bLockedOnTarget || self.bFixedFaceDirection) && !self.ModernBossMove) NewAccel = self.ProcessAccel();
                else
                {
                    GetAxes(self.Rotation, out var X, out var Y, out _);
                    if (self.bScreenRelativeMovement && self.Cam != null)
                    {
                        GetAxes(self.Cam.Rotation, out X, out Y, out _);
                        NewAccel = X * self.aForward + Y * self.aSideMove;
                        if (!NewAccel.IsZero()) self.ScreenRelativeMovementYaw = NewAccel.Rotation().Yaw;
                    }
                    else
                    {
                        NewAccel = X * self.aForward + Y * self.aStrafe;
                        if (self.bInDuelingMode) NewAccel *= 1000000f;
                    }
                    if (self.ModernBossMove) NewAccel = self.ModernBossAccel(NewAccel);
                }
                if (self.bHarryUsingSword && self.Weapon is baseWand sw) self.GroundSpeed = self.GroundRunSpeed * (1.0f - 0.9f * sw.ChargingLevel());   // the sword's charge slows Harry (H2.10)
                self.bHarryMovingNotAiming = self.aForward != 0f && !self.bIsAiming;
                NewAccel.Z = 0f;
                var OldRotation = self.Rotation;
                self.ProcessMove(DeltaTime, NewAccel, EDodgeDir.DODGE_None, OldRotation - self.Rotation);
                if (self.Cam != null && self.Cam.IsInState("StateStandardCam"))
                {
                    self.DesiredRotation.Yaw = self.Cam.Rotation.Yaw & 65535;
                    if (self.bHarryMovingNotAiming && self.bAutoCenterCamera && !self.bInDuelingMode && self.AnimFalling != self.SpongifyFallAnim)
                        self.Cam.SetPitch(-1500f);
                }
            }

            /// <summary>hgame.harry.PlayerWalking.ProcessMove: set the acceleration; a pressed jump jumps; walking → run or
            /// idle transition animations.</summary>
            public override void ProcessMove(PlayerPawn p, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
            {
                var self = (harry)p;
                self.Acceleration = NewAccel;
                self.bIsTurning = Abs(DeltaRot.Yaw / DeltaTime) > 5000f;
                if (self.bJustAltFired || self.bJustFired) { self.Velocity = Vector.Zero; return; }
                if (self.bPressedJump)
                {
                    self.DoJump();
                    self.bPressedJump = false;
                }
                if (self.Physics == EPhysics.PHYS_Walking)
                {
                    float Speed = VSize2D(self.Velocity);
                    var land = self.HarryAnims[(int)self.HarryAnimSet].Land;
                    if ((!self.bAnimTransition || self.AnimFrame > 0f) && !(self.AnimSequence == land && (Speed < 5f || VSize2D(self.Acceleration) == 0f)))
                    {
                        if (Speed > 5f) self.fTimeWalking += DeltaTime;
                        else self.fTimeWalking = 0f;
                        self.bAnimTransition = true;
                        if (!self.Acceleration.IsZero() && Speed > 1f) self.TweenToRunning(0.4f);
                        else self.TweenToWaiting(0.4f);
                    }
                }
            }

            public override void BeginState(Actor a)
            {
                var self = (harry)a;
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
                self.bIsTurning = false;
                self.bPressedJump = false;
                if (self.Physics != EPhysics.PHYS_Falling) self.SetPhysics(EPhysics.PHYS_Walking);
                if (!self.IsAnimating()) self.PlayWaiting();
                self.Cam = self.CameraFor();   // the first BaseCam (co-op partners: their own, Coop.cs)
            }

            public override void EndState(Actor a)
            {
                var self = (harry)a;
                self.WalkBob = Vector.Zero;
                self.bIsCrouching = false;
                self.StopAiming();   // the channel back to stateIdle (cancels a knock-back), casting off
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
                self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                self.LoopAnim(self.CurrIdleAnimName, 1f, 0.4f, 0f, self.HarryAnimType);
            }
        }

        // hgame.harry.PlayLandedSound: RandomSounds.cs (L6).


        /// <summary>
        /// hgame.harry.ProcessAccel: face the target (UpdateRotationToTarget); axes toward the boss's movement centre (or
        /// Harry's); locked onto a rail boss (Ch2Skurge's Peeves, L38) forward/strafe are kept inside the area v1..v4 of the
        /// rail and scaled to the largest forward input; plus the push of the boss's touch.
        /// </summary>
        public virtual Vector ProcessAccel()
        {
            if (aForward > fLargestAForward) fLargestAForward = aForward;
            UpdateRotationToTarget();
            Vector X, Y;
            if (BossTarget is baseBoss bb) GetAxes((bb.GetHarryMovementCenter() - Location).Rotation(), out X, out Y, out _);
            else GetAxes(Rotation, out X, out Y, out _);
            Vector V;
            if (bLockedOnTarget && BossTarget is BossRailMove B)
            {
                float xMag = aForward, yMag = aStrafe;
                xMag -= Abs(aStrafe) * 0.25f;
                V = X * xMag + Y * yMag;
                V = KeepPawnInsidePlane(V, B.v1, -B.n2);
                V = KeepPawnInsidePlane(V, B.v1, B.n1);
                V = KeepPawnInsidePlane(V, B.v2, B.n2);
                V = KeepPawnInsidePlane(V, B.v4, -B.n1);
                if ((V.X != 0f || V.Y != 0f) && fLargestAForward != 0f) V = Normal(V) * fLargestAForward;
            }
            else V = X * aForward + Y * aStrafe;
            V += vAdditionalAccel;
            vAdditionalAccel = Vector.Zero;
            return V;
        }

        /// <summary>state hgame.harry.Mounting: face the ledge, choose the climb animation by height, then MountFinish.</summary>
        public partial class Mounting
        {
            public override void ProcessMove(PlayerPawn self, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
                => self.Global_ProcessMove(DeltaTime, Vector.Zero, DodgeMove, DeltaRot);
            public override void Mount(Pawn self, Vector Delta) { }
            public override void AltFire(harry self, float f) { }

            public override void BeginState(Actor a)
            {
                var self = (harry)a;
                self.bFallingMount = self.Physics == EPhysics.PHYS_Falling;
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                self.SetPhysics(EPhysics.PHYS_Projectile);
                self.SetBase(self.MountBase);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                self.DesiredRotation.Yaw = (new Vector(self.Destination.X, self.Destination.Y, self.Location.Z) - self.Location).Rotation().Yaw;
                self.DesiredRotation.Pitch = 0;
                self.MountDelta = self.Destination - self.Location;
                self.MountDelta -= Normal(new Vector(self.MountDelta.X, self.MountDelta.Y, 0f)) * 30f;
                float ds = self.DrawScale;
                if (self.bFallingMount && self.MountDelta.Z >= 80f * ds)
                {
                    self.MountDelta.Z -= 82f * ds;
                    self.PlayAnim("climb96end", 1f, 0.2f, EAnimType.AT_Replace, "Move");
                    self.PlayFallingPullupEmoteSound();
                }
                else if (self.MountDelta.Z < 48f * ds)
                {
                    self.MountDelta.Z -= 32f * ds;
                    self.PlayAnim("climb32", 1.0f, -1f, EAnimType.AT_Replace, "Move");
                    self.PlayEasyPullupEmoteSound();
                }
                else if (self.MountDelta.Z < 80f * ds)
                {
                    self.MountDelta.Z -= 64f * ds;
                    self.PlayAnim("climb64", 1f, -1f, EAnimType.AT_Replace, "Move");
                    self.PlayHardPullupEmoteSound();
                }
                else
                {
                    self.MountDelta.Z -= 96f * ds;
                    self.PlayAnim("climb96start", 1f, -1f, EAnimType.AT_Replace, "Move");
                }
                self.GotoState("MountFinish");
                return Stop;
            }
        }

        /// <summary>state hgame.harry.MountFinish: rise with the climb animation (half collision), then walk.</summary>
        public partial class MountFinish
        {
            public override void ProcessMove(PlayerPawn self, float DeltaTime, Vector NewAccel, EDodgeDir DodgeMove, Rotator DeltaRot)
                => self.Global_ProcessMove(DeltaTime, Vector.Zero, DodgeMove, DeltaRot);
            public override void Mount(Pawn self, Vector Delta) { }
            public override void AltFire(harry self, float f) { }

            public override void PlayerTick(PlayerPawn p, float DeltaTime)
            {
                var self = (harry)p;
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                var V = self.MountDelta * DeltaTime * self.AnimRate;
                V = new Vector(0f, 0f, V.Z);
                self.MoveSmooth(V);   // Actor.Move (native 266): a swept move with world collision
                self.ViewRotation = self.Rotation;
            }

            public override void BeginState(Actor a)
            {
                var self = (harry)a;
                self.SetCollisionSize(self.CollisionRadius * 0.5f, self.CollisionHeight * 0.5f, self.CollisionHeight * 0.5f);
                self.PrePivot.Z -= self.CollisionHeight;
            }

            public override void EndState(Actor a)
            {
                var self = (harry)a;
                self.PrePivot.Z += self.CollisionHeight;
                self.SetCollisionSize(self.CollisionRadius * 2f, self.CollisionHeight * 2f, 0f);
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                switch (pc)
                {
                    case 0:
                        if (self.AnimSequence == "climb96start")
                        {
                            self.MountDelta *= 0.5f;
                            self.FinishAnim();
                            return 100;
                        }
                        goto case 101;
                    case 100:
                        self.PlayAnim("climb96end", 1f, -1f, EAnimType.AT_Replace, "Move");
                        self.PlayHardPullupEmoteSound();   // L18
                        goto case 101;
                    case 101:
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.SetPhysics(EPhysics.PHYS_Walking);
                        self.CurrIdleAnimName = self.GetCurrIdleAnimName();
                        self.PlayAnim(self.CurrIdleAnimName, 1.0f, 0.2f);
                        self.GotoState("PlayerWalking");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// The parts of hgame.HPConsole the simulation needs: the cut-scene fast-forward (StartFastForward / HandleFastForward).
    /// The console is not an actor in the simulation; its one flag (bFastForwarding) is derived from the cut scenes'
    /// own bFastForwarding each tick, which is what HandleFastForward polls.
    /// </summary>
    public partial class HPConsole
    {
        /// <summary>hgame.HPConsole.StartFastForward: every playing cut scene fast-forwards (if allowed).</summary>
        public static void StartFastForward(harry viewer)
        {
            if (viewer?.XLevel == null) return;
            foreach (var cut in viewer.AllActors<CutScene>()) if (cut.bFastForwarding) return;   // console bFastForwarding
            foreach (var cut in viewer.AllActors<CutScene>())
                if (cut.bPlaying) cut.FastForward();
        }
    }

    /// <summary>Hand port of hgame.HPHud's cut-scene / subtitle side (HUD drawing is presentation).</summary>
    public partial class HPHud
    {
        /// <summary>hgame.HPHud.StartCutScene: cut-scene mode while Harry is captured, else pop-up mode; borders slide in.</summary>
        public override void StartCutScene()
        {
            if (Owner is harry h && h.bIsCaptured) bCutSceneMode = true;
            else bCutPopupMode = true;
            managerCutScene?.StartCutScene();
        }

        /// <summary>hgame.HPHud.EndCutScene.</summary>
        public override void EndCutScene()
        {
            managerCutScene?.EndCutScene();
            bCutSceneMode = false;
            bCutPopupMode = false;
        }

        public override void SetSubtitleText(string Text, float duration) => managerCutScene?.SetText(Text, duration);
        public override void ClearSubtitleText() => managerCutScene?.ClearText();

        /// <summary>hgame.HPHud.IsCutSceneOrPopupInProgress.</summary>
        public virtual bool IsCutSceneOrPopupInProgress() =>
            bCutSceneMode || bCutPopupMode || (managerCutScene != null && (managerCutScene.bPopupBorderActive || managerCutScene.bBothBordersActive));

        /// <summary>hgame.HPHud.Tick.</summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (bScoreCountup)
            {
                fScoreCountTime -= DeltaTime;
                if (fScoreCountTime <= 0f) { fScoreCountTime = 0f; bScoreCountup = false; }
            }
        }

        /// <summary>hgame.HPHud.PreBeginPlay: the cut-scene manager.</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            if (managerCutScene == null) managerCutScene = Spawn<CutSceneManager>();
            for (int i = 0; i < 20; i++) propArray[i] = null;
        }

        /// <summary>state hgame.HPHud.Loading (auto): status hidden for 2 s on a level that starts with a cut scene.</summary>
        public partial class Loading
        {
            public override void BeginState(Actor a)
            {
                var self = (HPHud)a;
                foreach (var c in self.AllActors<CutScene>())
                    if (c.bLevelLoadStarts) { self.bHideStatus = true; break; }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HPHud)a;
                switch (pc)
                {
                    case 0:
                        if (!self.bHideStatus) return Stop;
                        self.Sleep(2.0f);
                        return 100;
                    case 100:
                        self.bHideStatus = false;
                        self.GotoState("Idle");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class Idle
        {
            public override void BeginState(Actor a) => ((HPHud)a).bHideStatus = false;
        }
    }

    /// <summary>hgame.baseHUD: icon message timeout.</summary>
    public partial class baseHUD
    {
        public override void Global_Tick(float fDeltaTime)
        {
            base.Global_Tick(fDeltaTime);
            if (curIconMessage.valid)
            {
                curIconMessage.duration -= fDeltaTime;
                if (curIconMessage.duration < 0f) curIconMessage.valid = false;
            }
        }
    }

    /// <summary>Hand port of hgame.CutSceneManager's data side (text, comment, timeout, border states); drawing and the
    /// slide animation per rendered frame are presentation (RenderHudItemManager).</summary>
    public partial class CutSceneManager
    {
        public virtual void StartCutScene()
        {
            if (!IsInState("SlideIn") && !IsInState("Hold")) GotoState("SlideIn");
        }

        public virtual void EndCutScene()
        {
            strCutCommentText = "";
            if (!IsInState("SlideOut") && !IsInState("Idle")) GotoState("SlideOut");
        }

        /// <summary>hgame.CutSceneManager.SetText: subtitle with an optional timeout.</summary>
        public virtual void SetText(string strSetText, float fSetTextDuration)
        {
            SetTimer(0f, false);
            strText = strSetText ?? "";
            if (fSetTextDuration > 0f) SetTimer(fSetTextDuration, false);
            StartCutScene();
        }

        public virtual void ClearText()
        {
            strText = "";
            strCutCommentText = "";
            if (Level?.PlayerHarryActor == null || !Level.PlayerHarryActor.bIsCaptured) EndCutScene();
        }

        public virtual void SetCutCommentText(string s) => strCutCommentText = s ?? "";

        public override void Global_Timer()
        {
            strText = "";
            if (Level?.PlayerHarryActor == null || !Level.PlayerHarryActor.bIsCaptured) EndCutScene();
        }

        public partial class SlideIn
        {
            /// <summary>hgame.CutSceneManager.SlideIn.BeginState: which borders (both while captured, else the pop-up one).</summary>
            public override void BeginState(Actor a)
            {
                var self = (CutSceneManager)a;
                if (self.Level?.PlayerHarryActor != null && self.Level.PlayerHarryActor.bIsCaptured) self.bBothBordersActive = true;
                else self.bPopupBorderActive = true;
                self.fCurrBorderHeight = 0f;
            }
        }

        public partial class SlideOut
        {
            public override void BeginState(Actor a) => ((CutSceneManager)a).bResetBorderHeightToMax = true;
        }
    }
}
