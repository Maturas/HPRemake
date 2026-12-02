using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;

namespace HP.Game.HP1.Tut3
{
    /// <summary>
    /// Hand port of Tut3.Tut3Hermione (work/hp1/src/Tut3/Tut3Hermione.uc): Hermione of the Alohomora lesson. The lesson
    /// (SpellLearnTrigger.TeacherDrawsSpell) sends her to SpellLesson for the demonstration.
    /// </summary>
    public partial class Tut3Hermione
    {
        /// <summary>state Tut3.Tut3Hermione.SpellLesson.</summary>
        public partial class SpellLesson
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.Tut3Hermione.SpellLesson code: 'alolesson' at rate 2.5 (tween 0.5) to its end, then idle.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0:
                        a.PlayAnim("alolesson", 2.5f, 0.5f);
                        a.FinishAnim();
                        return 100;
                    case 100:
                        a.GotoState("idle");
                        return Stop;
                }
                return Stop;
            }
        }

        /// <summary>state Tut3.Tut3Hermione.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>Tut3.Tut3Hermione.idle code: loop 'Breathe' (tween 0.5).</summary>
            public override int Code(Actor a, int pc)
            {
                if (pc == 0) a.LoopAnim("Breathe", 1.0f, 0.5f);
                return Stop;
            }
        }
    }
}

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>Hand port of HarryPotter.E3Draco (work/hp1/src/HarryPotter/E3Draco.uc): plots, looks down the hall.</summary>
    public partial class E3Draco
    {
        /// <summary>HarryPotter.E3Draco.PostBeginPlay: Super, loop 'plot'.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("plot", 1.0f, 0.0f);
        }

        /// <summary>auto state HarryPotter.E3Draco.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.E3Draco.idle code: loop 'lookdownhall' to its end, forever.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: case 1:
                        a.LoopAnim("lookdownhall", 1.0f, 0.0f);
                        a.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>Hand port of HarryPotter.E3Crabbe (work/hp1/src/HarryPotter/E3Crabbe.uc): as E3Draco.</summary>
    public partial class E3Crabbe
    {
        /// <summary>HarryPotter.E3Crabbe.PostBeginPlay: Super, loop 'plot'.</summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            LoopAnim("plot", 1.0f, 0.0f);
        }

        /// <summary>auto state HarryPotter.E3Crabbe.idle.</summary>
        public partial class Idle
        {
            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;

            /// <summary>HarryPotter.E3Crabbe.idle code: loop 'lookdownhall' to its end, forever.</summary>
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: case 1:
                        a.LoopAnim("lookdownhall", 1.0f, 0.0f);
                        a.FinishAnim();
                        return 1;
                }
                return Stop;
            }
        }
    }
}
