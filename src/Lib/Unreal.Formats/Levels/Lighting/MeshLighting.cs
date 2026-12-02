using System;
using System.Collections.Generic;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>A light chosen for a mesh actor, with the values FLightManager::Light reads per vertex.</summary>
    public sealed class MeshLight
    {
        public LightActor Light;
        /// <summary>Selection key round((1 - dist/R)·LightBrightness·1024) (SetupForActor, Render.dll!0x98e0).</summary>
        public int Key;
        public float Radius;
        /// <summary>1/max(R - InnerRadius, 1): mesh attenuation = min(1, (R - dist)·this).</summary>
        public float InvFalloffRange;
        /// <summary>Colour (R,G,B) = FGetHSV(Hue,Sat,255)·brightness(t)·LevelInfo.Brightness·fade/255, negated for bDarkLight.</summary>
        public float R, G, B;
    }

    /// <summary>Everything the per-vertex function needs for one actor in one frame.</summary>
    public sealed class ActorLighting
    {
        /// <summary>Ambient (R,G,B): 2·ScaleGlow·FGetHSV(zone AmbientHue, AmbientSaturation, AmbientBrightness) + glow.</summary>
        public float AmbientR, AmbientG, AmbientB;
        /// <summary>2·ScaleGlow (DAT_10b41e84).</summary>
        public float GlowScale;
        /// <summary>Specular: SpecularPower = 2·SpecularGlow/(1-w)², w = (1 - SpecularWidth/170)² (6 when 2·ScaleGlow = 1.4).</summary>
        public float SpecularPower, SpecularW;
        public bool Unlit;
        /// <summary>bUnlit colour: clamp(ScaleGlow/2 + AmbientGlow/256, 0, 1) on all channels (URender::DrawLodMesh, uncertain use).</summary>
        public float UnlitValue;
        public List<MeshLight> Lights = new List<MeshLight>();
        public int Leaf = -1, Zone;
        /// <summary>
        /// Factor on the clamped vertex colour: the actor's Opacity on a span-based (software) render device, else 1.
        /// URender::DrawLodMesh (Render.dll!0x11bcb-0x11bf9) multiplies Light by Actor.Opacity (+0x194) after
        /// FLightManager::Light when Viewport.RenDev+0x48 (SpanBased) is set; SoftDrv sets it (SoftDrv.dll!0x4a974),
        /// D3DDrv clears it (D3DDrv.dll!0x19b0 StaticConstructor). See Setup's spanBased.
        /// </summary>
        public float OpacityScale = 1f;
    }

    /// <summary>
    /// UE1 (HP1) mesh lighting: light selection of FLightManager::SetupForActor (Render.dll!0x98e0) and the per-vertex
    /// term of FLightManager::Light (Render.dll!0x2b00). Steady state: the per-light fade-in (0→255 at 768/s,
    /// cached per actor) is taken as complete, and line-of-sight is a caller-supplied test.
    /// </summary>
    public sealed class MeshLighting
    {
        readonly LevelLighting _level;
        readonly Model _m;
        readonly Dictionary<int, LightActor> _lights = new Dictionary<int, LightActor>();
        readonly IActorDefaults _defs;

        public MeshLighting(LevelLighting level, IActorDefaults defaults)
        {
            _level = level;
            _m = level.Model;
            _defs = defaults;
            foreach (var l in level.Lights) _lights[l.ObjectRef] = l;
        }

        /// <summary>
        /// Leaf and zone of a point: walk the BSP from node 0 by plane side (front when Plane·P - W &gt;= 0) to a
        /// leaf (UModel::PointRegion, Engine.dll!0x12bf50). Returns leaf -1 / zone 0 when the model has no nodes.
        /// </summary>
        public static (int leaf, int zone) PointRegion(Model m, Vec3 p)
        {
            if (m.Nodes.Length == 0) return (-1, 0);
            int i = 0;
            while (true)
            {
                var n = m.Nodes[i];
                bool front = (p.X * n.Plane.X + p.Y * n.Plane.Y + p.Z * n.Plane.Z) - n.Plane.W >= 0;
                int next = front ? n.iFront : n.iBack;
                if (next < 0 || next >= m.Nodes.Length)
                {
                    int leaf = front ? n.iLeaf1 : n.iLeaf0;
                    int zone = m.Zones.Length > 0 ? (front ? n.iZone1 : n.iZone0) : 0;
                    return (leaf, zone);
                }
                i = next;
            }
        }

        LightActor Resolve(int objRef)
        {
            if (_lights.TryGetValue(objRef, out var l)) return l;
            foreach (var a in _level.Map.Actors)
                if (a.Export.Ref == objRef) { l = LightActor.From(a, _defs); break; }
            _lights[objRef] = l;
            return l;
        }

        /// <summary>
        /// Lights for an actor at <paramref name="location"/> (SetupForActor): candidates are the lights permeating its
        /// leaf (Model.Leaves[leaf].iPermeating → 0-terminated run in Model.Lights) plus <paramref name="dynamicLights"/>,
        /// with the same bSpecialLit as the actor and dist² &lt; R²; sorted by key descending; accepted while the key is
        /// ≥ (first accepted key)/8, at most 3 lights per class (bStatic lights counted separately), and visible
        /// (<paramref name="lineOfSight"/>(light, actor); the original uses UModel::FastLineCheck except for
        /// non-static lights flagged 0x20000).
        /// <paramref name="opacity"/>/<paramref name="spanBased"/>: the actor's Opacity and whether the emulated render
        /// device is span-based (the software renderer; false = D3DDrv, the renderer the remake emulates). Only the
        /// span-based device scales the vertex colour by Opacity (<see cref="ActorLighting.OpacityScale"/>); on D3D the
        /// Opacity only becomes the vertex alpha.
        /// </summary>
        public ActorLighting Setup(Vec3 location, float scaleGlow = 1f, byte ambientGlow = 0, bool unlit = false,
            bool specialLit = false, float specularGlow = 1f, byte specularWidth = 170, double time = 0,
            Func<Vec3, Vec3, bool> lineOfSight = null, IEnumerable<LightActor> dynamicLights = null, LightFrameRandom rnd = default,
            float opacity = 1f, bool spanBased = false)
        {
            var res = new ActorLighting();
            res.OpacityScale = spanBased ? opacity : 1f;
            var (leaf, zone) = PointRegion(_m, location);
            res.Leaf = leaf;
            res.Zone = zone;
            var z = _level.Zones[zone >= 0 && zone < _level.Zones.Length ? zone : 0];

            res.GlowScale = scaleGlow + scaleGlow;
            float w = 1f - specularWidth * 0.005882353f;
            w *= w;
            res.SpecularW = w;
            res.SpecularPower = (specularGlow + specularGlow) / ((1f - w) * (1f - w));
            if (res.GlowScale == 1.4f) res.SpecularPower = 6f;
            // AmbientGlow 255 = pulsing: 0.25 + 0.2·sin(Viewport time) (uncertain: time base CurrentTime·2^-29 s).
            float glow = ambientGlow == 255 ? (float)(0.25 + 0.2 * Math.Sin(time)) : ambientGlow * 0.003921569f;
            LightTables.HSV(z.AmbientHue, z.AmbientSaturation, z.AmbientBrightness, out var ar, out var ag, out var ab);
            res.AmbientR = res.GlowScale * ar + glow;
            res.AmbientG = res.GlowScale * ag + glow;
            res.AmbientB = res.GlowScale * ab + glow;
            res.Unlit = unlit;
            float uv = scaleGlow * 0.5f + ambientGlow * 0.00390625f;
            res.UnlitValue = uv < 0 ? 0 : uv > 1 ? 1 : uv;
            if (unlit || leaf < 0 || _m.LightMaps.Length == 0) return res;

            var cand = new List<MeshLight>();
            var seen = new HashSet<LightActor>();
            void Consider(LightActor l)
            {
                if (l == null || !seen.Add(l)) return;
                if (l.Type == LightType.None || l.Brightness == 0 || l.bSpecialLit != specialLit) return;
                var d = l.Location - location;
                float d2 = Vec3.Dot(d, d);
                float r = l.WorldRadius;
                if (!(d2 < r * r)) return;
                float dist = LightTables.FastSqrt(d2);
                cand.Add(new MeshLight { Light = l, Radius = r, Key = LightTables.Fistp((1.0f - dist / r) * l.Brightness * 1024.0f) });
            }
            if (leaf < _m.Leaves.Length)
            {
                int i = _m.Leaves[leaf].iPermeating;
                if (i >= 0)
                    for (; i < _m.Lights.Length && _m.Lights[i] != 0; i++) Consider(Resolve(_m.Lights[i]));
            }
            if (dynamicLights != null) foreach (var l in dynamicLights) Consider(l);
            // Descending key (quicksort Render.dll!0xd020; order of equal keys: list order here, uncertain).
            var order = new List<MeshLight>(cand);
            order.Sort((a, b) => b.Key.CompareTo(a.Key));

            int threshold = -1, staticCount = 0, total = 0;
            foreach (var c in order)
            {
                if (c.Key < threshold) continue;
                int count = c.Light.bStatic ? staticCount : total;
                if (count > 2) continue;
                if (lineOfSight != null && !lineOfSight(c.Light.Location, location)) continue;
                total++;
                if (c.Light.bStatic) staticCount++;
                if (threshold == -1) threshold = c.Key / 8; // (key + (key >> 31 & 7)) >> 3
                float br = LightTypes.Brightness(c.Light, time, rnd);
                LightTypes.Color(c.Light, br, _level.LevelBrightness, out var lr, out var lg, out var lb);
                if (c.Light.bDarkLight) { lr = -lr; lg = -lg; lb = -lb; }
                c.R = lr; c.G = lg; c.B = lb;
                float inner = (float)(c.Light.RadiusInner * (double)c.Radius * 0.00390625);
                float rng = c.Radius - inner;
                c.InvFalloffRange = 1f / (rng <= 1f ? 1f : rng);
                res.Lights.Add(c);
            }
            return res;
        }

        /// <summary>
        /// Per-vertex light (FLightManager::Light, Render.dll!0x2b00). <paramref name="eyeToVertex"/> is the vertex
        /// position relative to the camera (for the specular term); <paramref name="normal"/> unit length.
        /// Result per channel is clamped to ≤ 1 (a negative total also becomes 1: the original compares the float
        /// bits as unsigned). Then ×<see cref="ActorLighting.OpacityScale"/> (span-based device only), saturated to 0..1
        /// (uncertain: the SoftDrv rasteriser's clamp is not traced; the captures show texture colours unchanged where
        /// Light·Opacity ≥ 1).
        /// </summary>
        public static void Shade(ActorLighting a, Vec3 position, Vec3 normal, Vec3 eyeToVertex, out float r, out float g, out float b)
        {
            r = a.AmbientR; g = a.AmbientG; b = a.AmbientB;
            if (!a.Unlit)
            {
                float p2 = Vec3.Dot(eyeToVertex, eyeToVertex);
                foreach (var l in a.Lights)
                {
                    Vec3 d = l.Light.Location - position;
                    float d2 = Vec3.Dot(d, d);
                    float dist = LightTables.FastSqrt(d2);
                    float inc;
                    Vec3 lv = d;
                    if (l.Light.Source == LightSourceKind.Ambient) { inc = 1f; lv = normal * dist; }
                    else if (l.Light.Source == LightSourceKind.Plane)
                    {
                        var dir = l.Light.Direction;
                        inc = Vec3.Dot(normal, dir);
                        lv = dir * dist;
                    }
                    else inc = Vec3.Dot(d, normal) / dist;
                    if (a.GlowScale == 1.4f) inc = (inc + 1f) * (inc + 1f) - 1.5f;
                    inc *= a.GlowScale;
                    if (inc < 0f) inc = 0f;
                    if (a.SpecularPower > 0f)
                    {
                        // Reflection of the light vector about the normal against the view direction:
                        // R = L - N·2(N·L) (the scalar is (N·L)+(N·L), Render.dll!0x2e0e fadd st0,st0).
                        var refl = lv - normal * (2f * Vec3.Dot(normal, lv));
                        float s = Vec3.Dot(refl, eyeToVertex);
                        if (s > 0f)
                        {
                            s = s / (d2 * p2) * s - a.SpecularW;
                            if (s > 0f) inc += a.SpecularPower * s;
                        }
                    }
                    if (inc > 0f)
                    {
                        float at = (l.Radius - dist) * l.InvFalloffRange;
                        if (at >= 1f) at = 1f;
                        at *= inc;
                        r += at * l.R; g += at * l.G; b += at * l.B;
                        if (l.Light.bDarkLight)
                        {
                            if (r < 0) r = 0; if (g < 0) g = 0; if (b < 0) b = 0;
                        }
                    }
                }
            }
            r = Clamp1(r); g = Clamp1(g); b = Clamp1(b);
            float o = a.OpacityScale;
            if (o != 1f)
            {
                r = Sat(r * o); g = Sat(g * o); b = Sat(b * o);
            }
        }

        static float Sat(float x) => x > 1f ? 1f : x > 0f ? x : 0f;

        static float Clamp1(float x) => (x >= 1f || x < 0f || float.IsNaN(x)) ? 1f : x;
    }
}
