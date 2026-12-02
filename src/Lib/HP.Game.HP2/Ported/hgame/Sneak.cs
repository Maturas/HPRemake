using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.8 (Adv7SlythComRoom): sneaking — the Slytherin students watch for Harry once he is no longer Goyle (hgame.HChar
// "WatchForHarry": sight every second, the first and second lines, telling the others, following, searching), a bump by a
// watcher calls Snape (CutScene CallSnape, 12060SnapeCaughtYou) whose script resets the level (harry.CutCommand ResetLevel →
// every Characters' RestartPatrol); bump lines (HChar.Bump/DoBumpLine/DoingBumpLine).
// Sources: work/hp2/src/hgame/HChar.uc, hgame/HPawn.uc (FollowPatrolPoints, RestartPatrol), hgame/harry.uc
// (CutCommand_ResetLevel), Engine/Actor.uc (DeliverLocalizedDialog, in HP.Sim KwV79Cut.cs).
// Co-op (AD1 of M4: sneaking is co-op; labelled at each place): every player Harry is watched; the one seen is chased; a
// caught partner calls Snape as player 1 would — the cut scene then places the partners beside player 1 (World
// CoopRules), so the whole party restarts together. Single player: unchanged.

namespace HP.Game.HP2.hgame
{
    public partial class HChar
    {
        /// <summary>
        /// Not the original (co-op, AD1): the Harry this watcher last saw (the original only watches PlayerHarry). Null until
        /// then; with one player it is always PlayerHarry.
        /// </summary>
        public harry SneakTarget;

        /// <summary>The Harry the watch states deal with: <see cref="SneakTarget"/>, else the original's PlayerHarry.</summary>
        public harry TargetHarry => SneakTarget != null && !SneakTarget.bDeleteMe ? SneakTarget : PlayerHarry;

        /// <summary>Not the original (co-op, AD1): the Harry already being hunted first (a hunter keeps its quarry while it
        /// is in sight), then player 1's Harry, then the partners that count for the party. One player: PlayerHarry alone.</summary>
        IEnumerable<harry> WatchedHarrys()
        {
            var cur = SneakTarget != null && !SneakTarget.bDeleteMe && SneakTarget != PlayerHarry && World.IsActivePartyMember(SneakTarget) ? SneakTarget : null;
            if (cur != null) yield return cur;
            if (PlayerHarry != null) yield return PlayerHarry;
            foreach (var h in AllActors<harry>())
                if (h != PlayerHarry && h != cur && h.PlayerIndex > 0 && World.IsActivePartyMember(h)) yield return h;
        }

        /// <summary>hgame.HChar.ShouldStartLookingForHarry: yes (the hunting states say no).</summary>
        public virtual bool Global_ShouldStartLookingForHarry() => true;

        /// <summary>hgame.HChar.IsHuntingHarry: no (the hunting states say yes).</summary>
        public virtual bool Global_IsHuntingHarry() => false;

        /// <summary>
        /// hgame.HChar.CanSeeHarry: never Goyle; beyond fWatchForHarryDist only when looking (then within 350 the view cone
        /// does not matter); behind (2D direction · facing &lt; −0.7) unseen unless the cone does not matter; both sides of
        /// Harry (half his radius left and right) must be in a straight line.
        /// Co-op (not the original, AD1): each player Harry in turn; the first one seen becomes <see cref="SneakTarget"/>.
        /// </summary>
        public virtual bool CanSeeHarry(bool bLookingForHarry = false, bool bDontCareAboutFOV = false)
        {
            foreach (var h in WatchedHarrys())
                if (CanSee(h, bLookingForHarry, bDontCareAboutFOV)) { SneakTarget = h; return true; }
            return false;
        }

        bool CanSee(harry h, bool bLookingForHarry, bool bDontCareAboutFOV)
        {
            if (h.bIsGoyle) return false;
            var V = h.Location - Location;
            float f = VSize(V);
            if (!bLookingForHarry && f > fWatchForHarryDist) return false;
            if (bLookingForHarry && f < 350f) bDontCareAboutFOV = true;
            var flat = h.Location - Location;
            flat.Z = 0f;
            if (!bDontCareAboutFOV && Vector.Dot(Normal(flat), Rotation.Vector()) < -0.7f) return false;
            V = Normal(Vector.Cross(V, new Vector(0f, 0f, 1f)));
            if (!FastTrace(h.Location + V * h.CollisionRadius * 0.5f)) return false;
            if (!FastTrace(h.Location - V * h.CollisionRadius * 0.5f)) return false;
            return true;
        }

        /// <summary>hgame.HChar.PlayRandomSoundAndAnimFirstTime: a random watch line (else 0.01 s) and watch anim (else Idle).</summary>
        public virtual float PlayRandomSoundAndAnimFirstTime()
        {
            float duration = HowManyBaseSounds > 0 ? DeliverLocalizedDialog(BaseWatchSound[Rand(HowManyBaseSounds)], true, 0f) : 0.01f;
            if (HowManyBaseAnims == 0) PlayAnim("Idle");
            else PlayAnim(BaseWatchAnim[Rand(HowManyBaseAnims)]);
            return duration;
        }

        /// <summary>hgame.HChar.PlayRandomSoundAndAnimSecondTime: a random alarm line (else 0.01 s) and alarm anim (if any).</summary>
        public virtual float PlayRandomSoundAndAnimSecondTime()
        {
            float duration = HowManyAlarmSounds > 0 ? DeliverLocalizedDialog(BaseAlarmSound[Rand(HowManyAlarmSounds)], true, 0f) : 0.01f;
            if (HowManyAlarmAnims > 0) PlayAnim(BaseAlarmAnim[Rand(HowManyAlarmAnims)]);
            return duration;
        }

        /// <summary>hgame.HChar.NotifyOthersOfHarry: every watcher within fNotifyOthersHearDistance that may start looking
        /// listens to this one and starts following (this one included, as in the original).</summary>
        public virtual void NotifyOthersOfHarry()
        {
            foreach (var A in AllActors<HChar>())
                if (A.bCouldWatchForHarry && VSize(Location - A.Location) < fNotifyOthersHearDistance && A.ShouldStartLookingForHarry())
                {
                    aListenToMe = this;
                    // Co-op (not the original): the listener chases the Harry this one saw.
                    A.SneakTarget = TargetHarry;
                    A.GotoState("StartFollowingHarry");
                }
        }

        /// <summary>hgame.HChar.Tick, the watch part: once a second, when not hunting and Harry is in sight, remember the
        /// state and say the first line.</summary>
        void WatchForHarryTick(float DeltaTime)
        {
            fCurrTime += DeltaTime;
            if (fCurrTime < 1.0f) return;
            fCurrTime = 0f;
            if (!IsHuntingHarry() && CanSeeHarry(false))
            {
                SaveState();
                GotoState("SaySomethingFirstTime");
            }
        }

        /// <summary>
        /// hgame.HChar.Bump: a watcher bumped by a Harry who is not Goyle catches him (outside cut scenes, with an event:
        /// Harry stands in stateCutIdle, this one goes to CaughtHarry); a bump-line character bumped by Harry says a line
        /// (none already talking, 0.75 s since its last); else HPawn's.
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            // The original tests PlayerHarry.bIsGoyle; co-op (not the original): the bumping Harry's own (all change together).
            if (Other is harry bumper && bCouldWatchForHarry && !(PlayerHarry ?? bumper).bIsGoyle && !bumper.bIsGoyle)
            {
                if (!EventName.IsNone && PlayerHarry != null && !(PlayerHarry.myHUD is HPHud hud && hud.bCutSceneMode))
                {
                    PlayerHarry.GotoState("stateCutIdle");
                    // Co-op (not the original, AD1): a caught partner stands still too.
                    if (bumper != PlayerHarry) { SneakTarget = bumper; bumper.GotoState("stateCutIdle"); }
                    GotoState("CaughtHarry");
                }
                return;
            }
            if (bUseBumpLine && Other == Level.PlayerHarryActor)
            {
                bool bDoBump = true;
                foreach (var A in AllActors<HChar>())
                    if (A.IsInState("DoingBumpLine")) { bDoBump = false; break; }
                if (bDoBump && Level.TimeSeconds - LastBumpTime > 0.75f) DoBumpLine();
                return;
            }
            base.Global_Bump(Other);
        }

        /// <summary>
        /// hgame.HChar.DoBumpLine: pick the line from the BumpSet file (an alternate set: random; else the prefixed set,
        /// random without repeating the last, or in order wrapping at the end), its text from BumpDialog; remember state
        /// and rotation; capture Harry if asked; say it (AllDialog voice: SLOT_Talk 1.4, radius 100000, else
        /// Len·0.01 + 3 s) with a TimedCue "_BumpLineCue" 0.5 s after it, the subtitle on player 1's HUD, DoingBumpLine.
        /// </summary>
        public virtual void DoBumpLine(bool bJustTalk = false, string AlternateBumpLineSet = "")
        {
            AlternateBumpLineSet ??= "";
            if (!bUseBumpLine && !bJustTalk) return;
            if (CutNotifyActor != null && !bJustTalk) return;
            if (string.IsNullOrEmpty(BumpLineSet) && AlternateBumpLineSet == "") return;
            string sSayTextID;
            if (AlternateBumpLineSet != "")
            {
                string sSetID = AlternateBumpLineSet;
                sSayTextID = Localize(sSetID, "line" + Rand(UMath.Ftol(ParseFloat(Localize(sSetID, "Count", "BumpSet")))), "BumpSet");
            }
            else
            {
                string sSetID = !string.IsNullOrEmpty(BumpLineSetPrefix) ? BumpLineSetPrefix + "_" + BumpLineSet : BumpLineSet;
                if (bDoRandomBumpLine)
                {
                    int rm = UMath.Ftol(ParseFloat(Localize(sSetID, "Count", "BumpSet")));
                    int ri = Rand(rm);
                    if (ri == lastRandomBumpLine) ri = rm != 0 ? (ri + 1) % rm : 0;
                    lastRandomBumpLine = ri;
                    sSayTextID = Localize(sSetID, "line" + ri, "BumpSet");
                }
                else
                {
                    sSayTextID = Localize(sSetID, "line" + curBumpLine, "BumpSet");
                    curBumpLine++;
                    if (sSayTextID.IndexOf('<') > -1)
                    {
                        curBumpLine = 0;
                        sSayTextID = Localize(sSetID, "line" + curBumpLine, "BumpSet");
                    }
                }
                if (sSayTextID.IndexOf('<') > -1) return;
            }
            string sSayText = Localize("all", sSayTextID, "BumpDialog");
            if (sSayText.IndexOf("<?") > -1) return;
            SavedPreBumpState = GetStateName();
            SavedPreBumpRot = Rotation;
            var h = Level.PlayerHarryActor;
            if (bBumpCaptureHarry && h != null && h.CutNotifyActor != null)
            {
                h.CutNotifyActor = this;
                h.CutCommand("capture");
            }
            CutNotifyActor = this;
            float sndLen;
            if (XLevel?.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + sSayTextID, out var dlgSound, out float dur))
            {
                sndLen = dur;
                // Not the original: Disable3D (KW PlaySound option) is not modelled by the sound event (presentation).
                PlaySound(dlgSound, SoundSlot.Talk, 1.4f, false, 100000f);
            }
            else sndLen = sSayText.Length * 0.01f + 3.0f;
            sSayText = HandleFacialExpression(sSayText, UMath.Ftol(sndLen));
            if (!bJustTalk)
            {
                var tcue = Spawn<TimedCue>();
                if (tcue != null)
                {
                    tcue.CutNotifyActor = this;
                    tcue.SetupTimer(sndLen + 0.5f, "_BumpLineCue");
                }
            }
            h?.HudSetSubtitleText(sSayText, sndLen);
            if (!bJustTalk) GotoState("DoingBumpLine");
        }

        string Localize(string section, string key, string file) => XLevel != null ? XLevel.Localize(section, key, file) : $"<?int?{file}.{section}.{key}?>";

        /// <summary>UnrealScript's string → int conversion (atoi of the leading number; text without one is 0).</summary>
        static float ParseFloat(string s)
        {
            int i = 0, n = 0;
            bool neg = false;
            s = s?.TrimStart() ?? "";
            if (i < s.Length && (s[i] == '-' || s[i] == '+')) { neg = s[i] == '-'; i++; }
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') { n = n * 10 + (s[i] - '0'); i++; }
            return neg ? -n : n;
        }

        /// <summary>state hgame.HChar.StartFollowingHarry: stand facing the one who heard Harry, 1.5–3 s, the first line,
        /// then follow.</summary>
        public partial class StartFollowingHarry
        {
            public override bool ShouldStartLookingForHarry(HChar self) => false;
            public override bool IsHuntingHarry(HChar self) => true;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HChar)a;
                self.Global_Tick(DeltaTime);
                if (self.aListenToMe != null) self.DesiredRotation.Yaw = (self.aListenToMe.Location - self.Location).Rotation().Yaw;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(self.IdleAnimName, self.RandRange(0.8f, 1.2f), 0.2f);
                        self.Sleep(self.RandRange(1.5f, 3.0f));
                        return 1;
                    case 1:
                        self.fDuration = self.PlayRandomSoundAndAnimFirstTime();
                        self.fDuration -= 1.5f;
                        self.Sleep(self.fDuration);
                        return 2;
                    case 2:
                        self.GotoState("followHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state hgame.HChar.followHarry: run (GroundRunSpeed + 175) 2 uu at a time toward Harry, facing him; three steps
        /// without sight → RandomLookForHarry; stuck (under 1 uu in 2D for 5 ticks) → RandomLookForHarry without looking.
        /// The Tick replaces the watch Tick (no Global call, as in the original). Begin: the silence and chase music events.
        /// </summary>
        public partial class followHarry
        {
            public override bool ShouldStartLookingForHarry(HChar self) => false;
            public override bool IsHuntingHarry(HChar self) => true;

            public override void BeginState(Actor a)
            {
                var self = (HChar)a;
                self.vLastPosition = Vector.Zero;
                self.iStuckCounter = 0;
                self.iCanSeeHarryCounter = 0;
                self.TriggerEvent("SilenceTwo", null, null);
                self.TriggerEvent("ChaseMusic", null, null);
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (HChar)a;
                if (VSize2D(self.Location - self.vLastPosition) < 1f)
                {
                    self.iStuckCounter++;
                    if (self.iStuckCounter > 4)
                    {
                        self.bTempDontLookForHarry = true;
                        self.GotoState("RandomLookForHarry");
                    }
                }
                else self.iStuckCounter = 0;
                self.vLastPosition = self.Location;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                var h = self.TargetHarry;
                switch (pc)
                {
                    case 0:
                        self.GroundSpeed = self.GroundRunSpeed + 175f;
                        self.LoopAnim(self.RunAnimName, 1f, 0.75f);
                        self.vTemp = h.Location - self.Location;
                        self.vTemp = self.Location + 2f * self.vTemp / VSize(self.vTemp);
                        self.MoveTo(self.vTemp);
                        return 1;
                    case 1:
                        self.DesiredRotation.Yaw = (h.Location - self.Location).Rotation().Yaw;
                        if (!self.CanSeeHarry(true, true))
                        {
                            self.iCanSeeHarryCounter++;
                            if (self.iCanSeeHarryCounter > 2)
                            {
                                self.GotoState("RandomLookForHarry");
                                return Stop;
                            }
                        }
                        self.GotoState("followHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state hgame.HChar.RandomLookForHarry: run (then, after three rounds, walk) 75 uu in a random direction around
        /// the one away from a wall / toward Harry, look about (a random yaw, idle 0.75–1.5 s, turn toward Harry's side),
        /// Harry in sight → follow; a 1-in-6 glance each tick also finds him; stuck → a new direction.
        /// </summary>
        public partial class RandomLookForHarry
        {
            public override bool ShouldStartLookingForHarry(HChar self) => false;
            public override bool IsHuntingHarry(HChar self) => true;

            public override void BeginState(Actor a)
            {
                var self = (HChar)a;
                self.vLastPosition = Vector.Zero;
                self.iStuckCounter = 0;
                self.bDoStuckChecking = true;
                self.iCanSeeHarryCounter = 0;
                self.bPlayRunAnim = true;
                self.FindNewVTempBasedOnNormal(Flat(self.TargetHarry.Location - self.Location));
            }

            public override void EndState(Actor a) => ((HChar)a).bTempDontLookForHarry = false;

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (HChar)a;
                self.FindNewVTempBasedOnNormal(HitNormal);
                self.GotoState("RandomLookForHarry");
            }

            public override void FindNewVTempBasedOnNormal(HChar self, Vector HitNormal)
            {
                var R = new Rotator(0, HitNormal.Rotation().Yaw, 0);
                R.Yaw = UMath.Ftol(R.Yaw + self.RandRange(-15000f, 15000f)) & 65535;
                self.vTemp = self.Location + R.Vector() * 75f;
            }

            public override void Tick(Actor a, float dtime)
            {
                var self = (HChar)a;
                self.Global_Tick(dtime);
                if (self.Rand(6) == 0 && !self.bTempDontLookForHarry && self.CanSeeHarry(true, true))
                    self.GotoState("followHarry");
                if (self.bDoStuckChecking)
                {
                    if (VSize2D(self.Location - self.vLastPosition) < 1f)
                    {
                        self.iStuckCounter++;
                        if (self.iStuckCounter > 4)
                        {
                            self.vLastPosition = Vector.Zero;
                            self.iStuckCounter = 0;
                            self.FindNewVTempBasedOnNormal(self.TargetHarry.Location - self.Location);
                            self.GotoState("RandomLookForHarry");
                        }
                    }
                    else self.iStuckCounter = 0;
                }
                self.vLastPosition = self.Location;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                switch (pc)
                {
                    case 0:
                        if (self.bPlayRunAnim)
                        {
                            self.GroundSpeed = self.GroundRunSpeed + 175f;
                            self.LoopAnim(self.RunAnimName, 1f, 0.75f);
                        }
                        else
                        {
                            self.GroundSpeed = self.GroundWalkSpeed;
                            self.LoopAnim(self.WalkAnimName, 1f, 0.75f);
                        }
                        self.MoveTo(self.vTemp);
                        return 1;
                    case 1:
                        self.bTempDontLookForHarry = false;
                        self.bDoStuckChecking = false;
                        self.DesiredRotation.Yaw = self.Rotation.Yaw + self.Rand(65536);
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(self.IdleAnimName, self.RandRange(0.8f, 1.2f), 0.25f);
                        self.Sleep(self.RandRange(0.75f, 1.5f));
                        return 2;
                    case 2:
                        self.FindNewVTempBasedOnNormal(Flat(self.TargetHarry.Location - self.Location));
                        self.TurnTo(self.vTemp);
                        return 3;
                    case 3:
                        self.bDoStuckChecking = true;
                        self.iStuckCounter = 0;
                        self.iCanSeeHarryCounter++;
                        if (self.iCanSeeHarryCounter > 2) self.bPlayRunAnim = false;
                        self.GotoState(self.CanSeeHarry(true, true) ? "followHarry" : "RandomLookForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        static Vector Flat(Vector v) { v.Z = 0f; return v; }

        /// <summary>state hgame.HChar.LookForHarryIdle: stand idle (another watcher caught Harry).</summary>
        public partial class LookForHarryIdle
        {
            public override bool IsHuntingHarry(HChar self) => true;
            public override bool ShouldStartLookingForHarry(HChar self) => false;

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                self.LoopAnim(self.IdleAnimName, self.RandRange(0.8f, 1.2f), 0.2f);
                return Stop;
            }
        }

        /// <summary>state hgame.HChar.CaughtHarry: the other watchers (Characters) idle; this one turns to Harry, says the
        /// alarm line and then sends its event (CallSnape).</summary>
        public partial class CaughtHarry
        {
            public override bool ShouldStartLookingForHarry(HChar self) => false;
            public override bool IsHuntingHarry(HChar self) => true;

            public override void BeginState(Actor a)
            {
                var self = (HChar)a;
                foreach (var A in self.AllActors<Characters>())
                    if (A != self && A.bCouldWatchForHarry) A.GotoState("LookForHarryIdle");
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.LoopAnim(self.IdleAnimName, self.RandRange(0.8f, 1.2f), 0.2f);
                        self.TurnTo(self.TargetHarry.Location);
                        return 1;
                    case 1:
                        self.fDuration = self.PlayRandomSoundAndAnimSecondTime();
                        self.Sleep(self.fDuration);
                        return 2;
                    case 2:
                        if (!self.EventName.IsNone) self.TriggerEvent(self.EventName, null, null);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.HChar.SaySomethingFirstTime: stop, face Harry, the first line; a fifth of the way through
        /// tell the others, then follow.</summary>
        public partial class SaySomethingFirstTime
        {
            public override bool ShouldStartLookingForHarry(HChar self) => false;
            public override bool IsHuntingHarry(HChar self) => true;

            public override void BeginState(Actor a)
            {
                var self = (HChar)a;
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HChar)a;
                self.Global_Tick(DeltaTime);
                self.DesiredRotation.Yaw = (self.TargetHarry.Location - self.Location).Rotation().Yaw;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                switch (pc)
                {
                    case 0:
                        self.fDuration = self.PlayRandomSoundAndAnimFirstTime();
                        self.fDuration -= 1.5f;
                        self.Sleep(self.fDuration * 0.2f);
                        return 1;
                    case 1:
                        self.NotifyOthersOfHarry();
                        if (!self.IsInState("SaySomethingFirstTime")) return Stop;
                        self.Sleep(self.fDuration * 0.8f);
                        return 2;
                    case 2:
                        self.GotoState("followHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state hgame.HChar.DoingBumpLine: idle, keep turning to Harry; the line's cue releases Harry (if
        /// captured) and returns to the saved state and rotation.</summary>
        public partial class DoingBumpLine
        {
            public override void BeginState(Actor a)
            {
                var self = (HChar)a;
                self.Acceleration = Vector.Zero;
                self.Velocity = Vector.Zero;
                self.PlayAnim("Idle", 1f, 0.5f);
            }

            /// <summary>hgame.HChar.DoingBumpLine.Bump: Super.Bump (HPawn's, not the global HChar.Bump).</summary>
            public override void Bump(Actor a, Actor Other) { }

            public override void CutCue(Actor a, string cue)
            {
                var self = (HChar)a;
                var h = self.Level.PlayerHarryActor;
                if (self.bBumpCaptureHarry && h != null)
                {
                    h.CutCommand("release");
                    h.CutNotifyActor = null;
                }
                self.CutNotifyActor = null;
                self.GotoState(self.SavedPreBumpState);
                self.DesiredRotation = self.SavedPreBumpRot;
                self.LastBumpTime = self.Level.TimeSeconds;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (HChar)a;
                switch (pc)
                {
                    case 0:
                        self.TurnTo(self.LocationSameZ(self.PlayerHarry.Location));
                        return 1;
                    case 1:
                        goto case 0;
                }
                return Stop;
            }
        }
    }

    public partial class HPawn
    {
        /// <summary>
        /// hgame.HPawn.FollowPatrolPoints: the PatrolPoint of that name (none: false); snap there if asked; the speed
        /// (given, else a Characters' run or walk speed); patrol from it (navP cleared: patrol's start-up finds it).
        /// </summary>
        public virtual bool FollowPatrolPoints(Name StartPointName, Name EndPointName = default, bool bSnapToStartLoc = false, float Speed = 0f)
        {
            Engine.PatrolPoint dp = null;
            foreach (var p in AllActors<Engine.PatrolPoint>())
                if (p.ObjectName == StartPointName) { dp = p; break; }
            if (dp == null) return false;
            if (bSnapToStartLoc) SetLocation(dp.Location);
            if (Speed != 0f) GroundSpeed = Speed;
            else if (this is Characters) GroundSpeed = bPlayRunAnim ? GroundRunSpeed : GroundWalkSpeed;
            firstPatrolPointObjectName = StartPointName;
            DestinationObjectName = EndPointName;
            ePatrolType = enumPatrolType.PATROLTYPE_PATROL_POINTS;
            bGoBackToLastNavPoint = false;
            navP = null;
            tempNavP = null;
            LastNavP = null;
            GotoState("patrol");
            return true;
        }

        /// <summary>hgame.HPawn.RestartPatrol: back to the first patrol point, walking, patrol again (harry ResetLevel).</summary>
        public virtual void RestartPatrol()
        {
            SetLocation2(SavedFirstNavP.Location);
            bPlayRunAnim = false;
            FollowPatrolPoints(SavedFirstNavP.ObjectName, Name.None, true);
        }
    }

    public partial class harry
    {
        /// <summary>hgame.harry.CutCommand_ResetLevel (12060SnapeCaughtYou): every Characters with a first patrol point
        /// restarts its patrol; cue.</summary>
        public virtual bool CutCommand_ResetLevel(string Command, string cue = "")
        {
            foreach (var A in AllActors<Characters>())
                if (A.SavedFirstNavP != null) A.RestartPatrol();
            CutCue(cue);
            return true;
        }
    }
}
