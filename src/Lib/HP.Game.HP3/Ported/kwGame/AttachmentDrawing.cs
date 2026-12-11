using HP.Sim;
using HP.Sim.Engine;

namespace HP.Game.HP3.kwGame
{
    public static partial class Hp3Game
    {
        /// <summary>
        /// FB1210 V1 (presentation rule, used by the Unity adapter): an actor attached to a bone of a skeletal-mesh base is
        /// not drawn on its own — FLevelSceneNode::FilterActor (HP3 Engine.dll, thunk !0x10305a7e) rejects an actor with a
        /// Base, an AttachmentBone and a USkeletalMesh base mesh; the base draws it with itself, so a hidden base (or one
        /// itself so attached to a hidden base) hides it. **Inferred** field offsets (+0x4c Base, +0x98 AttachmentBone,
        /// +0xb8 Mesh). Without a known mesh (no skeletal information) the actor is left alone.
        /// </summary>
        public static bool AttachedToHiddenSkeletalBase(Actor a)
        {
            for (int guard = 0; guard < 8 && a != null && !a.AttachmentBone.IsNone; guard++)
            {
                var b = a.Base;
                if (b == null || b.bDeleteMe || b.Mesh.IsNone) return false;
                if (!(b.XLevel?.Anims is IMeshCollisionData md) || !md.TryGetMeshBounds(b.Mesh, out var mb) || !mb.Skeletal) return false;
                if (b.bHidden) return true;
                a = b;
            }
            return false;
        }
    }
}
