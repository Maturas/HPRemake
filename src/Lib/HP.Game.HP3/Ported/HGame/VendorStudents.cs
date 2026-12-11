using System.Linq;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using MoveType = HP.Game.HP3.Core.Object.enumMoveType;

// H3.27 (hp3content19): the student vendors — HGame.HPGenericStudent's vendor states (work/hp3/src/HGame/HPGenericStudent.uc).
// A student with bIsVendor (HP3_InsideHub: HPGenericStudent7/9/10/12, HP3_GroundsHub: 8/9/10, HP3_DungeonHUB: 0/1) sells
// the WizardCardManager's WCS_AvailableToVendors cards (from GState010 … 070, IsVendorCardAvailable):
// * StateIdle.Tick: every 0.25 s, the hero within LureRadius (500) in sight and a vendor card available → Luring.
// * Luring: the head turned to the hero; within TransactionRadius (80) → PreSetupForTransaction; beyond LureRadius → StateIdle;
//   every 10 s (when the bump lines allow) a lure line (Vendor.int MaleLure / FemaleLure) and the vendor_wave animation.
// * PreSetupForTransaction: the hero turned to the student, its controller StateNoPawnMove, wait until the hero stands.
// * SetupForTransaction: the hero StateNoCastIndefinite looking at the student; the camera (CM_CutScene) flies in 2 s to the
//   side of the pair (the other side when blocked) and turns to the point between them; then DoingVendorTransaction.
// * DoingVendorTransaction: a VI_StudentWizardCard with the next vendor card, its cost and currency → VendorManager
//   InitiateTransaction (the student speaks: MSolItem / FSolItem …, the vendor page); AcceptTransaction (the page's Yes) →
//   the card thrown from the student's hand to the hero (a WizardCard in ThrownPickup); Cleanup → the hero and the camera
//   back; PostVendorTransaction while cards are left, else every student with NavToActorWhenEmpty walks to that actor.
// * PostVendorTransaction: until the hero is beyond TransactionRadius → StateIdle.
// **Not the original (labelled):**
// * The lure line's Rand(Count) draws from FxRandom (presentation: which line is spoken; the line's duration is not used).
//   The hub routes pass vendor students and lure lines are spoken there with no transaction; with World.Random the
//   routes' random sequence would move.
// * KWHeroController's camera: Camera.Controller.UnPossess is skipped when the camera has no controller (Accessed None).
namespace HP.Game.HP3.HGame
{
    public partial class HPGenericStudent
    {
        static readonly string[] BeginLabel = { "Begin" };

        /// <summary>The vendor lure check of StateIdle.Tick (see the file note).</summary>
        void VendorLureCheck()
        {
            if (!bIsVendor || Level.TimeSeconds - LastLureProxCheck <= 0.25f) return;
            LastLureProxCheck = Level.TimeSeconds;
            var hero = Level.PlayerHeroActor;
            if (hero == null) return;
            if ((hero.Location - Location).Size() < LureRadius && FastTrace(hero.Location, Location)
                && Hp3Game.WizardCardManagerOf(XLevel).IsVendorCardAvailable())
                GotoState("Luring");
        }

        static KWHeroController HeroController(HPGenericStudent s) => s.Level.PlayerHeroActor?.Controller as KWHeroController;

        /// <summary>HPGenericStudent.AcceptTransaction / DeclineTransaction (global): empty.</summary>
        public virtual void Global_AcceptTransaction() { }
        public virtual void DeclineTransaction() { }
        public virtual void Global_Cleanup() { }

        public partial class Luring
        {
            public override void BeginState(Actor a)
            {
                var self = (HPGenericStudent)a;
                self.HeadLookEnable(true, true);
                self.HeadLookSetParameters(true, false);
                self.HeadLookLockOnActor(self.Level.PlayerHeroActor);
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HPGenericStudent)a;
                self.Global_Tick(DeltaTime);
                var hero = self.Level.PlayerHeroActor;
                if (hero == null) return;
                float dist = (hero.Location - self.Location).Size();
                if (dist < self.TransactionRadius) self.GotoState("PreSetupForTransaction");
                else if (dist > self.LureRadius)
                {
                    self.HeadLookEnable(false);
                    self.GotoState("StateIdle");
                }
                else if (self.bForceLureDialog || self.Level.TimeSeconds - self.LastLureDialogTime > 10f)
                {
                    var blm = Hp3Game.BumpLineMgr(self.XLevel);
                    if (blm != null && !blm.OKtoDoBumpLine())
                    {
                        self.LastLureDialogTime = self.Level.TimeSeconds + 2f;
                        return;
                    }
                    self.bForceLureDialog = false;
                    string section = self.Gender == EGender.Gender_Male ? "MaleLure" : "FemaleLure";
                    int.TryParse(self.XLevel.Localize(section, "Count", "Vendor"), out int count);
                    string dlg = self.XLevel.Localize(section, "Line" + new FxRandom(self, 92).Rand(count), "Vendor");   // Rand(Count): FxRandom (labelled)
                    self.DeliverLocalizedDialog(dlg, true, 0f, "BumpDialog", null, false);
                    self.PlayAnim("vendor_wave", 1f, 0.3f);
                    self.LastLureDialogTime = self.Level.TimeSeconds;
                }
            }

            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (HPGenericStudent)a;
                if (pc == 0) self.LastLureDialogTime = self.Level.TimeSeconds;
                return Stop;
            }
        }

        public partial class PreSetupForTransaction
        {
            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (HPGenericStudent)a;
                var hero = self.Level.PlayerHeroActor;
                var hc = HeroController(self);
                switch (pc)
                {
                    case 0:
                        if (hero == null || hc == null) { self.GotoState("StateIdle"); return Stop; }
                        self.bOldShouldRotate = hc.bShouldRotate;
                        hc.bShouldRotate = false;
                        hc.bRotateToDesired = true;
                        hc.DesiredRotation = (self.Location - hero.Location).Rotation();
                        self.OldPlayerControllerState = hc.GetStateName();
                        hc.GotoState("StateNoPawnMove");
                        hero.Acceleration = new Vector(0f, 0f, 0f);
                        CutLog.Add(self.XLevel, $"{self.ObjectName} vendor: PreSetupForTransaction (hero at {(hero.Location - self.Location).Size():0} UU)");
                        return 1;
                    case 1:   // while ( VSize(Level.PlayerHeroActor.Velocity) > 0 ) Sleep(0.1);
                        if (hero != null && hero.Velocity.Size() > 0f) { self.Sleep(0.1f); return 1; }
                        self.GotoState("SetupForTransaction");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class SetupForTransaction
        {
            public override void BeginState(Actor a)
            {
                var self = (HPGenericStudent)a;
                var player = self.Level.PlayerHeroActor as HPHeroPawn;
                var hc = HeroController(self);
                if (player == null || hc?.Camera == null) return;
                var cam = hc.Camera;
                player.GotoState("StateNoCastIndefinite");
                player.HeadLookEnable(true);
                player.HeadLookSetParameters(true, false);
                player.HeadLookLockOnActor(self);
                cam.Controller?.UnPossess();
                cam.SetCameraMode(BaseCam.ECamMode.CM_CutScene);
                var vendorToPlayer = self.Location - player.Location;
                var headOffset = (player.Ue2GetBoneCoords(player.HeadBone, out var hcoords) ? hcoords.Origin : player.Location) - player.Location;
                self.CameraFocalPoint = player.Location + vendorToPlayer / 2f + new Vector(0f, 0f, headOffset.Z - 15f);
                var V = Vector.Cross(vendorToPlayer, cam.Location - player.Location).SafeNormal();
                self.CameraDir = V.Z < 0f ? ERightOrLeft.Left : ERightOrLeft.Right;
                if (self.CameraDir == ERightOrLeft.Right) { self.SplineY = 1; V = new Vector(0f, 0f, -1f); }
                else { self.SplineY = -1; V = new Vector(0f, 0f, 1f); }
                var playerSide = Vector.Cross(vendorToPlayer, V).SafeNormal();
                self.cameraLoc = player.Location + new Vector(0f, 0f, 30f) + vendorToPlayer / 2f + playerSide * Max(50, (int)(vendorToPlayer.Size() * 0.9f));
                if (self.Trace(out _, out _, self.cameraLoc, self.Location, true, new Vector(25f, 25f, 25f)) != null)
                {
                    if (self.CameraDir == ERightOrLeft.Left) { self.SplineY = 1; V = new Vector(0f, 0f, -1f); }
                    else { self.SplineY = -1; V = new Vector(0f, 0f, 1f); }
                    playerSide = Vector.Cross(vendorToPlayer, V).SafeNormal();
                    self.cameraLoc = player.Location + new Vector(0f, 0f, 30f) + vendorToPlayer / 2f + playerSide * Max(50, (int)(vendorToPlayer.Size() * 0.9f));
                }
                self.bInitialCameraRot = true;
                self.StartTime = self.Level.TimeSeconds;
            }

            /// <summary>UnrealScript Max (int native): the float argument truncated.</summary>
            static int Max(int a, int b) => a > b ? a : b;

            static int RotationDir(int A, int B)
            {
                A = (B - A) & 65535;
                if ((A & 32768) != 0) A |= -32768;
                return A;
            }

            static Rotator NormalizeRot(Rotator r)
            {
                static int N(int x) { x &= 0xffff; return x > 32767 ? x - 65536 : x; }
                return new Rotator(N(r.Pitch), N(r.Yaw), N(r.Roll));
            }

            static int ClampI(float v, int lo, int hi) { int i = (int)v; return i < lo ? lo : i > hi ? hi : i; }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HPGenericStudent)a;
                self.Global_Tick(DeltaTime);
                var cam = HeroController(self)?.Camera;
                if (cam == null) return;
                self.TargetCameraRot = NormalizeRot((self.CameraFocalPoint - cam.Location).Rotation());
                if (self.bInitialCameraRot)
                {
                    int pitchDiff = RotationDir(cam.Rotation.Pitch, self.TargetCameraRot.Pitch);
                    int yawDiff = RotationDir(cam.Rotation.Yaw, self.TargetCameraRot.Yaw);
                    int rollDiff = RotationDir(cam.Rotation.Roll, self.TargetCameraRot.Roll);
                    self.TargetCameraRot = cam.Rotation;
                    float elapsed = self.Level.TimeSeconds - self.StartTime;
                    if (2f - elapsed < 0.001f) self.bInitialCameraRot = false;
                    else
                    {
                        float f = DeltaTime * 3f / (2f - elapsed);
                        var t = self.TargetCameraRot;
                        t.Pitch += ClampI(pitchDiff * f, -System.Math.Abs(pitchDiff), System.Math.Abs(pitchDiff));
                        t.Yaw += ClampI(yawDiff * f, -System.Math.Abs(yawDiff), System.Math.Abs(yawDiff));
                        t.Roll += ClampI(rollDiff * f, -System.Math.Abs(rollDiff), System.Math.Abs(rollDiff));
                        self.TargetCameraRot = t;
                        self.bInitialCameraRot = t != cam.Rotation;
                    }
                }
                cam.SetRotation(self.TargetCameraRot);
            }

            public override string[] Labels => BeginLabel;

            public override int Code(Actor a, int pc)
            {
                var self = (HPGenericStudent)a;
                var cam = HeroController(self)?.Camera;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("ConversationListen01", 1f, 0.3f);
                        cam?.DoFlyTo(self.cameraLoc, MoveType.MOVE_TYPE_EASE_FROM_AND_TO, 2f, default, new Vector(0f, self.SplineY, 0f));
                        self.Sleep(2f + 0.5f);
                        return 1;
                    case 1:   // while ( TargetCameraRot != Camera.Rotation ) Sleep(0.3);
                        if (cam != null && self.TargetCameraRot != cam.Rotation) { self.Sleep(0.3f); return 1; }
                        self.GotoState("DoingVendorTransaction");
                        return Stop;
                }
                return Stop;
            }
        }

        public partial class DoingVendorTransaction
        {
            public override void BeginState(Actor a)
            {
                var self = (HPGenericStudent)a;
                var wcm = Hp3Game.WizardCardManagerOf(self.XLevel);
                var card = wcm.GetAvailableVendorCard();
                self.CardVendorItem = self.Spawn(typeof(VI_StudentWizardCard)) as VI_StudentWizardCard;
                if (self.CardVendorItem == null) return;
                self.CardVendorItem.WizardCardClass = card;
                self.CardVendorItem.cost = wcm.GetCost(card);
                switch (wcm.GetCurrency(card))
                {
                    case 0: self.CardVendorItem.CurrencyType = WizardCardManager.ECurrency.Jellybeans; break;
                    case 1: self.CardVendorItem.CurrencyType = WizardCardManager.ECurrency.CauldronCakes; break;
                    case 2: self.CardVendorItem.CurrencyType = WizardCardManager.ECurrency.PumpkinPasties; break;
                }
                CutLog.Add(self.XLevel, $"{self.ObjectName} vendor: offers {card?.Name} for {self.CardVendorItem.cost} {self.CardVendorItem.CurrencyType}");
                Hp3Game.VendorManagerOf(self.XLevel)?.InitiateTransaction(self, self.CardVendorItem, 1);
            }

            /// <summary>DoingVendorTransaction.AcceptTransaction: the card thrown from the student's hand (the camera's side)
            /// at the hero.</summary>
            public override void AcceptTransaction(HPGenericStudent self)
            {
                var hero = self.Level.PlayerHeroActor;
                if (hero == null || self.CardVendorItem?.WizardCardClass == null) return;
                Name hand = self.CameraDir == ERightOrLeft.Left ? "Body_lHand" : "body_rhand";
                var handOffset = (self.Ue2GetBoneCoords(hand, out var c) ? c.Origin : self.Location) - self.Location;
                var wc = self.FancySpawn(self.CardVendorItem.WizardCardClass, null, default, self.Location + handOffset) as WizardCard;
                if (wc == null) return;
                wc.DrawScale = 0.4f;   // SetDrawScale
                wc.SetCollisionSize(1f, 1f);
                wc.GotoState("ThrownPickup");
                float gz = self.PhysicsVolume != null ? self.PhysicsVolume.Gravity.Z : -950f;
                wc.Velocity = Hp3Game.ComputeTrajectoryByAngle(self.Location + handOffset, hero.Location + new Vector(0f, 0f, self.CollisionHeight / 3f), 60f, gz) * 0.65f;
                CutLog.Add(self.XLevel, $"{self.ObjectName} vendor: throws {self.CardVendorItem.WizardCardClass.Name}");
            }

            public override void Cleanup(HPGenericStudent self)
            {
                var hero = self.Level.PlayerHeroActor as KWPawn;
                var hc = HeroController(self);
                if (hc != null)
                {
                    hc.bShouldRotate = self.bOldShouldRotate;
                    hc.Camera?.InitTarget(hero, 1f, true);
                    if (!self.OldPlayerControllerState.IsNone && self.OldPlayerControllerState != hc.GetType().Name) hc.GotoState(self.OldPlayerControllerState.Text);
                    else hc.GotoState("");
                }
                self.HeadLookEnable(false);
                hero?.HeadLookEnable(false);
                hero?.GotoState("");
                self.CardVendorItem = null;
                CutLog.Add(self.XLevel, $"{self.ObjectName} vendor: Cleanup");
                if (Hp3Game.WizardCardManagerOf(self.XLevel).IsVendorCardAvailable()) self.GotoState("PostVendorTransaction");
                else
                {
                    foreach (var student in self.AllActors<HPGenericStudent>().ToList())
                    {
                        if (student.NavToActorWhenEmpty.IsNone) continue;
                        foreach (var A in self.AllActors<Actor>(student.NavToActorWhenEmpty).ToList())
                        {
                            if (A != null && student.Controller is KWAIController ai) ai.NavigateToward(A);
                            else student.GotoState("StateIdle");
                        }
                    }
                }
            }
        }

        public partial class PostVendorTransaction
        {
            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (HPGenericStudent)a;
                self.Global_Tick(DeltaTime);
                var hero = self.Level.PlayerHeroActor;
                if (hero != null && (hero.Location - self.Location).Size() > self.TransactionRadius) self.GotoState("StateIdle");
            }
        }
    }
}
