using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.Content
{
    /// <summary>
    /// PanelSettings for the UI Toolkit screens (game UI, browser). Unity 6.5 shapes text with the Advanced Text
    /// Generator, whose ICU data the editor assigns to PanelSettings **assets** only; a PanelSettings created with
    /// ScriptableObject.CreateInstance in a player has none ("ICU Data not available", NullReferenceException in
    /// UITKTextHandle.ShapeText, no text). So the panels are copies of an asset the editor made
    /// (Resources/HPRemake/PanelSettings, created by HPRemake.EditorTools.UiSetup.EnsurePanelSettings — the player
    /// build runs it); CreateInstance stays as the fallback for the editor without the asset.
    /// </summary>
    public static class UiPanels
    {
        public const string ResourcePath = "HPRemake/PanelSettings";

        public static PanelSettings Create()
        {
            var asset = Resources.Load<PanelSettings>(ResourcePath);
            var ps = asset != null ? Object.Instantiate(asset) : ScriptableObject.CreateInstance<PanelSettings>();
            ps.name = "HP Remake panel";
            if (ps.themeStyleSheet == null) ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("HPRemake/BrowserTheme");
            return ps;
        }
    }
}
