namespace HP.Game.HP1.Hub2
{
    /// <summary>
    /// Hand port of Hub2.Quaffle (work/hp1/src/Hub2/Quaffle.uc) (M4.10): mesh and particle trail defaults only.
    /// Snitch and Bludger are ported with the broom chunk (Ported/Broom/BroomChases.cs).
    /// </summary>
    public partial class Quaffle
    {
        public override void Global_PostBeginPlay()
        {
            if (Mesh.IsNone) Mesh = "HProps.QuidditchQuaffleMesh";
            if (ParticleTrail == null) ParticleTrail = typeof(HPParticle.Quaffle_FX);
            base.Global_PostBeginPlay();
        }
    }
}
