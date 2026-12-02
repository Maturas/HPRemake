using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// One-time / idempotent project setup, runnable in batch mode:
    /// Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.ProjectSetup.Run -quit
    /// Creates the URP (Forward+) pipeline asset, assigns it to Graphics and every Quality level, and creates the
    /// bootstrap scene. Colour space (Linear) and input handling (Input System) are set in ProjectSettings.asset.
    /// </summary>
    public static class ProjectSetup
    {
        const string SettingsDir = "Assets/HPRemake/Settings";
        const string RendererPath = SettingsDir + "/HPRemake_Renderer.asset";
        const string PipelinePath = SettingsDir + "/HPRemake_URP.asset";
        const string ScenePath = "Assets/HPRemake/Scenes/Bootstrap.unity";

        [MenuItem("HP Remake/Run Project Setup")]
        public static void Run()
        {
            Directory.CreateDirectory(SettingsDir);
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));

            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, RendererPath);
            }
            // Forward+: many per-object lights for the dynamic-lighting option (original light actors).
            renderer.renderingMode = RenderingMode.ForwardPlus;
            EditorUtility.SetDirty(renderer);

            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (pipeline == null)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, PipelinePath);
            }
            pipeline.supportsHDR = true;
            pipeline.msaaSampleCount = 1; // AA is a user setting, applied at runtime
            EditorUtility.SetDirty(pipeline);

            GraphicsSettings.defaultRenderPipeline = pipeline;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = pipeline;
            }
            QualitySettings.SetQualityLevel(current, false);

            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            AssetDatabase.SaveAssets();
            Debug.Log($"[ProjectSetup] URP {pipeline.name} (Forward+), colour space {PlayerSettings.colorSpace}, scene {ScenePath}");
        }
    }
}
