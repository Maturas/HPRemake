using Unreal.Formats.Levels.Lighting;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// Owner feedback L52 (round 4 follow-up): a mover brush's stored per-surface lights (<see cref="MoverLighting"/>) and
    /// the surface of each vertex of its mesh, kept beside the mesh for <see cref="FaithfulLighting"/>'s mover rule.
    /// </summary>
    public sealed class MoverSurfaceLights : MonoBehaviour
    {
        public MoverLighting.SurfLights[] Surfaces;
        /// <summary>Surface index per mesh vertex (â’1: none).</summary>
        public int[] VertexSurf;
        /// <summary>FB1119 L63: the brush's stored lightmap per mesh vertex (its polygon's, BrushModel; -1: none) and the
        /// facet of each lightmap (null: the brush has none; then <see cref="VertexSurf"/> pairs them per surface).</summary>
        public int[] VertexLightMap;
        public PolyFacet[] LightMapFacets;
        /// <summary>L60 (FB1119): the brush's own UModel and stored placement, and the mover's name, for its BSP lightmaps
        /// (FaithfulLighting: LightMapBuilder with <see cref="MoverLightInput"/>).</summary>
        public Unreal.Formats.Levels.Model Brush;
        public Unreal.Formats.Levels.BrushTransform Transform;
        public string ActorName;
    }
}
