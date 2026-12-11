using System;
using System.Collections.Generic;
using Unreal.Formats.Audio;
using Unreal.Formats.Video;
using UnityEngine;

namespace HPRemake.Content
{
    /// <summary>
    /// H3.7 T4 (owner feedback FB1119 T4 / H3.3 N3: Ron's newspaper shows a solid window instead of the moving Sirius
    /// Black): UE2 MovieTextures (HP3: HPCharTextures.CutsceneProps.HP3DailyProphet_Photo → Movies\SiriusPhoto.bik; the
    /// transformation skins McGonaCat/PettiScab/DogSirius/SiriusDog/LupinWolf.bik) drawn with the own Bink video decoder
    /// (Unreal.Formats.Video.BinkVideoDecoder). Each upload owns a decoder; a hidden driver uploads the frame due into the
    /// same Texture2D, so every material using the texture plays it.
    /// H3.CHK round 3 (item 1: the transformation skins were not tied to the transformation's start): the timing is HP3
    /// Engine.dll's. UMovieTexture::ConstantTimeTick (!0x10459930) runs only for a texture the renderer draws; the first
    /// one creates the movie (UMovieTexture::InitMovie !0x1045a380, which ends in FMovie::Play(1), looping: "push 1;
    /// call [edx+4]" at !0x1045a62e); FBinkMovie::Play (!0x1045a130) goes to frame 1 and takes the start time; later
    /// draws run FBinkMovie::PreRender (!0x104595e0): the frame due is the time since the start × the frame rate,
    /// decoded forward; once it is past the last frame a looping movie goes back to frame 1 and the start time is reset
    /// to now (a movie not drawn for longer than its length restarts from its first frame when it is drawn again). So a
    /// transformation actor's skin atlas starts with its first drawn frame — when the actor comes into view for its
    /// scene — not when the level was loaded (the remake started every movie at its upload, looping on the clock).
    /// Here "drawn" = a renderer using the texture was visible to a camera in the last frame (Renderer.isVisible; the
    /// presenter notes a mesh visual's users when it builds it, <see cref="NoteUsers"/>; others are found by a scan of
    /// the scene's renderers while a movie has no known user), or a RenderMesh batch reported it (<see cref="MarkDrawn"/>).
    /// **Not the original (labelled):** the clock is the presentation clock (unscaled frame time, at most 0.25 s a
    /// frame) rather than the CPU's time stamp counter; visibility is Unity's frustum culling per renderer (UE2 also
    /// rejects actors outside the visible zones/BSP leaves), so a movie can start a little earlier than in the original,
    /// never later while a user is on screen; frames are decoded on the main thread (256×256: about a millisecond).
    /// </summary>
    public static class MovieTextures
    {
        sealed class Entry
        {
            public BinkVideoDecoder Decoder;
            public Texture2D Texture;
            public byte[] Rgba;
            public string File;
            /// <summary>FBinkMovie::Play ran (the first draw); <see cref="Start"/> is its start on the clock.</summary>
            public bool Started;
            public double Start;
            /// <summary>Renderers found using the texture (a destroyed one is dropped when met).</summary>
            public readonly List<Renderer> Users = new List<Renderer>();
            /// <summary>Last <c>Time.frameCount</c> a RenderMesh batch with this texture was submitted.</summary>
            public int MarkedFrame = int.MinValue;
        }

        static readonly List<Entry> _live = new List<Entry>();
        static Driver _driver;
        static double _clock;
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly List<Material> _mats = new List<Material>();
        static float _scanTime = float.NegativeInfinity;
        static bool _scanSoon;

        /// <summary>False: play every live movie whether drawn or not (tests without renderers).</summary>
        public static bool OnlyDrawn = true;

        /// <summary>Movies playing now (tests).</summary>
        public static int LiveCount => _live.Count;

        /// <summary>The frame shown by the movie texture <paramref name="tex"/> (−1: not a movie; tests).</summary>
        public static int FrameOf(Texture2D tex)
        {
            foreach (var e in _live) if (e.Texture == tex) return e.Decoder.FrameIndex;
            return -1;
        }

        /// <summary>Has the movie of <paramref name="tex"/> started (been drawn)? (tests)</summary>
        public static bool StartedOf(Texture2D tex)
        {
            foreach (var e in _live) if (e.Texture == tex) return e.Started;
            return false;
        }

        /// <summary>The live movie textures (tests).</summary>
        public static IEnumerable<Texture2D> Textures()
        {
            foreach (var e in _live) if (e.Texture != null) yield return e.Texture;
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
                _scanSoon = true; // its users are being built now: look at the scene on the next frame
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

        /// <summary>A batch drawn with Graphics.RenderMesh uses <paramref name="tex"/> this frame (no renderer to ask).</summary>
        public static void MarkDrawn(Texture tex)
        {
            if (_live.Count == 0 || tex is null) return;
            foreach (var e in _live) if (e.Texture == tex) e.MarkedFrame = Time.frameCount;
        }

        /// <summary>The presenter built <paramref name="go"/> (a mesh visual): its renderers that use a movie texture
        /// become the movie's users at once (the scan would find them up to a second later).</summary>
        public static void NoteUsers(GameObject go)
        {
            if (_live.Count == 0 || go == null) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) NoteUser(r);
        }

        static void NoteUser(Renderer r)
        {
            if (r == null) return;
            r.GetSharedMaterials(_mats);
            for (int m = 0; m < _mats.Count; m++)
            {
                var mat = _mats[m];
                if (mat == null || !mat.HasTexture(MainTexId)) continue;
                var t = mat.GetTexture(MainTexId);
                if (t == null) continue;
                foreach (var e in _live)
                    if (e.Texture == t && !e.Users.Contains(r)) e.Users.Add(r);
            }
            _mats.Clear();
        }

        /// <summary>Advances the clock by <paramref name="dt"/> seconds; every live movie drawn in the last frame (all of
        /// them when <see cref="OnlyDrawn"/> is false) starts on its first draw and shows the frame due (looping, see the
        /// class notes); changed frames are uploaded.</summary>
        public static void TickAll(float dt)
        {
            _clock += dt;
            if (OnlyDrawn) ScanUsers();
            int frame = Time.frameCount;
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var e = _live[i];
                if (e.Texture == null) { _live.RemoveAt(i); continue; } // destroyed with its level's uploads
                if (OnlyDrawn && !Drawn(e, frame)) continue; // UMovieTexture::ConstantTimeTick runs only for drawn textures
                var f = e.Decoder.File;
                int want;
                if (!e.Started)
                {
                    // InitMovie → FBinkMovie::Play(loop): frame 1 (index 0), the start time taken now.
                    e.Started = true;
                    e.Start = _clock;
                    want = 0;
                }
                else
                {
                    double fps = f.FpsDen > 0 ? (double)f.FpsNum / f.FpsDen : 15.0;
                    want = (int)((_clock - e.Start) * fps);
                    if (want >= Math.Max(1, f.Frames)) { e.Start = _clock; want = 0; } // PreRender: back to frame 1, start = now
                }
                if (want == e.Decoder.FrameIndex) continue;
                try
                {
                    // Frames depend on the previous one: step forward (a restart decodes from frame 0).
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

        /// <summary>Test hook: when set, decides whether a movie texture was drawn (instead of its renderers/marks).</summary>
        public static Func<Texture2D, bool> DrawnOverride;

        /// <summary>Set by the session (HP3): true when no view has a line of sight to the renderer through the level's BSP —
        /// the stand-in for UE2's zone/leaf visibility (a user inside the frustum but behind a wall is not drawn there).</summary>
        public static Func<Renderer, bool> Occluded;

        static bool Drawn(Entry e, int frame)
        {
            if (DrawnOverride != null) return DrawnOverride(e.Texture);
            if (e.MarkedFrame >= frame - 1) return true; // this or the last frame's RenderMesh batches
            var users = e.Users;
            for (int k = users.Count - 1; k >= 0; k--)
            {
                var r = users[k];
                if (r == null) { users.RemoveAt(k); continue; }
                if (r.isVisible && (Occluded == null || !Occluded(r))) return true; // drawn by a camera in the last rendered frame
            }
            return false;
        }

        /// <summary>Users the presenter did not report (level geometry, held props): a scan of the scene's renderers after
        /// new movies were made, then once a second while a live movie has no known user.</summary>
        static void ScanUsers()
        {
            if (_live.Count == 0) return;
            bool need = _scanSoon;
            if (!need)
            {
                if (Time.unscaledTime - _scanTime < 1f) return;
                foreach (var e in _live) if (e.Users.Count == 0) { need = true; break; }
                if (!need) return;
            }
            _scanSoon = false;
            _scanTime = Time.unscaledTime;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None)) NoteUser(r);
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
