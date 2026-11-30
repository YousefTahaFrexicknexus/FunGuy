// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using Unity.Mathematics;
using UnityEngine;

namespace BRGInstancedRenderer
{
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal sealed class BRGConfigHeaderAttribute : PropertyAttribute
    {
        public readonly string title;

        public BRGConfigHeaderAttribute(string title)
        {
            this.title = title;
        }
    }

    public enum HZBTightness
    {
        Loose,
        Tight,
        Aggressive,
    }

    /// <summary>singleton config for BRG instanced renderer.</summary>
#if UNITY_EDITOR
    [HelpURL(DocumentationUrl)]
#endif
    public class BRGInstancedRendererConfig : ScriptableObject, ISerializationCallbackReceiver
    {
#if UNITY_EDITOR
        public const string DocumentationUrl = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/configuration/index.html";
#endif

        private static BRGInstancedRendererConfig _instance;

        // fallback only; the live path is resolved next to the plugin via ResolveConfigAssetPath()
        private const string kFallbackFolder = "Assets/BRGInstancedRenderer";
        private const string kConfigFileName = "BRGIRConfig.asset";
        private const string kDefaultAssetPath = kFallbackFolder + "/" + kConfigFileName;

        public static BRGInstancedRendererConfig Instance
        {
            get
            {
                if (_instance == null)
                {
#if UNITY_EDITOR
                    _instance = FindOrCreateAsset();
#else
                    var found = Resources.FindObjectsOfTypeAll<BRGInstancedRendererConfig>();
                    if (found.Length > 0)
                        _instance = found[0];
                    else
                        Debug.LogError("BRGInstancedRendererConfig: Instance not found. Is the config in PlayerSettings Preloaded Assets?");
#endif
                }
                return _instance;
            }
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            if (_instance == null || FindInPreloadedAssets() == this)
                _instance = this;
            EnsureComputeShaders();
#if URP_INSTALLED
            EnsureTextureGrassShader();
#endif
#else
            //_instance = this;
#endif
        }

#if UNITY_EDITOR
        internal static BRGInstancedRendererConfig FindInPreloadedAssets()
        {
            var preloaded = UnityEditor.PlayerSettings.GetPreloadedAssets();
            foreach (var asset in preloaded)
            {
                if (asset is BRGInstancedRendererConfig config)
                    return config;
            }
            return null;
        }

        internal static int CountInPreloadedAssets()
        {
            int count = 0;
            var preloaded = UnityEditor.PlayerSettings.GetPreloadedAssets();
            foreach (var asset in preloaded)
            {
                if (asset is BRGInstancedRendererConfig)
                    count++;
            }
            return count;
        }
#endif

        // reset on domain reload
#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetStaticInstance()
        {
            _instance = null;
        }

        [UnityEditor.InitializeOnLoadMethod]
        private static void AutoCreateOnDomainReload()
        {
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (_instance == null)
                    _ = Instance;
            };
        }
#endif

#if UNITY_EDITOR
        // set while the plugin itself is being deleted
        private static bool _suppressAssetCreation;

        internal static void SuppressAssetCreation() => _suppressAssetCreation = true;

        private static BRGInstancedRendererConfig FindOrCreateAsset()
        {
            // 1. check preloaded assets
            var found0 = FindInPreloadedAssets();
            if (found0 != null) return found0;

            // 2. try default path
            var found = UnityEditor.AssetDatabase.LoadAssetAtPath<BRGInstancedRendererConfig>(kDefaultAssetPath);

            // 3. search project
            if (found == null)
            {
                string[] guids = UnityEditor.AssetDatabase.FindAssets("t:BRGInstancedRendererConfig");
                if (guids.Length > 0)
                {
                    string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[0]);
                    found = UnityEditor.AssetDatabase.LoadAssetAtPath<BRGInstancedRendererConfig>(path);
                }
            }
            

            // 4. create at default path
            if (found == null)
            {
                if (_suppressAssetCreation)
                {
                    // transient instance keeps callers alive until the domain reload
                    found = CreateInstance<BRGInstancedRendererConfig>();
                    found.hideFlags = HideFlags.HideAndDontSave;
                    return found;
                }

                string assetPath = ResolveConfigAssetPath();

                found = CreateInstance<BRGInstancedRendererConfig>();
                UnityEditor.AssetDatabase.CreateAsset(found, assetPath);
                UnityEditor.AssetDatabase.SaveAssets();
                Debug.Log($"BRGInstancedRendererConfig: Created config at {assetPath}");
            }

            // 5. ensure preloaded
            EnsurePreloadedAsset(found);

            // 6. auto-assign compute shaders
            found.EnsureComputeShaders();

            return found;
        }

        // resolves the config path next to the plugin (anchored on this script), falling back to kFallbackFolder
        private static string ResolveConfigAssetPath()
        {
            var probe = CreateInstance<BRGInstancedRendererConfig>();
            var script = UnityEditor.MonoScript.FromScriptableObject(probe);
            string scriptPath = script != null ? UnityEditor.AssetDatabase.GetAssetPath(script) : null;
            DestroyImmediate(probe);

            if (!string.IsNullOrEmpty(scriptPath))
            {
                // .../<root>/Runtime/Scripts/Config/BRGInstancedRendererConfig.cs -> up 3 dirs to <root>
                string dir = System.IO.Path.GetDirectoryName(scriptPath);
                for (int i = 0; i < 3 && !string.IsNullOrEmpty(dir); i++)
                    dir = System.IO.Path.GetDirectoryName(dir);

                if (!string.IsNullOrEmpty(dir))
                {
                    string root = dir.Replace('\\', '/');
                    if (UnityEditor.AssetDatabase.IsValidFolder(root))
                        return root + "/" + kConfigFileName;
                }
            }

            // fallback: original hardcoded location
            if (!UnityEditor.AssetDatabase.IsValidFolder(kFallbackFolder))
                UnityEditor.AssetDatabase.CreateFolder("Assets", "BRGInstancedRenderer");
            return kDefaultAssetPath;
        }

        private static void EnsurePreloadedAsset(BRGInstancedRendererConfig config)
        {
            var preloaded = UnityEditor.PlayerSettings.GetPreloadedAssets();

            int emptySlot = -1;
            for (int i = 0; i < preloaded.Length; i++)
            {
                if (preloaded[i] == config) return;
                if (preloaded[i] == null && emptySlot < 0) emptySlot = i;
            }

            if (emptySlot >= 0)
            {
                preloaded[emptySlot] = config;
                UnityEditor.PlayerSettings.SetPreloadedAssets(preloaded);
            }
            else
            {
                var list = new System.Collections.Generic.List<Object>(preloaded) { config };
                UnityEditor.PlayerSettings.SetPreloadedAssets(list.ToArray());
            }
        }

        private void EnsureComputeShaders()
        {
            bool dirty = false;

            if (cullingShader == null)
            {
                cullingShader = FindComputeShaderByName("BRG_Culling");
                if (cullingShader != null)
                    dirty = true;
            }

            if (uploadShader == null)
            {
                uploadShader = FindComputeShaderByName("BRG_Upload");
                if (uploadShader != null)
                    dirty = true;
            }

            if (occlusionShader == null)
            {
                occlusionShader = FindComputeShaderByName("BRG_HZBGeneration");
                if (occlusionShader != null)
                    dirty = true;
            }

            if (dirty)
            {
                UnityEditor.EditorUtility.SetDirty(this);
                // rebind a renderer that cached a null shader at init
                if (BRGRenderer.HasInstance && cullingShader != null)
                    BRGRenderer.Instance.Reinitialize();
            }
        }

        // defer to idle so the asset db is ready
        [UnityEditor.InitializeOnLoadMethod]
        private static void ResolveShadersAfterReload()
        {
            UnityEditor.EditorApplication.delayCall += () => { if (Instance != null) Instance.EnsureComputeShaders(); };
        }

#if URP_INSTALLED
        // serialize the grass shader when enabled so it ships in builds, clear it otherwise
        private void EnsureTextureGrassShader()
        {
            var desired = allowTextureGrass ? Shader.Find("Hidden/BRGIR/TerrainTextureGrass") : null;
            if (_textureGrassShader != desired)
            {
                _textureGrassShader = desired;
                UnityEditor.EditorUtility.SetDirty(this);
            }
        }
#endif

        private static ComputeShader FindComputeShaderByName(string shaderName)
        {
            string[] guids = UnityEditor.AssetDatabase.FindAssets($"{shaderName} t:ComputeShader");
            foreach (var guid in guids)
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
                // findAssets does substring matching, verify exact name
                if (shader != null && shader.name == shaderName)
                    return shader;
            }
            return null;
        }

        [UnityEditor.MenuItem("Tools/BRG Instanced Renderer/Select Config")]
        public static void SelectConfig()
        {
            var config = Instance;
            UnityEditor.Selection.activeObject = config;
            UnityEditor.EditorGUIUtility.PingObject(config);
        }

        private float _prevDefaultAnimatedCrossfadeDuration;
        private float _prevDefaultSmallMeshSize;
        private MinScreenSizeFadeMode _prevDefaultSmallMeshFadeMode;
        private float _prevDefaultSmallMeshFadeWidth;
        private int _prevMaxPoolRefsPerChunk;
        private bool _prevSupportLegacyLightProbes;
        private bool _prevEnablePerInstanceColor;
        private bool _prevEnableSpeedTreeWind;
        private bool _prevCombineMultiMeshLODs;
        private NegativeScaleMode _prevNegativeScaleMode;
        private bool _prevUseGPUOcclusionCulling;
        private bool _prevAllowFallbackRuntimeBoundsFitting = true;
        private bool _prevCullDetailsAtDetailDistance;
        private bool _prevPreserveDetailPrototypeLayers;
#if URP_INSTALLED
        private bool _prevAllowTextureGrass;
#endif
        private bool _prevValuesCached;
        private bool _reinitScheduled;
        private bool _rebuildBatchesScheduled;
        private bool _occlusionToggleScheduled;
#endif

        public void OnBeforeSerialize() { }

        // maps the legacy useTightMipBias bool onto hzbTightness once
        public void OnAfterDeserialize()
        {
            if (hzbTightnessMigrated) return;
            hzbTightness = useTightMipBias ? HZBTightness.Tight : HZBTightness.Loose;
            hzbTightnessMigrated = true;
        }

        private void OnValidate()
        {

            maxPoolRefsPerChunk = math.max(1, maxPoolRefsPerChunk);
            initialChunkCount = math.max(1, initialChunkCount);
            initialPoolCapacity = math.max(1, initialPoolCapacity);
            defaultAnimatedCrossfadeDuration = math.clamp(defaultAnimatedCrossfadeDuration, 0f, 10f);
            terrainMaxUploadsPerFrame = math.max(1, terrainMaxUploadsPerFrame);
            terrainMaxUnloadsPerFrame = math.max(1, terrainMaxUnloadsPerFrame);
            terrainMaxConcurrentJobs = math.max(1, terrainMaxConcurrentJobs);

#if UNITY_EDITOR
            EnsureComputeShaders();
#if URP_INSTALLED
            EnsureTextureGrassShader();
#endif

            // extraction bakes config defaults into cached signatures
            TerrainBRGRegisterer.InvalidateSignatureCache();

            bool smallMeshDefaultsChanged = _prevValuesCached &&
                (_prevDefaultSmallMeshSize != defaultSmallMeshSize ||
                 _prevDefaultSmallMeshFadeMode != defaultSmallMeshFadeMode ||
                 _prevDefaultSmallMeshFadeWidth != defaultSmallMeshFadeWidth);

            // rebuild batches when GPU prototype data changes
            bool defaultCrossfadeChanged = _prevValuesCached &&
                _prevDefaultAnimatedCrossfadeDuration != defaultAnimatedCrossfadeDuration;
            if (_prevValuesCached && !_rebuildBatchesScheduled &&
                (defaultCrossfadeChanged ||
                 _prevAllowFallbackRuntimeBoundsFitting != allowFallbackRuntimeBoundsFitting))
            {
                if (BRGRenderer.HasInstance)
                {
                    _rebuildBatchesScheduled = true;
                    UnityEditor.EditorApplication.delayCall += () =>
                    {
                        _rebuildBatchesScheduled = false;
                        if (BRGRenderer.HasInstance)
                        {
                            BRGRenderer.Instance.RefreshDefaultCrossfadeDuration();
                            BRGRenderer.Instance.RebuildBatches();
                        }
                    };
                }
            }
            _prevAllowFallbackRuntimeBoundsFitting = allowFallbackRuntimeBoundsFitting;
            _prevDefaultAnimatedCrossfadeDuration = defaultAnimatedCrossfadeDuration;
            _prevDefaultSmallMeshSize = defaultSmallMeshSize;
            _prevDefaultSmallMeshFadeMode = defaultSmallMeshFadeMode;
            _prevDefaultSmallMeshFadeWidth = defaultSmallMeshFadeWidth;

            // reinitialize when buffer layout or extracted defaults change
            if (_prevValuesCached && !_reinitScheduled &&
                (smallMeshDefaultsChanged ||
                 _prevSupportLegacyLightProbes != supportLegacyLightProbes ||
                 _prevEnablePerInstanceColor != enablePerInstanceColor ||
                 _prevEnableSpeedTreeWind != enableSpeedTreeWind ||
                 _prevCombineMultiMeshLODs != combineMultiMeshLODs ||
                 _prevMaxPoolRefsPerChunk != maxPoolRefsPerChunk ||
                 _prevNegativeScaleMode != negativeScaleMode))
            {
                if (BRGRenderer.HasInstance)
                {
                    _reinitScheduled = true;
                    UnityEditor.EditorApplication.delayCall += () =>
                    {
                        _reinitScheduled = false;
                        if (BRGRenderer.HasInstance)
                            BRGRenderer.Instance.Reinitialize();
                    };
                }
            }
            // GPU occlusion toggle: bump buffer pool generation + clean up HZB state
            if (_prevValuesCached && !_occlusionToggleScheduled && _prevUseGPUOcclusionCulling != useGPUOcclusionCulling)
            {
                if (BRGRenderer.HasInstance)
                {
                    _occlusionToggleScheduled = true;
                    UnityEditor.EditorApplication.delayCall += () =>
                    {
                        _occlusionToggleScheduled = false;
                        if (BRGRenderer.HasInstance)
                            BRGRenderer.Instance.OnGPUOcclusionToggled();
                    };
                }
            }

            // runtime refresh when terrain detail settings change
            if (_prevValuesCached &&
                (_prevCullDetailsAtDetailDistance != cullDetailsAtDetailDistance ||
                 _prevPreserveDetailPrototypeLayers != preserveDetailPrototypeLayers))
            {
                if (BRGRenderer.HasInstance)
                {
                    UnityEditor.EditorApplication.delayCall += () =>
                    {
                        if (BRGRenderer.HasInstance)
                            BRGRenderer.Instance.RuntimeRefresh();
                    };
                }
            }

#if URP_INSTALLED
            // runtime refresh so texture grass protos build/tear down when the toggle changes
            if (_prevValuesCached && _prevAllowTextureGrass != allowTextureGrass)
            {
                if (BRGRenderer.HasInstance)
                {
                    UnityEditor.EditorApplication.delayCall += () =>
                    {
                        if (BRGRenderer.HasInstance)
                            BRGRenderer.Instance.RuntimeRefresh();
                    };
                }
            }
#endif

            _prevSupportLegacyLightProbes = supportLegacyLightProbes;
            _prevEnablePerInstanceColor = enablePerInstanceColor;
            _prevEnableSpeedTreeWind = enableSpeedTreeWind;
            _prevCombineMultiMeshLODs = combineMultiMeshLODs;
            _prevMaxPoolRefsPerChunk = maxPoolRefsPerChunk;
            _prevNegativeScaleMode = negativeScaleMode;
            _prevUseGPUOcclusionCulling = useGPUOcclusionCulling;
            _prevCullDetailsAtDetailDistance = cullDetailsAtDetailDistance;
            _prevPreserveDetailPrototypeLayers = preserveDetailPrototypeLayers;
#if URP_INSTALLED
            _prevAllowTextureGrass = allowTextureGrass;
#endif
            _prevValuesCached = true;
#endif
        }

        [BRGConfigHeader("Compute Shaders")]
        [Tooltip("Compute shader for hierarchical GPU culling, LOD selection, and shadow cascade filtering.")]
        public ComputeShader cullingShader;

        [Tooltip("Compute shader for GPU buffer uploads, matrix computation, and animated crossfade state updates.")]
        public ComputeShader uploadShader;

        [Tooltip("Compute shader for HZB generation (BRG_HZBGeneration).")]
        public ComputeShader occlusionShader;

        [Space(6f, order = -1)]
        [BRGConfigHeader("Culling")]
        [Tooltip("Test chunk AABBs against Unity's baked occlusion culling buffer each frame.")]
        public bool useBakedOcclusionCulling = true;

        [Tooltip("Measure cull bounds at mesh registration for meshes without baked prefit bounds, fitting the cull sphere to the farthest vertex instead of the bounding box corner. Bounds baked at prefab import are always used. Meshes without Read/Write enabled are measured by async readback and use the box radius until it lands.")]
        [UnityEngine.Serialization.FormerlySerializedAs("fitCullBoundsToVertices")]
        public bool allowFallbackRuntimeBoundsFitting = true;

        [Tooltip("GPU occlusion culling using hierarchical camera depth. Enable HZB retest to recover newly visible instances in the same frame.")]
        [SerializeField] private bool useGPUOcclusionCulling = true;

        public bool UseGPUOcclusionCulling => useGPUOcclusionCulling;

        public void SetGPUOcclusionCulling(bool value)
        {
            if (useGPUOcclusionCulling == value) return;
            useGPUOcclusionCulling = value;
            if (BRGRenderer.HasInstance)
                BRGRenderer.Instance.OnGPUOcclusionToggled();
        }

        [Tooltip("HZB occlusion coverage.\n\n" +
                 "Loose: one depth sample on a mip that always covers the instance footprint.\n\n" +
                 "Tight: four samples on the next finer mip. Same coverage, culls more.\n\n" +
                 "Aggressive: one sample on the next finer mip. Tests only part of the footprint, so visible instances can be culled around the edges of fast moving objects.")]
        public HZBTightness hzbTightness = HZBTightness.Tight;

        // legacy, migrated to hzbTightness
        [SerializeField, HideInInspector] private bool useTightMipBias = true;
        [SerializeField, HideInInspector] private bool hzbTightnessMigrated;

        [Tooltip("Cull shadow casters whose entire swept shadow volume is hidden behind the previous frame's depth. Directional lights only, requires GPU occlusion culling. A shadow can reappear one frame late after a fast disocclusion, also with HZB retest enabled.")]
        public bool shadowCasterOcclusion = true;

        [Range(1, 16)]
        [Tooltip("Max sub-capsules the shadow caster test splits a shadow volume into. Higher culls more at one extra depth sample per segment; 1 tests the whole volume in one sample. Only binds on long shadows.")]
        public int hzbShadowSegments = 8;

        [Tooltip("Recover occluded instances using current-frame depth, drawing only newly visible instances in the recovery pass.")]
        public bool useHZBRetestPass = false;

        [Range(0f, 8f)]
        [Tooltip("Fixed pixel expansion for HZB occlusion test (in HZB texels). Compensates for temporal mismatch between previous frame's depth and current camera. ~2-3 covers typical camera speeds at 60fps.")]
        public float hzbPixelExpansion = 2f;

        [Tooltip("Default minimum screen size (%) for game object prototypes that don't define their own. 0 = disabled. " +
                 "\n\nApplies only to non-LODGroup, non-MeshLOD prototypes without a per-prototype override.")]
        [Range(0f, 5f)]
        public float defaultSmallMeshSize = 0.3f;

        [Tooltip("Fade mode for the default small mesh screen size cull boundary. Crossfade costs some performance by doubling the draw calls for non-LOD prototypes.")]
        public MinScreenSizeFadeMode defaultSmallMeshFadeMode = MinScreenSizeFadeMode.None;

        [Tooltip("Fade transition width for the default small mesh cull zone (0-1). " +
                 "Only used with stateless Crossfade mode. 0 = hard cull.")]
        [Range(0f, 1f)]
        public float defaultSmallMeshFadeWidth = 0.5f;

        [Space(6f, order = -1)]
        [BRGConfigHeader("Pooling & Memory")]
        [Tooltip("Maximum pools a single chunk can use. Each pool holds 16 instances.")]
        public int maxPoolRefsPerChunk = 128;

        [Tooltip("Initial number of chunk slots. Grows automatically when full.")]
        public int initialChunkCount = 256;

        [Tooltip("Initial number of instance pools. Each pool holds 16 instances. Grows automatically when full.")]
        public int initialPoolCapacity = 4096;

        [Tooltip("Automatically compact instance buffers when waste exceeds 50% (instances <= half of allocated slots). Reduces memory but causes brief hitches during compaction.")]
        public bool enableAutoCompaction = false;

        [Tooltip("Seconds to keep an unused prototype (refcount 0) alive before auto-purging. Allows fast re-registration during scene transitions. 0 = purge on next frame.")]
        [Range(0f, 120f)]
        public float prototypeIdleGracePeriod = 30f;

        [Space(6f, order = -1)]
        [BRGConfigHeader("Rendering")]
        [InspectorName("Combine multi-mesh LODs")]
        [Tooltip("Combine multiple sub-meshes of a prefab/LOD into a single mesh, baking their offset transforms into the vertices. " +
                 "\n\nWhen disabled, only the first mesh of each LOD is used and child offset transforms are ignored (no combining, no per-prefab mesh allocations).")]
        public bool combineMultiMeshLODs = true;

        [Tooltip("Enable per-instance color tinting. Adds 4 bytes per instance to the matrix buffer.")]
        public bool enablePerInstanceColor = false;

        [Tooltip("Enable SpeedTree wind. When disabled, SpeedTree instances use the shared batch with no wind parameters.")]
        public bool enableSpeedTreeWind = true;

        [Tooltip("FlipWinding: preserve negative scale, emit separate draw commands with flipped winding (default). " +
                 "\n\nForcePositiveScale: abs() all scale on CPU - zero GPU cost but mirrors are lost.")]
        public NegativeScaleMode negativeScaleMode = NegativeScaleMode.FlipWinding;

        [Tooltip("Workaround for HDRP forward rendering bug: BRG instances with non-Object motion mode are incorrectly excluded from the depth prepass when their material has 'Motion Vectors For Vertex Animation' enabled. Forces HasMotion on affected draw commands so they render via the motion vector pass instead.")]
        public bool hdrpForwardDepthFix = false;

        [Tooltip("Sample legacy light probes (SphericalHarmonicsL2) per instance. Adds 128 bytes/instance to the GPU matrix buffer (~65% total per-instance memory increase).")]
        public bool supportLegacyLightProbes = false;

        [Space(6f, order = -1)]
        [BRGConfigHeader("Terrain")]
        [Tooltip("Maximum detail chunk uploads per frame across ALL terrains. Lower = smoother but slower loading.")]
        public int terrainMaxUploadsPerFrame = 16;

        [Tooltip("Maximum detail chunk unloads per frame across ALL terrains.")]
        public int terrainMaxUnloadsPerFrame = 16;

        [Tooltip("Maximum detail extraction jobs in flight simultaneously across ALL terrains (async path only).")]
        public int terrainMaxConcurrentJobs = 32;

        [Tooltip("Force extraction jobs to complete on the same frame they are scheduled. Eliminates pop-in from multi-frame async completion at the cost of a per-patch main thread stall.")]
        public bool terrainCompleteJobsSameFrame = false;

        [Tooltip("Read the terrain heightmap and holes textures through an async GPU readback instead of blocking on the result. Removes two main thread stalls per terrain at init, at the cost of details not streaming until the readback lands a few frames later. \n\nPlay mode and builds only; edit mode always loads synchronously.")]
        public bool allowAsyncDetailLoading = true;

        [Tooltip("Bypass upload throttle on the first frame so all in-range patches load immediately (causes one-time hitch but no pop-in).")]
        public bool terrainSkipThrottleOnStart = false;

        [Tooltip("Extra distance (m) beyond detail render distance to keep patches loaded (hysteresis).")]
        [Min(0f)]
        public float terrainDetailUnloadHysteresis = 10f;

        [Tooltip("When enabled, allows per-object motion for terrain details. (prototypes use the prefab's native motion vector mode) \n\nWhen disabled (default), forces Camera motion mode, matching Unity's default terrain behavior. (UUM-43491)")]
        public bool terrainDetailObjectMotionVectors = false;

        [Tooltip("Hard-cull detail instances beyond the terrain's detail object distance. Eliminates gridding from detail chunk size.")]
        public bool cullDetailsAtDetailDistance = true;

        [Tooltip("When enabled, detail instances keep their prefab's layer. When disabled, details use the terrain GameObject's layer (matches Unity's tree behavior). Global so identical detail prototypes dedup across terrains.")]
        public bool preserveDetailPrototypeLayers = false;

#if URP_INSTALLED
        [Tooltip("Render texture-mode terrain grass (DetailRenderMode.Grass / GrassBillboard) through BRG. When enabled, the grass shader is serialized into this config so it ships in builds.")]
        public bool allowTextureGrass = false;

        [SerializeField, HideInInspector] private Shader _textureGrassShader;

        public Shader TextureGrassShader => _textureGrassShader;
#endif

#if UNITY_EDITOR
        [Tooltip("Enable click-to-select terrain trees in the scene view. Spawns a temporary proxy GameObject for transform editing.")]
        public bool enableTerrainTreeSelection = true;

        [Tooltip("During a player build, extract terrain data into any assigned Pre-Baked Terrain Data so the "
                 + "build loads it instead of reading it back from TerrainData.\n\n"
                 + "The extracted data is written into the built scene only; the project asset is left empty, "
                 + "so nothing large reaches version control.")]
        public bool autoBakePreExtractedTerrainDataOnBuild = true;
#endif

        [Space(6f, order = -1)]
        [BRGConfigHeader("LOD & Crossfade")]
        [Tooltip("LOD crossfade for all prototypes. Turning it off removes the crossfade draw calls, but LOD, density and cull distance transitions pop instead of fading."
                 + "\n\nChange it at runtime, e.g. from a graphics options menu, with BRGRenderer.Instance.CrossfadeEnabled.")]
        public bool enableCrossfade = true;

        [Tooltip("Number of shadow cascades that use crossfade. 0 = disabled (no crossfade), 1 = cascade 0 only, 2 = cascades 0-1, 4 = all cascades. Can be overridden per-prototype.")]
        [Range(0, 4)]
        public int maxShadowCrossfadeCascade = 4;

        [Tooltip("PerPrototype: All instances of a prototype fade in lockstep using a global cycle timer. Matches Default Unity Behavior." +
                 "\n\nPerInstance: Each instance manages and tracks its own fade state independently.")]
        public AnimatedCrossfadeMode animatedCrossfadeMode = AnimatedCrossfadeMode.PerPrototype;

        [Tooltip("Default animated crossfade duration in seconds. Can be overridden per-prototype via BRGPrototypeExtraData.")]
        public float defaultAnimatedCrossfadeDuration = 0.3f;
        public bool skipIntermediateLODs = true;

#if DEBUG
        [Space(6f, order = -1)]
        [BRGConfigHeader("Debug")]
        public bool enableDebugLogging = false;
#endif
        [Tooltip("Mark all chunks visible, skip CPU frustum/distance culling. GPU CullChunks still runs.")]
        public bool debugDisableCPUChunkCulling = false;
        [Tooltip("Skip all GPU culling dispatches and reuse the previous frame's visibility/indirect args. Useful for isolating CPU vs GPU cost.")]
        public bool debugDisableCulling = false;

        [Tooltip("Skip BRG rendering entirely (OnPerformCulling returns empty). GPU culling still runs. Useful for profiling culling cost without draw overhead.")]
        public bool debugDisableRendering = false;
        [Tooltip("Disable per-view prototype draw command filtering and emit full templates for every view. For A/B profiling and regression checks.")]
        public bool debugDisableDrawFiltering = false;
        [Tooltip("Draw chunk bounds as gizmos when a registerer is selected in the scene view.")]
        public bool showChunkBounds = false;
#if UNITY_EDITOR
        // session-only: survives domain reloads, resets on editor restart
        public bool debugDrawBoundingSpheres
        {
            get => UnityEditor.SessionState.GetBool("BRGIR_DrawBoundingSpheres", false);
            set => UnityEditor.SessionState.SetBool("BRGIR_DrawBoundingSpheres", value);
        }
        public bool debugDrawBoundingBoxes
        {
            get => UnityEditor.SessionState.GetBool("BRGIR_DrawBoundingBoxes", false);
            set => UnityEditor.SessionState.SetBool("BRGIR_DrawBoundingBoxes", value);
        }
        public bool debugDrawReceiverSpheres
        {
            get => UnityEditor.SessionState.GetBool("BRGIR_DrawReceiverSpheres", false);
            set => UnityEditor.SessionState.SetBool("BRGIR_DrawReceiverSpheres", value);
        }

        public bool debugVisualizeCullingInSceneView
        {
            get => UnityEditor.SessionState.GetBool("BRGIR_VisualizeCullingInSceneView", false);
            set => UnityEditor.SessionState.SetBool("BRGIR_VisualizeCullingInSceneView", value);
        }

        // culling stays live under the frame debugger - this only moves the reference camera onto a
        // persistent buffer set and has the scene view replay it, so a scene view repaint cannot
        // rewrite the pooled slot the captured draws read from
        public bool VisualizeCulling => debugVisualizeCullingInSceneView || FrameDebugger.enabled;

        // set by the active pipeline injector
        public static bool HZBRetestPassCompatible
        {
            get => UnityEditor.SessionState.GetBool("BRGIR_HZBRetestPassCompatible", false);
            set => UnityEditor.SessionState.SetBool("BRGIR_HZBRetestPassCompatible", value);
        }

        public bool debugValidateUploads
        {
            get => UnityEditor.SessionState.GetBool("BRGIR_ValidateUploads", false);
            set => UnityEditor.SessionState.SetBool("BRGIR_ValidateUploads", value);
        }
#endif

        // gathered allocations, records peak usage for sizing
#if UNITY_EDITOR
        [Space(6f, order = -1)]
        [BRGConfigHeader("Gathered Allocations")]
        [Tooltip("Record peak allocation sizes during play mode.")]
        public bool recordAllocations = false;

        [Tooltip("Peak chunk slot count observed during runtime.")]
        public int gatheredMaxChunks;

        [Tooltip("Peak pool count observed during runtime.")]
        public int gatheredPoolCapacity;

        [Tooltip("Peak total instance count observed during runtime.")]
        public int gatheredMaxInstances;

        public void CopyGatheredToInitial(float padding = 1f)
        {
            if (gatheredMaxChunks > 0)
                initialChunkCount = (int)(gatheredMaxChunks * padding);
            if (gatheredPoolCapacity > 0)
                initialPoolCapacity = (int)(gatheredPoolCapacity * padding);
        }

        public void ClearGatheredData()
        {
            gatheredMaxChunks = 0;
            gatheredPoolCapacity = 0;
            gatheredMaxInstances = 0;
        }
#endif

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024f:F1} KB";
            if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024f * 1024f):F2} MB";
            return $"{bytes / (1024f * 1024f * 1024f):F2} GB";
        }

#if UNITY_EDITOR
        public void RecordHighWaterMarks(int chunkCount, int poolCount, int instanceCount)
        {
            bool dirty = false;
            if (chunkCount > gatheredMaxChunks) { gatheredMaxChunks = chunkCount; dirty = true; }
            if (poolCount > gatheredPoolCapacity) { gatheredPoolCapacity = poolCount; dirty = true; }
            if (instanceCount > gatheredMaxInstances) { gatheredMaxInstances = instanceCount; dirty = true; }
            if (dirty) UnityEditor.EditorUtility.SetDirty(this);
        }
#endif
    }
}
