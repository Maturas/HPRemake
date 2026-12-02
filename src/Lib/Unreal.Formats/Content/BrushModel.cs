using System;
using System.Collections.Generic;
using Unreal.Formats.Core;
using Unreal.Formats.Levels;

namespace Unreal.Formats.Content
{
    /// <summary>
    /// Brush-actor polygons (movers) in the brush's own frame, so the importer can place them at a different
    /// location/rotation than the one saved in the map (e.g. a mover's start key). Same data and UV rule as
    /// <see cref="BrushGeometry"/> (Levels), but split at the rotation:
    ///   world = Location + PostScale ⊙ R(Rotation) · Local,   Local = MainScale ⊙ (v − PrePivot)
    /// (ABrush::BuildCoords order, Engine.dll!0x2aa50, as documented on <see cref="BrushTransform.ToWorld"/>).
    /// </summary>
    public static class BrushModel
    {
        public sealed class Result
        {
            /// <summary>Polygons with <see cref="BspPolygon.Vertices"/> in brush-local space (Local above) and normals likewise.</summary>
            public List<BspPolygon> Polygons = new List<BspPolygon>();
            public BrushTransform Transform;
            /// <summary>The brush model's stored per-surface lights (<see cref="Levels.Lighting.MoverLighting"/>; null when none);
            /// <see cref="BspPolygon.Surf"/> of each polygon indexes it (−1: no matching surface).</summary>
            public Levels.Lighting.MoverLighting.SurfLights[] SurfLights;
            /// <summary>The brush's own UModel (its stored per-surface lightmaps: L60, FB1119).</summary>
            public Model Brush;
            /// <summary>Per stored lightmap of <see cref="Brush"/>: the facet vectors of the polygon it belongs to (FB1119 L63;
            /// null when the model has none). <see cref="BspPolygon.LightMap"/> of each polygon indexes it (−1: none).</summary>
            public Levels.Lighting.PolyFacet[] LightMapFacets;
        }

        public static Result Build(LevelMap map, PlacedActor actor, ITextureInfoSource textures)
        {
            var res = new Result();
            if (actor.Properties == null) return res;
            int brushRef = actor.Properties.GetObject("Brush");
            if (brushRef <= 0) return res;
            var pkg = map.Package;
            var model = Model.Read(pkg, pkg.Exports[brushRef - 1]);
            if (model.PolysRef <= 0) return res;
            var polys = Polys.Read(pkg, pkg.Exports[model.PolysRef - 1]);
            var xf = BrushTransform.Of(actor);
            res.Transform = xf;
            res.SurfLights = Levels.Lighting.MoverLighting.Read(model);
            res.Brush = model;
            var lmOfPoly = PairLightMaps(model, polys.Items, out res.LightMapFacets);
            for (int pi = 0; pi < polys.Items.Length; pi++)
            {
                var fp = polys.Items[pi];
                if (fp.Vertices.Length < 3 || PolyFlags.IsHidden(fp.PolyFlags)) continue;
                var tex = textures?.Get(pkg, fp.Texture);
                int n = fp.Vertices.Length;
                var bp = new BspPolygon
                {
                    Node = -1, Surf = Levels.Lighting.MoverLighting.SurfOf(res.SurfLights, fp.Normal, fp.Vertices[0]), Vertices = new Vec3[n], UVs = new Vec2[n],
                    Normal = LocalNormal(xf, fp.Normal), TextureRef = fp.Texture, Texture = tex,
                    PolyFlags = fp.PolyFlags, LightMap = lmOfPoly != null ? lmOfPoly[pi] : -1,
                };
                for (int k = 0; k < n; k++)
                {
                    // Mirroring scales reverse the winding (same rule as BrushGeometry.Build).
                    int src = xf.Mirrors ? n - 1 - k : k;
                    var v = fp.Vertices[src] - xf.PrePivot;
                    bp.Vertices[k] = new Vec3(v.X * xf.MainScale.X, v.Y * xf.MainScale.Y, v.Z * xf.MainScale.Z);
                    bp.UVs[k] = BspGeometry.TexCoord(fp.Vertices[src], fp.Base, fp.TextureU, fp.TextureV, fp.PanU, fp.PanV, tex);
                }
                res.Polygons.Add(bp);
            }
            return res;
        }

        /// <summary>
        /// FB1119 L63 (owner feedback: Grand Staircase movers still far too bright after L60): a mover brush's stored
        /// FLightMapIndex entries belong to its polygons (the brush's Polys, in order), not to its surfaces — Grandstaircase_hub's
        /// ElevatorMover4 has 55 polygons, 55 lightmaps and 37 surfaces, and each polygon i's own vertices span exactly texels
        /// 0..UClamp−1 / 0..VClamp−1 of lightmap i (every mover brush of the map checked, FB1119bMoverLightingDiag); the former
        /// per-surface rule only held where every surface has one polygon, the other 39 movers fell back to the radius rule
        /// without shadows. Brushes with fewer lightmaps than polygons pair them in order, a polygon taking the next lightmap
        /// its texels fit (the others have none). Returns the lightmap per polygon (−1: none), or null when the model has no
        /// lightmaps; <paramref name="facets"/> per lightmap: the facet vectors of its polygon (raw brush space).
        /// **uncertain:** the native code that pairs them was not traced; the pairing is checked by the texel spans.
        /// </summary>
        static int[] PairLightMaps(Model model, Poly[] items, out Levels.Lighting.PolyFacet[] facets)
        {
            facets = null;
            var lms = model.LightMaps;
            if (model.IsUE2 || lms == null || lms.Length == 0 || items == null) return null;
            var res = new int[items.Length];
            facets = new Levels.Lighting.PolyFacet[lms.Length];
            int j = 0;
            for (int i = 0; i < items.Length; i++)
            {
                res[i] = -1;
                var fp = items[i];
                if (j >= lms.Length || fp.Vertices == null || fp.Vertices.Length < 3) continue;
                var lm = lms[j];
                if (lm.UClamp <= 0 || lm.VClamp <= 0 || lm.UScale == 0f || lm.VScale == 0f) continue;
                float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
                foreach (var v in fp.Vertices)
                {
                    var d = v - fp.Base;
                    float u = (Vec3.Dot(d, fp.TextureU) - lm.Pan.X) / lm.UScale, w = (Vec3.Dot(d, fp.TextureV) - lm.Pan.Y) / lm.VScale;
                    u0 = Math.Min(u0, u); u1 = Math.Max(u1, u); v0 = Math.Min(v0, w); v1 = Math.Max(v1, w);
                }
                if (Math.Abs(u0) > 0.6f || Math.Abs(v0) > 0.6f || Math.Abs(u1 - (lm.UClamp - 1)) > 0.6f || Math.Abs(v1 - (lm.VClamp - 1)) > 0.6f) continue;
                res[i] = j;
                facets[j] = new Levels.Lighting.PolyFacet { Base = fp.Base, TextureU = fp.TextureU, TextureV = fp.TextureV, Normal = fp.Normal, Valid = true };
                j++;
            }
            return res;
        }

        static Vec3 LocalNormal(BrushTransform xf, Vec3 n)
        {
            n = new Vec3(n.X / xf.MainScale.X, n.Y / xf.MainScale.Y, n.Z / xf.MainScale.Z);
            float l = n.Length;
            return l > 0 ? n * (1f / l) : n;
        }
    }
}
