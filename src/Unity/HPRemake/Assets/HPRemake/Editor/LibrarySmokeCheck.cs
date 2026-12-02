using System.IO;
using UnityEditor;
using UnityEngine;
using Unreal.Formats.Core;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// Batch-mode check that the engine-free library compiles and runs inside Unity:
    /// Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.LibrarySmokeCheck.Run -quit
    /// Opens HP1's HarryPotter.u through Unreal.Formats if the data is present.
    /// </summary>
    public static class LibrarySmokeCheck
    {
        [MenuItem("HP Remake/Library Smoke Check")]
        public static void Run()
        {
            string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            string hp1 = Path.Combine(repo, "HP1");
            if (!Directory.Exists(hp1))
            {
                Debug.Log("[LibrarySmokeCheck] HP1 data not present; library compiled OK");
                return;
            }
            var game = new GameData(GameId.HP1, hp1);
            var pkg = game.Packages.Get("HarryPotter");
            Debug.Log($"[LibrarySmokeCheck] {pkg} names={pkg.Names.Count} imports={pkg.Imports.Count} exports={pkg.Exports.Count}");
        }
    }
}
