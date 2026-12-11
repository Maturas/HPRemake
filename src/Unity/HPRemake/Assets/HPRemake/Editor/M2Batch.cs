using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// M2 batch entry points:
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.M2Batch.Setup -quit
    ///     renderer asset: default PostProcessData (needed by AA/bloom; M1 created the renderer without it) and an
    ///     SSAO renderer feature that the SSAO setting switches at runtime. Idempotent.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.M2Batch.BuildPlayer -quit
    ///     Windows player at work\build\m2\HPRemake.exe (two-instance online test; launch windowed:
    ///     HPRemake.exe -mute -screen-fullscreen 0 -screen-width 960 -screen-height 540 -host / -join 127.0.0.1; -mute: owner
    ///     rule, every automated run is silent).
    /// The splitscreen tour screenshots (work\tour\m2\) come from the play-mode test M2TourPlayModeTests:
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter M2Tour
    /// </summary>
    public static class M2Batch
    {
        const string RendererPath = "Assets/HPRemake/Settings/HPRemake_Renderer.asset";

        [MenuItem("HP Remake/M2 Setup (post-processing, SSAO feature)")]
        public static void Setup()
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer == null) throw new InvalidOperationException("run HP Remake/Run Project Setup first");
            var so = new SerializedObject(renderer);
            var ppd = so.FindProperty("postProcessData");
            if (ppd.objectReferenceValue == null)
            {
                var data = AssetDatabase.LoadAssetAtPath<PostProcessData>("Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
                if (data == null) throw new InvalidOperationException("URP PostProcessData.asset not found");
                ppd.objectReferenceValue = data;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            bool hasSsao = false;
            foreach (var f in renderer.rendererFeatures) if (f is ScreenSpaceAmbientOcclusion) hasSsao = true;
            if (!hasSsao)
            {
                var ssao = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
                ssao.name = "SSAO (modern option)";
                // URP retains the resources only if the feature is active at build time.
                // The after-opaque pass composites onto the custom surface shaders.
                ssao.SetActive(true);
                var feature = new SerializedObject(ssao);
                feature.FindProperty("m_Settings.AfterOpaque").boolValue = true;
                feature.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.AddObjectToAsset(ssao, renderer);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(ssao, out _, out long localId);
                so.Update();
                var list = so.FindProperty("m_RendererFeatures");
                var map = so.FindProperty("m_RendererFeatureMap");
                list.arraySize++;
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = ssao;
                map.arraySize++;
                map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
            Debug.Log($"[M2Setup] postProcessData={(renderer.postProcessData != null ? renderer.postProcessData.name : "null")}, features={renderer.rendererFeatures.Count}");
        }

        [MenuItem("HP Remake/M2 Build Windows player")]
        public static void BuildPlayer()
        {
            string repo = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            string outDir = Path.Combine(repo, "work", "build", "m2");
            Directory.CreateDirectory(outDir);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/HPRemake/Scenes/Bootstrap.unity" },
                locationPathName = Path.Combine(outDir, "HPRemake.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[M2Build] {report.summary.result} {report.summary.totalSize / 1048576} MB → {opts.locationPathName} ({report.summary.totalErrors} errors)");
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 2);
        }
    }
}
