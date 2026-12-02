using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// The PanelSettings asset the runtime copies (HPRemake.Content.UiPanels): as an asset it gets the text
    /// generator's ICU data from the editor, which a runtime-created PanelSettings lacks in a Unity 6.5 player.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.UiSetup.EnsurePanelSettings -quit
    /// </summary>
    public static class UiSetup
    {
        public const string AssetPath = "Assets/HPRemake/Runtime/Browser/Resources/HPRemake/PanelSettings.asset";

        [MenuItem("HP Remake/Create UI panel settings asset")]
        public static void EnsurePanelSettings()
        {
            var ps = AssetDatabase.LoadAssetAtPath<PanelSettings>(AssetPath);
            if (ps == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(ps, AssetPath);
            }
            ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/HPRemake/Runtime/Browser/Resources/HPRemake/BrowserTheme.tss");
            EditorUtility.SetDirty(ps);
            AssetDatabase.SaveAssets();
            Debug.Log($"[UiSetup] {AssetPath} (theme {(ps.themeStyleSheet != null ? ps.themeStyleSheet.name : "none")})");
        }
    }
}
