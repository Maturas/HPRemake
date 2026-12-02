using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.HPBase
{
    /// <summary>
    /// Hand port of HPBase.spelllumas (work/hp1/src/HPBase/spelllumas.uc): Lumos (M4.3). It flies like every baseSpell
    /// (Lumos_fly trail, Lumos_hit on a hit); spellTriggers and gargoyles with eVulnerableToSpell = SPELL_Lumos are
    /// chosen by baseWand.ChooseSpell (ported in M4.1). Learned from Quirrell's lesson on Lev3_Intro (SpellLearnTrigger0).
    /// </summary>
    public partial class spelllumas
    {
        /// <summary>HPBase.spelllumas.PostBeginPlay: baseSpell's, then loop 'all' at rate 2 (no tween).</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("all", 2.0f, 0.0f);
        }

        /// <summary>HPBase.spelllumas.PlayIncantateSound: the whispered take when sneaking, else one of 4 spoken takes (Rand(4)).</summary>
        public override void PlayIncantateSound(bool bSneaking)
        {
            if (bSneaking)
            {
                PlaySound("HPSounds.Har_inc.QSpells13_q");
                return;
            }
            switch (Rand(4))
            {
                case 0: PlaySound("HPSounds.Har_inc.lumos6"); break;
                case 1: PlaySound("HPSounds.Har_inc.lumos7"); break;
                case 2: PlaySound("HPSounds.Har_inc.lumos8"); break;
                case 3: PlaySound("HPSounds.Har_inc.Spells12"); break;
            }
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.gargoyle (work/hp1/src/HarryPotter/gargoyle.uc): the Lumos gargoyles of Lev3_Lumos and
    /// Lev3_DungeonB. Red until triggered (the Lumos spellTriggers' dispatchers and cut scenes trigger them by tag), then
    /// green with a growl; the cut-camera look (hpoint0 → hpoint1) only when ignoreCutCam is off (default on, and no
    /// placed gargoyle clears it).
    /// </summary>
    public partial class gargoyle
    {
        /// <summary>HarryPotter.gargoyle.Trigger: green, then trigger every actor tagged Event (instigator self).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            GotoState("green");
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, this);
        }

        /// <summary>auto state HarryPotter.gargoyle.lookaround.</summary>
        public partial class lookaround
        {
            static readonly string[] _labels = { "begin", "looppoint" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.gargoyle.lookaround code: Trigger enabled, loop 'red'; looppoint: sleep 0.5, then a jump to a
            /// label the state does not have ('lcloop'): UObject::GotoLabel finds nothing and clears the code pointer,
            /// so the state code ends there.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.Enable("Trigger");
                        a.LoopAnim("red");
                        goto case 1;
                    case 1:
                        a.Sleep(0.5f);
                        return 100;
                    case 100:
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.gargoyle.green.</summary>
        public partial class Green
        {
            /// <summary>
            /// HarryPotter.gargoyle.green.switchCamera: the first BaseCam's setCutCamera(hpoint0, hpoint1) (an empty
            /// function in BaseCam: nothing happens).
            /// </summary>
            public override void switchCamera(gargoyle self)
            {
                BaseCam c = null;
                foreach (var x in self.AllActors<BaseCam>()) { c = x; break; }
                Actor p1 = null, p2 = null;
                foreach (var p in self.AllActors<Actor>()) if (p.IsA("hpoint") && p.ObjectName == "hpoint0") { p1 = p; break; }
                foreach (var p in self.AllActors<Actor>()) if (p.IsA("hpoint") && p.ObjectName == "hpoint1") { p2 = p; break; }
                c?.setCutCamera(p1, p2);
            }

            /// <summary>HarryPotter.gargoyle.green.returnCamera: the first BaseCam's exitCutCamera.</summary>
            public override void returnCamera(gargoyle self)
            {
                BaseCam c = null;
                foreach (var x in self.AllActors<BaseCam>()) { c = x; break; }
                c?.exitCutCamera();
            }

            static readonly string[] _labels = { "begin", "looppoint" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.gargoyle.green code: 'change2green'; 1 s later the growl; to the anim's end; loop 'green';
            /// 1 s; without ignoreCutCam the camera look for 2 s; then idle forever (sleep 0.5 loop).
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (gargoyle)a;
                switch (pc)
                {
                    case 0:
                        self.PlayAnim("change2green");
                        self.Sleep(1.0f);
                        return 100;
                    case 100:
                        self.PlaySound("HPSounds.critters2_sfx.gargoyle_eyes_growl");
                        self.FinishAnim();
                        return 101;
                    case 101:
                        self.LoopAnim("green");
                        self.Sleep(1f);
                        return 102;
                    case 102:
                        if (!self.ignoreCutCam)
                        {
                            self.switchCamera();
                            self.Sleep(2f);
                            return 103;
                        }
                        goto case 1;
                    case 103:
                        self.returnCamera();
                        goto case 1;
                    case 1:
                        self.Sleep(0.5f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.Hog1
{
    /// <summary>
    /// Hand port of Hog1.H202Gargoyle (work/hp1/src/Hog1/H202Gargoyle.uc): the gargoyle prop of Lev3_Troll's end group;
    /// red with no particles until triggered, then green with its attached flame particles.
    /// </summary>
    public partial class H202Gargoyle
    {
        /// <summary>Hog1.H202Gargoyle.Trigger: green, then trigger every actor tagged Event (instigator None).</summary>
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            GotoState("green");
            if (!Event.IsNone)
                foreach (var A in AllActors<Actor>(Event)) A.Trigger(this, null);
        }

        /// <summary>Hog1.H202Gargoyle.PreBeginPlay: baseProps', then no particle effect at the start (kill with time 0).</summary>
        public override void Global_PreBeginPlay()
        {
            base.Global_PreBeginPlay();
            killAttachedParticleFX(0.0f);
        }

        /// <summary>auto state Hog1.H202Gargoyle.lookaround.</summary>
        public partial class lookaround
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hog1.H202Gargoyle.lookaround code: Trigger enabled, loop 'red', stop.</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0)
                {
                    a.Enable("Trigger");
                    a.LoopAnim("red");
                }
                return Stop;
            }
        }

        /// <summary>state Hog1.H202Gargoyle.green.</summary>
        public partial class Green
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>Hog1.H202Gargoyle.green code: 1 s, loop 'green', the attached particle class back on (the flame), stop.</summary>
            public override int Code(Actor a, int pc)
            {
                var self = (H202Gargoyle)a;
                switch (pc)
                {
                    case 0:
                        self.Sleep(1f);
                        return 100;
                    case 100:
                        self.LoopAnim("green");
                        if (self.attachedParticleClass != null) self.changeAttachedParticleFX(self.attachedParticleClass);
                        else if (self.attachedParticleFX != null)
                        {
                            // changeAttachedParticleFX(None): the old system is destroyed, spawn(None) gives None.
                            self.attachedParticleFX.Destroy();
                            self.attachedParticleFX = null;
                        }
                        return Stop;
                }
                return Stop;
            }
        }
    }
}
