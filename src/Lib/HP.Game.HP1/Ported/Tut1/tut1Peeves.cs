using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Tut1
{
    /// <summary>
    /// Hand port of Tut1.tut1Peeves (work/hp1/src/Tut1/tut1Peeves.uc), Peeves in the Lev_Tut1 corridor: waits, flies a
    /// station path (FindPath over the HPath network) when triggered, grabs the camera (cutscenepee), taunts, patrols
    /// the stations, reacts to Flipendo (4 hits). Spec: docs/specs/hp1-cutscenes.md §5.
    /// State code: a GotoState inside a called function ends the code (baseChar.Left).
    /// </summary>
    public partial class tut1Peeves
    {
        /// <summary>Tut1.tut1Peeves.GetHealth: hitCount / 4.</summary>
        public override float GetHealth() => hitCount / 4f;

        /// <summary>
        /// Tut1.tut1Peeves.PostBeginPlay: a wand selected on spellPeevesThrow; the orbit point by name.
        /// Not modelled: Pawn.AddInventory / Weapon.WeaponSet (HP.Sim has no inventory chain; the wand only throws in the
        /// unreachable attackHarry/throwing branch).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            TrailFX = null;
            var weap = Spawn<baseWand>();
            if (weap != null)
            {
                weap.BecomeItem();
                weap.GiveAmmo(this);
                weap.SelectSpell(typeof(spellpeevesthrow));
            }
            orbitact = null;
            foreach (var a in AllActors<Actor>()) if (a.ObjectName == orbitPoint) { orbitact = a; break; }
            curAttackPoint = 0;
        }

        /// <summary>Tut1.tut1Peeves.Destroyed: shut the trail down.</summary>
        public override void Global_Destroyed() => TrailFX?.Shutdown();

        /// <summary>Tut1.tut1Peeves.Timer: bumpable and blocking again.</summary>
        public override void Global_Timer()
        {
            Enable("bump");
            bBlockPlayers = true;
            bBlockActors = true;
        }

        /// <summary>Tut1.tut1Peeves.Bump: hurts Harry (5); one second unblocking and without bumps.</summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other == PlayerHarry) PlayerHarry.TakeDamage(5, this, Location, new Vector(0f, 0f, 1f) * 9f, "exploded");
            SetTimer(1f, false);
            Disable("bump");
            bBlockPlayers = false;
            bBlockActors = false;
        }

        /// <summary>Tut1.tut1Peeves.TakeDamage: ignored.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>Tut1.tut1Peeves.TakeSpellEffect: Flipendo costs a hit and shows the hit reaction (state 'shot').</summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            if (Spell is spellFlip)
            {
                hitCount = hitCount - 1;
                if (!IsInState("dieing")) GotoState("shot");
            }
            return false;
        }

        /// <summary>Tut1.tut1Peeves.AdjustAim: straight ahead.</summary>
        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget) => Rotation;

        /// <summary>Tut1.tut1Peeves.AdjustToss: at Harry, 30 below his centre.</summary>
        public virtual Rotator AdjustToss(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget)
        {
            if ((Actor)this != PlayerHarry)
            {
                Vector loc = PlayerHarry.Location;
                loc.Z -= 30f;
                return ToRotator(loc - Location);
            }
            return Rotation;
        }

        // ---- shared pieces of the state code ----

        void Talk(string id)
        {
            string s = "";
            ObjRef o = ObjRef.None;
            FindDialog(id, ref o, ref s);
            snd = o; Str = s;
            PlaySound(snd, Hp1Slot.Talk, Radius: 10000f);
        }

        void Emote(string id)
        {
            ObjRef o = ObjRef.None;
            FindEmote(id, ref o);
            snd = o;
            PlaySound(snd, Hp1Slot.Talk, Radius: 10000f);
        }

        /// <summary>The emote cycle of patrol/obspatrol (currentSound2).</summary>
        void PatrolEmote()
        {
            switch (currentsound2)
            {
                case 0: Emote("EmotivePeeves19"); currentsound2 = 1; break;
                case 1: Emote("EmotivePeeves20"); currentsound2 = 2; break;
                case 2: Emote("EmotivePeeves21"); currentsound2 = 3; break;
                default: Emote("EmotivePeeves22"); currentsound2 = 0; break;
            }
        }

        /// <summary>startup of patrol/obspatrol: Harry, the station (foreach semantics), the first path node, the trail.</summary>
        void PatrolStartup()
        {
            P = StoryEngine.FirstPlayerHarry(this);
            navP = null; destP = null;
            foreach (var n in AllActors<NavigationPoint>())
            {
                navP = n;
                destP = n as baseStation;
                if (destP != null && destP.ObjectName == stationDestination) break;
                navP = null;
            }
            navP = null;
            foreach (var n in AllActors<NavigationPoint>()) if (n.ObjectName == firstPath) { navP = n; break; }
            TrailFX = (HPParticle.PeevesTrail)Spawn(typeof(HPParticle.PeevesTrail), null, default, Location);
            if (TrailFX != null)
            {
                TrailFX.SetPhysics(EPhysics.PHYS_Trailer);
                TrailFX.SetOwner(this);
                // AttachToOwner (KW native): the trail follows its owner through PHYS_Trailer.
            }
        }

        /// <summary>
        /// The moveLoop shared by patrol and obspatrol: next = FindPath(navP, stationDestination); MoveTo navP until
        /// within fNavPointColRadius; at the station PawnAtStation; continue with next, or idle.
        /// pc layout: 1 moveLoop head (after the state-specific prologue), 2 do-body, 3 after MoveTo, 4 after sleep,
        /// 5 idleLoop, 6/7 idle sleeps.
        /// </summary>
        static int PatrolLoop(tut1Peeves self, StateNode node, int pc, int codePc)
        {
            switch (pc)
            {
                case 1:
                    self.Next = self.FindPath(self.navP, self.stationDestination);
                    self.PlayerHarry.ClientMessage("next in patrol is " + self.Next);
                    goto case 2;
                case 2:
                    self.MoveTo(self.navP != null ? self.navP.Location : Vector.Zero);
                    return 3;
                case 3:
                    self.impartInformation();
                    self.Sleep(0.005f);
                    return 4;
                case 4:
                    if (!(VSize(self.Location - (self.navP != null ? self.navP.Location : Vector.Zero)) < self.fNavPointColRadius)) goto case 2;
                    if (self.destP != null && self.destP == self.navP)
                    {
                        int fv = self.FrameVersion;
                        self.PawnAtStation();
                        if (baseChar.Left(self, fv)) return StateNode.Stop;
                    }
                    self.navP = self.Next as NavigationPoint;
                    if (self.navP == null) goto case 5;
                    self.Next = null;
                    return -1; // back to the state's moveLoop label
                case 5: // idleLoop
                    self.LoopAnim(self.idleAnimName);
                    self.impartInformation();
                    self.Sleep(self.SpeechTime);
                    return 6;
                case 6:
                    self.SpeechTime = 0f;
                    self.Sleep(0.5f);
                    return 7;
                case 7:
                    if (self.bLoopPath)
                    {
                        self.navP = null;
                        foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                        self.Next = null;
                        return -1;
                    }
                    goto case 5;
            }
            return StateNode.Stop;
        }

        /// <summary>auto state Tut1.tut1Peeves.waitforTrigger: look around, face Harry; a trigger starts the patrol.</summary>
        public partial class waitforTrigger
        {
            /// <summary>Tut1.tut1Peeves.waitforTrigger.Trigger: patrol.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("patrol");

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                    case 1:
                        self.LoopAnim("look");
                        self.Sleep(1.4f);
                        return 2;
                    case 2:
                        self.TurnToward(self.PlayerHarry);
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.tut1Peeves.waitforTrigger2 (at baseStation1): hover facing Harry; a trigger: attackCamera.</summary>
        public partial class waitforTrigger2
        {
            /// <summary>Tut1.tut1Peeves.waitforTrigger2.Trigger: attackcamera.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("attackcamera");

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1:
                        self.LoopAnim("look");
                        self.Sleep(0.4f);
                        return 2;
                    case 2:
                        self.TurnToward(self.PlayerHarry);
                        return 3;
                    case 3:
                        self.MoveTo(self.Location);
                        return 4;
                    case 4:
                        self.PlayerHarry.ClientMessage("in waiting peeves 2");
                        goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.tut1Peeves.attackCamera: fly into the camera, grab it, start the cutscenepee cut scene, taunt.</summary>
        public partial class attackCamera
        {
            /// <summary>
            /// Tut1.tut1Peeves.attackCamera.Tick: while hugging, move (1000 uu/s) toward the point 60 in front of / 30
            /// below the camera until within 60.
            /// </summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (tut1Peeves)a;
                if (self.hugcamera)
                {
                    var c = new Vector(60f, 0f, -30f);
                    c = Rot(c, self.pcam.Rotation);
                    self.camoffset = c + self.pcam.Location;
                    Vector vect = self.camoffset - self.Location;
                    if (Abs(VSize(vect)) > 60f) self.Move(Normal(vect) * (delta * 1000f));
                    else self.hugcamera = false;
                }
            }

            /// <summary>Tut1.tut1Peeves.attackCamera.findcam: the first BaseCam.</summary>
            public override void findcam(tut1Peeves self)
            {
                self.pcam = null;
                foreach (var c in self.AllActors<BaseCam>()) { self.pcam = c; break; }
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.findcam();
                        self.Opacity = 1f;
                        self.hugcamera = true;
                        self.pcam.GotoState("cutstate");
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1:
                        self.TurnToward(self.pcam);
                        return 10;
                    case 10:
                        self.Sleep(0.5f);
                        return 11;
                    case 11:
                        if (Abs(VSize(self.camoffset - self.Location)) > 80f) goto case 1;
                        self.Talk("111Peeves1");
                        self.TurnToward(self.pcam);
                        return 12;
                    case 12:
                        self.PlayAnim("grab");
                        self.FinishAnim();
                        return 13;
                    case 13:
                        self.Sleep(0.75f);
                        return 14;
                    case 14:
                        self.AirSpeed = 200f;
                        self.pcam.GotoState("standardstate");
                        self.Sleep(0.5f);
                        return 15;
                    case 15:
                        self.TriggerEvent("cutscenepee", self, self);
                        self.GotoState("taunt");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.tut1Peeves.taunt: fly to basestation2 and taunt Harry in a loop; a trigger: obspatrol.</summary>
        public partial class Taunt
        {
            /// <summary>Tut1.tut1Peeves.taunt.Trigger: obspatrol.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("obspatrol");

            /// <summary>Tut1.tut1Peeves.taunt.setup: navP/destP = the station named basestation2 (None when absent).</summary>
            public override void Setup(tut1Peeves self)
            {
                self.navP = null; self.destP = null;
                foreach (var n in self.AllActors<NavigationPoint>())
                {
                    self.navP = n;
                    self.destP = n as baseStation;
                    if (self.destP != null && self.destP.ObjectName == "basestation2") return;
                }
                self.navP = null;
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Setup();
                        self.Opacity = 1f;
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.PlayerHarry.ClientMessage("moving to " + self.navP);
                        self.MoveToward(self.navP);
                        return 10;
                    case 10:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1:
                        self.TurnToward(self.PlayerHarry);
                        return 11;
                    case 11:
                        self.LoopAnim("scheming");
                        self.Sleep(5.5f);
                        return 12;
                    case 12:
                        self.PlayAnim("seeharry");
                        switch (self.currentsound)
                        {
                            case 0: self.Talk("111Peeves3"); self.currentsound = 1; break;
                            case 1: self.Talk("111Peeves2"); self.currentsound = 2; break;
                            case 2: self.Talk("111Peeves4"); self.currentsound = 3; break;
                            case 3: self.Talk("111Peeves5"); self.currentsound = 0; break;
                        }
                        self.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.tut1Peeves.attackHarry (station behaviour BH_Idle2; none in Lev_Tut1): dance around Harry.</summary>
        public partial class attackHarry
        {
            /// <summary>Tut1.tut1Peeves.attackHarry.Tick: a new random direction (VRand·200, never down) every 0.3 s.</summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (tut1Peeves)a;
                self.dancetime = self.dancetime + deltatime;
                if (self.dancetime > 0.3f)
                {
                    self.randdir = self.VRand() * 200f;
                    self.dancetime = 0f;
                }
                if (self.randdir.Z < 0f) self.randdir.Z = 0f;
                self.SetLocation(self.Location + self.randdir * deltatime);
            }

            static readonly string[] _labels = { "Begin", "wait" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Opacity = 1f;
                        self.currentsound = (self.currentsound + 1) % 4;
                        self.Cam.GotoState("bossstate");
                        self.LoopAnim("attackfloat");
                        goto case 1;
                    case 1:
                        self.TurnTo(self.PlayerHarry.Location);
                        return 10;
                    case 10:
                        self.PlayAnim("scheming", 1.3f);
                        self.dancetime = 0f;
                        self.SetTimer(0.1f + self.FRand() * 2f, false);
                        self.randdir = self.VRand() * 200f;
                        self.FinishAnim();
                        return 11;
                    case 11:
                        // 'throwing' is not a state of tut1Peeves: Peeves ends in no state (faithful).
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut1.tut1Peeves.patrol: fly the station path (FindPath) with the trail, then the station.</summary>
        public new partial class patrol
        {
            /// <summary>Tut1.tut1Peeves.patrol.startup.</summary>
            public override void startup(baseChar s) => ((tut1Peeves)s).PatrolStartup();

            /// <summary>Tut1.tut1Peeves.patrol.EndState: shut the trail down; baseChar's patrol EndState.</summary>
            public override void EndState(Actor a)
            {
                ((tut1Peeves)a).TrailFX?.Shutdown();
                base.EndState(a);
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;
            // labels: 0 Begin, 1 moveLoop (= PatrolLoop pc 1), 2 idleLoop (= PatrolLoop pc 5); 100+ = PatrolLoop pcs.

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                if (pc == 0)
                {
                    self.Enable("Tick");
                    self.startup();
                    self.AirSpeed = 130f;
                    self.Opacity = 0.3f;
                    self.SetPhysics(EPhysics.PHYS_Flying);
                    self.PatrolEmote();
                    self.PlaySound(self.snd, Hp1Slot.Talk, Radius: 10000f);
                    if (self.firstPath.IsNone) return Run(self, 5, pc);
                    self.LoopAnim("float");
                    return Run(self, 1, pc);
                }
                if (pc == 1) return Run(self, 1, pc);
                if (pc == 2) return Run(self, 5, pc);
                return Run(self, pc - 100, pc);
            }

            int Run(tut1Peeves self, int lp, int codePc)
            {
                int r = PatrolLoop(self, this, lp, codePc);
                if (r == -1) return 1;
                return r == Stop ? Stop : r + 100;
            }
        }

        /// <summary>state Tut1.tut1Peeves.obspatrol: like patrol, an emote per path node, more opaque near Harry.</summary>
        public partial class obspatrol
        {
            /// <summary>Tut1.tut1Peeves.obspatrol.startup.</summary>
            public override void startup(baseChar s) => ((tut1Peeves)s).PatrolStartup();

            /// <summary>Tut1.tut1Peeves.obspatrol.EndState: shut the trail down; then the inherited EndState.</summary>
            public override void EndState(Actor a)
            {
                ((tut1Peeves)a).TrailFX?.Shutdown();
                base.EndState(a);
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                if (pc == 0)
                {
                    self.Enable("Tick");
                    self.startup();
                    self.AirSpeed = 120f;
                    self.SetPhysics(EPhysics.PHYS_Flying);
                    self.PlaySound(self.snd, Hp1Slot.Talk, Radius: 10000f);
                    if (self.firstPath.IsNone) return Run(self, 5, pc);
                    self.LoopAnim("float");
                }
                if (pc <= 1)
                {
                    self.PatrolEmote();
                    self.Opacity = VSize(self.Location - self.PlayerHarry.Location) > 150f ? 0.6f : 1f;
                    return Run(self, 1, pc);
                }
                if (pc == 2) return Run(self, 5, pc);
                return Run(self, pc - 100, pc);
            }

            int Run(tut1Peeves self, int lp, int codePc)
            {
                int r = PatrolLoop(self, this, lp, codePc);
                if (r == -1) return 1;
                return r == Stop ? Stop : r + 100;
            }
        }

        /// <summary>state Tut1.tut1Peeves.atStation: face the station, pause, take its next entry, then by behaviour.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.DesiredRotation = self.destP.Rotation;
                        self.Sleep(self.destP.aiData[self.stationNumber].PauseTime);
                        return 1;
                    case 1:
                        {
                            var d = self.destP.aiData[self.stationNumber];
                            self.stationDestination = d.stationDestination;
                            self.pathType = d.pathType;
                            self.firstPath = d.firstPath;
                            self.stationNumber = d.nextStationGroup;
                            var b = self.destP.aiData[self.stationNumber].Behavior;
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
        }

        /// <summary>state Tut1.tut1Peeves.shot: hit emote and animation; dead after the 4th hit, else patrol.</summary>
        public partial class shot
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Emote("EmotivePeeves15");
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

        /// <summary>state Tut1.tut1Peeves.dieing: release the camera, trigger Event, fly off along the exit path.</summary>
        public partial class dieing
        {
            /// <summary>Tut1.tut1Peeves.dieing.causetrigger: Trigger(self, Instigator) on every actor tagged Event.</summary>
            public override void causetrigger(tut1Peeves self)
            {
                if (self.Event.IsNone) return;
                foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self, self.Instigator);
            }

            /// <summary>Tut1.tut1Peeves.dieing.findpstart: navP = the node named firstPath (None when absent).</summary>
            public override void findpstart(tut1Peeves self)
            {
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (tut1Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Cam.GotoState("standardstate");
                        self.PlayerHarry.underAttack = false;
                        self.bCollideWorld = false;
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.AirSpeed = 200f;
                        self.causetrigger();
                        self.Talk("111Peeves7");
                        self.stationDestination = self.exitstationdestination;
                        self.pathType = self.exitpathtype;
                        self.firstPath = self.exitfirstPath;
                        self.findpstart();
                        self.PlayerHarry.ClientMessage("move toward " + self.navP);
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
