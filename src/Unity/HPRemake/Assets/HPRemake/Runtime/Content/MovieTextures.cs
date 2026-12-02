using System;
using System.Collections.Generic;
using Unreal.Formats.Audio;
using Unreal.Formats.Video;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// H3.7 T4 (owner feedback FB1119 T4 / H3.3 N3: Ron's newspaper shows a solid window instead of the moving Sirius
    /// Black): UE2 MovieTextures (HP3: HPCharTextures.CutsceneProps.HP3DailyProphet_Photo → Movies\SiriusPhoto.bik) drawn
    /// with the own Bink video decoder (Unreal.Formats.Video.BinkVideoDecoder). Each upload owns a decoder; a hidden
    /// driver advances every live movie by the frame time at the movie's frame rate and uploads the new frame into the
    /// same Texture2D, so every material using the texture plays it.
    /// **Not the original (labelled):** the movie loops from its first frame and runs on the presentation clock (UE2's
    /// UMovieTexture is ticked by the renderer while drawn; its pause/loop flags are not read); frames are decoded on the
    /// main thread (128×128 grey: well under a millisecond).
    /// </summary>
    public static class MovieTextures
    {
        sealed class Entry
        {
            public BinkVideoDecoder Decoder;
            public Texture2D Texture;
            public byte[] Rgba;
            public double Time;
            public string File;
        }

        static readonly List<Entry> _live = new List<Entry>();
        static Driver _driver;

        /// <summary>Movies playing now (tests).</summary>
        public static int LiveCount => _live.Count;

        /// <summary>The frame shown by the movie texture <paramref name="tex"/> (−1: not a movie; tests).</summary>
        public static int FrameOf(Texture2D tex)
        {
            foreach (var e in _live) if (e.Texture == tex) return e.Decoder.FrameIndex;
            return -1;
        }

        /// <summary>Frames shown by every live movie so far (tests): "file:frame".</summary>
        public static IEnumerable<string> Describe()
        {
            foreach (var e in _live) yield return $"{System.IO.Path.GetFileName(e.File)}:{e.Decoder.FrameIndex}";
        }

        public static Texture2D TryCreate(DecodedTexture d)
        {
            if (d?.MovieFile == null) return null;
            try
            {
                var bytes = System.IO.File.ReadAllBytes(d.MovieFile);
                var bf = BinkFile.Parse(bytes, 0, bytes.Length);
                var dec = new BinkVideoDecoder(bf);
                dec.DecodeFrame(0);
                var e = new Entry
                {
                    Decoder = dec,
                    File = d.MovieFile,
                    Rgba = new byte[bf.Width * bf.Height * 4],
                    Texture = new Texture2D(bf.Width, bf.Height, TextureFormat.RGBA32, false, false)
                    {
                        name = d.Key + " (movie " + System.IO.Path.GetFileName(d.MovieFile) + ")",
                        wrapMode = TextureWrapMode.Clamp,
                    },
                };
                Write(e);
                _live.Add(e);
                EnsureDriver();
                Debug.Log($"[Content] movie texture {d.Key}: {System.IO.Path.GetFileName(d.MovieFile)} {bf.Width}x{bf.Height}, {bf.Frames} frames at {bf.FpsNum}/{bf.FpsDen} fps");
                return e.Texture;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Content] movie texture {d.Key} ({d.MovieFile}): {ex.Message}");
                return null;
            }
        }

        static void Write(Entry e)
        {
            e.Decoder.ToRgba(e.Rgba);
            e.Texture.SetPixelData(e.Rgba, 0);
            e.Texture.Apply(false, false);
        }

        /// <summary>Advances every live movie by <paramref name="dt"/> seconds (looping) and uploads changed frames.</summary>
        public static void TickAll(float dt)
        {
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var e = _live[i];
                if (e.Texture == null) { _live.RemoveAt(i); continue; } // destroyed with its level's uploads
                var f = e.Decoder.File;
                double fps = f.FpsDen > 0 ? (double)f.FpsNum / f.FpsDen : 15.0;
                e.Time += dt;
                int want = (int)(e.Time * fps) % Math.Max(1, f.Frames);
                if (want == e.Decoder.FrameIndex) continue;
                try
                {
                    // Frames depend on the previous one: step forward (a loop restarts from frame 0).
                    if (want < e.Decoder.FrameIndex) e.Decoder.DecodeFrame(0);
                    while (e.Decoder.FrameIndex < want) e.Decoder.DecodeFrame(e.Decoder.FrameIndex + 1);
                    Write(e);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Content] movie {e.File}: {ex.Message}");
                    _live.RemoveAt(i);
                }
            }
        }

        static void EnsureDriver()
        {
            if (_driver != null || !Application.isPlaying) return;
            var go = new GameObject("Movie textures") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            _driver = go.AddComponent<Driver>();
        }

        sealed class Driver : MonoBehaviour
        {
            void LateUpdate() => TickAll(Mathf.Min(Time.unscaledDeltaTime, 0.25f));
        }
    }
}
