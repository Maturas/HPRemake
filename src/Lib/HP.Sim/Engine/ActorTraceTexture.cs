using HP.Sim.Collision;

namespace HP.Sim.Engine
{
    public partial class Actor
    {
        /// <summary>
        /// Engine.Actor.TraceTexture (native 285, KW; AActor::execTraceTexture Engine.dll!0x7ab60): a zero-extent
        /// SingleLineCheck from <paramref name="TraceStart"/> to <paramref name="TraceEnd"/> against the level BSP only
        /// (TRACE_Level, extra node flags 0); when the hit is a BSP node the polygon containing the hit point is looked up
        /// in the hit node's coplanar chain (BspModel.HitNode, !0xfe8b0) and its surface (!0xfee90: Model.Surfs[iSurf])
        /// gives the result: that surface's texture and <paramref name="Flags"/> = surface PolyFlags | texture PolyFlags; otherwise None
        /// (Flags 0). The optional bTraceDecals branch (decal textures over the surface) is not ported: HP1 callers
        /// (footsteps, landing) never pass it.
        /// </summary>
        public ObjRef TraceTexture(Vector TraceEnd, Vector TraceStart, out int Flags)
        {
            Flags = 0;
            var w = XLevel;
            if (w?.Model == null) return ObjRef.None;
            w.SingleLineCheck(out CheckResult hit, this, TraceEnd, TraceStart, TraceFlags.Level, Vector.Zero);
            if (hit.Primitive == null || hit.Primitive != w.Model) return ObjRef.None;
            int s = hit.Primitive.SurfOfNode(hit.Primitive.HitNode(hit.Item, hit.Location, hit.Normal));
            if (s < 0) return ObjRef.None;
            var tex = s < hit.Primitive.SurfTextures.Length ? hit.Primitive.SurfTextures[s] : ObjRef.None;
            uint texFlags = tex.IsNone || w.Textures == null ? 0u : w.Textures.GetPolyFlags(tex);
            Flags = unchecked((int)(hit.Primitive.SurfFlags[s] | texFlags));
            return tex;
        }

        /// <summary>
        /// H3.8, UE2 Engine.Actor.Trace(..., bTraceActors true, zero extent, out Material) as KWPawn.TraceMaterial uses it:
        /// the hit and the material there — a BSP hit: the surface's material (the polygon of the hit node, as
        /// TraceTexture); a static mesh: the material of the collision triangle hit (StaticMesh.Materials[MaterialIndex]).
        /// **Not the original (labelled):** a terrain hit gives no material (the actor's MaterialType is used then, as the
        /// script does for a None material), and an actor's Skins do not replace the static mesh's materials.
        /// </summary>
        [Ue2]
        public ObjRef Ue2TraceMaterial(Vector TraceEnd, Vector TraceStart, out Actor HitActor, out Vector HitLocation, out Vector HitNormal)
        {
            HitActor = null; HitLocation = Vector.Zero; HitNormal = Vector.Zero;
            var w = XLevel;
            if (w == null) return ObjRef.None;
            // HP3 AActor::execTrace (Engine.dll!0x104dba40): bTraceActors → flags 0xBF (with TRACE_OnlyProjActor 0x20: only
            // blocking / projectile-target actors, so no volumes) | 0x1000 (material); HP.Sim's UE1 flags: the blocking set.
            w.SingleLineCheck(out CheckResult hit, this, TraceEnd, TraceStart, TraceFlags.AllBlocking, Vector.Zero);
            HitActor = hit.Actor; HitLocation = hit.Location; HitNormal = hit.Normal;
            if (hit.Primitive != null)
            {
                int s = hit.Primitive.SurfOfNode(hit.Primitive.HitNode(hit.Item, hit.Location, hit.Normal));
                return s >= 0 && s < hit.Primitive.SurfTextures.Length ? hit.Primitive.SurfTextures[s] : ObjRef.None;
            }
            if (hit.Actor != null && !hit.Actor.StaticMesh.IsNone && w.StaticMeshes.TryGetValue(hit.Actor.StaticMesh, out var sm))
                return sm.MaterialOfTriangle(hit.Item);
            return ObjRef.None;
        }

        /// <summary>Material.MaterialType of a material (<see cref="World.Textures"/>; MTYPE_None when unknown).</summary>
        [Ue2]
        public byte Ue2MaterialType(ObjRef material) => material.IsNone || XLevel?.Textures == null ? (byte)0 : XLevel.Textures.GetMaterialType(material);

        /// <summary>Texture.FootstepSound of a texture (<see cref="World.Textures"/>; FOOTSTEP_Stone when unknown).</summary>
        public EFootstepSound TextureFootstepSound(ObjRef texture)
            => texture.IsNone || XLevel?.Textures == null ? EFootstepSound.FOOTSTEP_Stone : XLevel.Textures.GetFootstepSound(texture);
    }
}
