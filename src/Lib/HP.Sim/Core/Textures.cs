using System.Collections.Generic;

namespace HP.Sim
{
    /// <summary>Engine.Texture.EFootstepSound (KW addition, work/hp1/src/Engine/Texture.uc).</summary>
    public enum EFootstepSound : byte
    {
        FOOTSTEP_Stone, FOOTSTEP_Rug, FOOTSTEP_Wood, FOOTSTEP_cave, FOOTSTEP_cloud, FOOTSTEP_wet, FOOTSTEP_grass, FOOTSTEP_metal,
    }

    /// <summary>
    /// Texture properties gameplay script reads (content, not state): Texture.FootstepSound (footstep/landing sound
    /// sets, HarryPotter.Harry.PlayFootStep) and the texture's PolyFlags bools (TraceTexture's Flags).
    /// </summary>
    public interface ITextureData
    {
        /// <summary>Texture.FootstepSound of a texture object (FOOTSTEP_Stone, the class default, when unknown).</summary>
        EFootstepSound GetFootstepSound(ObjRef texture);
        /// <summary>UTexture PolyFlags (the surface bools bInvisible, bMasked... as PF_* bits).</summary>
        uint GetPolyFlags(ObjRef texture);
        /// <summary>H3.8, UE2: Material.MaterialType (KW EMaterialType, 0 = MTYPE_None) of a material object (footsteps:
        /// KWPawn.TraceMaterial).</summary>
        byte GetMaterialType(ObjRef material);
    }

    /// <summary>Dictionary-backed <see cref="ITextureData"/> (tests, tools).</summary>
    public sealed class TextureTable : ITextureData
    {
        public readonly Dictionary<ObjRef, EFootstepSound> Footsteps = new Dictionary<ObjRef, EFootstepSound>();
        public readonly Dictionary<ObjRef, uint> PolyFlags = new Dictionary<ObjRef, uint>();
        public readonly Dictionary<ObjRef, byte> MaterialTypes = new Dictionary<ObjRef, byte>();
        public byte GetMaterialType(ObjRef material) => MaterialTypes.TryGetValue(material, out var m) ? m : (byte)0;
        public EFootstepSound GetFootstepSound(ObjRef texture) => Footsteps.TryGetValue(texture, out var f) ? f : EFootstepSound.FOOTSTEP_Stone;
        public uint GetPolyFlags(ObjRef texture) => PolyFlags.TryGetValue(texture, out var f) ? f : 0u;
    }
}
