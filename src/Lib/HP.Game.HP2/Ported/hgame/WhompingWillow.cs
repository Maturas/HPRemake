using HP.Game.HP2.HPParticle;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// Owner bug (2026-11-14, agent willowfix): in Adv1Willow the Whomping Willow's three big roots never moved, so the
// GenericColObj boxes under them (tags BlockPlayerRoot<N>_<1..3>) kept blocking the path and the level could not be
// progressed. Cause: hgame.WhompingWillow and hgame.WhompWRController were generated stubs only (no H2.3 golden comes
// within 500 uu of the roots, so the goldens never reached them). Hand port of both: the willow creates one
// WhompWRController anim channel per root bone ('Root1'..'Root3', AT_Replace); a channel idles until Harry comes within
// 500 uu (2D) of its middle collision box, then loops up / hold / down / on-ground with the willow's per-root timing table,
// letting Harry through only while the root is raised (the boxes block players except early in the Up and late in the
// Down animation), hurting and knocking back a Harry inside a blocking box, and dusting / shaking on each slam.

namespace HP.Game.HP2.hgame
{
    /// <summary>Hand port of hgame.WhompingWillow (work/hp2/script/disasm_hgame/WhompingWillow.txt).</summary>
    public partial class WhompingWillow
    {
        /// <summary>
        /// hgame.WhompingWillow.PostBeginPlay (no Super call in the original, so HPawn's PostBeginPlay does not run for the
        /// willow): the three root channels — CreateAnimChannel(WhompWRController, AT_Replace, 'RootN'), owner the willow,
        /// WhichRoot N, the RootNUP / RootNLoop / RootNDown names, the BlockPlayerRootN_1..3 collision boxes, DamageN, Tag
        /// 'RootNTag'.
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            MakeRoot(1, Damage1);
            MakeRoot(2, Damage2);
            MakeRoot(3, Damage3);
        }

        void MakeRoot(int n, int damage)
        {
            var root = CreateRootChannel(new Name("Root" + n));
            if (root == null) return;
            root.SetOwner(this);
            root.WhichRoot = n;
            root.RootAnimNameUp = new Name("Root" + n + "UP");
            root.RootAnimNameLoop = new Name("Root" + n + "Loop");
            root.RootAnimNameDown = new Name("Root" + n + "Down");
            root.ColObj[0] = FindColObj(new Name("BlockPlayerRoot" + n + "_1"));
            root.ColObj[1] = FindColObj(new Name("BlockPlayerRoot" + n + "_2"));
            root.ColObj[2] = FindColObj(new Name("BlockPlayerRoot" + n + "_3"));
            root.Damage = damage;
            root.Tag = new Name("Root" + n + "Tag");
        }

        /// <summary>
        /// Engine.Actor.CreateAnimChannel (native 265) with AT_Replace on <paramref name="rootBone"/>: the channel is spawned
        /// owned by the willow (its PostBeginPlay reads Owner) with the willow's mesh, DT_None, not colliding. **uncertain**:
        /// the native's spawn details, as harry.CreateHarryAnimChannel.
        /// </summary>
        WhompWRController CreateRootChannel(Name rootBone)
        {
            var ch = Spawn(typeof(WhompWRController), this, default, Location, Rotation) as WhompWRController;
            if (ch == null) return null;
            ch.Mesh = Mesh;
            ch.DrawType = EDrawType.DT_None;
            ch.SetCollision(false, false, false);
            ch.RootBoneName = rootBone;
            return ch;
        }

        /// <summary>hgame.WhompingWillow.Trigger: disables every root controller of the level.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            foreach (var a in AllActors<WhompWRController>()) a.bGoDisabled = true;
        }

        /// <summary>hgame.WhompingWillow.FindColObj: the first GenericColObj with the tag, else None.</summary>
        public virtual GenericColObj FindColObj(Name Tag)
        {
            foreach (var a in AllActors<GenericColObj>(Tag)) return a;
            return null;
        }

        cRootTiming[] Timing(int WhichRoot) => WhichRoot == 1 ? Root1Timing : WhichRoot == 2 ? Root2Timing : WhichRoot == 3 ? Root3Timing : null;

        /// <summary>hgame.WhompingWillow.GetUpAnimRate.</summary>
        public virtual float GetUpAnimRate(int WhichRoot, int TimingStage) => Timing(WhichRoot)?[TimingStage].step1_UpAnimRate ?? 0f;
        /// <summary>hgame.WhompingWillow.GetUpTime.</summary>
        public virtual float GetUpTime(int WhichRoot, int TimingStage) => Timing(WhichRoot)?[TimingStage].step2_UpTime ?? 0f;
        /// <summary>hgame.WhompingWillow.GetDownAnimRate.</summary>
        public virtual float GetDownAnimRate(int WhichRoot, int TimingStage) => Timing(WhichRoot)?[TimingStage].step3_DownAnimRate ?? 0f;
        /// <summary>hgame.WhompingWillow.GetOnGroundTime.</summary>
        public virtual float GetOnGroundTime(int WhichRoot, int TimingStage) => Timing(WhichRoot)?[TimingStage].step4_OnGroundTime ?? 0f;
    }

    /// <summary>Hand port of hgame.WhompWRController (work/hp2/script/disasm_hgame/WhompWRController.txt).</summary>
    public partial class WhompWRController
    {
        /// <summary>The channel's root bone (CreateAnimChannel's RootBone; native data, not a script variable).</summary>
        public Name RootBoneName;   // in the snapshot: the hand coords read it (H2.12: Duel maps round trip)

        static readonly ObjRef PigSqueal = new ObjRef("HPSounds.Critters_sfx.pig_squeal1");

        /// <summary>hgame.WhompWRController.PostBeginPlay: the tree (owner) and its Harry.</summary>
        public override void Global_PostBeginPlay()
        {
            tree = Owner as WhompingWillow;
            PlayerHarry = tree?.PlayerHarry;
        }

        /// <summary>hgame.WhompWRController.Trigger: disables this root.</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator) => bGoDisabled = true;

        /// <summary>
        /// hgame.WhompWRController.DoHitGroundEffects: dust clouds along the three boxes (3, 2–3, 1 of them; on Harry's side
        /// of the root), one of three whomps and the block-fall thud on the middle box, a view shake for Harry. The random
        /// draws are kept in the original order (they feed the level's one random stream).
        /// </summary>
        public virtual void DoHitGroundEffects()
        {
            GetAxes(ColObj[0].Rotation, out var vX, out var vY, out var vZ);
            if (Dot(PlayerHarry.Location - ColObj[0].Location, vX) < 0f) vX = -vX;
            vX *= ColObj[0].CollisionRadius / 2f;
            vY *= ColObj[0].CollisionWidth;
            vZ *= -ColObj[0].CollisionHeight;
            int n = (int)RandRange(3f, 4f);
            for (int i = 0; i < n; i++) Spawn(PickRandomDustParticle(), null, default, ColObj[0].Location + vX + vY * RandRange(-1f, 1f) + vZ);
            n = (int)RandRange(2f, 4f);
            for (int i = 0; i < n; i++) Spawn(PickRandomDustParticle(), null, default, ColObj[1].Location + vX + vY * RandRange(-1f, 1f) + vZ);
            n = (int)RandRange(1f, 2f);
            for (int i = 0; i < n; i++) Spawn(PickRandomDustParticle(), null, default, ColObj[2].Location + vX + vY * RandRange(-1f, 1f) + vZ);
            switch (Rand(3))
            {
                case 0: ColObj[1].PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp2"), SoundSlot.Talk, 1f, Pitch: RandRange(0.6f, 0.8f)); break;
                case 1: ColObj[1].PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp3"), SoundSlot.Talk, 1f, Pitch: RandRange(0.6f, 0.8f)); break;
                case 2: ColObj[1].PlaySound(new ObjRef("HPSounds.Adv1Willow.Big_whomp4"), SoundSlot.Talk, 1f, Pitch: RandRange(0.6f, 0.8f)); break;
            }
            ColObj[1].PlaySound(new ObjRef("HPSounds.Ch2Skurge.big_block_fall"), SoundSlot.None, 0.6f, Radius: 1000000f, Pitch: RandRange(0.5f, 0.7f));
            PlayerHarry.ShakeView(0.5f, 200f, 200f);
        }

        /// <summary>hgame.WhompWRController.PickRandomDustParticle: Rand(100) &gt;60 med 03, &gt;45 tiny, &gt;30 small, &gt;15 large, else med 04.</summary>
        public virtual System.Type PickRandomDustParticle()
        {
            int i = Rand(100);
            if (i > 60) return typeof(DustCloud03_med);
            if (i > 45) return typeof(DustCloud01_tiny);
            if (i > 30) return typeof(DustCloud02_small);
            if (i > 15) return typeof(DustCloud05_lrg);
            return typeof(DustCloud04_med);
        }

        float DistToHarry2D() => VSize2D(PlayerHarry.Location - ColObj[1].Location);

        /// <summary>auto state stateIdle: every 0.5 s, until Harry is within 500 uu (2D) of the middle box; then thrash
        /// unless disabled.</summary>
        public partial class stateIdle
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (WhompWRController)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(0.5f);
                        return 1;
                    case 1:
                        if (!(self.DistToHarry2D() < 500f)) goto case 0;
                        if (!self.bGoDisabled) self.GotoState("ThrashingAndSmashing");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state ThrashingAndSmashing: the root's up / hold / slam / rest cycle and the per-tick collision boxes.</summary>
        public partial class ThrashingAndSmashing
        {
            static readonly string[] _labels = { "Begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// hgame.WhompWRController.ThrashingAndSmashing.Tick: box I blocks players while the Up animation is before
            /// ColTime1[I] or the Down animation is past ColTime2[I] (the root on the ground), else only actors. Then the
            /// first blocking box (within 200 uu) whose oriented footprint (±R/2 along X, ±W/2 along Y, both grown by Harry's
            /// radius) contains a Harry not falling hurts him by Damage, makes him jump and throws him off the root's side
            /// at 200 uu/s (+200 up).
            /// </summary>
            public override void Tick(Actor a, float dtime)
            {
                var self = (WhompWRController)a;
                var col = self.ColObj;
                for (int i = 0; i < 3; i++)
                {
                    if (self.AnimSequence == self.RootAnimNameUp && self.AnimFrame < self.ColTime1[i]
                        || self.AnimSequence == self.RootAnimNameDown && self.AnimFrame > self.ColTime2[i])
                    {
                        if (!col[i].bBlockPlayers) col[i].SetCollision(true, true, true);
                    }
                    else if (col[i].bBlockPlayers) col[i].SetCollision(true, true, false);
                }
                var h = self.PlayerHarry;
                for (int i = 0; i < 3; i++)
                {
                    if (h.Physics == EPhysics.PHYS_Falling) continue;
                    if (!col[i].bBlockPlayers) continue;
                    var vHLoc = h.Location;
                    if (VSize(vHLoc - col[i].Location) > 200f) continue;
                    GetAxes(col[i].Rotation, out var vX, out var vY, out var vZ);
                    var v = vX * (col[i].CollisionRadius / 2f);
                    float d = col[i].CollisionRadius / 2f + h.CollisionRadius;
                    if (Dot(vHLoc - (col[i].Location + v), vX) > d) continue;
                    if (Dot(vHLoc - (col[i].Location - v), -vX) > d) continue;
                    v = vY * (col[i].CollisionWidth / 2f);
                    d = col[i].CollisionWidth / 2f + h.CollisionRadius;
                    if (Dot(vHLoc - (col[i].Location + v), vY) > d) continue;
                    if (Dot(vHLoc - (col[i].Location - v), -vY) > d) continue;
                    if (!h.HarryIsDead())
                    {
                        h.TakeDamage(self.Damage, self.tree, Vector.Zero, Vector.Zero, Name.None);
                        h.DoJump();
                        if (Dot(vHLoc - col[i].Location, vX) > 0f) h.Velocity = (vX + new Vector(0f, 0f, 1f)) * 200f;
                        else h.Velocity = (-vX + new Vector(0f, 0f, 1f)) * 200f;
                    }
                    break;
                }
            }

            public override int Code(Actor a, int pc)
            {
                var self = (WhompWRController)a;
                var c1 = self.ColObj[1];
                switch (pc)
                {
                    case 0:
                        self.BackGroundRootSound = new ObjRef(self.FRand() < 0.5f ? "HPSounds.Adv1Willow.willow_base_growl" : "HPSounds.Adv1Willow.willow_base_woodmovement");
                        c1.PlaySound(self.BackGroundRootSound, SoundSlot.Misc, self.RandRange(0.8f, 1f) * 0.5f, Pitch: self.RandRange(0.6f, 0.8f));
                        c1.PlaySound(PigSqueal, SoundSlot.Pain, self.RandRange(0.4f, 0.41f), Pitch: self.RandRange(0.23f, 0.26f));
                        switch (self.Rand(3))
                        {
                            case 0: c1.PlaySound(new ObjRef("HPSounds.Adv1Willow.Root_up_creak1"), SoundSlot.None, self.RandRange(0.8f, 1f) * 0.5f, Pitch: self.RandRange(0.8f, 1.2f)); break;
                            case 1: c1.PlaySound(new ObjRef("HPSounds.Adv1Willow.Root_up_creak2"), SoundSlot.None, self.RandRange(0.8f, 1f) * 0.5f, Pitch: self.RandRange(0.8f, 1.2f)); break;
                            case 2: c1.PlaySound(new ObjRef("HPSounds.Adv1Willow.Root_up_creak3"), SoundSlot.None, self.RandRange(0.8f, 1f) * 0.5f, Pitch: self.RandRange(0.8f, 1.2f)); break;
                        }
                        self.PlayAnim(self.RootAnimNameUp, self.tree.GetUpAnimRate(self.WhichRoot, self.TimingStage), 0.1f);
                        self.FinishAnim();
                        return 1;
                    case 1:
                        self.PlayAnim(self.RootAnimNameLoop, 1f, 0.1f);
                        self.Sleep(self.tree.GetUpTime(self.WhichRoot, self.TimingStage));
                        return 2;
                    case 2:
                        self.PlayAnim(self.RootAnimNameDown, self.tree.GetDownAnimRate(self.WhichRoot, self.TimingStage), 0.1f);
                        c1.PlaySound(new ObjRef("HPSounds.Adv1Willow.whomp06"), SoundSlot.None, self.RandRange(0.8f, 1f), Pitch: self.RandRange(0.7f, 0.8f));
                        goto case 3;
                    case 3:
                        // do Sleep(0.0001) until AnimFrame > 3/9: the test follows each sleep.
                        self.Sleep(0.0001f);
                        return 4;
                    case 4:
                        if (!(self.AnimFrame > 3f / 9f)) goto case 3;
                        self.DoHitGroundEffects();
                        self.AnimRate = 1f;
                        self.FinishAnim();
                        return 5;
                    case 5:
                        c1.StopSound(self.BackGroundRootSound, SoundSlot.Misc);
                        c1.StopSound(PigSqueal, SoundSlot.Pain);
                        self.Sleep(self.tree.GetOnGroundTime(self.WhichRoot, self.TimingStage));
                        return 6;
                    case 6:
                        self.TimingStage++;
                        if (self.TimingStage >= 10 || self.tree.GetUpAnimRate(self.WhichRoot, self.TimingStage) == 0f) self.TimingStage = 0;
                        if (!(self.DistToHarry2D() > 500f || self.bGoDisabled)) goto case 0;
                        self.GotoState("stateIdle");
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
