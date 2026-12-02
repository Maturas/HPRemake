using System;
using System.Collections.Generic;
using HP.Game.HP1.Engine;
using HP.Sim;
using Unreal.Formats.Core;

namespace HPRemake.Simulation
{
    /// <summary>
    /// The Unity side's <see cref="ICanvasBackend"/> for HP.Game.HP1's Engine.Canvas port: records every primitive into a
    /// <see cref="CanvasFrame"/> (<see cref="CanvasRecorder"/>) that the presentation draws; font glyphs and texture sizes
    /// come from <see cref="ICanvasContent"/> (the game's own fonts, so layout is identical on every machine); Localize
    /// reads the game's localisation files; HUD sounds go to <see cref="PlaySound"/>.
    /// </summary>
    public sealed class HudBackend : ICanvasBackend
    {
        public CanvasFrame Frame = new CanvasFrame();
        public ICanvasContent Content;
        public GameData Game;
        /// <summary>HUD sound (sound path, volume) → presentation audio.</summary>
        public Action<string, float> PlaySound;

        readonly Dictionary<string, IniFile> _ini = new Dictionary<string, IniFile>(StringComparer.OrdinalIgnoreCase);

        public bool GetTextureSize(ObjRef texture, out int uSize, out int vSize)
        {
            uSize = vSize = 0;
            return Content != null && Content.TextureInfo(texture.Path, out uSize, out vSize, out _);
        }

        public bool GetGlyphSize(ObjRef font, char c, out int width, out int height) =>
            CanvasRecorder.GlyphSize(Content?.Font(font.Path), c, out width, out height);

        public void DrawTile(ObjRef texture, float x, float y, float xl, float yl, float u, float v, float ul, float vl, in CanvasDrawState state)
        {
            bool masked = false;
            Content?.TextureInfo(texture.Path, out _, out _, out masked);
            uint flags = CanvasRecorder.TileFlags(state.Style, state.bNoSmooth, masked);
            // HPBase.baseWarning.Draw (the catch / bump / help popups) sets Alpha 0.5 and bTransparent on the shared
            // leftPanel texture before tiling it; the original's D3D frames show an OPAQUE black box (pixels 0,0,0 over the
            // sky in the Lev2_Quid1 "catch the Snitch" capture, work/tour/m4_10/Lev2_Quid1_1p/compare_q_quid1_win_02_t4625.png).
            // The port marks that tile STY_Translucent (additive: black adds nothing and the box vanished); it is drawn
            // with the normal style here, as the captures show (texture Alpha/bTransparent not modelled).
            if (state.Style == CanvasRecorder.STY_Translucent && string.Equals(texture.Path, "HPBase.Icons.leftPanel", StringComparison.OrdinalIgnoreCase))
                flags &= ~CanvasRecorder.PF_Translucent;
            CanvasRecorder.Tile(Frame, texture.Path, x, y, xl, yl, u, v, ul, vl, state.DrawColor.R, state.DrawColor.G, state.DrawColor.B, flags);
        }

        public void DrawText(ObjRef font, string text, float x, float y, float spaceX, in CanvasDrawState state) =>
            CanvasRecorder.Text(Frame, Content?.Font(font.Path), text, x, y, spaceX, state.DrawColor.R, state.DrawColor.G, state.DrawColor.B,
                                CanvasRecorder.TextFlags(state.Style));

        /// <summary>Core.Object.Localize: [section] key= of &lt;package&gt;.&lt;language&gt; (then .int), as the engine reads it.</summary>
        public string Localize(string section, string key, string package)
        {
            if (Game == null || string.IsNullOrEmpty(package)) return "";
            if (!_ini.TryGetValue(package, out var ini))
            {
                string file = Game.LocalisationFile(package);
                ini = file != null ? new IniFile(file) : null;
                _ini[package] = ini;
            }
            return ini?.Get(section, key) ?? $"<?{Language}?{package}.{section}.{key}?>";
        }

        /// <summary>Core.Object.GetLanguage(): the configured language (HP1 Default.ini Language=eng).</summary>
        public string Language => Game?.Language ?? "int";

        public void PlayHudSound(ObjRef sound, float volume) => PlaySound?.Invoke(sound.Path, volume);
    }
}
