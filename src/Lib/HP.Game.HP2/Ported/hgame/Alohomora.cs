using System;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// Owner feedback L34 / L37 / L40 (H2.md third round, 2026-11-14): Alohomora and the props it (and Flipendo) opens.
// Before: hgame.spellAlohomora was a scaffold stub (its stateIdle never started the flight), the chests (hgame.chestbronze
// and its ChestWood/ChestIron/ChestGold), the cauldrons (hgame.bronzecauldron) and the spawners (hgame.GenericSpawner:
// cigar/jewel/music boxes, decanters, knights, the invisible spawners in front of cracked walls) had no states ported, so a
// cast locked on and nothing opened; hgame.Despawner.Touch (the gnome holes) never marked a thrown gnome.

namespace HP.Game.HP2.hgame
{
    public partial class harry
    {
        /// <summary>hgame.harry.GetHealth: the health counter over its current potential.</summary>
        public virtual float GetHealth()
        {
            var it = GetHealthStatusItem();
            return it != null ? it.GetCountToCurrPotentialRatio() : 0f;   // Accessed None in the original without a status manager
        }
    }

    /// <summary>Hand port of hgame.spellAlohomora: flies (a little upward at first) and seeks; an HPawn decides with HandleSpellAlohomora.</summary>
    public partial class spellAlohomora
    {
        /// <summary>hgame.spellAlohomora.PostBeginPlay: baseSpell's, then the direction tilted up by 0.3.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            CurrentDir = Normal(Rotation.Vector() + new Vector(0f, 0f, 0.3f));
        }

        public override void OnSpellShutdown() { }
        public override bool OnSpellHitHPawn(Actor aHit, Vector vHitLocation) => ((HPawn)aHit).HandleSpellAlohomora(this, vHitLocation);

        /// <summary>state stateIdle (auto): fly.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc) { a.GotoState("StateFlying"); return Stop; }
        }

        /// <summary>state StateFlying: speed along the rotation; seek each tick; the fly particles follow.</summary>
        public partial class StateFlying
        {
            public override void BeginState(Actor a)
            {
                var self = (spellAlohomora)a;
                self.Velocity = self.Rotation.Vector() * self.Speed;
            }

            public override void Tick(Actor a, float fTimeDelta)
            {
                var self = (spellAlohomora)a;
                self.Global_Tick(fTimeDelta);
                if (self.bDeleteMe) return;
                self.UpdateRotationWithSeeking(fTimeDelta);
                self.fxFlyParticleEffect?.SetLocation(self.Location);
            }
        }
    }

    /// <summary>Hand port of hgame.HAlohomora (a prop that Alohomora explodes: its Event, then gone).</summary>
    public partial class HAlohomora
    {
        /// <summary>hgame.HAlohomora.PreBeginPlay (no Super call): player 1's Harry.</summary>
        public override void Global_PreBeginPlay() => PlayerHarry = Level?.PlayerHarryActor as harry;

        /// <summary>hgame.HAlohomora.Destroyed.</summary>
        public override void Global_Destroyed()
        {
            fxExplode?.Shutdown();
            base.Global_Destroyed();
        }

        /// <summary>hgame.HAlohomora.HandleSpellAlohomora.</summary>
        public override bool Global_HandleSpellAlohomora(baseSpell spell, Vector vHitLocation)
        {
            OnAlohomoraExplode();
            return true;
        }

        /// <summary>hgame.HAlohomora.OnAlohomoraExplode: the Event, destroyed.</summary>
        public virtual void OnAlohomoraExplode()
        {
            TriggerEvent(Event, null, null);
            Destroy();
        }
    }

    /// <summary>Hand port of hgame.chestbronze (and so ChestWood / ChestIron / ChestGold): Alohomora opens it, the beans fly out.</summary>
    public partial class chestbronze
    {
        public virtual int GetMaxEjectedObjects() => nMAX_EJECTED_OBJECTS;

        /// <summary>hgame.chestbronze.SetupRandomBeans: a chocolate frog first when Harry is hurt (chance 30 − health·30 %), else a random bean colour each.</summary>
        public virtual void SetupRandomBeans()
        {
            for (int i = 0; i < iNumberOfBeans; i++)
            {
                if (Rand(100) < 30f - PlayerHarry.GetHealth() * 30f && i == 0) EjectedObjects[i] = typeof(ChocolateFrog);
                else
                {
                    switch (Rand(5))
                    {
                        case 0: EjectedObjects[i] = typeof(BlueJellyBean); break;
                        case 1: EjectedObjects[i] = typeof(GreenJellyBean); break;
                        case 2: EjectedObjects[i] = typeof(SpottedJellyBean); break;
                        case 3: EjectedObjects[i] = typeof(GreenPurpleCheckerBean); break;
                        case 4: EjectedObjects[i] = typeof(RedBlackStripeBean); break;
                    }
                }
            }
        }

        /// <summary>state stillOpen: no longer a target, the open pose.</summary>
        public partial class stillOpen
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (chestbronze)a;
                self.bProjTarget = false;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.LoopAnim("End");
                return Stop;
            }
        }

        /// <summary>state waitforspell (auto): an opened chest (travelled) stays open; Alohomora turns it over.</summary>
        public partial class waitforspell
        {
            public override void BeginState(Actor a)
            {
                var self = (chestbronze)a;
                if (self.bOpened) self.GotoState("stillOpen");
            }

            public override bool HandleSpellAlohomora(HPawn self, baseSpell spell, Vector vHitLocation)
            {
                self.GotoState("turnover");
                return true;
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (chestbronze)a;
                if (!self.bOpened) self.LoopAnim("Start");
                return Stop;
            }
        }

        /// <summary>state turnover: open (sound, 'Open'), then the beans one by one 0.3–0.6 s apart, then the open pose.</summary>
        public partial class turnover
        {
            /// <summary>hgame.chestbronze.turnover.BeginState (its debug ClientMessage dropped).</summary>
            public override void BeginState(Actor a) => ((chestbronze)a).bOpened = true;

            /// <summary>hgame.chestbronze.turnover.generateobject: object iBean flies out (a flash, FancySpawn, velocity by kind, the bean/card sound).</summary>
            public override void generateobject(chestbronze self)
            {
                bool bPlayWCardSound = false, bPlayBeanSound = false;
                int i = self.iBean;
                var Vel = self.ObjectStartVelocity[i];
                Vel.X += -16 + self.Rand(96);
                if (Vel.X < 0f) Vel.X = 0f;
                var SpawnDirection = self.Rotation;
                Vel = Rot(Vel, SpawnDirection);
                var Dir = Rot(self.ObjectStartPoint[i], SpawnDirection) + self.Location;
                self.Spawn(typeof(HPParticle.Spawn_flash_1), null, default, Dir, new Rotator(0, 0, 0));
                var newSpawn = self.FancySpawn(self.EjectedObjects[i], null, default, Dir, self.Rotation);
                if (newSpawn == null) return;   // Accessed None in the original
                if (newSpawn is ChocolateFrog)
                {
                    newSpawn.Velocity = Vel * 2f;
                    bPlayBeanSound = true;
                }
                else if (newSpawn is WizardCardIcon)
                {
                    Vel = self.ObjectStartVelocity[i];
                    Vel.X += 20f;
                    Vel = Rot(Vel, SpawnDirection);
                    newSpawn.Velocity = Vel;
                    var HarryDirection = (self.PlayerHarry.Location - Dir).Rotation();
                    var DifRotation = HarryDirection - SpawnDirection;
                    DifRotation.Yaw &= 65535;
                    if (DifRotation.Yaw > 32767) DifRotation.Yaw -= 65536;
                    if (Math.Abs(DifRotation.Yaw) < 8192 && (self.PlayerHarry.Location - Dir).Size() < 50f)
                        newSpawn.Velocity = DifRotation.Yaw > 0 ? Unrot(newSpawn.Velocity, new Rotator(0, 14336, 0)) : Rot(newSpawn.Velocity, new Rotator(0, 14336, 0));
                    newSpawn.SetLocation(self.Location + newSpawn.Velocity);
                    bPlayWCardSound = true;
                }
                else
                {
                    newSpawn.Velocity = Vel;
                    bPlayBeanSound = true;
                    newSpawn.SetPhysics(EPhysics.PHYS_Falling);
                }
                newSpawn.bPersistent = self.bMakeSpawnPersistent;
                if (bPlayWCardSound) self.PlaySound(new ObjRef("HPSounds.Magic_sfx.vendor_spawn_WC"));
                else if (bPlayBeanSound) self.PlaySound(new ObjRef(BeanSound(self.Rand(3))));
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (chestbronze)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = false;
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.PlaySound(new ObjRef("HPSounds.General.wood_chest_open"));
                        self.PlayAnim("Open");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        if (self.bRandomBeans) self.SetupRandomBeans();
                        self.iBean = 0;
                        goto case 101;
                    case 101:
                        if (self.iBean >= self.iNumberOfBeans) { self.LoopAnim("End"); return Stop; }
                        self.generateobject();
                        self.Sleep(self.RandRange(0.3f, 0.6f));
                        return 102;
                    case 102:
                        self.iBean++;
                        goto case 101;
                }
                return Stop;
            }
        }

        internal static string BeanSound(int r) => r == 0 ? "HPSounds.Magic_sfx.spawn_bean01" : r == 1 ? "HPSounds.Magic_sfx.spawn_bean02" : "HPSounds.Magic_sfx.spawn_bean03";
    }

    /// <summary>Hand port of hgame.bronzecauldron: Flipendo tips it over and up to three beans fly out.</summary>
    public partial class bronzecauldron
    {
        public virtual int GetMaxEjectedObjects() => nMAX_EJECTED_OBJECTS;

        /// <summary>hgame.bronzecauldron.SetupRandomBeans: at most 3; a chocolate frog first when Harry is hurt, else beans.</summary>
        public virtual void SetupRandomBeans()
        {
            if (iNumberOfBeans > 3) iNumberOfBeans = 3;
            for (int i = 0; i < iNumberOfBeans; i++)
                EjectedObjects[i] = Rand(100) < 30f - PlayerHarry.GetHealth() * 30f && i == 0 ? typeof(ChocolateFrog) : typeof(Jellybean);
        }

        /// <summary>state stillOpen: no longer a target, the tipped pose.</summary>
        public partial class stillOpen
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (bronzecauldron)a;
                self.bProjTarget = false;
                self.eVulnerableToSpell = ESpellType.SPELL_None;
                self.LoopAnim("End");
                return Stop;
            }
        }

        /// <summary>state waitforspell (auto): Flipendo tips it over.</summary>
        public partial class waitforspell
        {
            public override void BeginState(Actor a)
            {
                var self = (bronzecauldron)a;
                if (self.bOpened) self.GotoState("stillOpen");
            }

            public override bool HandleSpellFlipendo(HPawn self, baseSpell spell, Vector vHitLocation)
            {
                self.GotoState("turnover");
                return true;
            }
        }

        /// <summary>state turnover: the flip sound and 'tipover', then the beans all at once, then 'tipped'.</summary>
        public partial class turnover
        {
            /// <summary>hgame.bronzecauldron.turnover.generateobject.</summary>
            public override void generateobject(bronzecauldron self)
            {
                if (self.bRandomBean) self.SetupRandomBeans();
                for (int i = 0; i < self.iNumberOfBeans; i++)
                {
                    var Vel = self.ObjectStartVelocity[i];
                    Vel.X += self.Rand(64);
                    var SpawnDirection = self.Rotation;
                    SpawnDirection.Yaw += 5000;
                    Vel = Rot(Vel, SpawnDirection);
                    var Dir = Rot(self.ObjectStartPoint[i], SpawnDirection) + self.Location;
                    self.Spawn(typeof(HPParticle.Spawn_flash_2), null, default, Dir, new Rotator(0, 0, 0));
                    var newSpawn = self.FancySpawn(self.EjectedObjects[i], null, default, Dir);
                    if (newSpawn == null) continue;   // "cauldron spawn failed" (then Accessed None in the original)
                    if (newSpawn is ChocolateFrog || newSpawn is WizardCardIcon)
                    {
                        Vel.Z *= 2f;
                        newSpawn.Velocity = Vel * 2f;
                    }
                    else
                    {
                        newSpawn.Velocity = Vel;
                        newSpawn.SetPhysics(EPhysics.PHYS_Falling);
                    }
                    newSpawn.bPersistent = self.bMakeSpawnPersistent;
                }
                self.PlaySound(new ObjRef(chestbronze.BeanSound(self.Rand(3))));
            }

            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (bronzecauldron)a;
                switch (pc)
                {
                    case 0:
                        self.bProjTarget = false;
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        self.PlaySound(new ObjRef("HPSounds.General.cauldron_flip"));
                        self.PlayAnim("tipover");
                        self.FinishAnim();
                        return 100;
                    case 100:
                        self.generateobject();
                        self.LoopAnim("tipped");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of hgame.GenericSpawner (cigar/jewel/music boxes, decanters, oil cans, plant pots, jars, knights, the
    /// invisible spawners): the spell it is vulnerable to opens it and goodies fly out; Lives times, then its end pose
    /// (or gone) and EventName.
    /// </summary>
    public partial class GenericSpawner
    {
        /// <summary>hgame.GenericSpawner.PostBeginPlay: the saved spell, how many goodie classes, exact numbers or a random count.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            if (!bInitialized)
            {
                eVulnerableToSpellSaved = eVulnerableToSpell;
                bInitialized = true;
            }
            int I;
            for (I = 0; I < MAX_SPAWNED_GOODIES; I++) if (GoodieToSpawn[I] == null) break;
            HowManyObjectsToSpawn = I;
            if (Lives <= 0) HowManyObjectsToSpawn = 0;
            bSpawnExactNumbers = false;
            for (I = 0; I < MAX_SPAWNED_GOODIES; I++) if (GoodiesNumber[I] != 0) bSpawnExactNumbers = true;
            if (HowManyObjectsToSpawn <= 0) eVulnerableToSpell = ESpellType.SPELL_None;
        }

        /// <summary>hgame.GenericSpawner.FindBaseParticlePos: StartPos turned by the rotation, or the StartBone.</summary>
        public virtual void FindBaseParticlePos() => BaseParticlePos = StartOffset() + Location;

        Vector StartOffset()
        {
            var Dir = Rot(StartPos, Rotation);
            if (!StartBone.IsNone && BoneNumber(StartBone) >= 0) Dir = BonePos(StartBone) - Location;
            return Dir;
        }

        /// <summary>
        /// hgame.GenericSpawner.SpawnObject: a goodie (Index, or a random class) thrown in a random direction within ~45° of
        /// the facing, 50–100 uu/s out and 100–200 up (or StartVel); a random flash and bean sound.
        /// </summary>
        public virtual void SpawnObject(int Index)
        {
            if (HowManyObjectsToSpawn <= 0) return;
            var N = Rotation.Vector();
            N.Z = 0f;
            float angle;
            Vector V;
            while (true)
            {
                angle = RandRange(0f, 6.2832f);
                V = new Vector((float)Math.Cos(angle), (float)Math.Sin(angle), 0f);
                if (N.X == 0f && N.Y == 0f) break;
                if (Vector.Dot(V, N) / VSize2D(N) > 0.7f) break;
            }
            float Length = RandRange(50f, 100f);
            var Vel = new Vector(Length * (float)Math.Cos(angle), Length * (float)Math.Sin(angle), 100f + FRand() * 100f);
            var Dir = StartOffset() + Location;
            var cls = Index < 0 ? GoodieToSpawn[Rand(HowManyObjectsToSpawn)] : GoodieToSpawn[Index];
            var newSpawn = Spawn(cls, null, default, Dir);
            if (newSpawn != null)   // Accessed None in the original when the spawn fails
            {
                newSpawn.Velocity = StartVel.X == 0f && StartVel.Y == 0f && StartVel.Z == 0f ? Vel : StartVel;
                newSpawn.SetPhysics(EPhysics.PHYS_Falling);
            }
            switch (Rand(3))
            {
                case 0: Spawn(typeof(HPParticle.Spawn_flash_1), null, default, Dir); break;
                case 1: Spawn(typeof(HPParticle.Spawn_flash_2), null, default, Dir); break;
                case 2: Spawn(typeof(HPParticle.Spawn_flash_3), null, default, Dir); break;
            }
            PlaySound(new ObjRef(chestbronze.BeanSound(Rand(3))));
            if (newSpawn != null) newSpawn.bPersistent = bMakeSpawnPersistent;
        }

        public override bool Global_HandleSpellFlipendo(baseSpell spell, Vector vHitLocation) { base.Global_HandleSpellFlipendo(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool Global_HandleSpellAlohomora(baseSpell spell, Vector vHitLocation) { base.Global_HandleSpellAlohomora(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool Global_HandleSpellDiffindo(baseSpell spell, Vector vHitLocation) { base.Global_HandleSpellDiffindo(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool HandleSpellEcto(baseSpell spell, Vector vHitLocation) { base.HandleSpellEcto(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool HandleSpellLumos(baseSpell spell, Vector vHitLocation) { base.HandleSpellLumos(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool HandleSpellRictusempra(baseSpell spell, Vector vHitLocation) { base.HandleSpellRictusempra(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool HandleSpellSkurge(baseSpell spell, Vector vHitLocation) { base.HandleSpellSkurge(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }
        public override bool Global_HandleSpellSpongify(baseSpell spell, Vector vHitLocation) { base.Global_HandleSpellSpongify(spell, vHitLocation); GotoState("stateHitBySpell"); return true; }

        /// <summary>state stateStart (auto): the closed (or, with no lives, the end) pose.</summary>
        public partial class stateStart
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GenericSpawner)a;
                if (self.Lives <= 0) { if (!self.Anims.End.IsNone) self.LoopAnim(self.Anims.End); }
                else if (!self.Anims.Start.IsNone) self.LoopAnim(self.Anims.Start);
                return Stop;
            }
        }

        /// <summary>state stateEnd: gone (bDestroable) or the end pose.</summary>
        public partial class stateEnd
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GenericSpawner)a;
                if (self.bDestroable) { self.Destroy(); return Stop; }
                if (!self.Anims.End.IsNone) self.LoopAnim(self.Anims.End);
                return Stop;
            }
        }

        /// <summary>
        /// state stateHitBySpell: a life used, the opening (sound, anim, BaseDelay), base particles, Limits.Min..Max goodies
        /// (or the exact numbers) GoodieDelay apart, the spawning sound; lives left: close and wait again; else EventName and
        /// stateEnd.
        /// </summary>
        public partial class stateHitBySpell
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (GenericSpawner)a;
                switch (pc)
                {
                    case 0:
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        if (self.Lives > 0) self.Lives--;
                        self.FinishAnim();
                        return 100;
                    case 100:
                        if (self.Anims.Opening.IsNone) goto case 103;
                        if (!self.Snds.Opening.IsNone) self.PlaySound(self.Snds.Opening, SoundSlot.None);
                        self.PlayAnim(self.Anims.Opening);
                        self.Sleep(self.BaseDelay);
                        return 101;
                    case 101:
                        self.FinishAnim();
                        return 103;
                    case 103:
                        if (self.BaseParticles != null)
                        {
                            self.FindBaseParticlePos();
                            self.Spawn(self.BaseParticles, null, default, self.BaseParticlePos);
                        }
                        self.RandomNums = self.Limits.Min >= self.Limits.Max ? self.Limits.Min : (int)self.RandRange(self.Limits.Min, self.Limits.Max);
                        self.CurrentNum = 0;
                        self.CurrentNum1 = 0;
                        goto case 104;
                    case 104:
                        // The goodies: one per GoodieDelay (random classes, or GoodiesNumber[CurrentNum] of each class).
                        if (!self.bSpawnExactNumbers)
                        {
                            if (self.CurrentNum >= self.RandomNums) goto case 106;
                        }
                        else
                        {
                            while (self.CurrentNum < MAX_SPAWNED_GOODIES && self.CurrentNum1 >= self.GoodiesNumber[self.CurrentNum]) { self.CurrentNum++; self.CurrentNum1 = 0; }
                            if (self.CurrentNum >= MAX_SPAWNED_GOODIES) goto case 106;
                        }
                        self.Sleep(self.GoodieDelay);
                        return 105;
                    case 105:
                        if (!self.bSpawnExactNumbers) { self.SpawnObject(-1); self.CurrentNum++; }
                        else { self.SpawnObject(self.CurrentNum); self.CurrentNum1++; }
                        goto case 104;
                    case 106:
                        if (!self.Snds.Spawning.IsNone) self.PlaySound(self.Snds.Spawning, SoundSlot.Misc);
                        if (self.Lives > 0)
                        {
                            if (!self.Anims.Closing.IsNone)
                            {
                                if (!self.Snds.Closing.IsNone) self.PlaySound(self.Snds.Closing, SoundSlot.None);
                                self.PlayAnim(self.Anims.Closing);
                                self.FinishAnim();
                                return 107;
                            }
                            goto case 107;
                        }
                        self.eVulnerableToSpell = ESpellType.SPELL_None;
                        if (!self.EventName.IsNone) self.TriggerEvent(self.EventName, null, null);
                        self.GotoState("stateEnd");
                        return Stop;
                    case 107:
                        self.eVulnerableToSpell = self.eVulnerableToSpellSaved;
                        self.GotoState("stateStart");
                        return Stop;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of hgame.Despawner (the gnome holes in the garden walls): a despawnable pawn entering it is marked despawned (and sends EventName).</summary>
    public partial class Despawner
    {
        /// <summary>
        /// **Not the original (owner feedback L59, FB1119: "gnomes and imps thrown into a wall pit are not sucked in and
        /// removed").** Harry's accurate throw (harry.HarryAccurateThrowObject) lobs a creature onto the TargetPoint that
        /// sits inside a hole's Despawner box; the hole only takes it if the creature's box passes the hole's opening (an
        /// arch about 72 uu wide and 70 high, the lob's apex ~60 at the release height): from closer than ~170 uu, or a
        /// little off the hole's axis, it strikes the wall above or beside the opening and drops in front of it (sim
        /// FB1119SimTests.L59*). Here such a throw — aimed at a hole — that stalls against the wall or lands within
        /// <see cref="SuckRadius"/> of its target is drawn into the hole and taken as if it had touched the box.
        /// </summary>
        public const float SuckRadius = 160f;
        /// <summary>Creatures this hole drew in (tests, logs).</summary>
        public int SuckedIn;

        /// <summary>Records the hole a throw aims at: the Despawner whose box holds the throw's target (none: no record).</summary>
        public static void NoteThrowAt(HPawn hp, Actor Target)
        {
            hp.ThrowHole = null;
            if (Target == null || hp.XLevel == null) return;
            foreach (var a in hp.XLevel.Actors)
                if (a is Despawner d && !d.bDeleteMe && d.bCollideActors)
                {
                    float dx = Target.Location.X - d.Location.X, dy = Target.Location.Y - d.Location.Y, dz = Target.Location.Z - d.Location.Z;
                    float r = Math.Max(d.CollisionRadius, d.CollisionWidth) + 8f;
                    if (dx * dx + dy * dy <= r * r && Math.Abs(dz) <= d.CollisionHeight + 8f)
                    {
                        hp.ThrowHole = d;
                        hp.ThrowHoleSpot = Target.Location;
                        hp.ThrowHoleTime = 0f;
                        return;
                    }
                }
        }

        /// <summary>L59 (not the original): the thrown creature is drawn into the hole (moved onto the target point inside
        /// it) and taken as by <see cref="Global_Touch"/> (EventName, despawned); an imp already on the ground dies at once.</summary>
        public void SuckIn(HPawn hp)
        {
            if (hp == null || hp.bDeleteMe || hp.bDespawned) return;
            SuckedIn++;
            hp.SetLocation(hp.ThrowHoleSpot);
            // H2.14 (hp2chalB): moving it into the box touches the box (Global_Touch: the event and the despawn flag); the
            // event is sent only once — it was counted twice (Ch4's imp counters: one imp counted as two)
            if (!hp.bDespawned)
            {
                if (!EventName.IsNone) hp.TriggerEvent(EventName, null, null);
                hp.SetDespawnFlag();
            }
            if (hp is Imp && hp.Physics != EPhysics.PHYS_Falling && hp.GetStateName() != "stateDied") hp.GotoState("stateDied");
        }

        /// <summary>hgame.Despawner.Touch (its debug ClientMessage dropped).</summary>
        public override void Global_Touch(Actor Other)
        {
            base.Global_Touch(Other);
            if (!(Other is HPawn hp) || !hp.bDespawnable) return;   // HPawn(Other).bDespawnable: None reads false
            if (Other is harry && Other == PlayerHarry) return;
            if (!EventName.IsNone && !hp.bDespawned) hp.TriggerEvent(EventName, null, null);
            hp.SetDespawnFlag();
        }
    }
}
