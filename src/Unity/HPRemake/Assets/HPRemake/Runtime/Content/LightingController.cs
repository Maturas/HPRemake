using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HPRemake.Content
{
    public enum LightingMode
    {
        /// <summary>Not the original: textures at full brightness (debug view).</summary>
        Unlit,
        /// <summary>Not the original: light actors become Unity realtime lights (Forward+), optional shadows (modern option).</summary>
        Modern,
        /// <summary>UE1 lighting rebuilt by Unreal.Formats.Levels.Lighting (lightmap atlas + UE1 mesh lighting).</summary>
        Faithful,
    }

    /// <summary>
    /// A lighting mode applied to an assembled level. The faithful mode plugs in through this interface: implement it
    /// over the lighting agent's engine-free API, call <see cref="LightingController.Register"/> once, and the browser,
    /// tour and controller pick it up. Contract for the faithful implementation:
    /// * Enable: for every <see cref="BspBatch"/>, compute UV1 per vertex from <see cref="BspBatch.Polygons"/> (surface →
    ///   lightmap atlas rect + texel position), write it with Mesh.SetUVs(1, …), and give each submesh a material with
    ///   _LightMap = the atlas page uploaded as LINEAR data holding a/255 (a = 2 × L7, lighting agent) and
    ///   _LightMapScale = 2 (UE1Surface.shader turns that into the D3D 2x modulation); batches whose surfaces span
    ///   several pages must be split (one material per page). For meshes, write per-vertex colours (UE1 mesh lighting)
    ///   or a property block, and set global keyword HP_LIGHTING_LIGHTMAP (done by the controller).
    /// * Disable: restore <see cref="BspBatch.BaseMaterials"/>.
    /// * Time-varying lights (LT_Pulse/Flicker/…): Tick(time) updates their mask-layer colours.
    /// </summary>
    public interface ILightingMode
    {
        LightingMode Mode { get; }
        string Label { get; }
        bool IsAvailable(LevelInstance level);
        void Enable(LevelInstance level, LightingController controller);
        void Disable(LevelInstance level, LightingController controller);
        void Tick(LevelInstance level, float time);
    }

    /// <summary>Switches the lighting of a level at runtime (M1.md §1: "every improvement is a switch").</summary>
    public sealed class LightingController : MonoBehaviour
    {
        public LevelInstance Level;
        public LightingMode Mode { get; private set; } = LightingMode.Unlit;
        /// <summary>Modern mode: realtime shadows (modern option).</summary>
        public bool Shadows;

        static readonly Dictionary<LightingMode, ILightingMode> _modes = new Dictionary<LightingMode, ILightingMode>
        {
            [LightingMode.Unlit] = new UnlitLighting(),
            [LightingMode.Modern] = new ModernLighting(),
            [LightingMode.Faithful] = new FaithfulLighting(),
        };

        /// <summary>Installs (or replaces) a lighting mode — the hook for the faithful UE1 lighting.</summary>
        public static void Register(ILightingMode mode) => _modes[mode.Mode] = mode;

        public static bool IsRegistered(LightingMode m) => _modes.ContainsKey(m);

        /// <summary>Removes a registered override; the built-in faithful mode comes back.</summary>
        public static void Unregister(LightingMode m)
        {
            if (m == LightingMode.Faithful) _modes[m] = new FaithfulLighting();
            else if (m != LightingMode.Unlit) _modes.Remove(m);
        }

        public IEnumerable<LightingMode> AvailableModes()
        {
            foreach (var kv in _modes) if (kv.Value.IsAvailable(Level)) yield return kv.Key;
        }

        public string Label(LightingMode m) => _modes.TryGetValue(m, out var x) ? x.Label : m.ToString();

        /// <summary>Faithful UE1 lighting is the default (owner: modern lighting is the switch).</summary>
        public static LightingController Attach(LevelInstance level, LightingMode mode = LightingMode.Faithful)
        {
            var c = level.gameObject.GetComponent<LightingController>();
            if (c == null) c = level.gameObject.AddComponent<LightingController>();
            c.Level = level;
            c.Mode = LightingMode.Unlit;
            c.SetMode(mode, true);
            return c;
        }

        /// <summary>
        /// The controller that last set the global lighting state (shader keywords, global textures). A level change
        /// attaches the new level's controller before the old level object is destroyed (Destroy runs at the end of the
        /// frame), so only this controller may clear the globals when it goes away.
        /// </summary>
        public static LightingController Active { get; private set; }

        public void SetMode(LightingMode mode, bool force = false)
        {
            if (!_modes.TryGetValue(mode, out var next) || !next.IsAvailable(Level)) return;
            if (!force && mode == Mode) return;
            if (_modes.TryGetValue(Mode, out var cur)) cur.Disable(Level, this);
            Mode = mode;
            Active = this;
            Shader.DisableKeyword("HP_LIGHTING_MODERN");
            Shader.DisableKeyword("HP_LIGHTING_LIGHTMAP");
            if (mode == LightingMode.Modern) Shader.EnableKeyword("HP_LIGHTING_MODERN");
            else if (mode == LightingMode.Faithful) Shader.EnableKeyword("HP_LIGHTING_LIGHTMAP");
            next.Enable(Level, this);
        }

        public void SetShadows(bool on)
        {
            Shadows = on;
            if (Mode == LightingMode.Modern) SetMode(LightingMode.Modern, true);
        }

        /// <summary>Presentation clock for auto-pan/wavy surfaces and time-varying lights (Level.TimeSeconds stand-in).</summary>
        public float TimeSeconds;

        void Update()
        {
            TimeSeconds += Time.deltaTime;
            Apply(TimeSeconds);
        }

        public void Apply(float time)
        {
            Shader.SetGlobalFloat("_HPTime", time);
            if (_modes.TryGetValue(Mode, out var m)) m.Tick(Level, time);
        }

        void OnDestroy()
        {
            if (_modes.TryGetValue(Mode, out var m) && Level != null) m.Disable(Level, this);
            // An old level destroyed after the next level's controller attached must not switch the new level's
            // lighting off (this left every level after the first drawn without lightmaps: Lev_Tut3/Tut3b in the tour).
            if (Active != this) return;
            Active = null;
            Shader.DisableKeyword("HP_LIGHTING_MODERN");
            Shader.DisableKeyword("HP_LIGHTING_LIGHTMAP");
        }

        /// <summary>
        /// UE1 light colour approximation for the modern mode only: HSV with hue = LightHue/255, saturation =
        /// 1 − LightSaturation/255, value = LightBrightness/255. Not the original's colour rule (the faithful rule is
        /// the lighting agent's LightModel, from Render.dll); good enough to drive Unity lights.
        /// </summary>
        public static Color ApproxColor(byte hue, byte saturation, byte brightness)
        {
            var c = Color.HSVToRGB(hue / 255f, 1f - saturation / 255f, 1f);
            return c * (brightness / 255f);
        }
    }

    /// <summary>Unlit placeholder (default until faithful lighting is available).</summary>
    sealed class UnlitLighting : ILightingMode
    {
        public LightingMode Mode => LightingMode.Unlit;
        public string Label => "Unlit (fullbright)";
        public bool IsAvailable(LevelInstance level) => true;
        public void Enable(LevelInstance level, LightingController c) { }
        public void Disable(LevelInstance level, LightingController c) { }
        public void Tick(LevelInstance level, float time) { }
    }

    /// <summary>
    /// Not the original: each light actor becomes a Unity point/spot light (Forward+ handles hundreds), zone ambient
    /// becomes a flat ambient term, optional realtime shadows. Range = 25 × (LightRadius + 1) UU and intensity from
    /// LightBrightness are approximations chosen to look plausible (modern option, owner's switch).
    /// </summary>
    sealed class ModernLighting : ILightingMode
    {
        public LightingMode Mode => LightingMode.Modern;
        public string Label => "Modern (Unity lights)";
        public bool IsAvailable(LevelInstance level) => level != null;
        GameObject _root;

        const byte LE_Searchlight = 4, LE_StaticSpot = 8, LE_Spotlight = 12;

        public void Enable(LevelInstance level, LightingController c)
        {
            Disable(level, c);
            _root = new GameObject("Modern lights");
            _root.transform.SetParent(level.transform, false);
            foreach (var li in level.Lights)
            {
                var go = new GameObject(li.Name);
                go.transform.SetParent(_root.transform, false);
                go.transform.localPosition = UnrealSpace.ToUnity(li.Location);
                go.transform.localRotation = UnrealSpace.ToUnity(li.Rotation);
                var l = go.AddComponent<Light>();
                bool spot = li.LightEffect == LE_Spotlight || li.LightEffect == LE_StaticSpot || li.LightEffect == LE_Searchlight;
                l.type = spot ? LightType.Spot : LightType.Point;
                if (spot) l.spotAngle = Mathf.Clamp(li.Cone * 360f / 256f, 1f, 179f);
                l.range = 25f * (li.Radius + 1) * UnrealSpace.UnitScale;
                l.color = LightingController.ApproxColor(li.Hue, li.Saturation, 255);
                // Unity point lights fall off with the inverse square of the distance (in metres); scale with range²
                // so a light reaches about the same share of its radius as in UE1 (modern look, tuned by eye).
                l.intensity = li.Brightness / 255f * 0.25f * l.range * l.range;
                l.shadows = c.Shadows ? LightShadows.Soft : LightShadows.None;
                l.renderMode = LightRenderMode.ForcePixel;
            }
            // Zone ambient of the LevelInfo (zone 0) as a flat term; per-zone ambient is a later refinement.
            var za = level.ZoneActors != null && level.ZoneActors.Length > 0 ? level.ZoneActors[0] : null;
            var amb = za != null ? LightingController.ApproxColor(za.Byte("AmbientHue"), za.Byte("AmbientSaturation"), za.Byte("AmbientBrightness")) : Color.black;
            Shader.SetGlobalColor("_HPAmbient", amb + new Color(0.06f, 0.06f, 0.06f));
        }

        public void Disable(LevelInstance level, LightingController c)
        {
            if (_root != null) UnityObjects.Destroy(_root);
            _root = null;
        }

        public void Tick(LevelInstance level, float time) { }
    }
}
