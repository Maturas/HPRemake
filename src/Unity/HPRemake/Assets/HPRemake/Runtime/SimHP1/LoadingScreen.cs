using System;
using HP.Game.HP1.Engine;
using HP.Sim;
using Unreal.Formats.Core;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The original's loading picture between levels (M4.0 §3 level-flow presentation). UGameEngine::Browse sets
    /// LevelInfo.LevelAction = LEVACT_Loading and paints one more frame of the old level before it loads the new one;
    /// the console draws the action message over it: HPBase.baseConsole.DrawLevelAction → BigMessage =
    /// Engine.Console.LoadingMessage (Engine.int "LOADING"), Style 1, font LocalBigFont (HPMenu.HPConsole for ENG/INT/POL:
    /// HPBase.HugeInkFont; LocalMedFont = BigInkFont when the text is wider than SizeX − 32), placed by
    /// Engine.Console.PrintActionMessage at FrameX/2 − XL/2, FrameY/2 − YL/2. So: the last frame stays on screen with
    /// "LOADING" centred, while the next level is built.
    /// </summary>
    public static class LoadingScreen
    {
        public const string BigFont = "HPBase.HugeInkFont", MedFont = "HPBase.BigInkFont";

        /// <summary>Engine.Console.LoadingMessage in the game's language (fallback "LOADING").</summary>
        public static string Message(GameData game)
        {
            var b = new HudBackend { Game = game };
            string s = null;
            try { s = b.Localize("Console", "LoadingMessage", "Engine"); } catch (Exception) { }
            return string.IsNullOrEmpty(s) || s.StartsWith("<", StringComparison.Ordinal) ? "LOADING" : s;
        }

        /// <summary>Draws the loading message on a canvas of <paramref name="sizeX"/> × <paramref name="sizeY"/>.</summary>
        public static CanvasFrame Draw(ICanvasContent content, GameData game, int sizeX, int sizeY, string text = null)
        {
            var backend = new HudBackend { Content = content, Game = game };
            backend.Frame.SizeX = sizeX;
            backend.Frame.SizeY = sizeY;
            var c = new Canvas(backend, sizeX, sizeY);
            text ??= Message(game);
            c.Style = 1;
            float xl = 0, yl = 0;
            c.Font = new ObjRef(BigFont);
            c.TextSize(text, ref xl, ref yl);
            if (xl > c.SizeX - 32) { c.Font = new ObjRef(MedFont); }
            // Engine.Console.PrintActionMessage
            c.bCenter = false;
            c.StrLen(text, ref xl, ref yl);
            c.SetPos(sizeX / 2f - xl / 2f, sizeY / 2f - yl / 2f);
            c.DrawText(text, false);
            return backend.Frame;
        }
    }
}
