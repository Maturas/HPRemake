using System;
using System.Collections.Generic;

namespace Unreal.Formats.Levels
{
    /// <summary>One light's 1-bit shadow mask on one lightmap.</summary>
    public sealed class LightMask
    {
        /// <summary>Light actor reference (export of the map).</summary>
        public int LightActor;
        /// <summary>Byte offset of the mask in Model.LightBits.</summary>
        public int Offset;
        public int UClamp, VClamp;
        public int RowBytes => (UClamp + 7) >> 3;

        /// <summary>
        /// Bit of texel (u, v): rows of ceil(UClamp/8) bytes, least significant bit first, 1 = lit. Confirmed from
        /// FLightManager's shadow filter (Render.dll!0x2960: the first byte's bit 0 is replicated as the left
        /// neighbour of texel 0, bit 7 of the last byte as the right neighbour of the last texel) and by texel-exact
        /// agreement of the rebuilt lightmaps with the original engine's (docs/specs/ue1-lighting.md §8).
        /// </summary>
        public bool IsLit(byte[] lightBits, int u, int v)
        {
            if ((uint)u >= (uint)UClamp || (uint)v >= (uint)VClamp) throw new ArgumentOutOfRangeException();
            return (lightBits[Offset + v * RowBytes + (u >> 3)] & (1 << (u & 7))) != 0;
        }
    }

    /// <summary>Structural view of one surface lightmap (FLightMapIndex + its light masks).</summary>
    public sealed class SurfaceLightMap
    {
        public int Index;
        public LightMapIndex Entry;
        public LightMask[] Masks;
    }

    /// <summary>
    /// UE1 static lighting data of a model, decoded structurally: each FLightMapIndex points at a 0-terminated
    /// run of light actors in Model.Lights and at DataOffset in LightBits, where one mask per light follows
    /// (ceil(UClamp/8) x VClamp bytes each). On HP1 the masks of all lightmaps tile LightBits exactly
    /// (sum of masks = LightBits length on every map), which confirms this layout. The colour lighting itself
    /// is computed at run time from the light actors (rebuilt in M1); there is no baked colour.
    /// </summary>
    public static class LightMapData
    {
        public static SurfaceLightMap Get(Model m, int lightMapIndex)
        {
            var e = m.LightMaps[lightMapIndex];
            var lights = m.LightActorsOf(e);
            var masks = new LightMask[lights.Length];
            int size = e.MaskBytes;
            for (int k = 0; k < lights.Length; k++)
                masks[k] = new LightMask { LightActor = lights[k], Offset = e.DataOffset + k * size, UClamp = e.UClamp, VClamp = e.VClamp };
            return new SurfaceLightMap { Index = lightMapIndex, Entry = e, Masks = masks };
        }

        public static IEnumerable<SurfaceLightMap> All(Model m)
        {
            for (int i = 0; i < m.LightMaps.Length; i++) yield return Get(m, i);
        }

        /// <summary>Validation summary: total mask bytes, masks out of range, and overlap between masks.</summary>
        public static (long maskBytes, int outOfRange, long overlapBytes, int maskCount) Check(Model m)
        {
            long total = 0, overlap = 0;
            int bad = 0, count = 0;
            var used = new bool[m.LightBits.Length];
            foreach (var lm in All(m))
                foreach (var mask in lm.Masks)
                {
                    count++;
                    int size = mask.RowBytes * mask.VClamp;
                    total += size;
                    if (mask.Offset < 0 || mask.Offset + size > m.LightBits.Length) { bad++; continue; }
                    for (int i = mask.Offset; i < mask.Offset + size; i++)
                    {
                        if (used[i]) overlap++;
                        used[i] = true;
                    }
                }
            return (total, bad, overlap, count);
        }
    }
}
