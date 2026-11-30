// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.Collections.Generic;
using UnityEditor.Rendering;

namespace BRGInstancedRenderer.Editor
{
    // editor lifecycle: play mode transitions, assembly reload, prefab change detection
    [InitializeOnLoad]
    internal static class BRGEditorIntegration
    {
        private static readonly HashSet<GameObject> dirtyPrototypes = new();
        private static bool pendingProcess;
        private static bool renderDocLoaded;
        
        static BRGEditorIntegration()
        {
            // wire up delegate hooks on the runtime class
            BRGRenderer.editorOnPrototypeDirty = OnMarkPrototypeDirty;
            BRGRenderer.editorOnPrefitStale = OnPrefitStale;
            BRGRenderer.editorBeforeRender = CheckRenderDocState;
            
            // domain reload just completed - safe to auto-create instances again
            BRGRenderer.ClearShutdownGuard();
            
            // editor lifecycle
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            
            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeAssemblyReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeAssemblyReload;
            
            EditorApplication.quitting -= OnEditorQuitting;
            EditorApplication.quitting += OnEditorQuitting;

            renderDocLoaded = UnityEditorInternal.RenderDoc.IsLoaded();
            EditorApplication.update -= CheckRenderDocState;
            EditorApplication.update += CheckRenderDocState;
            
            // scene view overlay for frozen culling visualization
            SceneView.duringSceneGui -= OnSceneViewGUI;
            SceneView.duringSceneGui += OnSceneViewGUI;

            // prefab change detection
            PrefabUtility.prefabInstanceUpdated -= OnPrefabInstanceUpdated;
            PrefabUtility.prefabInstanceUpdated += OnPrefabInstanceUpdated;
            
            PrefabStage.prefabSaved -= OnPrefabStageSaved;
            PrefabStage.prefabSaved += OnPrefabStageSaved;

            SetConfigIcon();

            if (EditorGraphicsSettings.batchRendererGroupShaderStrippingMode != BatchRendererGroupStrippingMode.KeepAll)
            {
                Debug.LogError("BatchRendererGroup Variants is not set to \"Keep All\" in Project Settings > Graphics > Shader Stripping. " +
                    "BRG rendering will fail in builds.");
            }
        }

        private static void SetConfigIcon()
        {
            var tmp = ScriptableObject.CreateInstance<BRGInstancedRendererConfig>();
            var script = MonoScript.FromScriptableObject(tmp);
            Object.DestroyImmediate(tmp);
            if (script == null || EditorGUIUtility.GetIconForObject(script) != null)
                return;

            var guids = AssetDatabase.FindAssets("BRGIR_Logo t:Texture2D");
            if (guids.Length == 0)
                return;

            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guids[0]));
            if (icon != null)
                EditorGUIUtility.SetIconForObject(script, icon);
        }
        
        #region Lifecycle and cleanup
        private static void CheckRenderDocState()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            bool loaded = UnityEditorInternal.RenderDoc.IsLoaded();
            if (loaded == renderDocLoaded) return;
            renderDocLoaded = loaded;

            if (!loaded || !BRGRenderer.HasInstance) return;
            var renderer = BRGRenderer.Instance;
            if (renderer == null || !renderer.IsInitialized) return;

            renderer.SuspendRenderingForEditorRefresh();
            EditorApplication.delayCall -= RefreshAfterRenderDocLoad;
            EditorApplication.delayCall += RefreshAfterRenderDocLoad;
        }

        private static void RefreshAfterRenderDocLoad()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !BRGRenderer.HasInstance) return;
            var renderer = BRGRenderer.Instance;
            if (renderer == null || !renderer.IsInitialized) return;

            renderer.Reinitialize();
            EditorApplication.QueuePlayerLoopUpdate();
            SceneView.RepaintAll();
        }

        private static void Cleanup()
        {
            EditorApplication.delayCall -= RefreshAfterRenderDocLoad;
            BRGRenderer.Shutdown();
            TerrainBRGRegisterer.DisposeStaticNativeCollections();
            dirtyPrototypes.Clear();
            pendingProcess = false;
        }
        
        private static void OnEditorQuitting() => Cleanup();
        private static void OnBeforeAssemblyReload() => Cleanup();
        
        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            // clean up when exiting either mode
            if (state == PlayModeStateChange.ExitingPlayMode ||
                state == PlayModeStateChange.ExitingEditMode)
            {
                Cleanup();
                // prevents re-creation until domain reload
            }
            // safety net when fully entered edit mode
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                Cleanup();
                BRGRenderer.ClearShutdownGuard();  // safe to auto-create again
            }
        }

        #endregion

        #region Scene View Overlay

        private static GUIStyle s_overlayStyle;
        private static int s_overlayStyleFontSize;

        private static void OnSceneViewGUI(SceneView sceneView)
        {
            if (!BRGRenderer.HasInstance) return;
            var brg = BRGRenderer.Instance;
            if (brg == null || !brg.IsInitialized) return;

            if (!BRGInstancedRendererConfig.Instance.VisualizeCulling) return;

            bool frameDebugger = FrameDebugger.enabled;
            var refCam = brg.FreezeCullingReferenceCamera;
            if (refCam == null) refCam = Camera.main;

            string text;
            // no reference camera means nothing records, so the scene view culls normally
            if (refCam == null)
                text = frameDebugger ? "Frame Debugger ON - Occlusion Culling Disabled" : "Visualizing Culling Results (no reference camera)";
            else if (!brg.HasFrozenCullingData)
                text = $"No culling data available - render a frame using reference camera \"{refCam.name}\"";
            else if (frameDebugger)
                text = $"Frame Debugger ON - Visualizing Culling Results for Camera \"{refCam.name}\" (Occlusion Disabled)";
            else
                text = $"Visualizing Culling Results for Camera \"{refCam.name}\"";

            int fontSize = Mathf.Clamp((int)(sceneView.position.width / 45f), 10, 18);
            if (s_overlayStyle == null || s_overlayStyleFontSize != fontSize)
            {
                s_overlayStyleFontSize = fontSize;
                s_overlayStyle = new GUIStyle(EditorStyles.boldLabel)
                {
                    fontSize = fontSize,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.white },
                    padding = new RectOffset(10, 10, 5, 5)
                };
            }

            Handles.BeginGUI();
            var content = new GUIContent(text);
            var size = s_overlayStyle.CalcSize(content);
            float x = (sceneView.position.width - size.x) * 0.5f;
            float y = 4f;
            // dark background for contrast
            var bgRect = new Rect(x - 2, y - 1, size.x + 4, size.y + 2);
            EditorGUI.DrawRect(bgRect, new Color(0f, 0f, 0f, 0.65f));
            GUI.Label(new Rect(x, y, size.x, size.y), content, s_overlayStyle);
            Handles.EndGUI();
        }

        #endregion

        #region Prototype/Prefab Change Management

        private static void OnPrefabStageSaved(GameObject prefabContentsRoot)
        {
            // prefabContentsRoot is a staging object, not the asset.
            var prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
            if (prefabStage == null) return;

            var prefabAsset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabStage.assetPath);
            if (prefabAsset == null) return;

            if (BRGRenderer.HasInstance && BRGRenderer.Instance.IsInitialized)
                OnMarkPrototypeDirty(prefabAsset);
        }

        private static void OnPrefabInstanceUpdated(GameObject instance)
        {
            var prefabAsset = PrefabUtility.GetCorrespondingObjectFromSource(instance);
            if (prefabAsset == null) return;

            if (BRGRenderer.HasInstance && BRGRenderer.Instance.IsInitialized)
                OnMarkPrototypeDirty(prefabAsset);
        }

        // a prototype registered without a usable bake. edit mode only - play mode must not write assets
        private static void OnPrefitStale(GameObject source)
        {
            if (source == null || EditorApplication.isPlayingOrWillChangePlaymode) return;

            string path = AssetDatabase.GetAssetPath(source);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".prefab")) return;

            BRGPrefitBaker.QueueFromRegistration(path);
        }

        private static void OnMarkPrototypeDirty(GameObject prefab)
        {
            if (prefab == null) return;
            
            var prefabAsset = ResolvePrefabAsset(prefab);
            if (prefabAsset == null) return;

            TerrainBRGRegisterer.NotifyDetailPrototypeAssetsChanged();

            // check if prototype is registered
            if (BRGRenderer.HasInstance
                && BRGRenderer.Instance.IsInitialized
                && !BRGRenderer.Instance.IsRegisteredPrototype(prefabAsset))
            {
                return;
            }
            
            dirtyPrototypes.Add(prefabAsset);
            ScheduleProcess();
        }
        
        private static void ScheduleProcess()
        {
            if (!pendingProcess)
            {
                pendingProcess = true;
                EditorApplication.delayCall += ProcessDirtyPrototypes;
            }
        }
        
        private static void ProcessDirtyPrototypes()
        {
            pendingProcess = false;
            
            if (dirtyPrototypes.Count == 0)
                return;
            
            
            if (!BRGRenderer.HasInstance || !BRGRenderer.Instance.IsInitialized)
            {
                dirtyPrototypes.Clear();
                return;
            }
            
            var sys = BRGRenderer.Instance;

            foreach (var prefab in dirtyPrototypes)
            {
                if (prefab == null) continue;
                sys.RefreshPrototype(prefab);
            }

            dirtyPrototypes.Clear();
        }

        private static GameObject ResolvePrefabAsset(GameObject obj)
        {
            if (EditorUtility.IsPersistent(obj))
                return obj;
            return PrefabUtility.GetCorrespondingObjectFromOriginalSource(obj);
        }

        #endregion
    }
}
