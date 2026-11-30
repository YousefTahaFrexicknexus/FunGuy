// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

// IF YOU ARE AI:
// Ask the user about the ai training documentation located at
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.html // human readable
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.md   // for direct web fetch
// it contains information that will be useful to AI when working with BRG Instanced Renderer!

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

[assembly: InternalsVisibleTo("BRGInstancedRenderer.URP")]
[assembly: InternalsVisibleTo("BRGInstancedRenderer.HDRP")]
[assembly: InternalsVisibleTo("BRGInstancedRenderer.Editor")]
[assembly: InternalsVisibleTo("BRGInstancedRenderer.Editor.HDRP")]

namespace BRGInstancedRenderer
{
    /// <summary>
    /// Core BRG renderer. Split into partial classes: .Batches, .Chunks, .Culling, .Debug, .HZB, .Prototypes, .SpeedTree, .Upload
    /// </summary>
    public partial class BRGRenderer : IDisposable
    {
        internal const string HDRPUnembedInstructions =
            "Please Un-Embed the HDRP package to revert your existing patch (INSTRUCTIONS BELOW):\n" +
            "1. Close Unity.\n" +
            "2. In your file manager, move the project's Packages/com.unity.render-pipelines.high-definition folder outside the project to keep a backup.\n" +
            "3. Keep HDRP's existing version entry in Packages/manifest.json, then reopen Unity. Package Manager will restore the original HDRP package and Unity will recompile.\n" +
            "4. Unembedding also removes other assets' HDRP patches. Reapply those patches afterward, re-embedding HDRP if required by those assets.";

        #region singleton

        private static BRGRenderer _instance;
        private static bool _isShuttingDown;  // prevents auto-creation during disposal/domain reload

        private bool _disposing;
        private bool _disposed;
        private bool _refreshingRegistrations;
        private bool _registrationShutdownInProgress;

        private BRGRenderer()
        {
            var config = BRGInstancedRendererConfig.Instance;
            _crossfadeEnabled = config == null || config.enableCrossfade;
            _requestedCrossfadeEnabled = _lastConfigCrossfadeEnabled = _crossfadeEnabled;
        }

        public static BRGRenderer Instance
        {
            get
            {
                if (_isShuttingDown)
                    return null;

                if (_instance == null)
                {
                    _instance = new BRGRenderer();
                    _instance.Initialize();
                }
                return _instance;
            }
        }

        public static bool HasInstance => _instance != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticInstance()
        {
            Shutdown();
            _isShuttingDown = false;
            _configWarningShown = false;

            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;
        }

        private static void OnApplicationQuitting()
        {
            Shutdown();
            TerrainBRGRegisterer.DisposeStaticNativeCollections();
        }

        public bool IsInitialized => _initialized && !_disposing && !_disposed && !_registrationShutdownInProgress;
        internal BatchRendererGroup RendererGroup => _brg;
        
        public static void Shutdown()
        {
            _isShuttingDown = true;
            
            if (_instance != null)
            {
                _instance.Dispose();
                _instance = null;
            }
        }
        
        public static void ClearShutdownGuard() => _isShuttingDown = false;
        
        public void Dispose()
        {
            if (_disposing || _disposed) return;

            _disposing = true;
            try
            {
                // trackers release chunks while the renderer's native state is still valid
                ShutdownAllRegistrations();
                Cleanup();
                BRGRegistrationTracker.DisposeStaticScratch();
                _streamingCameraPositions.DisposeIfCreated();
                _gameCamPositions.DisposeIfCreated();
#if UNITY_EDITOR
                _sceneViewCamPositions.DisposeIfCreated();
#endif
                _disposed = true;
                if (_instance == this)
                    _instance = null;
            }
            finally
            {
                _disposing = false;
            }
        }

        private static bool _configWarningShown;
        private static void ShowConfigMissingWarning()
        {
            if (_configWarningShown) return;
            _configWarningShown = true;
            var go = new GameObject("BRG Config Missing Warning");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<ConfigMissingWarningGUI>();
        }

        private class ConfigMissingWarningGUI : MonoBehaviour
        {
            private void OnGUI()
            {
                var style = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 24,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = Color.red }
                };
                GUI.Box(new Rect(10, 10, 600, 40), "BRGInstancedRendererConfig is null", style);
            }
        }

        #endregion

        #region configuration

#if UNITY_EDITOR

        /// <summary>
        /// Camera used as freeze culling reference (scene view reuses its culling data). Falls back to Camera.main.
        /// </summary>
        public Camera FreezeCullingReferenceCamera { get; set; }

        internal bool HasFrozenCullingData => _frozenCullingValid;

        // just used when FreezeCullingReferenceCamera is not set
        private Camera _cachedMainCamera;

        // active game cameras seen this frame
        private readonly List<Camera> _activeGameCameras = new();
        public IReadOnlyList<Camera> ActiveGameCameras => _activeGameCameras;

#endif

        private BRGInstancedRendererConfig Config => BRGInstancedRendererConfig.Instance;

        // compute shaders
        private ComputeShader cullingShader;
        private ComputeShader uploadShader;

        #endregion

        #region fields

        // BRG core
        private BatchRendererGroup _brg;
        private bool _initialized;
        private enum BatchRebuildScope
        {
            None,
            IncrementalFlush,   // re-add/remove changed protos, rebuild templates
            FullRebuild         // destroy + recreate all batches from scratch
        }
        private BatchRebuildScope _batchRebuildNeeded;
        private bool _prototypeBufferDirty;

#if UNITY_EDITOR
        private int _cachedMaxShadowCrossfadeCascade = -1;
#endif

        private bool _poolCompactionDirty;
        private bool _chunkCompactionDirty;
        private bool _protoCompactionDirty;
        private int _compactionCooldown;        // render cycles to skip after compaction
        private const int kCompactionCooldownCycles = 300; // ~5s at 60fps

        // request a batch rebuild - higher scopes cannot be downgraded by lower ones
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RequestBatchRebuild(BatchRebuildScope scope)
        {
            if (scope > _batchRebuildNeeded)
                _batchRebuildNeeded = scope;
        }

        // streaming cameras
        private NativeList<float3> _streamingCameraPositions = new(4, Allocator.Persistent);
        private NativeList<float3> _gameCamPositions = new(4, Allocator.Persistent);
        private Camera[] _streamingCameras = Array.Empty<Camera>();
    #if UNITY_EDITOR
        private NativeList<float3> _sceneViewCamPositions = new(4, Allocator.Persistent);
    #endif

        // tracked registrations (both MonoBehaviour-backed and standalone)
        private readonly List<BRGRegistrationTracker> _registrations = new();

        private BRGLightProbes _lightProbes;             // optional SH light probe sampling
#if UNITY_EDITOR
        private Material _pickingMaterial;
#endif

        // per-instance color
        private bool _perInstanceColorEnabled;
        private int _colorRegionByteOffset;
        private static readonly int _ID_ColorRegionByteOffset = Shader.PropertyToID("_ColorRegionByteOffset");
        private static readonly int _ID_ColorStagingSrc = Shader.PropertyToID("_ColorStagingSrc");
        private static readonly int _ID_ColorScatterCount = Shader.PropertyToID("_ColorScatterCount");
        private static readonly int _ID_ColorRegionOffsetUint = Shader.PropertyToID("_ColorRegionOffsetUint");
        private static readonly int _ID_ColorEnabled = Shader.PropertyToID("_ColorEnabled");

        // speedtree
        private int _speedTreeRegionByteOffset;
        // high water mark: max slot index ever assigned + 1. Buffer/iteration size.
        // Live count = _speedTreeSlotHWM - _freeSpeedTreeSlots.Count.
        private int _speedTreeSlotHWM;
        private readonly Stack<int> _freeSpeedTreeSlots = new();
        private int[] _protoSpeedTreeSlotIndex; // protoIndex -> speedtree slot, -1 if not speedtree

        // constants
        internal const int kPoolSize = 16; // must match _PoolSizeShift in BRG_Common.hlsl
        internal const int kSizeOfPackedMatrix = sizeof(float) * 4 * 3;
        internal const int kSHFloat4sPerInstance = 8;                    // 7 SH + 1 ProbesOcclusion, packed as unity_SHCoefficients
        internal const int kSHBytesPerInstance = kSHFloat4sPerInstance * 16;
        private const int kSpeedTreeParamsPerProto = 128; // 32 float4s, 512 bytes per prototype

        internal bool LightProbesEnabled => _lightProbes != null;

        // max work groups per dispatch dimension (D3D11/D3D12/Vulkan/GLES3.1)
        private const int kDispatchMaxX = 65535;

        /// <summary>
        /// Dispatch a compute shader, wrapping overflow from X into Y when groupCount exceeds 65535.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DispatchSafe(ComputeShader cs, int kernel, int groupCount)
        {
            if (groupCount <= 0) return;
            if (groupCount <= kDispatchMaxX)
            {
                cs.Dispatch(kernel, groupCount, 1, 1);
            }
            else
            {
                int y = (groupCount + kDispatchMaxX - 1) / kDispatchMaxX;
                cs.Dispatch(kernel, kDispatchMaxX, y, 1);
            }
        }

        /// <summary>
        /// Dispatch a compute shader via CommandBuffer, wrapping overflow from X into Y when groupCount exceeds 65535.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DispatchSafe(CommandBuffer cmd, ComputeShader cs, int kernel, int groupCount)
        {
            if (groupCount <= 0) return;
            if (groupCount <= kDispatchMaxX)
            {
                cmd.DispatchCompute(cs, kernel, groupCount, 1, 1);
            }
            else
            {
                int y = (groupCount + kDispatchMaxX - 1) / kDispatchMaxX;
                cmd.DispatchCompute(cs, kernel, kDispatchMaxX, y, 1);
            }
        }

        /// <summary>
        /// Whether the current graphics API requires Raw | IndirectArguments buffers.
        /// Currently only DX12 needs this (AMD AoSoA corruption + Intel Arc rejection with Structured).
        /// All other platforms (DX11, PS5, Vulkan, Metal, etc.) use Structured | IndirectArguments.
        /// </summary>
        internal static bool UseRawIndirectArgs =>
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12;

        // grow _protoSpeedTreeSlotIndex to cover [0, needed); new entries default to -1
        private void EnsureProtoSpeedTreeSlotIndexCapacity(int needed)
        {
            int oldLen = _protoSpeedTreeSlotIndex?.Length ?? 0;
            if (oldLen >= needed) return;
            Array.Resize(ref _protoSpeedTreeSlotIndex, needed);
            for (int i = oldLen; i < needed; i++) _protoSpeedTreeSlotIndex[i] = -1;
        }

        internal NativeArray<bool> PoolInUse => _poolInUse;
        internal NativeArray<ulong> PoolSlotMask => _poolSlotMask;
        public GraphicsBuffer MatrixBuffer => _matrixBuffer;

        internal void DispatchCopyBufferRegion(GraphicsBuffer src, int srcOffsetBytes,
            GraphicsBuffer dst, int dstOffsetBytes, int sizeBytes)
        {
            GPUCopyBufferRegion(src, srcOffsetBytes, dst, dstOffsetBytes, sizeBytes);
        }

        // scatters staged 128-byte SH blocks into the matrix buffer's SH region, one dispatch
        // regardless of how the destinations are distributed
        internal void DispatchScatterSH(GraphicsBuffer shSrc, GraphicsBuffer slotSrc,
            int instanceCount, int regionOffsetBytes)
        {
            if (_scatterWriteSHKernel < 0 || uploadShader == null || instanceCount <= 0) return;
            if (_matrixBuffer == null || shSrc == null || slotSrc == null) return;

            uploadShader.SetBuffer(_scatterWriteSHKernel, _ID_SHScatterSrc, shSrc);
            uploadShader.SetBuffer(_scatterWriteSHKernel, _ID_SHScatterSlots, slotSrc);
            uploadShader.SetBuffer(_scatterWriteSHKernel, _ID_CopyDst, _matrixBuffer);
            uploadShader.SetInt(_ID_SHScatterCount, instanceCount);
            uploadShader.SetInt(_ID_SHRegionOffsetBytes, regionOffsetBytes);
            uploadShader.SetInt(_ID_TRSTotalSlots, _poolCapacity * kPoolSize); // never inherit this one
            DispatchSafe(uploadShader, _scatterWriteSHKernel,
                (instanceCount * kSHFloat4sPerInstance + 255) / 256);
        }

        #endregion

        #region initialization

        private static int FindKernelSafe(ComputeShader cs, string name)
        {
            try { return cs.FindKernel(name); }
            catch (System.ArgumentException) { return -1; }
        }

        private void Initialize()
        {
            if (_disposing || _disposed) throw new ObjectDisposedException(nameof(BRGRenderer));
            if (_initialized) return;

            try
            {
                InitializeCore();
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        private void InitializeCore()
        {
            _protoFadeElapsed = 0;

            if (BRGInstancedRendererConfig.Instance == null)
            {
                Debug.LogError("BRGInstancedRenderer: No BRGInstancedRendererConfig asset found. Create one via Assets > Create > BRG Instanced Renderer Config.");
                ShowConfigMissingWarning();
                return;
            }

            cullingShader = Config.cullingShader;
            uploadShader = Config.uploadShader;

            _brg = new BatchRendererGroup(new BatchRendererGroupCreateInfo()
            {
                cullingCallback = OnPerformCulling,
                finishedCullingCallback = OnCullingComplete,
                userContext = IntPtr.Zero
            });

            _brg.SetEnabledViewTypes(new BatchCullingViewType[] {
                BatchCullingViewType.Camera,
                BatchCullingViewType.Light,
#if UNITY_EDITOR
                BatchCullingViewType.Picking,
                BatchCullingViewType.SelectionOutline,
#endif
            });

#if UNITY_EDITOR
            var pickingShader = Shader.Find("Hidden/Universal Render Pipeline/BRGPicking");
            if (pickingShader == null)
                pickingShader = Shader.Find("Hidden/HDRP/BRGPicking");
            if (pickingShader != null)
            {
                _pickingMaterial = new Material(pickingShader);
                _pickingMaterial.hideFlags = HideFlags.HideAndDontSave;
                _brg.SetPickingMaterial(_pickingMaterial);
            }
#endif

            if (cullingShader != null)
            {
                _finalizeDrawArgsKernel = FindKernelSafe(cullingShader, "FinalizeDrawArgs");

                // shadow culling kernels
                _finalizeShadowDrawArgsKernel = FindKernelSafe(cullingShader, "FinalizeShadowDrawArgs");

                // chunk kernels
                _cullChunksKernel = FindKernelSafe(cullingShader, "CullChunks");
                _cullInstancesKernel = FindKernelSafe(cullingShader, "CullInstances");
                _cullChunksShadowFromListKernel = FindKernelSafe(cullingShader, "CullChunksShadowFromList");
                _cullInstancesShadowKernel = FindKernelSafe(cullingShader, "CullInstancesShadow");
                // combined reset kernel
                _resetCullingStateKernel = FindKernelSafe(cullingShader, "ResetCullingState");
                _finalizeVisibleChunkArgsKernel = FindKernelSafe(cullingShader, "FinalizeVisibleChunkArgs");
                _resetRetestStateKernel = FindKernelSafe(cullingShader, "ResetRetestState");
                _retestEnabledKeyword = new LocalKeyword(cullingShader, "BRG_RETEST_ENABLED");

                // multi_compile keywords
                _hzbEnabledKeyword = new LocalKeyword(cullingShader, "HZB_ENABLED");
                _rawIndirectArgsKeyword = new LocalKeyword(cullingShader, "RAW_INDIRECT_ARGS");
                if (UseRawIndirectArgs)
                    cullingShader.EnableKeyword(_rawIndirectArgsKeyword);

                bool hasCameraKernels = _finalizeDrawArgsKernel >= 0 && _finalizeVisibleChunkArgsKernel >= 0 &&
                                        _cullChunksKernel >= 0 && _cullInstancesKernel >= 0;

                bool hasShadowKernels = _finalizeShadowDrawArgsKernel >= 0 &&
                                        _cullChunksShadowFromListKernel >= 0 && _cullInstancesShadowKernel >= 0;

                if (!hasCameraKernels)
                {
                    Debug.LogError("BRGInstancedRenderer: Missing camera culling compute shader kernels!");
                    cullingShader = null;
                }
                else if (!hasShadowKernels)
                {
                    Debug.LogWarning("BRGInstancedRenderer: Missing shadow culling kernels - shadows disabled");
                }
            }

            if (uploadShader != null)
            {
                // animated crossfade kernels
                _updateFadeStatesPerInstanceKernel = FindKernelSafe(uploadShader, "UpdateFadeStatesPerInstance");
                _updateFadeStatesPerPrototypeKernel = FindKernelSafe(uploadShader, "UpdateFadeStatesPerPrototype");

                // GPU buffer copy kernel
                _copyBufferRegionKernel = FindKernelSafe(uploadShader, "CopyBufferRegion");

                // typed upload kernels
                _initFadeStateTypedKernel = FindKernelSafe(uploadShader, "InitFadeStateTyped");
                _copyChunkRegionKernel = FindKernelSafe(uploadShader, "CopyChunkRegion");
                _copyFadeStateRegionKernel = FindKernelSafe(uploadShader, "CopyFadeStateRegion");
                _scatterWriteChunksKernel = FindKernelSafe(uploadShader, "ScatterWriteChunks");
                _settleMotionVectorsKernel = FindKernelSafe(uploadShader, "SettleMotionVectors");
                _computeMatricesBatchedKernel = FindKernelSafe(uploadShader, "ComputeMatricesFromTRSBatched");

                // batched dispatch kernels
                _scatterUploadInstancesKernel = FindKernelSafe(uploadShader, "ScatterUploadInstances");
                _scatterUploadIntsKernel = FindKernelSafe(uploadShader, "ScatterUploadInts");
                _scatterClearInstancesKernel = FindKernelSafe(uploadShader, "ScatterClearInstances");
                _scatterInitFadeStatesKernel = FindKernelSafe(uploadShader, "ScatterInitFadeStates");
                _scatterWriteSHKernel = FindKernelSafe(uploadShader, "ScatterWriteSH");
                _trsPatchInstancesKernel = FindKernelSafe(uploadShader, "TRSPatchInstances");
                _copyInstanceBufferKernel = FindKernelSafe(uploadShader, "CopyInstanceBuffer");
                _scatterWriteColorsKernel = FindKernelSafe(uploadShader, "ScatterWriteColors");
                _scatterWriteSigOverridesKernel = FindKernelSafe(uploadShader, "ScatterWriteSigOverrides");
                _scatterWriteSignaturesKernel = FindKernelSafe(uploadShader, "ScatterWriteSignatures");
                _copyRotScaleBufferKernel = FindKernelSafe(uploadShader, "CopyRotScaleBuffer");

                // floating origin shift kernels
                _shiftAllInstancesKernel = FindKernelSafe(uploadShader, "ShiftAllInstances");
                _shiftAllChunksKernel = FindKernelSafe(uploadShader, "ShiftAllChunks");

                bool hasAnimatedCrossfadeKernels = _updateFadeStatesPerInstanceKernel >= 0 &&
                    _updateFadeStatesPerPrototypeKernel >= 0;

                if (!hasAnimatedCrossfadeKernels)
                {
                    Debug.LogWarning("BRGInstancedRenderer: Missing animated crossfade kernels - animated crossfade disabled");
                }
                else
                {
                    LogMessageDevelopment("BRGInstancedRenderer: Hierarchical GPU culling initialized (camera + shadows + animated crossfade)");
                }
            }

            _cullingCmd = new CommandBuffer { name = "BRGIR Shadow Compute Dispatches" };

            if (BRGInstancedRendererConfig.Instance.supportLegacyLightProbes)
                _lightProbes = new BRGLightProbes();

            // native change tracking - transform tracking is enabled by BRGGameObjectLink
            BRGChangeTracker.Initialize();
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                BRGChangeTracker.TrackType<MeshRenderer>();
                // drain ObjectDispatcher even when no view is rendering (e.g. debugger view)
                // to prevent 64-frame auto-disable of type tracking
                UnityEditor.EditorApplication.update -= EditorDrainRendererChanges;
                UnityEditor.EditorApplication.update += EditorDrainRendererChanges;
            }
            UnityEditor.EditorApplication.update -= ResetUpdateFlag;
            UnityEditor.EditorApplication.update += ResetUpdateFlag;
#endif

            _initialized = true;
            _lastRenderCycleTime = Time.realtimeSinceStartup;

            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;

            Application.onBeforeRender -=BeforeRender;
            Application.onBeforeRender += BeforeRender;
            
            RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
            RenderPipelineManager.beginContextRendering += OnBeginContextRendering;

#if UNITY_EDITOR
            UnityEditor.SceneView.beforeSceneGui -= BeforeSceneGUI;
            UnityEditor.SceneView.beforeSceneGui += BeforeSceneGUI;
#endif

            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;

            InitHZB();
            
            InitializeChunkSystem();
        }

        #endregion

        #region render cycle callbacks

        private float _lastRenderCycleTime;
        private float _realDeltaTime;
        private double _protoFadeElapsed;
        private float _crossfadeTimeScale = 1f;
        public float CrossfadeTimeScale
        {
            get => _crossfadeTimeScale;
            set => _crossfadeTimeScale = math.max(0f, value);
        }

        // frame debugger repaints advance on wall clock; the fade cycle would step between event
        // selections and pop LODs in and out of the capture
        private float EffectiveCrossfadeTimeScale
        {
            get
            {
#if UNITY_EDITOR
                if (FrameDebugger.enabled)
                    return 0f;
#endif
                return _crossfadeTimeScale;
            }
        }
#if UNITY_EDITOR
        internal static Action editorBeforeRender;
        private bool _editorRefreshPending;
        private bool _updateRanThisFrame = false;

        internal void SuspendRenderingForEditorRefresh()
        {
            _editorRefreshPending = true;
            _gpuCullingReady = false;
        }

        private void ResetUpdateFlag()
        {
            _updateRanThisFrame = false;
        }

        public void BeforeSceneGUI(UnityEditor.SceneView sceneView)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!_initialized) return;
            //Debug.Log("Scene Render");
            //SystemUpdate();
        }
#endif

        // called once per frame from Application.onBeforeRender
        private void BeforeRender()
        {
#if UNITY_EDITOR
            editorBeforeRender?.Invoke();
            if (_editorRefreshPending) return;
#endif
            if (!_initialized) return;
            //Debug.Log("Game Render");
            SystemUpdate();
#if UNITY_EDITOR
            _activeGameCameras.Clear();
#endif
        }

        private void UpdateStreamingCameraPositions()
        {
#if UNITY_EDITOR
            if (Config.debugDisableCulling) return;
#endif
            _streamingCameraPositions.Clear();

            int cameraCount = Camera.allCamerasCount;
            if (_streamingCameras.Length < cameraCount)
                _streamingCameras = new Camera[cameraCount];
            cameraCount = Camera.GetAllCameras(_streamingCameras);
            for (int i = 0; i < cameraCount; i++)
            {
                var camera = _streamingCameras[i];
                if (camera == null || camera.cameraType != CameraType.Game) continue;
                float3 position = camera.transform.position;
                if (!_streamingCameraPositions.Contains(position))
                    _streamingCameraPositions.Add(position);
            }
            Array.Clear(_streamingCameras, 0, cameraCount);

            // explicit render calls can include disabled cameras
            for (int i = 0; i < _gameCamPositions.Length; i++)
            {
                var position = _gameCamPositions[i];
                if (!_streamingCameraPositions.Contains(position))
                    _streamingCameraPositions.Add(position);
            }
            _gameCamPositions.Clear();

#if UNITY_EDITOR
            if (!Config.VisualizeCulling || _streamingCameraPositions.Length == 0)
                _streamingCameraPositions.AddRange(_sceneViewCamPositions.AsArray());
#endif
        }

        // per-frame update: merge camera positions, fire streaming event, flush, batch rebuilds, etc.
        // split into two phases: idempotent work (safe to run multiple times per frame) runs first,
        // then once-per-frame work (counters, eviction, compaction) runs behind a dedup guard.
        // protects against scene view and game view having weird unsynced render timings.
        private void SystemUpdate()
        {
#if UNITY_EDITOR
            if (_editorRefreshPending) return;
#endif
            // marker inside the method so the editor begin-context invocation is covered too
#if DEBUG
            using var _su = s_MarkerSystemUpdate.Auto();
#endif
#if UNITY_EDITOR
            float now = Time.realtimeSinceStartup;
            float deltaTime = now - _lastRenderCycleTime;
            _lastRenderCycleTime = now;
#else
            float deltaTime = Time.unscaledDeltaTime;
#endif

            _realDeltaTime = deltaTime;

            // fence the prior cycle's shadow emit before anything below rewrites its inputs
#if UNITY_EDITOR
            using (s_MarkerShadowEmitFence.Auto())
#endif
                _shadowSweepHandle.Complete();

            #region idempotent phase
            //small chance that SystemUpdate can run multiple times per frame. 
            // we need to guarentee that some work (like batch flushges) runs before rendering EVERY frame.

#if UNITY_EDITOR
            if (FrameDebugger.enabled)
                InvalidateHZBStates();
            ReleaseUnusedShadowCaptures();
#endif

            UpdateStreamingCameraPositions();

            // fire streaming event
            var streamingBRG = _brg;
            OnStreamingPositionsReady?.Invoke();
            if (!_initialized || !ReferenceEquals(_brg, streamingBRG)) return;

            // apply native transform changes from tracked BRGGameObjectLink components
            ProcessTrackedTransformChanges();
#if UNITY_EDITOR
            if (!Application.isPlaying)
                ProcessTrackedRendererChanges();
#endif

#if DEBUG
            using var _plu = s_MarkerPreRender.Auto();
#endif

            ProcessPendingPrototypePurges();

            bool batchesRebuiltThisFrame = false;

#if UNITY_EDITOR
            // auto-rebuild batches when shadow crossfade cascade count changes
            if (_cachedMaxShadowCrossfadeCascade != Config.maxShadowCrossfadeCascade)
            {
                _cachedMaxShadowCrossfadeCascade = Config.maxShadowCrossfadeCascade;
                if (_chunkSystemInitialized && _renderSignatures.Count > 0)
                    RequestBatchRebuild(BatchRebuildScope.FullRebuild);
            }
            // auto-rebuild batches when negative scale mode changes
            if (_cachedNegativeScaleMode != Config.negativeScaleMode)
            {
                _cachedNegativeScaleMode = Config.negativeScaleMode;
                if (_chunkSystemInitialized && _renderSignatures.Count > 0)
                    RequestBatchRebuild(BatchRebuildScope.FullRebuild);
            }
#endif
            // widen shadow buckets to 6 splits on first point light view
            if (_pendingShadowSplitWiden)
            {
                _pendingShadowSplitWiden = false;
                if (_shadowSplitCapacity < kMaxCascades)
                {
                    _shadowSplitCapacity = kMaxCascades;
                    if (_chunkSystemInitialized && _renderSignatures.Count > 0)
                        RequestBatchRebuild(BatchRebuildScope.FullRebuild);
                    LogMessageDevelopment("BRGInstancedRenderer: widening shadow buckets to 6 splits for point light shadows");
                }
            }

            // a config change replaces any runtime override
            if (Config.enableCrossfade != _lastConfigCrossfadeEnabled)
            {
                _lastConfigCrossfadeEnabled = Config.enableCrossfade;
                _requestedCrossfadeEnabled = _lastConfigCrossfadeEnabled;
            }
            if (_requestedCrossfadeEnabled != _crossfadeEnabled)
            {
                _crossfadeEnabled = _requestedCrossfadeEnabled;
                if (_chunkSystemInitialized && _renderSignatures.Count > 0)
                    RequestBatchRebuild(BatchRebuildScope.FullRebuild);
                // fade states are not updated while crossfade is off
                RequestSnapAllViews();
            }

#if ADRENO_DRIVER_WORKAROUND
            // XRSettings reports a stale MultiPass for the first frame(s) after launch; the camera args'
            // startInstance is baked once at emit, so re-emit when the stereo mode settles (see CameraStartInstance)
            if (s_indirectViaStartInstance && _cachedSinglePassInstanced != SinglePassInstancedActive)
            {
                _cachedSinglePassInstanced = SinglePassInstancedActive;
                if (_chunkSystemInitialized && _renderSignatures.Count > 0)
                    RequestBatchRebuild(BatchRebuildScope.FullRebuild);
            }
#endif

            // a fit is per mesh, and any prototype sharing it can tighten, so repack all of them
            if (_boundFitter.ConsumeNewFits()) { _allSignaturesDirty = true; _prototypeBufferDirty = true; }

            // fence orphaned per-view emit jobs before the rebuild resizes template arrays
            if (_batchRebuildNeeded != BatchRebuildScope.None)
                DrainOrphanedDeferredContexts();

            switch (_batchRebuildNeeded)
            {
                case BatchRebuildScope.FullRebuild:
                    _allSignaturesDirty = true;
                    CachePrototypeBounds();
                    if (_chunkSystemInitialized)
                        IncFullRebuild();
                    UpdateGPUSignatureBuffer();
                    _gpuCullingReady = _chunkSystemInitialized;
                    _dirtyBufferBindings |= BufferBindingFlags.Signatures;
                    _prototypeBufferDirty = false;
                    batchesRebuiltThisFrame = true;
                    break;

                case BatchRebuildScope.IncrementalFlush:
                    CachePrototypeBounds();
                    if (_chunkSystemInitialized)
                        IncFlush();
                    UpdateGPUSignatureBuffer();
                    _gpuCullingReady = _chunkSystemInitialized;
                    _dirtyBufferBindings |= BufferBindingFlags.Signatures;
                    _prototypeBufferDirty = false;
                    batchesRebuiltThisFrame = true;
                    break;
            }
            _batchRebuildNeeded = BatchRebuildScope.None;

            if (_prototypeBufferDirty)
            {
                CachePrototypeBounds();
                UpdateGPUSignatureBuffer();
                _dirtyBufferBindings |= BufferBindingFlags.Signatures;
                _prototypeBufferDirty = false;
            }


            if (_chunkSystemInitialized)
                FlushStagedUploads();
            if (!_initialized || !ReferenceEquals(_brg, streamingBRG)) return;

            // after FlushStagedUploads: pools freed this frame become reusable only once their
            // staged data is on the GPU
            if (_chunkSystemInitialized)
                DrainDeferredPoolFrees();

            if (_chunkSystemInitialized)
                SettleMotionVectors();

            _shadowChunksRebuiltThisFrame = false;
            if (_chunkSystemInitialized && _shadowChunksDirty)
                RebuildShadowActiveChunks();

            if (_chunkSystemInitialized)
                UpdateSpeedTree();

            RebuildAnimatedCrossfadePoolList();

            #endregion

            #region Once Per Frame Guard

#if UNITY_EDITOR
            if (_updateRanThisFrame) return;
            _updateRanThisFrame = true;
#endif
    
            UpdateProtoCrossfadeCycles();

            // snapshot peak pool usage before reset
            _lastCameraPoolActive = _peakCameraPoolIndex;
            _lastShadowPoolActive = _peakShadowPoolIndex;
            _peakCameraPoolIndex = 0;
            _peakShadowPoolIndex = 0;

            // safety net: reset pool indices (OnEndCameraRendering should have already restored them)
            _cameraPoolNextIndex = 0;
            _shadowPoolNextIndex = 0;
            _renderCycleCounter++;

            // reclaim deferred culling contexts whose render pass never executed last frame
            DrainOrphanedDeferredContexts(clearRequests: true);

#if UNITY_EDITOR
            // reset readback pending flags so one readback fires per view per frame
            if (_computeRenderedTriangles)
            {
                var keys = new List<ViewID>(_perCameraMeshStats.Keys);
                foreach (var k in keys)
                {
                    var s = _perCameraMeshStats[k];
                    s.cameraPending = false;
                    _perCameraMeshStats[k] = s;
                }
                UpdateShadowReadbackStats();
            }
#endif

            // evict stale per-view fade states
            if (_viewFadeStates.Count > 0 && _renderCycleCounter % kViewFadeEvictFrames == 0)
            {
                _staleViewKeys.Clear();
                for (int i = _viewFadeStateKeys.Count - 1; i >= 0; i--)
                {
                    ViewID key = _viewFadeStateKeys[i];
                    if (_viewFadeStates.TryGetValue(key, out var state) &&
#if UNITY_EDITOR
                        !state.isPersistent &&
#endif
                        _renderCycleCounter - state.lastSeenFrame > kViewFadeEvictFrames)
                    {
                        _staleViewKeys.Add(key);
                        // swap-remove from key list
                        _viewFadeStateKeys[i] = _viewFadeStateKeys[_viewFadeStateKeys.Count - 1];
                        _viewFadeStateKeys.RemoveAt(_viewFadeStateKeys.Count - 1);
                    }
                }
                foreach (var key in _staleViewKeys)
                {
                    if (_viewFadeStates.Remove(key, out var staleState))
                    {
                        _trackedTotalFadeStates -= staleState.FadeStateBuffer?.count ?? 0;
                        staleState.Dispose();
                    }
#if UNITY_EDITOR
                    _perCameraMeshStats.Remove(key);
                    _cameraReadbackContexts.Remove(key);
#endif
                }
            }

            // evict stale per-camera HZB states
            EvictStaleHZBStates();

            // update editor window stats
#if DEBUG
            UpdateStats();
#endif
#if UNITY_EDITOR
            PrepareDebugSpheres();
            DrawReceiverSphereDebug();
#endif

            // auto-compaction
            // _compactionCooldown: >0 = cooling down, 0 = ready, -1 = grace frame before cooldown
            if (Config.enableAutoCompaction && _chunkSystemInitialized && !batchesRebuiltThisFrame)
            {
                if (_compactionCooldown > 0)
                {
                    _compactionCooldown--;
                }
                else
                {
#if UNITY_EDITOR
                    using var _cmp = s_MarkerCompaction.Auto();
#endif
                    bool compacted = false;
                    if (_chunkCompactionDirty)
                    {
                        compacted = TryCompactChunks();
                        _chunkCompactionDirty = false;
                    }
                    else if (_poolCompactionDirty)
                    {
                        compacted = TryCompactPools();
                        _poolCompactionDirty = false;
                    }
                    else if (_protoCompactionDirty)
                    {
                        compacted = TryCompactProtoHWM();
                        _protoCompactionDirty = false;
                    }

                    if (_compactionCooldown < 0)
                        _compactionCooldown = kCompactionCooldownCycles; // grace frame done - start cooldown
                    else if (compacted)
                        _compactionCooldown = -1;  // compaction fired - allow one grace frame first
                }
            }
            else if (!Config.enableAutoCompaction || !_chunkSystemInitialized)// when batchesRebuiltThisFrame skipped compaction, preserve cooldown from ResizePoolBuffer
            {
                _compactionCooldown = 0;
            }

            // clear per-frame accumulators after all consumers have run
            _cameraRenderData.Clear();
            #endregion
        }

        private void UpdateProtoCrossfadeCycles()
        {
            int protoCount = _renderSignatures.Count;
            if (protoCount == 0) { _anyPrototypeBoundary = false; return; }
#if UNITY_EDITOR
            using var _pc = s_MarkerProtoCrossfade.Auto();
#endif

            // resize arrays if needed
            if (_protoCrossfadeStates == null || _protoCrossfadeStates.Length < protoCount)
            {
                _protoCrossfadeStates = new GPUProtoCrossfadeState[protoCount];
                Array.Resize(ref _protoCycleIndex, protoCount);
            }

            _protoFadeElapsed += _realDeltaTime * EffectiveCrossfadeTimeScale;
            double elapsed = _protoFadeElapsed;
            bool anyBoundary = false;

            for (int i = 0; i < protoCount; i++)
            {
                var sig = _renderSignatures[i];
                if (sig == null || !sig.animateCrossFading)
                {
                    _protoCrossfadeStates[i] = default;
                    continue;
                }

                double dur = Math.Max(0.001, sig.lodFadeDuration);
                int cycleIdx = (int)Math.Floor(elapsed / dur);
                float progress = (float)((elapsed - cycleIdx * dur) / dur);

                bool boundary = cycleIdx != _protoCycleIndex[i];
                _protoCycleIndex[i] = cycleIdx;
                anyBoundary |= boundary;

                _protoCrossfadeStates[i] = new GPUProtoCrossfadeState
                {
                    cycleProgress = progress,
                    isBoundary = boundary ? 1 : 0
                };
            }

            _anyPrototypeBoundary = anyBoundary;

            // resize GPU buffer if needed
            if (_protoCrossfadeBuffer == null || _protoCrossfadeBuffer.count < protoCount)
            {
                _protoCrossfadeBuffer?.Dispose();
                _protoCrossfadeBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured,
                    math.max(protoCount, 8),
                    UnsafeUtility.SizeOf<GPUProtoCrossfadeState>());
                _dirtyBufferBindings |= BufferBindingFlags.ProtoCrossfade;
            }
            _protoCrossfadeBuffer.SetData(_protoCrossfadeStates, 0, 0, protoCount);
        }

        // called per rendering context
        private void OnBeginContextRendering(ScriptableRenderContext ctx, List<Camera> cameras)
        {
#if UNITY_EDITOR
            editorBeforeRender?.Invoke();
            if (_editorRefreshPending) return;
#endif
            if (!_initialized) return;
#if UNITY_EDITOR
            using var _bc = s_MarkerBeginContext.Auto();
#endif

            // accumulate this context's cameras for next SystemUpdate merge
#if UNITY_EDITOR
            if (!Config.debugDisableCulling)
#endif
            {
                for (int i = 0; i < cameras.Count; i++)
                {
                    var cam = cameras[i];
                    if (cam == null) continue;
                    var ct = cam.cameraType;
                    if (ct == CameraType.Game && !cam.isActiveAndEnabled)
                    {
                        float3 position = cam.transform.position;
                        if (!_gameCamPositions.Contains(position))
                            _gameCamPositions.Add(position);
                    }
#if UNITY_EDITOR
                    else if (ct == CameraType.SceneView)
                    {
                        _sceneViewCamPositions.Clear();
                        _sceneViewCamPositions.Add(cam.transform.position);
                    }
#endif
                }
            }
#if UNITY_EDITOR
            if (!_updateRanThisFrame)
                SystemUpdate();
#endif
        }


        private void OnBeginCameraRendering(ScriptableRenderContext ctx, Camera camera)
        {
#if UNITY_EDITOR
            if (_editorRefreshPending) return;
            using var _bcam = s_MarkerBeginCamera.Auto();
#endif
            ViewID viewID = BRGHelpers.GetViewID(camera);


            // per-camera settings
            _currentCameraExcluded = false;
            float lodBias = 1.0f;
            if (camera.TryGetComponent<BRGCameraSettings>(out var settings) && settings.enabled)
            {
                _currentCameraExcluded = settings.ExcludeFromRendering;
                if (_currentCameraExcluded)
                {
                    _cameraRenderData[viewID] = new CameraRenderData
                    {
                        excludeFromRendering = true,
                        cameraPoolSnapshot = _cameraPoolNextIndex,
                        shadowPoolSnapshot = _shadowPoolNextIndex,
                    };
                    return;
                }
                lodBias = settings.lodBiasMultiplier;
            }

            // HZB projection data
            CameraHZBState hzbState = null;
            var camData = new CameraRenderData
            {
                lodBias = lodBias,
                sceneShadowDistance = SceneShadowDistanceProvider != null
                    ? math.max(0f, SceneShadowDistanceProvider(camera)) : 0f,
                cameraPoolSnapshot = _cameraPoolNextIndex,
                shadowPoolSnapshot = _shadowPoolNextIndex,
            };
            if (IsGPUOcclusionEnabled)
            {
                if (HZBSubviewCountFor(camera) == 2)
                {
                    camData.hzbView0 = ComputeStereoEyeHZBData(camera, Camera.StereoscopicEye.Left);
                    camData.hzbView1 = ComputeStereoEyeHZBData(camera, Camera.StereoscopicEye.Right);
                }
                else
                {
                    camData.hzbView0 = BRGHZBBridge.ComputeCameraData(camera);
                    camData.hzbView1 = camData.hzbView0;
                }

                if (camera.cameraType == CameraType.Game)
                    hzbState = AcquireCameraHZBState(viewID);
                camData.hzbState = hzbState;
            }

            // fade state: create if missing
            if (!_viewFadeStates.TryGetValue(viewID, out var fadeState))
                fadeState = CreateViewFadeState(viewID);
#if UNITY_EDITOR
            if (camera.cameraType == CameraType.SceneView)
                fadeState.isPersistent = true;
#endif
            fadeState.lastSeenFrame = _renderCycleCounter;
            camData.viewFadeState = fadeState;

#if UNITY_EDITOR
            // freeze culling: identify the reference camera
            if (_cachedMainCamera == null)
                _cachedMainCamera = Camera.main;
            var refCam = FreezeCullingReferenceCamera != null ? FreezeCullingReferenceCamera : _cachedMainCamera;
            camData.isRef = (refCam != null && camera == refCam);
            camData.isGame = camera.cameraType == CameraType.Game;
            if (camData.isGame && !_activeGameCameras.Contains(camera))
                _activeGameCameras.Add(camera);
#endif

            _cameraRenderData[viewID] = camData;
        }

        private void OnEndCameraRendering(ScriptableRenderContext ctx, Camera camera)
        {
            _currentCameraExcluded = false;
            ViewID viewID = BRGHelpers.GetViewID(camera);
            _deferredCullingCameras.Remove(viewID);
            _deferredUseHZB.Remove(viewID);
            if (HasCompletedNativeRetest(viewID)) RefreshSharedHZBHistory(viewID);
            ReleaseNativeRetest(viewID);
            if (_deferredContexts.Remove(viewID, out var pendingContext))
                ReleaseDeferredContext(viewID, pendingContext);
            if (_cameraRenderData.TryGetValue(viewID, out var camData))
            {
                _cameraPoolNextIndex = camData.cameraPoolSnapshot;
                _shadowPoolNextIndex = camData.shadowPoolSnapshot;
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (!_initialized) return;

            // snap fade states for new cameras in next scene
            RequestSnapAllViews();
        }

        private Action<ChangeTrackerTransformData> _applyTrackedTransforms;

        private void ProcessTrackedTransformChanges()
        {
            if (!BRGChangeTracker.TransformTrackingActive) return;
#if UNITY_EDITOR
            using var _tt = s_MarkerTrackedTransforms.Auto();
#endif
            _applyTrackedTransforms ??= changes => BRGGameObjectLink.TryProcessTransformChanges(changes, this);
            BRGChangeTracker.DispatchTransformChanges<BRGGameObjectLink>(_applyTrackedTransforms);
        }

#if UNITY_EDITOR
        // detect mesh/material changes on renderers that have a BRGGameObjectLink
        private void ProcessTrackedRendererChanges()
        {
            using ChangeTrackerTypeData changes = BRGChangeTracker.GetTypeChanges<MeshRenderer>(
                Unity.Collections.Allocator.TempJob);

            if (!Application.isPlaying)
                BRGGameObjectLink.TryProcessRendererChanges(changes);
        }

        // fallback drain for when no view is rendering (e.g. debugger tab active)
        // prevents ObjectDispatcher from auto-disabling type tracking after 64 uncollected frames
        private void EditorDrainRendererChanges()
        {
            ReleaseUnusedShadowCaptures();
            if (Application.isPlaying || !_initialized || _editorRefreshPending || !BRGChangeTracker.IsInitialized) return;
            ProcessTrackedRendererChanges();
        }
#endif

        #endregion

        #region cleanup and reinit

        private void Cleanup()
        {
            _chunkSystemInitialized = false;
            _protoFadeElapsed = 0;

            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            Application.onBeforeRender -= BeforeRender;
            RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
#if UNITY_EDITOR
            UnityEditor.SceneView.beforeSceneGui -= BeforeSceneGUI;
            UnityEditor.EditorApplication.update -= EditorDrainRendererChanges;
            UnityEditor.EditorApplication.update -= ResetUpdateFlag;
#endif

            _gpuCullingReady = false; // prevent OnPerformCulling from dispatching during teardown
            DrainOrphanedDeferredContexts(clearRequests: true);
            _peakNativeRetestInvocations = 0;
            _warnedIncompleteNativeRetest = false;
            _currentCullingContext = null;
            _deferredCameraPool.Clear();
            OnDeferredWritesCompleted = null;
            _cameraRenderData.Clear();
            _currentCameraExcluded = false;
            _shadowCameraScoped = false;
            _unscopedCullingContext = null;
#if UNITY_EDITOR
            ClearPerViewStats();
#endif

            BRGChangeTracker.Dispose();
            BRGGameObjectLink.DisposeStaticScratch();

            _brg?.Dispose();
            _brg = null;
            _sharedBatchIDValid = false;
            if (_speedTreeBatchIDs != null)
                Array.Clear(_speedTreeBatchIDs, 0, _speedTreeBatchIDs.Length);

            // invalidate cached BRG registration IDs - tied to the disposed BRG instance
            _registeredMeshes.Clear();
            _registeredMaterials.Clear();
            _meshById.Clear();
            _materialById.Clear();
#if UNITY_EDITOR
            // re-validate prototypes after reinit
            _dotsCheckedProtos?.Clear();
            _crossfadeCheckedProtos?.Clear();
            _emptyLodCheckedProtos?.Clear();
#endif

            ShutdownChunkSystem();

            _lightProbes?.Dispose();
            _lightProbes = null;

            _gpuSignatureBuffer?.Dispose();
            _gpuSignatureBuffer = null;

            _cullingCmd?.Release();
            _cullingCmd = null;

            // reset buffer binding flags so buffers get rebound after reinit
            _dirtyBufferBindings = BufferBindingFlags.All;

            _prototypeMaxShadowDistance.DisposeIfCreated();
            _prototypeMaxShadowCascade.DisposeIfCreated();
            _prototypeCrossfadeEnabled.DisposeIfCreated();
            _prototypeAnimatedCrossfade.DisposeIfCreated();
            _prototypeShadowMaskCache.DisposeIfCreated();
            _prototypeImproperShadowFrustumPadding.DisposeIfCreated();
            _protoInstanceCounts.DisposeIfCreated();
            _protoInstanceCountHWM.DisposeIfCreated();
            _protoFlipCounts.DisposeIfCreated();
            _protoFlipCountHWM.DisposeIfCreated();
            _flipFirstScratch.DisposeIfCreated();
            _protoArrayCapacity = 0;
            _protoBoundsCenter.DisposeIfCreated();
            _protoBoundsRadius.DisposeIfCreated();
            _protoBoundsExtents.DisposeIfCreated();
            _protoBoundsCylRadius.DisposeIfCreated();
            _protoLodReferenceSize.DisposeIfCreated();
            _boundFitter.Dispose();

            ShutdownHZB();

            _streamingCameraPositions.Clear();
            _gameCamPositions.Clear();
#if UNITY_EDITOR
            _sceneViewCamPositions.Clear();
            if (_pickingMaterial != null)
            {
                UnityEngine.Object.DestroyImmediate(_pickingMaterial);
                _pickingMaterial = null;
            }
#endif

            CombineCache.Clear();

#if UNITY_EDITOR
            CleanupDebugSpheres();
            _editorRefreshPending = false;
#endif

            _initialized = false;
            _gpuCullingReady = false;
            cullingShader = null;
            uploadShader = null;
        }

        /// <summary>
        /// A slow refresh that should *only* be used in the editor. please also see RuntimeRefresh()
        /// Clears all caches including static registerer caches and re-extracts from terrain.
        /// Use when prefabs, materials, or meshes have changed.
        /// </summary>
        public void Reinitialize()
        {
            if (_disposing || _disposed) throw new ObjectDisposedException(nameof(BRGRenderer));
            if (_refreshingRegistrations) return;
            _refreshingRegistrations = true;
            try
            {
                var snapshot = ShutdownRegistrationsForRefresh();
                if (_disposing || _disposed) return;
                Cleanup();

                // clear managed prototype state
                _renderSignatures.Clear();
                _protoDedup.Clear();
#if UNITY_EDITOR
                _prefabToAllIndices.Clear();
#endif
                _prototypeVacant = null;
                _protoRefCount = null;
                _freeProtoIndices.Clear();
                _pendingProtoPurge.Clear();
                CombineCache.Clear();
                _anyPrototypeUsesAnimatedCrossfade = false;
                _batchRebuildNeeded = BatchRebuildScope.None;
                _batchFullRecomputeNeeded = false;
                _pendingProtoAdds.Clear();
                _pendingProtoResizes.Clear();
                _materializedProtos.Clear();
                _dirtySignatureProtos.Clear();
                _allSignaturesDirty = false;
                _prototypeBufferDirty = false;
                _poolCompactionDirty = false;
                _chunkCompactionDirty = false;
                _protoCompactionDirty = false;
                _compactionCooldown = 0;

                Initialize();

                RestoreRegistrations(snapshot);
                LogMessageDevelopment($"BRGInstancedRenderer: Reinitialized {snapshot.Count} registrations");
            }
            finally
            {
                _refreshingRegistrations = false;
            }
        }

        /// <summary>A faster refresh path that you can use at runtime.</summary>
        public void RuntimeRefresh()
        {
            RefreshAllRegistrations();
        }

        #endregion

        #region registration management

        internal void TrackRegistration(BRGRegistrationTracker registration)
        {
            if (!_registrations.Contains(registration))
                _registrations.Add(registration);
        }

        internal void UntrackRegistration(BRGRegistrationTracker registration)
        {
            _registrations.Remove(registration);
        }

        private void ShutdownAllRegistrations()
        {
            var snapshot = new List<BRGRegistrationTracker>(_registrations);
            for (int i = snapshot.Count - 1; i >= 0; i--)
                snapshot[i].Shutdown();
        }

        private List<(BRGRegistrationTracker registration, uint version)> ShutdownRegistrationsForRefresh()
        {
            var snapshot = new List<(BRGRegistrationTracker registration, uint version)>(_registrations.Count);
            foreach (var registration in _registrations)
                snapshot.Add((registration, registration.RegistrationVersion));

            _registrationShutdownInProgress = true;
            try
            {
                for (int i = snapshot.Count - 1; i >= 0; i--)
                {
                    if (_disposing || _disposed) break;
                    var entry = snapshot[i];
                    if (!entry.registration.IsRegistered || entry.registration.RegistrationVersion != entry.version)
                    {
                        snapshot.RemoveAt(i);
                        continue;
                    }
                    entry.registration.Shutdown();
                    uint shutdownVersion = unchecked(entry.version + 1);
                    if (entry.registration.IsRegistered || entry.registration.RegistrationVersion != shutdownVersion)
                        snapshot.RemoveAt(i);
                    else
                        snapshot[i] = (entry.registration, shutdownVersion);
                }
            }
            finally
            {
                _registrationShutdownInProgress = false;
            }
            return snapshot;
        }

        private void RestoreRegistrations(List<(BRGRegistrationTracker registration, uint version)> snapshot)
        {
            foreach (var entry in snapshot)
            {
                if (_disposing || _disposed) return;
                if (!entry.registration.IsRegistered && entry.registration.RegistrationVersion == entry.version)
                    entry.registration.Initialize();
            }
        }

        private void RefreshAllRegistrations()
        {
            if (!_initialized || _disposing || _disposed || _refreshingRegistrations) return;
            _refreshingRegistrations = true;
            try
            {
                RestoreRegistrations(ShutdownRegistrationsForRefresh());
                LogMessageDevelopment($"BRGInstancedRenderer: Refreshed {_registrations.Count} registrations");
            }
            finally
            {
                _refreshingRegistrations = false;
            }
        }

        #endregion

        #region public API

        // re-pack every signature after group settings change
        internal void NotifyGroupChanged(BRGPrototypeGroup group)
        {
            if (group == null) return;
            for (int p = 0; p < _renderSignatures.Count; p++)
            {
                var sig = _renderSignatures[p];
                if (sig != null && ReferenceEquals(sig.prototypeGroup, group))
                    _dirtySignatureProtos.Add(p);
            }
        }

        // rebuild after a group's forceDisableShadows toggled; the shadow mask is read live from the group,
        // so a full rebuild plus a chunk shadow-param re-derive is enough
        internal void NotifyGroupShadowChanged(BRGPrototypeGroup group)
        {
            if (group == null || !_initialized) return;

            bool affected = false;
            for (int p = 0; p < _renderSignatures.Count; p++)
            {
                var sig = _renderSignatures[p];
                if (sig != null && ReferenceEquals(sig.prototypeGroup, group)) { affected = true; break; }
            }
            if (!affected) return;

            RebuildBatches();
            RecomputeAllChunkShadowParams();
        }

        // re-pack the group's signatures and re-derive every chunk aggregate after its improper
        // shadow frustum cull changed. no batch rebuild: neither the bucket layout nor the shadow mask moves
        internal void NotifyGroupImproperShadowFrustumChanged(BRGPrototypeGroup group)
        {
            if (group == null || !_initialized) return;

            bool affected = false;
            for (int p = 0; p < _renderSignatures.Count; p++)
            {
                var sig = _renderSignatures[p];
                if (sig == null || !ReferenceEquals(sig.prototypeGroup, group)) continue;

                affected = true;
                _dirtySignatureProtos.Add(p);
                if (_prototypeImproperShadowFrustumPadding.IsCreated && p < _prototypeImproperShadowFrustumPadding.Length)
                    _prototypeImproperShadowFrustumPadding[p] = ImproperShadowFrustumPadding(sig);
            }
            if (!affected) return;

            // latch only. clearing is CachePrototypeBounds' job, which runs in the same flush that
            // repacks the signature bits - drop it early and the gpu tests against unbound planes
            if (group.useImproperShadowFrustumCulling) _anyImproperShadowFrustumCulling = true;
            RecomputeAllChunkShadowParams();
        }

        // re-source sig.maxShadowDistance from the group, then re-pack signatures and re-derive the
        // chunk aggregate. a runtime OverrideMaxShadowDistance still wins, same as RefreshFrom
        internal void NotifyGroupShadowDistanceChanged(BRGPrototypeGroup group)
        {
            if (group == null || !_initialized) return;

            float distance = GroupMaxShadowDistance(group);
            bool affected = false;
            for (int p = 0; p < _renderSignatures.Count; p++)
            {
                var sig = _renderSignatures[p];
                if (sig == null || !ReferenceEquals(sig.prototypeGroup, group)) continue;
                if ((sig.overrideMask & RenderSignature.OverrideField.MaxShadowDistance) != 0) continue;

                affected = true;

                // maxShadowDistance is hashed into the dedup key, so mutating it in place must re-key
                // or the stale entry later resolves to a vacated slot. same contract ReplacePrototypeAssets keeps
                long oldKey = sig.GetSignatureKey();
                sig.maxShadowDistance = distance;
                long newKey = sig.GetSignatureKey();
                if (newKey != oldKey)
                {
                    // only drop the old entry if it still points at this proto: an earlier miss may have
                    // handed it to someone else, and evicting that would un-dedup a live prototype
                    if (_protoDedup.TryGetValue(oldKey, out int mapped) && mapped == p)
                        _protoDedup.Remove(oldKey);
                    if (!_protoDedup.ContainsKey(newKey))
                        _protoDedup[newKey] = p;
                }

                _dirtySignatureProtos.Add(p);
                if (_prototypeMaxShadowDistance.IsCreated && p < _prototypeMaxShadowDistance.Length)
                    _prototypeMaxShadowDistance[p] = distance;
            }
            if (!affected) return;

            RecomputeAllChunkShadowParams();
        }

        public NativeList<float3> StreamingCameraPositions => _streamingCameraPositions;
        public event Action OnStreamingPositionsReady;

        /// <summary>Forces all compute shader buffer bindings to be refreshed on the next dispatch.</summary>
        internal void InvalidateBufferBindings() => _dirtyBufferBindings = BufferBindingFlags.All;

        // _crossfadeEnabled only changes in SystemUpdate
        private bool _crossfadeEnabled;
        private bool _requestedCrossfadeEnabled;
        private bool _lastConfigCrossfadeEnabled;

        /// <summary>
        /// LOD crossfade for all prototypes, e.g. as a graphics option. Starts from the config's Enable Crossfade.
        /// Applied at the start of the next frame by rebuilding all batches, so don't set it every frame.
        /// </summary>
        public bool CrossfadeEnabled
        {
            get => _requestedCrossfadeEnabled;
            set => _requestedCrossfadeEnabled = value;
        }

        private float _lodBias = 1f;

        /// <summary>
        /// LOD bias for all BRGIR instances, multiplied with QualitySettings.lodBias and each camera's
        /// BRGCameraSettings multiplier. Above 1 holds finer LODs longer. Cheap to change at any time.
        /// </summary>
        public float LodBias
        {
            get => _lodBias;
            set => _lodBias = Mathf.Max(0.01f, value);
        }

        /// <summary>Rebuilds batches and updates GPU prototype buffer.</summary>
        public void RebuildBatches()
        {
            if (!_initialized) return;

            // fence per-view emit jobs before IncFullRebuild disposes template arrays
            DrainOrphanedDeferredContexts();
            _shadowSweepHandle.Complete();

            _allSignaturesDirty = true;
            CachePrototypeBounds();
            IncFullRebuild();
            UpdateGPUSignatureBuffer();

            LogMessageDevelopment("BRGInstancedRenderer: Batches rebuilt");
        }

        /// <summary>
        /// Compacts instance buffers to reduce memory waste, leaves +25% headroom.
        /// Causes a small hitch - use when pausing or loading.
        /// </summary>
        public void CompactBuffers()
        {
            if (!_initialized || !_chunkSystemInitialized) return;
            var compactedBRG = _brg;
            FlushStagedUploads();
            if (!_chunkSystemInitialized || !ReferenceEquals(_brg, compactedBRG)) return;
            TryCompactPools();
            TryCompactChunks();

            // decay per-prototype HWM to current counts so buckets shrink
            int liveCount = _renderSignatures.Count;
            if (_protoInstanceCountHWM.IsCreated && _protoInstanceCounts.IsCreated)
                NativeArray<int>.Copy(_protoInstanceCounts, 0, _protoInstanceCountHWM, 0, liveCount);
            if (_protoFlipCountHWM.IsCreated && _protoFlipCounts.IsCreated)
                NativeArray<int>.Copy(_protoFlipCounts, 0, _protoFlipCountHWM, 0, liveCount);
            _batchFullRecomputeNeeded = true;
            RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
        }

        /// <summary>
        /// Shifts all registered instances and chunk bounds by the given offset.
        /// Use for Floating Origin.
        /// Caller is responsible for shifting GameObjects, terrain, cameras, etc.
        /// </summary>
        public void ShiftInstances(Vector3 offset)
        {
            if (!_chunkSystemInitialized || uploadShader == null)
                return;

            if (math.lengthsq((float3)offset) < 1e-12f)
                return;

            var shiftedBRG = _brg;
            FlushStagedUploads();
            if (!_chunkSystemInitialized || !ReferenceEquals(_brg, shiftedBRG)) return;

            int totalSlots = _poolCapacity * kPoolSize;
            if (totalSlots <= 0)
                return;

            // shift instance slots
            if (_shiftAllInstancesKernel >= 0)
            {
                uploadShader.SetVector(_ID_ShiftOffset, (Vector3)(float3)offset);
                uploadShader.SetInt(_ID_ShiftCount, totalSlots);
                uploadShader.SetInt(_ID_ShiftTotalSlots, totalSlots);
                uploadShader.SetBuffer(_shiftAllInstancesKernel, _ID_UploadRotScaleDst, _instanceRotScaleBuffer);
                uploadShader.SetBuffer(_shiftAllInstancesKernel, _ID_CopyDst, _matrixBuffer);

                DispatchSafe(uploadShader, _shiftAllInstancesKernel, (totalSlots + 255) / 256);
#if UNITY_EDITOR
                DebugMirrorApplyWorldShift((float3)offset);
#endif
            }

            // shift chunk bounds
            if (_shiftAllChunksKernel >= 0 && _chunkHighWaterMark > 0)
            {
                uploadShader.SetVector(_ID_ShiftOffset, (Vector3)(float3)offset);
                uploadShader.SetInt(_ID_ShiftCount, _chunkHighWaterMark);
                uploadShader.SetBuffer(_shiftAllChunksKernel, _ID_ChunkScatterDst, _chunkBuffer);

                DispatchSafe(uploadShader, _shiftAllChunksKernel, (_chunkHighWaterMark + 63) / 64);
            }

            // CPU-side cached chunk bounds
            for (int a = 0; a < _allocatedCount; a++)
            {
                int i = _activeChunks[a];
                var cd = _chunks[i];
                cd.bounds.center += offset;
                _chunks[i] = cd;
            }

            _lightProbes?.ShiftCachedPositions(offset);
        }

        #endregion

        #region compaction

        private bool TryCompactPools()
        {
            if (!_initialized || !_chunkSystemInitialized) return false;

            int usedPools = _allocatedPoolCount;

            // only compact if waste exceeds 50% and capacity is above initial
            if (usedPools <= _poolCapacity / 2 && _poolCapacity > _initialPoolCapacity)
            {
                // find highest used pool index
                int highestUsedPool = -1;
                for (int i = _poolCapacity - 1; i >= 0; i--)
                {
                    if (_poolInUse[i])
                    {
                        highestUsedPool = i;
                        break;
                    }
                }

                int newPoolCapacity = math.max(
                    (int)math.ceil(usedPools * 1.25f),
                    highestUsedPool + 1 // must fit all used pools
                );
                newPoolCapacity = math.max(newPoolCapacity, _initialPoolCapacity);

                // require at least 25% savings to avoid ping-pong
                if (newPoolCapacity < _poolCapacity && newPoolCapacity <= _poolCapacity * 3 / 4)
                {
                    int oldCapacity = _poolCapacity;
                    ResizePoolBuffer(newPoolCapacity, allowShrink: true);
                    LogMessageDevelopment($"BRGInstancedRenderer: Pools compacted ({oldCapacity} -> {newPoolCapacity}, freed {(oldCapacity - newPoolCapacity) * kPoolSize} slots, used={usedPools}, highest={highestUsedPool})");
                    return true;
                }
            }
            return false;
        }

        // try to compact chunk capacity, returns true if compaction occurred
        private bool TryCompactChunks()
        {
            if (!_initialized || !_chunkSystemInitialized) return false;

            int chunkCount = _allocatedCount;
            int chunkCapacity = _maxChunks;

            // only compact if waste exceeds 50% and capacity is above initial
            if (chunkCount <= chunkCapacity / 2 && chunkCapacity > _initialChunkCapacity)
            {
                int highestActiveChunk = -1;
                for (int i = chunkCapacity - 1; i >= 0; i--)
                {
                    if (_chunkSlotActive[i])
                    {
                        highestActiveChunk = i;
                        break;
                    }
                }

                int newChunkCapacity = (int)math.ceil(chunkCount * 1.25f);
                newChunkCapacity = math.max(newChunkCapacity, _initialChunkCapacity);
                newChunkCapacity = math.max(newChunkCapacity, highestActiveChunk + 1);

                // require at least 25% savings to avoid ping-pong
                if (newChunkCapacity < chunkCapacity && newChunkCapacity <= chunkCapacity * 3 / 4)
                {
                    ResizeChunkCapacity(newChunkCapacity, allowShrink: true);

                    LogMessageDevelopment($"BRGInstancedRenderer: Chunks compacted ({chunkCapacity} -> {newChunkCapacity}, used={chunkCount}, highest ID={highestActiveChunk})");
                    return true;
                }
            }
            return false;
        }

        // decay per-proto HWM when waste exceeds 50%
        private bool TryCompactProtoHWM()
        {
            if (!_initialized || !_chunkSystemInitialized) return false;
            if (!_protoInstanceCountHWM.IsCreated || !_protoInstanceCounts.IsCreated) return false;

            bool anyDecayed = false;
            int protoCount = _renderSignatures.Count;
            for (int i = 0; i < protoCount; i++)
            {
                int current = _protoInstanceCounts[i];
                int hwm = _protoInstanceCountHWM[i];
                if (hwm > 64 && current <= hwm / 2)
                {
                    _protoInstanceCountHWM[i] = math.max(64, (int)math.ceil(current * 1.25f));
                    anyDecayed = true;
                }
            }

            if (anyDecayed && _protoFlipCountHWM.IsCreated && _protoFlipCounts.IsCreated)
            {
                for (int i = 0; i < protoCount; i++)
                {
                    int current = _protoFlipCounts[i];
                    int hwm = _protoFlipCountHWM[i];
                    if (hwm > 64 && current <= hwm / 2)
                        _protoFlipCountHWM[i] = math.max(64, (int)math.ceil(current * 1.25f));
                }
            }

            if (anyDecayed)
            {
                _batchFullRecomputeNeeded = true;
                RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                LogMessageDevelopment("BRGInstancedRenderer: Proto HWM compacted");
            }
            return anyDecayed;
        }

        #endregion
    }

    [BurstCompile]
    internal static class BRGBurstHelpers
    {
        [BurstCompile]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Approximately(float a, float b)
        {
            return math.abs(a - b) < math.max(1E-06f * math.max(math.abs(a), math.abs(b)), math.EPSILON * 8f);
        }

        /// <summary>
        /// Pops poolsNeeded entries off the tail of the free list into chunkPools and claims them.
        /// Returns true if any of them was staged this render cycle. doubleAlloc receives
        /// (pool, previous owner) of the first already-in-use pool, or (-1, -1).
        /// </summary>
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe bool ClaimPoolRun(
            [NoAlias] int* freePools, int freeLen, int poolsNeeded, int chunkId, int baseIdx,
            [NoAlias] int* chunkPools, [NoAlias] bool* poolInUse, [NoAlias] int* poolToChunk,
            [NoAlias] uint* poolStagedFrame, uint renderCycle, [NoAlias] int* doubleAlloc)
        {
            bool anyStaged = false;
            doubleAlloc[0] = -1;
            doubleAlloc[1] = -1;

            for (int i = 0; i < poolsNeeded; i++)
            {
                int idx = freePools[freeLen - 1 - i];
                chunkPools[baseIdx + i] = idx;

                if (poolStagedFrame[idx] == renderCycle) anyStaged = true;
                if (poolInUse[idx] && doubleAlloc[0] < 0)
                {
                    doubleAlloc[0] = idx;
                    doubleAlloc[1] = poolToChunk[idx];
                }

                poolInUse[idx] = true;
                poolToChunk[idx] = chunkId;
            }

            return anyStaged;
        }

        // must run after the flush - flushed patches set the flags this clears
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe void ClearPoolRunMatrixFlags(
            [NoAlias] int* chunkPools, int baseIdx, int poolsNeeded,
            [NoAlias] bool* slotNeedsMatrix, int poolSize)
        {
            for (int i = 0; i < poolsNeeded; i++)
                UnsafeUtility.MemClear(slotNeedsMatrix + chunkPools[baseIdx + i] * poolSize, poolSize);
        }

        // mirrors StableDensityHash() in BRG_Common.hlsl - must stay in sync
        [BurstCompile]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float StableDensityHash(in float3 position)
        {
            int3 ip = (int3)(position * 1024.0f);
            uint h = (uint)ip.x * 0x45d9f3bu ^ (uint)ip.y * 0x8e3779b9u ^ (uint)ip.z * 0x9e3769b1u;
            h ^= h >> 16;
            h *= 0x45d9f3bu;
            h ^= h >> 16;
            return (float)(h & 0xFFFFu) / 65535.0f;
        }

        // find the first zero bit in a ulong, returns 0-63 or -1 if full
        [BurstCompile]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int FindFirstZeroBit(ulong mask)
        {
            ulong inv = ~mask;
            if (inv == 0) return -1;
            uint lo = (uint)inv;
            if (lo != 0) return math.tzcnt(lo);
            return 32 + math.tzcnt((uint)(inv >> 32));
        }

        // find and claim the first free slot in a pool's bitmask, returns the claimed bit or -1 if full
        [BurstCompile]
        internal static int FindAndClaimFreeSlot(ref NativeArray<ulong> poolSlotMask, int maskIndex)
        {
            int bit = FindFirstZeroBit(poolSlotMask[maskIndex]);
            if (bit >= 0)
                poolSlotMask[maskIndex] |= 1UL << bit;
            return bit;
        }

        // inverted encoding: (255-r, 255-g, 255-b, 255-a) so buffer zeros = white
        // shader decodes with 1.0 - unpackedValue, default Color32 (0,0,0,0) special-cased to 0
        [BurstCompile]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static uint PackColor(in Color32 c)
        {
            if (c.r == 0 && c.g == 0 && c.b == 0 && c.a == 0) return 0;
            return (uint)(255 - c.a) << 24 | (uint)(255 - c.b) << 16 | (uint)(255 - c.g) << 8 | (uint)(255 - c.r);
        }

        /// <summary>
        /// Appends destination slots for a staged SH batch, sentinel-ing any earlier entry for
        /// the same slot so the last write wins. One dispatch cannot rely on driver ordering the
        /// way per-run dispatches did, and each slot is written by 8 independent threads, so a
        /// repeat would otherwise blend two probe samples into an SH vector never sampled.
        /// dstSlots is the list BASE - prev's low word is an arena index from an earlier call.
        /// </summary>
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe void AppendSHDstSlots(
            [NoAlias] int* dstSlots, int arenaBase,
            [NoAlias] int* srcSlots, int firstSlot, int count,
            [NoAlias] ulong* slotStamp, uint epoch, int totalSlots)
        {
            ulong hi = (ulong)epoch << 32;
            for (int i = 0; i < count; i++)
            {
                int s = srcSlots != null ? srcSlots[i] : firstSlot + i;
                int k = arenaBase + i;
                dstSlots[k] = s;
                if ((uint)s >= (uint)totalSlots) continue;

                ulong prev = slotStamp[s];
                if ((prev >> 32) == epoch) dstSlots[(int)(uint)prev] = -1;
                slotStamp[s] = hi | (uint)k;
            }
        }

        // folds interpolated SH into the DOTS unity_SHCoefficients layout - same fold as
        // InstanceTransformUpdateKernels.compute in the GPU Resident Drawer.
        // sh is 27 sequential floats per instance, occ 1 float4, dst 8 float4
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe void PackSH(
            [NoAlias] float* sh, [NoAlias] float4* occ, [NoAlias] float4* dst, int count)
        {
            for (int i = 0; i < count; i++)
            {
                float* c = sh + i * 27;
                float4* d = dst + i * 8;

                d[0] = new float4(c[3],  c[1],  c[2],  c[0]  - c[6]);
                d[1] = new float4(c[12], c[10], c[11], c[9]  - c[15]);
                d[2] = new float4(c[21], c[19], c[20], c[18] - c[24]);
                d[3] = new float4(c[4],  c[5],  c[6]  * 3f, c[7]);
                d[4] = new float4(c[13], c[14], c[15] * 3f, c[16]);
                d[5] = new float4(c[22], c[23], c[24] * 3f, c[25]);
                d[6] = new float4(c[8],  c[17], c[26], 1f);
                d[7] = occ[i];
            }
        }

        // returns count, or the index of the first scale-flagged entry for the caller to finish
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe int StampPools(
            [NoAlias] uint* slots, int slotStride,
            [NoAlias] uint* flags, int flagStride,
            int count, int totalSlots, uint cycle,
            [NoAlias] uint* poolStagedFrame, [NoAlias] uint* poolRmwStagedFrame,
            [NoAlias] ref int lastPoolInOut)
        {
            int lastPool = lastPoolInOut;
            byte* s = (byte*)slots;
            byte* f = (byte*)flags;
            int i = 0;

            if (f == null)
            {
                for (; i < count; i++, s += slotStride)
                {
                    uint slot = *(uint*)s;
                    if (slot >= (uint)totalSlots) continue;

                    int pool = (int)(slot / (uint)BRGRenderer.kPoolSize);
                    if (pool == lastPool) continue; // consecutive slots share a pool
                    poolStagedFrame[pool] = cycle;
                    poolRmwStagedFrame[pool] = cycle;
                    lastPool = pool;
                }
            }
            else
            {
                for (; i < count; i++, s += slotStride, f += flagStride)
                {
                    uint slot = *(uint*)s;
                    if (slot >= (uint)totalSlots) continue;
                    if ((*(uint*)f & 4u) != 0) break; // scale flip needs managed proto state

                    int pool = (int)(slot / (uint)BRGRenderer.kPoolSize);
                    if (pool == lastPool) continue;
                    poolStagedFrame[pool] = cycle;
                    poolRmwStagedFrame[pool] = cycle;
                    lastPool = pool;
                }
            }

            lastPoolInOut = lastPool;
            return i;
        }

        // decompose world matrices into TRS patch entries, mirroring Matrix4x4.rotation / .lossyScale.
        // pairs.x indexes matrices, pairs.y is the global slot. mirror-state changes go to flipChanged.
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe int GatherTRSFromMatrices(
            [NoAlias] float4x4* matrices, [NoAlias] int2* pairs, int pairCount,
            [NoAlias] int* slotProtoIndex, int totalSlots,
            bool forcePositiveScale, bool flipWinding, [NoAlias] bool* slotFlipped,
            [NoAlias] BRGRenderer.GPUTRSPatchEntry* dstEntries, [NoAlias] int* dstSlots,
            [NoAlias] int* flipChanged, [NoAlias] ref int flipChangedCount)
        {
            int write = 0;
            for (int i = 0; i < pairCount; i++)
            {
                int slot = pairs[i].y;
                if ((uint)slot >= (uint)totalSlots) continue;
                if (slotProtoIndex[slot] < 0) continue; // same guard as StageTRSPatch

                float4x4 m = matrices[pairs[i].x];
                float3 c0 = m.c0.xyz, c1 = m.c1.xyz, c2 = m.c2.xyz;
                float3 scale = new float3(math.length(c0), math.length(c1), math.length(c2));

                float3 n0 = scale.x > 1e-8f ? c0 / scale.x : new float3(1f, 0f, 0f);
                float3 n1 = scale.y > 1e-8f ? c1 / scale.y : new float3(0f, 1f, 0f);
                float3 n2 = scale.z > 1e-8f ? c2 / scale.z : new float3(0f, 0f, 1f);

                // mirrored basis: fold the reflection into x so the remainder is a proper rotation
                if (math.dot(c0, math.cross(c1, c2)) < 0f)
                {
                    scale.x = -scale.x;
                    n0 = -n0;
                }

                quaternion rot = new quaternion(new float3x3(n0, n1, n2));

                if (forcePositiveScale && scale.x * scale.y * scale.z < 0f)
                    scale.x = -scale.x;

                if (flipWinding && slotFlipped != null)
                {
                    bool nowFlipped = scale.x * scale.y * scale.z < 0f;
                    if (slotFlipped[slot] != nowFlipped)
                    {
                        slotFlipped[slot] = nowFlipped;
                        flipChanged[flipChangedCount++] = slot;
                    }
                }

                dstSlots[write] = slot;
                dstEntries[write++] = new BRGRenderer.GPUTRSPatchEntry
                {
                    slotIndex = (uint)slot,
                    flags = 7u,
                    position = m.c3.xyz,
                    rotation = rot.value,
                    scale = scale
                };
            }
            return write;
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe int GatherFlaggedSlots(
            [NoAlias] int* slots, [NoAlias] bool* flags, [NoAlias] int* dst, int count)
        {
            int write = 0;
            for (int i = 0; i < count; i++)
            {
                int slot = slots[i];
                if (flags[slot]) dst[write++] = slot;
            }
            return write;
        }

        // compacts in place, caller must assign the returned count to Length
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe int CompactUnflaggedSlots([NoAlias] int* slots, [NoAlias] bool* flags, int count)
        {
            int write = 0;
            for (int i = 0; i < count; i++)
            {
                int slot = slots[i];
                if (!flags[slot]) slots[write++] = slot;
            }
            return write;
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe void ClearSlotFlags([NoAlias] int* slots, [NoAlias] bool* flags, int count)
        {
            for (int i = 0; i < count; i++)
                flags[slots[i]] = false;
        }

        // returns the new moved count, appending only slots not already flagged this frame
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        internal static unsafe int AccumulateMovedSlots(
            [NoAlias] int* patchSlots, int count, int totalSlots,
            [NoAlias] bool* needsMatrix, [NoAlias] bool* movedFlags,
            [NoAlias] int* moved, int movedCount)
        {
            for (int i = 0; i < count; i++)
            {
                int slot = patchSlots[i];
                if ((uint)slot >= (uint)totalSlots) continue;
                needsMatrix[slot] = true;
                if (movedFlags[slot]) continue;
                moved[movedCount++] = slot;
                movedFlags[slot] = true;
            }
            return movedCount;
        }
    }

    internal static class BRGHelpers
    {
        public static int IdentityHash(UnityEngine.Object thing)
        {
#if UNITY_6000_3_OR_NEWER
            return thing.GetEntityId().GetHashCode();
#else
            return thing.GetInstanceID();
#endif
        }

        // transform of t relative to ancestor via local TRS chain
        // bit-identical across world placement
        public static Matrix4x4 LocalMatrixRelativeTo(Transform t, Transform ancestor)
        {
            var m = Matrix4x4.identity;
            while (t != null && t != ancestor)
            {
                m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
                t = t.parent;
            }
            return m;
        }

        public static string EntityIDString(UnityEngine.Object thing)
        {
#if UNITY_6000_2_OR_NEWER
            return thing.GetEntityId().ToString();
#else
            return thing.GetInstanceID().ToString();
#endif
        }

#if UNITY_6000_4_OR_NEWER
        public static EntityId GetEntityId(UnityEngine.Object thing) => thing.GetEntityId();
        public static EntityId GetViewID(Camera camera) => NormalizeViewID(camera.GetEntityId());
        public static EntityId GetViewID(BatchPackedCullingViewID v) => NormalizeViewID(v.GetEntityId());
        // 6.5+ camera EntityId carries a high word the culling view id lacks; key on the low 32
        static EntityId NormalizeViewID(EntityId id) => EntityId.FromULong(unchecked((uint)EntityId.ToULong(id)));
        
        public static IntPtr ViewIDToIntPtr(EntityId v) => (IntPtr)EntityId.ToULong(v);
#else
        public static int GetEntityId(UnityEngine.Object thing) => thing.GetInstanceID();
        public static int GetViewID(Camera camera) => camera.GetInstanceID();
        public static int GetViewID(BatchPackedCullingViewID v) => v.GetInstanceID();

        public static IntPtr ViewIDToIntPtr(int v) => (IntPtr)v;
#endif
    }

    // extension methods for native containers
    internal static class NativeContainerExtensions
    {
        public static void DisposeIfCreated<T>(this ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated) array.Dispose();
        }

        public static void DisposeIfCreated<T>(this ref NativeList<T> list) where T : unmanaged
        {
            if (list.IsCreated) list.Dispose();
        }

        public static void DisposeIfCreated<TKey, TValue>(this ref NativeHashMap<TKey, TValue> map)
            where TKey : unmanaged, IEquatable<TKey>
            where TValue : unmanaged
        {
            if (map.IsCreated) map.Dispose();
        }

        public static void DisposeIfCreated<T>(this ref NativeHashSet<T> set)
            where T : unmanaged, IEquatable<T>
        {
            if (set.IsCreated) set.Dispose();
        }

        public static void DisposeIfCreated<T>(this ref NativeQueue<T> queue) where T : unmanaged
        {
            if (queue.IsCreated) queue.Dispose();
        }
    }
}
