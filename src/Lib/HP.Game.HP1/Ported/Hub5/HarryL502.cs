using HP.Sim;
using HP.Sim.Engine;
using HP.Game.HP1.HPBase;
using static HP.Game.HP1.UScript;

namespace HP.Game.HP1.Hub5
{
    /// <summary>
    /// Hand port of Hub5.HarryL502 (work/hp1/src/Hub5/HarryL502.uc), Harry on Lev5_fluffy (M4.5): no jumping near
    /// Fluffy, the flute replaces the wand once a cut scene releases him close to Fluffy, and the cast button plays it
    /// (state FlutePlay) for as long as it is held. Co-op (M4.5 §0.1): every player Harry on this map is a HarryL502 with
    /// its own flute.
    /// </summary>
    public partial class HarryL502
    {
        /// <summary>
        /// Hub5.HarryL502.PostBeginPlay: Harry's PostBeginPlay, then the first Fluffy in the actor list (None if the map
        /// has none).
        /// </summary>
        public override void Global_PostBeginPlay()
        {
            base.Global_PostBeginPlay();
            Fluffy = null;
            foreach (var f in AllActors<Fluffy>()) { Fluffy = f; break; }
        }

        /// <summary>Hub5.HarryL502.DoJump: Harry's jump only farther than 1500 (2D) from Fluffy (None: Accessed None → origin).</summary>
        public override void Global_DoJump(float F)
        {
            if (VSize2D(LocationOf(Fluffy) - Location) > 1500f) base.Global_DoJump(F);
        }

        /// <summary>
        /// Hub5.HarryL502.CutRelease: baseHarry's release, then within 1000 of Fluffy (and without a flute yet) spawn the
        /// flute (owned by Harry) and hide the wand and its effect (baseWand.wandEffect).
        /// </summary>
        public override void CutRelease()
        {
            base.CutRelease();
            if (VSize(LocationOf(Fluffy) - Location) < 1000f && Flute == null)
            {
                Flute = (HP.Game.HP1.HProps.HProps)Spawn(typeof(HP.Game.HP1.HProps.Flute), this);
                if (Weapon != null)
                {
                    Weapon.bHidden = true;
                    if (Weapon is baseWand w && w.wandEffect != null) w.wandEffect.bHidden = true;
                }
            }
        }

        /// <summary>Hub5.HarryL502.AltFire (exec): with the wand hidden (the flute out) play the flute, else Harry's cast.</summary>
        public override void Global_AltFire(float F)
        {
            if (Weapon != null && Weapon.bHidden) GotoState("FlutePlay");
            else base.Global_AltFire(F);
        }

        /// <summary>
        /// Not the original (co-op, M4.5 §0.1): co-op Harrys joining Lev5_fluffy are HarryL502s too, so each can carry
        /// and play a flute.
        /// </summary>
        public override System.Type CoopPlayerClass => typeof(HarryL502);

        /// <summary>
        /// Not the original (co-op): the flute particles of a co-op Harry (player 1's live in Fluffy.FluteFX as in the
        /// original). Null for player 1.
        /// </summary>
        public HP.Game.HP1.Engine.ParticleFX CoopFluteFX;

        /// <summary>state Hub5.HarryL502.FlutePlay (ignores ProcessMove).</summary>
        public partial class FlutePlay
        {
            /// <summary>
            /// Hub5.HarryL502.FlutePlay.BeginState: keep only the vertical velocity, no acceleration, loop 'flutePlay',
            /// tell Fluffy the flute plays (Trigger(Flute, self)).
            /// </summary>
            public override void BeginState(Actor a)
            {
                var self = (HarryL502)a;
                self.Velocity = new Vector(0f, 0f, self.Velocity.Z);
                self.Acceleration = Vector.Zero;
                self.LoopAnim("flutePlay");
                self.Fluffy?.Trigger(self.Flute, self);
            }

            /// <summary>Hub5.HarryL502.FlutePlay.EndState: tell Fluffy the flute stopped (Trigger(None, self)).</summary>
            public override void EndState(Actor a)
            {
                var self = (HarryL502)a;
                self.Fluffy?.Trigger(null, self);
            }

            /// <summary>Hub5.HarryL502.FlutePlay.PlayerTick: Super (empty), then on release 'breath' and back to walking.</summary>
            public override void PlayerTick(PlayerPawn p, float T)
            {
                var self = (HarryL502)p;
                self.Global_PlayerTick(T);
                if (self.bAltFire == 0)
                {
                    self.LoopAnim("breath");
                    self.GotoState("PlayerWalking");
                }
            }
        }
    }
}
