using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HPRemake.Content;
using HPRemake.Controls;
using Unreal.Formats.Levels;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UIElements;

namespace HPRemake.Browser
{
    /// <summary>
    /// The M1 asset browser (M1.md §2): a runtime UI Toolkit app (works in builds, keyboard/mouse and gamepad navigable)
    /// with tabs Textures, Audio, Meshes and Levels over <see cref="GameContentSource"/>. Created automatically when the
    /// Bootstrap scene starts without -tour (see <see cref="BrowserBoot"/>).
    /// </summary>
    public sealed class BrowserApp : MonoBehaviour
    {
        GameContentSource _src;
        BrowserInput _input;
        UIDocument _doc;
        VisualElement _root, _panel, _preview, _info;
        Label _status;
        Camera _cam;
        FlyCamera _fly;
        readonly List<Button> _tabButtons = new List<Button>();
        string _tab;

        // Level state
        LevelInstance _level;
        LightingController _lighting;
        string _classFilter = "";
        bool _labels;
        VisualElement _labelLayer;

        // Mesh viewer state
        GameObject _meshRoot;
        UnrealAnimator _meshAnim;
        Camera _meshCam;
        RenderTexture _meshRt;
        float _orbitYaw = 200, _orbitPitch = 10, _orbitDist = 3;
        Bounds _meshBounds;
        Slider _scrub;
        Label _meshInfo;

        // Audio state
        AudioSource _audio;
        AudioAsset _playing;
        bool _loopRegion = true;

        static readonly Vector3 MeshStage = new Vector3(0, -2000, 0);

        // Test/capture hooks (play-mode tests drive the browser and save composited screenshots).
        /// <summary>Render the 3D view and the UI into textures so <see cref="Capture"/> can save them (batch mode has no screen).</summary>
        public static bool CaptureMode;
        RenderTexture _uiRt, _camRt;
        ListView _list;
        List<AssetEntry> _shown;
        public string CurrentTab => _tab;
        public LevelInstance Level => _level;
        public LightingController Lighting => _lighting;
        public BrowserInput Input => _input;
        public FlyCamera Fly => _fly;
        public UnrealAnimator MeshAnimator => _meshAnim;
        public VisualElement Root => _root;
        public IReadOnlyList<Button> TabButtons => _tabButtons;
        public void SelectTab(string tab) => ShowTab(tab);
        public void Load(string map) => LoadLevel(map);

        /// <summary>Selects the first visible list entry whose key contains <paramref name="key"/> (as a click would).</summary>
        public bool SelectEntry(string key)
        {
            if (_list == null || _shown == null) return false;
            int i = _shown.FindIndex(e => e.Key.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
            if (i < 0) return false;
            _list.SetSelection(i);
            _list.ScrollToItem(i);
            return true;
        }

        /// <summary>Saves the last rendered frame (3D view with the UI composited on top) as PNG. CaptureMode only.</summary>
        public void Capture(string path)
        {
            if (_uiRt == null || _camRt == null) throw new InvalidOperationException("CaptureMode is off");
            var cam = ReadBack(_camRt, true);
            var ui = ReadBack(_uiRt, false);
            var a = cam.GetPixels32();
            var b = ui.GetPixels32();
            for (int i = 0; i < a.Length; i++)
            {
                int al = b[i].a;
                a[i].r = (byte)((b[i].r * al + a[i].r * (255 - al)) / 255);
                a[i].g = (byte)((b[i].g * al + a[i].g * (255 - al)) / 255);
                a[i].b = (byte)((b[i].b * al + a[i].b * (255 - al)) / 255);
                a[i].a = 255;
            }
            cam.SetPixels32(a);
            System.IO.File.WriteAllBytes(path, cam.EncodeToPNG());
            Destroy(cam);
            Destroy(ui);
        }

        static Texture2D ReadBack(RenderTexture rt, bool toSrgb)
        {
            var prev = RenderTexture.active;
            var tmp = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, tmp);
            RenderTexture.active = tmp;
            var t = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, false);
            t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(tmp);
            return t;
        }

        void Start()
        {
            _src = GameContentSource.Shared;
            _input = new BrowserInput();
            _input.Enable();
            SetupCamera();
            SetupEventSystem();
            SetupUi();
            if (_src == null)
            {
                _status.text = "HP1 data not found: pass -hp1 <folder> or set HPREMAKE_HP1.";
                return;
            }
            ShowTab("Levels");
        }

        void SetupCamera()
        {
            _cam = Camera.main;
            if (_cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                _cam = go.AddComponent<Camera>();
            }
            _cam.nearClipPlane = 0.04f;
            _cam.farClipPlane = 3000f;
            _cam.fieldOfView = HPRemake.Tour.TourRunner.VerticalFov; // FovAngle 90, horizontal at 4:3
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = Color.black;
            _fly = _cam.gameObject.GetComponent<FlyCamera>();
            if (_fly == null) _fly = _cam.gameObject.AddComponent<FlyCamera>();
            _fly.Input = _input;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None)) l.enabled = false; // the bootstrap scene's sun
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
        }

        void SetupEventSystem()
        {
            if (FindFirstObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            var module = es.AddComponent<InputSystemUIInputModule>();
            module.AssignDefaultActions();
        }

        // ----------------------------------------------------------------------------------------------------
        // UI skeleton

        void SetupUi()
        {
            var ps = UiPanels.Create();
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1600, 900);
            if (CaptureMode)
            {
                _uiRt = new RenderTexture(1600, 900, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "browser UI" };
                _camRt = new RenderTexture(1600, 900, 24, RenderTextureFormat.DefaultHDR) { name = "browser view" };
                ps.targetTexture = _uiRt;
                ps.clearColor = true;
                ps.colorClearValue = new Color(0, 0, 0, 0);
                _cam.targetTexture = _camRt;
            }
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = ps;
            _root = _doc.rootVisualElement;
            _root.style.flexDirection = FlexDirection.Column;
            _root.style.flexGrow = 1;

            var bar = Row();
            bar.style.backgroundColor = new Color(0.08f, 0.08f, 0.1f, 0.92f);
            bar.style.paddingLeft = 6;
            foreach (var t in new[] { "Textures", "Audio", "Meshes", "Levels" })
            {
                string tab = t;
                var b = new Button(() => ShowTab(tab)) { text = t, focusable = true };
                b.style.minWidth = 110;
                _tabButtons.Add(b);
                bar.Add(b);
            }
            _status = new Label("") { style = { unityTextAlign = TextAnchor.MiddleLeft, color = Color.white, marginLeft = 12, flexGrow = 1 } };
            bar.Add(_status);
            bar.Add(new Label("Tab/Start: hide UI  ·  L/Y: lighting  ·  G/Select: gizmos") { style = { color = new Color(0.7f, 0.7f, 0.75f), marginRight = 8, unityTextAlign = TextAnchor.MiddleRight } });
            _root.Add(bar);

            var body = Row();
            body.style.flexGrow = 1;
            body.style.flexShrink = 1;
            body.style.minHeight = 0;
            body.style.alignItems = Align.Stretch; // panels fill the height (Row() centres by default)
            _panel = new VisualElement { style = { width = 520, backgroundColor = new Color(0.1f, 0.1f, 0.12f, 0.9f), paddingLeft = 6, paddingRight = 6, paddingTop = 6,
                                                   overflow = Overflow.Hidden, flexShrink = 0 } };
            body.Add(_panel);
            var right = new VisualElement { style = { flexGrow = 1, flexDirection = FlexDirection.Column, minHeight = 0 } };
            _preview = new VisualElement { style = { flexGrow = 1, alignItems = Align.Center, justifyContent = Justify.Center } };
            _info = new ScrollView { style = { maxHeight = 300, backgroundColor = new Color(0.06f, 0.06f, 0.08f, 0.85f), paddingLeft = 8, paddingTop = 4 } };
            right.Add(_preview);
            right.Add(_info);
            body.Add(right);
            _root.Add(body);

            _labelLayer = new VisualElement { pickingMode = PickingMode.Ignore, style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } };
            _root.Add(_labelLayer);
        }

        static VisualElement Row() => new VisualElement { style = { flexDirection = FlexDirection.Row, alignItems = Align.Center } };

        static Label Text(string s, int size = 13) => new Label(s) { style = { color = Color.white, fontSize = size, whiteSpace = WhiteSpace.Normal } };

        void SetInfo(string text)
        {
            _info.Clear();
            _info.Add(Text(text, 12));
        }

        void ShowTab(string tab)
        {
            _tab = tab;
            StopAudio();
            if (tab != "Meshes") ClearMeshStage();
            _panel.Clear();
            _preview.Clear();
            _info.Clear();
            _labelLayer.Clear();
            foreach (var b in _tabButtons) b.style.backgroundColor = b.text == tab ? new Color(0.25f, 0.35f, 0.6f) : StyleKeyword.Null;
            bool levelView = tab == "Levels";
            if (_level != null) _level.gameObject.SetActive(levelView);
            _fly.InputEnabled = levelView;
            _preview.style.backgroundColor = levelView ? Color.clear : new Color(0.13f, 0.13f, 0.15f, 1f);
            switch (tab)
            {
                case "Textures": BuildTexturesTab(); break;
                case "Audio": BuildAudioTab(); break;
                case "Meshes": BuildMeshesTab(); break;
                default: BuildLevelsTab(); break;
            }
            _tabButtons.Find(b => b.text == tab)?.Focus();
            // The default runtime theme draws field labels dark grey; make them readable on the dark panels.
            _root.Query<Label>().ForEach(l =>
            {
                if (l.ClassListContains("unity-base-field__label") || l.ClassListContains("unity-toggle__text"))
                    l.style.color = new Color(0.85f, 0.87f, 0.92f);
            });
        }

        /// <summary>A filterable list of catalog entries; returns the ListView.</summary>
        ListView EntryList(IList<AssetEntry> all, Action<AssetEntry> onSelect, string hint)
        {
            var filter = new TextField { label = "Filter" };
            filter.tooltip = hint;
            _panel.Add(filter);
            var shown = new List<AssetEntry>(all);
            var count = Text($"{all.Count} entries", 11);
            var list = new ListView(shown, 18, () => new Label { style = { color = Color.white, fontSize = 12 } },
                (e, i) => ((Label)e).text = shown[i].Key + "  (" + shown[i].ClassName + ")")
            {
                selectionType = SelectionType.Single,
                style = { flexGrow = 1, flexShrink = 1, minHeight = 80 },
                focusable = true,
            };
            list.selectionChanged += sel => { foreach (var o in sel) { onSelect((AssetEntry)o); break; } };
            _list = list;
            _shown = shown;
            filter.RegisterValueChangedCallback(ev =>
            {
                string f = ev.newValue ?? "";
                shown.Clear();
                shown.AddRange(all.Where(a => f.Length == 0 || a.Key.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0));
                list.itemsSource = shown;
                list.Rebuild();
                count.text = $"{shown.Count} of {all.Count} entries";
            });
            _panel.Add(count);
            _panel.Add(list);
            return list;
        }

        // ----------------------------------------------------------------------------------------------------
        // Textures

        bool _indexedView;

        void BuildTexturesTab()
        {
            var all = _src.Catalog.Where(e => e.Kind == AssetKind.Texture || e.Kind == AssetKind.Font).ToList();
            var toggle = new Toggle("Indexed view (palette indices)") { value = _indexedView };
            _panel.Add(toggle);
            AssetEntry current = null;
            toggle.RegisterValueChangedCallback(ev => { _indexedView = ev.newValue; if (current != null) ShowTexture(current); });
            EntryList(all, e => { current = e; ShowTexture(e); }, "substring of Package.Group.Name");
            _status.text = $"{all.Count(e => e.Kind == AssetKind.Texture)} textures, {all.Count(e => e.Kind == AssetKind.Font)} fonts";
        }

        void ShowTexture(AssetEntry e)
        {
            _preview.Clear();
            try
            {
                if (e.Kind == AssetKind.Font) { ShowFont(e); return; }
                var a = _src.Textures.Get(e);
                var d = a.Data;
                var tex = _indexedView && a.IndexTexture != null ? (Texture)a.IndexTexture : a.Texture;
                _preview.Add(ImageOf(tex, d.Width, d.Height));
                if (a.PaletteTexture != null)
                {
                    var pal = new Image { image = a.PaletteTexture, scaleMode = ScaleMode.StretchToFill, style = { width = 512, height = 16, marginTop = 6 } };
                    _preview.Add(pal);
                }
                var sb = new StringBuilder();
                sb.AppendLine($"{d.Key}   {d.ClassName}   {d.Format} {d.Width}×{d.Height}, {d.MipsRgba.Length} mips{(d.HasComp ? $", CompMips {d.CompMips}" : "")}");
                sb.AppendLine($"palette {d.PalettePath ?? "-"}   bMasked {d.Masked}   DrawScale {d.DrawScale}   flags {PolyFlags.Describe(d.PolyFlags)}");
                if (d.Note != null) sb.AppendLine("Note: " + d.Note + (d.SourceTexture != null ? " (source " + d.SourceTexture + ")" : ""));
                if (d.Procedural != null)
                {
                    sb.AppendLine($"Procedural {d.Procedural.Kind}: source {d.Procedural.SourceTexturePath ?? "-"}, sparks {d.Procedural.Sparks?.Length ?? 0}, drops {d.Procedural.Drops?.Count ?? 0}");
                    foreach (var p in d.Procedural.Parameters) sb.AppendLine("  " + p);
                }
                SetInfo(sb.ToString());
            }
            catch (Exception ex) { SetInfo("Error: " + ex.Message); }
        }

        void ShowFont(AssetEntry e)
        {
            var f = _src.Fonts.Get(e);
            var sb = new StringBuilder();
            sb.AppendLine($"{e.Key}: {f.Description}");
            if (!f.Font.IsTrueType)
            {
                var sample = FontFactory.RenderText(f, "Harry Potter and the Philosopher's Stone 0123456789");
                if (sample != null) _preview.Add(ImageOf(sample, sample.width * 2, sample.height * 2));
                for (int i = 0; i < f.PageTextures.Length && i < 4; i++)
                    if (f.PageTextures[i] != null) _preview.Add(ImageOf(f.PageTextures[i].Texture, f.Pages[i].Width, f.Pages[i].Height));
            }
            SetInfo(sb.ToString());
        }

        /// <summary>Texture rows are stored top row first (UE1 V = row), so flip for display.</summary>
        static Image ImageOf(Texture t, int w, int h)
        {
            float s = Mathf.Min(1f, 600f / Mathf.Max(w, h));
            if (w < 128 && h < 128) s = 4;
            var img = new Image { image = t, scaleMode = ScaleMode.ScaleToFit, style = { width = w * s, height = h * s } };
            img.style.scale = new Scale(new Vector3(1, -1, 1));
            return img;
        }

        // ----------------------------------------------------------------------------------------------------
        // Audio

        void BuildAudioTab()
        {
            var all = _src.Catalog.Where(e => e.Kind == AssetKind.Sound || e.Kind == AssetKind.Music).ToList();
            var loop = new Toggle("Loop (loop region when the sound has one)") { value = _loopRegion };
            loop.RegisterValueChangedCallback(ev => _loopRegion = ev.newValue);
            _panel.Add(loop);
            var row = Row();
            row.Add(new Button(() => { if (_playing != null) Play(_playing); }) { text = "Play" });
            row.Add(new Button(StopAudio) { text = "Stop" });
            _panel.Add(row);
            EntryList(all, e =>
            {
                try
                {
                    var a = _src.Audio.Get(e);
                    var d = a.Data;
                    SetInfo($"{d.Key}   {(d.IsMusic ? "Music" : "Sound")}  format '{d.Format}' codec {d.Codec}\n" +
                            $"{d.Pcm.SampleRate} Hz × {d.Pcm.Channels} ch, {d.Pcm.Frames} frames\n" +
                            $"decoded {d.DecodedDuration:0.000} s, stored (engine) {d.StoredDuration:0.000} s, Δ {(d.DecodedDuration - d.StoredDuration) * 1000:0.0} ms\n" +
                            $"looping flag {d.Looping}, loop region {(d.Pcm.HasLoop ? $"{d.Pcm.LoopStart}..{d.Pcm.LoopEnd}" : "none")}");
                    Play(a);
                }
                catch (Exception ex) { SetInfo("Error: " + ex.Message); }
            }, "substring of Package.Group.Name");
            _status.text = $"{all.Count(e => e.Kind == AssetKind.Sound)} sounds, {all.Count(e => e.Kind == AssetKind.Music)} music tracks";
        }

        void Play(AudioAsset a)
        {
            _playing = a;
            _audio.clip = a.Clip;
            _audio.loop = _loopRegion && (a.Data.Looping || a.Data.IsMusic) && !a.Data.Pcm.HasLoop;
            _audio.Play();
        }

        void StopAudio()
        {
            if (_audio != null) _audio.Stop();
        }

        void UpdateAudio()
        {
            if (_playing == null || !_audio.isPlaying || !_loopRegion || !_playing.Data.Pcm.HasLoop) return;
            // AudioClip has no loop points: wrap the loop region by hand.
            if (_audio.timeSamples >= _playing.LoopEnd) _audio.timeSamples = _playing.LoopStart + (_audio.timeSamples - _playing.LoopEnd);
        }

        // ----------------------------------------------------------------------------------------------------
        // Meshes

        void BuildMeshesTab()
        {
            var all = _src.CatalogOf(AssetKind.Mesh).ToList();
            var seqs = new List<string>();
            var seqList = new ListView(seqs, 18, () => new Label { style = { color = Color.white, fontSize = 12 } }, (el, i) => ((Label)el).text = seqs[i])
            { style = { height = 220 }, selectionType = SelectionType.Single };
            seqList.selectionChanged += sel =>
            {
                if (_meshAnim == null) return;
                int i = seqList.selectedIndex;
                if (i >= 0) { _meshAnim.Play(i); UpdateMeshInfo(); }
            };
            EntryList(all, e =>
            {
                LoadMesh(e.Package + "." + e.Path);
                seqs.Clear();
                if (_meshAnim != null)
                    for (int i = 0; i < _meshAnim.Asset.SequenceCount; i++)
                    {
                        var s = _meshAnim.Asset.Sequence(i);
                        seqs.Add($"{s.Name}  [{s.Group}] {s.NumFrames}f @{s.Rate}" + (s.Notifys.Count > 0 ? $"  notifies {s.Notifys.Count}" : ""));
                    }
                seqList.Rebuild();
            }, "substring of Package.MeshName");
            _panel.Add(Text("Sequences", 12));
            _panel.Add(seqList);
            var row = Row();
            row.Add(new Button(() => { if (_meshAnim != null) _meshAnim.Playing = !_meshAnim.Playing; }) { text = "Play/Pause" });
            row.Add(new Button(() => { if (_meshAnim != null) { _meshAnim.Sequence = -1; _meshAnim.Playing = false; _meshAnim.Apply(); UpdateMeshInfo(); } }) { text = "Bind pose" });
            _panel.Add(row);
            _scrub = new Slider("Time", 0, 1) { style = { flexGrow = 1 } };
            _scrub.RegisterValueChangedCallback(ev =>
            {
                if (_meshAnim == null || _meshAnim.Playing) return;
                _meshAnim.Time = ev.newValue * _meshAnim.Length;
                _meshAnim.Apply();
            });
            _panel.Add(_scrub);
            var rate = new Slider("Rate", 0, 3) { value = 1 };
            rate.RegisterValueChangedCallback(ev => { if (_meshAnim != null) _meshAnim.Rate = ev.newValue; });
            _panel.Add(rate);
            _meshInfo = Text("", 12);
            _panel.Add(_meshInfo);

            _meshRt = new RenderTexture(1024, 1024, 24, RenderTextureFormat.DefaultHDR) { name = "mesh preview" };
            var img = new Image { image = _meshRt, style = { width = 760, height = 760 } };
            img.RegisterCallback<PointerMoveEvent>(ev =>
            {
                if ((ev.pressedButtons & 1) != 0) { _orbitYaw += ev.deltaPosition.x * 0.4f; _orbitPitch = Mathf.Clamp(_orbitPitch + ev.deltaPosition.y * 0.4f, -80, 80); }
            });
            img.RegisterCallback<WheelEvent>(ev => _orbitDist = Mathf.Clamp(_orbitDist * (1 + ev.delta.y * 0.05f), 0.2f, 50f));
            _preview.Add(img);
            _status.text = $"{all.Count} meshes";
        }

        void LoadMesh(string path)
        {
            ClearMeshStage();
            try
            {
                var asset = _src.Meshes.Get(path);
                if (asset == null) { SetInfo("not found " + path); return; }
                _meshRoot = new GameObject("Mesh preview " + path);
                _meshRoot.transform.position = MeshStage;
                var mats = LevelBuilder.BuildMeshMaterials(_src, asset, null, null, 0);
                _meshAnim = MeshFactory.Instantiate(asset, mats, _meshRoot.transform, 1f);
                if (asset.SequenceCount > 0) _meshAnim.Play(0);
                _meshBounds = new Bounds(MeshStage, Vector3.zero);
                foreach (var r in _meshRoot.GetComponentsInChildren<Renderer>()) _meshBounds.Encapsulate(r.bounds);
                _orbitDist = Mathf.Max(0.5f, _meshBounds.extents.magnitude * 2.6f);
                if (_meshCam == null)
                {
                    var go = new GameObject("Mesh preview camera");
                    _meshCam = go.AddComponent<Camera>();
                    _meshCam.clearFlags = CameraClearFlags.SolidColor;
                    _meshCam.backgroundColor = new Color(0.25f, 0.27f, 0.3f);
                    _meshCam.fieldOfView = 40;
                    _meshCam.nearClipPlane = 0.02f;
                    _meshCam.farClipPlane = 200f;
                }
                _meshCam.targetTexture = _meshRt;
                _meshCam.enabled = true;
                var d = asset.Data;
                SetInfo($"{path}: {(d.IsSkeletal ? "SkeletalMesh" : "LodMesh")}, {d.Lod.Wedges.Length} wedges, {d.Lod.Faces.Length} faces, " +
                        $"{d.Lod.Materials.Length} materials, textures {string.Join(", ", d.Lod.Textures.Select(t => t ?? "None"))}\n" +
                        (d.IsSkeletal ? $"{d.Skeletal.RefSkeleton.Length} bones, {d.Skeletal.Points.Length} points; animation {d.AnimationPath ?? "-"} ({d.AnimationLink}), " +
                                        $"unmatched bones {d.Evaluator?.UnmatchedBones.Count ?? 0}\n" : $"{d.Lod.AnimFrames} frames × {d.Lod.FrameVerts} verts\n") +
                        $"Scale {d.Lod.Scale}  Origin {d.Lod.Origin}  RotOrigin {d.Lod.RotOrigin}");
                UpdateMeshInfo();
            }
            catch (Exception ex) { SetInfo("Error: " + ex); }
        }

        void UpdateMeshInfo()
        {
            if (_meshAnim == null || _meshInfo == null) return;
            var n = _meshAnim.Notifies;
            _meshInfo.text = $"{_meshAnim.SequenceName ?? "bind pose"}  t={_meshAnim.Time:0.00}/{_meshAnim.Length:0.00}s" +
                             (n.Count > 0 ? "\nnotifies: " + string.Join(", ", n.Select(x => $"{x.Time:0.00}→{x.Function}")) : "");
        }

        void UpdateMeshViewer()
        {
            if (_meshCam == null || _meshRoot == null) return;
            var stick = _input.StickLook.ReadValue<Vector2>();
            _orbitYaw += stick.x * 120 * Time.unscaledDeltaTime;
            _orbitPitch = Mathf.Clamp(_orbitPitch - stick.y * 90 * Time.unscaledDeltaTime, -80, 80);
            var rot = Quaternion.Euler(_orbitPitch, _orbitYaw, 0);
            _meshCam.transform.SetPositionAndRotation(_meshBounds.center - rot * Vector3.forward * _orbitDist, rot);
            if (_scrub != null && _meshAnim != null && _meshAnim.Playing && _meshAnim.Length > 0) _scrub.SetValueWithoutNotify(_meshAnim.Time / _meshAnim.Length);
            UpdateMeshInfo();
        }

        void ClearMeshStage()
        {
            if (_meshRoot != null) Destroy(_meshRoot);
            _meshRoot = null;
            _meshAnim = null;
            if (_meshCam != null) _meshCam.enabled = false;
        }

        // ----------------------------------------------------------------------------------------------------
        // Levels

        void BuildLevelsTab()
        {
            _preview.style.backgroundColor = Color.clear;
            var maps = _src.CatalogOf(AssetKind.Map).OrderBy(e => e.Package, StringComparer.OrdinalIgnoreCase).ToList();
            var list = EntryList(maps, e => LoadLevel(e.Package), "map name");
            list.style.maxHeight = 260;

            var modes = new List<string>(Enum.GetNames(typeof(LightingMode)));
            var lighting = new DropdownField("Lighting", modes, _lighting != null ? (int)_lighting.Mode : (int)LightingMode.Faithful);
            lighting.RegisterValueChangedCallback(ev => { if (_lighting != null) _lighting.SetMode((LightingMode)Enum.Parse(typeof(LightingMode), ev.newValue)); UpdateLevelStatus(); });
            _panel.Add(lighting);
            var shadows = new Toggle("Shadows (modern)") { value = _lighting != null && _lighting.Shadows };
            shadows.RegisterValueChangedCallback(ev => _lighting?.SetShadows(ev.newValue));
            _panel.Add(shadows);
            var filtering = new DropdownField("Filtering", new List<string>(Enum.GetNames(typeof(TextureFiltering))), (int)_src.Textures.Filtering);
            filtering.RegisterValueChangedCallback(ev => _src.Textures.Filtering = (TextureFiltering)Enum.Parse(typeof(TextureFiltering), ev.newValue));
            _panel.Add(filtering);
            var masking = new DropdownField("Index-0 masking", new List<string>(Enum.GetNames(typeof(MaskingRule))), (int)MaterialLibrary.Masking);
            masking.tooltip = "PerPolygon: see-through per drawn polygon (SoftDrv, default). D3D: opaque unless texture/BSP-masked (D3DDrv on Windows 11). Reload the map to apply.";
            masking.RegisterValueChangedCallback(ev => MaterialLibrary.Masking = (MaskingRule)Enum.Parse(typeof(MaskingRule), ev.newValue));
            _panel.Add(masking);
            var gizmos = new Toggle("Light/marker gizmos") { value = _level != null && _level.GizmosVisible };
            gizmos.RegisterValueChangedCallback(ev => { if (_level != null) _level.GizmosVisible = ev.newValue; });
            _panel.Add(gizmos);
            var labels = new Toggle("Actor labels") { value = _labels };
            labels.RegisterValueChangedCallback(ev => _labels = ev.newValue);
            _panel.Add(labels);
            var filter = new TextField("Class filter") { value = _classFilter };
            filter.tooltip = "show only actors whose class chain contains this text (empty = all)";
            filter.RegisterValueChangedCallback(ev => { _classFilter = ev.newValue ?? ""; ApplyClassFilter(); });
            _panel.Add(filter);
            var row = Row();
            row.Add(new Button(() => GoToStart()) { text = "Player start" });
            row.Add(new Button(ShowCutscenes) { text = "Cutscene text" });
            _panel.Add(row);
            UpdateLevelStatus();
        }

        void LoadLevel(string map)
        {
            try
            {
                if (_level != null) { Destroy(_level.gameObject); _level = null; _src.ClearUnityObjects(); }
                _level = LevelBuilder.Build(_src, map);
                _lighting = LightingController.Attach(_level, _lighting != null ? _lighting.Mode : LightingMode.Faithful);
                SkyZoneRig.Attach(_cam, _level);
                GoToStart();
                ApplyClassFilter();
                UpdateLevelStatus();
                var s = _level.Stats;
                SetInfo($"{map}: {s.LoadMs:0} ms (parse {s.ParseMs:0}, decode {s.DecodeMs:0}, build {s.BuildMs:0})\n" +
                        $"BSP {s.BspPolygons} polygons / {s.BspTriangles} triangles in {s.BspBatches} zone×material batches, {s.Zones} zones; " +
                        $"actors {s.Actors} ({s.ActorSlots} slots, {s.DuplicateSlots} repeated), meshes {s.MeshActors}, sprites {s.SpriteActors}, " +
                        $"movers {s.Movers}, lights {s.Lights}, sky zone {s.SkyZone ?? "none"}\n" +
                        (s.Problems.Count > 0 ? "Problems:\n  " + string.Join("\n  ", s.Problems.Take(30)) : "no problems"));
            }
            catch (Exception ex) { SetInfo("Error: " + ex); }
        }

        void GoToStart()
        {
            if (_level == null) return;
            // Third-person view of the player start (the tour's "behind" preset): the camera at the eyes would sit
            // inside the player's mesh.
            var rot = HPRemake.Content.UnrealSpace.ToUnity(-2185, _level.StartRotation.Yaw, 0);
            var pos = _level.StartPosition - rot * Vector3.forward * (160 * HPRemake.Content.UnrealSpace.UnitScale) + Vector3.up * (40 * HPRemake.Content.UnrealSpace.UnitScale);
            _fly.Teleport(pos, rot);
        }

        void ApplyClassFilter()
        {
            if (_level == null) return;
            foreach (var a in _level.Actors)
            {
                bool show = _classFilter.Length == 0 || (a.ClassChain ?? "").IndexOf(_classFilter, StringComparison.OrdinalIgnoreCase) >= 0;
                foreach (var r in a.GetComponentsInChildren<Renderer>(true)) r.enabled = show;
            }
        }

        void ShowCutscenes()
        {
            if (_level == null) return;
            var sb = new StringBuilder();
            foreach (var cs in CutScenes.Extract(_level.Map))
            {
                sb.AppendLine($"== {cs.ActorName} ({cs.ClassName}) tag {cs.Tag}");
                foreach (var l in cs.Lines) sb.AppendLine($"  {l.Property}[{l.Index}] {l.Text}");
            }
            SetInfo(sb.Length > 0 ? sb.ToString() : "no CutScene actors");
        }

        void UpdateLevelStatus()
        {
            if (_level == null) { _status.text = "Levels: pick a map"; return; }
            var (p, y, r) = HPRemake.Content.UnrealSpace.ToRotator(_cam.transform.rotation);
            var u = HPRemake.Content.UnrealSpace.ToUnreal(_cam.transform.position);
            _status.text = $"{_level.MapName}  ·  {_lighting?.Label(_lighting.Mode)}  ·  camera ({u.X:0}, {u.Y:0}, {u.Z:0}) rot ({p}, {y}, {r})";
        }

        void UpdateLabels()
        {
            _labelLayer.Clear();
            if (!_labels || _level == null || _tab != "Levels") return;
            var camPos = _cam.transform.position;
            int n = 0;
            foreach (var a in _level.Actors.OrderBy(v => (v.transform.position - camPos).sqrMagnitude))
            {
                if (n >= 40) break;
                if (_classFilter.Length > 0 && (a.ClassChain ?? "").IndexOf(_classFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var sp = _cam.WorldToViewportPoint(a.transform.position);
                if (sp.z <= 0 || sp.x < 0 || sp.x > 1 || sp.y < 0 || sp.y > 1) continue;
                var l = new Label(a.ActorName + (a.SlotCount > 1 ? $" ×{a.SlotCount}" : "")) { pickingMode = PickingMode.Ignore };
                l.style.position = Position.Absolute;
                l.style.left = Length.Percent(sp.x * 100);
                l.style.top = Length.Percent((1 - sp.y) * 100);
                l.style.color = a.Hidden ? new Color(0.6f, 0.8f, 1f) : Color.yellow;
                l.style.fontSize = 11;
                _labelLayer.Add(l);
                n++;
            }
        }

        // ----------------------------------------------------------------------------------------------------

        void Update()
        {
            if (_input == null) return;
            if (_input.ToggleUi.WasPressedThisFrame()) _panel.parent.style.display = _panel.parent.style.display == DisplayStyle.None ? DisplayStyle.Flex : DisplayStyle.None;
            if (_input.CycleLighting.WasPressedThisFrame() && _lighting != null)
            {
                var modes = _lighting.AvailableModes().ToList();
                int i = modes.IndexOf(_lighting.Mode);
                _lighting.SetMode(modes[(i + 1) % modes.Count]);
            }
            if (_input.ToggleGizmos.WasPressedThisFrame() && _level != null) _level.GizmosVisible = !_level.GizmosVisible;
            // While a text field has focus the keyboard belongs to the UI.
            var focused = _doc != null ? _doc.rootVisualElement.focusController?.focusedElement : null;
            _fly.InputEnabled = _tab == "Levels" && !(focused is TextField);
            UpdateAudio();
            if (_tab == "Meshes") UpdateMeshViewer();
            if (_tab == "Levels") { UpdateLevelStatus(); UpdateLabels(); }
        }

        void OnDestroy()
        {
            _input?.Disable();
            if (_meshRt != null) _meshRt.Release();
            if (_uiRt != null) _uiRt.Release();
            if (_camRt != null) _camRt.Release();
        }
    }

    /// <summary>Starts the browser (or the tour with -tour) when a player or play mode starts.</summary>
    public static class BrowserBoot
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (UnityEngine.Object.FindFirstObjectByType<BrowserApp>() != null) return;
            // Not inside the Unity Test Framework's play-mode scene.
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.StartsWith("InitTestScene")) return;
            // The M2 game shell (HPRemake.Game.GameApp) owns the session when started with -game/-host/-join/-local.
            var args = Environment.GetCommandLineArgs();
            // Same rule as HPRemake.Game.GameApp.HasGameArgs (no assembly reference between the two): a standalone player
            // without -browser/-tour*/-sweep opens the game.
            bool Has(string n) => args.Any(a => a.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (Has("-game") || Has("-host") || Has("-join") || Has("-local")) return;
            if (!Application.isEditor && !Has("-browser") && !Has("-sweep") && !args.Any(a => a.StartsWith("-tour", StringComparison.OrdinalIgnoreCase))) return;
            var tour = HPRemake.Tour.TourOptions.FromCommandLine();
            if (tour != null)
            {
                int fails = HPRemake.Tour.TourRunner.Run(tour);
                Application.Quit(fails == 0 ? 0 : 2);
                return;
            }
            if (Environment.GetCommandLineArgs().Contains("-sweep"))
            {
                int fails = HPRemake.Tour.AssetSweep.Run().TotalFailed;
                Application.Quit(fails == 0 ? 0 : 2);
                return;
            }
            new GameObject("HP Remake Browser").AddComponent<BrowserApp>();
        }
    }
}
