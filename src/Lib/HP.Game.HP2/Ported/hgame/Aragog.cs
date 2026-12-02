using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.10 (hp2boss): the Adv9Aragog boss fight. Sources: work/hp2/src/hgame/{Aragog, SpiderAttendent, AragogAttendentSpawner,
// AragogStickyWeb, AragogSpellAttack, AragogSpellWeb, AragogWebAnchor, AragogWeb, AragogWebFX, AragogCenterWeb}.uc,
// hgame/harry.uc (WebAnimRefCountAdd/Sub), hgame/EnemyHealthManager.uc (PostBeginPlay).
//
// The fight: the lair cut scene (15060Adv9bLair) captures Aragog (CutIdle, cutSceneCounter 1) and its release starts
// PhaseOne: Aragog sits on his web taunting while Harry cuts the eight web anchors with Diffindo (AragogWebAnchor →
// AnchorHitBySpell: attendant spiders climb out of the pit, the spider markers get more small spiders); with the last
// anchor cut, stateFalling sends AragogIsFalling (15065Adv9bHarryWins: the web falls into the pit, Aragog with it). Its
// release starts phase two (stateHarryHunting): Aragog alternately charges and bites (statePhysicalAttack) or spits web
// balls (stateSpellAttack: direct, spray or a line of shots that leave sticky webs), then rears up — the moment
// Rictusempra hurts him (damageVulnerable; else 1). At 0 health stateBeatAragog sends HarryBeatsAragog (15070RonRescue).
// Debug output (ClientMessage, cm) is left out. GetHealth is Health / 100 in integer arithmetic as compiled (an int
// divided by the int literal 100): 1 at full health, else 0 — so the "below half health" branches start with the first hit.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>hgame.harry.WebAnimRefCountAdd: the first web slows Harry to fWebSpeed.</summary>
        public virtual void WebAnimRefCountAdd()
        {
            if (iWebAnimRefCount == 0) GroundSpeed = fWebSpeed;
            iWebAnimRefCount++;
        }

        /// <summary>hgame.harry.WebAnimRefCountSub: leaving the last web restores the run speed (LeaveEcto).</summary>
        public virtual void WebAnimRefCountSub()
        {
            if (iWebAnimRefCount > 0)
            {
                if (iWebAnimRefCount == 1)
                {
                    GroundSpeed = GroundRunSpeed;
                    LeaveEcto();
                }
                iWebAnimRefCount--;
            }
            else if (iWebAnimRefCount < 0) iWebAnimRefCount = 0;
        }
    }

    public partial class EnemyHealthManager
    {
        /// <summary>hgame.EnemyHealthManager.PostBeginPlay: Super, the empty bar texture (presentation).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            textureBarEmpty = new ObjRef("HP2_Menu.Icon.HP2EnemyHealthEmpty");
        }
    }

    /// <summary>Hand port of hgame.Aragog (see the file comment).</summary>
    public partial class Aragog
    {
        static readonly string[] _begin = { "Begin" };

        static readonly ObjRef whomp01 = new ObjRef("HPSounds.Adv1Willow.whomp01");
        static readonly ObjRef attack02 = new ObjRef("HPSounds.Critters_sfx.Arragog_attack02");
        static readonly ObjRef attack03 = new ObjRef("HPSounds.Critters_sfx.Arragog_attack03");
        static readonly ObjRef attack04 = new ObjRef("HPSounds.Critters_sfx.Arragog_attack04");
        static readonly ObjRef basAttack3 = new ObjRef("HPSounds.Critters_sfx.Basilisk_attack3");
        static readonly ObjRef pigSqueal = new ObjRef("HPSounds.Critters_sfx.pig_squeal1");
        static readonly ObjRef growl = new ObjRef("HPSounds.Adv9Aragog.SS_ARA_Growl_0001b");
        static readonly ObjRef deathScream = new ObjRef("HPSounds.Adv9Aragog.ss_ARG_BigDeathScream_05b");
        const float Far = 1000000f;

        /// <summary>
        /// hgame.Aragog.PostBeginPlay: Harry very afraid; Super; seven hidden sticky webs (spawned 50 uu apart, owned by
        /// Aragog); the home spot (the first AragogHome — vHome is still his own location until the second cut scene); the
        /// web anchors by iLocation; the first rear-up time.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            PlayerHarry.bVeryAfraid = true;
            base.Global_PostBeginPlay();
            changeRotation = 5.0f;
            numAnchorsAttached = numAnchors;
            randDialog = randDialogInterval;
            vHome = Location;
            bPhaseOneOver = false;
            for (Counter = 0; Counter < maxWebs; Counter++)
            {
                stickyWeb[Counter] = Spawn(typeof(AragogStickyWeb), this, default, Location + new Vector(50.0f * Counter, 0f, 0f), new Rotator(0, 0, 0)) as AragogStickyWeb;
                if (stickyWeb[Counter] == null) continue;   // Accessed None in the original
                stickyWeb[Counter].fDamageTimer = WebDamageTimer;
                stickyWeb[Counter].iDamage = WebDamage;
            }
            foreach (var h in AllActors<AragogHome>()) { aHome = h; break; }
            vHome = Location;
            foreach (var A in AllActors<AragogWebAnchor>())
            {
                if (A.iLocation < 0 || A.iLocation > 7) continue;   // out of bounds in the original (not in the shipped map)
                webAnchors[A.iLocation].anchor = A;
                webAnchors[A.iLocation].HitTime = -1.0f;
            }
            RearUpTime = RearUpTimeStart;
        }

        /// <summary>hgame.Aragog.BeatBoss (debug): health 0, a Rictusempra hit.</summary>
        public override void BeatBoss()
        {
            Health = 0;
            HandleSpellRictusempra(null, default);
        }

        /// <summary>
        /// hgame.Aragog.HandleSpellRictusempra: rearing up (RearsUpLoop) he takes damageVulnerable (a "foiled" line), else 1
        /// (an ouch); the rear-up time shortens with lost health; at 0 he is beaten (stateBeatAragog); more spells per spit
        /// at HealthAddSpellTwo/Three; a vulnerable hit knocks him back (stateHitByRictusempra).
        /// </summary>
        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            base.HandleSpellRictusempra(spell, vHitLocation);
            int LastHealth = Health;
            bool bPlayFoiledSound = false;
            if (AnimSequence == new Name("RearsUpLoop"))
            {
                tempDamage = damageVulnerable;
                bPlayFoiledSound = true;
            }
            else tempDamage = 1.0f;
            Health = (int)(Health - tempDamage);
            if (Health > 0)
            {
                if (bPlayFoiledSound) PlayFoiledSound();
                else PlayOuchSound();
            }
            RearUpTime = RearUpTimeStart + (RearUpTimeEnd - RearUpTimeStart) * (1 - GetHealth());
            if (Health <= 0)
            {
                Health = 0;
                if (LastHealth > 0) GotoState("stateBeatAragog");
            }
            else
            {
                if (Health <= HealthAddSpellThree) numberOfSpells = 3;
                else if (Health <= HealthAddSpellTwo) numberOfSpells = 2;
                if (tempDamage == damageVulnerable) GotoState("stateHitByRictusempra");
            }
            return true;
        }

        /// <summary>One of Aragog's lines (Localize + AllDialog.&lt;id&gt; on the talk slot, volume 256, heard everywhere).</summary>
        void Say(string id)
        {
            sSoundID = id;
            XLevel.Localize("all", sSoundID, "HPdialog");
            aragogVoice = default;
            if (XLevel.GameText != null && XLevel.GameText.TryGetSound("AllDialog." + sSoundID, out var snd, out _)) aragogVoice = snd;
            PlaySound(aragogVoice, SoundSlot.Talk, 256.0f, false, Far);
        }

        static readonly string[] _ouch = { "PC_ARA_ArragogFight_02a", "PC_ARA_ArragogFight_02b", "PC_ARA_ArragogFight_02c", "PC_ARA_ArragogFight_03a", "PC_ARA_ArragogFight_03b", "PC_ARA_ArragogFight_03c" };
        static readonly string[] _random = { "PC_ARA_ArragogFight_04a", "PC_ARA_ArragogFight_04b", "PC_ARA_ArragogFight_04c", "PC_ARA_ArragogFight_05", "PC_ARA_ArragogFight_06", "PC_ARA_ArragogFight_07" };
        static readonly string[] _minion = { "PC_ARA_ArragogFight_10", "PC_ARA_ArragogFight_11", "PC_ARA_ArragogFight_12", "PC_ARA_ArragogFight_13" };
        static readonly string[] _attacking = { "PC_ARA_ArragogFight_16a", "PC_ARA_ArragogFight_16b", "PC_ARA_ArragogFight_16c", "PC_ARA_ArragogFight_17a", "PC_ARA_ArragogFight_17b", "PC_ARA_ArragogFight_17c" };
        static readonly string[] _foiled = { "PC_ARA_ArragogFight_15a", "PC_ARA_ArragogFight_15b", "PC_ARA_ArragogFight_15c" };
        static readonly string[] _confident = { "PC_ARA_ArragogFight_14a", "PC_ARA_ArragogFight_14b", "PC_ARA_ArragogFight_14c" };

        /// <summary>hgame.Aragog.PlayOuchSound / PlayRandomSound / PlayMinionSound / PlayAttackingSound / PlayFoiledSound /
        /// PlayConfidentSound: a Rand line of the set.</summary>
        public virtual void PlayOuchSound() => Say(_ouch[Rand(6)]);
        public virtual void PlayRandomSound() => Say(_random[Rand(6)]);
        public virtual void PlayMinionSound() => Say(_minion[Rand(4)]);
        public virtual void PlayAttackingSound() => Say(_attacking[Rand(6)]);
        public virtual void PlayFoiledSound() => Say(_foiled[Rand(3)]);
        public virtual void PlayConfidentSound() => Say(_confident[Rand(3)]);

        /// <summary>hgame.Aragog.SetRotationDirection (unused by the shipped script): the signed yaw step toward Y.</summary>
        public virtual float SetRotationDirection(float Y)
        {
            float Dir, newYaw;
            float currentYaw = (int)Rotation.Yaw & 65535;
            float requestedYaw = (int)Y & 65535;
            if (currentYaw > requestedYaw)
            {
                Dir = -1.0f;
                newYaw = currentYaw - requestedYaw;
                if (currentYaw - requestedYaw > 32768) { Dir = 1.0f; newYaw = 65536.0f - currentYaw + requestedYaw; }
            }
            else
            {
                Dir = 1.0f;
                newYaw = requestedYaw - currentYaw;
                if (requestedYaw - currentYaw > 32768) { Dir = -1.0f; newYaw = 65536.0f - requestedYaw + currentYaw; }
            }
            float temp = newYaw / 50;
            if (temp < 50) temp = newYaw / 25;
            return temp * Dir;
        }

        /// <summary>hgame.Aragog.PlayerCutCapture: CutIdle.</summary>
        public override void PlayerCutCapture() => GotoState("CutIdle");

        /// <summary>
        /// hgame.Aragog.PlayerCutRelease: after the lair scene PhaseOne; after the fall the second phase — the centre web
        /// (Harry on it makes Aragog turn and bite), Harry runs 1.25× faster, stateHarryHunting.
        /// </summary>
        public override void PlayerCutRelease()
        {
            if (cutSceneCounter == 1) GotoState("PhaseOne");
            else if (cutSceneCounter == 2)
            {
                bPhaseOneOver = true;
                bOnMyWeb = false;
                AttackTime = timeBetweenAttacks;
                centerWeb = Spawn(typeof(AragogCenterWeb), this, default, Location + new Vector(0f, 0f, -25.0f), new Rotator(0, 0, 0)) as AragogCenterWeb;
                centerWeb?.SetLocation(Location + new Vector(0f, 0f, -25.0f));
                PlayerHarry.GroundRunSpeed = ((harry)DefaultOf(PlayerHarry.GetType())).GroundRunSpeed * 1.25f;
                PlayerHarry.GroundSpeed = PlayerHarry.GroundRunSpeed;
                GotoState("stateHarryHunting");
            }
        }

        static readonly System.Collections.Generic.Dictionary<System.Type, Actor> _defaults = new();
        static Actor DefaultOf(System.Type t)
        {
            lock (_defaults) { if (!_defaults.TryGetValue(t, out var d)) _defaults[t] = d = (Actor)System.Activator.CreateInstance(t); return d; }
        }

        /// <summary>hgame.Aragog.IsAttacking: not while hunting or going home.</summary>
        public virtual bool IsAttacking() => !(IsInState("stateHarryHunting") || IsInState("stateGoHome"));

        /// <summary>hgame.Aragog.Touch: Harry touching him (alive) gets nipped.</summary>
        public override void Global_Touch(Actor Other)
        {
            if (Other is harry && Health > 0)
            {
                CoopProvokedBy(Other);   // Not the original (co-op, O2 round 3): he nips and charges the Harry who touched him
                GotoState("NipHarry");
            }
        }

        /// <summary>
        /// hgame.Aragog.Tick: after phase one, Harry on his web makes him turn to bite; PhaseOne's taunt timer; in
        /// stateHarryHunting every timeBetweenAttacks a charge or a spit in turn, else turning toward Harry (a random line
        /// one time in three); the idle once the turn ends; moving to the attack / home; the bite's damage window.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (Health <= 0) return;
            if (bPhaseOneOver && !IsAttacking())
            {
                if (bOnMyWeb)
                {
                    bOnMyWeb = false;
                    GotoState("stateTurnToBite");
                }
            }
            if (IsInState("PhaseOne"))
            {
                randDialog -= DeltaTime;
                if (randDialog <= 0)
                {
                    PlayMinionSound();
                    randDialog = randDialogInterval;
                    GotoState("PhaseOne");
                }
            }
            AttackTime -= DeltaTime;
            rRotationTowardHarry = (Victim.Location - Location).Rotation();
            if (IsInState("stateHarryHunting"))
            {
                if (AttackTime <= 0)
                {
                    AttackTime = timeBetweenAttacks;
                    AttackType = AttackType == 0 ? 1 : 0;
                    GotoState(AttackType == 1 ? "stateSpellAttack" : "statePhysicalAttack");
                }
                else
                {
                    int d = System.Math.Abs((rRotationTowardHarry.Yaw & 65535) - (Rotation.Yaw & 65535));
                    if (d > 4096 || d > 61439)
                    {
                        if (Rand(3) == 0) PlayRandomSound();
                        LoopAnim("rotate", 1.0f, 0.2f);
                        rRotationTowardHarry.Pitch = 0;
                        rRotationTowardHarry.Roll = Rotation.Roll;
                        DesiredRotation = rRotationTowardHarry;
                        rLastRotation = rRotationTowardHarry;
                    }
                }
            }
            if (rLastRotation != new Rotator(0, 0, 0))
            {
                if (rLastRotation == Rotation)
                {
                    LoopAnim("Idle", 1.0f, 0.2f);
                    rLastRotation = new Rotator(0, 0, 0);
                }
                else rLastRotation = Rotation;
            }
            if (IsInState("stateMovetoAttack") && bMove)
            {
                MoveSmooth(vDir * GroundSpeed * DeltaTime);
                if (VSize2D(Location - vHome) > 500) GotoState("stateGoHome");
                if (VSize2D(Location - Victim.Location) < 390 + Victim.CollisionRadius) GotoState("stateBiteHarry");
            }
            if (IsInState("stateBiteHarry"))
            {
                if (AnimSequence == new Name("Bite") && AnimFrame >= BiteStartFrame && AnimFrame <= BiteEndFrame && bCanBiteHarry)
                {
                    vBiteVector = Location + Rotation.Vector() * 390;
                    // Not the original (co-op, O2 round 3, Coop.cs): the bite takes the party Harry at its point, player 1
                    // first (the original: PlayerHarry only); the charge aims at Victim.
                    foreach (var bitten in CoopParty())
                    {
                        if (VSize2D(vBiteVector - bitten.Location) >= 40) continue;
                        bCanBiteHarry = false;
                        if (bBigBite)
                        {
                            bBigBite = false;
                            bitten.TakeDamage((int)BigBiteDamage, Owner as Pawn, Location, Velocity * 1, new Name("Aragog"));
                        }
                        else bitten.TakeDamage((int)BiteDamage, Owner as Pawn, Location, Velocity * 1, new Name("Aragog"));
                        break;
                    }
                }
            }
            if (IsInState("stateGoHome") && bMove)
            {
                MoveSmooth(vDir * GroundSpeed * DeltaTime);
                if (VSize2D(Location - vHome) < 20)
                {
                    bMove = false;
                    LoopAnim("Idle", 1.0f, 0.2f);
                    GotoState("stateHarryHunting");
                }
            }
        }

        /// <summary>hgame.Aragog.GetHealth: Health / 100 (integer division as compiled, see the file comment).</summary>
        public override float GetHealth() => Health / 100;

        /// <summary>
        /// hgame.Aragog.AnchorHitBySpell: an ouch; one anchor less — none left: he falls (stateFalling); every
        /// spiderAnchorRatio-th anchor also gives each spider marker smallSpiderIncrement more small spiders; WebAnchorHit is
        /// sent; while fewer than maxAttendentsInLevel attendants live, the spawner nearest the anchor sends some up.
        /// </summary>
        public virtual void AnchorHitBySpell(int iLocation)
        {
            PlayOuchSound();
            numAnchorsAttached--;
            if (numAnchorsAttached <= 0) GotoState("stateFalling");
            else if (numAnchorsAttached % spiderAnchorRatio == 0)
            {
                TriggerEvent(new Name("WebAnchorHit"), this, null);
                for (Counter = 0; Counter < smallSpiderIncrement; Counter++)
                    foreach (var sm in AllActors<SpiderMarker>()) sm.incrementNumSmallSpiders();
            }
            else TriggerEvent(new Name("WebAnchorHit"), this, null);
            int totalAttendentsInLevel = 0;
            foreach (var at in AllActors<SpiderAttendent>()) totalAttendentsInLevel++;
            if (totalAttendentsInLevel < maxAttendentsInLevel)
            {
                var anchor = webAnchors[iLocation < 0 ? 0 : iLocation > 7 ? 7 : iLocation].anchor;
                var theSpawner = FindClosestSpawner(anchor != null ? anchor.Location : Vector.Zero);
                theSpawner?.SpawnSpiders(numAnchors - numAnchorsAttached - 1);
            }
        }

        /// <summary>hgame.Aragog.FindClosestSpawner: the AragogAttendentSpawner nearest Loc.</summary>
        public virtual AragogAttendentSpawner FindClosestSpawner(Vector Loc)
        {
            AragogAttendentSpawner retSpawner = null;
            float farthestDist = 1.2157522E+09f;
            foreach (var ss in AllActors<AragogAttendentSpawner>())
            {
                if (VSize(ss.Location - Loc) < farthestDist)
                {
                    retSpawner = ss;
                    farthestDist = VSize(ss.Location - Loc);
                }
            }
            return retSpawner;
        }

        /// <summary>hgame.Aragog.destroyAllSpiders: every small, large and attendant spider gone.</summary>
        public virtual void destroyAllSpiders()
        {
            foreach (var s in AllActors<SpiderSmall>()) s.Destroy();
            foreach (var s in AllActors<SpiderLarge>()) s.Destroy();
            foreach (var s in AllActors<SpiderAttendent>()) s.Destroy();
        }

        /// <summary>hgame.Aragog.MoveAwayFromThePit: the safe zone (the cut scene's teleport mark) 650 uu from home toward Harry.</summary>
        public virtual void MoveAwayFromThePit()
        {
            AragogHarrySafeZone safeZone = null;
            foreach (var z in AllActors<AragogHarrySafeZone>()) { safeZone = z; break; }
            var TowardHarryDirection = Normal(PlayerHarry.Location - vHome);
            var NewLocation = vHome + TowardHarryDirection * 650;
            NewLocation.Z = PlayerHarry.Location.Z;
            safeZone?.SetLocation(NewLocation);
        }

        /// <summary>hgame.Aragog.createWeb: the last hidden sticky web (else the first) grows at Loc for WebLifetime.</summary>
        public virtual void createWeb(Vector Loc)
        {
            int webIndex = 0;
            for (int webCounter = 0; webCounter < maxWebs; webCounter++)
                if (stickyWeb[webCounter] != null && stickyWeb[webCounter].bHidden) webIndex = webCounter;
            var w = stickyWeb[webIndex];
            if (w == null) return;   // Accessed None in the original
            w.SetLocation(Loc);
            w.BeginToGrow();
            w.fLifetime = WebLifetime;
        }

        /// <summary>hgame.Aragog.DoStomp: a camera shake and thump by size (deep: the fall).</summary>
        public virtual void DoStomp(bool bBigStomp, bool bDeepStomp = false)
        {
            if (bDeepStomp)
            {
                PlayerHarry.ShakeView(1.7f, 200.0f, 200.0f);
                PlaySound(new ObjRef("HPSounds.Ch2Skurge.big_block_fall"), SoundSlot.None, null, false, Far, RandRange(0.3f, 0.5f));
                PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp4"), SoundSlot.None, null, false, Far, RandRange(0.3f, 0.5f));
            }
            else if (bBigStomp)
            {
                PlayerHarry.ShakeView(0.7f, 200.0f, 200.0f);
                if (FRand() < 0.5f) PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp4"), SoundSlot.None, null, false, Far, RandRange(0.5f, 0.8f));
                else PlaySound(new ObjRef("HPSounds.Ch2Skurge.big_block_fall"), SoundSlot.None, null, false, Far, RandRange(0.5f, 0.8f));
            }
            else
            {
                PlayerHarry.ShakeView(0.4f, 100.0f, 100.0f);
                PlaySound(new ObjRef("HPSounds.Adv1Willow.lil_whomper_hit1"), SoundSlot.None, 0.333f, false, Far, RandRange(0.5f, 0.8f));
            }
        }

        void Whomp(float pitchMul = 1f)
        {
            float vol = RandRange(0.8f, 1.0f);
            float pitch = RandRange(0.8f, 1.2f) * pitchMul;
            PlaySound(whomp01, SoundSlot.None, vol, false, Far, pitch);
        }

        Rotator YawToHarry() => (Victim.Location - Location).Rotation();

        /// <summary>auto state AragogBegin: an empty Begin.</summary>
        public partial class AragogBegin
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }

        /// <summary>
        /// state CutIdle: stopped; counts the cut scenes (lair → 1; the fall → 2, home is now the pit's AragogHome; the
        /// rescue → 3). Triggered during the fall (cutSceneCounter 2) he moves Harry's safe zone and clears all spiders.
        /// </summary>
        public partial class CutIdle
        {
            public override void Trigger(Actor a, Actor Other, Pawn EventInstigator)
            {
                var self = (Aragog)a;
                if (self.cutSceneCounter == 2)
                {
                    self.MoveAwayFromThePit();
                    self.destroyAllSpiders();
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                self.Velocity = Vector.Zero;
                self.Acceleration = Vector.Zero;
                if (self.cutSceneCounter == 0) self.cutSceneCounter = 1;
                else if (self.cutSceneCounter == 1)
                {
                    if (self.aHome != null) self.vHome = self.aHome.Location;
                    self.cutSceneCounter = 2;
                }
                else if (self.cutSceneCounter == 2) self.cutSceneCounter = 3;
                return Stop;
            }
        }

        /// <summary>state PhaseOne: turn to Harry, the minion line (13), idle after a second.</summary>
        public partial class PhaseOne
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.Pitch = 0.0f;
                        self.LoopAnim("rotate", 1.0f, 0.2f);
                        self.vDir = Normal(self.Victim.Location - self.Location);
                        self.vRot = (self.Victim.Location - self.Location).Rotation();
                        self.vRot.Pitch = (int)self.Pitch;
                        self.DesiredRotation = self.vRot;
                        self.Say("PC_ARA_ArragogFight_13");
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        self.LoopAnim("Idle", 1.0f, 0.2f);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateFalling: the spider markers off; 0.1 s later AragogIsFalling (the fall scene).</summary>
        public partial class stateFalling
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        foreach (var m in self.AllActors<SpiderMarker>()) { self.Marker = m; m.disableMarker(); }
                        self.Sleep(0.1f);
                        return 1;
                    case 1:
                        self.TriggerEvent(new Name("AragogIsFalling"), self, null);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHarryHunting: idle (Tick turns him and picks the attacks).</summary>
        public partial class stateHarryHunting
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { a.LoopAnim("Idle", 1.0f, 0.2f); return Stop; }
        }

        /// <summary>state statePhysicalAttack: turn to Harry, rise to run (a whomp and a stomp), then charge.</summary>
        public partial class statePhysicalAttack
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.distanceFromHarry = 450.0f;
                        self.LoopAnim("rotate", 1.5f, 0.2f);
                        self.TurnToward(self.Victim);
                        return 1;
                    case 1:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.PlayAnim("UpToRun", 1.0f, 0.2f);
                        self.DesiredRotation.Yaw = self.YawToHarry().Yaw;
                        self.Sleep(10.0f / 30.0f);
                        return 2;
                    case 2:
                        self.Whomp();
                        self.Sleep(5.0f / 30.0f);
                        return 3;
                    case 3:
                        self.DoStomp(true);
                        self.FinishAnim();
                        return 4;
                    case 4:
                        self.GotoState("stateMovetoAttack");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateMovetoAttack: maybe a line; turn to Harry; run toward the spot distanceFromHarry before him (Tick moves).</summary>
        public partial class stateMovetoAttack
        {
            public override void BeginState(Actor a) => ((Aragog)a).bMove = false;
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        if (self.Rand(3) == 0) self.PlayAttackingSound();
                        self.LoopAnim("rotate", 1.5f, 0.2f);
                        self.TurnToward(self.Victim);
                        return 1;
                    case 1:
                        var P = self.Victim.Location;
                        self.vLocation = P + Normal(self.Location - P) * self.distanceFromHarry;
                        self.vDir = Normal((P + Normal(self.Location - P) * self.distanceFromHarry - self.Location) * new Vector(1.0f, 1.0f, 0.0f));
                        self.LoopAnim("run", 1.0f, 0.2f);
                        self.bMove = true;
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state stateBiteHarry: the bite (Tick hurts Harry in frames 15–24 of 36); below half health two side stomps that
        /// hurt (30) near them; then he rears up (vulnerable) for ¾ of RearUpTime, idles a second and goes home.
        /// </summary>
        public partial class stateBiteHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.BiteStartFrame = 15.0f / 36.0f;
                        self.BiteEndFrame = 24.0f / 36.0f;
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.bCanBiteHarry = true;
                        self.PlayAnim("Bite", 1.0f, 0.2f);
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.Arragog_attack01"), SoundSlot.None, null, false, Far, 1.0f);
                        self.Sleep(8.0f / 30.0f);
                        return 1;
                    case 1:
                        self.Whomp();
                        self.FinishAnim();
                        return 2;
                    case 2:
                        if (self.GetHealth() < 0.5f)
                        {
                            self.TempFloat = self.StompAnimRateStart + (self.StompAnimRateEnd - self.StompAnimRateStart) * (1 - self.GetHealth());
                            self.PlayAnim("PreAttack1", self.TempFloat, 0.2f);
                            self.PlaySound(attack03, SoundSlot.None, null, false, Far, self.TempFloat);
                            self.Sleep(15.0f / 30.0f / self.TempFloat);
                            return 3;
                        }
                        goto case 5;
                    case 3:
                        self.DoStomp(true);
                        foreach (var h in self.CoopParty())   // Not the original (co-op, O2 round 3): every party Harry near the stomp
                            if (VSize2D(self.Location + (self.Rotation - new Rotator(0, 9000, 0)).Vector() * 350 - h.Location) < 200)
                                h.TakeDamage(30, self.Owner as Pawn, self.Location, Vector.Zero, new Name("Aragog"));
                        self.PlaySound(attack03, SoundSlot.None, null, false, Far, self.TempFloat);
                        self.Sleep(20.0f / 30.0f / self.TempFloat);
                        return 4;
                    case 4:
                        self.DoStomp(true);
                        foreach (var h in self.CoopParty())   // Not the original (co-op, O2 round 3): every party Harry near the stomp
                            if (VSize2D(self.Location + (self.Rotation + new Rotator(0, 9000, 0)).Vector() * 350 - h.Location) < 200)
                                h.TakeDamage(30, self.Owner as Pawn, self.Location, Vector.Zero, new Name("Aragog"));
                        goto case 5;
                    case 5:
                        self.PlayAnim("RearsUp", 1.0f, 0.2f);
                        self.PlaySound(attack04, SoundSlot.None, 0.4f, false, Far, 0.5f);
                        self.FinishAnim();
                        return 6;
                    case 6:
                        self.LoopAnim("RearsUpLoop", 1.0f, 0.2f);
                        self.PlaySound(attack04, SoundSlot.None, 1.0f, false, Far, 0.5f);
                        self.DesiredRotation.Yaw = self.YawToHarry().Yaw;
                        self.Sleep(self.RearUpTime * 0.75f);
                        return 7;
                    case 7:
                        self.LoopAnim("Idle", 1.0f, 2.0f);
                        self.Sleep(1.0f);
                        return 8;
                    case 8:
                        self.GotoState("stateGoHome");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateGoHome: run back to vHome (Tick moves; there, hunting again).</summary>
        public partial class stateGoHome
        {
            public override void BeginState(Actor a) => ((Aragog)a).bMove = false;
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                self.vDir = Normal(self.vHome - self.Location);
                self.LoopAnim("runback", 1.0f, 0.2f);
                self.bMove = true;
                return Stop;
            }
        }

        /// <summary>state stateTurnToBite: face Harry (flat), charge.</summary>
        public partial class stateTurnToBite
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                self.vDir = Normal((self.Victim.Location - self.Location) * new Vector(1.0f, 1.0f, 0.0f));
                self.vRot = self.vDir.Rotation();
                self.DesiredRotation = self.vRot;
                self.GotoState("stateMovetoAttack");
                return Stop;
            }
        }

        /// <summary>state stateSpellAttack: turn to Harry; a random wind-up (direct / spray / line), faster with lost health; then spit.</summary>
        public partial class stateSpellAttack
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.LoopAnim("rotate", 1.0f, 1.5f);
                        self.TurnToward(self.Victim);
                        return 1;
                    case 1:
                        self.TempFloat = self.StompAnimRateStart + (self.StompAnimRateEnd - self.StompAnimRateStart) * (1 - self.GetHealth());
                        switch (self.Rand(3))
                        {
                            case 0:
                                self.SpellType = enumSpellAttackType.SPELL_DIRECT;
                                self.PlayAnim("PreAttack1", self.TempFloat, 0.2f);
                                self.PlaySound(attack03, SoundSlot.None, null, false, Far, self.TempFloat);
                                self.Sleep(15.0f / 30.0f / self.TempFloat);
                                return 10;
                            case 1:
                                self.SpellType = enumSpellAttackType.SPELL_SPRAY;
                                self.PlayAnim("PreAttack2", self.TempFloat, 0.2f);
                                self.PlaySound(attack04, SoundSlot.None, null, false, Far, 1.5f * self.TempFloat);
                                self.Sleep(31.0f / 30.0f / self.TempFloat);
                                return 20;
                            default:
                                self.SpellType = enumSpellAttackType.SPELL_LINE;
                                self.PlayAnim("PreAttack3", self.TempFloat, 0.2f);
                                self.PlaySound(new ObjRef("HPSounds.Critters_sfx.Arragog_attack06"), SoundSlot.None, null, false, Far, 0.75f * self.TempFloat);
                                self.Sleep(21.0f / 30.0f / self.TempFloat);
                                return 30;
                        }
                    case 10:
                        self.DoStomp(true);
                        self.PlaySound(attack03, SoundSlot.None, null, false, Far, self.TempFloat);
                        self.Sleep(20.0f / 30.0f / self.TempFloat);
                        return 11;
                    case 11:
                        self.DoStomp(true);
                        goto case 90;
                    case 20:
                        self.Whomp(self.TempFloat);
                        self.Sleep(4.0f / 30.0f / self.TempFloat);
                        return 21;
                    case 21:
                        self.DoStomp(true);
                        self.PlaySound(attack04, SoundSlot.None, null, false, Far, self.TempFloat);
                        goto case 90;
                    case 30:
                        self.Whomp(self.TempFloat);
                        self.Sleep(4.0f / 30.0f / self.TempFloat);
                        return 31;
                    case 31:
                        self.DoStomp(true);
                        self.Sleep(12.0f / 30.0f / self.TempFloat);
                        return 32;
                    case 32:
                        self.DoStomp(true);
                        goto case 90;
                    case 90:
                        self.FinishAnim();
                        return 91;
                    case 91:
                        self.GotoState("stateShootSpell");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>
        /// state stateShootSpell: rise to spit (faster with lost health); direct / spray: five web balls fanned around Harry
        /// (a spray is shifted half a spread to a random side); line: four volleys at Harry (doubled below half health),
        /// the last one beside him. Below half health a direct or spray spit is done twice. Then he rears up (vulnerable)
        /// for RearUpTime and hunts again.
        /// </summary>
        public partial class stateShootSpell
        {
            public override void BeginState(Actor a)
            {
                var self = (Aragog)a;
                self.spellLocation = Vector.Zero;
                self.TempCount = 0;
            }

            static Vector Origin(Aragog self) => self.Location + self.Rotation.Vector() * 155 + new Vector(0.0f, 0.0f, 160.0f);

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.TempFloat = self.SpitAnimRateStart + (self.SpitAnimRateEnd - self.SpitAnimRateStart) * (1 - self.GetHealth());
                        self.PlayAnim("UpToSpit", self.TempFloat, 0.2f);
                        self.DesiredRotation.Yaw = self.YawToHarry().Yaw;
                        self.Sleep(11.0f / 30.0f / self.TempFloat);
                        return 1;
                    case 1:
                        self.Whomp(self.TempFloat);
                        self.Sleep(4.0f / 30.0f / self.TempFloat);
                        return 2;
                    case 2:
                        self.DoStomp(true);
                        self.Sleep(0.3f / self.TempFloat);
                        return 3;
                    case 3:
                        if (self.SpellType == enumSpellAttackType.SPELL_LINE)
                        {
                            self.Counter = 0;
                            goto case 4;
                        }
                        self.TempFloat = VSize(self.Victim.Location - self.Location);
                        self.TempRotator = (self.Victim.Location - self.Location).Rotation();
                        self.TempInt = self.TempRotator.Yaw;
                        if (self.SpellType == enumSpellAttackType.SPELL_SPRAY) self.TempInt += (self.Rand(2) * 2 - 1) * self.SpellSpraySpreadAmount / 2;
                        for (self.Counter = 0; self.Counter < 5; self.Counter++)
                        {
                            self.TempRotator.Yaw = self.TempInt + (self.Counter - 2) * self.SpellSpraySpreadAmount;
                            self.spellLocation = self.Location + self.TempRotator.Vector() * self.TempFloat;
                            self.spellLocation -= new Vector(0.0f, 0.0f, 5.0f);
                            self.spellOrigin = Origin(self);
                            self.attackSpell = self.FancySpawn(typeof(AragogSpellAttack), self, default, self.spellOrigin, self.vDir.Rotation()) as AragogSpellAttack;
                            if (self.attackSpell == null) continue;   // Accessed None in the original
                            self.attackSpell.iDamage = (int)self.SpellDamage;
                            self.attackSpell.hitTarget = self.spellLocation;
                        }
                        goto case 10;
                    case 4:   // for Counter < 4
                        if (self.Counter >= 4) goto case 10;
                        self.TempCount2 = self.GetHealth() < 0.5f ? 2 : 1;
                        goto case 5;
                    case 5:   // for TempCount2 > 0
                        if (self.TempCount2 <= 0)
                        {
                            self.Counter++;
                            goto case 4;
                        }
                        self.DesiredRotation.Yaw = self.YawToHarry().Yaw;
                        if (self.Counter < 4 - 1)
                        {
                            self.spellLocation = self.Victim.Location - new Vector(0.0f, 0.0f, 5.0f) + BasilDefaults.VRand(self) * 10;
                            self.TempVector = self.spellLocation;
                        }
                        else
                        {
                            self.TempRotator = (self.Victim.Location - self.Location).Rotation();
                            if (Vector.Cross(self.TempVector - self.Location, self.TempVector - self.Victim.Location).Z < 0)
                                self.TempRotator.Yaw = (int)(self.TempRotator.Yaw + self.SpellSpraySpreadAmount * 0.95f);
                            else
                                self.TempRotator.Yaw = (int)(self.TempRotator.Yaw - self.SpellSpraySpreadAmount * 0.95f);
                            self.spellLocation = self.Location + self.TempRotator.Vector() * VSize(self.Victim.Location - self.Location);
                            self.spellLocation -= new Vector(0.0f, 0.0f, 5.0f);
                        }
                        self.spellOrigin = Origin(self);
                        self.attackSpell = self.Spawn(typeof(AragogSpellAttack), self, default, self.spellOrigin, self.vDir.Rotation()) as AragogSpellAttack;
                        if (self.attackSpell != null)
                        {
                            self.attackSpell.iDamage = (int)self.SpellDamage;
                            self.attackSpell.hitTarget = self.spellLocation;
                        }
                        if (self.TempCount2 > 1) self.Sleep(0.15f);
                        else self.Sleep(self.TimeBetweenSPELL_LINEShotsStart + (self.TimeBetweenSPELL_LINEShotsEnd - self.TimeBetweenSPELL_LINEShotsStart) * (1 - self.GetHealth()));
                        return 6;
                    case 6:
                        self.TempCount2--;
                        goto case 5;
                    case 10:
                        self.Sleep(0.5f);
                        return 11;
                    case 11:
                        self.TempCount++;
                        if (self.TempCount < 2 && self.GetHealth() < 0.5f && (self.SpellType == enumSpellAttackType.SPELL_DIRECT || self.SpellType == enumSpellAttackType.SPELL_SPRAY))
                            goto case 0;
                        self.PlayAnim("RearsUp", 1.0f, 1.0f);
                        self.PlaySound(attack04, SoundSlot.None, 0.4f, false, Far, 0.5f);
                        self.DesiredRotation.Yaw = self.YawToHarry().Yaw;
                        self.FinishAnim();
                        return 12;
                    case 12:
                        self.LoopAnim("RearsUpLoop", 1.0f, 0.2f);
                        self.PlaySound(attack04, SoundSlot.None, 1.0f, false, Far, 0.5f);
                        self.DesiredRotation.Yaw = self.YawToHarry().Yaw;
                        self.Sleep(self.RearUpTime * 1.0f);
                        return 13;
                    case 13:
                        self.LoopAnim("Idle", 1.0f, 1.0f);
                        self.GotoState("stateHarryHunting");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateHitByRictusempra: knocked back (slowed in the middle), screams, a stomp, a reaction; home.</summary>
        public partial class stateHitByRictusempra
        {
            public override void Timer(Actor a) => a.PlaySound(basAttack3, SoundSlot.None, 1.0f, false, Far, 0.7f);

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.TempFloat = 0.45f;
                        self.PlayAnim("KnockBack", self.TempFloat, 0.2f);
                        self.PlaySound(pigSqueal, SoundSlot.None, 1.0f, false, Far, 0.8f);
                        self.PlaySound(basAttack3, SoundSlot.None, 1.0f, false, Far, 0.9f);
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.BasilAttackWarning00"), SoundSlot.None, 1.0f, false, Far, 0.8f);
                        self.SetTimer(0.5f, false);
                        self.Sleep(12.0f / 30.0f / self.TempFloat);
                        return 1;
                    case 1:
                        self.PlaySound(basAttack3, SoundSlot.None, 1.0f, false, Far, 0.8f);
                        self.DoStomp(true);
                        goto case 2;
                    case 2:
                        self.Sleep(1E-05f);
                        return 3;
                    case 3:
                        if (!(self.AnimFrame >= 17.0f / 46.0f)) goto case 2;
                        self.AnimRate = 0.75f;
                        self.PlaySound(new ObjRef("HPSounds.Critters_sfx.Arragog_attack05"), SoundSlot.None, 1.0f, false, Far, self.RandRange(0.8f, 1.2f));
                        goto case 4;
                    case 4:
                        self.Sleep(1E-05f);
                        return 5;
                    case 5:
                        if (!(self.AnimFrame >= 24.0f / 46.0f)) goto case 4;
                        self.AnimRate = 1.0f;
                        self.FinishAnim();
                        return 6;
                    case 6:
                        self.PlayAnim("React", 1.0f, 0.2f);
                        self.PlaySound(attack02, SoundSlot.None, 1.0f, false, Far, self.RandRange(0.8f, 1.0f));
                        self.Sleep(7.0f / 30.0f);
                        return 7;
                    case 7:
                        {
                            float vol = self.RandRange(0.5f, 0.7f);
                            self.PlaySound(attack02, SoundSlot.None, vol, false, Far, self.RandRange(0.5f, 0.7f));
                        }
                        self.FinishAnim();
                        return 8;
                    case 8:
                        self.GotoState("stateGoHome");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateBeatAragog: he slumps with screams, the deep stomp; 2.5 s later HarryBeatsAragog, the encounter ends.</summary>
        public partial class stateBeatAragog
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("slump", 0.7f, 0.2f);
                        self.PlaySound(new ObjRef("HPSounds.Adv9Aragog.SS_ARA_Hurtscream_0002"), SoundSlot.None, 1.0f, false, Far);
                        self.PlaySound(pigSqueal, SoundSlot.None, 1.0f, false, Far, 0.7f);
                        self.PlaySound(growl, SoundSlot.None, 1.0f, false, Far);
                        self.Sleep(1.0f);
                        return 1;
                    case 1:
                        self.LoopAnim("RearsUpLoop", 1.0f, 0.8f);
                        self.PlaySound(pigSqueal, SoundSlot.None, 1.0f, false, Far, 1.0f);
                        self.PlaySound(deathScream, SoundSlot.None, 1.0f, false, Far, 1.3f);
                        self.Sleep(0.5f);
                        return 2;
                    case 2:
                        self.PlaySound(growl, SoundSlot.None, 0.5f, false, Far);
                        self.PlaySound(pigSqueal, SoundSlot.None, 0.5f, false, Far, 0.4f);
                        self.TempFloat = 0.6f;
                        self.TempTime = 43.0f / 30.0f / self.TempFloat;
                        self.PlayAnim("slump", self.TempFloat, 0.2f);
                        self.Sleep(30.0f / 30.0f);
                        return 3;
                    case 3:
                        self.TempTime -= 30.0f / 30.0f;
                        self.PlaySound(deathScream, SoundSlot.None, 1.0f, false, Far, 1.3f);
                        self.Sleep(self.TempTime);
                        return 4;
                    case 4:
                        self.DoStomp(true, true);
                        self.Sleep(2.5f);
                        return 5;
                    case 5:
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.bPhaseOneOver = false;
                        self.SendDefeatedTrigger();
                        self.PlayerHarry.StopBossEncounter();
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state NipHarry: Harry touched him — a knock-back, he lunges 100 uu at Harry (the next bite is the big one), charges.</summary>
        public partial class NipHarry
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (Aragog)a;
                switch (pc)
                {
                    case 0:
                        self.bBigBite = true;
                        self.PlayAnim("KnockBack", 1.0f, 0.2f);
                        self.Sleep(0.3f);
                        return 1;
                    case 1:
                        self.nipLocation = self.Location + Normal(self.Victim.Location - self.Location) * 100;
                        self.SetLocation(self.nipLocation);
                        self.GotoState("stateMovetoAttack");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.AragogCenterWeb: Harry on the centre web (phase two) makes Aragog turn and bite.</summary>
    public partial class AragogCenterWeb
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var s in AllActors<Aragog>()) { Spider = s; break; }
        }

        public override void Global_Touch(Actor Other)
        {
            if (Other is harry && Spider != null) Spider.bOnMyWeb = true;
        }

        public override void Global_Bump(Actor Other) => Touch(Other);
    }

    /// <summary>Hand port of hgame.AragogWebAnchor: a web anchor Diffindo cuts (Aragog.AnchorHitBySpell), with its puff.</summary>
    public partial class AragogWebAnchor
    {
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            foreach (var s in AllActors<Aragog>()) { Spider = s; break; }
        }

        public override bool Global_HandleSpellDiffindo(baseSpell spell, Vector vHitLocation)
        {
            eVulnerableToSpell = ESpellType.SPELL_None;
            Spider?.AnchorHitBySpell(iLocation);
            GotoState("HitBySpell");
            return true;
        }

        public partial class HitBySpell
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogWebAnchor)a;
                switch (pc)
                {
                    case 0:
                        self.HitSound = new ObjRef("HPSounds.Adv9Aragog.ss_ara_incendiohit_0005");
                        {
                            float vol = self.RandRange(0.7f, 1.0f);
                            self.PlaySound(self.HitSound, SoundSlot.None, vol, false, 150000.0f, self.RandRange(0.8f, 1.0f));
                        }
                        self.fxHitParticleEffect = self.fxHitParticleEffectClass != null ? self.Spawn(self.fxHitParticleEffectClass, null, default, self.Location) as Engine.ParticleFX : null;
                        self.fxReactParticleEffect = self.fxReactParticleEffectClass != null ? self.Spawn(self.fxReactParticleEffectClass, null, default, self.Location) as Engine.ParticleFX : null;
                        self.Sleep(0.1f);
                        return 1;
                    case 1:
                        self.fxHitParticleEffect?.Shutdown();
                        self.fxReactParticleEffect?.Shutdown();
                        self.killAttachedParticleFX(0.0f);
                        self.bHidden = true;
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.AragogWeb: triggered in the fall scene, a dust puff and the web piece disappears.</summary>
    public partial class AragogWeb
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("stateTriggered");

        public new partial class stateIdle
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }

        public partial class stateTriggered
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogWeb)a;
                switch (pc)
                {
                    case 0:
                        self.fxHitParticleEffect = self.fxHitParticleEffectClass != null ? self.Spawn(self.fxHitParticleEffectClass, null, default, self.Location) as Engine.ParticleFX : null;
                        self.fxReactParticleEffect = self.fxReactParticleEffectClass != null ? self.Spawn(self.fxReactParticleEffectClass, null, default, self.Location) as Engine.ParticleFX : null;
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        // the hit effect class is None on AragogWeb: Accessed None in the original (skipped), then the rest runs
                        self.fxHitParticleEffect?.Shutdown();
                        self.fxReactParticleEffect?.Shutdown();
                        self.bHidden = true;
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.AragogWebFX: as AragogWeb (the rescue scene's web dust).</summary>
    public partial class AragogWebFX
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("stateTriggered");

        public new partial class stateIdle
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }

        public partial class stateTriggered
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogWebFX)a;
                switch (pc)
                {
                    case 0:
                        self.fxHitParticleEffect = self.fxHitParticleEffectClass != null ? self.Spawn(self.fxHitParticleEffectClass, null, default, self.Location) as Engine.ParticleFX : null;
                        self.fxReactParticleEffect = self.fxReactParticleEffectClass != null ? self.Spawn(self.fxReactParticleEffectClass, null, default, self.Location) as Engine.ParticleFX : null;
                        self.Sleep(0.2f);
                        return 1;
                    case 1:
                        self.fxHitParticleEffect?.Shutdown();
                        self.fxReactParticleEffect?.Shutdown();
                        self.bHidden = true;
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.AragogStickyWeb: one of Aragog's seven sticky webs. A web ball's landing grows it (stateShowing,
    /// a quick random grow time); grown it lasts fLifetime ±20 % (DoneGrowing: Diffindo cuts it), then shrinks away
    /// (stateHiding). Harry inside is slowed (WebAnimRefCountAdd) and hurt iDamage every fDamageTimer (DoneGrowing's
    /// timer counts down twice per tick, as written).
    /// </summary>
    public partial class AragogStickyWeb
    {
        static readonly string[] _begin = { "Begin" };

        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            SetCollision(true, false, false);
            DamageTime = 0.0f;
        }

        public override void Global_Destroyed()
        {
            fxHit?.Shutdown();
            fxReact?.Shutdown();
            base.Global_Destroyed();
        }

        public override void Global_Timer() => GotoState("stateHiding");

        public virtual void BeginToGrow()
        {
            PlaySound(ShrinkSound, SoundSlot.None, 0.25f);
            GotoState("stateShowing");
        }

        /// <summary>Co-op (not the original): the Harry whose touch started the slime (snapshotted).</summary>
        public harry CoopToucher;

        void Slime()
        {
            if (Owner is Aragog ar) ar.bOnStickyWeb = true;
            // Not the original (co-op, O2 round 3): the Harry who stepped on the web (the original: PlayerHarry, the only one).
            var h = CoopToucher != null && !CoopToucher.bDeleteMe ? CoopToucher : PlayerHarry;
            h.WebAnimRefCountAdd();
            aSlimedHPawn = h;
        }

        void Hurt(float fTimeDelta, int times)
        {
            for (int i = 0; i < times; i++) DamageTime -= fTimeDelta;
            if (DamageTime <= 0 && aSlimedHPawn is harry h)
            {
                DamageTime = fDamageTimer;
                h.TakeDamage(iDamage, this, Location, Vector.Zero, new Name("AragogStickyWeb"));
            }
        }

        void TouchedBy(Actor Other)
        {
            if (bTouch) return;
            bTouch = true;
            if (Other is harry toucher) { CoopToucher = toucher; Slime(); }
        }

        void UnTouchedBy(Actor Other)
        {
            bTouch = false;
            if (Other is harry h)
            {
                h.WebAnimRefCountSub();
                aSlimedHPawn = null;
            }
        }

        public new partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.DrawScale = 0.0f;
                a.bHidden = true;
                return Stop;
            }
        }

        public partial class stateShowing
        {
            public override void BeginState(Actor a)
            {
                var self = (AragogStickyWeb)a;
                self.bCollideWorld = true;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.fTimeSpent = 0.0f;
                self.bHidden = false;
                if (self.FastTrace(self.Location + new Vector(0.0f, 0.0f, -45.0f), self.Location)) self.SetPhysics(EPhysics.PHYS_Falling);
                self.fGrowTime *= self.RandRange(0.2f, 0.3f);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (AragogStickyWeb)a;
                self.Global_Tick(fTimeDelta);
                self.Hurt(fTimeDelta, 1);
                if (self.DrawScale < self.grownDrawScale)
                {
                    self.fTimeSpent += fTimeDelta;
                    self.DrawScale = self.fTimeSpent / self.fGrowTime;
                    if (self.DrawScale >= self.grownDrawScale)
                    {
                        self.SetTimer(self.fLifetime + self.RandRange(-self.fLifetime / 5, self.fLifetime / 5), false);
                        self.DrawScale = self.grownDrawScale;
                        self.GotoState("DoneGrowing");
                    }
                }
            }

            public override void Touch(Actor a, Actor Other) => ((AragogStickyWeb)a).TouchedBy(Other);
            public override void Bump(Actor a, Actor Other) => ((AragogStickyWeb)a).TouchedBy(Other);
            public override void UnTouch(Actor a, Actor Other) => ((AragogStickyWeb)a).UnTouchedBy(Other);

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }

        public partial class StuckinSlimeWhileGrowing
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogStickyWeb)a;
                self.Slime();
                self.GotoState("stateShowing");
                return Stop;
            }
        }

        public partial class DoneGrowing
        {
            public override void BeginState(Actor a) => ((AragogStickyWeb)a).eVulnerableToSpell = ESpellType.SPELL_Diffindo;

            public override bool HandleSpellDiffindo(HPawn self, baseSpell spell, Vector vHitLocation)
            {
                self.GotoState("stateHiding");
                return true;
            }

            public override void Touch(Actor a, Actor Other) => ((AragogStickyWeb)a).TouchedBy(Other);

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (AragogStickyWeb)a;
                self.Global_Tick(fTimeDelta);
                self.Hurt(fTimeDelta, 2);
            }

            public override void UnTouch(Actor a, Actor Other) => ((AragogStickyWeb)a).UnTouchedBy(Other);

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogStickyWeb)a;
                self.LoopAnim(self.AnimSequence);
                self.AnimFrame = self.RandRange(0.0f, 0.95f);
                return Stop;
            }
        }

        public partial class StuckinSlimeDoneGrowing
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogStickyWeb)a;
                self.Slime();
                self.GotoState("DoneGrowing");
                return Stop;
            }
        }

        public partial class stateHiding
        {
            public override void BeginState(Actor a)
            {
                var self = (AragogStickyWeb)a;
                self.bCollideWorld = false;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.fTimeSpent = 0.0f;
                if (self.aSlimedHPawn is harry h) h.WebAnimRefCountSub();
                self.aSlimedHPawn = null;
                self.fShrinkTime *= self.RandRange(0.8f, 1.2f);
                self.PlaySound(self.ShrinkSound, SoundSlot.None, 0.25f);
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (AragogStickyWeb)a;
                if (self.bHidden) return;
                self.fTimeSpent += fTimeDelta;
                self.DrawScale = self.grownDrawScale - self.fTimeSpent / self.fShrinkTime;
                if (self.DrawScale <= 0.0f)
                {
                    self.DrawScale = 0.0f;
                    self.bHidden = true;
                    self.fxHit?.Shutdown();
                    self.fxReact?.Shutdown();
                }
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }
    }

    /// <summary>
    /// Hand port of hgame.AragogSpellAttack: Aragog's web ball — lobbed to hitTarget in 0.75 s (PHYS_Falling); its
    /// collision grows to 20 after 0.25 s; whatever it touches (not a spider marker or spider web) or the floor it lands
    /// on gets a sticky web at its last position; Harry is hurt iDamage.
    /// </summary>
    public partial class AragogSpellAttack
    {
        static readonly string[] _begin = { "Begin" };

        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            fxFlyParticleEffect = fxFlyParticleEffectClass != null ? Spawn(fxFlyParticleEffectClass) as Engine.ParticleFX : null;
            if (fxFlyParticleEffect != null)
            {
                fxFlyParticleEffect.SetLocation(Location);
                fxFlyParticleEffect.SetRotation(DefaultOfFx(fxFlyParticleEffect.GetType()).Rotation);
            }
            PlaySound(new ObjRef("HPSounds.Critters_sfx.Basilisk_spit_acid2"), SoundSlot.Misc, null, false, null, 0.75f);
            SetTimer(0.25f, false);
        }

        static readonly System.Collections.Generic.Dictionary<System.Type, Actor> _fxDefaults = new();
        static Actor DefaultOfFx(System.Type t)
        {
            lock (_fxDefaults) { if (!_fxDefaults.TryGetValue(t, out var d)) _fxDefaults[t] = d = (Actor)System.Activator.CreateInstance(t); return d; }
        }

        public override void Global_Timer() => SetCollisionSize(20.0f, 20.0f);

        public override void OnSpellShutdown() => fxHeadParticleEffect?.Shutdown();
        public override bool Global_OnSpellHitHarry(Actor aHit, Vector HitLocation) => true;
        public override bool OnSpellHitHPawn(Actor aHit, Vector HitLocation) => false;
        public virtual void GetTarget() { }

        /// <summary>hgame.AragogSpellAttack.getTime (unused): distance-scaled hit time.</summary>
        public virtual float getTime() => VSize(Location - PlayerHarry.Location) / fIncreaseHitTimeDistance * fHitTimeIncrement;

        public virtual void PlayerCutCapture() => GotoState("CutIdle");

        void Gone()
        {
            OnSpellShutdown();
            Destroy();
        }

        public partial class CutIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogSpellAttack)a;
                self.SetTimer(0.0f, false);
                self.Gone();
                return Stop;
            }
        }

        public partial class stateIdle
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (AragogSpellAttack)a;
                self.Velocity = self.ComputeTrajectoryByTime(self.Location, self.hitTarget, 0.75f);
                self.LoopAnim("Idle");
            }

            public override void ProcessTouch(baseSpell s, Actor Other, Vector HitLocation)
            {
                var self = (AragogSpellAttack)s;
                if (Other is SpiderMarker || Other is spellWeb) return;   // IsA('largeSpider'): no such class
                (self.Owner as Aragog)?.createWeb(self.OldLocation);
                // Not the original (co-op, O2 round 3): the Harry it hit (the original: PlayerHarry, the only one).
                if (Other is harry hit) hit.TakeDamage(self.iDamage, self.Owner as Pawn, self.Location, self.Velocity * 1, new Name("AragogSpellAttack"));
                self.Gone();
            }

            public override void Landed(Actor a, Vector HitNormal)
            {
                var self = (AragogSpellAttack)a;
                (self.Owner as Aragog)?.createWeb(self.OldLocation);
                self.Gone();
            }

            public override void HitWall(Actor a, Vector HitNormal, Actor Wall)
            {
                var self = (AragogSpellAttack)a;
                self.Global_HitWall(HitNormal, Wall);
                if (self.bDeleteMe) return;
                self.Gone();
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (AragogSpellAttack)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.fxFlyParticleEffect?.SetLocation(self.Location);
                self.fxHeadParticleEffect?.SetLocation(self.Location);
            }

            static readonly string[] _loop = { "Begin", "Loop" };
            public override string[] Labels => _loop;
            public override int Code(Actor a, int pc) { a.Sleep(1.0f); return 1; }
        }
    }

    /// <summary>Hand port of hgame.AragogSpellWeb (not spawned by the shipped scripts): a seeking ecto-like web shot.</summary>
    public partial class AragogSpellWeb
    {
        public override void OnSpellShutdown() { }
        public override bool Global_OnSpellHitHarry(Actor aHit, Vector HitLocation) => true;
        public override bool OnSpellHitHPawn(Actor aHit, Vector HitLocation) => ((HPawn)aHit).HandleSpellEcto(this, HitLocation);

        public partial class stateIdle
        {
            static readonly string[] _begin = { "Begin" };
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (AragogSpellWeb)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (AragogSpellWeb)a;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.AragogAttendentSpawner: when Aragog loses an anchor, the spawner nearest it sends that anchor's
    /// spiders (theAnchors[n]) up out of the pit — each crawls up its PP_StartPoint patrol path (stateCrawlIn), the first
    /// with a shriek — nextSpiderDelay apart.
    /// </summary>
    public partial class AragogAttendentSpawner
    {
        static readonly string[] _begin = { "Begin" };

        public override void Global_PostBeginPlay()
        {
            bCollideWorld = true;
            foreach (var w in AllActors<AragogCenterWeb>()) { _AragogCenterWeb = w; break; }
        }

        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("SpawnSomeSpiders");

        static int Clamp(int i, int max) => i < 0 ? 0 : i > max ? max : i;   // UnrealScript clamps out-of-bounds indices

        AragogAttendentParams SpiderParams(int anchor, int spider)
        {
            var arr = theAnchors[Clamp(anchor, 7)].theSpiders;
            return arr == null ? default : arr[Clamp(spider, arr.Length - 1)];
        }

        public virtual void SpawnSpiders(int A)
        {
            numberOfAnchors = A;
            numberOfSpiders = theAnchors[Clamp(numberOfAnchors, 7)].numberOfSpiders;
            vRight = Vector.Cross(Rotation.Vector(), new Vector(0.0f, 0.0f, 1.0f));
            GotoState("SpawnSomeSpiders");
        }

        /// <summary>The yaw from the centre web toward Harry, shifted ahead of him by his speed (both toss variants).</summary>
        Rotator TossYaw(out Vector V)
        {
            V = PlayerHarry.Location - _AragogCenterWeb.Location;
            var rToDest = new Rotator(0, V.Rotation().Yaw, 0);
            int YawOffset = (int)(5000 + 4000 * VSize2D(PlayerHarry.Velocity) / 200);
            if (Vector.Cross(V * new Vector(1.0f, 1.0f, 0.0f), PlayerHarry.Rotation.Vector()).Z > 0) rToDest.Yaw += YawOffset;
            else rToDest.Yaw -= YawOffset;
            return rToDest;
        }

        /// <summary>hgame.AragogAttendentSpawner.TosssSpiderUpFromHole (unused by the shipped script): a spider thrown up from the pit.</summary>
        public virtual void TosssSpiderUpFromHole(bool bPlayShriek)
        {
            var rToDest = TossYaw(out _);
            var vDest = _AragogCenterWeb.Location + rToDest.Vector() * 650;
            vDest.Z = PlayerHarry.Location.Z;
            float rx = RandRange(-125.0f, 125.0f), ry = RandRange(-125.0f, 125.0f);
            vDest += new Vector(rx, ry, 0.0f);
            var vStart = _AragogCenterWeb.Location;
            vStart.Z = PlayerHarry.Location.Z - 500;
            var R = (vStart - vDest).Rotation();
            R.Pitch = 0;
            atSpider = Spawn(typeof(SpiderAttendent), this, default, vStart, R) as SpiderAttendent;
            if (atSpider == null) return;   // Accessed None in the original
            SetupSpider(atSpider);
            atSpider.SetPhysics(EPhysics.PHYS_Falling);
            atSpider.Velocity = ComputeTrajectoryByTime(vStart, vDest, 2.0f);
            atSpider.bIgnoreZonePainDamage = true;
            atSpider.bDespawnable = false;
            atSpider.bPlayScreamWhenInView = bPlayShriek;
            atSpider.GotoState("stateFlyIn");
        }

        /// <summary>hgame.AragogAttendentSpawner.TosssSpiderUpFromHole2: a spider crawling up the start path nearest a spot 400 uu ahead of Harry.</summary>
        public virtual void TosssSpiderUpFromHole2(bool bPlayShriek)
        {
            var rToDest = TossYaw(out _);
            var vStart = _AragogCenterWeb.Location + rToDest.Vector() * 400;
            var ppStart = FindClosestStartPoint(vStart);
            if (ppStart == null) return;   // Accessed None in the original
            vStart = ppStart.Location;
            var R = new Rotator(-32000, (ppStart.Location - _AragogCenterWeb.Location).Rotation().Yaw, 0);
            atSpider = FancySpawn(typeof(SpiderAttendent), this, default, vStart, R) as SpiderAttendent;
            if (atSpider == null) return;
            SetupSpider(atSpider);
            atSpider.SetPhysics(EPhysics.PHYS_Flying);
            atSpider.bIgnoreZonePainDamage = true;
            atSpider.bDespawnable = false;
            atSpider.bPlayScreamWhenInView = bPlayShriek;
            atSpider.FollowPatrolPoints(ppStart.ObjectName);
            atSpider.GotoState("stateCrawlIn");
        }

        public virtual Engine.PatrolPoint FindClosestStartPoint(Vector V)
        {
            float cd = 999999.0f;
            Engine.PatrolPoint cpp = null;
            foreach (var pP in AllActors<Engine.PatrolPoint>(new Name("PP_StartPoint")))
            {
                float D = VSize2D(V - pP.Location);
                if (D < cd) { cd = D; cpp = pP; }
            }
            return cpp;
        }

        public virtual void SetupSpider(SpiderAttendent atSpider)
        {
            var p = SpiderParams(numberOfAnchors, Spidercounter);
            atSpider.attackSpeed = p.attackSpeed;
            atSpider.DrawScale = p.drawingScale;
            atSpider.fDamageAmount = p.DamageAmount;
            atSpider.jumpingDistanceFromHarry = p.jumpingDistanceFromHarry;
            atSpider.numSpellsDefault = p.numSpells;
            atSpider.bDespawnable = true;
            switch (Rand(2))
            {
                case 0: atSpider.ePreAttackAnim = Spider.enumPreAttackAnim.ATTACK_JUMP; break;
                case 1: atSpider.ePreAttackAnim = Spider.enumPreAttackAnim.ATTACK_REAR; break;
            }
        }

        /// <summary>state SpawnSomeSpiders: numberOfSpiders spiders up from the pit (or, without a centre web, at their offsets), nextSpiderDelay apart.</summary>
        public partial class SpawnSomeSpiders
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (AragogAttendentSpawner)a;
                switch (pc)
                {
                    case 0:
                        self.Spidercounter = 0;
                        goto case 1;
                    case 1:
                        if (self.Spidercounter >= self.numberOfSpiders) return Stop;
                        if (self._AragogCenterWeb != null) self.TosssSpiderUpFromHole2(self.Spidercounter == 0);
                        else
                        {
                            var p = self.SpiderParams(self.numberOfAnchors, self.Spidercounter);
                            self.spiderRotation = self.Rotation;
                            self.spiderYaw = p.iRotation * (16384 / 90.0f);
                            self.spiderRotation.Yaw = (int)(self.spiderRotation.Yaw + self.spiderYaw);
                            self.spiderRotation.Yaw = self.spiderRotation.Yaw & 65535;
                            self.vTempOffset = p.offsetFromSpawner;
                            self.vOffsetSide = self.vRight * self.vTempOffset.X;
                            self.vOffsetFront = self.Rotation.Vector() * self.vTempOffset.Y;
                            self.vOffsetUp = new Vector(0.0f, 0.0f, self.vTempOffset.Z);
                            self.vOffset = self.vOffsetSide + self.vOffsetFront + self.vOffsetUp;
                            self.atSpider = self.Spawn(typeof(SpiderAttendent), self, default, self.Location + self.vOffset, self.spiderRotation) as SpiderAttendent;
                            if (self.atSpider != null) self.SetupSpider(self.atSpider);
                        }
                        self.Sleep(self.theAnchors[Clamp(self.numberOfAnchors, 7)].nextSpiderDelay);
                        return 2;
                    case 2:
                        self.Spidercounter++;
                        goto case 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.SpiderAttendent: Aragog's attendant spider. It crawls up out of the pit along a patrol path
    /// (stateCrawlIn, a scream event), then attacks Harry like a large spider (pre-attack anim, walk at him, bite
    /// fDamageAmount; a pause to menace every 6–10 s); Rictusempra stuns it, numSpells hits flip it (OutForTheCount,
    /// gone in a web puff).
    /// </summary>
    public partial class SpiderAttendent
    {
        static readonly string[] _begin = { "Begin" };
        static readonly string[] _beginLoop = { "Begin", "Loop" };
        static SpiderAttendent _default;
        static SpiderAttendent Def => _default ??= new SpiderAttendent();

        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation)
        {
            base.HandleSpellRictusempra(spell, vHitLocation);
            if (!IsInState("OutForTheCount") && !IsInState("HitBySpell"))
            {
                GroundSpeed = NormalSpeed;
                GotoState("HitBySpell");
                return true;
            }
            if (IsInState("HitBySpell"))
            {
                GroundSpeed = NormalSpeed;
                return true;
            }
            return false;
        }

        public override void Global_Landed(Vector HitNormal)
        {
            base.Global_Landed(HitNormal);
            var landedRotation = Rotation;
            landedRotation.Pitch = 0;
            SetRotation(landedRotation);
            if (!IsInState("OutForTheCount")) GotoState("preAttackCheck");
        }

        public override bool PawnCantStandOnMe() => false;

        /// <summary>Co-op (not the original, O2 round 3, Coop.cs): the Harry the attendant goes for — Aragog's Victim (the
        /// party member who last hit him), else PlayerHarry (always, with one player).</summary>
        public harry Prey { get { foreach (var ar in AllActors<Aragog>()) return ar.Victim ?? PlayerHarry; return PlayerHarry; } }

        public virtual bool ReadyPosition() => VSize(Prey.Location - Location) < savedCollision + Prey.CollisionRadius - 9 * DrawScale;

        /// <summary>hgame.SpiderAttendent.Timer: SetCollision(true, true) (the omitted bBlockPlayers keeps its value).</summary>
        public override void Global_Timer() => SetCollision(true, true, bBlockPlayers);

        public virtual void PlayScream()
        {
            Snd("HPSounds.Critters_sfx.snail_falling", 0.8f, 1.2f);
            Snd("HPSounds.Critters_sfx.imp_ouch_03", 0.8f, 1.2f);
            Snd("HPSounds.Critters_sfx.imp_scream", 1.3f, 1.5f);
            Snd("HPSounds.Critters_sfx.PIX_attack_04", 0.8f, 1.2f);
        }

        void Snd(string s, float p0, float p1) => PlaySound(new ObjRef(s), SoundSlot.None, null, false, null, RandRange(p0, p1));

        void Snd(string s, float v0, float v1, float radius, float p0, float p1)
        {
            float vol = RandRange(v0, v1), pitch = RandRange(p0, p1);
            PlaySound(new ObjRef(s), SoundSlot.None, vol, false, radius, pitch);
        }

        void ScaledCollision(float dr) => SetCollisionSize(Def.CollisionRadius * DrawScale / Def.DrawScale - dr, Def.CollisionHeight * DrawScale / Def.DrawScale);

        bool InCut() => (PlayerHarry.myHUD as baseHUD)?.bCutSceneMode ?? false;

        /// <summary>state preAttackSetup: after a random pause, its scaled collision, then walk to Harry when level with him.</summary>
        public partial class preAttackSetup
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(self.FRand());
                        return 1;
                    case 1:
                        self.SetTimer(2.0f, false);
                        if (self.DrawScale != Def.DrawScale) self.ScaledCollision(0f);
                        self.SetLocation2(self.Location);
                        self.savedCollision = self.CollisionRadius;
                        self.numSpells = self.numSpellsDefault;
                        if (self.Location.Z <= self.Prey.Location.Z + self.Prey.EyeHeight)
                        {
                            self.LoopAnim("Walk");
                            self.MoveToward(self.Prey);
                            return 2;
                        }
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        return Stop;
                    case 2:
                        self.GotoState("preAttackCheck");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state stateFlyIn (thrown up from the pit): a scream when it comes into Harry's view; faces Harry; landing → preAttackSetup.</summary>
        public partial class stateFlyIn
        {
            public override void Landed(Actor a, Vector HitNormal) => a.GotoState("preAttackSetup");

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderAttendent)a;
                var cam = self.PlayerHarry.Cam;
                if (self.bPlayScreamWhenInView && cam != null && Vector.Dot(Normal(self.Location - cam.Location), cam.Rotation.Vector()) > 0.65f)
                {
                    self.bPlayScreamWhenInView = false;
                    self.PlayScream();
                }
                self.DesiredRotation.Yaw = (self.Prey.Location - self.Location).Rotation().Yaw;
            }
        }

        static HPawn.HPawnState PatrolNode => (HPawn.HPawnState)ClassStates.For(typeof(SpiderAttendent)).Find("patrol");
        static StateNode PatrolCode => ClassStates.For(typeof(SpiderAttendent)).Find("patrol").FindLabel(new Name("Begin"), out _);

        /// <summary>
        /// state stateCrawlIn extends patrol: walking up its patrol path; at the last point ('done') walking physics and
        /// preAttackSetup; a 'scream' event screams. Not the original's mechanism: the scaffold does not model the state
        /// inheritance, so the patrol state's members (the class's patrol: Characters → HPawn) are forwarded here (as
        /// HPawn.stateLeadingActor in LeadActor.cs).
        /// </summary>
        public partial class stateCrawlIn
        {
            public override void patrolPlayRunAnim(HPawn self) => self.LoopAnim("Walk");

            public override void PawnAtPatrolPoint(HPawn self, Engine.PatrolPoint pP)
            {
                if (pP != null && pP.NextPatrolPoint == null) OnEvent(self, new Name("done"));
            }

            public override void OnEvent(Pawn p, Name EventName)
            {
                var self = (SpiderAttendent)p;
                if (EventName == new Name("done"))
                {
                    self.SetPhysics(EPhysics.PHYS_Walking);
                    self.SetLocation2(self.Location);
                    self.GotoState("preAttackSetup");
                }
                else if (EventName == new Name("scream")) self.PlayScream();
            }

            public override bool ShouldPlayIdleOnRelease(Pawn self) => PatrolNode.ShouldPlayIdleOnRelease(self);
            public override void startup(HPawn self) => PatrolNode.startup(self);
            public override void EndState(Actor a) => PatrolNode.EndState(a);
            public override void Tick(Actor a, float dtime) => PatrolNode.Tick(a, dtime);
            public override string[] Labels => PatrolCode.Labels;
            public override int Code(Actor a, int pc) => PatrolCode.Code(a, pc);
        }

        /// <summary>state preAttackCheck: attacking at attackSpeed; far from Harry the pre-attack anim first.</summary>
        public partial class preAttackCheck
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                self.bAttacking = true;
                self.GroundSpeed = self.attackSpeed;
                self.GotoState(VSize2D(self.Prey.Location - self.Location) > self.jumpingDistanceFromHarry ? "playPreAttackAnim" : "AttackHarry");
                return Stop;
            }
        }

        /// <summary>state playPreAttackAnim: face Harry; none: a pause; jump: walk2jump, jump, jump2walk; rear: a hiss and webattack.</summary>
        public partial class playPreAttackAnim
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                switch (pc)
                {
                    case 0:
                        self.Acceleration = Vector.Zero;
                        self.Velocity = Vector.Zero;
                        self.vTemp = new Vector(self.Prey.Location.X, self.Prey.Location.Y, self.Location.Z);
                        self.vDir = Normal(self.vTemp - self.Location);
                        self.DesiredRotation = self.vDir.Rotation();
                        switch (self.ePreAttackAnim)
                        {
                            case enumPreAttackAnim.ATTACK_NONE: self.Sleep(0.5f); return 20;
                            case enumPreAttackAnim.ATTACK_JUMP: self.PlayAnim("walk2jump"); self.FinishAnim(); return 1;
                            case enumPreAttackAnim.ATTACK_REAR:
                                if (self.Rand(2) == 0) self.Snd("HPSounds.Critters_sfx.SPI_large_Hiss1", 0.6f, 1.0f, 200000f, 0.8f, 1.2f);
                                else self.Snd("HPSounds.Critters_sfx.SPI_large_Hiss2", 0.6f, 1.0f, 200000f, 0.8f, 1.2f);
                                self.PlayAnim("webattack"); self.FinishAnim(); return 10;
                        }
                        goto case 20;
                    case 1:
                        self.Snd("HPSounds.Critters_sfx.SPI_large_preattack", 0.6f, 1.0f, 200000f, 3.5f, 4.4f);
                        self.LoopAnim("Jump");
                        self.Sleep(0.3f); return 2;
                    case 2: self.PlayAnim("jump2walk"); self.FinishAnim(); return 20;
                    case 10: self.Sleep(0.4f); return 20;
                    case 20: self.GotoState("AttackHarry"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state AttackHarry: walk at Harry; close enough → bite (not in a cut scene); after 6–10 s menace; attack noises.</summary>
        public partial class AttackHarry
        {
            public override void BeginState(Actor a)
            {
                var self = (SpiderAttendent)a;
                self.ScaledCollision(self.DrawScale >= 1.0f ? 14 * self.DrawScale : 17f);
                self.moveToHarryTime = self.Rand(5) + 6;
            }

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderAttendent)a;
                self.Global_Tick(DeltaTime);
                if (self.ReadyPosition() && !self.InCut()) self.GotoState("stateBiteHarry");
                self.moveToHarryTime -= DeltaTime;
                if (self.moveToHarryTime <= 0) self.GotoState("stateBeMenacing");
                self.randomAttackSfx -= DeltaTime;
                if (self.randomAttackSfx <= 0)
                {
                    self.randomAttackSfx = self.FRand() * 4 + 1;
                    self.playAttackSound();
                }
            }

            public override string[] Labels => _beginLoop;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                switch (pc)
                {
                    case 0:
                        self.LoopAnim("Walk", 1.0f);
                        self.eVulnerableToSpell = ESpellType.SPELL_Rictusempra;
                        self.vDir = Normal(self.Prey.Location - self.Location);
                        self.Acceleration = self.vDir * self.attackSpeed;
                        goto case 1;
                    case 1: self.MoveToward(self.Prey); return 2;
                    case 2: self.Sleep(0.1f); return 3;
                    case 3: goto case 1;
                }
                return Stop;
            }
        }

        /// <summary>state stateBeMenacing: stand facing Harry 1–3 s (biting if he comes close), then attack again.</summary>
        public partial class stateBeMenacing
        {
            public override void BeginState(Actor a) => ((SpiderAttendent)a).menacingTime = a.Rand(3) + 1;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderAttendent)a;
                self.Global_Tick(DeltaTime);
                if (self.ReadyPosition() && !self.InCut()) self.GotoState("stateBiteHarry");
                self.menacingTime -= DeltaTime;
                if (self.menacingTime <= 0) self.GotoState("preAttackCheck");
                self.vDir = Normal(self.Prey.Location - self.Location);
                self.vRot = (self.Prey.Location - self.Location).Rotation();
                self.DesiredRotation = self.vRot;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                a.LoopAnim("Idle");
                a.Acceleration = Vector.Zero;
                a.Velocity = Vector.Zero;
                return Stop;
            }
        }

        /// <summary>state stateBiteHarry: the lunge; Harry within reach takes fDamageAmount; back off; attack again.</summary>
        public partial class stateBiteHarry
        {
            public override void EndState(Actor a)
            {
                var self = (SpiderAttendent)a;
                self.ScaledCollision(0f);
                self.SetCollision(true, true, true);
                self.bAttacking = false;
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                switch (pc)
                {
                    case 0:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.Snd("HPSounds.Critters_sfx.SPI_large_jump", 0.9f, 1.0f, 20000f, 0.8f, 1.2f);
                        self.PlayAnim("Attack", 2.0f);
                        self.Sleep(0.3f); return 1;
                    case 1:
                        if (self.Rand(2) == 0) self.Snd("HPSounds.Critters_sfx.SPI_large_bite1", 0.9f, 1.0f, 250f, 0.8f, 1.2f);
                        else self.Snd("HPSounds.Critters_sfx.SPI_large_bite2", 0.9f, 1.0f, 250f, 0.8f, 1.2f);
                        self.Sleep(0.04f); return 2;
                    case 2:
                        if (VSize(self.Prey.Location - self.Location) < self.savedCollision + self.Prey.CollisionRadius)
                            self.Prey.TakeDamage((int)self.fDamageAmount, self.Instigator, Vector.Zero, Vector.Zero, new Name("attendentSpider"));
                        self.Velocity = Normal(self.Location - self.Prey.Location) * self.GroundSpeed;
                        self.Acceleration = Normal(self.Location - self.Prey.Location) * self.GroundSpeed * 2;
                        self.PlayAnim("lungeAttackend", 1.3f);
                        self.FinishAnim(); return 3;
                    case 3: self.Sleep(0.15f); return 4;
                    case 4: self.GotoState("preAttackCheck"); return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HitBySpell: stunned timeStunnedWhenHit s (one spell less); none left → OutForTheCount.</summary>
        public partial class HitBySpell
        {
            public override void BeginState(Actor a)
            {
                var self = (SpiderAttendent)a;
                self.bStunned = false;
                self.fStunned = self.timeStunnedWhenHit;
                self.ScaledCollision(0f);
                self.numSpells--;
            }

            public override void EndState(Actor a) => ((SpiderAttendent)a).bStunned = false;

            public override void Tick(Actor a, float DeltaTime)
            {
                var self = (SpiderAttendent)a;
                self.Global_Tick(DeltaTime);
                if (!self.bStunned) return;
                self.fStunned -= DeltaTime;
                if (self.fStunned <= 0) self.GotoState("preAttackCheck");
            }

            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                switch (pc)
                {
                    case 0:
                        self.Snd("HPSounds.Critters_sfx.SPI_hit", 0.9f, 1.0f, 2000f, 0.8f, 1.2f);
                        if (self.Rand(2) == 0) self.Snd("HPSounds.Critters_sfx.SPI_large_ouch1", 0.9f, 1.0f, 2000f, 0.8f, 1.2f);
                        else self.Snd("HPSounds.Critters_sfx.SPI_large_ouch2", 0.9f, 1.0f, 2000f, 0.8f, 1.2f);
                        if (self.numSpells > 0)
                        {
                            self.Velocity = Vector.Zero;
                            self.Acceleration = Vector.Zero;
                            self.bStunned = true;
                            self.PlayAnim("lungeAttackStart", 1f, 0.2f);
                            self.FinishAnim(); return 1;
                        }
                        self.GotoState("OutForTheCount"); return Stop;
                    case 1:
                        self.LoopAnim("Idle", 1f, 0.5f);
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state OutForTheCount: flipped onto its back (OutForTheCount event), a web puff, gone.</summary>
        public partial class OutForTheCount
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderAttendent)a;
                switch (pc)
                {
                    case 0:
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.TriggerEvent(new Name("OutForTheCount"), self, null);
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        self.PlayAnim("flippedOver", 1.4f);
                        self.Sleep(0.72f); return 1;
                    case 1:
                        self.Snd("HPSounds.Critters_sfx.SPI_large_LandOnBack", 0.9f, 1.0f, 200000f, 0.8f, 1.2f);
                        self.Sleep(0.5f); return 2;
                    case 2:
                        self.LoopAnim("idleOnBack");
                        self.SetCollisionSize(self.PlayerHarry.CollisionRadius, Def.CollisionHeight);
                        self.Sleep(0.2f); return 3;
                    case 3:
                        self.fxDestroy1ParticleEffect = self.Spawn(typeof(HP.Game.HP2.HPParticle.WebFx), null, default, self.Location) as Engine.ParticleFX;
                        self.fxDestroy2ParticleEffect = self.Spawn(typeof(HP.Game.HP2.HPParticle.WebDust), null, default, self.Location) as Engine.ParticleFX;
                        self.Sleep(0.1f); return 4;
                    case 4:
                        self.fxDestroy1ParticleEffect?.Shutdown();
                        self.fxDestroy2ParticleEffect?.Shutdown();
                        self.Sleep(0.05f); return 5;
                    case 5: self.Destroy(); return Stop;
                }
                return Stop;
            }
        }
    }
}
