// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Text;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BRGInstancedRenderer.Editor
{
    /// <summary>Bakes assigned pre-extracted terrain data during a player build.</summary>
    // runs against the build's temporary copy of the scene, so the payload ships without the project
    // asset ever being written
    internal class BRGExtractedTerrainDataBuildProcessor : IProcessSceneWithReport
    {
        public int callbackOrder => 0;

        public void OnProcessScene(Scene scene, BuildReport report)
        {
            // also fires on entering play mode, where report is null and there is nothing to ship
            if (report == null) return;

            var config = BRGInstancedRendererConfig.Instance;
            if (config == null || !config.autoBakePreExtractedTerrainDataOnBuild) return;

            int baked = 0;
            StringBuilder detail = null;

            foreach (var root in scene.GetRootGameObjects())
            {
                var registerers = root.GetComponentsInChildren<TerrainBRGRegisterer>(true);
                for (int i = 0; i < registerers.Length; i++)
                {
                    var reg = registerers[i];
                    if (!BRGExtractedTerrainDataBaker.BakeForBuild(reg))
                    {
                        if (reg.ExtractedTerrainData != null && !reg.isActiveAndEnabled)
                            Debug.LogWarning($"BRGExtractedTerrainData: '{reg.name}' has pre-extracted data "
                                             + "assigned but is inactive or disabled, so it was not baked "
                                             + "for this build.", reg);
                        continue;
                    }

                    baked++;
                    detail ??= new StringBuilder();
                    var payload = reg.ExtractedTerrainData.payload;
                    detail.Append($"\n  {reg.name}: {BRGInstancedRendererConfig.FormatBytes(payload.Length)}");
                }
            }

            if (baked > 0)
                Debug.Log($"BRGExtractedTerrainData: baked {baked} terrain(s) into '{scene.name}'{detail}");
        }
    }
}
