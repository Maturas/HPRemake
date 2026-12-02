using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// H2.8 (Adv7SlythComRoom, shared with every map that places them): hgame.SpiderSpawner (Adv7/Adv8/Adv9: the spider
// halls' triggered spawns and SpiderMarker's respawns). Source: work/hp2/src/hgame/SpiderSpawner.uc. Debug output
// (BOOL_DEBUG_AI) is left out. The other Adv7 spawners need no code here: hgame.SpawnThingy is ported in
// Hp2LevelFlow.cs, and the GenericSpawner subclasses (Knightspawn, MucusSpawn, BarkSpawn) are defaults only on
// hgame.GenericSpawner (ported in Alohomora.cs).

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of hgame.SpiderSpawner: triggered, it spawns its numSpiders spiders one after the other (theSpiders[i]
    /// sets each one's speeds, wandering, group, size and spells; nextSpiderDelay apart); SpiderMarker's respawn check
    /// calls SpawnRandomSpiders (random entries, despawnable; a large spider jumps or rears before its attack).
    /// </summary>
    public partial class SpiderSpawner
    {
        static readonly string[] _begin = { "Begin" };

        /// <summary>hgame.SpiderSpawner.PostBeginPlay (no Super call in the original): world collision on.</summary>
        public override void Global_PostBeginPlay() => bCollideWorld = true;

        /// <summary>hgame.SpiderSpawner.Trigger: GotoState('SpawnSomeSpiders').</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => GotoState("SpawnSomeSpiders");

        /// <summary>hgame.SpiderSpawner.Touch: Super.Touch.</summary>
        public override void Global_Touch(Actor Other) => base.Global_Touch(Other);

        /// <summary>hgame.SpiderSpawner.Bump: Touch(Other).</summary>
        public override void Global_Bump(Actor Other) => Touch(Other);

        /// <summary>The spawn rotation for entry i: Rotation turned by iRotation degrees (int += float truncates), masked.</summary>
        Rotator SpiderRotation(int i)
        {
            spiderRotation = Rotation;
            spiderYaw = theSpiders[i].iRotation * (16384 / 90.0f);
            spiderRotation.Yaw = (int)(spiderRotation.Yaw + spiderYaw);
            spiderRotation.Yaw = spiderRotation.Yaw & 65535;
            return spiderRotation;
        }

        /// <summary>The fields every spawned spider takes from its theSpiders entry (both spawn paths).</summary>
        void Configure(Spider s, in SpiderSpawnerParams p)
        {
            s.NormalSpeed = p.NormalSpeed;
            s.attackSpeed = p.attackSpeed;
            s.GroundSpeed = p.NormalSpeed;
            s.canWander = p.canWander;
            s.waitForTrigger = p.waitForTrigger;
            s.forwardDistance = p.forwardDistance;
            s.DrawScale = p.drawingScale;
            s.jumpingDistanceFromHarry = p.jumpingDistanceFromHarry;
            s.GroupName = p.GroupName;
            s.numSpellsDefault = p.numSpellsLargeSpider;
            s.leaveDeadSpider = p.leaveSmallDeadSpider;
        }

        /// <summary>
        /// hgame.SpiderSpawner.SpawnRandomSpiders: ns spiders, each from a random entry (Rand(numSpiders)), owned by the
        /// spawner, despawnable; a large one's pre-attack anim is Rand(2): jump or rear. Then spiderSpawnerWait. A failed
        /// spawn is Accessed None in the original (the fields are not set): skipped.
        /// </summary>
        public virtual void SpawnRandomSpiders(int ns)
        {
            int numberOfSpiders = ns;
            for (int Spidercounter = 0; Spidercounter < numberOfSpiders; Spidercounter++)
            {
                int randNum = Rand(numSpiders);
                var p = theSpiders[Entry(randNum)];
                var rot = SpiderRotation(Entry(randNum));
                if (bSmallSpiders)
                {
                    var smSpider = Spawn(typeof(SpiderSmall), this, default, Location, rot) as SpiderSmall;
                    if (smSpider == null) continue;
                    Configure(smSpider, p);
                    smSpider.bDespawnable = true;
                }
                else
                {
                    var lgSpider = Spawn(typeof(SpiderLarge), this, default, Location, rot) as SpiderLarge;
                    if (lgSpider != null)
                    {
                        Configure(lgSpider, p);
                        lgSpider.bDespawnable = true;
                    }
                    // the Rand(2) is drawn after the field writes; with a failed spawn the original stops at Accessed
                    // None on the first write and still evaluates the switch (its assignment fails again)
                    switch (Rand(2))
                    {
                        case 0: if (lgSpider != null) lgSpider.ePreAttackAnim = Spider.enumPreAttackAnim.ATTACK_JUMP; break;
                        case 1: if (lgSpider != null) lgSpider.ePreAttackAnim = Spider.enumPreAttackAnim.ATTACK_REAR; break;
                    }
                }
            }
            GotoState("spiderSpawnerWait");
        }

        /// <summary>
        /// theSpiders has 5 entries; numSpiders is at most 3 in the shipped maps, but SpawnSomeSpiders reads
        /// theSpiders[Counter] after Counter++ (its Sleep), which reaches index numSpiders: UnrealScript clamps an
        /// out-of-bounds index (with a log line), so the same is done here.
        /// </summary>
        static int Entry(int i) => i < 0 ? 0 : i > 4 ? 4 : i;

        /// <summary>auto state spiderSpawnerWait: an empty Begin.</summary>
        public partial class spiderSpawnerWait
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc) => Stop;
        }

        /// <summary>
        /// state SpawnSomeSpiders: Counter = 0; while Counter &lt; numSpiders: spawn theSpiders[Counter] (owned by the
        /// spawner; not despawnable, unlike the random respawns), Counter++, Sleep(theSpiders[Counter].nextSpiderDelay)
        /// — the next entry's delay, as in the original. Then spiderSpawnerWait.
        /// </summary>
        public partial class SpawnSomeSpiders
        {
            public override string[] Labels => _begin;
            public override int Code(Actor a, int pc)
            {
                var self = (SpiderSpawner)a;
                switch (pc)
                {
                    case 0:
                        self.Counter = 0;
                        goto case 1;
                    case 1:
                        if (self.Counter >= self.numSpiders)
                        {
                            self.GotoState("spiderSpawnerWait");
                            return Stop;
                        }
                        var p = self.theSpiders[Entry(self.Counter)];
                        var rot = self.SpiderRotation(Entry(self.Counter));
                        if (self.bSmallSpiders)
                        {
                            self.smallSpider = self.Spawn(typeof(SpiderSmall), self, default, self.Location, rot) as SpiderSmall;
                            if (self.smallSpider != null) self.Configure(self.smallSpider, p);
                        }
                        else
                        {
                            self.largeSpider = self.Spawn(typeof(SpiderLarge), self, default, self.Location, rot) as SpiderLarge;
                            if (self.largeSpider != null) self.Configure(self.largeSpider, p);
                        }
                        self.Counter++;
                        self.Sleep(self.theSpiders[Entry(self.Counter)].nextSpiderDelay);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
