using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HPBase
{
    /// <summary>HPBase.baseBoss: the common boss functions (M4.1; encounter pieces are in Harry.Damage.cs).</summary>
    public partial class baseBoss
    {
        /// <summary>HPBase.baseBoss.PostBeginPlay: baseChar's, walking, colliding and blocking.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            SetPhysics(EPhysics.PHYS_Walking);
            SetCollision(true, true, true);
        }

        /// <summary>HPBase.baseBoss.GetHealth: 1 − hits/hitsToBeat (integer division, as written).</summary>
        public override float GetHealth() => 1 - (iNumHitsToBeat != 0 ? iNumHits / iNumHitsToBeat : 0);

        /// <summary>HPBase.baseBoss.TakeDamage: nothing.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>HPBase.baseBoss.HandleFlipSpell: state DoFlip (no return statement: false).</summary>
        public override bool HandleFlipSpell()
        {
            GotoState("DoFlip");
            return false;
        }

        /// <summary>HPBase.baseBoss.AdjustAim: straight ahead.</summary>
        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget) => Rotation;

        /// <summary>HPBase.baseBoss.AdjustToss: at Harry, 30 below his centre.</summary>
        public virtual Rotator AdjustToss(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            if ((Actor)this != PlayerHarry)
            {
                Vector loc = LocationOf(PlayerHarry);
                loc.Z -= 30f;
                return ToRotator(loc - Location);
            }
            return Rotation;
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.BossRailMove (work/hp1/src/HarryPotter/BossRailMove.uc), Malfoy in the wizard-cracker
    /// duel (Lev_Tut3b): triggered, he runs to random points on the rail between the two nav points tagged
    /// NavPoint_MoveTagName, facing Harry; at each point he throws (more in a row as his health falls) or pauses; his
    /// crackers (SpellToCast, spellFireCracker) fly at a pitch that grows with Harry's distance; three hits (a cracker's
    /// explosion → TakeDamage) beat him: knock-down, the defeat event, the encounter ends and his leftover crackers go.
    /// Harry is kept inside a box in front of the rail (Harry.ProcessAccel with v1..v4, n1, n2).
    /// </summary>
    public partial class BossRailMove
    {
        /// <summary>
        /// HarryPotter.BossRailMove.PostBeginPlay: baseBoss's; a wand (his weapon) set to SpellToCast without
        /// auto-selection; walking, colliding; the rail ends and Harry's distance point by tag; the box Harry stays in;
        /// a first move target; a 0.2 s repeating timer.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            var weap = Spawn<baseWand>();
            if (weap != null)
            {
                weap.BecomeItem();
                weap.SetOwner(this);
                if (Weapon == null)
                {
                    Weapon = weap;
                    weap.RaiseUp(null);
                }
                weap.GiveAmmo(this);
                weap.bAutoSelectSpell = false;
                weap.SelectSpell(SpellToCast);
            }
            SetPhysics(EPhysics.PHYS_Walking);
            SetCollision(true, true, true);
            vMoveDir = new Vector(1f, 0f, 0f);
            MoveSpeed = GroundSpeed;
            if (!NavPoint_MoveTagName.IsNone)
                foreach (var A in AllActors<NavigationPoint>(NavPoint_MoveTagName))
                {
                    if (RailEnd1 == null) RailEnd1 = A;
                    else { RailEnd2 = A; break; }
                }
            if (!NavPoint_HarryDistanceTagName.IsNone)
                foreach (var A in AllActors<NavigationPoint>(NavPoint_HarryDistanceTagName)) { HarryDistNavPoint = A; break; }
            if (RailEnd1 != null && RailEnd2 != null && HarryDistNavPoint != null)
            {
                Vector v0 = Normal(RailEnd2.Location - RailEnd1.Location);
                Vector v = v0 * Dot(HarryDistNavPoint.Location - RailEnd1.Location, v0);
                vClosestPointOnRail = RailEnd1.Location + v;
                vNormalToHarryMoveRail = HarryDistNavPoint.Location - vClosestPointOnRail;
                DistToHarryMoveRail = VSize(vNormalToHarryMoveRail);
                vNormalToHarryMoveRail = Normal(vNormalToHarryMoveRail);
                v1 = RailEnd1.Location + vNormalToHarryMoveRail * 120f;
                V2 = RailEnd2.Location + vNormalToHarryMoveRail * 120f;
                v3 = v1 + vNormalToHarryMoveRail * (DistToHarryMoveRail - 80f);
                v4 = V2 + vNormalToHarryMoveRail * (DistToHarryMoveRail - 80f);
                n1 = Normal(v1 - v3);
                n2 = Normal(V2 - v1);
            }
            FindNewMoveToLoc();
            SetTimer(0.2f, true);
        }

        /// <summary>
        /// HarryPotter.BossRailMove.Timer (0.2 s): after Harry was hurt, 1 s later a taunt (then 2 s of silence); the
        /// silence counts down.
        /// </summary>
        public override void Global_Timer()
        {
            if (PlayHarryHurtTimer > 0f)
            {
                PlayHarryHurtTimer -= 0.2f;
                if (PlayHarryHurtTimer <= 0f)
                {
                    PlayHarryHurtTimer = 0f;
                    PlayMalfoyHitHarrySfx();
                    PlayNoSoundsTimer = 2.0f;
                }
            }
            if (PlayNoSoundsTimer > 0f)
            {
                PlayNoSoundsTimer -= 0.2f;
                if (PlayNoSoundsTimer < 0f) PlayNoSoundsTimer = 0f;
            }
        }

        /// <summary>HarryPotter.BossRailMove.GetHealth: (hitsToBeat − hits) / hitsToBeat.</summary>
        public override float GetHealth() => (float)(iNumHitsToBeat - iNumHits) / (float)iNumHitsToBeat;

        /// <summary>HarryPotter.BossRailMove.Trigger: the duel starts (PatrolForHarry).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            GotoState("PatrolForHarry");
            PlayerHarry?.ClientMessage(SpellToCast?.Name ?? "None");
        }

        /// <summary>
        /// HarryPotter.BossRailMove.AdjustAim: at Harry, pitched up 90° − (5° + 40°·(d/DistToHarryMoveRail)²) with d the
        /// 2D distance clamped to the rail distance (a lob that flattens with distance).
        /// </summary>
        public override Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            Rotator r = ToRotator(LocationOf(PlayerHarry) - Location);
            float degrees = System.Math.Min(System.Math.Max(VSize2D(LocationOf(PlayerHarry) - Location), 0f), DistToHarryMoveRail) / DistToHarryMoveRail;
            degrees = degrees * degrees * 40.0f + 5.0f;
            degrees = 90.0f - degrees;
            r.Pitch = Int(degrees * 65536.0f / 360.0f);
            return r;
        }

        /// <summary>HarryPotter.BossRailMove.TakeDamage: hit (stateHit ignores further damage).</summary>
        public override void Global_TakeDamage(int Damage, Pawn instigatedBy, Vector hitlocation, Vector momentum, Name damageType)
        {
            PlayerHarry?.ClientMessage("boss takes damage");
            GotoState("stateHit");
        }

        /// <summary>HarryPotter.BossRailMove.PlayRunAnim: strafe left/right at rate 2.</summary>
        public virtual void PlayRunAnim()
        {
            if (bMovingLeft) LoopAnim("StrafeLeft", 2f);
            else LoopAnim("StrafeRight", 2f);
        }

        /// <summary>
        /// HarryPotter.BossRailMove.FindNewMoveToLoc: a random rail point (up to 5 tries for one at least a fifth of the
        /// rail away), the direction left/right along the rail; without rail ends a random nudge.
        /// </summary>
        public virtual void FindNewMoveToLoc()
        {
            if (RailEnd1 == null || RailEnd2 == null)
            {
                vMoveTo = Location + this.VRand();
                PlayerHarry?.ClientMessage("No rail ends for boss");
            }
            else
            {
                float d = VSize2D(RailEnd2.Location - RailEnd1.Location);
                for (int i = 0; i < 5; i++)
                {
                    vMoveTo = RailEnd1.Location + (RailEnd2.Location - RailEnd1.Location) * FRand();
                    if (VSize2D(vMoveTo - Location) > d / 5f) break;
                }
                bMovingLeft = Dot(RailEnd2.Location - RailEnd1.Location, vMoveTo - Location) < 0f;
            }
            vMoveDir = Normal(vMoveTo - Location);
        }

        void Say(string id)
        {
            ObjRef snd = ObjRef.None; string str = "";
            FindDialog(id, ref snd, ref str);
            PlaySound(snd);
        }

        /// <summary>HarryPotter.BossRailMove.PlayOuchSfx: the next of 5 hurt sounds (the first is a line; not on the last hit).</summary>
        public virtual void PlayOuchSfx(bool bPlayTalkingOuches)
        {
            bDoTakeDamageSpeech = true;
            if (!bPlayTalkingOuches && iCurrentOuchSfx == 0) iCurrentOuchSfx++;
            ObjRef snd = ObjRef.None;
            switch (iCurrentOuchSfx)
            {
                case 0: { string str = ""; FindDialog("111MalfoyBlocker6", ref snd, ref str); bDoTakeDamageSpeech = false; break; }
                case 1: snd = "HPSounds.HAR_emotes.ouch8"; break;
                case 2: snd = "HPSounds.HAR_emotes.ouch3"; break;
                case 3: snd = "HPSounds.HAR_emotes.ouch4"; break;
                case 4: snd = "HPSounds.HAR_emotes.ouch7"; break;
            }
            PlaySound(snd);
            iCurrentOuchSfx++;
            if (iCurrentOuchSfx > 4) iCurrentOuchSfx = 0;
        }

        /// <summary>HarryPotter.BossRailMove.PlayHitSfx: after a hit, the next of 3 lines (unless silent), then 3 s silence.</summary>
        public virtual void PlayHitSfx()
        {
            if (PlayNoSoundsTimer != 0f) return;
            if (!bDoTakeDamageSpeech) return;
            switch (iHitSfx)
            {
                case 0: Say("Malfoy_005"); break;
                case 1: Say("Malfoy_007"); break;
                case 2: Say("125Malfoy Emotives2"); break;
            }
            iHitSfx++;
            if (iHitSfx > 2) iHitSfx = 0;
            PlayNoSoundsTimer = 3.0f;
        }

        /// <summary>HarryPotter.BossRailMove.PlayRandomSfx: a 25 % chance (FRand) of the next of 5 taunts, then 3 s silence.</summary>
        public virtual void PlayRandomSfx()
        {
            if (PlayNoSoundsTimer != 0f) return;
            if (FRand() < 0.75f) return;
            switch (iRandomSfx)
            {
                case 0: Say("Malfoy_006"); break;
                case 1: Say("MALFOY_003"); break;
                case 2: Say("MALFOY_012"); break;
                case 3: Say("112MalfoyInfo4"); break;
                case 4: Say("116MalfoyA4"); break;
            }
            iRandomSfx++;
            if (iRandomSfx > 4) iRandomSfx = 0;
            PlayNoSoundsTimer = 3.0f;
        }

        /// <summary>HarryPotter.BossRailMove.PlayMalfoyHitHarrySfx: the next of 6 gloats when Harry was hurt (not when dead).</summary>
        public virtual void PlayMalfoyHitHarrySfx()
        {
            if (PlayNoSoundsTimer != 0f) return;
            if (PlayerHarry != null && PlayerHarry.HarryIsDead()) return;
            ObjRef snd = ObjRef.None; string str = "";
            switch (iMalfoyHitHarrySfx)
            {
                case 0: FindDialog("125DracoMalfoy_Intro7", ref snd, ref str); break;
                case 1: FindDialog("MALFOY_008", ref snd, ref str); break;
                case 2: FindDialog("125Malfoy Emotives1", ref snd, ref str); break;
                case 3: FindDialog("MALFOY_009", ref snd, ref str); break;
                case 4: FindDialog("125Malfoy Emotives3", ref snd, ref str); break;
                case 5: FindDialog("MALFOY_010", ref snd, ref str); break;
            }
            PlayerHarry?.ClientMessage("iMalfoyHitHarrySfx:" + iMalfoyHitHarrySfx + "  snd:" + snd.Path);
            PlaySound(snd);
            iMalfoyHitHarrySfx++;
            if (iMalfoyHitHarrySfx > 5) iMalfoyHitHarrySfx = 0;
        }

        /// <summary>HarryPotter.BossRailMove.HarryWasHurt: start the 1 s gloat delay (once at a time).</summary>
        public override void HarryWasHurt(bool bHarryWasKilled)
        {
            if (PlayHarryHurtTimer == 0f) PlayHarryHurtTimer = 1.0f;
        }

        /// <summary>HarryPotter.BossRailMove.CleanupAfterBoss: every actor of SpellToCast's class goes.</summary>
        public virtual void CleanupAfterBoss()
        {
            if (SpellToCast == null) return;
            foreach (var a in AllActors<Actor>())
                if (SpellToCast.IsInstanceOfType(a)) a.Destroy();
        }

        /// <summary>auto state HarryPotter.BossRailMove.stateIdle: loop StartAnim.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.BossRailMove.stateIdle code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                if (pc == 0) self.LoopAnim(self.StartAnim);
                self.Sleep(10f);
                return 1;
            }
        }

        /// <summary>state HarryPotter.BossRailMove.PatrolForHarry: run along the rail facing Harry.</summary>
        public partial class PatrolForHarry
        {
            /// <summary>HarryPotter.BossRailMove.PatrolForHarry.Touch: a touching Harry is pushed away from the rail (400 per unit of rail length).</summary>
            public override void Touch(Actor a, Actor Other)
            {
                var self = (BossRailMove)a;
                if (Other is baseHarry h && self.RailEnd1 != null && self.RailEnd2 != null)
                    h.vAdditionalAccel = Vector.Cross(self.RailEnd2.Location - self.RailEnd1.Location, new Vector(0f, 0f, 1f)) * 400f;
            }

            /// <summary>HarryPotter.BossRailMove.PatrolForHarry.Bump: as a touch.</summary>
            public override void Bump(Actor a, Actor Other) => Touch(a, Other);

            /// <summary>HarryPotter.BossRailMove.PatrolForHarry.HitWall: back to the last position.</summary>
            public override void HitWall(Actor a, Vector HitNormal, Actor Wall) => a.SetLocation(a.OldLocation);

            /// <summary>
            /// HarryPotter.BossRailMove.PatrolForHarry.Tick: MoveSmooth toward vMoveTo at MoveSpeed (slowing within 50),
            /// face Harry (no pitch); arrived: a 25 % short wait after a direction change, else throw
            /// Rand((1 − health)·5) extra crackers (attackHarry).
            /// </summary>
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (BossRailMove)a;
                float fMoveDist = self.MoveSpeed * DeltaTime;
                self.vMoveDir = self.vMoveTo - self.Location;
                self.vMoveDir.Z = 0f;
                float d = VSize(self.vMoveDir);
                self.vMoveDir = Normal(self.vMoveDir);
                if (d < 50f) self.vMoveDir *= (d + 50f) / 100f;
                self.MoveSmooth(self.vMoveDir * fMoveDist);
                Rotator r = ToRotator(LocationOf(self.PlayerHarry) - self.Location);
                r.Pitch = 0;
                self.SetRotation(r);
                if (VSize2D(self.Location - self.vMoveTo) < fMoveDist)
                {
                    if (self.bDoDirectionChange && self.FRand() < 0.25f)
                    {
                        self.bDoDirectionChange = false;
                        self.GotoState("ShortWait");
                    }
                    else
                    {
                        self.ThrowNInARow = self.Rand(Int(0.0f + (1.0f - self.GetHealth()) * 5f));
                        self.bDoDirectionChange = true;
                        self.GotoState("attackHarry");
                    }
                }
            }

            static readonly string[] _labels = { "Begin", "actionloop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.BossRailMove.PatrolForHarry code: air speed 500, run animation, then sleep.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                if (pc == 0)
                {
                    self.AirSpeed = 500f;
                    self.PlayRunAnim();
                }
                self.Sleep(1f);
                return 1;
            }
        }

        /// <summary>state HarryPotter.BossRailMove.ShortWait: breathe, maybe taunt, then a new rail point.</summary>
        public partial class ShortWait
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.BossRailMove.ShortWait code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("breath", 1f, 0.25f);
                        self.DesiredRotation = self.Rotation;
                        self.PlayRandomSfx();
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.FindNewMoveToLoc();
                        self.PlayRunAnim();
                        self.GotoState("PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.BossRailMove.TurnToNewDir (no state enters it in HP1; kept).</summary>
        public partial class TurnToNewDir
        {
            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.BossRailMove.TurnToNewDir code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0: self.LoopAnim("breath"); goto case 1;
                    case 1: self.Sleep(0.5f); return 100;
                    case 100: self.TurnTo(self.Location + self.vMoveDir); return 101;
                    case 101: self.GotoState("PatrolForHarry"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.BossRailMove.attackHarry: the first throw sends TriggerToSendOnFirstThrow; face Harry; throwing.</summary>
        public partial class attackHarry
        {
            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.BossRailMove.attackHarry code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("breath");
                        if (!self.bHaveThrownYet)
                        {
                            self.bHaveThrownYet = true;
                            int fv = self.FrameVersion;
                            self.TriggerEvent(self.TriggerToSendOnFirstThrow, self, self);
                            if (baseChar.Left(self, fv)) return Stop;
                        }
                        goto case 1;
                    case 1: // wait:
                        self.TurnToward(self.PlayerHarry);
                        return 100;
                    case 100:
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.BossRailMove.throwing.</summary>
        public partial class throwing
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.BossRailMove.throwing code: 'throw'; 0.3 s; cast SpellToCast at Harry (no homing: target None);
            /// every third cracker has a 2.75 s fuse; more in a row: face Harry, 0.3 s, again; then a new rail point.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                var wand = self.Weapon as baseWand;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("throw");
                        self.Sleep(0.3f);
                        return 100;
                    case 100:
                        self.Target = self.PlayerHarry;
                        wand?.CastSpell(self.PlayerHarry);
                        if (wand?.LastCastedSpell != null) wand.LastCastedSpell.Target = null;
                        self.ProjectileCount++;
                        if (self.ProjectileCount >= 3)
                        {
                            wand?.LastCastedSpell?.AdjustLifeTimer(2.75f);
                            self.ProjectileCount = 0;
                        }
                        if (self.ThrowNInARow > 0)
                        {
                            self.ThrowNInARow--;
                            self.TurnToward(self.PlayerHarry);
                            return 101;
                        }
                        self.FinishAnim();
                        return 103;
                    case 101:
                        self.Sleep(0.3f);
                        return 0;
                    case 103:
                        self.FindNewMoveToLoc();
                        self.GotoState("PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.BossRailMove.stateHit (ignores Trigger, TakeDamage).</summary>
        public partial class stateHit
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.BossRailMove.stateHit code: count the hit; the last: ouch, knock-down, 1 s, idle animation, the
            /// defeat event, the encounter ends, crackers removed, ground speed 300, idle; otherwise ouch, knock-back,
            /// a line, faster (GroundSpeed → GroundSpeedEnd by hits), back to the rail.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (BossRailMove)a;
                switch (pc)
                {
                    case 0:
                        self.iNumHits++;
                        if (self.iNumHits >= self.iNumHitsToBeat)
                        {
                            self.PlayOuchSfx(false);
                            self.PlayAnim("knockdown");
                            self.FinishAnim();
                            return 100;
                        }
                        self.PlayOuchSfx(true);
                        self.PlayAnim("knockback", 2f);
                        self.FinishAnim();
                        return 200;
                    case 100:
                        self.Sleep(1f);
                        return 101;
                    case 101:
                        {
                            self.LoopAnim(self.StartAnim);
                            int fv = self.FrameVersion;
                            self.SendDefeatedTrigger();
                            if (baseChar.Left(self, fv)) return Stop;
                            self.PlayerHarry?.StopBossEncounter();
                            self.CleanupAfterBoss();
                            self.GroundSpeed = 300f;
                            self.GotoState("stateIdle");
                            return Stop;
                        }
                    case 200:
                        self.PlayHitSfx();
                        self.MoveSpeed = self.GroundSpeed + (self.GroundSpeedEnd - self.GroundSpeed) * self.iNumHits / self.iNumHitsToBeat;
                        self.PlayRunAnim();
                        self.GotoState("PatrolForHarry");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
