using System;
using HPRemake.Tour;
using UnityEditor;
using UnityEngine;

namespace HPRemake.EditorTools
{
    /// <summary>
    /// Batch-mode entry points (no window; graphics device on, so do not pass -nographics):
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.M1Batch.Tour -tour m1 [-tourMaps Lev_Tut1,Lev2_Quid1] -quit
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -executeMethod HPRemake.EditorTools.M1Batch.Sweep -quit
    /// Exit code 0 = no failures.
    /// </summary>
    public static class M1Batch
    {
        [MenuItem("HP Remake/M1 Tour (all maps)")]
        public static void Tour()
        {
            var opt = TourOptions.FromCommandLine() ?? new TourOptions();
            int fails = 0;
            try { fails = TourRunner.Run(opt); }
            catch (Exception ex) { Debug.LogError(ex); fails = 1; }
            if (Application.isBatchMode) EditorApplication.Exit(fails == 0 ? 0 : 2);
        }

        [MenuItem("HP Remake/M1 Asset Sweep")]
        public static void Sweep()
        {
            int fails = 0;
            try { fails = AssetSweep.Run().TotalFailed; }
            catch (Exception ex) { Debug.LogError(ex); fails = 1; }
            if (Application.isBatchMode) EditorApplication.Exit(fails == 0 ? 0 : 2);
        }
    }
}
