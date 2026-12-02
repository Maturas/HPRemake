using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>
    /// The static lighting a mover's brush model stores (owner feedback L52, round 4 follow-up: Mover5 in Grandstaircase_hub's
    /// dark corridor drawn brighter than the walls around it). A mover is BSP: the editor's lighting build gives each brush
    /// surface its own FLightMapIndex — the lights that reach it and one 1-bit shadow mask per light — in the brush's own
    /// UModel (LightMaps, Lights, LightBits), exactly as for the level's BSP. The lighting of a surface comes only from that
    /// list (an empty list = zone ambient only); Mover5 lists lights on one of its six faces only.
    ///
    /// Read rule (HP1 v61 and HP2 v79 maps, checked on Grandstaircase_hub, Lev_Tut1, Lev3_Lumos): the brush model's surfaces
    /// carry iLightMap = −1 but the model holds exactly one FLightMapIndex per surface, in surface order (the sizes agree:
    /// Mover5 surf 1/3 (208 × 224 uu faces) ↔ 7×9 texels at 34.7 uu, surf 0/2 ↔ 2×7). **uncertain:** the native code that
    /// pairs them was not traced; when the counts differ nothing is read (the caller keeps its radius rule).
    /// </summary>
    public static class MoverLighting
    {
        public sealed class SurfLights
        {
            public int Surf;
            /// <summary>Plane of the surface in the brush's own (unscaled, un-pivoted) frame.</summary>
            public Vec3 Normal, Base;
            /// <summary>The stored lights (export references in the map) and the mean of each light's filtered shadow mask
            /// over the lightmap's texels (0 = fully shadowed, 1 = fully lit; FLightManager's 3×3 filter, 0x7f = lit).</summary>
            public int[] LightRefs = Array.Empty<int>();
            public float[] Visible = Array.Empty<float>();
        }

        /// <summary>One entry per surface of <paramref name="brush"/>, or null when the model has no per-surface lightmaps.</summary>
        public static SurfLights[] Read(Model brush)
        {
            if (brush == null || brush.IsUE2 || brush.LightMaps == null || brush.Surfs == null) return null;
            if (brush.LightMaps.Length == 0 || brush.LightMaps.Length != brush.Surfs.Length) return null;
            var res = new SurfLights[brush.Surfs.Length];
            for (int s = 0; s < brush.Surfs.Length; s++)
            {
                var sf = brush.Surfs[s];
                var e = new SurfLights { Surf = s };
                if (sf.vNormal >= 0 && sf.vNormal < brush.Vectors.Length) e.Normal = brush.Vectors[sf.vNormal];
                if (sf.pBase >= 0 && sf.pBase < brush.Points.Length) e.Base = brush.Points[sf.pBase];
                int lmi = sf.iLightMap >= 0 && sf.iLightMap < brush.LightMaps.Length ? sf.iLightMap : s;
                var lm = brush.LightMaps[lmi];
                var refs = brush.LightActorsOf(lm);
                e.LightRefs = refs;
                e.Visible = new float[refs.Length];
                int rowBytes = (lm.UClamp + 7) >> 3;
                for (int k = 0; k < refs.Length; k++)
                {
                    int off = lm.DataOffset + k * lm.MaskBytes;
                    if (brush.LightBits == null || lm.UClamp <= 0 || lm.VClamp <= 0 || off < 0 || off + lm.MaskBytes > brush.LightBits.Length) { e.Visible[k] = 1f; continue; }
                    var f = ShadowFilter.Filter(brush.LightBits, off, rowBytes, lm.VClamp);
                    double sum = 0;
                    int w = rowBytes * 8;
                    for (int v = 0; v < lm.VClamp; v++)
                        for (int u = 0; u < lm.UClamp; u++) sum += Math.Min(1.0, f[v * w + u] / 127.0);
                    e.Visible[k] = (float)(sum / (lm.UClamp * lm.VClamp));
                }
                res[s] = e;
            }
            return res;
        }

        /// <summary>The surface of <paramref name="lights"/> a brush polygon lies on (same plane, raw brush coordinates), or −1.</summary>
        public static int SurfOf(SurfLights[] lights, Vec3 normal, Vec3 point)
        {
            if (lights == null) return -1;
            int best = -1;
            float bestD = 2f;
            for (int s = 0; s < lights.Length; s++)
            {
                var e = lights[s];
                if (e == null || Vec3.Dot(e.Normal, normal) < 0.999f) continue;
                float d = Math.Abs(Vec3.Dot(point - e.Base, e.Normal));
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }
    }
}
