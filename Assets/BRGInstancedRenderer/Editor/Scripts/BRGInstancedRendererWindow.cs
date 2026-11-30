// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.Rendering;

namespace BRGInstancedRenderer.Editor
{
    internal class BRGInstancedRendererWindow : EditorWindow
    {
        private const string DiscordSupportLink = "https://discord.gg/invite/zRfMsDmuGw";
        private const string AssetStoreLink = "https://assetstore.unity.com/packages/tools/utilities/brg-instanced-renderer-359700";
        private const string SystemWindowDocLink = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/editor-tools/system-window.html";
        private const string OverviewDocLink = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/overview.html";
        private const string ConfigExpandedKey = "BRGInstancedRenderer_ConfigExpanded";
        private const string DontBegForReviewsKey = "BRGInstancedRenderer_DontBegForReviews";

        private static GUIStyle _subTitleStyle;
        private bool _dontBegForReviews;
        private bool _dontBegForReviewsLoaded;
        private bool DontBegForReviews
        {
            get
            {
                if (!_dontBegForReviewsLoaded)
                {
                    _dontBegForReviews = EditorPrefs.GetBool(DontBegForReviewsKey, false);
                    _dontBegForReviewsLoaded = true;
                }
                return _dontBegForReviews;
            }
        }

        private Vector2 _scrollPos;
        private double _lastRepaintTime;
        private const double RepaintInterval = 0.25; // 4x per second

        private SerializedObject _configSO;
        private BRGInstancedRendererConfig _cachedConfig;
        private bool _prototypesFoldout;

        private bool _meshMaterialFoldout;
        private bool _combinedMeshesFoldout;
        private bool _memoryBreakdownFoldout;
        private bool _fadeStatesFoldout;
        private bool _cameraBuffersFoldout;
        private bool _shadowBuffersFoldout;
        private readonly List<BRGInstancedRenderer.BRGRenderer.ViewBufferEntry> _viewBufferEntries = new();
        private List<BRGRenderer.ChunkCullInfo> _chunkCullRows;
        private BRGRenderer.ChunkCullViewInfo _chunkCullView;
        private string[] _chunkCullViewLabels;
        private Vector2 _chunkCullScroll;
        private bool _drawCommandsFoldout;
        private bool _drawRangesFoldout;
        private bool _occlusionDebugFoldout;
        private float _hzbPreviewSize = 256f;
        private Dictionary<int, bool> _perProtoFoldouts = new();
        private Dictionary<int, bool> _perProtoSigFoldouts = new();
        private Dictionary<string, bool> _rangeFoldouts = new();
        private static GUIStyle _titleStyle;

        [MenuItem("Tools/BRG Instanced Renderer/System Window")]
        public static void ShowWindow()
        {
            var window = GetWindow<BRGInstancedRendererWindow>();
            window.titleContent = new GUIContent("BRG Instanced Renderer");
            window.minSize = new Vector2(300, 400);
        }

        [MenuItem("Tools/BRG Instanced Renderer/Join Discord For Support")]
        public static void JoinDiscord()
        {
            Application.OpenURL(DiscordSupportLink);
        }

        private void OnEnable()
        {
            RefreshConfigSO();
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            if (BRGRenderer.HasInstance)
                BRGRenderer.Instance.ShowChunkCullInfo = false;
            ClearChunkCullInfo();
        }

        private void OnEditorUpdate()
        {
            if (BRGRenderer.HasInstance && 
                EditorApplication.timeSinceStartup - _lastRepaintTime > RepaintInterval)
            {
                _lastRepaintTime = EditorApplication.timeSinceStartup;
                Repaint();
            }
        }

        private void RefreshConfigSO()
        {
            var config = BRGInstancedRendererConfig.Instance;
            if (config != null && (config != _cachedConfig || _configSO == null))
            {
                _cachedConfig = config;
                _configSO = new SerializedObject(config);
            }
            else if (config == null)
            {
                _cachedConfig = null;
                _configSO = null;
            }
        }

        private void OnGUI()
        {
            RefreshConfigSO();
            
            _scrollPos = EditorGUILayout.BeginScrollView(_scrollPos);

            // system status
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            _titleStyle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
            GUILayout.Label("BRG Instanced Renderer", _titleStyle);
            EditorGUILayout.LabelField($"Version {BRGVersion.Version}", EditorStyles.miniLabel);
            BRGInspectorGUI.DrawLink(OverviewDocLink, "Online Documentation");
            DrawDiscordSupportLink();
            DrawSystemStatus();
            EditorGUILayout.EndVertical();
            
            if (EditorGraphicsSettings.batchRendererGroupShaderStrippingMode != BatchRendererGroupStrippingMode.KeepAll)
            {
                EditorGUILayout.HelpBox(
                    "BatchRendererGroup Variants is not set to \"Keep All\" in Project Settings > Graphics > Shader Stripping. " +
                    "BRG rendering will fail in builds.",
                    MessageType.Error);
            }

            EditorGUILayout.Space(4);

            DrawReviewRequest();

            // configuration
            if (_configSO != null && _cachedConfig != null)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                _configSO.Update();
                DrawConfigSection();
                _configSO.ApplyModifiedProperties();
                EditorGUILayout.EndVertical();
            }

            EditorGUILayout.Space(4);

            // runtime stats - each section draws its own box
            DrawRuntimeStats();

            EditorGUILayout.EndScrollView();
        }

        private void DrawReviewRequest()
        {
            if (DontBegForReviews)
                return;

            _subTitleStyle ??= new GUIStyle(EditorStyles.label) { wordWrap = true, fontStyle = FontStyle.Italic };

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label("Please consider leaving a review on the Unity Asset Store!", EditorStyles.boldLabel);
            GUILayout.Space(2);
            GUILayout.Label("Reviews help small creators grow, and your feedback is always considered, in order to help make our tools the best they can be!", _subTitleStyle);
            GUILayout.Space(2);
            if (GUILayout.Button("Open Asset Store Link"))
            {
                Application.OpenURL(AssetStoreLink);
            }
            if (GUILayout.Button("Join the Discord for fast support!"))
            {
                Application.OpenURL(DiscordSupportLink);
            }
            EditorGUILayout.Space(2);
            if (GUILayout.Button("Never Show Again >:("))
            {
                _dontBegForReviews = true;
                _dontBegForReviewsLoaded = true;
                EditorPrefs.SetBool(DontBegForReviewsKey, true);
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(4);
        }

        private void DrawDiscordSupportLink()
        {
            BRGInspectorGUI.DrawLink(DiscordSupportLink, "Join Discord For Support");
            BRGInspectorGUI.DrawLink(AssetStoreLink, "Leave A Review On The Asset Store");
        }

        private void DrawSystemStatus()
        {
            EditorGUILayout.LabelField("System Status", EditorStyles.boldLabel);
            
            bool hasInstance = BRGRenderer.HasInstance;
            
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Instance:", GUILayout.Width(80));
            
            var prevColor = GUI.color;
            GUI.color = hasInstance ? Color.green : Color.gray;
            EditorGUILayout.LabelField(hasInstance ? "Active" : "Not Created");
            GUI.color = prevColor;
            EditorGUILayout.EndHorizontal();
            
            EditorGUILayout.BeginHorizontal();
            if (!hasInstance)
            {
                if (GUILayout.Button("Create Instance"))
                {
                    // accessing Instance auto-creates it
                    var _ = BRGRenderer.Instance;
                    Repaint();
                    GUIUtility.ExitGUI();
                }
            }
            else
            {
                if (GUILayout.Button("Full Refresh"))
                {
                    BRGRenderer.Instance.Reinitialize();
                    Repaint();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("Runtime Refresh"))
                {
                    BRGRenderer.Instance.RuntimeRefresh();
                    Repaint();
                    GUIUtility.ExitGUI();
                }
                if (GUILayout.Button("Rebuild Batches"))
                {
                    BRGRenderer.Instance.MarkBatchesDirtyForFullRebuild();
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawConfigSection()
        {
            BRGInspectorGUI.DrawSectionHeader("Configuration", BRGInstancedRendererConfig.DocumentationUrl, "Online Documentation");

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Config Asset", _cachedConfig, typeof(BRGInstancedRendererConfig), false);

            bool expanded = SessionState.GetBool(ConfigExpandedKey, true);
            expanded = EditorGUILayout.Foldout(expanded, "Settings", true);
            SessionState.SetBool(ConfigExpandedKey, expanded);
            if (!expanded)
                return;

            EditorGUI.indentLevel++;
            BRGInstancedRendererConfigEditor.DrawConfigInspector(_configSO, _cachedConfig);
            EditorGUI.indentLevel--;
        }

        private void DrawRuntimeStats()
        {
            BRGInspectorGUI.DrawSectionHeader("Runtime Statistics", SystemWindowDocLink, "Online Documentation");
            const int sectionSpacing = 8;

            float savedLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 240f;

            if (!BRGRenderer.HasInstance)
            {
                EditorGUILayout.HelpBox("System not initialized.", MessageType.Info);
                EditorGUIUtility.labelWidth = savedLabelWidth;
                return;
            }

            var system = BRGRenderer.Instance;

            EditorGUI.indentLevel++;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Registered Data", EditorStyles.boldLabel);

            // registered meshes & materials
            int meshCount = system.StatRegisteredMeshes;
            int matCount = system.StatRegisteredMaterials;
            _meshMaterialFoldout = SectionFoldout(_meshMaterialFoldout,
                $"Registered Assets: {meshCount} meshes, {matCount} materials");

            if (_meshMaterialFoldout)
            {
                EditorGUI.BeginDisabledGroup(true);
                EditorGUI.indentLevel++;

                if (system.RegisteredMeshes != null)
                {
                    EditorGUILayout.LabelField("Meshes", EditorStyles.miniBoldLabel);
                    foreach (var reg in system.RegisteredMeshes)
                    {
                        string meshName = reg.mesh != null ? reg.mesh.name : "(null)";
                        EditorGUILayout.LabelField($"  id={reg.id.value}  ref={reg.refCount}  {meshName}");
                    }
                }

                if (system.RegisteredMaterials != null)
                {
                    EditorGUILayout.LabelField("Materials", EditorStyles.miniBoldLabel);
                    foreach (var reg in system.RegisteredMaterials)
                    {
                        string matName = reg.material != null ? reg.material.name : "(null)";
                        EditorGUILayout.LabelField($"  id={reg.id.value,-4} ref={reg.refCount,-4} {matName}");
                    }
                }

                EditorGUI.indentLevel--;
                EditorGUI.EndDisabledGroup();
            }

            // combined meshes
            var combineCache = system.MeshCombineCache;
            int combinedCount = combineCache?.Count ?? 0;
            if (combinedCount > 0)
            {
                _combinedMeshesFoldout = SectionFoldout(_combinedMeshesFoldout,
                    $"Combined Meshes: {combinedCount}");

                if (_combinedMeshesFoldout)
                {
                    // instances rendered per combined mesh, summed over the protos that use it
                    var meshInstances = new Dictionary<Mesh, long>();
                    var seen = new HashSet<Mesh>();
                    for (int p = 0; p < system.PrototypeCount; p++)
                    {
                        var psig = system.GetPrototype(p);
                        if (psig?.asset?.lodMeshes == null) continue;
                        long inst = system.GetPrototypeInstanceCount(p);
                        if (inst == 0) continue;
                        seen.Clear();
                        var lodMeshes = psig.asset.lodMeshes;
                        for (int l = 0; l < lodMeshes.Length; l++)
                        {
                            var m = lodMeshes[l];
                            if (m == null || !combineCache.IsCombinedMesh(m) || !seen.Add(m)) continue;
                            meshInstances.TryGetValue(m, out long cur);
                            meshInstances[m] = cur + inst;
                        }
                    }

                    EditorGUI.BeginDisabledGroup(true);
                    EditorGUI.indentLevel++;
                    foreach (var (mesh, refCount) in combineCache.GetEntries())
                    {
                        string name = mesh != null ? mesh.name : "(null)";
                        int verts = mesh != null ? mesh.vertexCount : 0;
                        int submeshes = mesh != null ? mesh.subMeshCount : 0;
                        long inst = 0;
                        if (mesh != null) meshInstances.TryGetValue(mesh, out inst);
                        EditorGUILayout.LabelField($"  {name}", $"ref={refCount}, {inst:N0} inst, {verts} verts, {submeshes} submeshes");
                    }
                    EditorGUI.indentLevel--;
                    EditorGUI.EndDisabledGroup();
                }
            }

            int totalSlots = system.PrototypeCount;
            int activeCount = system.ActivePrototypeCount;
            int vacantCount = totalSlots - activeCount;
            int idleCount = 0;
            for (int i = 0; i < totalSlots; i++)
            {
                if (!system.IsPrototypeRemoved(i) && system.GetPrototypeRefCount(i) == 0)
                    idleCount++;
            }
            // prototypes - asset identity
            string protoLabel = $"Prototypes: {activeCount}";
            if (vacantCount > 0) protoLabel += $" ({vacantCount} vacant)";

            EditorGUILayout.BeginHorizontal();
            _prototypesFoldout = SectionFoldout(_prototypesFoldout, protoLabel);
            if (idleCount > 0 && GUILayout.Button(new GUIContent("Purge Now", "Force-purge all refcount-0 prototypes immediately, bypassing the grace period."), GUILayout.Width(100)))
            {
                int purged = system.PurgeUnusedPrototypes();
                Debug.Log($"BRG: Purged {purged} unused prototypes.");
                _perProtoFoldouts.Clear();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();

            if (_prototypesFoldout && totalSlots > 0)
            {
                EditorGUI.indentLevel++;
                for (int i = 0; i < totalSlots; i++)
                {
                    var sig = system.GetPrototype(i);
                    if (sig == null) continue;

                    var asset = sig.asset;
                    string meshName = asset?.mesh != null ? asset.mesh.name : "(no mesh)";
                    string matName = asset?.materials != null && asset.materials.Length > 0 && asset.materials[0] != null
                        ? asset.materials[0].name : "(no material)";
                    int refCount = system.GetPrototypeRefCount(i);
                    int instances = system.GetPrototypeInstanceCount(i);
                    string status = refCount > 0 ? $"ref={refCount}" : "idle";
                    int lodCount = sig.LODCount;
                    bool hasCrossfade = sig.fadeMode != UnityEngine.LODFadeMode.None;
                    string foldLabel = $"[{i}] {meshName} | {matName}  ({status}, {instances:N0} inst, {lodCount} LODs{(hasCrossfade ? ", crossfade" : "")})";

                    _perProtoFoldouts.TryGetValue(i, out bool expanded);
                    expanded = EditorGUILayout.Foldout(expanded, foldLabel, true);
                    _perProtoFoldouts[i] = expanded;

                    if (expanded)
                    {
                        EditorGUI.indentLevel++;
                        var prevLabelWidth = EditorGUIUtility.labelWidth;
                        EditorGUIUtility.labelWidth = 180;
                        EditorGUILayout.LabelField("Ref Count", refCount > 0 ? refCount.ToString() : "0 (idle)");
                        EditorGUILayout.LabelField("Instances", $"{instances:N0}  (HWM {system.GetPrototypeInstanceCountHWM(i):N0})");
                        string fadeLabel = sig.fadeMode == UnityEngine.LODFadeMode.None
                            ? "None"
                            : (sig.animateCrossFading ? $"{sig.fadeMode} (animated)" : sig.fadeMode.ToString());
                        EditorGUILayout.LabelField("LODs", $"{lodCount}   Fade: {fadeLabel}");
                        EditorGUILayout.LabelField("Signature Key", $"0x{sig.GetSignatureKey():X16}");

                        // show mesh/material per LOD
                        EditorGUI.BeginDisabledGroup(true);
                        var lodScreenSizes = asset?.lodScreenSizes;
                        uint percentageFadeMask = asset?.percentageFadeMask ?? 0;
                        for (int lod = 0; lod < lodCount; lod++)
                        {
                            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                            EditorGUILayout.LabelField($"LOD {lod}", EditorStyles.boldLabel);

                            var lodMesh = asset?.GetLODMeshRaw(lod);
                            var lodMats = asset?.GetLODMaterialsRaw(lod);
                            int submeshCount = lodMats?.Length ?? 0;
                            int vertCount = lodMesh != null ? lodMesh.vertexCount : 0;
                            var lodShadowMode = (asset?.lodShadowCastingModes != null && lod < asset.lodShadowCastingModes.Length)
                                ? asset.lodShadowCastingModes[lod] : UnityEngine.Rendering.ShadowCastingMode.On;

                            bool isLastLod = (lod == lodCount - 1);
                            string kindLabel = isLastLod ? "cull" : "transition";
                            string transitionLabel;
                            if (lodScreenSizes != null && lod < lodScreenSizes.Length)
                            {
                                float ss = lodScreenSizes[lod];
                                bool isPercent = (percentageFadeMask & (1u << lod)) != 0;
                                transitionLabel = isPercent
                                    ? $"{kindLabel}<{ss * 100f:F1}% screen"
                                    : $"{kindLabel}<{ss:F4} screen";
                            }
                            else transitionLabel = $"{kindLabel}=n/a";
                            
                            bool showFadeWidth = hasCrossfade && !sig.animateCrossFading;
                            string fadeLabelLod = showFadeWidth
                                ? $", {(isLastLod ? "cullFadeWidth" : "fadeWidth")}={sig.GetLODFadeWidth(lod):F2}"
                                : string.Empty;

                            EditorGUILayout.ObjectField("Mesh", lodMesh, typeof(Mesh), false);
                            EditorGUILayout.LabelField(" ", $"{transitionLabel}{fadeLabelLod}");
                            EditorGUILayout.LabelField(" ", $"{vertCount} verts, {submeshCount} submeshes, shadow={lodShadowMode}");
                            if (lodMats != null)
                            {
                                for (int m = 0; m < lodMats.Length; m++)
                                    EditorGUILayout.ObjectField($"  Material [{m}]", lodMats[m], typeof(Material), false);
                            }

                            EditorGUILayout.EndVertical();
                        }
                        EditorGUI.EndDisabledGroup();

                        // render signature
                        _perProtoSigFoldouts.TryGetValue(i, out bool sigExpanded);
                        sigExpanded = EditorGUILayout.Foldout(sigExpanded, "Render Signature", true);
                        _perProtoSigFoldouts[i] = sigExpanded;

                        if (sigExpanded)
                        {
                            EditorGUI.indentLevel++;
                            EditorGUILayout.LabelField("Motion Vectors", sig.motionVectorMode.ToString());
                            EditorGUILayout.LabelField("Shadow",
                                $"maxCascade={sig.maxShadowCascade} | minShadowLOD={sig.minShadowLOD} | maxDist={DescribeMaxShadowDistance(sig)}");
                            EditorGUILayout.LabelField("Lossy Shadow Frustum Culling", DescribeImproperFrustumCull(sig));
                            EditorGUILayout.LabelField("Lossy Shadow Occlusion Cull", sig.LossyShadowOcclusionCullingEnabled ? "On" : "Off");
                            EditorGUILayout.LabelField("Lossy Shadow Occlusion Culling Bounds Size Multiplier",
                                sig.LossyShadowOcclusionCullingBoundsSizeMultiplier.ToString("0.###"));
                            EditorGUILayout.LabelField("Cull Bounds", DescribeCullBounds(system, i));
                            EditorGUILayout.LabelField("Animated Crossfade", sig.animateCrossFading.ToString());
                            EditorGUILayout.LabelField("LOD Fade Duration",
                                sig.isDefaultCrossfadeDuration
                                    ? $"default ({sig.lodFadeDuration:F2}s)"
                                    : $"{sig.lodFadeDuration:F2}s");
                            EditorGUILayout.LabelField("Prototype Group", sig.prototypeGroup != null
                                ? $"{sig.prototypeGroup.name} (bias={sig.prototypeGroup.lodBias:F2}, density={sig.prototypeGroup.density:F2})"
                                : "None");
                            if (!sig.enableDistanceDensity)
                            {
                                EditorGUILayout.LabelField("Distance Density", "None");
                            }
                            else if (sig.distanceDensityMode == DistanceDensityMode.ScreenSize)
                            {
                                EditorGUILayout.LabelField("Distance Density",
                                    $"ScreenSize  start={sig.densityStartScreenSize:F3}  min={sig.densityMinFraction:F2}  fadeWidth={sig.densityFadeWidth:F3}");
                            }
                            else
                            {
                                EditorGUILayout.LabelField("Distance Density",
                                    $"RawDistance  start={sig.densityStartDistance:F1}m  end={sig.densityEndDistance:F1}m  min={sig.densityMinFraction:F2}  fadeWidth={sig.densityFadeWidth:F3}");
                            }
                            EditorGUILayout.LabelField("Layer", $"{sig.layer}  renderLayerMask=0x{sig.renderingLayerMask:X8}");
                            if (sig.overrideMask != 0)
                                EditorGUILayout.LabelField("Overrides", sig.overrideMask.ToString());

                            // bucket caps
                            int hwm = system.GetPrototypeInstanceCountHWM(i);
                            int slotsPerBucket = System.Math.Max(hwm, 64);
                            int fadeMultiplier = hasCrossfade ? 2 : 1;
                            int cameraBuckets = lodCount * fadeMultiplier;
                            int shadowBuckets = lodCount * sig.maxShadowCascade * fadeMultiplier;
                            EditorGUILayout.LabelField("Camera Bucket Cap", $"{slotsPerBucket * cameraBuckets:N0}");
                            EditorGUILayout.LabelField("", $"{slotsPerBucket:N0}/bucket x {lodCount} LODs x {fadeMultiplier} {(hasCrossfade ? "(crossfade)" : "(no crossfade)")}", EditorStyles.miniLabel);
                            EditorGUILayout.LabelField("Shadow Bucket Cap", $"{slotsPerBucket * shadowBuckets:N0}");
                            EditorGUILayout.LabelField("", $"{slotsPerBucket:N0}/bucket x {lodCount} LODs x {sig.maxShadowCascade} cascades x {fadeMultiplier}", EditorStyles.miniLabel);
                            EditorGUI.indentLevel--;
                        }

                        EditorGUIUtility.labelWidth = prevLabelWidth;
                        EditorGUI.indentLevel--;
                    }
                }
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.Space(2);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(sectionSpacing);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Instance and Culling Stats", EditorStyles.boldLabel);
            system.ComputeRenderedTriangles = EditorGUILayout.Toggle("Compute Per-View Stats", system.ComputeRenderedTriangles);
            if (system.ComputeRenderedTriangles && _cachedConfig != null && _cachedConfig.debugVisualizeCullingInSceneView)
                EditorGUILayout.HelpBox("Visualize Culling In Scene View is Enabled. Some GPU Culling Features are disabled.", MessageType.Error);
            if (system.ComputeRenderedTriangles && FrameDebugger.enabled)
                EditorGUILayout.HelpBox("Frame Debugger is open: occlusion culling is disabled and the scene view replays the reference camera. Counts are higher than a normal frame.", MessageType.Warning);
            EditorGUI.BeginDisabledGroup(true);
            if (system.ComputeRenderedTriangles)
            {
                long registered = system.StatInstances;
                long usedChunks = system.StatChunksUsed;
                long totalCamTris = 0, totalCamVerts = 0, totalCamInst = 0;
                long totalShdTris = 0, totalShdVerts = 0, totalShdInst = 0;

                // ownerName is set only for orphans, which draw outside their camera's box
                void DrawShadowRow(BRGRenderer.ShadowViewKey key, BRGRenderer.PerLightShadowStats s, string ownerName)
                {
                    totalShdTris += s.tris; totalShdVerts += s.verts; totalShdInst += s.instances;

#if UNITY_6000_3_OR_NEWER
                    var lightObj = EditorUtility.EntityIdToObject(key.lightId);
#else
                    var lightObj = EditorUtility.InstanceIDToObject(key.lightId);
#endif
                    string lightName = lightObj != null ? lightObj.name : $"Light {key.lightId}";
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField(
                        ownerName != null ? $"{lightName} (shadow via {ownerName})" : $"{lightName} (shadow)",
                        EditorStyles.boldLabel);
                    EditorGUILayout.LabelField($"    {s.instances:N0} / {registered:N0} inst ({System.Math.Max(0, registered - s.instances):N0} culled)");
                    EditorGUILayout.LabelField($"    {s.gpuChunks:N0} / {usedChunks:N0} chunks ({System.Math.Max(0, usedChunks - s.cpuChunks):N0} cpu-culled, {System.Math.Max(0, s.cpuChunks - s.gpuChunks):N0} gpu-culled)");
                    EditorGUILayout.LabelField($"    {s.tris:N0} tris, {s.verts:N0} verts");
                    EditorGUILayout.LabelField(s.viewEarlyOut
                        ? "    draw cmds  view early-out (0 emitted)"
                        : $"    draw cmds  {s.drawsEmitted:N0} emitted, {s.drawsNonEmpty:N0} non-empty ({System.Math.Max(0, s.drawsBeforeFilter - s.drawsEmitted):N0} proto-filtered of {s.drawsBeforeFilter:N0})");
                    if (s.cascadeInstances != null)
                    {
                        int last = s.cascadeInstances.Length - 1;
                        while (last > 0 && s.cascadeInstances[last] == 0) last--;
                        var sb = new System.Text.StringBuilder(64);
                        sb.Append("    cascades  ");
                        for (int c = 0; c <= last; c++)
                        {
                            if (c > 0) sb.Append("   ");
                            sb.Append('c').Append(c).Append(' ').Append(s.cascadeInstances[c].ToString("N0"));
                        }
                        EditorGUILayout.LabelField(sb.ToString());
                    }
                    EditorGUILayout.EndVertical();
                }

                foreach (var kvp in system.PerCameraMeshStatsMap)
                {
                    var s = kvp.Value;
                    totalCamTris += s.cameraTris; totalCamVerts += s.cameraVerts; totalCamInst += s.cameraInstances;

#if UNITY_6000_3_OR_NEWER
                    var obj = EditorUtility.EntityIdToObject(kvp.Key);
#else
                    var obj = EditorUtility.InstanceIDToObject(kvp.Key);
#endif
                    string camName = obj != null ? obj.name : $"Camera {kvp.Key}";
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    EditorGUILayout.LabelField($"{camName} (cam)", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField($"    {s.cameraInstances:N0} / {registered:N0} inst ({System.Math.Max(0, registered - s.cameraInstances):N0} culled)");
                    EditorGUILayout.LabelField($"    {s.cameraGpuChunks:N0} / {usedChunks:N0} chunks ({System.Math.Max(0, usedChunks - s.cameraCpuChunks):N0} cpu-culled, {System.Math.Max(0, s.cameraCpuChunks - s.cameraGpuChunks):N0} gpu-culled)");
                    EditorGUILayout.LabelField($"    {s.cameraTris:N0} tris, {s.cameraVerts:N0} verts");
                    EditorGUILayout.LabelField($"    draw cmds  {s.drawsEmitted:N0} emitted, {s.drawsNonEmpty:N0} non-empty ({System.Math.Max(0, s.drawsBeforeFilter - s.drawsEmitted):N0} proto-filtered of {s.drawsBeforeFilter:N0})");

                    // shadow views this camera drove
                    foreach (var skvp in system.PerLightShadowStatsMap)
                    {
                        if (skvp.Key.cameraId.Equals(kvp.Key))
                            DrawShadowRow(skvp.Key, skvp.Value, null);
                    }
                    EditorGUILayout.EndVertical();
                }

                // owning camera has no stats row of its own (destroyed, or its readback never landed)
                foreach (var skvp in system.PerLightShadowStatsMap)
                {
                    if (system.PerCameraMeshStatsMap.ContainsKey(skvp.Key.cameraId))
                        continue;
#if UNITY_6000_3_OR_NEWER
                    var ownerObj = EditorUtility.EntityIdToObject(skvp.Key.cameraId);
#else
                    var ownerObj = EditorUtility.InstanceIDToObject(skvp.Key.cameraId);
#endif
                    DrawShadowRow(skvp.Key, skvp.Value, ownerObj != null ? ownerObj.name : $"Camera {skvp.Key.cameraId}");
                }
                EditorGUILayout.Space(2);
                EditorGUILayout.LabelField("Total Instances", $"{totalCamInst:N0} cam, {totalShdInst:N0} shadow");
                EditorGUILayout.LabelField("Total Triangles", $"{totalCamTris:N0} cam, {totalShdTris:N0} shadow");
                EditorGUILayout.LabelField("Total Vertices", $"{totalCamVerts:N0} cam, {totalShdVerts:N0} shadow");
            }
            EditorGUILayout.EndVertical();

            if (system.ChunkSystemInitialized)
            {
                EditorGUILayout.Space(sectionSpacing);
                EditorGUI.EndDisabledGroup();
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("Chunk System", EditorStyles.boldLabel);
                DrawChunkCullInfo(system);
                EditorGUI.BeginDisabledGroup(true);
                
                EditorGUILayout.LabelField("Instances", system.StatInstances.ToString("N0"));
                
                int chunkCapacity = system.StatChunksUsed + system.StatChunksFree;
                string chunkInfo = $"{system.StatChunksUsed} / {chunkCapacity} total ({system.StatChunksFree} free) (HWM: {system.StatChunkHighWaterMark})";
                EditorGUILayout.LabelField("Chunks", chunkInfo);

                EditorGUILayout.LabelField("Pools",
                    $"{system.StatPoolsUsed} / {system.PoolCapacity} total ({system.StatPoolsFree} free, {system.StatPoolSize}/pool)");

                // color code utilization
                float util = system.StatUtilization;
                int used = system.StatInstances;
                int wasted = system.StatWastedSlots;
                var prevColor = GUI.color;
                if (util < 50f) GUI.color = Color.red;
                else if (util < 70f) GUI.color = Color.yellow;
                else if (util < 85f) GUI.color = new Color(0.5f, 1f, 0.5f);
                else GUI.color = Color.green;
                EditorGUILayout.LabelField("Pool Utilization", $"{util:F1}% ({used} used, {wasted} wasted)");
                GUI.color = prevColor;
                EditorGUILayout.EndVertical();
            }
            else
            {
                EditorGUILayout.Space(sectionSpacing);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("Chunk System", "Not initialized");
                EditorGUILayout.EndVertical();
            }

            // debug flags
            if (system.StatDebugDisableCPUChunkCulling || system.StatDebugDisableCulling || system.StatDebugDisableRendering)
            {
                EditorGUI.EndDisabledGroup();
                if (system.StatDebugDisableCPUChunkCulling)
                    EditorGUILayout.HelpBox("DEBUG: CPU chunk culling DISABLED", MessageType.Warning);
                if (system.StatDebugDisableCulling)
                    EditorGUILayout.HelpBox("DEBUG: Culling DISABLED (reusing stale results)", MessageType.Warning);
                if (system.StatDebugDisableRendering)
                    EditorGUILayout.HelpBox("DEBUG: Rendering DISABLED (culling still runs)", MessageType.Warning);
                EditorGUI.BeginDisabledGroup(true);
            }

            EditorGUILayout.Space(sectionSpacing);

            // memory
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("GPU Memory", EditorStyles.boldLabel);
            EditorGUI.BeginDisabledGroup(true);

            // guard against accessing memory during reinitialize
            long memoryBytes = 0;
            string memoryStr;
            BRGRenderer.MemoryBreakdown breakdown = default;
            try
            {
                breakdown = system.GetMemoryBreakdown();
                memoryBytes = breakdown.Total;
                memoryStr = BRGInstancedRendererConfig.FormatBytes(memoryBytes);
            }
            catch (System.Exception)
            {
                memoryStr = "Calculating...";
            }

            var memColor = GUI.color;
            if (memoryBytes > 256 * 1024 * 1024) GUI.color = Color.red;
            else if (memoryBytes > 128 * 1024 * 1024) GUI.color = Color.yellow;
            else if (memoryBytes > 64 * 1024 * 1024) GUI.color = new Color(1f, 0.6f, 0f);
            else GUI.color = Color.green;

            _memoryBreakdownFoldout = EditorGUILayout.Foldout(_memoryBreakdownFoldout, $"Allocated: {memoryStr}", true);
            GUI.color = memColor;

            if (_memoryBreakdownFoldout && memoryBytes > 0)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.LabelField("Prototype Data", BRGInstancedRendererConfig.FormatBytes(breakdown.PrototypeData));
                EditorGUILayout.LabelField("Instance Data", BRGInstancedRendererConfig.FormatBytes(breakdown.InstanceData));
                EditorGUILayout.LabelField("Matrix Data", BRGInstancedRendererConfig.FormatBytes(breakdown.MatrixData));
                EditorGUILayout.LabelField("Chunk Data", BRGInstancedRendererConfig.FormatBytes(breakdown.ChunkData));
                EditorGUILayout.LabelField("Pool Ref Data", BRGInstancedRendererConfig.FormatBytes(breakdown.PoolRefData));
                DrawViewBufferFoldout(system, ref _cameraBuffersFoldout, "Camera View Buffers", breakdown.CameraViewBuffers, ViewBufferKind.Camera);
                EditorGUILayout.LabelField("Retest Scratch (included above)", $"{BRGInstancedRendererConfig.FormatBytes(breakdown.RetestScratchAllocated)} allocated, {BRGInstancedRendererConfig.FormatBytes(breakdown.RetestScratchActive)} active");
                EditorGUILayout.LabelField("Peak Retest Invocations", breakdown.RetestPeakInvocations.ToString());
                DrawViewBufferFoldout(system, ref _shadowBuffersFoldout, "Shadow View Buffers", breakdown.ShadowViewBuffers, ViewBufferKind.Shadow);
                DrawViewBufferFoldout(system, ref _fadeStatesFoldout, "FadeState Buffers", breakdown.FadeStateBuffers, ViewBufferKind.FadeState);
                EditorGUILayout.LabelField("Bucket Mapping", BRGInstancedRendererConfig.FormatBytes(breakdown.BucketMapping));
                EditorGUILayout.LabelField("Staging Buffers", BRGInstancedRendererConfig.FormatBytes(breakdown.StagingBuffers));
                EditorGUI.indentLevel--;
            }

            EditorGUI.EndDisabledGroup();
            EditorGUILayout.Space(2);
            EditorGUILayout.EndVertical();

            // other
            EditorGUILayout.Space(sectionSpacing);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Other", EditorStyles.boldLabel);

            // draw commands
            _drawCommandsFoldout = SectionFoldout(_drawCommandsFoldout, "Draw Commands");
            if (_drawCommandsFoldout)
            {
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.LabelField("Batches", system.StatBatchCount.ToString());
                EditorGUILayout.LabelField("Camera", system.StatCameraDrawCommands.ToString());
                EditorGUILayout.LabelField("Shadow", system.StatShadowDrawCommands.ToString());
                EditorGUILayout.LabelField("Camera Buckets", system.StatCameraBuckets.ToString());
                EditorGUILayout.LabelField("Shadow Buckets", system.StatShadowBuckets.ToString());
                EditorGUI.EndDisabledGroup();

                // draw ranges debug
                _drawRangesFoldout = EditorGUILayout.Foldout(_drawRangesFoldout, "Draw Ranges (Debug)", true);
                if (_drawRangesFoldout)
                {
                    EditorGUI.indentLevel++;
                    int camRanges = system.DebugCameraDrawRangeCount;
                    EditorGUILayout.LabelField("Camera Ranges", camRanges.ToString());
                    for (int r = 0; r < camRanges; r++)
                        DrawRangeWithCommands(system, false, r, $"cam_{r}");
                    int shadowRanges = system.DebugShadowDrawRangeCount;
                    EditorGUILayout.LabelField("Shadow Ranges", shadowRanges.ToString());
                    for (int r = 0; r < shadowRanges; r++)
                        DrawRangeWithCommands(system, true, r, $"shd_{r}");
                    EditorGUI.indentLevel--;
                }
            }

            // per-view pools
            if (system.ChunkSystemInitialized)
            {
                EditorGUILayout.Space(sectionSpacing);
                EditorGUILayout.LabelField("Per-View Buffers", EditorStyles.boldLabel);
                EditorGUI.BeginDisabledGroup(true);
                EditorGUILayout.LabelField("Camera Sets",
                    $"{system.StatCameraPoolActive} / {system.StatCameraPoolTotal}");
                EditorGUILayout.LabelField("Shadow Sets",
                    $"{system.StatShadowPoolActive} / {system.StatShadowPoolTotal}");
                EditorGUILayout.LabelField("Fade Views", system.StatFadeStateViews.ToString());

                // active game cameras
                var activeCams = system.ActiveGameCameras;
                if (activeCams != null && activeCams.Count > 0)
                {
                    EditorGUILayout.Space(3);
                    EditorGUILayout.LabelField("Active Game Cameras", EditorStyles.miniBoldLabel);
                    EditorGUI.EndDisabledGroup();

                    var refCam = system.FreezeCullingReferenceCamera;
                    for (int ci = 0; ci < activeCams.Count; ci++)
                    {
                        var cam = activeCams[ci];
                        if (cam == null) continue;
                        bool isRef = (refCam != null && cam == refCam) ||
                                     (refCam == null && cam == Camera.main);
                        string label = $"{cam.name}  depth={cam.depth}";
                        if (isRef) label += "  [REF]";

                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField(label);
                        if (!isRef && GUILayout.Button("Set as Ref", GUILayout.Width(80)))
                        {
                            system.FreezeCullingReferenceCamera = cam;
                        }
                        if (isRef && refCam != null && GUILayout.Button("Clear Ref", GUILayout.Width(80)))
                        {
                            system.FreezeCullingReferenceCamera = null;
                        }
                        EditorGUILayout.EndHorizontal();
                    }

                    EditorGUI.BeginDisabledGroup(true);
                }
                EditorGUI.EndDisabledGroup();
            }

            // occlusion debug
            if (_cachedConfig != null && _cachedConfig.UseGPUOcclusionCulling)
            {
                EditorGUILayout.Space(sectionSpacing);
                EditorGUILayout.LabelField("Occlusion Debug", EditorStyles.boldLabel);
                _occlusionDebugFoldout = SectionFoldout(_occlusionDebugFoldout, "HZB Atlases");

                if (_occlusionDebugFoldout)
                {
                    _hzbPreviewSize = EditorGUILayout.Slider("Preview Size", _hzbPreviewSize, 128f, 512f);

                    var cams = system.ActiveGameCameras;
                    if (cams != null && cams.Count > 0)
                    {
                        for (int ci = 0; ci < cams.Count; ci++)
                        {
                            var cam = cams[ci];
                            if (cam == null) continue;

                            var atlas = system.GetCameraHZBAtlas(cam);
                            EditorGUILayout.LabelField($"{cam.name} (ID: {BRGHelpers.EntityIDString(cam)})",
                                atlas != null ? $"{atlas.width}x{atlas.height}" : "no atlas",
                                EditorStyles.miniBoldLabel);

                            if (atlas != null)
                            {
                                EditorGUILayout.LabelField("Source", system.IsCameraHZBShared(cam) ? "GPU Resident Drawer" : "BRGIR");
                                float aspect = (float)atlas.width / atlas.height;
                                float w = _hzbPreviewSize * aspect;
                                float h = _hzbPreviewSize;
                                var rect = GUILayoutUtility.GetRect(w, h, GUILayout.ExpandWidth(false));
                                EditorGUI.DrawPreviewTexture(rect, atlas);
                            }
                        }
                    }
                    else
                    {
                        EditorGUILayout.LabelField("No active game cameras.");
                    }
                }
            }

            // crossfade info
            EditorGUILayout.Space(sectionSpacing);
            EditorGUILayout.LabelField("Crossfade", EditorStyles.boldLabel);
            EditorGUI.BeginDisabledGroup(true);
            if (system.StatAnyAnimatedCrossfade)
            {
                string animInfo = $"ON ({system.StatAnimatedProtoCount} protos, {system.StatFadeStateViews} views, {system.StatTotalFadeStates} states, {system.StatLodFadeDuration}s)";
                if (system.StatSkipIntermediateLODs)
                    animInfo += " [Skip LODs]";
                EditorGUILayout.LabelField("Animated Crossfade", animInfo);
            }
            else
            {
                EditorGUILayout.LabelField("Animated Crossfade", "OFF");
            }
            EditorGUI.EndDisabledGroup();
            EditorGUILayout.Space(2);
            EditorGUILayout.EndVertical();

            EditorGUI.indentLevel--;

            EditorGUIUtility.labelWidth = savedLabelWidth;
        }

        private void ClearChunkCullInfo()
        {
            _chunkCullRows = null;
            _chunkCullView = null;
            _chunkCullViewLabels = null;
            _chunkCullScroll = Vector2.zero;
        }

        private void DrawChunkCullInfo(BRGRenderer system)
        {
            bool show = EditorGUILayout.Toggle("Show Chunk Cull Info", system.ShowChunkCullInfo);
            if (show != system.ShowChunkCullInfo)
                system.ShowChunkCullInfo = show;
            if (!show)
            {
                if (_chunkCullRows != null)
                    ClearChunkCullInfo();
                return;
            }

            bool refresh = _chunkCullRows == null || Event.current.type == EventType.Layout;
            _chunkCullRows ??= new List<BRGRenderer.ChunkCullInfo>();
            var views = system.ChunkCullViews;
            if (views != null && views.Count > 0)
            {
                int selected = 0;
                if (_chunkCullViewLabels == null || _chunkCullViewLabels.Length != views.Count)
                {
                    _chunkCullViewLabels = new string[views.Count];
                    refresh = true;
                }
                for (int i = 0; i < views.Count; i++)
                {
                    if (ReferenceEquals(_chunkCullView, views[i]))
                        selected = i;
                    if (refresh)
                        _chunkCullViewLabels[i] = DescribeChunkCullView(views[i]);
                }
                selected = EditorGUILayout.Popup("View", selected, _chunkCullViewLabels);
                if (!ReferenceEquals(_chunkCullView, views[selected]))
                {
                    _chunkCullView = views[selected];
                    _chunkCullScroll = Vector2.zero;
                    refresh = true;
                }
            }
            else if (_chunkCullView != null)
            {
                _chunkCullView = null;
                refresh = true;
            }

            if (refresh)
                system.GetChunkCullInfo(_chunkCullView, _chunkCullRows);

            if (_chunkCullView == null)
                EditorGUILayout.LabelField("Waiting for a culling view...", EditorStyles.miniLabel);
            else if (_chunkCullView.hasError)
                EditorGUILayout.HelpBox("GPU readback failed; waiting for another capture.", MessageType.Warning);
            else if (_chunkCullView.capturedTime <= 0)
                EditorGUILayout.LabelField("Waiting for GPU readback...", EditorStyles.miniLabel);
            else
            {
                double age = System.Math.Max(0, EditorApplication.timeSinceStartup - _chunkCullView.capturedTime);
                string pending = _chunkCullView.pending ? " (readback pending)" : "";
                EditorGUILayout.LabelField($"Last capture: {age:F1}s ago{pending}", EditorStyles.miniLabel);
            }

            if (_chunkCullRows.Count == 0)
            {
                EditorGUILayout.LabelField("No active chunks.", EditorStyles.miniLabel);
                return;
            }

            DrawChunkCullRows();
        }

        private void DrawChunkCullRows()
        {
            float rowHeight = EditorGUIUtility.singleLineHeight + 2f;
            float height = Mathf.Min(240f, (_chunkCullRows.Count + 1) * rowHeight + 18f);
            Rect viewport = EditorGUI.IndentedRect(GUILayoutUtility.GetRect(0f, float.MaxValue, height, height));
            float width = Mathf.Max(300f, viewport.width - 18f);
            Rect content = new Rect(0f, 0f, width, (_chunkCullRows.Count + 1) * rowHeight);
            int previousIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            _chunkCullScroll = GUI.BeginScrollView(viewport, _chunkCullScroll, content);

            float idWidth = width * 0.22f;
            float statusWidth = (width - idWidth) / 3f;
            GUI.Label(new Rect(0f, 0f, idWidth, rowHeight), "Chunk ID", EditorStyles.miniBoldLabel);
            GUI.Label(new Rect(idWidth, 0f, statusWidth, rowHeight),
                new GUIContent("CPU", "CPU chunk culling. Rejected chunks do not run GPU chunk culling."), EditorStyles.miniBoldLabel);
            GUI.Label(new Rect(idWidth + statusWidth, 0f, statusWidth, rowHeight),
                new GUIContent("GPU", "GPU chunk culling. Not tested means CPU culling rejected the chunk."), EditorStyles.miniBoldLabel);
            GUI.Label(new Rect(idWidth + statusWidth * 2f, 0f, statusWidth, rowHeight),
                new GUIContent("Overall", "Fails if either chunk culling stage rejects the chunk. Skipped means the stage was bypassed."), EditorStyles.miniBoldLabel);

            int first = Mathf.Max(0, Mathf.FloorToInt(_chunkCullScroll.y / rowHeight) - 1);
            int last = Mathf.Min(_chunkCullRows.Count, first + Mathf.CeilToInt(viewport.height / rowHeight) + 2);
            for (int i = first; i < last; i++)
            {
                var row = _chunkCullRows[i];
                float y = (i + 1) * rowHeight;
                if ((i & 1) == 0 && Event.current.type == EventType.Repaint)
                    EditorGUI.DrawRect(new Rect(0f, y, width, rowHeight), new Color(0f, 0f, 0f, 0.08f));
                GUI.Label(new Rect(0f, y, idWidth, rowHeight), row.chunkId.ToString(), EditorStyles.miniLabel);
                GUI.Label(new Rect(idWidth, y, statusWidth, rowHeight), DescribeChunkCullStatus(row.cpu), EditorStyles.miniLabel);
                GUI.Label(new Rect(idWidth + statusWidth, y, statusWidth, rowHeight), DescribeChunkCullStatus(row.gpu), EditorStyles.miniLabel);
                GUI.Label(new Rect(idWidth + statusWidth * 2f, y, statusWidth, rowHeight), DescribeChunkCullStatus(row.overall), EditorStyles.miniLabel);
            }

            GUI.EndScrollView();
            EditorGUI.indentLevel = previousIndent;
        }

        private static string DescribeChunkCullStatus(BRGRenderer.ChunkCullStatus status)
        {
            return status switch
            {
                BRGRenderer.ChunkCullStatus.Passed => "Passed",
                BRGRenderer.ChunkCullStatus.Failed => "Failed",
                BRGRenderer.ChunkCullStatus.NotTested => "Not tested",
                BRGRenderer.ChunkCullStatus.Skipped => "Skipped",
                _ => "Waiting"
            };
        }

        private static string DescribeChunkCullView(BRGRenderer.ChunkCullViewInfo view)
        {
#if UNITY_6000_3_OR_NEWER
            var camera = EditorUtility.EntityIdToObject(view.cameraId);
#else
            var camera = EditorUtility.InstanceIDToObject(view.cameraId);
#endif
            string cameraName = camera != null ? $"{camera.name} ({view.cameraId})" : $"Camera {view.cameraId}";
            if (!view.isShadow)
                return $"{cameraName}, split {view.splitIndex}";
#if UNITY_6000_3_OR_NEWER
            var light = EditorUtility.EntityIdToObject(view.lightId);
#else
            var light = EditorUtility.InstanceIDToObject(view.lightId);
#endif
            string lightName = light != null ? $"{light.name} ({view.lightId})" : $"Light {view.lightId}";
            return $"{lightName} (shadow), via {cameraName}";
        }

        // -1 is the scene-distance sentinel, so resolve it to the last camera's value rather than printing -1
        private static string DescribeMaxShadowDistance(RenderSignature sig)
        {
            if (sig.maxShadowDistance != BRGRenderer.kUseSceneShadowDistance)
                return sig.maxShadowDistance.ToString();

            float scene = BRGRenderer.HasInstance ? BRGRenderer.Instance.LastSceneShadowDistance : 0f;
            return scene > 0f ? $"{scene:0.##} (scene value)" : "scene value (unavailable)";
        }

        // mesh space, spanning every LOD mesh. the frustum and cascade tests use the extents against
        // the instance's o2w columns; the radius still drives the hzb footprint and the shadow capsule
        private static string DescribeCullBounds(BRGRenderer system, int protoIndex)
        {
            if (!system.TryGetPrototypeCullBounds(protoIndex, out var center, out float radius, out var extents))
                return "n/a (not cached yet)";
            return $"center=({center.x:F2}, {center.y:F2}, {center.z:F2})  "
                 + $"extents=({extents.x:F2}, {extents.y:F2}, {extents.z:F2})  radius={radius:F2}";
        }

        // resolved through the same helper the culling path uses, so the clamp is visible here too
        private static string DescribeImproperFrustumCull(RenderSignature sig)
        {
            float padding = BRGRenderer.ImproperShadowFrustumPadding(sig);
            return padding < 0f ? "Off" : $"On  padding={padding:F1}m";
        }

        // EditorGUILayout.Foldout takes no layout options, so its header background is capped short of
        // the window edge. same call with an explicitly stretched rect
        private static bool SectionFoldout(bool value, string label)
        {
            float prev = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 300f;
            var r = GUILayoutUtility.GetRect(0f, float.MaxValue,
                EditorGUIUtility.singleLineHeight, EditorGUIUtility.singleLineHeight,
                EditorStyles.foldoutHeader, GUILayout.ExpandWidth(true));

            bool folded = EditorGUI.Foldout(r, value, label, true, EditorStyles.foldoutHeader);
            EditorGUIUtility.labelWidth = prev;
            return folded;
        }

        private enum ViewBufferKind { Camera, Shadow, FadeState }

        private void DrawViewBufferFoldout(BRGInstancedRenderer.BRGRenderer system, ref bool foldout, string label, long totalBytes, ViewBufferKind kind)
        {
            foldout = EditorGUILayout.Foldout(foldout, $"{label}  {BRGInstancedRendererConfig.FormatBytes(totalBytes)}", true);
            if (!foldout) return;

            switch (kind)
            {
                case ViewBufferKind.Camera: system.GetCameraBufferEntries(_viewBufferEntries); break;
                case ViewBufferKind.Shadow: system.GetShadowBufferEntries(_viewBufferEntries); break;
                case ViewBufferKind.FadeState: system.GetFadeStateEntries(_viewBufferEntries); break;
            }

            if (_viewBufferEntries.Count == 0)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.LabelField("(none)");
                EditorGUI.indentLevel--;
                return;
            }

            EditorGUI.indentLevel++;
            foreach (var entry in _viewBufferEntries)
                EditorGUILayout.LabelField(entry.label, BRGInstancedRendererConfig.FormatBytes(entry.bytes));
            EditorGUI.indentLevel--;
        }

        private void DrawRangeWithCommands(BRGInstancedRenderer.BRGRenderer system, bool isShadow, int rangeIndex, string key)
        {
            _rangeFoldouts.TryGetValue(key, out bool expanded);
            expanded = EditorGUILayout.Foldout(expanded,
                $"Range [{rangeIndex}]  {system.DebugDescribeDrawRange(isShadow, rangeIndex)}", true);
            _rangeFoldouts[key] = expanded;
            if (expanded)
            {
                EditorGUI.indentLevel++;
                system.DebugGetDrawRangeSpan(isShadow, rangeIndex, out int begin, out int count);
                for (int c = begin; c < begin + count; c++)
                    EditorGUILayout.LabelField($"  cmd[{c}]", system.DebugDescribeDrawCommand(isShadow, c), EditorStyles.miniLabel);
                EditorGUI.indentLevel--;
            }
        }
    }
}
