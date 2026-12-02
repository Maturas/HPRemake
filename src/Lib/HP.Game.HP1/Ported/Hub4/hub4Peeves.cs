using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub4
{
    /// <summary>
    /// Hand port of Hub4.hub4Peeves (work/hp1/src/Hub4/hub4Peeves.uc), Peeves on the sneak levels (M4.4): he waits
    /// facing Harry until a cut scene triggers him, then flies his HPath station route (patrol/atStation); a station can
    /// send him to taunt (attackHarry, which asks for a 'throwing' state hub4Peeves does not have: no state, as in the
    /// original), to wait for a second trigger (waitforTrigger2 → attackCamera: fly into the camera and grab it) or
    /// remove him; bumping him costs Harry 5; Flipendo costs him a hit (shot) and at 0 he leaves (dieing).
    /// State code: a GotoState inside a called function ends the code (baseChar.Left).
    /// </summary>
    public partial class hub4Peeves
    {
        /// <summary>Hub4.hub4Peeves.GetHealth: hitCount / 4.</summary>
        public override float GetHealth() => hitCount / 4f;

        /// <summary>
        /// Hub4.hub4Peeves.PostBeginPlay: Super; a wand (his only weapon: owner + Weapon, as Pawn.AddInventory +
        /// Weapon.WeaponSet do for the first weapon) selected on spellPeevesThrow; the orbit point by name.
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
                weap.SelectSpell(typeof(spellpeevesthrow));
            }
            orbitact = null;
            foreach (var a in AllActors<Actor>()) if (a.ObjectName == orbitPoint) { orbitact = a; break; }
            curAttackPoint = 0;
        }

        /// <summary>Hub4.hub4Peeves.Timer: bumpable and blocking again.</summary>
        public override void Global_Timer()
        {
            Enable("bump");
            bBlockPlayers = true;
            bBlockActors = true;
        }

        /// <summary>
        /// Hub4.hub4Peeves.Bump: hurts the player Harry (5, 'exploded'); one second unblocking and without bumps.
        /// Not the original (co-op, M4.2 creature rule): any player Harry bumping him is hurt.
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other == PlayerHarry || CoopTargets.IsPlayerHarry(this, Other))
                Other.TakeDamage(5, this, Location, new Vector(0f, 0f, 1f) * 9f, "exploded");
            SetTimer(1f, false);
            Disable("bump");
            bBlockPlayers = false;
            bBlockActors = false;
        }

        /// <summary>Hub4.hub4Peeves.TakeDamage: ignored.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>Hub4.hub4Peeves.TakeSpellEffect: Flipendo (exact class) costs a hit (state shot); no return: false.</summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            if (Spell != null && Spell.GetType() == typeof(spellFlip))
            {
                hitCount = hitCount - 1;
                if (!IsInState("dieing")) GotoState("shot");
            }
            return false;
        }

        /// <summary>Hub4.hub4Peeves.AdjustAim: straight ahead.</summary>
        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget) => Rotation;

        /// <summary>Hub4.hub4Peeves.AdjustToss: at Harry, 30 below his centre.</summary>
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

        /// <summary>The four-step taunt sound counter of taunt and attackHarry (the sounds are commented out in the original).</summary>
        void NextTauntSound() => currentsound = currentsound >= 3 ? 0 : currentsound + 1;

        /// <summary>The wait loop of waitforTrigger/waitforTrigger2: 'look', every 2.4 s turn toward Harry.</summary>
        static int WaitLoop(hub4Peeves self, int pc)
        {
            switch (pc)
            {
                case 0: case 1:
                    self.LoopAnim("look");
                    self.Sleep(2.4f);
                    return 2;
                case 2:
                    self.TurnToward(self.PlayerHarry);
                    return 1;
            }
            return StateNode.Stop;
        }

        /// <summary>auto state Hub4.hub4Peeves.waitforTrigger: a trigger starts the patrol.</summary>
        public partial class waitforTrigger
        {
            /// <summary>Hub4.hub4Peeves.waitforTrigger.Trigger: patrol.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("patrol");

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.hub4Peeves.waitforTrigger code.</summary>
            public override int Code(Actor a, int pc) => WaitLoop((hub4Peeves)a, pc);
        }

        /// <summary>state Hub4.hub4Peeves.waitforTrigger2: a trigger sends him at the camera.</summary>
        public partial class waitforTrigger2
        {
            /// <summary>Hub4.hub4Peeves.waitforTrigger2.Trigger: attackcamera.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("attackcamera");

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.hub4Peeves.waitforTrigger2 code.</summary>
            public override int Code(Actor a, int pc) => WaitLoop((hub4Peeves)a, pc);
        }

        /// <summary>state Hub4.hub4Peeves.attackCamera: fly into the camera, grab it; patrol.</summary>
        public partial class attackCamera
        {
            /// <summary>
            /// Hub4.hub4Peeves.attackCamera.Tick: while hugging, move (1000 uu/s) toward the point 60 in front of / 30
            /// below the camera until within 60.
            /// </summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (hub4Peeves)a;
                if (self.hugcamera && self.pcam != null)
                {
                    self.camoffset = Rot(new Vector(60f, 0f, -30f), self.pcam.Rotation) + self.pcam.Location;
                    Vector vect = self.camoffset - self.Location;
                    if (Abs(VSize(vect)) > 60f) self.Move(Normal(vect) * (delta * 1000f));
                    else self.hugcamera = false;
                }
            }

            /// <summary>Hub4.hub4Peeves.attackCamera.findcam: the first BaseCam.</summary>
            public override void findcam(hub4Peeves self)
            {
                self.pcam = null;
                foreach (var c in self.AllActors<BaseCam>()) { self.pcam = c; break; }
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.hub4Peeves.attackCamera code: find the camera, hug it, rotating, EmotivePeeves29 (radius 10000); poll
            /// every 0.5 s until within 80; face the camera, 'grab', 0.25 s, air speed 800, patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.findcam();
                        self.hugcamera = true;
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        {
                            ObjRef o = ObjRef.None;
                            self.FindEmote("EmotivePeeves29", ref o);
                            self.snd = o;
                        }
                        self.PlaySound(self.snd, Hp1Slot.Talk, Radius: 10000f);
                        goto case 1;
                    case 1: // loop:
                        self.Sleep(0.5f);
                        return 100;
                    case 100:
                        if (Abs(VSize(self.camoffset - self.Location)) > 80f) goto case 1;
                        self.TurnToward(self.pcam);
                        return 101;
                    case 101:
                        self.PlayAnim("grab");
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.Sleep(0.25f);
                        return 103;
                    case 103:
                        self.AirSpeed = 800f;
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.hub4Peeves.taunt: fly to basestation2, then scheme at Harry until triggered.</summary>
        public partial class Taunt
        {
            /// <summary>Hub4.hub4Peeves.taunt.Trigger: patrol.</summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator) => a.GotoState("patrol");

            /// <summary>
            /// Hub4.hub4Peeves.taunt.setup: walk the navigation points until 'basestation2' (navP/destP stay on it; None
            /// when there is none).
            /// </summary>
            public override void Setup(hub4Peeves self)
            {
                self.navP = null;
                self.destP = null;
                foreach (var n in self.AllActors<NavigationPoint>())
                {
                    self.navP = n;
                    self.destP = n as baseStation;
                    if (self.destP != null && self.destP.ObjectName == "basestation2") return;
                }
                self.navP = null;
                self.destP = null;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.hub4Peeves.taunt code: fly to the station; loop: face Harry, scheme 3.5 s, 'seeharry'.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Setup();
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.MoveToward(self.navP);
                        return 100;
                    case 100:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1: // loop:
                        self.TurnToward(self.PlayerHarry);
                        return 101;
                    case 101:
                        self.LoopAnim("scheming");
                        self.Sleep(3.5f);
                        return 102;
                    case 102:
                        self.PlayAnim("seeharry");
                        self.NextTauntSound();
                        self.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.hub4Peeves.attackHarry: dance about, face Harry, scheme, then 'throwing' (absent: no state).</summary>
        public partial class attackHarry
        {
            /// <summary>
            /// Hub4.hub4Peeves.attackHarry.Tick: every 0.3 s a new random drift 200·VRand (never downward) moves him.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (hub4Peeves)a;
                self.dancetime = self.dancetime + deltatime;
                if (self.dancetime > 0.3f)
                {
                    self.randdir = 200f * self.VRand();
                    self.dancetime = 0f;
                }
                if (self.randdir.Z < 0f) self.randdir.Z = 0f;
                self.SetLocation(self.Location + (self.randdir * deltatime));
            }

            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.hub4Peeves.attackHarry code: taunt counter, the boss camera, 'attackfloat'; wait: turn to Harry,
            /// 'scheming' at 1.3, a random timer (0.1 + 2·FRand), randdir = 200·VRand, then GotoState('throwing') — a state
            /// hub4Peeves does not declare (UE1: no state; Peeves stops here, as in the original).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.NextTauntSound();
                        self.Cam?.GotoState("bossstate");
                        self.LoopAnim("attackfloat");
                        goto case 1;
                    case 1: // wait:
                        self.TurnTo(LocationOf(self.PlayerHarry));
                        return 100;
                    case 100:
                        self.PlayAnim("scheming", 1.3f);
                        self.dancetime = 0f;
                        self.SetTimer(0.1f + (self.FRand() * 2f), false);
                        self.randdir = 200f * self.VRand();
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.hub4Peeves.patrol: fly the HPath station route.</summary>
        public new partial class patrol
        {
            /// <summary>
            /// Hub4.hub4Peeves.patrol.startup: Harry; walk the navigation points until the station named
            /// stationDestination (destP/navP stay there, None when absent); navP = the point named firstPath (None).
            /// </summary>
            public override void startup(baseChar b)
            {
                var self = (hub4Peeves)b;
                self.P = StoryEngine.FirstPlayerHarry(self);
                self.destP = null;
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>())
                {
                    var st = n as baseStation;
                    if (st != null && st.ObjectName == self.stationDestination) { self.destP = st; self.navP = n; break; }
                }
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.hub4Peeves.patrol code: Tick on, startup, flying; without a first path idle; else 'walk' and from node
            /// to node (FindPath toward the station; MoveTo, impart, 0.005 s until within fNavPointColRadius); at the
            /// station PawnAtStation; no next node: idle (loop path: from the first path again).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0: // Begin:
                        self.Enable("Tick");
                        { int fv = self.FrameVersion; self.startup(); if (baseChar.Left(self, fv)) return Stop; }
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        if (self.firstPath.IsNone) goto case 2;
                        self.LoopAnim(self.walkAnimName);
                        goto case 1;
                    case 1: // moveLoop:
                        self.Next = self.FindPath(self.navP, self.stationDestination);
                        goto case 10;
                    case 10: // do {
                        self.MoveTo(LocationOf(self.navP));
                        return 11;
                    case 11:
                        self.impartInformation();
                        self.Sleep(0.005f);
                        return 12;
                    case 12: // } until (...)
                        if (!(VSize(self.Location - LocationOf(self.navP)) < self.fNavPointColRadius)) goto case 10;
                        if (self.destP != null && self.destP == self.navP)
                        {
                            int fv = self.FrameVersion;
                            self.PawnAtStation();
                            if (baseChar.Left(self, fv)) return Stop;
                        }
                        self.navP = self.Next as NavigationPoint;
                        if (self.navP == null) goto case 2;
                        goto case 20;
                    case 2: // idleLoop: while (true) { ... }
                        self.LoopAnim(self.idleAnimName);
                        self.impartInformation();
                        self.Sleep(self.SpeechTime);
                        return 21;
                    case 21:
                        self.SpeechTime = 0f;
                        self.Sleep(0.5f);
                        return 22;
                    case 22:
                        if (self.bLoopPath)
                        {
                            self.navP = null;
                            foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                            goto case 20;
                        }
                        goto case 2;
                    case 20:
                        self.Next = null;
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.hub4Peeves.atStation: face the station, pause, take its next entry and behaviour.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.hub4Peeves.atStation code: rotating to the station's rotation; its pause; the next route entry; then
            /// by the new entry's behaviour: BH_Die destroys him, BH_Idle2 taunts (attackHarry), BH_Idle1 waits for a
            /// second trigger (waitfortrigger2); else patrol on.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        if (self.destP == null) { self.GotoState("patrol"); return Stop; }
                        self.DesiredRotation = self.destP.Rotation;
                        self.Sleep(self.destP.aiData[Idx(self.stationNumber)].PauseTime);
                        return 1;
                    case 1:
                        {
                            var d = self.destP.aiData[Idx(self.stationNumber)];
                            self.stationDestination = d.stationDestination;
                            self.pathType = d.pathType;
                            self.firstPath = d.firstPath;
                            self.stationNumber = d.nextStationGroup;
                            var b = self.destP.aiData[Idx(self.stationNumber)].Behavior;
                            if (b == baseStation.EBehavior.BH_Die) { self.Destroy(); return Stop; }
                            if (b == baseStation.EBehavior.BH_Idle2)
                            {
                                self.orbitcount = self.orbitcount + 1;
                                self.GotoState("attackHarry");
                                return Stop;
                            }
                            if (b == baseStation.EBehavior.BH_Idle1) { self.GotoState("waitfortrigger2"); return Stop; }
                            self.GotoState("patrol");
                            return Stop;
                        }
                }
                return Stop;
            }

            /// <summary>Static arrays clamp an out-of-range index (UnrealScript logs and clamps).</summary>
            static int Idx(int i) => i < 0 ? 0 : (i > 3 ? 3 : i);
        }

        /// <summary>state Hub4.hub4Peeves.shot: 'hit', then dieing at 0 hits, else patrol.</summary>
        public partial class shot
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Hub4.hub4Peeves.shot code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("hit");
                        self.FinishAnim();
                        return 1;
                    case 1:
                        if (self.hitCount <= 0f) { self.GotoState("dieing"); return Stop; }
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Hub4.hub4Peeves.dieing: release the camera, trigger Event, fly off on the exit path.</summary>
        public partial class dieing
        {
            /// <summary>Hub4.hub4Peeves.dieing.causetrigger: trigger every actor tagged Event.</summary>
            public override void causetrigger(hub4Peeves self)
            {
                if (self.Event.IsNone) return;
                foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self, self.Instigator);
            }

            /// <summary>Hub4.hub4Peeves.dieing.findpstart: navP = the point named firstPath (None).</summary>
            public override void findpstart(hub4Peeves self)
            {
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Hub4.hub4Peeves.dieing code: standard camera, Harry no longer under attack, no world collision, flying at
            /// 100, trigger Event, the exit route, face its first point, 1 s, patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (hub4Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Cam?.GotoState("standardstate");
                        if (self.PlayerHarry != null) self.PlayerHarry.underAttack = false;
                        self.bCollideWorld = false;
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.AirSpeed = 100f;
                        { int fv = self.FrameVersion; self.causetrigger(); if (baseChar.Left(self, fv)) return Stop; }
                        self.stationDestination = self.exitstationdestination;
                        self.pathType = self.exitpathtype;
                        self.firstPath = self.exitfirstPath;
                        self.findpstart();
                        self.TurnToward(self.navP);
                        return 1;
                    case 1:
                        self.Sleep(1f);
                        return 2;
                    case 2:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
