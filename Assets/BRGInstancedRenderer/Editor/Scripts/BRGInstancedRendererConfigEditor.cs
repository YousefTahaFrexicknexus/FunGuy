// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    [CustomPropertyDrawer(typeof(BRGConfigHeaderAttribute))]
    internal sealed class BRGConfigHeaderDrawer : DecoratorDrawer
    {
        private GUIStyle _style;

        public override float GetHeight() => EditorGUIUtility.singleLineHeight * 1.5f;

        public override void OnGUI(Rect position)
        {
            const int fontSize = 13;
            const float scale = 12.5f / fontSize;
            _style ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = fontSize };
            position.yMin += EditorGUIUtility.singleLineHeight * 0.5f;
            position = EditorGUI.IndentedRect(position);

            var savedMatrix = GUI.matrix;
            try
            {
                GUIUtility.ScaleAroundPivot(Vector2.one * scale, position.position);
                position.width /= scale;
                position.height /= scale;
                GUI.Label(position, ((BRGConfigHeaderAttribute)attribute).title, _style);
            }
            finally
            {
                GUI.matrix = savedMatrix;
            }
        }
    }

    [InitializeOnLoad]
    static class BRGInstancedRendererConfigValidator
    {
        static BRGInstancedRendererConfigValidator()
        {
            int count = BRGInstancedRendererConfig.CountInPreloadedAssets();
            if (count > 1)
                Debug.LogError($"BRGInstancedRendererConfig: {count} configs found in Preloaded Assets! Only one should exist. Open any config asset in the Inspector to fix this.");
        }
    }

    [CustomEditor(typeof(BRGInstancedRendererConfig))]
    internal class BRGInstancedRendererConfigEditor : UnityEditor.Editor
    {
        static float s_gatheredPadding = 1f;

        public override void OnInspectorGUI()
        {
            BRGInspectorGUI.DrawDocLink(BRGInstancedRendererConfig.DocumentationUrl);

            var config = (BRGInstancedRendererConfig)target;
            var preloaded = PlayerSettings.GetPreloadedAssets();
            int preloadedCount = CountPreloadedConfigs(preloaded);
            bool isActive = IsActiveConfig(config, preloaded);

            if (preloadedCount > 1)
            {
                EditorGUILayout.HelpBox(
                    $"Multiple BRGInstancedRendererConfig assets ({preloadedCount}) found in Preloaded Assets! " +
                    "Only one should exist. Click below to fix this.",
                    MessageType.Error);
                if (GUILayout.Button("Set This As Active (removes duplicates)"))
                {
                    SetAsActiveConfig(config);
                }
            }
            else if (isActive)
            {
                EditorGUILayout.HelpBox("This is the active config (registered in Preloaded Assets).", MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox("This is NOT the active config.", MessageType.Warning);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Select Active Config"))
                {
                    var active = GetPreloadedConfig(preloaded);
                    if (active != null)
                    {
                        Selection.activeObject = active;
                        EditorGUIUtility.PingObject(active);
                    }
                }
                if (GUILayout.Button("Set This As Active"))
                {
                    SetAsActiveConfig(config);
                }
                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.Space();

            // button to open the system window
            if (GUILayout.Button("Open System Window", GUILayout.Height(30)))
            {
                BRGInstancedRendererWindow.ShowWindow();
            }

            EditorGUILayout.Space();

            serializedObject.Update();
            DrawConfigInspector(serializedObject, config);
            serializedObject.ApplyModifiedProperties();
        }

        private static int CountPreloadedConfigs(Object[] preloaded)
        {
            int count = 0;
            foreach (var asset in preloaded)
            {
                if (asset is BRGInstancedRendererConfig)
                    count++;
            }
            return count;
        }

        private static BRGInstancedRendererConfig GetPreloadedConfig(Object[] preloaded)
        {
            foreach (var asset in preloaded)
            {
                if (asset is BRGInstancedRendererConfig config)
                    return config;
            }
            return null;
        }

        private static bool IsActiveConfig(BRGInstancedRendererConfig config, Object[] preloaded)
        {
            foreach (var asset in preloaded)
            {
                if (asset is BRGInstancedRendererConfig preloadedConfig)
                    return preloadedConfig == config;
            }
            return false;
        }

        private static void SetAsActiveConfig(BRGInstancedRendererConfig config)
        {
            var preloaded = PlayerSettings.GetPreloadedAssets();
            var list = new System.Collections.Generic.List<Object>();

            // remove any existing BRGInstancedRendererConfig entries
            foreach (var asset in preloaded)
            {
                if (asset != null && asset is not BRGInstancedRendererConfig)
                    list.Add(asset);
            }

            // add the new one
            list.Add(config);
            PlayerSettings.SetPreloadedAssets(list.ToArray());
            BRGInstancedRendererConfig.ResetStaticInstance();

            // reinitialize the system with the new config
            var system = BRGRenderer.Instance;
            if (system != null)
                system.Reinitialize();
        }

        // caller must handle SerializedObject.Update() / ApplyModifiedProperties()
        public static void DrawConfigInspector(SerializedObject configSO, BRGInstancedRendererConfig config)
        {
            float savedLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 240f;

            var prop = configSO.GetIterator();
            bool enterChildren = true;
            while (prop.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (prop.name == "m_Script") continue;

                switch (prop.name)
                {
                    case "useGPUOcclusionCulling":
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("GPU Occlusion Culling", EditorStyles.boldLabel);
                        break;
                    case "defaultSmallMeshSize":
                        EditorGUILayout.Space(2f);
                        EditorGUILayout.LabelField("Small Mesh Culling", EditorStyles.boldLabel);
                        break;
                }

                if (prop.name is "gatheredMaxChunks" or "gatheredPoolCapacity" or "gatheredMaxInstances")
                {
                    EditorGUI.BeginDisabledGroup(true);
                    EditorGUILayout.PropertyField(prop, true);
                    EditorGUI.EndDisabledGroup();
                    continue;
                }

                // gray out tight mip bias when occlusion culling is off
                if (prop.name == "hzbTightness")
                {
                    EditorGUI.indentLevel++;
                    EditorGUI.BeginDisabledGroup(!config.UseGPUOcclusionCulling);
                    EditorGUILayout.PropertyField(prop, true);
                    EditorGUI.EndDisabledGroup();
                    EditorGUI.indentLevel--;
                    continue;
                }

                // gray out retest pass when occlusion is off or render pipeline doesn't support it
                if (prop.name == "useHZBRetestPass")
                {
                    bool compatible = config.UseGPUOcclusionCulling && BRGInstancedRendererConfig.HZBRetestPassCompatible;
                    EditorGUI.indentLevel++;
                    EditorGUI.BeginDisabledGroup(!compatible);
                    EditorGUILayout.PropertyField(prop, true);
                    if (config.UseGPUOcclusionCulling && !BRGInstancedRendererConfig.HZBRetestPassCompatible)
                        EditorGUILayout.LabelField("  Requires a supported URP or HDRP rendering hook", EditorStyles.miniLabel);
                    EditorGUI.EndDisabledGroup();
                    EditorGUI.indentLevel--;
                    if (compatible && config.useHZBRetestPass && config.shadowCasterOcclusion)
                        EditorGUILayout.HelpBox("HZB Retest and Shadow Occlusion Culling are both enabled. Shadow Instances cannot be recovered by HZB Retest. This will result in at most a 1-frame incorrect occlusion of shadows", MessageType.Warning);
                    continue;
                }

                // gray out pixel expansion when occlusion is off or retest leaves it unused
                if (prop.name == "hzbPixelExpansion")
                {
                    EditorGUI.indentLevel++;
                    EditorGUI.BeginDisabledGroup(!config.UseGPUOcclusionCulling || (config.useHZBRetestPass && !config.shadowCasterOcclusion));
                    EditorGUILayout.PropertyField(prop, true);
                    EditorGUI.EndDisabledGroup();
                    EditorGUI.indentLevel--;
                    continue;
                }

                // gray out shadow caster occlusion when occlusion culling is off
                if (prop.name == "shadowCasterOcclusion")
                {
                    EditorGUI.indentLevel++;
                    EditorGUI.BeginDisabledGroup(!config.UseGPUOcclusionCulling);
                    // label only, the field name stays so the serialized asset keeps its value
                    EditorGUILayout.PropertyField(prop, new GUIContent("Shadow Caster HZB Occlusion", prop.tooltip), true);
                    EditorGUI.EndDisabledGroup();
                    EditorGUI.indentLevel--;
                    continue;
                }

                // nested under shadow caster occlusion, dead when it or occlusion culling is off
                if (prop.name == "hzbShadowSegments")
                {
                    EditorGUI.indentLevel += 2;
                    EditorGUI.BeginDisabledGroup(!config.UseGPUOcclusionCulling || !config.shadowCasterOcclusion);
                    EditorGUILayout.PropertyField(prop, new GUIContent("Shadow Caster Segments", prop.tooltip), true);
                    EditorGUI.EndDisabledGroup();
                    EditorGUI.indentLevel -= 2;
                    continue;
                }

                // hide HDRP-only option when not using HDRP
                if (prop.name == "hdrpForwardDepthFix")
                {
                    var rp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
                    if (rp == null || !rp.GetType().Name.Contains("HD"))
                        continue;
                }

                if (prop.name == "terrainDetailUnloadHysteresis")
                {
                    EditorGUILayout.PropertyField(prop, new GUIContent("Detail Unload Hysteresis", prop.tooltip), true);
                    continue;
                }

                // gray out fade width when not using stateless crossfade
                if (prop.name == "defaultSmallMeshFadeWidth")
                {
                    EditorGUI.BeginDisabledGroup(config.defaultSmallMeshFadeMode != MinScreenSizeFadeMode.Crossfade);
                    EditorGUILayout.PropertyField(prop, true);
                    EditorGUI.EndDisabledGroup();
                    continue;
                }

                EditorGUILayout.PropertyField(prop, true);

                if (prop.name == "maxPoolRefsPerChunk")
                {
                    int maxInstances = config.maxPoolRefsPerChunk * BRGRenderer.kPoolSize;
                    EditorGUILayout.LabelField($"  Max {maxInstances:N0} instances per chunk", EditorStyles.miniLabel);
                }

                // session-only toggles drawn inline after the last debug field
                if (prop.name == "debugDisableRendering")
                {
                    config.debugVisualizeCullingInSceneView = EditorGUILayout.Toggle(
                        new GUIContent("Debug Visualize Culling In Scene View",
                            "Freeze culling to the game camera's frustum. Scene view will show what the game camera sees. Resets to off on editor restart."),
                        config.debugVisualizeCullingInSceneView);
                    config.debugDrawBoundingSpheres = EditorGUILayout.Toggle(
                        new GUIContent("Debug Draw Bounding Spheres",
                            "Draw a per-instance bounding sphere for the visible set, colored by LOD. Resets to off on editor restart."),
                        config.debugDrawBoundingSpheres);
                    config.debugDrawBoundingBoxes = EditorGUILayout.Toggle(
                        new GUIContent("Debug Draw Bounding Boxes",
                            "Draw the per-instance oriented box the frustum and cascade tests use, colored by LOD. Resets to off on editor restart."),
                        config.debugDrawBoundingBoxes);
                    config.debugDrawReceiverSpheres = EditorGUILayout.Toggle(
                        new GUIContent("Debug Draw Receiver Spheres",
                            "Draw the directional cascade receiver spheres used by shadow draw filtering. Resets to off on editor restart."),
                        config.debugDrawReceiverSpheres);
                    config.debugValidateUploads = EditorGUILayout.Toggle(
                        new GUIContent("Debug Validate Uploads",
                            "Validate GPU uploads against a CPU mirror and log mismatches with last-writer info. Slow (GPU readback). Resets to off on editor restart."),
                        config.debugValidateUploads);
                }
            }

            EditorGUIUtility.labelWidth = savedLabelWidth;

            // gathered allocations actions
            bool hasData = config.gatheredMaxChunks > 0 ||
                           config.gatheredPoolCapacity > 0 ||
                           config.gatheredMaxInstances > 0;
            if (hasData)
            {
                EditorGUILayout.Space(4f);
                s_gatheredPadding = EditorGUILayout.Slider("Pool Padding", s_gatheredPadding, 1f, 1.25f);

                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(EditorGUI.indentLevel * 15f);
                if (GUILayout.Button("Copy to Initial Sizes"))
                {
                    Undo.RecordObject(config, "Copy Gathered to Initial Sizes");
                    config.CopyGatheredToInitial(s_gatheredPadding);
                    EditorUtility.SetDirty(config);
                    configSO.Update();
                }
                if (GUILayout.Button("Clear Gathered Data"))
                {
                    Undo.RecordObject(config, "Clear Gathered Allocations");
                    config.ClearGatheredData();
                    EditorUtility.SetDirty(config);
                    configSO.Update();
                }
                EditorGUILayout.EndHorizontal();
            }
        }
    }
}
