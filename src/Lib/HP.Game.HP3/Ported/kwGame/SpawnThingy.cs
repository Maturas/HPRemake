using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

// FB1126 T25 (hp3next, "the wizard card is invisible"): kwGame.SpawnThingy and HGame.HPSpawnThingy
// (work/hp3/src/kwGame/SpawnThingy.uc, work/hp3/src/HGame/HPSpawnThingy.uc) were unported, so a triggered spawn point
// made nothing - the Express's wizard card (HPSpawnThingy0, WC_FulberttheFearful) and the beans its spawn points throw.
// Trigger: FancySpawn SpawnClass here (with SpawnTag), PHYS_None with bDisallowFall, else thrown when ObjectShouldBeMoved
// (bThrowItem; HPSpawnThingy: also a Jellybean from a directional point); PostTrigger hands a KW pawn its destroyed event.
// HPSpawnThingy.bTeleportThingy moves the tagged actor here instead. bIgnoreEncroachers: HP.Sim has none (default false).
namespace HP.Game.HP3.kwGame
{
    public partial class SpawnThingy
    {
        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (SpawnClass == null) return;
            var SpawnedObject = !SpawnTag.IsNone
                ? FancySpawn(SpawnClass, null, SpawnTag, Location, Rotation, bKeepingTryingSpawnZOnly)
                : FancySpawn(SpawnClass, null, default, Location, Rotation, bKeepingTryingSpawnZOnly);
            Finish(SpawnedObject);
        }

        /// <summary>The common end of Trigger: fall or not, thrown or not, PostTrigger (Accessed None skipped).</summary>
        protected void Finish(Actor SpawnedObject)
        {
            if (SpawnedObject == null) return;   // "Accessed None" in the original
            if (bDisallowFall) SpawnedObject.SetPhysics(EPhysics.PHYS_None);
            else if (ObjectShouldBeMoved(SpawnedObject)) MoveObject(SpawnedObject);
            PostTrigger(SpawnedObject);
        }

        public virtual bool ObjectShouldBeMoved(Actor SpawnedObject) => bThrowItem;

        /// <summary>SpawnThingy.MoveObject: thrown forward (64..128) and up (40 + fAdditionalZVelocity), turned by the
        /// point's rotation, times fVelocityModifier, falling.</summary>
        public virtual void MoveObject(Actor SpawnedObject)
        {
            var Vel = new Vector(96f - 32f + Rand(64), 0f, 40f + fAdditionalZVelocity);
            Vel = Rot(Vel, Rotation);
            SpawnedObject.Velocity = Vel * fVelocityModifier;
            SpawnedObject.SetPhysics(EPhysics.PHYS_Falling);
        }

        public virtual void PostTrigger(Actor SpawnedObject)
        {
            if (!EventToSendWhenDestroyed.IsNone && SpawnedObject is KWPawn kp) kp.DestroyedEvent = EventToSendWhenDestroyed;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    using HP.Game.HP3.kwGame;

    public partial class HPSpawnThingy
    {
        public override bool ObjectShouldBeMoved(Actor SpawnedObject) => base.ObjectShouldBeMoved(SpawnedObject) || (SpawnedObject is Jellybean && bDirectional);

        public override void Global_Trigger(Actor Other, Pawn EventInstigator)
        {
            if (SpawnClass == null && !bTeleportThingy) return;
            Actor SpawnedObject = null;
            if (bTeleportThingy)
            {
                foreach (var a in AllActors<Actor>(TeleportActorTag)) { SpawnedObject = a; break; }
                if (SpawnedObject == null) return;
                SpawnedObject.SetLocation(Location);
                SpawnedObject.SetRotation(Rotation);
            }
            else if (!SpawnTag.IsNone) SpawnedObject = FancySpawn(SpawnClass, null, SpawnTag, Location, Rotation, bKeepingTryingSpawnZOnly);
            else SpawnedObject = FancySpawn(SpawnClass, null, default, Location, Rotation, bKeepingTryingSpawnZOnly);
            Finish(SpawnedObject);
        }
    }
}
