using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HPParticle;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.HarryPotter
{
    /// <summary>
    /// Hand port of HarryPotter.boulder (work/hp1/src/HarryPotter/boulder.uc), the rolling boulders of Lev2_fire1 (M4.2):
    /// waitforspell (walking physics) → Flipendo: roll sound, a BoulderTrail, baseChar's patrol along its HPath to the
    /// stationDestination → atStation (turn to the station's rotation, 'stop', thump, trail out, pause, take the station's
    /// next data, then wait for a spell / die / wait forever unshootable / roll on). Any Harry's Flipendo rolls it
    /// (placement puzzles are open to any Harry, M4.2 §0).
    /// </summary>
    public partial class boulder
    {
        /// <summary>state HarryPotter.boulder.atStation.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.boulder.atStation code: PHYS_Rotating to the station's rotation; 'stop'; the thump; the trail
            /// shuts down; the station's pause; the next station data; then by the next group's behaviour: Idle1 →
            /// waitforspell, Die → destroy, Idle2 → not a target, justwaitforever, otherwise patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (boulder)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        if (self.destP == null) return Stop; // Accessed None in the original
                        self.DesiredRotation = self.destP.Rotation;
                        self.LoopAnim("stop");
                        self.PlaySound("HPSounds.Hub2_sfx.big_boulder_thump");
                        self.Trail?.Shutdown();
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
                        // Each GotoState/destroy ends this code (UnrealScript leaves the frame's old code).
                        if (b == baseStation.EBehavior.BH_Idle1) { self.GotoState("waitforspell"); return Stop; }
                        if (b == baseStation.EBehavior.BH_Die) { self.Destroy(); return Stop; }
                        if (b == baseStation.EBehavior.BH_Idle2)
                        {
                            self.bProjTarget = false;
                            self.GotoState("justwaitforever");
                        }
                        else self.GotoState("patrol");
                        return Stop;
                    }
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.boulder.justwaitforever: sleep 5 s forever.</summary>
        public partial class justwaitforever
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                a.Sleep(5f);
                return 0;
            }
        }

        /// <summary>auto state HarryPotter.boulder.waitforspell.</summary>
        public partial class waitforspell
        {
            /// <summary>
            /// HarryPotter.boulder.waitforspell.TakeSpellEffect: Flipendo (exact class) → roll sound, a BoulderTrail that
            /// follows it (PHYS_Trailer, owned), patrol. No return statement: false.
            /// </summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell spell)
            {
                var self = (boulder)a;
                if (spell != null && spell.GetType() == typeof(spellFlip))
                {
                    self.PlaySound("HPSounds.Hub2_sfx.big_boulder_roll");
                    self.Trail = (BoulderTrail)self.Spawn(typeof(BoulderTrail), null, default, self.Location);
                    if (self.Trail != null)
                    {
                        self.Trail.SetPhysics(EPhysics.PHYS_Trailer);
                        self.Trail.SetOwner(self);
                    }
                    self.GotoState("patrol");
                }
                return false;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.SetPhysics(EPhysics.PHYS_Walking); goto case 1;
                    case 1: a.Sleep(1f); return 1;
                }
                return Stop;
            }
        }
    }

    /// <summary>
    /// Hand port of HarryPotter.rolllog (work/hp1/src/HarryPotter/rolllog.uc), the rolling logs of Lev2_Fire2 (M4.2): as
    /// the boulder without a trail; Idle2 or Idle3 at a station → justwaitforever ('stop'), and it stays a target.
    /// </summary>
    public partial class rolllog
    {
        /// <summary>state HarryPotter.rolllog.atStation.</summary>
        public new partial class atStation
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;

            /// <summary>
            /// HarryPotter.rolllog.atStation code: PHYS_Rotating to the station's rotation; (message) 'stop'; the thump;
            /// the pause; the next station data; Idle1 → waitforspell, Die → destroy, Idle2/Idle3 → justwaitforever,
            /// otherwise patrol.
            /// </summary>
            public override int Code(Actor a, int pc)
            {
                var self = (rolllog)a;
                switch (pc)
                {
                    case 0:
                        self.SetPhysics(EPhysics.PHYS_Rotating);
                        if (self.destP == null) return Stop;
                        self.DesiredRotation = self.destP.Rotation;
                        self.PlayerHarry?.ClientMessage("at station");
                        self.LoopAnim("stop");
                        self.PlaySound("HPSounds.Hub2_sfx.big_boulder_thump");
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
                        if (b == baseStation.EBehavior.BH_Idle1) { self.GotoState("waitforspell"); return Stop; }
                        if (b == baseStation.EBehavior.BH_Die) { self.Destroy(); return Stop; }
                        if (b == baseStation.EBehavior.BH_Idle2 || b == baseStation.EBehavior.BH_Idle3) self.GotoState("justwaitforever");
                        else self.GotoState("patrol");
                        return Stop;
                    }
                }
                return Stop;
            }
        }

        /// <summary>state HarryPotter.rolllog.justwaitforever: (message) 'stop', sleep 5 s forever.</summary>
        public partial class justwaitforever
        {
            static readonly string[] _labels = { "begin" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                var self = (rolllog)a;
                self.PlayerHarry?.ClientMessage("just waiting");
                self.LoopAnim("stop");
                self.Sleep(5f);
                return 0;
            }
        }

        /// <summary>auto state HarryPotter.rolllog.waitforspell.</summary>
        public partial class waitforspell
        {
            /// <summary>HarryPotter.rolllog.waitforspell.TakeSpellEffect: Flipendo (exact class) → roll sound, patrol. No return: false.</summary>
            public override bool TakeSpellEffect(baseChar a, baseSpell spell)
            {
                if (spell != null && spell.GetType() == typeof(spellFlip))
                {
                    a.PlaySound("HPSounds.Hub2_sfx.big_boulder_roll");
                    a.GotoState("patrol");
                }
                return false;
            }

            static readonly string[] _labels = { "begin", "loop" };
            public override string[] Labels => _labels;
            public override int Code(Actor a, int pc)
            {
                switch (pc)
                {
                    case 0: a.SetPhysics(EPhysics.PHYS_Walking); a.LoopAnim("stop"); goto case 1;
                    case 1: a.Sleep(1f); return 1;
                }
                return Stop;
            }
        }
    }
}
