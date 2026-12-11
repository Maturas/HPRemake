using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using EMaterialType = HP.Game.HP3.Core.Object.EMaterialType;
using SoundGroup = HP.Game.HP3.Core.Object.SoundGroup;

// H3.8: the sound side of kwGame.KWPawn (work/hp3/src/kwGame/KWPawn.uc): footsteps by surface (AddFootStepsNotify puts
// PlayFootStepsSound notifies on the run/walk/carry animations at FootFrames*, PlayFootStepsSound traces the material
// under the pawn and plays a random sound of that material's set), landing sounds, and the random-sound helpers.
// HGame.HPPawn.AddAnimNotifys (AddFootStepsNotify) runs from AActor::SetAnimNotifys (World: map load and spawn).
namespace HP.Game.HP3.kwGame
{
    public partial class KWPawn
    {
        /// <summary>KWPawn.GetRandSound: a random entry (one Rand draw), None for an empty list.</summary>
        public virtual ObjRef GetRandSound(List<ObjRef> selectArray)
            => selectArray != null && selectArray.Count > 0 ? selectArray[Rand(selectArray.Count)] : ObjRef.None;

        /// <summary>KWPawn.GetRandSoundGrp: a random entry (one Rand draw), the empty struct for an empty list.</summary>
        public virtual SoundGroup GetRandSoundGrp(List<SoundGroup> selectArray)
            => selectArray != null && selectArray.Count > 0 ? selectArray[Rand(selectArray.Count)] : default;

        /// <summary>
        /// KWPawn.TraceMaterial: Trace(Start → Start − (0,0,deltaZ), actors too, zero extent, out Material); the
        /// material's MaterialType, else the hit actor's, else MTYPE_None.
        /// </summary>
        public virtual EMaterialType TraceMaterial(Vector Start, float deltaZ, ref Vector HitLoc, ref Vector HitNorm)
        {
            var end = Start + new Vector(0f, 0f, -1f) * deltaZ;
            var mat = Ue2TraceMaterial(end, Start, out var hitActor, out var hl, out var hn);
            HitLoc = hl; HitNorm = hn;
            if (mat.IsNone) return hitActor == null ? EMaterialType.MTYPE_None : (EMaterialType)hitActor.MaterialType;
            return (EMaterialType)Ue2MaterialType(mat);
        }

        /// <summary>KWPawn.AddFootStepsNotify: PlayFootStepsSound notifies on MovementAnims[0] at FootFramesRun, WalkAnims[0]
        /// at FootFramesWalk, CarryForwardAnimName at FootFramesCarry (the original loops FootFramesWalk.Length there).</summary>
        public virtual void AddFootStepsNotify(ObjRef MeshAnim = default)
        {
            if (FootFramesRun.Count > 0 && MovementAnims[0] != Name.None && HasAnim(MovementAnims[0]))
                for (int i = 0; i < FootFramesRun.Count; i++) Hp3Game.AddNotifyUe2(this, MovementAnims[0], FootFramesRun[i], "PlayFootStepsSound");
            if (FootFramesWalk.Count > 0 && WalkAnims[0] != Name.None && HasAnim(WalkAnims[0]))
                for (int i = 0; i < FootFramesWalk.Count; i++) Hp3Game.AddNotifyUe2(this, WalkAnims[0], FootFramesWalk[i], "PlayFootStepsSound");
            if (FootFramesCarry.Count > 0)
                for (int i = 0; i < FootFramesWalk.Count && i < FootFramesCarry.Count; i++)
                    Hp3Game.AddNotifyUe2(this, CarryForwardAnimName, FootFramesCarry[i], "PlayFootStepsSound");
        }

        List<ObjRef> FootstepSet(EMaterialType m)
        {
            switch (m)
            {
                case EMaterialType.MTYPE_Stone: return FootstepsStone;
                case EMaterialType.MTYPE_Rug: return FootstepsRug;
                case EMaterialType.MTYPE_Wood: return FootstepsWood;
                case EMaterialType.MTYPE_Wet: case EMaterialType.MTYPE_WetCanJump: return FootstepsWet;
                case EMaterialType.MTYPE_Grass: return FootstepsGrass;
                case EMaterialType.MTYPE_Metal: return FootstepsMetal;
                case EMaterialType.MTYPE_Dirt: return FootstepsDirt;
                case EMaterialType.MTYPE_Hay: return FootstepsHay;
                case EMaterialType.MTYPE_Leaf: return FootstepsLeaf;
                case EMaterialType.MTYPE_Snow: return FootstepsSnow;
                case EMaterialType.MTYPE_Sand: case EMaterialType.MTYPE_QuickSand: return FootstepsSand;
                case EMaterialType.MTYPE_Mud: return FootstepsMud;
                default: return FootstepsNone;
            }
        }

        List<ObjRef> LandingSet(EMaterialType m)
        {
            switch (m)
            {
                case EMaterialType.MTYPE_Stone: return LandingStone;
                case EMaterialType.MTYPE_Rug: return LandingRug;
                case EMaterialType.MTYPE_Wood: return LandingWood;
                case EMaterialType.MTYPE_Wet: case EMaterialType.MTYPE_WetCanJump: return LandingWet;
                case EMaterialType.MTYPE_Grass: return LandingGrass;
                case EMaterialType.MTYPE_Metal: return LandingMetal;
                case EMaterialType.MTYPE_Dirt: return LandingDirt;
                case EMaterialType.MTYPE_Hay: return LandingHay;
                case EMaterialType.MTYPE_Leaf: return LandingLeaf;
                case EMaterialType.MTYPE_Snow: return LandingSnow;
                case EMaterialType.MTYPE_Sand: case EMaterialType.MTYPE_QuickSand: return LandingSand;
                case EMaterialType.MTYPE_Mud: return LandingMud;
                default: return LandingNone;
            }
        }

        /// <summary>Material type under the last footstep (tests).</summary>
        [NonSnapshot] public EMaterialType LastFootstepMaterial;

        /// <summary>KWPawn.PlayFootStepsSound: walking and accelerating (|Acceleration.XY| ≥ 100) → the material 1.5 ×
        /// CollisionHeight below; PlayOwnedSound(random sound of its set, SLOT_None, FootstepVolume, bNoOverride,
        /// FootstepRadius, RandRange(0.9, 1.1)).</summary>
        public virtual void Global_PlayFootStepsSound()
        {
            if (Physics != EPhysics.PHYS_Walking) return;
            if (new Vector(Acceleration.X, Acceleration.Y, 0f).Size() < 100f) return;
            Vector hl = default, hn = default;
            var mtype = TraceMaterial(Location, 1.5f * CollisionHeight, ref hl, ref hn);
            LastFootstepMaterial = mtype;
            var snd = GetRandSound(FootstepSet(mtype));
            PlayOwnedSound(snd, SoundSlot.None, FootstepVolume, true, FootstepRadius, RandRange(0.9f, 1.1f));
        }

        /// <summary>KWPawn.PlayLandingSound: the material below; PlayOwnedSound(random landing sound, SLOT_None, 1.0,
        /// bNoOverride, 800, RandRange(0.8, 1.1)); returns the material type.</summary>
        public virtual EMaterialType PlayLandingSound()
        {
            Vector hl = default, hn = default;
            var mtype = TraceMaterial(Location, 1.5f * CollisionHeight, ref hl, ref hn);
            var snd = GetRandSound(LandingSet(mtype));
            PlayOwnedSound(snd, SoundSlot.None, 1f, true, 800f, RandRange(0.8f, 1.1f));
            return mtype;
        }
    }
}

namespace HP.Game.HP3.HGame
{
    public partial class HPPawn
    {
        /// <summary>HGame.HPPawn.AddAnimNotifys (event): Super (Actor: nothing), AddFootStepsNotify.</summary>
        public virtual void AddAnimNotifys() { AddFootStepsNotify(); }

        /// <summary>AActor::SetAnimNotifys: the Actor.AnimNotifys objects (H3.CHK), then the AddAnimNotifys event.</summary>
        public override void Ue2SetAnimNotifys() { Ue2AddAnimNotifyObjects(); AddAnimNotifys(); }
    }
}
