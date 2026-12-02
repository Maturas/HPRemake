using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Tut3
{
    /// <summary>
    /// Hand port of Tut3.tut3Peeves (work/hp1/src/Tut3/tut3Peeves.uc), the Peeves fight on Lev_Tut3b's landing (M4.1):
    /// triggered, he takes the boss camera, flies into the camera, grabs it and taunts, then patrols the station path;
    /// at each station he taunts (attackHarry) and throws at Harry (spellpeevesthrow); Flipendo outside the patrol costs
    /// him a hit (shot); at 0 he leaves (dieing: releases the camera, triggers Event, flies off on the exit path).
    /// State code: a GotoState inside a called function ends the code (baseChar.Left).
    /// </summary>
    public partial class tut3Peeves
    {
        /// <summary>Tut3.tut3Peeves.GetHealth: hitCount / 4.</summary>
        public override float GetHealth() => hitCount / 4f;

        /// <summary>
        /// Tut3.tut3Peeves.PostBeginPlay: Super; a wand (his only weapon: owner + Weapon, as Pawn.AddInventory +
        /// Weapon.WeaponSet do for the first weapon) selected on spellPeevesThrow; the orbit point by name.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            TrailFX = null;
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

        /// <summary>Tut3.tut3Peeves.Timer: bumpable and blocking again.</summary>
        public override void Global_Timer()
        {
            Enable("bump");
            bBlockPlayers = true;
            bBlockActors = true;
        }

        /// <summary>
        /// Tut3.tut3Peeves.Bump: hurts the player Harry (10); one second unblocking and without bumps. Not the original
        /// (co-op): any player Harry bumping him is hurt (the original compares with playerharry only).
        /// </summary>
        public override void Global_Bump(Actor Other)
        {
            if (Other == PlayerHarry || (Other is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0))
                Other.TakeDamage(10, this, Location, new Vector(0f, 0f, 1f) * 9f, "exploded");
            SetTimer(1f, false);
            Disable("bump");
            bBlockPlayers = false;
            bBlockActors = false;
        }

        /// <summary>Tut3.tut3Peeves.TakeDamage: ignored.</summary>
        public override void Global_TakeDamage(int Damage, Pawn EventInstigator, Vector HitLocation, Vector Momentum, Name DamageType) { }

        /// <summary>Tut3.tut3Peeves.TakeSpellEffect: Flipendo (exact class) costs a hit (state shot); no return: false.</summary>
        public override bool Global_TakeSpellEffect(baseSpell Spell)
        {
            if (Spell != null && Spell.GetType() == typeof(spellFlip))
            {
                hitCount = hitCount - 1;
                if (!IsInState("dieing")) GotoState("shot");
            }
            return false;
        }

        /// <summary>Tut3.tut3Peeves.AdjustAim: straight ahead (his throws fly along his rotation).</summary>
        public virtual Rotator AdjustAim(float ProjSpeed, Vector projStart, int AimError, bool bLeadTarget, bool bWarnTarget) => Rotation;

        /// <summary>Tut3.tut3Peeves.AdjustToss: at Harry, 30 below his centre.</summary>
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

        // ---- shared pieces of the state code ----

        void Talk(string id)
        {
            string s = "";
            ObjRef o = ObjRef.None;
            FindDialog(id, ref o, ref s);
            snd = o; Str = s;
            PlaySound(snd, Hp1Slot.Talk, Radius: 10000f);
        }

        void EmoteSnd(string id)
        {
            ObjRef o = ObjRef.None;
            FindEmote(id, ref o);
            snd = o;
            PlaySound(snd, Hp1Slot.Talk, Radius: 10000f);
        }

        /// <summary>The boss-camera hand-over shared by waitforTrigger.Trigger, attackHarry and orbit.</summary>
        void TakeBossCam()
        {
            Cam?.GotoState("bossstate");
            if (PlayerHarry != null)
            {
                PlayerHarry.BossTarget = this;
                if (PlayerHarry.Cam != null) PlayerHarry.Cam.DirectionActor = null;
            }
        }

        /// <summary>
        /// The moveLoop of patrol: next = FindPath(navP, stationDestination); MoveTo navP (impart, 0.005 s) until within
        /// 200; at the station PawnAtStation; continue with next, or idle. pc: 1 head, 2 MoveTo, 3/4 after it, 5.. idle.
        /// </summary>
        int PatrolLoop(int pc)
        {
            switch (pc)
            {
                case 1:
                    Next = FindPath(navP, stationDestination);
                    goto case 2;
                case 2:
                    MoveTo(navP != null ? navP.Location : Vector.Zero);
                    return 3;
                case 3:
                    impartInformation();
                    Sleep(0.005f);
                    return 4;
                case 4:
                    if (!(VSize(Location - (navP != null ? navP.Location : Vector.Zero)) < 200f)) goto case 2;
                    if (destP != null && destP == navP)
                    {
                        int fv = FrameVersion;
                        PawnAtStation();
                        if (baseChar.Left(this, fv)) return StateNode.Stop;
                    }
                    navP = Next as NavigationPoint;
                    if (navP == null) goto case 5;
                    Next = null;
                    return -1;
                case 5: // idleLoop: while (true)
                    LoopAnim(idleAnimName, 0.7f);
                    impartInformation();
                    Sleep(SpeechTime);
                    return 6;
                case 6:
                    SpeechTime = 0f;
                    Sleep(0.5f);
                    return 7;
                case 7:
                    if (bLoopPath)
                    {
                        navP = null;
                        foreach (var n in AllActors<NavigationPoint>()) if (n.ObjectName == firstPath) { navP = n; break; }
                        Next = null;
                        return -1;  // break out of the while; next = none; goto moveLoop
                    }
                    goto case 5;
            }
            return StateNode.Stop;
        }

        /// <summary>auto state Tut3.tut3Peeves.waitforTrigger: face Harry every 2.4 s; a trigger starts the fight.</summary>
        public partial class waitforTrigger
        {
            /// <summary>
            /// Tut3.tut3Peeves.waitforTrigger.Trigger: boss camera, Harry's boss is Peeves (under attack by him), then
            /// attackCamera.
            /// </summary>
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (tut3Peeves)a;
                self.TakeBossCam();
                if (self.PlayerHarry != null)
                {
                    self.PlayerHarry.underAttack = true;
                    self.PlayerHarry.attacker = self;
                }
                self.GotoState("attackCamera");
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.waitforTrigger code: every 2.4 s turn toward Harry.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0: case 1: self.Sleep(2.4f); return 2;
                    case 2: self.TurnToward(self.PlayerHarry); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state() Tut3.tut3Peeves.waitforTriggerLumos (Lev3_Lumos): a trigger starts the patrol.</summary>
        public partial class waitforTriggerLumos
        {
            /// <summary>Tut3.tut3Peeves.waitforTriggerLumos.Trigger: patrol.</summary>
            public override void Trigger(Actor self, Actor Other, Pawn EventInstigator) => self.GotoState("patrol");

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.waitforTriggerLumos code: every 2.4 s turn toward Harry.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0: case 1: self.Sleep(2.4f); return 2;
                    case 2: self.TurnToward(self.PlayerHarry); return 1;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.attackCamera: fly into the camera, grab it, taunt; then the boss camera and patrol.</summary>
        public partial class attackCamera
        {
            /// <summary>
            /// Tut3.tut3Peeves.attackCamera.Tick: while hugging, move (1000 uu/s) toward the point 60 in front of / 30
            /// below the camera until within 60.
            /// </summary>
            public override void Tick(Actor a, float delta)
            {
                var self = (tut3Peeves)a;
                if (self.hugcamera && self.pcam != null)
                {
                    var c = Rot(new Vector(60f, 0f, -30f), self.pcam.Rotation);
                    self.camoffset = c + self.pcam.Location;
                    Vector vect = self.camoffset - self.Location;
                    if (Abs(VSize(vect)) > 60f) self.Move(Normal(vect) * (delta * 1000f));
                    else self.hugcamera = false;
                }
            }

            /// <summary>Tut3.tut3Peeves.attackCamera.findcam: the first BaseCam.</summary>
            public override void findcam(tut3Peeves self)
            {
                self.pcam = null;
                foreach (var c in self.AllActors<BaseCam>()) { self.pcam = c; break; }
            }

            /// <summary>
            /// Tut3.tut3Peeves.attackCamera.BeginState: Tick off (until the code turns it on), find the camera, hug it,
            /// float, say EmotivePeeves22.
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (tut3Peeves)a;
                self.Disable("tick");
                self.findcam();
                self.hugcamera = true;
                self.LoopAnim("Float", 0.7f);
                self.Talk("EmotivePeeves22");
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut3.tut3Peeves.attackCamera code: after 1 s Tick on, the camera to its cut state, rotating; poll every 0.5 s
            /// until within 80 of the hug point; Peeves_001, face the camera, 'grab', float; 2.2 s; air speed 800, boss
            /// camera, patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(1f);
                        return 100;
                    case 100:
                        self.Enable("tick");
                        self.pcam?.GotoState("cutstate");
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        goto case 1;
                    case 1: // loop:
                        self.Sleep(0.5f);
                        return 101;
                    case 101:
                        if (Abs(VSize(self.camoffset - self.Location)) > 80f) goto case 1;
                        self.Talk("Peeves_001");
                        self.TurnToward(self.pcam);
                        return 102;
                    case 102:
                        self.PlayAnim("grab");
                        self.FinishAnim();
                        return 103;
                    case 103:
                        self.LoopAnim("Float", 0.7f);
                        self.Sleep(2.2f);
                        return 104;
                    case 104:
                        self.AirSpeed = 800f;
                        self.pcam?.GotoState("Bossstate");
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.attackHarry: taunt (one of four lines in turn), boss camera, then throw.</summary>
        public partial class attackHarry
        {
            /// <summary>
            /// Tut3.tut3Peeves.attackHarry.Tick: every 0.5 s reset the drift to (0,0,−50); each tick the drift is turned by
            /// (pitch 1000, roll 1000) and moves him (randdir·dt).
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (tut3Peeves)a;
                self.dancetime = self.dancetime - deltatime;
                if (self.dancetime < 0f)
                {
                    self.dancetime = 0.5f;
                    self.orbitrot.Pitch = 1000;
                    self.orbitrot.Yaw = 0;
                    self.orbitrot.Roll = 1000;
                    self.randdir = new Vector(0f, 0f, -50f);
                }
                self.randdir = Rot(self.randdir, self.orbitrot);
                self.SetLocation(self.Location + (self.randdir * deltatime));
            }

            static readonly string[] _labels = { "begin", "wait" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut3.tut3Peeves.attackHarry code: a taunt line and animation by currentSound (0..3); boss camera; wait:
            /// turn to Harry until not animating; drift reset, a random timer (0.1 + FRand), randdir = 200·VRand; throwing.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        switch (self.currentsound)
                        {
                            case 0: self.Talk("111Peeves3"); self.PlayAnim("scheming", 1.3f); self.currentsound = 1; break;
                            case 1: self.Talk("111Peeves2"); self.PlayAnim("look"); self.currentsound = 2; break;
                            case 2: self.Talk("111Peeves4"); self.PlayAnim("scheming", 1.3f); self.currentsound = 3; break;
                            default: self.Talk("111Peeves5"); self.PlayAnim("look"); self.currentsound = 0; break;
                        }
                        self.TakeBossCam();
                        goto case 1;
                    case 1: // wait:
                        self.TurnTo(LocationOf(self.PlayerHarry));
                        return 100;
                    case 100:
                        if (self.IsAnimating()) goto case 1;
                        self.dancetime = 0f;
                        self.SetTimer(0.1f + (self.FRand() * 1f), false);
                        self.randdir = 200f * self.VRand();
                        self.GotoState("throwing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.throwing: turn to Harry, throw (spellpeevesthrow at him), back to patrol.</summary>
        public partial class throwing
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.throwing code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.TurnTo(LocationOf(self.PlayerHarry));
                        return 100;
                    case 100:
                        self.PlayAnim("throwobject1");
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.Target = self.PlayerHarry;
                        (self.Weapon as baseWand)?.forcespell(self.PlayerHarry);
                        self.LoopAnim("throwobject2");
                        self.FinishAnim();
                        return 102;
                    case 102:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.orbit (no station sends him here in Lev_Tut3b: kept for completeness).</summary>
        public partial class orbit
        {
            /// <summary>
            /// Tut3.tut3Peeves.orbit.Tick: circle the orbit point at max(orbitDistance, its distance to Harry), turning at
            /// most 2600·dt yaw units, 500 uu/s; blocked → fly and patrol; at the spot (within 10) the orbit angle moves on.
            /// </summary>
            public override void Tick(Actor a, float deltatime)
            {
                var self = (tut3Peeves)a;
                if (self.orbitact == null || self.PlayerHarry == null) return; // accessed none
                float ydiff = VSize(self.orbitact.Location - self.PlayerHarry.Location);
                Vector loc = new Vector(ydiff > self.orbitDistance ? ydiff : self.orbitDistance, 0f, 0f);
                loc = Rot(loc, self.orbitrot);
                loc = loc + self.orbitact.Location;
                Vector newvec = loc - self.Location;
                Rotator newrot = ToRotator(newvec);
                ydiff = newrot.Yaw - self.Rotation.Yaw;
                ydiff = ydiff * deltatime;
                if (ydiff > 2600f) ydiff = 2600f;
                if (ydiff < -2600f) ydiff = -2600f;
                newrot.Yaw = Int(self.Rotation.Yaw + ydiff);
                self.SetRotation(newrot);
                Vector oldlocation = self.Location;
                self.Move(Normal(newvec) * (500f * deltatime));
                if (VSize(oldlocation - self.Location) < 1f)
                {
                    self.SetPhysics(EPhysics.PHYS_Flying);
                    self.GotoState("patrol");
                    return;
                }
                if (VSize(newvec) < 10f) self.orbitrot.Yaw = self.orbitrot.Yaw + 10000;
            }

            static readonly string[] _labels = { "begin", "spotLoop" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.orbit code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.orbitStartYaw = self.Rotation.Yaw;
                        self.Cam?.GotoState("standardstate");
                        if (self.PlayerHarry != null) self.PlayerHarry.BossTarget = self;
                        self.SetPhysics(EPhysics.PHYS_None);
                        self.LoopAnim("scheming");
                        self.Sleep(self.orbitTime);
                        return 1;
                    case 1: // spotLoop:
                        if (Abs((self.orbitrot.Yaw & 65536) - (Int(self.orbitStartYaw) & 65536)) > 1000f)
                        {
                            self.Sleep(0.1f);
                            return 1;
                        }
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.TakeBossCam();
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.patrol: translucent, fly the station path; spells do nothing here.</summary>
        public new partial class patrol
        {
            /// <summary>Tut3.tut3Peeves.patrol.TakeSpellEffect: no damage while patrolling (no return: false).</summary>
            public override bool TakeSpellEffect(baseChar self, baseSpell Spell) => false;

            /// <summary>
            /// Tut3.tut3Peeves.patrol.startup: Harry (first player baseHarry, not self), the station named
            /// stationDestination (foreach semantics: the last node when none matches), the first path node, the trail.
            /// </summary>
            public override void startup(baseChar s)
            {
                var self = (tut3Peeves)s;
                self.P = StoryEngine.FirstPlayerHarry(self);
                self.navP = null; self.destP = null;
                foreach (var n in self.AllActors<NavigationPoint>())
                {
                    self.navP = n;
                    self.destP = n as baseStation;
                    if (self.destP != null && self.destP.ObjectName == self.stationDestination) break;
                }
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
                self.TrailFX = (HPParticle.PeevesTrail)self.Spawn(typeof(HPParticle.PeevesTrail), null, default, self.Location);
                if (self.TrailFX != null)
                {
                    self.TrailFX.SetPhysics(EPhysics.PHYS_Trailer);
                    self.TrailFX.SetOwner(self);
                    // AttachToOwner (KW native): the trail follows its owner through PHYS_Trailer.
                }
            }

            /// <summary>Tut3.tut3Peeves.patrol.EndState: the trail shuts down; Super.EndState (baseChar's patrol).</summary>
            public override void EndState(Actor a)
            {
                ((tut3Peeves)a).TrailFX?.Shutdown();
                base.EndState(a);
            }

            static readonly string[] _labels = { "Begin", "moveLoop", "idleLoop" };
            public override string[] Labels => _labels;

            /// <summary>
            /// Tut3.tut3Peeves.patrol code: Tick on, startup, flying, translucent 0.3; an emote by currentSound2 (played,
            /// then the same sound played again as in the original); no path → idle; scheming or attack float (FRand);
            /// moveLoop.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                if (pc == 0)
                {
                    self.Enable("Tick");
                    self.startup();
                    self.SetPhysics(EPhysics.PHYS_Flying);
                    self.Style = ERenderStyle.STY_Translucent;
                    self.Opacity = 0.3f;
                    switch (self.currentsound2)
                    {
                        case 0: self.EmoteSnd("EmotivePeeves19"); self.currentsound2 = 1; break;
                        case 1: self.EmoteSnd("EmotivePeeves20"); self.currentsound2 = 2; break;
                        case 2: self.EmoteSnd("EmotivePeeves21"); self.currentsound2 = 3; break;
                        default: self.EmoteSnd("EmotivePeeves22"); self.currentsound2 = 0; break;
                    }
                    self.PlaySound(self.snd, Hp1Slot.Talk, Radius: 10000f);
                    if (self.firstPath.IsNone) return Run(self, 5);
                    if (self.FRand() < 0.5f) self.LoopAnim("scheming");
                    else self.LoopAnim("attackfloat", 0.7f);
                    return Run(self, 1);
                }
                if (pc == 1) return Run(self, 1);
                if (pc == 2) return Run(self, 5);
                return Run(self, pc - 100);
            }

            static int Run(tut3Peeves self, int lp)
            {
                int r = self.PatrolLoop(lp);
                if (r == -1) return 1;
                return r == Stop ? Stop : r + 100;
            }
        }

        /// <summary>
        /// state Tut3.tut3Peeves.atStation: solid again, face the station, take its next entry; die (BH_Die), otherwise
        /// turn toward Harry and attack him.
        /// </summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.atStation code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        {
                            self.bCollideWorld = true;
                            self.SetPhysics(EPhysics.PHYS_Rotating);
                            self.Style = ERenderStyle.STY_Normal;
                            self.Opacity = 1.0f;
                            if (self.destP == null) return Stop; // accessed none in the original
                            self.DesiredRotation = self.destP.Rotation;
                            var d = self.destP.aiData[self.stationNumber];
                            self.stationDestination = d.stationDestination;
                            self.pathType = d.pathType;
                            self.firstPath = d.firstPath;
                            self.stationNumber = d.nextStationGroup;
                            if (self.destP.aiData[self.stationNumber].Behavior == baseStation.EBehavior.BH_Die)
                            {
                                self.Destroy();
                                return Stop;
                            }
                            if (self.destP.aiData[self.stationNumber].Behavior == baseStation.EBehavior.BH_Idle2)
                                self.orbitcount = self.orbitcount + 1;
                            self.TurnToward(self.PlayerHarry);
                            return 100;
                        }
                    case 100:
                        self.GotoState("attackHarry");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.shot: a hit emote (Rand(4)), the hit animation; dying at 0 hits left, else patrol.</summary>
        public partial class shot
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.shot code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        switch (self.Rand(4))
                        {
                            case 0: self.EmoteSnd("EmotivePeeves31"); self.PlayerHarry?.ClientMessage("Peeves tried to PlaySound Emotive31"); break;
                            case 1: self.EmoteSnd("EmotivePeeves32"); self.PlayerHarry?.ClientMessage("Peeves tried to PlaySound Emotive32"); break;
                            case 2: self.EmoteSnd("EmotivePeeves33"); self.PlayerHarry?.ClientMessage("Peeves tried to PlaySound Emotive33"); break;
                            case 3: self.EmoteSnd("EmotivePeeves34"); self.PlayerHarry?.ClientMessage("Peeves tried to PlaySound Emotive34"); break;
                        }
                        self.LoopAnim("hit");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        if (self.hitCount <= 0f) { self.GotoState("dieing"); return Stop; }
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.tut3Peeves.dieing: release the camera and Harry, trigger Event, say goodbye, leave on the exit path.</summary>
        public partial class dieing
        {
            /// <summary>Tut3.tut3Peeves.dieing.causetrigger: Trigger(self, Instigator) on every actor tagged Event.</summary>
            public override void causetrigger(tut3Peeves self)
            {
                if (self.Event.IsNone) return;
                foreach (var A in self.AllActors<Actor>(self.Event)) A.Trigger(self, self.Instigator);
            }

            /// <summary>Tut3.tut3Peeves.dieing.findpstart: navP = the node named firstPath (None when absent: the iterator ends on None).</summary>
            public override void findpstart(tut3Peeves self)
            {
                self.navP = null;
                foreach (var n in self.AllActors<NavigationPoint>()) if (n.ObjectName == self.firstPath) { self.navP = n; break; }
            }

            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.tut3Peeves.dieing code.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (tut3Peeves)a;
                switch (pc)
                {
                    case 0:
                        self.Cam?.GotoState("standardstate");
                        if (self.PlayerHarry != null)
                        {
                            self.PlayerHarry.underAttack = false;
                            self.PlayerHarry.BossTarget = null;
                        }
                        self.bCollideWorld = false;
                        self.SetPhysics(EPhysics.PHYS_Flying);
                        self.AirSpeed = 200f;
                        self.Sleep(0.5f);
                        return 100;
                    case 100:
                        self.causetrigger();
                        return 101;
                    case 101:
                        self.Talk("111Peeves7");
                        self.stationDestination = self.exitstationdestination;
                        self.pathType = self.exitpathtype;
                        self.firstPath = self.exitfirstPath;
                        self.findpstart();
                        self.TurnToward(self.navP);
                        return 102;
                    case 102:
                        self.Sleep(1f);
                        return 103;
                    case 103:
                        self.GotoState("patrol");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
