using HP.Sim.Engine;

namespace HP.Game.HP2.hgame
{
    public partial class ChocolateFrog
    {
        public partial class holdstill
        {
            // Stop the approach timer when the frog leaves its idle state, including on pickup.
            public override void EndState(Actor frog) => frog.SetTimer(0f, false);
        }
    }
}
