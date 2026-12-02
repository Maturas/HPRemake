using System;
using System.Collections.Generic;
using HPRemake.Content.Procedural;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// Animated uploads of HP1's procedural textures (FireTexture, WetTexture, WaveTexture, IceTexture: the Fire.dll port
    /// in Content/Procedural). Each upload owns one engine; a hidden driver steps every live engine once per rendered
    /// frame (UTexture::Tick, Engine.dll!0x121470, with the frame delta) and writes its P8 output through the palette
    /// (Fire/Wave: the texture's own; Wet/Ice: the source texture's, Fire.dll!0x9900 / 0x9f20) into the same Texture2D,
    /// so every material and particle using the texture animates (the cauldron bubbles = HP_FX Particles.spin, a Wheel
    /// FireTexture; the potion cauldron's General.CauldronFire; the spell sparkles).
    /// Difference: the original ticks only textures the renderer drew this frame; we tick all live ones (cost only).
    /// </summary>
    public static class ProceduralTextures
    {
        sealed class Entry
        {
            public ProceduralEngine Engine;
            public Texture2D Texture;
            public byte[] Table, Rgba;
            public int LastStep = -1;
        }

        static readonly List<Entry> _live = new List<Entry>();
        static Driver _driver;

        /// <summary>Engines currently animating (tests, debug overlay).</summary>
        public static int LiveCount => _live.Count;

        /// <summary>Steps taken by the engine of <paramref name="tex"/> (−1: not animated). Tests.</summary>
        public static int StepsOf(Texture2D tex)
        {
            foreach (var e in _live) if (e.Texture == tex) return e.Engine.StepCount;
            return -1;
        }

        /// <summary>An animated texture for a procedural texture, or null when the port does not animate its kind.</summary>
        public static Texture2D TryCreate(DecodedTexture d, bool masked)
        {
            ProceduralEngine engine;
            try
            {
                engine = ProceduralEngine.Create(d.Procedural, d.ProcWidth, d.ProcHeight,
                    d.ProcSource, d.ProcSourceW, d.ProcSourceH, d.ProcGlass, d.ProcGlassW, d.ProcGlassH);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Content] procedural {d.Key}: {ex.Message}");
                return null;
            }
            if (engine == null) return null;
            if (engine.StepCount == 0) engine.Step(); // PrimeCount 0 (the Ice backdrop): a first image, not index 0 everywhere
            byte[] pal = engine.UsesSourcePalette ? d.ProcSourcePalette ?? d.PaletteRgba : d.PaletteRgba ?? d.ProcSourcePalette;
            if (pal == null) return null;
            var e = new Entry
            {
                Engine = engine,
                Table = TextureFactory.BuildPaletteTable(pal, masked),
                Rgba = new byte[engine.Width * engine.Height * 4],
                Texture = new Texture2D(engine.Width, engine.Height, TextureFormat.RGBA32, false, false)
                {
                    name = d.Key + (masked ? " (procedural, masked)" : " (procedural)"),
                    wrapMode = TextureWrapMode.Repeat,
                },
            };
            Write(e);
            d.Note = null; // the pixels are the original's simulation now
            _live.Add(e);
            EnsureDriver();
            return e.Texture;
        }

        static void Write(Entry e)
        {
            var ix = e.Engine.Indices;
            var t = e.Table;
            var px = e.Rgba;
            for (int i = 0, o = 0; i < ix.Length; i++, o += 4)
            {
                int p = ix[i] << 2;
                px[o] = t[p]; px[o + 1] = t[p + 1]; px[o + 2] = t[p + 2]; px[o + 3] = t[p + 3];
            }
            e.Texture.SetPixelData(px, 0);
            e.Texture.Apply(false, false);
            e.LastStep = e.Engine.StepCount;
        }

        /// <summary>Steps every live engine by <paramref name="dt"/> seconds and uploads the changed ones.</summary>
        public static void TickAll(float dt)
        {
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var e = _live[i];
                if (e.Texture == null) { _live.RemoveAt(i); continue; } // destroyed with its level's uploads
                e.Engine.Tick(dt);
                if (e.Engine.StepCount != e.LastStep) Write(e);
            }
        }

        static void EnsureDriver()
        {
            if (_driver != null || !Application.isPlaying) return;
            var go = new GameObject("Procedural textures") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _driver = go.AddComponent<Driver>();
        }

        sealed class Driver : MonoBehaviour
        {
            void LateUpdate() => TickAll(Mathf.Min(Time.unscaledDeltaTime, 0.25f));
        }
    }
}
