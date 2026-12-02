using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP2.hgame
{
    /// <summary>
    /// Hand port of Harry's death (H2.8): hgame.harry.KillHarry and state stateDead (faint, then "LoadGame 0"). The reload
    /// is <see cref="Hp2LevelFlow.RequestLoadGame"/>: the level is entered again with the travel properties it was entered
    /// with (golden adv4_greenhouse: the reload at 1923 replays the level start exactly as the first entry at 40).
    /// </summary>
    public partial class harry
    {
        /// <summary>hgame.harry.KillHarry: the director told; a boss encounter stopped (a boss with a victory event sends
        /// it instead of the death); else bAllowHarryToDie = bImmediateDeath and stateDead.</summary>
        public virtual void KillHarry(bool bImmediateDeath)
        {
            Director?.OnPlayerDying();
            if (BossTarget is baseBoss) StopBossEncounter();
            if (BossTarget is baseBoss b && !b.TrigEventWhenVictor.IsNone) b.SendVictoriousTrigger();
            else
            {
                bAllowHarryToDie = bImmediateDeath;
                GotoState("stateDead");
            }
        }

        /// <summary>hgame.harry.PlayDeathEmoteSound: one of three faint lines (Goyle: his own three).</summary>
        public virtual void PlayDeathEmoteSound()
        {
            int r = Rand(3);
            if (bIsGoyle) PlaySound(new ObjRef("HPSounds.Har_Emotes.AsG_faint_" + (r + 1)), SoundSlot.Talk);
            else PlaySound(new ObjRef("HPSounds.Har_Emotes.PC_Hry_faint" + (r + 1)), SoundSlot.Talk, 0.75f);
        }

        /// <summary>state hgame.harry.stateDead (ignores Fire, AltFire, TakeDamage, Tick).</summary>
        public partial class stateDead
        {
            /// <summary>The director told; stopped; the faint anim (club death: faster, from frame 36/151).</summary>
            public override void BeginState(Actor a)
            {
                var self = (harry)a;
                self.Director?.OnPlayersDeath();
                float fAnimRate = self.bClubDeath ? 1.5f : 1.0f;
                self.Velocity.X = 0f;
                self.Velocity.Y = 0f;
                self.Acceleration = Vector.Zero;
                self.PlayAnim("faint", fAnimRate, 0.2f);
                if (self.bClubDeath) self.AnimFrame = 36.0f / 151.0f;
            }

            /// <summary>
            /// hgame.harry.stateDead.FindFaintLocation: probes up to 70 uu behind Harry in 10 uu MoveSmooth steps (stops
            /// where blocked), then forward again from Harry towards that distance (at least 20) with a 20 uu drop test
            /// (a ledge stops it); Harry is put back; the last free point is the destination.
            /// </summary>
            public override Vector FindFaintLocation(harry self)
            {
                const float CheckDist = 70.0f;
                float D = CheckDist;
                Vector vSave = self.Location;
                Vector N = -self.Rotation.Vector();
                Vector vDest = self.Location + N * CheckDist;
                Vector V = self.Location, vLast;
                do
                {
                    vLast = V;
                    V += N * 10f;
                    self.MoveSmooth(N * 10f);
                    if (self.Location != V) { V = vLast; break; }
                    D -= 10f;
                }
                while (!(D <= 0f));
                if (D <= 0f)
                {
                    D = 0.0f;
                    V = vDest;
                }
                self.SetLocation(vSave);
                if (D < 20f) D = 20.0f;
                N = -N;
                V = self.Location;
                do
                {
                    vLast = V;
                    V += N * 10f;
                    self.MoveSmooth(N * 10f);
                    if (self.Location != V) { V = vLast; break; }
                    self.MoveSmooth(new Vector(0f, 0f, -20f));
                    if (V.Z - self.Location.Z > 19f) { V = vLast; break; }
                    self.SetLocation(V);
                    D -= 10f;
                }
                while (!(D <= 0f));
                self.SetLocation(vSave);
                return V;
            }

            static readonly string[] _labels = { "Begin", "Loop" };
            public override string[] Labels => _labels;

            public override int Code(Actor a, int pc)
            {
                var self = (harry)a;
                switch (pc)
                {
                    case 0:   // Begin
                        self.RotationRate.Yaw = 0;
                        self.AccelRate = 70.0f;
                        if (!self.bInstantDeath)
                        {
                            self.PlayDeathEmoteSound();
                            self.Sleep(0.666f);
                            return 2;
                        }
                        goto case 4;
                    case 2: self.MoveTo(FindFaintLocation(self)); return 4;
                    case 4:
                        self.Velocity = Vector.Zero;
                        self.Acceleration = Vector.Zero;
                        if (self.bInstantDeath) { self.Sleep(0.5f); return 6; }
                        self.FinishAnim();
                        return 5;
                    case 5: self.Sleep(0.5f); return 6;
                    case 6:
                        if (self.bSlowDeath) { self.Sleep(1.5f); return 1; }
                        goto case 1;
                    case 1:   // Loop
                        // ConsoleCommand("LoadGame 0")
                        if (self.bAllowHarryToDie) Hp2LevelFlow.RequestLoadGame(self.XLevel, 0);
                        self.Sleep(0.1f);
                        return 1;
                }
                return Stop;
            }
        }
    }
}
