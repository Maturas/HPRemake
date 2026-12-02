using System;
using System.Collections.Generic;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>
    /// UE2 actor (mesh) lighting for HP3 levels (H3.4): which static lights reach an actor and its zone ambient, for a
    /// per-vertex sum ambient + Σ FDynamicLight::SampleIntensity(light, vertex, normal) · light colour
    /// (<see cref="Shade"/>). Light set: the lights permeating the BSP leaf of the actor's location (Model.Leaves[leaf]
    /// .iPermeating → 0-terminated run of light actor references in Model.Lights, as UE1's FLightManager::SetupForActor
    /// and UE2's per-leaf light lists), within the light's radius (sunlight: any distance).
    /// **Not the original (approximation, labelled):** UE2 lights a mesh through its per-actor light list (dynamic
    /// visibility, the 4-light limit by brightness, bSpecialLit classes, actor shadows) and its hardware vertex lighting;
    /// here every permeating light counts, without line-of-sight or a limit, and the light types are steady (as the
    /// lightmaps, <see cref="Ue2Lighting"/>). The zone ambient is added once (**uncertain**: the UE2 actor ambient).
    /// </summary>
    public sealed class Ue2ActorLighting
    {
        readonly Model _m;
        readonly Func<int, Ue2Light?> _lightOf;
        readonly Func<int, (float R, float G, float B)> _ambientOfZone;
        readonly Dictionary<int, Ue2Light?> _lights = new Dictionary<int, Ue2Light?>();
        readonly object _sync = new object();

        public Ue2ActorLighting(Model m, Func<int, Ue2Light?> lightOf, Func<int, (float R, float G, float B)> ambientOfZone)
        {
            _m = m; _lightOf = lightOf; _ambientOfZone = ambientOfZone;
        }

        /// <summary>The lights and ambient for an actor at <paramref name="p"/> (Unreal space).</summary>
        public void Setup(Vec3 p, List<Ue2Light> lights, out float ar, out float ag, out float ab)
        {
            lights.Clear();
            ar = ag = ab = 0f;
            if (_m == null) return;
            var (leaf, zone) = MeshLighting.PointRegion(_m, p);
            (ar, ag, ab) = _ambientOfZone(zone);
            if (leaf < 0 || _m.Leaves == null || leaf >= _m.Leaves.Length || _m.Lights == null) return;
            int i = _m.Leaves[leaf].iPermeating;
            if (i < 0) return;
            lock (_sync)
                for (; i < _m.Lights.Length && _m.Lights[i] != 0; i++)
                {
                    int r = _m.Lights[i];
                    if (!_lights.TryGetValue(r, out var l)) _lights[r] = l = _lightOf(r);
                    if (l == null) continue;
                    var lv = l.Value;
                    if (lv.Effect != Ue2Lighting.LE_Sunlight)
                    {
                        var d = lv.Location - p;
                        if (Vec3.Dot(d, d) >= lv.Radius * lv.Radius) continue;
                    }
                    lights.Add(lv);
                }
        }

        /// <summary>Light at one vertex: ambient + Σ SampleIntensity · colour (irradiance; 1.0 = the texture as is).</summary>
        public static void Shade(List<Ue2Light> lights, float ar, float ag, float ab, Vec3 p, Vec3 n, out float r, out float g, out float b)
        {
            r = ar; g = ag; b = ab;
            foreach (var l in lights)
            {
                float s = Ue2Lighting.SampleIntensity(l, p, n);
                if (s <= 0f) continue;
                r += s * l.R; g += s * l.G; b += s * l.B;
            }
        }
    }
}
