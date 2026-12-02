using System;
using HP.Game.HP1.FrontEnd;
using HPRemake.Content;
using HPRemake.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using Canvas = HP.Game.HP1.Engine.Canvas;

namespace HPRemake.Game
{
    /// <summary>
    /// The original's loading parchment (HPMenu.HPConsole.DrawLevelInfo, drawn by UGameEngine::LoadMap on a cleared
    /// viewport before a map loads and left on screen until it runs): the whole window, above the HUD and the book.
    /// Shown while the session's <see cref="GameSession.LevelInfoTravel"/> is set (level changes) or while the book
    /// starts a game (<see cref="Show"/>: new game, load, level select). The canvas is 480 units high and as wide as the
    /// window's aspect (FrameX/FrameY of the original: the six tiles are scaled to the frame, as on any HP1 resolution).
    /// </summary>
    public sealed class LevelInfoScreen : MonoBehaviour
    {
        public GameApp App;
        public VisualElement Overlay { get; private set; }
        public CanvasView View { get; private set; }
        /// <summary>The map drawn now (null = hidden).</summary>
        public string Shown { get; private set; }
        /// <summary>Parchments shown in this run (map names), tests.</summary>
        public readonly System.Collections.Generic.List<string> Log = new System.Collections.Generic.List<string>();

        string _manual;
        int _drawnWidth;
        bool _drawnHub;

        static GameContentSource Src => GameContentSource.Shared;

        public static LevelInfoScreen Create(GameApp app, GameUi ui)
        {
            var go = new GameObject("HP1 level info (loading parchment)");
            go.transform.SetParent(app.transform, false);
            var s = go.AddComponent<LevelInfoScreen>();
            s.App = app;
            s.Overlay = new VisualElement { name = "levelinfo-overlay", pickingMode = PickingMode.Ignore,
                                            style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0, backgroundColor = Color.black, display = DisplayStyle.None } };
            s.View = new CanvasView { name = "levelinfo-canvas", Content = Src, style = { position = Position.Absolute, left = 0, top = 0, right = 0, bottom = 0 } };
            s.Overlay.Add(s.View);
            ui.AddBelowMenu(s.Overlay); // after the book: drawn over it
            return s;
        }

        /// <summary>Shows the parchment of <paramref name="map"/> until <see cref="Hide"/> (the book's level start).</summary>
        public void Show(string map) { _manual = map; Refresh(); }

        public void Hide() { _manual = null; Refresh(); }

        void LateUpdate() => Refresh();

        void Refresh()
        {
            string map = _manual ?? App?.Session?.LevelInfoTravel;
            if (map == null)
            {
                if (Shown != null) { Shown = null; Overlay.style.display = DisplayStyle.None; }
                return;
            }
            // HPConsole.bInHubFlow (FESlotPage/FELoadPage set it; level select: its travel-items flag). Sessions started
            // without the book (developer level choice) count as outside the hub flow.
            bool hub = App != null && (App.BookGame || _manual != null) && App.Book?.Console != null && App.Book.Console.bInHubFlow;
            float w = Overlay.parent != null ? Overlay.parent.layout.width : Screen.width;
            float h = Overlay.parent != null ? Overlay.parent.layout.height : Screen.height;
            if (float.IsNaN(w) || w <= 0 || float.IsNaN(h) || h <= 0) { w = Screen.width; h = Screen.height; }
            int sizeY = 480, sizeX = Mathf.Max(1, Mathf.RoundToInt(sizeY * w / Mathf.Max(1f, h)));
            if (map != Shown || sizeX != _drawnWidth || hub != _drawnHub)
            {
                if (map != Shown) Log.Add(map);
                Shown = map; _drawnWidth = sizeX; _drawnHub = hub;
                View.Frame = Draw(map, hub, sizeX, sizeY);
                View.Refresh();
            }
            Overlay.style.display = DisplayStyle.Flex;
        }

        /// <summary>The parchment of a map on a canvas of <paramref name="sizeX"/> × <paramref name="sizeY"/> (HPConsole.DrawLevelInfo).</summary>
        public static CanvasFrame Draw(string map, bool inHubFlow, int sizeX, int sizeY)
        {
            var backend = new HudBackend { Content = Src != null ? new CanvasContent(Src) : null, Game = Src?.Game };
            backend.Frame.SizeX = sizeX;
            backend.Frame.SizeY = sizeY;
            var c = new Canvas(backend, sizeX, sizeY);
            try { HPConsole.DrawLevelInfo(c, map, inHubFlow); }
            catch (Exception ex) { Debug.LogWarning("[LevelInfo] " + ex.Message); }
            return backend.Frame;
        }
    }
}
