using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// M3 batch entry point:
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.M3Batch.BuildPlayer -quit
    ///     [-buildBackend il2cpp|mono]  (default il2cpp: owner's decision 2026-11-13, M4.11; mono only for comparisons)
    ///     [-buildOut work\build\m3_mono] (default work\build\m3)
    ///     [-il2cppConfig master|release] (default master: link-time optimisation, PERF round 3; release builds faster)
    ///     non-development Windows player (release script code) at work\build\m3\HPRemake.exe for the online-client test
    ///     (host + client side by side, always windowed and silent: -mute -screen-fullscreen 0 -screen-width 960 -screen-height 540).
    /// The release player uses IL2CPP (Master C++ configuration since PERF round 3); this needs the MSVC C++ build tools (VS 2022
    /// "Desktop development with C++": MSVC v143 x64/x86 + a Windows 10/11 SDK). A mono build switches the project setting
    /// for the build only and restores IL2CPP afterwards, so ProjectSettings keeps IL2CPP.
    /// </summary>
    public static class M3Batch
    {
        /// <summary>Copies the launcher art (images only, sub-folders included) into the build's LauncherArt folder.</summary>
        static int CopyArt(string from, string to)
        {
            int n = 0;
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".png" && ext != ".svg" && ext != ".jpg") continue;   // .jpg: the box covers (U14, covers\)
                string dst = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(f, dst, true);
                n++;
            }
            return n;
        }

        [MenuItem("HP Remake/M3 Build Windows player (release)")]
        public static void BuildPlayer()
        {
            UiSetup.EnsurePanelSettings();
            string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) { for (int i = 0; i + 1 < args.Length; i++) if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1]; return null; }
            bool mono = string.Equals(Arg("-buildBackend"), "mono", StringComparison.OrdinalIgnoreCase);
            string outDir = Arg("-buildOut");
            outDir = outDir == null ? Path.Combine(repo, "work", "build", "m3") : Path.GetFullPath(Path.IsPathRooted(outDir) ? outDir : Path.Combine(repo, outDir));
            Directory.CreateDirectory(outDir);
            // A build folder made with the other backend is refused by Unity ("previously built with Mono2x"): remove the
            // player's generated files (the folder's own extras, e.g. "Play HP Remake.bat", stay).
            bool otherBackend = mono ? File.Exists(Path.Combine(outDir, "GameAssembly.dll")) : Directory.Exists(Path.Combine(outDir, "MonoBleedingEdge"));
            if (otherBackend)
            {
                foreach (var d in new[] { "HPRemake_Data", "MonoBleedingEdge", "D3D12", "HPRemake_BurstDebugInformation_DoNotShip", "HPRemake_BackUpThisFolder_ButDontShipItWithYourGame" })
                    if (Directory.Exists(Path.Combine(outDir, d))) Directory.Delete(Path.Combine(outDir, d), true);
                foreach (var f in new[] { "HPRemake.exe", "GameAssembly.dll", "UnityPlayer.dll", "UnityCrashHandler64.exe" })
                    if (File.Exists(Path.Combine(outDir, f))) File.Delete(Path.Combine(outDir, f));
            }

            var target = NamedBuildTarget.Standalone;
            PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
            // PERF round 3: the release player is built with IL2CPP's Master configuration (whole-program link-time
            // optimisation: Grandstaircase_hub's simulation step −17 to −21 %, presentation −10 %; the build takes ~20 instead
            // of ~7 min). -il2cppConfig release for quicker test builds. Same C++ float model (/fp:precise, SSE2) either way.
            var config = Il2CppCompilerConfiguration.Master;
            if (string.Equals(Arg("-il2cppConfig"), "release", StringComparison.OrdinalIgnoreCase)) config = Il2CppCompilerConfiguration.Release;
            PlayerSettings.SetIl2CppCompilerConfiguration(target, config);
            if (mono) PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.Mono2x);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/HPRemake/Scenes/Bootstrap.unity" },
                locationPathName = Path.Combine(outDir, "HPRemake.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            UnityEditor.Build.Reporting.BuildReport report;
            try { report = BuildPipeline.BuildPlayer(opts); }
            finally
            {
                if (mono) PlayerSettings.SetScriptingBackend(target, ScriptingImplementation.IL2CPP);
                if (config != Il2CppCompilerConfiguration.Release) PlayerSettings.SetIl2CppCompilerConfiguration(target, Il2CppCompilerConfiguration.Release);
                AssetDatabase.SaveAssets();
            }
            // Not the original (launcher, owner 2026-11-13): the launcher's art (game tiles, logos) is copyrighted and never in
            // the repository or Assets: the build folder gets a copy of work\launcher_art\final\ as LauncherArt\ (missing →
            // the launcher draws procedural fallbacks). -launcherArtFrom <dir> overrides the source.
            if (report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                string art = Arg("-launcherArtFrom") ?? Path.Combine(repo, "work", "launcher_art", "final");
                if (Directory.Exists(art)) Debug.Log($"[M3Build] LauncherArt: {CopyArt(art, Path.Combine(outDir, "LauncherArt"))} files from {art}");
                else Debug.Log($"[M3Build] LauncherArt: no art at {art} (the launcher uses its procedural fallbacks)");
            }
            Debug.Log($"[M3Build] {(mono ? "Mono" : "IL2CPP")} {report.summary.result} {report.summary.totalSize / 1048576} MB → {opts.locationPathName} ({report.summary.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 2);
        }
    }
}
