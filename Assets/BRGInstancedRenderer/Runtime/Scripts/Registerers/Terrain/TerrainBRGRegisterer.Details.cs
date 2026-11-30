// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;

namespace BRGInstancedRenderer
{
    public partial class TerrainBRGRegisterer
    {
        #region configuration

        [Header("Streaming")]
        [Tooltip("When enabled, patches are loaded/unloaded based on camera distance. When disabled, all patches are loaded at startup.")]
        [SerializeField] private bool useStreaming = true;

        [Tooltip("Optional pre-extracted terrain data. When present and matching this terrain, detail layers are " +
                 "loaded from it instead of read back from TerrainData. Populated during a player build.")]
        [SerializeField] private BRGExtractedTerrainData extractedTerrainData;

        /// <summary>Pre-extracted data for this terrain. Assigning while registered rebuilds from the new asset.
        /// Set to null after runtime terrain or prototype geometry changes to rebuild from live data.</summary>
        public BRGExtractedTerrainData ExtractedTerrainData
        {
            get => extractedTerrainData;
            set
            {
                if (extractedTerrainData == value) return;
                extractedTerrainData = value;
                if (_registered) Refresh();
            }
        }

        [Header("Transform Generation")]
        [Tooltip("Use Unity's ComputeDetailInstanceTransforms API (slower, allocates managed memory). When OFF, uses fast manual extraction.")]
        [SerializeField] private bool useUnityTransforms = false;

        private GameObject[] _resolvedDetailPrefabs;

        [Header("Debug")]
        [Tooltip("Extract patch data but don't upload to BRG system (for profiling chunk loading vs upload)")]
        [SerializeField] private bool debugSkipBRGUpload = false;
        private bool _skipBRGUploadActive;

        #endregion

#if DEBUG
        static readonly ProfilerMarker s_MarkerUpdate = new ProfilerMarker("DetailRegisterer.Update");
        static readonly ProfilerMarker s_MarkerProcessQueues = new ProfilerMarker("DetailRegisterer.ProcessQueues");
        static readonly ProfilerMarker s_MarkerTargetChunks = new ProfilerMarker("DetailRegisterer.TargetChunks");
        static readonly ProfilerMarker s_MarkerCompleteJobs = new ProfilerMarker("DetailRegisterer.CompleteJobs");
        static readonly ProfilerMarker s_MarkerUploadChunk = new ProfilerMarker("DetailRegisterer.UploadChunk");

        static readonly ProfilerMarker s_MarkerBuildPrototypes = new ProfilerMarker("DetailRegisterer.BuildPrototypes");
        // one of these three names the cache step, so the profiler shows which path ran
        static readonly ProfilerMarker s_MarkerCacheTerrainData = new ProfilerMarker("DetailRegisterer.CacheTerrainData");
        static readonly ProfilerMarker s_MarkerCacheToScriptableObject = new ProfilerMarker("DetailRegisterer.CacheToScriptableObject");
        static readonly ProfilerMarker s_MarkerLoadFromScriptableObject = new ProfilerMarker("DetailRegisterer.LoadFromScriptableObject");
        static readonly ProfilerMarker s_MarkerLoadAllPatches = new ProfilerMarker("DetailRegisterer.LoadAllPatches");

        // Load* runs under the two TerrainData paths, Read* under the cache path, so the profiler
        // reports them as separate rows instead of merging them by name
        static readonly ProfilerMarker s_MarkerCacheHeightmap = new ProfilerMarker("Heightmap");
        static readonly ProfilerMarker s_MarkerGetSupportedLayers = new ProfilerMarker("GetSupportedLayers");
        static readonly ProfilerMarker s_MarkerLoadDetailLayers = new ProfilerMarker("LoadDetailLayers");
        static readonly ProfilerMarker s_MarkerLoadHoles = new ProfilerMarker("LoadHoles");
        static readonly ProfilerMarker s_MarkerLoadLayerConfigs = new ProfilerMarker("LoadLayerConfigs");
        static readonly ProfilerMarker s_MarkerReadDetailLayers = new ProfilerMarker("ReadDetailLayers");
        static readonly ProfilerMarker s_MarkerReadHoles = new ProfilerMarker("ReadHoles");
        static readonly ProfilerMarker s_MarkerReadLayerConfigs = new ProfilerMarker("ReadLayerConfigs");

        // the async path finishes its conversion here, outside CacheTerrainData
        static readonly ProfilerMarker s_MarkerHeightmapReadback = new ProfilerMarker("DetailRegisterer.HeightmapReadback");
#endif

        #region runtime state

        private float _detailDistance;

        private static float s_detailRenderDistance = float.MaxValue;

        /// <summary>Global detail render distance. Assigning re-applies to all loaded detail chunks.</summary>
        public static float DetailRenderDistance
        {
            get => s_detailRenderDistance;
            set
            {
                if (s_detailRenderDistance == value) return;
                s_detailRenderDistance = value;
                foreach (var reg in s_activeRegisterers)
                    reg.ApplyDetailRenderDistance();
            }
        }

        private int _patchCount;
        private float _patchWorldSize;    // x dimension
        private float _patchWorldSizeZ;   // z dimension, differs from x on rectangular terrains
        private Vector3 _terrainPosition;
        private Vector3 _terrainSize;

        // chunk-level streaming queues
        private Queue<Vector2Int> _loadQueue = new();
        private Queue<Vector2Int> _unloadQueue = new();
        private Queue<Vector2Int> _extractQueue = new();
        private HashSet<Vector2Int> _unloadQueueSet = new();
        private HashSet<Vector2Int> _extractQueueSet = new();

        // unified tracking: all chunks that are loaded, pending, or queued
        private HashSet<Vector2Int> _activeChunksSet = new();

        // extracted to zero instances
        private HashSet<Vector2Int> _emptyDetailChunks = new();

        // static scratch buffers shared across all terrains
        private static NativeBitArray s_targetChunkBits; // [y * chunksPerAxis + x]
        private static NativeList<int2> s_targetChunkList; // set chunk coords, parallel to s_targetChunkBits
        private static List<(Vector2Int coord, float distSq)> s_chunkSortBuffer = new();
        private static List<Vector2Int> s_emptyEvictBuffer = new();
        private static readonly List<TerrainBRGRegisterer> s_streamingRegisterers = new();
        private static readonly List<TerrainBRGRegisterer> s_streamingSnapshot = new();
        private static uint s_streamingTurnFrame;
        private static int s_streamingTurn;
        private static bool s_updatingStreaming;
        private static bool s_deferDetailScheduling;

        private int _totalLoadedDetailInstances;
        private int _allocatedDetailChunkCount;

        // detail chunk tracking
        private HashSet<Vector2Int> _loadedDetailChunks = new();
        private Dictionary<Vector2Int, int> _detailChunkBRGChunkIds = new();

        // terrain detail layer idx -> global BRG proto index, size = _resolvedDetailPrefabs.Length, -1 = unmapped
        private int[] _detailLayerToGlobalProto;
        // mesh protrusion from instance origin
        private Vector3 _detailProtrusionPos = Vector3.one;
        private Vector3 _detailProtrusionNeg = Vector3.one;

        private bool _firstUpdate = true;
        private bool _detailsInitialized;
        private bool _detailQueuesPrepared;

        // static comparer boxed once at class init
        private static readonly IComparer<(Vector2Int coord, float distSq)> kChunkDistanceComparer = new ChunkDistanceComparer();
        private struct ChunkDistanceComparer : IComparer<(Vector2Int coord, float distSq)>
        {
            public int Compare((Vector2Int coord, float distSq) a, (Vector2Int coord, float distSq) b)
                => a.distSq.CompareTo(b.distSq);
        }

        // cached detail layer data for optimized extraction
        private int _detailResolution;
        private int _detailResolutionPerPatch;
        private float _detailCellSize;          // world size of one detail cell

        // detail chunk grid
        private float _detailChunkSize;
        private float _detailChunkSizeZ;
        private int _detailChunksPerAxis;
        private int _patchesPerDetailChunk;

        // squared distance from point to closest edge of a detail chunk AABB (XZ only)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private float ChunkEdgeDistanceSq(Vector2Int chunkCoord, Vector3 point)
        {
            var (startX, startZ, endX, endZ) = GetDetailChunkPatchRange(chunkCoord);
            float minX = _terrainPosition.x + startX * _patchWorldSize;
            float minZ = _terrainPosition.z + startZ * _patchWorldSizeZ;
            float maxX = _terrainPosition.x + endX * _patchWorldSize;
            float maxZ = _terrainPosition.z + endZ * _patchWorldSizeZ;
            float dx = math.clamp(point.x, minX, maxX) - point.x;
            float dz = math.clamp(point.z, minZ, maxZ) - point.z;
            return dx * dx + dz * dz;
        }

        // true if any camera is within unload range of the terrain AABB
        private bool TerrainInRange(NativeList<float3> cameraPositions)
        {
            float maxDist = _detailDistance + BRGInstancedRendererConfig.Instance.terrainDetailUnloadHysteresis;
            float maxDistSq = maxDist * maxDist;
            float tMinX = _terrainPosition.x, tMaxX = _terrainPosition.x + _terrainSize.x;
            float tMinZ = _terrainPosition.z, tMaxZ = _terrainPosition.z + _terrainSize.z;
            for (int c = 0; c < cameraPositions.Length; c++)
            {
                float3 p = cameraPositions[c];
                float dx = math.clamp(p.x, tMinX, tMaxX) - p.x;
                float dz = math.clamp(p.z, tMinZ, tMaxZ) - p.z;
                if (dx * dx + dz * dz <= maxDistSq) return true;
            }
            return false;
        }

        #endregion

        #region initialization & shutdown

        private void InitializeDetails()
        {
            if (_terrain == null || _terrain.terrainData == null)
            {
                Debug.LogError("TerrainBRGRegisterer[Details]: Cannot initialize - terrain or terrainData is null");
                return;
            }

            _terrainData = _terrain.terrainData;
            _firstUpdate = true;
            _detailQueuesPrepared = false;
            // latched so shutdown always mirrors what this init registered
            _skipBRGUploadActive = debugSkipBRGUpload;

            // verify cache was populated
            if (_cachedDetailPrototypes == null)
            {
                Debug.LogError("TerrainBRGRegisterer[Details]: Failed to cache detail prototypes - terrainData.detailPrototypes returned null");
                return;
            }

            if (!_detailExtractBuffer.IsCreated)
                _detailExtractBuffer = new NativeList<InstanceData>(kExtractBufferInitialCapacity, Allocator.Persistent);

            _patchCount = _terrainData.detailPatchCount;
            if (_patchCount <= 0)
            {
                Debug.LogWarning("TerrainBRGRegisterer[Details]: detailPatchCount is 0, skipping detail init");
                return;
            }
            _terrainPosition = _terrain.transform.position;
            _terrainSize = _terrainData.size;
            _patchWorldSize = _terrainSize.x / _patchCount;
            _patchWorldSizeZ = _terrainSize.z / _patchCount;

            // cache detail resolution data
            _detailResolution = _terrainData.detailResolution;
            if (_detailResolution <= 0)
            {
                Debug.LogWarning("TerrainBRGRegisterer[Details]: detailResolution is 0, skipping detail init");
                return;
            }
            _detailResolutionPerPatch = _detailResolution / _patchCount;
            _detailCellSize = _terrainSize.x / _detailResolution;

            // snap detail chunk grid to closest multiple of patch size
            _patchesPerDetailChunk = math.max(1, (int)math.round(detailChunkSize / _patchWorldSize));
            _detailChunkSize = _patchesPerDetailChunk * _patchWorldSize;
            _detailChunkSizeZ = _patchesPerDetailChunk * _patchWorldSizeZ;

            // calculate detail chunk grid dimensions
            _detailChunksPerAxis = (_patchCount + _patchesPerDetailChunk - 1) / _patchesPerDetailChunk;

            // grow static scratch buffer if this terrain needs more slots
            int totalChunks = _detailChunksPerAxis * _detailChunksPerAxis;
            if (!s_targetChunkBits.IsCreated || s_targetChunkBits.Length < totalChunks)
            {
                if (s_targetChunkBits.IsCreated) s_targetChunkBits.Dispose();
                s_targetChunkBits = new NativeBitArray(totalChunks, Allocator.Persistent);
            }
            if (!s_targetChunkList.IsCreated)
                s_targetChunkList = new NativeList<int2>(totalChunks, Allocator.Persistent);
            else if (s_targetChunkList.Capacity < totalChunks)
                s_targetChunkList.Capacity = totalChunks;

            _loadQueue.Clear();
            _unloadQueue.Clear();
            _extractQueue.Clear();
            _unloadQueueSet.Clear();
            _extractQueueSet.Clear();
            _activeChunksSet.Clear();
            _emptyDetailChunks.Clear();
            _loadedDetailChunks.Clear();
            _detailChunkBRGChunkIds.Clear();

            _detailDistance = _terrain.detailObjectDistance;
#if UNITY_EDITOR
            _lastKnownDetailDistance = _terrain.detailObjectDistance;
#endif

            if (_detailDistance <= 0)
            {
                Debug.Log("TerrainBRGRegisterer[Details]: Terrain detailObjectDistance is 0, skipping detail init");
                return;
            }

            // log basic init info if debug enabled
#if DEBUG
            if (enableDebugLogging)
            {
                bool isRectangular = math.abs(_patchWorldSize - _patchWorldSizeZ) > 0.01f;

                Debug.Log($"TerrainBRGRegisterer[Details]: Init - detailDistance={_detailDistance}, patchCount={_patchCount}, patchSize={_patchWorldSize:F1}m * {_patchWorldSizeZ:F1}m{(isRectangular ? " (RECTANGULAR!)" : "")}, " +
                          $"detailRes={_detailResolution}, resPerPatch={_detailResolutionPerPatch}, cellSize={_detailCellSize:F3}m, useUnityTransforms={useUnityTransforms}");
                Debug.Log($"TerrainBRGRegisterer[Details]: Detail chunks - chunkSize={_detailChunkSize:F1}m, chunksPerAxis={_detailChunksPerAxis}, " +
                          $"patchesPerChunk={_patchesPerDetailChunk}x{_patchesPerDetailChunk} ({_patchesPerDetailChunk * _patchesPerDetailChunk} patches per chunk)");
            }
#endif

#if DEBUG
            s_MarkerBuildPrototypes.Begin();
#endif
            ResolveDetailPrefabs();

            // build prototype data and register with BRG system
            BuildPrototypeData();
#if DEBUG
            s_MarkerBuildPrototypes.End();
#endif
            // cache terrain data into NativeArrays; must run after BuildPrototypeData.
            // names its own marker inside, once it knows whether the cache was used
            CacheTerrainData();


#if DEBUG
            if (enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details]: Ready - chunk system will auto-init on first alloc");
#endif

#if UNITY_EDITOR
            UpdateDetailStateCache();
#endif

            // decide startup loading mode; an async cache defers this to OnDetailCacheReady
            uint generation = _cacheGeneration;
            bool loadAllNow = !useStreaming && _cacheReady;
            if (loadAllNow)
            {
#if DEBUG
                s_MarkerLoadAllPatches.Begin();
#endif
                LoadAllPatches();
#if DEBUG
                s_MarkerLoadAllPatches.End();
#endif
            }

            if (generation != _cacheGeneration) return;
            _detailsInitialized = true;

            if (BRGSystem != null)
            {
                if (s_streamingRegisterers.Count == 0)
                    BRGSystem.OnStreamingPositionsReady += UpdateDetailStreaming;
                s_streamingRegisterers.Add(this);
            }
        }

        private void ShutdownDetails()
        {
            s_streamingRegisterers.Remove(this);
            if (BRGSystem != null && s_streamingRegisterers.Count == 0)
                BRGSystem.OnStreamingPositionsReady -= UpdateDetailStreaming;
            FlushPendingJobs();

            _detailExtractBuffer.DisposeIfCreated();
            DisposeTerrainDataCache();

            // release detail chunks first so grass protos have 0 instances at removal
            if (!_skipBRGUploadActive)
            {
                var detailCoords = new List<Vector2Int>(_loadedDetailChunks);
                for (int i = 0; i < detailCoords.Count; i++)
                    ReleaseDetailChunk(detailCoords[i]);
            }
            if (_detailLayerToGlobalProto != null && !_skipBRGUploadActive)
            {
                for (int i = 0; i < _detailLayerToGlobalProto.Length; i++)
                {
                    int globalIdx = _detailLayerToGlobalProto[i];
                    if (globalIdx >= 0) UnregisterRenderSignature(globalIdx);
                }
            }
            _detailLayerToGlobalProto = null;

            // grass release must follow the unregister loop
#if URP_INSTALLED   //texture grass
            ReleaseGrassEntries();
#endif

            // clear local metadata
            _loadQueue.Clear();
            _extractQueue.Clear();
            _unloadQueue.Clear();
            _extractQueueSet.Clear();
            _unloadQueueSet.Clear();
            _activeChunksSet.Clear();
            _emptyDetailChunks.Clear();

            _loadedDetailChunks.Clear();
            _detailChunkBRGChunkIds.Clear();

            _totalLoadedDetailInstances = 0;
            _allocatedDetailChunkCount = 0;
            _detailsInitialized = false;
            _detailQueuesPrepared = false;
        }

        #endregion

        #region prototype building

        // resolve detail prefabs from terrain prototypes + BRGTerrainDetailOverride (null = texture grass)
        public GameObject[] ResolveDetailPrefabs()
        {
            if (_terrain == null) TryGetComponent(out _terrain);
            var td = _terrain != null ? _terrain.terrainData : null;
            var protos = _cachedDetailPrototypes ?? (td != null ? td.detailPrototypes : null);
            if (protos == null) return _resolvedDetailPrefabs = Array.Empty<GameObject>();

            var resolved = new GameObject[protos.Length];
            for (int i = 0; i < protos.Length; i++)
            {
                var proto = protos[i];
                if (!proto.usePrototypeMesh || proto.prototype == null) continue;
                resolved[i] = proto.prototype.TryGetComponent<BRGTerrainDetailOverride>(out var o)
                    && o.enabled && o.overridePrefab != null
                    ? o.overridePrefab
                    : proto.prototype;
            }
            return _resolvedDetailPrefabs = resolved;
        }

        private void BuildPrototypeData()
        {
            _detailLayerToGlobalProto = null;

            if (_resolvedDetailPrefabs == null) ResolveDetailPrefabs();

            DetailPrototype[] detailProtos = _cachedDetailPrototypes;

            _detailLayerToGlobalProto = new int[_resolvedDetailPrefabs.Length];
            Array.Fill(_detailLayerToGlobalProto, -1);
            _detailProtrusionPos = Vector3.one;
            _detailProtrusionNeg = Vector3.one;
            var config = BRGInstancedRendererConfig.Instance;
            for (int i = 0; i < _resolvedDetailPrefabs.Length; i++)
            {
                if (_resolvedDetailPrefabs[i] == null)
                {
#if URP_INSTALLED   //texture grass is urp only
                    if (!_skipBRGUploadActive && detailProtos != null && i < detailProtos.Length)
                    {
                        int texIdx = BuildTextureGrassPrototype(detailProtos[i]);
                        if (texIdx >= 0)
                        {
                            _detailLayerToGlobalProto[i] = texIdx;
                            AccumulateDetailProtrusion(BRGSystem.GetPrototype(texIdx), detailProtos[i]);
                        }
                    }
#endif
                    continue;
                }

                int layer = config.preserveDetailPrototypeLayers
                    ? _resolvedDetailPrefabs[i].layer : _terrain.gameObject.layer;
                RenderSignature sig = null;
                int retainedIdx = -1;
                if (!_skipBRGUploadActive)
                    sig = TryRetainCachedSignature(_resolvedDetailPrefabs[i], layer, detail: true, out retainedIdx);
                bool retained = sig != null;
                if (!retained)
                {
                    sig = ExtractRenderSignature(_resolvedDetailPrefabs[i]);
                    if (sig?.mesh == null) continue;
                }

                try
                {
                    if (detailProtos != null && i < detailProtos.Length)
                        AccumulateDetailProtrusion(sig, detailProtos[i]);
                }
                finally
                {
                    if (_skipBRGUploadActive)
                        BRGSystem.ReleaseSignatureCombinedMeshes(sig);
                }

                if (_skipBRGUploadActive)
                {
                    _detailLayerToGlobalProto[i] = i;
                    continue;
                }

                if (retained)
                {
                    _detailLayerToGlobalProto[i] = retainedIdx;
                    continue;
                }

                if (!config.preserveDetailPrototypeLayers)
                    sig.OverrideLayer(_terrain.gameObject.layer);

                // terrain details default to camera motion vectors
                if (!config.terrainDetailObjectMotionVectors)
                    sig.OverrideMotionVectorMode(MotionVectorGenerationMode.Camera);

                int globalIdx = RegisterExtractedRenderSignature(sig);
                if (globalIdx < 0) continue;
                _detailLayerToGlobalProto[i] = globalIdx;
                CacheRegisteredSignature(_resolvedDetailPrefabs[i], layer, detail: true, globalIdx);
            }

#if UNITY_EDITOR
            _rendererHashDirty = true;
#endif
        }

        private void AccumulateDetailProtrusion(RenderSignature signature, DetailPrototype prototype)
        {
            if (signature == null) return;
            for (int lod = 0; lod < signature.LODCount; lod++)
            {
                var mesh = signature.GetLODMesh(lod);
                if (mesh != null) AccumulateDetailProtrusion(mesh.bounds, prototype);
            }
        }

        private void AccumulateDetailProtrusion(Bounds bounds, DetailPrototype prototype)
        {
            float3 reach = math.abs((float3)bounds.center) + (float3)bounds.extents;
            float width = math.max(math.abs(prototype.minWidth), math.abs(prototype.maxWidth));
            float height = math.max(math.abs(prototype.minHeight), math.abs(prototype.maxHeight));
            float horizontal = math.length(reach.xz) * width;
            Vector3 positive, negative;
            if (prototype.alignToGround > 0f)
            {
                float radius = math.length(new float2(horizontal, reach.y * height));
                positive = negative = Vector3.one * radius;
            }
            else
            {
                float minY = bounds.min.y, maxY = bounds.max.y;
                float4 scaledY = new float4(minY, maxY, minY, maxY)
                    * new float4(prototype.minHeight, prototype.minHeight, prototype.maxHeight, prototype.maxHeight);
                positive = new Vector3(horizontal, math.max(0f, math.cmax(scaledY)), horizontal);
                negative = new Vector3(horizontal, math.max(0f, -math.cmin(scaledY)), horizontal);
            }
            _detailProtrusionPos = Vector3.Max(_detailProtrusionPos, positive);
            _detailProtrusionNeg = Vector3.Max(_detailProtrusionNeg, negative);
        }

        #endregion

        #region streaming

        private static void UpdateDetailStreaming()
        {
            if (s_updatingStreaming || s_streamingRegisterers.Count == 0) return;
            s_updatingStreaming = true;
            try
            {
                s_streamingSnapshot.Clear();
                s_streamingSnapshot.AddRange(s_streamingRegisterers);
                uint frame = s_streamingSnapshot[0].BRGSystem.RenderCycleCounter;
                if (s_streamingTurnFrame != frame)
                {
                    s_streamingTurnFrame = frame;
                    s_streamingTurn = (s_streamingTurn + 1) % s_streamingSnapshot.Count;
                }
                s_deferDetailScheduling = true;
                for (int i = 0; i < s_streamingSnapshot.Count; i++)
                {
                    var registerer = s_streamingSnapshot[(s_streamingTurn + i) % s_streamingSnapshot.Count];
                    if (registerer == null || !registerer._detailsInitialized) continue;
                    registerer._detailQueuesPrepared = false;
                    try { registerer.OnStreamingPositionsReady(); }
                    catch (Exception e)
                    {
                        registerer._detailQueuesPrepared = false;
                        Debug.LogException(e, registerer);
                    }
                }
                s_deferDetailScheduling = false;
                for (int i = 0; i < s_streamingSnapshot.Count; i++)
                {
                    var registerer = s_streamingSnapshot[(s_streamingTurn + i) % s_streamingSnapshot.Count];
                    if (registerer == null || !registerer._detailsInitialized || !registerer._detailQueuesPrepared) continue;
                    try
                    {
                        uint generation = registerer._cacheGeneration;
                        registerer.ProcessPatchQueues();
                        if (generation == registerer._cacheGeneration)
                            registerer._firstUpdate = false;
                    }
                    catch (Exception e) { Debug.LogException(e, registerer); }
                }
            }
            finally
            {
                s_streamingSnapshot.Clear();
                s_updatingStreaming = false;
                s_deferDetailScheduling = false;
            }
        }

        private bool DetailChunkInRange(Vector2Int coord)
        {
            if (!useStreaming) return true;
            var positions = BRGSystem.StreamingCameraPositions;
            float distanceSq = _detailDistance * _detailDistance;
            for (int i = 0; i < positions.Length; i++)
                if (ChunkEdgeDistanceSq(coord, positions[i]) <= distanceSq) return true;
            return false;
        }

        private void ClearQueuedDetailChunks()
        {
            while (_loadQueue.Count > 0)
            {
                var coord = _loadQueue.Dequeue();
                if (!_loadedDetailChunks.Contains(coord) && !_pendingCoords.Contains(coord))
                    _activeChunksSet.Remove(coord);
            }
            while (_extractQueue.Count > 0)
            {
                var coord = _extractQueue.Dequeue();
                if (!_loadedDetailChunks.Contains(coord) && !_pendingCoords.Contains(coord))
                    _activeChunksSet.Remove(coord);
            }
            _extractQueueSet.Clear();
        }

        private void OnStreamingPositionsReady()
        {
            if (!_detailsInitialized) return;

#if URP_INSTALLED
            if (BRGInstancedRendererConfig.Instance.allowTextureGrass && UpdateGrassWindIfChanged())
                return;
#endif

            // ahead of UpdateTargetChunks so _firstUpdate survives until the cache lands
            if (!_cacheReady) return;

            if (!useStreaming) return;

#if UNITY_EDITOR
            // in edit mode, throttle streaming updates
            if (!Application.isPlaying)
            {
                double currentTime = UnityEditor.EditorApplication.timeSinceStartup;
                if (updateInterval > 0 && currentTime - _editorLastUpdateTime < updateInterval)
                {
                    ProcessPatchQueues();
                    return;
                }
                _editorLastUpdateTime = currentTime;
            }
#endif

#if DEBUG
            s_MarkerUpdate.Begin();

            if (_firstUpdate && enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details] [{BRGHelpers.EntityIDString(this)}]: First streaming update, chunkSystemInitialized={BRGSystem.ChunkSystemInitialized}");
#endif

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                // poll for detailObjectDistance changes in editor
                if (_terrain != null && (Time.frameCount & 63) == 0)
                {
                    float currentDetailDistance = _terrain.detailObjectDistance;
                    if (!BRGBurstHelpers.Approximately(currentDetailDistance, _detailDistance))
                    {
                        _detailDistance = currentDetailDistance;
                        if (enableDebugLogging)
                            Debug.Log($"TerrainBRGRegisterer[Details]: Detail distance changed ({_detailDistance}m), refreshing...");
                        Refresh();
                        s_MarkerUpdate.End();
                        return;
                    }
                }
            }
#endif

            var positions = BRGSystem.StreamingCameraPositions;
            if (positions.Length == 0)
            {
#if DEBUG
                s_MarkerUpdate.End();
                if (_firstUpdate && enableDebugLogging)
                    Debug.LogWarning("TerrainBRGRegisterer[Details]: No streaming camera positions available!");
#endif
                return;
            }

            // skip terrain entirely if all cameras are beyond unload range
            if (!_firstUpdate && !TerrainInRange(positions))
            {
                ClearQueuedDetailChunks();
                // every empty marker is out of range too, and step 5 does not run on this path
                _emptyDetailChunks.Clear();

                // queue all loaded chunks for unload
                foreach (var chunkCoord in _loadedDetailChunks)
                {
                    if (!_unloadQueueSet.Contains(chunkCoord))
                    {
                        _unloadQueue.Enqueue(chunkCoord);
                        _unloadQueueSet.Add(chunkCoord);
                    }
                }
                ProcessPatchQueues();
#if DEBUG
                s_MarkerUpdate.End();
#endif
                return;
            }

            uint generation = _cacheGeneration;
            UpdateTargetChunks(positions);
            ProcessPatchQueues();
            if (generation == _cacheGeneration && !s_deferDetailScheduling) _firstUpdate = false;

#if DEBUG
            s_MarkerUpdate.End();
#endif
        }

        private void UpdateTargetChunks(NativeList<float3> cameraPositions)
        {
#if DEBUG
            s_MarkerTargetChunks.Begin();
#endif
            int camCount = cameraPositions.Length;
            float hysteresis = BRGInstancedRendererConfig.Instance.terrainDetailUnloadHysteresis;
            float unloadDistanceSq = (_detailDistance + hysteresis) * (_detailDistance + hysteresis);

            // step 1: build target chunk set
            int cpa = _detailChunksPerAxis;

            var camArray = cameraPositions.AsArray();

            DetailExtractionHelpers.BuildTargetChunkBits(
                ref s_targetChunkBits, ref s_targetChunkList, in camArray, camCount,
                cpa, _detailDistance,
                _terrainPosition.x, _terrainPosition.z,
                _detailChunkSize, _detailChunkSizeZ,
                _patchWorldSize, _patchWorldSizeZ,
                _patchesPerDetailChunk, _patchCount);

#if DEBUG
            if (_firstUpdate && enableDebugLogging)
            {
                int targetCount = s_targetChunkList.Length;
                Debug.Log($"TerrainBRGRegisterer[Details]: FIRST UpdateTargetChunks - {camCount} cameras, detailDist={_detailDistance}, target={targetCount} chunks");
            }
#endif

            // step 2: cancel pending chunk unloads for chunks back in target
            int unloadCount = _unloadQueue.Count;
            for (int i = 0; i < unloadCount; i++)
            {
                var chunkCoord = _unloadQueue.Dequeue();
                if (s_targetChunkBits.IsSet(chunkCoord.y * cpa + chunkCoord.x))
                    _unloadQueueSet.Remove(chunkCoord); // cancelled, back in target
                else
                    _unloadQueue.Enqueue(chunkCoord); // still out of range, keep queued
            }

            // step 3: queue loads for target chunks not yet active
            s_chunkSortBuffer.Clear();
            for (int i = 0; i < s_targetChunkList.Length; i++)
            {
                int2 tc = s_targetChunkList[i];
                var chunkCoord = new Vector2Int(tc.x, tc.y);
                if (_activeChunksSet.Contains(chunkCoord) || _emptyDetailChunks.Contains(chunkCoord)) continue;

                float minDistSq = float.MaxValue;
                for (int c = 0; c < camCount; c++)
                {
                    float d = ChunkEdgeDistanceSq(chunkCoord, cameraPositions[c]);
                    if (d < minDistSq) minDistSq = d;
                }
                s_chunkSortBuffer.Add((chunkCoord, minDistSq));
            }

#if DEBUG
            if (_firstUpdate && enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details]: FIRST - {s_chunkSortBuffer.Count} new chunks to queue");
#endif

            s_chunkSortBuffer.Sort(kChunkDistanceComparer);
            foreach (var (chunkCoord, _) in s_chunkSortBuffer)
            {
                _loadQueue.Enqueue(chunkCoord);
                _activeChunksSet.Add(chunkCoord);
            }

            // step 4: queue unloads for loaded chunks no longer in target, with hysteresis
            foreach (var chunkCoord in _loadedDetailChunks)
            {
                if (s_targetChunkBits.IsSet(chunkCoord.y * cpa + chunkCoord.x)) continue;
                if (_unloadQueueSet.Contains(chunkCoord)) continue;

                float minDistSq = float.MaxValue;
                for (int c = 0; c < camCount; c++)
                {
                    float d = ChunkEdgeDistanceSq(chunkCoord, cameraPositions[c]);
                    if (d < minDistSq) minDistSq = d;
                }

                if (minDistSq > unloadDistanceSq)
                {
                    _unloadQueue.Enqueue(chunkCoord);
                    _unloadQueueSet.Add(chunkCoord);
                }
            }

            // step 5: drop empty markers out of range so re-entry re-extracts them
            if (_emptyDetailChunks.Count > 0)
            {
                s_emptyEvictBuffer.Clear();
                foreach (var chunkCoord in _emptyDetailChunks)
                {
                    if (s_targetChunkBits.IsSet(chunkCoord.y * cpa + chunkCoord.x)) continue;

                    float minDistSq = float.MaxValue;
                    for (int c = 0; c < camCount; c++)
                    {
                        float d = ChunkEdgeDistanceSq(chunkCoord, cameraPositions[c]);
                        if (d < minDistSq) minDistSq = d;
                    }

                    if (minDistSq > unloadDistanceSq)
                        s_emptyEvictBuffer.Add(chunkCoord);
                }

                for (int i = 0; i < s_emptyEvictBuffer.Count; i++)
                    _emptyDetailChunks.Remove(s_emptyEvictBuffer[i]);
            }
#if DEBUG
            s_MarkerTargetChunks.End();
#endif
        }

        // resets global streaming budgets once per frame
        private void ResetBudgetIfNewFrame()
        {
            uint frame = BRGSystem.RenderCycleCounter;
            if (s_budgetResetFrame == frame) return;
            s_budgetResetFrame = frame;
            var config = BRGInstancedRendererConfig.Instance;
            s_extractBudget = config.terrainMaxUploadsPerFrame;
            s_unloadBudget = config.terrainMaxUnloadsPerFrame;
            s_pendingJobCount = 0;
            // count all in-flight jobs across active terrains
            foreach (var reg in s_activeRegisterers)
            {
                if (reg != null)
                    s_pendingJobCount += reg._pendingJobs.Count;
            }
        }

        private void ProcessPatchQueues()
        {
            // extraction reads the cached arrays; an in-flight readback is still writing them
            if (!_cacheReady) return;
            uint generation = _cacheGeneration;
            if (s_deferDetailScheduling) _detailQueuesPrepared = true;
#if DEBUG
            using var processQueuesScope = s_MarkerProcessQueues.Auto();
#endif
            ResetBudgetIfNewFrame();

            int extracted = 0;
            int queued = 0;
            var config = BRGInstancedRendererConfig.Instance;

            bool forceCompleteAll = _firstUpdate && config.terrainSkipThrottleOnStart;
            int extractLimit = forceCompleteAll ? int.MaxValue : math.max(0, s_extractBudget);
            int queueLimit = forceCompleteAll ? int.MaxValue : math.max(extractLimit * 2, config.terrainMaxConcurrentJobs);

#if DEBUG
            if (_firstUpdate && enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details]: FIRST ProcessPatchQueues - loadQueue={_loadQueue.Count}, extractQueue={_extractQueue.Count}, loaded={_loadedDetailChunks.Count} chunks, extractLimit={extractLimit}, queueLimit={queueLimit}");
#endif

            // phase 1: move chunks from load queue to extract queue
            while (_loadQueue.Count > 0 && queued < queueLimit)
            {
                var chunkCoord = _loadQueue.Dequeue();
                if (!_loadedDetailChunks.Contains(chunkCoord) && !_pendingCoords.Contains(chunkCoord) && !_extractQueueSet.Contains(chunkCoord))
                {
                    if (!DetailChunkInRange(chunkCoord))
                    {
                        _activeChunksSet.Remove(chunkCoord);
                        continue;
                    }
                    _extractQueue.Enqueue(chunkCoord);
                    _extractQueueSet.Add(chunkCoord);
                    _activeChunksSet.Add(chunkCoord);
                    queued++;
                }
            }

#if DEBUG
            if (_firstUpdate && enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details]: Phase1 complete - moved {queued} chunks, loadQueue now={_loadQueue.Count}, extractQueue now={_extractQueue.Count}");
#endif

            // phase 2: extract and upload chunks
            bool useJobPath = !useUnityTransforms;
            int maxConcurrentJobs = config.terrainMaxConcurrentJobs;

            // phase 2a: complete finished extraction jobs and upload results
#if DEBUG
            s_MarkerCompleteJobs.Begin();
#endif
            extracted += CompleteReadyChunkJobs(extractLimit,
                forceCompleteAll || config.terrainCompleteJobsSameFrame);
#if DEBUG
            s_MarkerCompleteJobs.End();
#endif
            if (generation != _cacheGeneration) return;

            // phase 2b: schedule new extraction jobs / sync-extract
            int scheduled = 0;
            while (!s_deferDetailScheduling && _extractQueue.Count > 0)
            {
                if (!forceCompleteAll)
                {
                    if (useJobPath && s_pendingJobCount >= math.max(1, maxConcurrentJobs)) break;
                    if (!useJobPath && extracted >= extractLimit) break;
                    if (useJobPath && config.terrainCompleteJobsSameFrame && scheduled >= extractLimit - extracted) break;
                }

                var chunkCoord = _extractQueue.Dequeue();
                _extractQueueSet.Remove(chunkCoord);
                if (_loadedDetailChunks.Contains(chunkCoord) || _pendingCoords.Contains(chunkCoord))
                    continue;
                if (!DetailChunkInRange(chunkCoord))
                {
                    _activeChunksSet.Remove(chunkCoord);
                    continue;
                }

                if (useJobPath)
                {
                    ScheduleChunkJob(chunkCoord);
                    s_pendingJobCount++;
                    scheduled++;
                }
                else
                {
                    LoadDetailChunkUnity(chunkCoord);
                    if (generation != _cacheGeneration) return;
                    extracted++;

#if DEBUG
                    if (enableDebugLogging)
                        Debug.Log($"TerrainBRGRegisterer[Details]: Loaded chunk ({chunkCoord.x}, {chunkCoord.y})");
#endif
                }
            }

            // hand the batch to worker threads now; otherwise they idle until the next implicit flush
            if (scheduled > 0) JobHandle.ScheduleBatchedJobs();

            // phase 2c: force-complete pending jobs if required
            bool forceCompleteNow = forceCompleteAll || (config.terrainCompleteJobsSameFrame && _pendingJobs.Count > 0);
            if (forceCompleteNow)
            {
                extracted += CompleteReadyChunkJobs(extractLimit - extracted, true);
                if (generation != _cacheGeneration) return;
            }

            // deduct extracts from global budget
            s_extractBudget -= extracted;

#if DEBUG
            if (_firstUpdate && enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details]: Phase2 complete - extracted {extracted} chunks, loaded now={_loadedDetailChunks.Count}, {_pendingJobs.Count} jobs pending");
#endif

            if (!s_deferDetailScheduling && _firstUpdate && extracted > 0)
            {
#if DEBUG
                if (enableDebugLogging)
                    Debug.Log($"TerrainBRGRegisterer[Details]: FIRST load complete - {_loadedDetailChunks.Count} chunks, {_totalLoadedDetailInstances} instances, {_pendingJobs.Count} jobs pending");
#endif
                if (_pendingJobs.Count == 0)
                    _firstUpdate = false;
            }
            else if (!s_deferDetailScheduling && _firstUpdate && _loadQueue.Count == 0 && _extractQueue.Count == 0 && _pendingJobs.Count == 0)
            {
#if DEBUG
                if (enableDebugLogging)
                    Debug.Log($"TerrainBRGRegisterer[Details]: FIRST update - no chunks to load (queues empty)");
#endif
                _firstUpdate = false;
            }

            // phase 3: unload chunks atomically
            int unloaded = 0;
            while (_unloadQueue.Count > 0 && unloaded < s_unloadBudget)
            {
                var chunkCoord = _unloadQueue.Dequeue();
                _unloadQueueSet.Remove(chunkCoord);
                if (_loadedDetailChunks.Contains(chunkCoord))
                {
                    ReleaseDetailChunk(chunkCoord);
                    _activeChunksSet.Remove(chunkCoord);
                    unloaded++;

#if DEBUG
                    if (enableDebugLogging)
                        Debug.Log($"TerrainBRGRegisterer[Details]: Unloaded chunk ({chunkCoord.x}, {chunkCoord.y})");
#endif
                }
            }
            s_unloadBudget -= unloaded;
        }

        private int CompleteReadyChunkJobs(int limit, bool force)
        {
            uint generation = _cacheGeneration;
            int completed = 0;
            for (int i = 0; i < _pendingJobs.Count;)
            {
                var pending = _pendingJobs[i];
                if (!pending.handle.IsCompleted && !force)
                {
                    i++;
                    continue;
                }
                bool inRange = DetailChunkInRange(pending.coord);
                if (inRange && completed >= limit)
                {
                    i++;
                    continue;
                }
                s_pendingJobCount--;
                CompletePendingChunkJob(i, inRange);
                if (inRange) completed++;
                if (generation != _cacheGeneration) break;
            }
            return completed;
        }

        // loads all terrain detail chunks at once for non-streaming mode
        private void LoadAllPatches()
        {
            uint generation = _cacheGeneration;
            int chunksPerAxis = (_patchCount + _patchesPerDetailChunk - 1) / _patchesPerDetailChunk;

            if (useUnityTransforms)
            {
                for (int cy = 0; cy < chunksPerAxis; cy++)
                    for (int cx = 0; cx < chunksPerAxis; cx++)
                    {
                        LoadDetailChunkUnity(new Vector2Int(cx, cy));
                        if (generation != _cacheGeneration) return;
                    }
            }
            else
            {
                for (int cy = 0; cy < chunksPerAxis; cy++)
                    for (int cx = 0; cx < chunksPerAxis; cx++)
                        ScheduleChunkJob(new Vector2Int(cx, cy));

                _pendingJobs.Reverse();
                while (_pendingJobs.Count > 0)
                {
                    CompletePendingChunkJob(_pendingJobs.Count - 1, true);
                    if (generation != _cacheGeneration) return;
                }
            }

#if DEBUG
            if (enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Details]: Loaded all {_loadedDetailChunks.Count} chunks ({_totalLoadedDetailInstances:N0} instances in {_allocatedDetailChunkCount} BRG chunks)");
#endif
        }

        #endregion
    }
}
