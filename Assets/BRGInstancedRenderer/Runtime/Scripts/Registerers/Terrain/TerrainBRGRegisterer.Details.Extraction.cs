// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace BRGInstancedRenderer
{
    // detail extraction, upload, and unloading
    public partial class TerrainBRGRegisterer
    {
        #region cached terrain data

        // cached terrain data
        private NativeArray<ushort> _cachedHeightmap;     // full heightmap, row-major [z * hmRes + x], unity raw heights [0,32766]
        private NativeArray<byte> _cachedDetailLayers;    // all layers packed: layer0[detailRes^2], layer1[...], ...
        private NativeBitArray _cachedHoles;               // bit-packed holes, row-major [z * holesRes + x], bit=1 solid, bit=0 hole
        private int _cachedHeightmapRes;
        private int _cachedHolesRes;
        private int _cachedDetailLayerCount;
        private DetailPrototype[] _cachedDetailPrototypes; // cached to avoid per-access managed array alloc
        private NativeArray<DetailLayerConfig> _cachedLayerConfigs; // shared read-only across all jobs
        private int _cachedRelevantLayerCount;
        private bool _useCoverageMode;                     // true if terrain uses coverage mode

        // async readback state
        private bool _cacheReady;
        private bool _heightmapFromCache;
        private int _pendingReadbacks;
        private uint _cacheGeneration;
        private uint _readbackGeneration;
        private Action<AsyncGPUReadbackRequest> _onHeightmapReadback;

        // 6000.5+ caller-buffer overloads, null on older versions
        private static Action<TerrainData, int, int, int, int, int, int[,]> s_getDetailLayerInto;
        private static Action<TerrainData, int, int, int, int, float[,]> s_getHeightsInto;
        private static Action<TerrainData, int, int, int, int, bool[,]> s_getHolesInto;
        private static bool s_terrainFillersResolved;
        private static int[,] s_detailLayerScratch;
        private static float[,] s_heightsScratch;
        private static bool[,] s_holesScratch;

        // reusable buffers to avoid GC allocations
        private NativeList<InstanceData> _detailExtractBuffer;
        private const int kExtractBufferInitialCapacity = 4096;

        // detail, heightmap and holes sections open with this; TreeChunks uses kTreeSectionHeader
        internal const int kSectionHeader = 16;

        private void CacheTerrainData()
        {
            if (_cachedDetailPrototypes == null) return; // cache not initialized yet

            // complete any in-flight jobs that reference the old cached arrays
            FlushPendingJobs();
            DisposeTerrainDataCache();
            // every readback issued below belongs to this generation; the callbacks compare against it
            _readbackGeneration = _cacheGeneration;

            // use cached prototypes, property access allocates
            int hmRes = _terrainData.heightmapResolution;
            int detRes = _detailResolution;
            int layerCount = _cachedDetailPrototypes.Length;
            if (layerCount > 0 && useUnityTransforms)
                RefreshUnityPrototypes(_terrainData);
            // edit mode does not pump AsyncGPUReadback, so the callbacks would never land
            bool async = BRGInstancedRendererConfig.Instance.allowAsyncDetailLoading && Application.isPlaying;

            // every section is resolved up front so each step can be named after the path it actually takes
            bool fromCache = TryBeginExtractedLoad(detRes, layerCount, out int cacheDataStart, out ulong cachePainted);

            _heightmapFromCache = TryBeginExtractedGrid(BRGExtractedTerrainData.Section.Heightmap, hmRes,
                hmRes * hmRes * 2, out int hmDataStart);

            int holesRes = useUnityTransforms ? 0 : _terrainData.holesResolution;
            int totalHoles = holesRes * holesRes;
            int holesDataStart = 0;
            // a bit count that is not a whole number of bytes has no AsNativeArray view, so it stays uncached
            bool holesFromCache = holesRes > 0 && (totalHoles & 7) == 0
                && TryBeginExtractedGrid(BRGExtractedTerrainData.Section.Holes, holesRes, totalHoles / 8,
                    out holesDataStart);
            bool patchOrderFromCache = TryGetExtractedSection(BRGExtractedTerrainData.Section.DetailPatchOrder,
                out int patchOrderOffset, out int patchOrderLength);
            bool geometryFromCache = TryGetExtractedSection(BRGExtractedTerrainData.Section.DetailPrototypeGeometry,
                out int geometryOffset, out int geometryLength);
            // the editor fills below can repack Payload, so the copies read the bytes these offsets index
            byte[] cachePayload = fromCache || _heightmapFromCache || holesFromCache || patchOrderFromCache || geometryFromCache
                ? extractedTerrainData.Payload : null;
#if DEBUG
            ProfilerMarker stepMarker = s_MarkerCacheTerrainData;
            if (fromCache) stepMarker = s_MarkerLoadFromScriptableObject;
#if UNITY_EDITOR
            else if (extractedTerrainData != null) stepMarker = s_MarkerCacheToScriptableObject;
#endif
            ProfilerMarker detailLayersMarker = fromCache ? s_MarkerReadDetailLayers : s_MarkerLoadDetailLayers;
            ProfilerMarker holesMarker = holesFromCache ? s_MarkerReadHoles : s_MarkerLoadHoles;
            ProfilerMarker layerConfigsMarker = fromCache ? s_MarkerReadLayerConfigs : s_MarkerLoadLayerConfigs;
            stepMarker.Begin();
#endif

            // heightmap
            // needed by both paths: job path for height sampling, Unity path for normal computation
            _cachedHeightmapRes = hmRes;
#if DEBUG
            s_MarkerCacheHeightmap.Begin();
#endif
            // both fill paths write every element, so pre-zeroing is wasted
            _cachedHeightmap = new NativeArray<ushort>(hmRes * hmRes, Allocator.Persistent,
                NativeArrayOptions.UninitializedMemory);
            if (_heightmapFromCache)
            {
                CopyExtractedGrid(cachePayload, hmDataStart, _cachedHeightmap.Reinterpret<ushort, byte>());
                if (BitConverter.ToUInt32(cachePayload, hmDataStart - kSectionHeader + 4) == 0)
                    TerrainDataCacheHelpers.ConvertLegacyHeightmap(_cachedHeightmap);
            }
            else if (!TryReadHeightmapGPU(hmRes, async))
            {
                float[,] heights = ReadHeights(hmRes);
                TerrainDataCacheHelpers.ConvertHeightmap(heights, _cachedHeightmap, hmRes * hmRes);
            }
#if DEBUG
            s_MarkerCacheHeightmap.End();
#endif

            _useCoverageMode = _terrainData.detailScatterMode == DetailScatterMode.CoverageMode;

            // detail layers needed by job path for extraction, and by editor for painting change detection
            bool needDetailLayers = !useUnityTransforms;
#if UNITY_EDITOR
            needDetailLayers = true; // editor always needs detail layers for HasPatchChanged()
#endif
            if (needDetailLayers)
            {
#if DEBUG
                detailLayersMarker.Begin();
#endif
                _cachedDetailLayerCount = layerCount;
                int cellsPerLayer = detRes * detRes;
                // a painted layer's block is fully overwritten below, so pre-zeroing it is wasted work
                _cachedDetailLayers = new NativeArray<byte>(layerCount * cellsPerLayer, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory);
                if (fromCache)
                {
                    CopyExtractedDetailLayers(cachePayload, cacheDataStart, cachePainted, layerCount, cellsPerLayer);
                }
                else
                {
#if DEBUG
                    s_MarkerGetSupportedLayers.Begin();
#endif
                    int[] supportedLayers = _terrainData.GetSupportedLayers(0, 0, detRes, detRes);
#if DEBUG
                    s_MarkerGetSupportedLayers.End();
#endif
                    // every block is either filled or cleared here; uninitialised memory must not survive the loop
                    for (int layer = 0; layer < layerCount; layer++)
                    {
                        if (IsPaintedLayer(supportedLayers, layer))
                        {
                            int[,] layerData = ReadDetailLayer(detRes, layer);
                            TerrainDataCacheHelpers.ConvertDetailLayer(layerData, _cachedDetailLayers, layer * cellsPerLayer, cellsPerLayer);
                        }
                        else
                        {
                            TerrainDataCacheHelpers.ClearLayerBlock(_cachedDetailLayers, layer * cellsPerLayer, cellsPerLayer);
                        }
                    }
#if UNITY_EDITOR
                    FillEditorDetailSection(detRes, layerCount, cellsPerLayer, supportedLayers);
#endif
                }
#if DEBUG
                detailLayersMarker.End();
#endif
            }

            // holes and layer configs only needed by job path
            if (!useUnityTransforms)
            {
#if DEBUG
                holesMarker.Begin();
#endif
                _cachedHolesRes = holesRes;
                if (holesRes > 0)
                {
                    _cachedHoles = new NativeBitArray(totalHoles, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                    if (holesFromCache)
                    {
                        CopyExtractedGrid(cachePayload, holesDataStart, _cachedHoles.AsNativeArray<byte>());
                    }
                    else
                    {
                        // no GPU readback here: GetHoles measured ~8us against ~9ms for a fenced readback,
                        // and builds compress holesTexture so the readback could never run there anyway
                        bool[,] holes = ReadHoles(holesRes);
                        TerrainDataCacheHelpers.ConvertHoles(holes, _cachedHoles, totalHoles);
#if UNITY_EDITOR
                        FillEditorHolesSection(holesRes, totalHoles);
#endif
                    }
                }
                else
                {
                    _cachedHoles = new NativeBitArray(1, Allocator.Persistent);
                }
#if DEBUG
                holesMarker.End();
#endif
            }

            // layer configs only needed by job path
            _cachedLayerConfigs.DisposeIfCreated();
            if (!useUnityTransforms)
            {
#if DEBUG
                layerConfigsMarker.Begin();
#endif
                float densityScale = _terrain.detailObjectDensity;
                _cachedLayerConfigs = new NativeArray<DetailLayerConfig>(layerCount, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory);
                DetailGeometryCache.TryDecode(cachePayload, geometryOffset, geometryLength, detRes,
                    _detailResolutionPerPatch, layerCount, out var bakedGeometry);
#if UNITY_EDITOR
                var geometry = new DetailGeometry[layerCount];
#endif
                bool approximateGeometry = false;
                bool unityPrototypesRefreshed = false;
                _cachedRelevantLayerCount = 0;
                for (int layer = 0; layer < layerCount; layer++)
                {
                    int globalIdx = (_detailLayerToGlobalProto != null && layer < _detailLayerToGlobalProto.Length)
                        ? _detailLayerToGlobalProto[layer] : -1;
                    if (globalIdx >= 0) _cachedRelevantLayerCount++;
                    var prototype = _cachedDetailPrototypes[layer];

                    // special case: detailObjectDensity = 0 always produces 0 instances even if useDensityScaling is false
                    float terrainDensity;
                    if (densityScale == 0f)
                        terrainDensity = 0f;
                    else
                        terrainDensity = prototype.useDensityScaling ? densityScale : 1.0f;

                    float effectiveDensity = terrainDensity;

                    Mesh mesh = null;
                    if (prototype.usePrototypeMesh && prototype.prototype != null
                        && prototype.prototype.TryGetComponent<MeshFilter>(out var filter))
                        mesh = filter.sharedMesh;
                    int vertexCount = prototype.usePrototypeMesh ? (mesh != null ? mesh.vertexCount : 0) : 4;
                    bool nativeEligible = prototype.useInstancing
                        ? IsUnityInstancedDetail(prototype) : prototype.Validate() && vertexCount > 0;
                    Bounds placementBounds = mesh != null ? mesh.bounds : default;
                    float meshRadius = 0.5f;
                    bool exactRadius = true;
                    if (mesh != null)
                    {
                        var radius = math.max(math.abs((float3)placementBounds.min), math.abs((float3)placementBounds.max));
                        meshRadius = math.sqrt(radius.x * radius.x + radius.z * radius.z);
                        if (!prototype.useInstancing && nativeEligible)
                        {
                            exactRadius = TryReadDetailMeshRadius(mesh, out float nativeRadius);
                            if (exactRadius) meshRadius = nativeRadius;
                        }
                    }
                    bool useLod0Placement = !nativeEligible && globalIdx >= 0 && prototype.usePrototypeMesh
                        && TryGetDetailPlacementGeometry(prototype, out placementBounds, out vertexCount,
                            out meshRadius, out exactRadius);
                    int geometryFlags = ((int)prototype.renderMode << 2)
                        | (prototype.usePrototypeMesh ? 1 : 0) | (prototype.useInstancing ? 2 : 0)
                        | (nativeEligible ? 16 : 0) | (useLod0Placement ? 64 : 0);
                    if (!prototype.useInstancing && (nativeEligible || useLod0Placement) && !exactRadius)
                    {
                        if (bakedGeometry != null && bakedGeometry[layer].flags == geometryFlags
                            && bakedGeometry[layer].vertexCount == vertexCount)
                        {
                            meshRadius = bakedGeometry[layer].radius;
                            exactRadius = true;
                        }
                        else
                            approximateGeometry = true;
                    }
#if UNITY_EDITOR
                    geometry[layer] = new DetailGeometry
                    {
                        flags = geometryFlags,
                        vertexCount = vertexCount,
                        radius = !prototype.useInstancing && (nativeEligible || useLod0Placement) ? meshRadius : 0f,
                    };
#endif

#if DEBUG
                    if (enableDebugLogging)
                    {
                        float avgScale = (prototype.minWidth + prototype.maxWidth) * 0.5f;
                        Debug.Log($"[Detail Config BUILD] Layer {layer} -> globalIdx={globalIdx}: " +
                                  $"proto.density={prototype.density:F3}, avgScale={avgScale:F2}, " +
                                  $"meshRadius={meshRadius:F3}, " +
                                  $"useDensityScaling={prototype.useDensityScaling}, terrainDensity={terrainDensity:F3}, " +
                                  $"effectiveDensity={effectiveDensity:F3}");
                    }
#endif

                    float coverageDensity = 0f;
                    if (_useCoverageMode && (nativeEligible || useLod0Placement))
                    {
                        if (prototype.useInstancing || exactRadius || useLod0Placement)
                            coverageDensity = ComputeDetailCoverage(prototype, placementBounds, meshRadius);
                        else
                        {
                            // unreadable non-instanced meshes need native geometry when no bake is available
                            if (!unityPrototypesRefreshed)
                            {
                                RefreshUnityPrototypes(_terrainData);
                                unityPrototypesRefreshed = true;
                            }
                            coverageDensity = _terrainData.ComputeDetailCoverage(layer);
                        }
                        coverageDensity *= terrainDensity;
                    }
                    _cachedLayerConfigs[layer] = new DetailLayerConfig
                    {
                        globalProtoIndex = globalIdx,
                        terrainLayerIndex = layer,
                        useInstancing = prototype.useInstancing,
                        nativeEligible = nativeEligible,
                        useLod0Placement = useLod0Placement,
                        renderMode = (int)prototype.renderMode,
                        vertexCount = vertexCount,
                        effectiveDensity = effectiveDensity,  // used by both InstanceCount and Coverage modes
                        coverageDensity = coverageDensity,
                        holeRadius = meshRadius * math.max(prototype.holeEdgePadding, 0f),
                        minWidth = prototype.minWidth,
                        maxWidth = prototype.maxWidth,
                        minHeight = prototype.minHeight,
                        maxHeight = prototype.maxHeight,
                        alignToGround = prototype.alignToGround,
                        noiseSpread = prototype.noiseSpread,
                        noiseSeed = prototype.noiseSeed,
                        positionJitter = prototype.positionJitter,
                    };
                }
                if (approximateGeometry)
                    Debug.LogWarning($"TerrainBRGRegisterer[Details]: '{_terrain.name}' has unreadable detail meshes " +
                        "without baked geometry. Detail radius uses mesh bounds; bake the terrain to preserve Unity's mesh radius.", this);
#if UNITY_EDITOR
                if (extractedTerrainData != null && !approximateGeometry)
                    extractedTerrainData.SetEditorSection(BRGExtractedTerrainData.Section.DetailPrototypeGeometry,
                        DetailGeometryCache.Encode(geometry, detRes, _detailResolutionPerPatch));
#endif

#if DEBUG
                // log layer configuration summary
                if (enableDebugLogging)
                {
                    Debug.Log($"[Detail Config] Terrain: {_terrain.name}, ScatterMode: {_terrainData.detailScatterMode}, " +
                              $"detailObjectDensity: {densityScale:F3}, Relevant layers: {_cachedRelevantLayerCount}");

                    for (int i = 0; i < layerCount; i++)
                    {
                        var cfg = _cachedLayerConfigs[i];
                        var proto = _cachedDetailPrototypes[cfg.terrainLayerIndex];
                        Debug.Log($"  Layer {cfg.terrainLayerIndex}: proto.density={proto.density:F3}, " +
                                  $"useDensityScaling={proto.useDensityScaling}, " +
                                  $"effectiveDensity={cfg.effectiveDensity:F3}, " +
                                  $"coverageDensity={cfg.coverageDensity:F3}");
                    }
                }
#endif
#if DEBUG
                layerConfigsMarker.End();
#endif
            }

            if (needDetailLayers)
                CacheDetailPatchOrder(cachePayload, patchOrderOffset, patchOrderLength);

#if DEBUG
            if (enableDebugLogging)
            {
                long hmBytes = _cachedHeightmap.Length * 2L;
                long detailBytes = _cachedDetailLayers.IsCreated ? _cachedDetailLayers.Length : 0;
                long holesBytes = _cachedHoles.IsCreated ? (_cachedHoles.Length + 7) / 8 : 0;
                long total = hmBytes + detailBytes + holesBytes;
                Debug.Log($"TerrainBRGRegisterer[Details]: Cached terrain data - heightmap {hmRes}^2 ({hmBytes / 1024}KB)" +
                          (_cachedDetailLayers.IsCreated ? $", details {detRes}^2 * {layerCount} layers ({detailBytes / 1024}KB)" : "") +
                          (_cachedHoles.IsCreated ? $", holes ({holesBytes / 1024}KB bit-packed)" : "") +
                          $", total {total / 1024}KB" +
                          (useUnityTransforms ? " (Unity path: holes/layerConfigs skipped)" : ""));
            }
#endif
#if DEBUG
            stepMarker.End();
#endif
            if (_pendingReadbacks == 0) OnDetailCacheReady();
        }

        private static bool TryGetDetailPlacementGeometry(DetailPrototype prototype, out Bounds bounds,
            out int vertexCount, out float radius, out bool exactRadius)
        {
            bounds = default;
            vertexCount = 0;
            radius = 0f;
            exactRadius = false;
            var source = prototype.prototype;
            if (source == null) return false;
            MeshCombineCache combineCache = null;
            try
            {
                Mesh mesh = null;
                if (source.TryGetComponent<LODGroup>(out var group))
                {
                    var lods = group.GetLODs();
                    if (lods.Length == 0) return false;
                    combineCache = new MeshCombineCache();
                    BRGRenderer.ExtractLODRenderers(lods[0], source.transform, combineCache, source.name, 0,
                        out mesh, out _, out _, out _);
                }
                else if (source.TryGetComponent<MeshFilter>(out var filter))
                {
                    mesh = filter.sharedMesh;
                }
                else
                {
                    foreach (var renderer in source.GetComponentsInChildren<MeshRenderer>())
                    {
                        if (!renderer.enabled) continue;
                        if (renderer.TryGetComponent<MeshFilter>(out var childFilter)) mesh = childFilter.sharedMesh;
                        break;
                    }
                }
                if (mesh == null || mesh.vertexCount <= 0) return false;
                bounds = mesh.bounds;
                if (!math.all(math.isfinite((float3)bounds.min)) || !math.all(math.isfinite((float3)bounds.max)))
                    return false;
                vertexCount = mesh.vertexCount;
                var reach = math.max(math.abs((float3)bounds.min), math.abs((float3)bounds.max));
                radius = math.sqrt(reach.x * reach.x + reach.z * reach.z);
                exactRadius = prototype.useInstancing;
                if (!prototype.useInstancing)
                {
                    exactRadius = TryReadDetailMeshRadius(mesh, out float nativeRadius);
                    if (exactRadius) radius = nativeRadius;
                }
                return true;
            }
            finally
            {
                combineCache?.Clear();
            }
        }

        private static float ComputeDetailCoverage(DetailPrototype prototype, Bounds bounds, float meshRadius)
        {
            float extentX = prototype.useInstancing ? (bounds.max.x - bounds.min.x) * 0.5f : meshRadius;
            float width = extentX * 2f;
            float denominator = prototype.maxWidth + prototype.minWidth;
            denominator *= width;
            denominator *= 0.5f;
            if (!(denominator > 0f) || !math.isfinite(denominator)) return 0f;
            float density = (1f / denominator) * prototype.density;
            return math.isfinite(density) ? math.max(density, 0f) : 0f;
        }

        private static bool TryReadDetailMeshRadius(Mesh mesh, out float radius)
        {
            radius = 0f;
#if UNITY_EDITOR
            using var meshData = UnityEditor.MeshUtility.AcquireReadOnlyMeshData(mesh);
#else
            if (!mesh.isReadable) return false;
            using var meshData = Mesh.AcquireReadOnlyMeshData(mesh);
#endif
            using var vertices = new NativeArray<Vector3>(meshData[0].vertexCount, Allocator.Temp,
                NativeArrayOptions.UninitializedMemory);
            meshData[0].GetVertices(vertices);
            for (int i = 0; i < vertices.Length; i++)
            {
                var vertex = vertices[i];
                radius = math.max(radius, math.sqrt(vertex.x * vertex.x + vertex.z * vertex.z));
            }
            return true;
        }

        // called once per CacheTerrainData: inline when sync, from the last readback callback when async
        private void OnDetailCacheReady()
        {
            _cacheReady = true;
#if UNITY_EDITOR
            _detailTerrainDataCached = true;
            // deferred to here because an async readback has not landed yet at the end of CacheTerrainData
            if (!_heightmapFromCache) FillEditorHeightmapSection();
#endif
            // InitializeDetails skipped its own call while the readback was still in flight
            if (_detailsInitialized && !useStreaming)
                LoadAllPatches();
        }

        // validates without copying so the caller can pick its profiler marker before doing the work.
        // section layout: [detRes][layerCount][paintedMask] then one cellsPerLayer block per set mask bit
        private bool TryBeginExtractedLoad(int detRes, int layerCount, out int dataStart, out ulong painted)
        {
            dataStart = 0;
            painted = 0;
            if (!TryGetExtractedSection(BRGExtractedTerrainData.Section.DetailLayers, out int offset, out int length))
                return false;
            if (length < kSectionHeader) return false;

            var payload = extractedTerrainData.Payload;
            int bakedRes = (int)BitConverter.ToUInt32(payload, offset);
            int bakedLayers = (int)BitConverter.ToUInt32(payload, offset + 4);
            painted = BitConverter.ToUInt64(payload, offset + 8);

            // catches a mismatched asset, e.g. one shared by two registerers on different terrains
            if (bakedRes != detRes || bakedLayers != layerCount)
            {
                Debug.LogWarning($"TerrainBRGRegisterer[Details]: '{extractedTerrainData.name}' holds " +
                                 $"{bakedRes}^2 x {bakedLayers} layers but this terrain is {detRes}^2 x {layerCount}. " +
                                 "Reading TerrainData instead.", extractedTerrainData);
                return false;
            }

            // every painted block must fit, checked here so the copy needs no bounds tests
            if (kSectionHeader + (long)math.countbits(painted) * detRes * detRes > length) return false;

            dataStart = offset + kSectionHeader;
            return true;
        }

        private void CopyExtractedDetailLayers(byte[] payload, int dataStart, ulong painted, int layerCount, int cellsPerLayer)
        {
            int src = dataStart;
            for (int layer = 0; layer < layerCount; layer++)
            {
                int dst = layer * cellsPerLayer;
                if (layer < 64 && (painted & (1ul << layer)) != 0)
                {
                    NativeArray<byte>.Copy(payload, src, _cachedDetailLayers, dst, cellsPerLayer);
                    src += cellsPerLayer;
                }
                else
                {
                    TerrainDataCacheHelpers.ClearLayerBlock(_cachedDetailLayers, dst, cellsPerLayer);
                }
            }
        }

        // heightmap and holes share one layout: [res] then the raw grid. validates without copying, so the
        // caller can pick its profiler marker first. the destination does not have to exist yet
        private bool TryBeginExtractedGrid(BRGExtractedTerrainData.Section id, int res, int bytes, out int dataStart)
        {
            dataStart = 0;
            if (!TryGetExtractedSection(id, out int offset, out int length)) return false;
            if (length < kSectionHeader + bytes) return false;
            if ((int)BitConverter.ToUInt32(extractedTerrainData.Payload, offset) != res) return false;
            if (id == BRGExtractedTerrainData.Section.Heightmap
                && BitConverter.ToUInt32(extractedTerrainData.Payload, offset + 4) > 1) return false;

            dataStart = offset + kSectionHeader;
            return true;
        }

        private static void CopyExtractedGrid(byte[] payload, int dataStart, NativeArray<byte> dst)
            => NativeArray<byte>.Copy(payload, dataStart, dst, 0, dst.Length);

        private bool TryGetExtractedSection(BRGExtractedTerrainData.Section id, out int offset, out int length)
        {
            offset = 0;
            length = 0;
            if (extractedTerrainData == null) return false;
            return extractedTerrainData.TryGetSection(id, out offset, out length);
        }

#if UNITY_EDITOR
        // these mirror what was just read into the asset's non-serialized cache, so the next Refresh()
        // reads the payload instead of TerrainData. the asset outlives the registerer's caches
        private void FillEditorDetailSection(int detRes, int layerCount, int cellsPerLayer, int[] supportedLayers)
        {
            if (extractedTerrainData == null || layerCount > 64) return;

            ulong mask = 0;
            for (int i = 0; i < supportedLayers.Length; i++)
            {
                int l = supportedLayers[i];
                if (l >= 0 && l < layerCount) mask |= 1ul << l;
            }

            var section = new byte[kSectionHeader + math.countbits(mask) * cellsPerLayer];
            BitConverter.GetBytes((uint)detRes).CopyTo(section, 0);
            BitConverter.GetBytes((uint)layerCount).CopyTo(section, 4);
            BitConverter.GetBytes(mask).CopyTo(section, 8);

            int cursor = kSectionHeader;
            for (int layer = 0; layer < layerCount; layer++)
            {
                if ((mask & (1ul << layer)) == 0) continue;
                NativeArray<byte>.Copy(_cachedDetailLayers, layer * cellsPerLayer, section, cursor, cellsPerLayer);
                cursor += cellsPerLayer;
            }
            extractedTerrainData.SetEditorSection(BRGExtractedTerrainData.Section.DetailLayers, section);
        }

        private void WriteEditorGridSection(BRGExtractedTerrainData.Section id, int res, NativeArray<byte> src)
        {
            var section = new byte[kSectionHeader + src.Length];
            BitConverter.GetBytes((uint)res).CopyTo(section, 0);
            if (id == BRGExtractedTerrainData.Section.Heightmap)
                BitConverter.GetBytes(1u).CopyTo(section, 4);
            NativeArray<byte>.Copy(src, 0, section, kSectionHeader, src.Length);
            extractedTerrainData.SetEditorSection(id, section);
        }

        private void FillEditorHeightmapSection()
        {
            if (extractedTerrainData == null || !_cachedHeightmap.IsCreated) return;
            WriteEditorGridSection(BRGExtractedTerrainData.Section.Heightmap, _cachedHeightmapRes,
                _cachedHeightmap.Reinterpret<ushort, byte>());
        }

        // AsNativeArray is evaluated at the call site, so the alignment guard cannot move into the writer
        private void FillEditorHolesSection(int holesRes, int totalHoles)
        {
            if (extractedTerrainData == null || !_cachedHoles.IsCreated || (totalHoles & 7) != 0) return;
            WriteEditorGridSection(BRGExtractedTerrainData.Section.Holes, holesRes, _cachedHoles.AsNativeArray<byte>());
        }
#endif

        private static bool IsPaintedLayer(int[] supportedLayers, int layer)
        {
            for (int i = 0; i < supportedLayers.Length; i++)
                if (supportedLayers[i] == layer) return true;
            return false;
        }

        // these three return a shared scratch buffer where the caller-buffer overload exists, else Unity's
        // fresh array. the public forms allocate the full rect per call, which is the bulk of this path's GC
        private int[,] ReadDetailLayer(int detRes, int layer)
        {
            if (!s_terrainFillersResolved) ResolveTerrainFillers();
            if (s_getDetailLayerInto == null)
                return _terrainData.GetDetailLayer(0, 0, detRes, detRes, layer);

            if (s_detailLayerScratch == null || s_detailLayerScratch.GetLength(0) != detRes
                || s_detailLayerScratch.GetLength(1) != detRes)
                s_detailLayerScratch = new int[detRes, detRes];

            Array.Clear(s_detailLayerScratch, 0, s_detailLayerScratch.Length);
            s_getDetailLayerInto(_terrainData, 0, 0, detRes, detRes, layer, s_detailLayerScratch);
            return s_detailLayerScratch;
        }

        private float[,] ReadHeights(int hmRes)
        {
            if (!s_terrainFillersResolved) ResolveTerrainFillers();
            if (s_getHeightsInto == null)
                return _terrainData.GetHeights(0, 0, hmRes, hmRes);

            if (s_heightsScratch == null || s_heightsScratch.GetLength(0) != hmRes
                || s_heightsScratch.GetLength(1) != hmRes)
                s_heightsScratch = new float[hmRes, hmRes];

            s_getHeightsInto(_terrainData, 0, 0, hmRes, hmRes, s_heightsScratch);
            return s_heightsScratch;
        }

        private bool[,] ReadHoles(int holesRes)
        {
            if (!s_terrainFillersResolved) ResolveTerrainFillers();
            if (s_getHolesInto == null)
                return _terrainData.GetHoles(0, 0, holesRes, holesRes);

            if (s_holesScratch == null || s_holesScratch.GetLength(0) != holesRes
                || s_holesScratch.GetLength(1) != holesRes)
                s_holesScratch = new bool[holesRes, holesRes];

            s_getHolesInto(_terrainData, 0, 0, holesRes, holesRes, s_holesScratch);
            return s_holesScratch;
        }

        // 6000.3/6000.4 have no caller-buffer overloads at any accessibility, so a miss is expected there
        // and stays silent; only a found-but-uncallable method (IL2CPP stripping) warns
        private static void ResolveTerrainFillers()
        {
            s_terrainFillersResolved = true;
            s_getDetailLayerInto = ResolveFiller<Action<TerrainData, int, int, int, int, int, int[,]>>(
                "GetDetailLayer", typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int[,]));
            s_getHeightsInto = ResolveFiller<Action<TerrainData, int, int, int, int, float[,]>>(
                "Internal_GetHeights", typeof(int), typeof(int), typeof(int), typeof(int), typeof(float[,]));
            s_getHolesInto = ResolveFiller<Action<TerrainData, int, int, int, int, bool[,]>>(
                "Internal_GetHoles", typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool[,]));
        }

        private static T ResolveFiller<T>(string name, params Type[] signature) where T : class
        {
            var method = typeof(TerrainData).GetMethod(name,
                BindingFlags.NonPublic | BindingFlags.Instance, null, signature, null);
            if (method == null) return null;

            try
            {
                return Delegate.CreateDelegate(typeof(T), method) as T;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"TerrainBRGRegisterer[Details]: caller-buffer {name} found but not callable " +
                                 $"({e.GetType().Name}), using the allocating overload - {e.Message}");
                return null;
            }
        }

        // zero-GC heightmap via GPU readback (R16 texture); false -> caller falls back to GetHeights.
        // any readback failure falls back too; a partial write is discarded since the fallback rewrites the whole array.
        // async returns true before the data lands, OnHeightmapReadback finishes it
        private bool TryReadHeightmapGPU(int hmRes, bool async)
        {
            if (!SystemInfo.supportsAsyncGPUReadback) return false;
            var tex = _terrainData.heightmapTexture;
            if (tex == null || tex.graphicsFormat != GraphicsFormat.R16_UNorm
                || tex.width != hmRes || tex.height != hmRes) return false;

            try
            {
                if (async)
                {
                    _onHeightmapReadback ??= OnHeightmapReadback;
                    AsyncGPUReadback.RequestIntoNativeArray(ref _cachedHeightmap, tex, 0, _onHeightmapReadback);
                    _pendingReadbacks++;
                    return true;
                }

                var req = AsyncGPUReadback.RequestIntoNativeArray(ref _cachedHeightmap, tex, 0);
                req.WaitForCompletion();
                if (req.hasError) return false;
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"TerrainBRGRegisterer[Details]: heightmap readback failed ({e.GetType().Name}), using GetHeights - {e.Message}");
                return false;
            }
        }

        private void OnHeightmapReadback(AsyncGPUReadbackRequest req)
        {
            // the cache was disposed or re-read while this was in flight, the array is no longer ours
            if (_readbackGeneration != _cacheGeneration) return;
            _pendingReadbacks--;
#if DEBUG
            s_MarkerHeightmapReadback.Begin();
#endif
            if (req.hasError)
            {
                float[,] heights = ReadHeights(_cachedHeightmapRes);
                TerrainDataCacheHelpers.ConvertHeightmap(heights, _cachedHeightmap, _cachedHeightmapRes * _cachedHeightmapRes);
            }
#if DEBUG
            s_MarkerHeightmapReadback.End();
#endif
            if (_pendingReadbacks == 0) OnDetailCacheReady();
        }

        private void DisposeTerrainDataCache()
        {
            // the cached arrays are readback destinations; bump first so the woken callbacks skip their bodies
            _cacheGeneration++;
            _cacheReady = false;
            if (_pendingReadbacks > 0)
            {
                AsyncGPUReadback.WaitAllRequests();
                _pendingReadbacks = 0;
            }

            _cachedHeightmap.DisposeIfCreated();
            _cachedDetailLayers.DisposeIfCreated();
            if (_cachedHoles.IsCreated) _cachedHoles.Dispose();
            _cachedLayerConfigs.DisposeIfCreated();
            _cachedPatchLayerOrder.DisposeIfCreated();
            _cachedPatchOrderStarts.DisposeIfCreated();
            _cachedDetailPatchOrder = null;
            // don't null _cachedDetailPrototypes here, needed by CacheTerrainData()
            // and refreshed at the start of InitializeDetails()
#if UNITY_EDITOR
            _detailTerrainDataCached = false;
#endif
        }

#if UNITY_EDITOR
        // a refresh overwrites a readback destination, so let the readback land first
        private void WaitForCacheReadbacks()
        {
            if (_pendingReadbacks > 0) AsyncGPUReadback.WaitAllRequests();
        }

        // refresh only the cached heightmap from terrain data
        private void RefreshCachedHeightmap()
        {
            if (_terrainData == null || !_cachedHeightmap.IsCreated) return;
            WaitForCacheReadbacks();
            FlushPendingJobs();

            int hmRes = _cachedHeightmapRes;
            float[,] heights = ReadHeights(hmRes);
            TerrainDataCacheHelpers.ConvertHeightmap(heights, _cachedHeightmap, hmRes * hmRes);
        }

        // refresh only the cached holes mask from terrain data
        private void RefreshCachedHoles()
        {
            if (_terrainData == null) return;

            int holesRes = _cachedHolesRes;
            if (holesRes <= 0 || !_cachedHoles.IsCreated) return;
            WaitForCacheReadbacks();
            FlushPendingJobs();

            bool[,] holes = ReadHoles(holesRes);
            TerrainDataCacheHelpers.ConvertHoles(holes, _cachedHoles, holesRes * holesRes);
        }
#endif

        #endregion

        #region shared

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Vector2Int PatchToDetailChunk(Vector2Int patchCoord)
        {
            return new Vector2Int(
                patchCoord.x / _patchesPerDetailChunk,
                patchCoord.y / _patchesPerDetailChunk
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private (int startX, int startZ, int endX, int endZ) GetDetailChunkPatchRange(Vector2Int detailChunkCoord)
        {
            int startX = detailChunkCoord.x * _patchesPerDetailChunk;
            int startZ = detailChunkCoord.y * _patchesPerDetailChunk;
            return (startX, startZ,
                    math.min(startX + _patchesPerDetailChunk, _patchCount),
                    math.min(startZ + _patchesPerDetailChunk, _patchCount));
        }

        // dispatches patch extraction to the Unity transforms or job-based path
        private NativeArray<InstanceData> ExtractPatchInstances(Vector2Int coord, out Bounds bounds)
        {
            // clear and reuse buffer
            _detailExtractBuffer.Clear();
            bounds = new Bounds();
            bool boundsInitialized = false;

            if (useUnityTransforms)
            {
                // legacy path: use Unity's ComputeDetailInstanceTransforms, allocates GC each call
                ExtractPatchInstancesUnity(coord, ref bounds, ref boundsInitialized);
                bounds.min -= _detailProtrusionNeg;
                bounds.max += _detailProtrusionPos;
            }
            else
            {
                // run extraction job synchronously, Burst-compiled same code as async path
                bounds = RunPatchJobSync(coord);
            }

            return _detailExtractBuffer.AsArray();
        }

        // allocates a BRG chunk, uploads instances, and updates all tracking state; returns false on failure
        private bool UploadDetailChunk(Vector2Int detailChunkCoord, NativeArray<InstanceData> instArray, Bounds bounds)
        {
#if DEBUG
            using var uploadChunkScope = s_MarkerUploadChunk.Auto();
#endif
            var link = AllocChunk();
            if (!link.IsValid)
            {
                Debug.LogWarning($"TerrainBRGRegisterer[Details]: Failed to allocate BRG chunk for detail chunk ({detailChunkCoord.x},{detailChunkCoord.y})");
                return false;
            }

            float detailRenderDist = Mathf.Min(_detailDistance, s_detailRenderDistance);
            float instanceCullDist = BRGInstancedRendererConfig.Instance.cullDetailsAtDetailDistance ? detailRenderDist : float.MaxValue;
            uint generation = _cacheGeneration;
            try
            {
                WriteChunk(link, instArray, bounds, detailRenderDist, instanceCullDistance: instanceCullDist);
            }
            catch
            {
                if (generation == _cacheGeneration) ReleaseChunk(link);
                throw;
            }
            if (generation != _cacheGeneration) return false;

#if DEBUG
            if (enableDebugLogging && _detailChunkBRGChunkIds.Count < 5)
                Debug.Log($"TerrainBRGRegisterer[Details]: Wrote BRG chunk {link.Id} for detail chunk ({detailChunkCoord.x},{detailChunkCoord.y}) with {instArray.Length} instances, bounds={bounds}");
#endif

            _detailChunkBRGChunkIds[detailChunkCoord] = link.Id;
            _allocatedDetailChunkCount++;
            _totalLoadedDetailInstances += instArray.Length;
            _loadedDetailChunks.Add(detailChunkCoord);
            _activeChunksSet.Add(detailChunkCoord);
            _emptyDetailChunks.Remove(detailChunkCoord);
            return true;
        }

        // re-applies DetailRenderDistance to every loaded detail chunk after a runtime change
        private void ApplyDetailRenderDistance()
        {
            if (_terrain == null) return;
            float detailRenderDist = Mathf.Min(_detailDistance, s_detailRenderDistance);
            float instanceCullDist = BRGInstancedRendererConfig.Instance.cullDetailsAtDetailDistance ? detailRenderDist : float.MaxValue;
            foreach (var coord in _loadedDetailChunks)
                if (_detailChunkBRGChunkIds.TryGetValue(coord, out int brgChunkId))
                    SetChunkCullDistances(new ChunkLink(brgChunkId), detailRenderDist, instanceCullDist);
        }

        // frees the BRG chunk and cleans up all tracking data for a detail chunk
        private void ReleaseDetailChunk(Vector2Int detailChunkCoord)
        {
            if (_detailChunkBRGChunkIds.TryGetValue(detailChunkCoord, out int chunkId))
            {
                if (!_skipBRGUploadActive)
                {
                    var link = new ChunkLink(chunkId);
                    _totalLoadedDetailInstances -= GetTotalChunkInstanceCount(link);
                    ReleaseChunk(link);
                }
                _allocatedDetailChunkCount--;
            }

            _detailChunkBRGChunkIds.Remove(detailChunkCoord);
            _loadedDetailChunks.Remove(detailChunkCoord);
        }

        #endregion

        #region Unity transforms extraction

        // extracts all patches in a detail chunk via Unity's ComputeDetailInstanceTransforms and uploads to BRG
        private void LoadDetailChunkUnity(Vector2Int chunkCoord)
        {
            var (startX, startZ, endX, endZ) = GetDetailChunkPatchRange(chunkCoord);

            Bounds bounds = default;
            bool hasBounds = false;
            using var allInstances = new NativeList<InstanceData>(4096, Allocator.TempJob);

            for (int pz = startZ; pz < endZ; pz++)
            {
                for (int px = startX; px < endX; px++)
                {
                    var patchInstances = ExtractPatchInstances(new Vector2Int(px, pz), out Bounds patchBounds);
                    if (patchInstances.Length == 0) continue;

                    allInstances.AddRange(patchInstances);
                    if (!hasBounds) { bounds = patchBounds; hasBounds = true; }
                    else bounds.Encapsulate(patchBounds);
                }
            }

            CompleteDetailChunk(chunkCoord, allInstances.AsArray(), bounds);
        }

        // legacy extraction using Unity's ComputeDetailInstanceTransforms; allocates GC each call
        private void ExtractPatchInstancesUnity(Vector2Int coord, ref Bounds bounds, ref bool boundsInitialized)
        {
            float invTerrainSizeX = 1f / _terrainSize.x;
            float invTerrainSizeZ = 1f / _terrainSize.z;

            // build HeightmapContext for normal computation, uses cached heightmap
            var hm = new HeightmapContext(_cachedHeightmap, _cachedHeightmapRes,
                0, 0, _cachedHeightmapRes, _cachedHeightmapRes, _terrainSize.y);
            float normalScaleX = _terrainSize.x / (_cachedHeightmapRes - 1);
            float normalScaleZ = _terrainSize.z / (_cachedHeightmapRes - 1);

            // use cached prototypes, property access allocates
            int layerCount = _cachedDetailPrototypes?.Length ?? 0;

            for (int layer = 0; layer < layerCount; layer++)
            {
                int globalProtoIdx = (_detailLayerToGlobalProto != null && layer < _detailLayerToGlobalProto.Length)
                    ? _detailLayerToGlobalProto[layer] : -1;
                if (globalProtoIdx < 0) continue;

                var prototype = _cachedDetailPrototypes[layer];
                float alignToGround = prototype.alignToGround;

                // allocates per call, Unity API limitation
                Bounds patchBounds;
                var transforms = _terrainData.ComputeDetailInstanceTransforms(
                    coord.x, coord.y, layer, _terrain.detailObjectDensity, out patchBounds);

#if DEBUG
                // check raw detail layer data
                int totalRaw = 0;
                if (enableDebugLogging && transforms.Length > 0)
                {
                    int[,] rawLayer = _terrainData.GetDetailLayer(
                        coord.x * _detailResolutionPerPatch, coord.y * _detailResolutionPerPatch,
                        _detailResolutionPerPatch, _detailResolutionPerPatch, layer);
                    for (int z = 0; z < _detailResolutionPerPatch; z++)
                        for (int x = 0; x < _detailResolutionPerPatch; x++)
                            totalRaw += rawLayer[z, x];
                }
                if (enableDebugLogging && transforms.Length > 0)
                {
                    int cellsPerPatch = _detailResolutionPerPatch * _detailResolutionPerPatch;
                    float avgRawPerCell = totalRaw / (float)cellsPerPatch;
                    float cellSizeX = _terrainSize.x / _detailResolution;
                    float cellSizeZ = _terrainSize.z / _detailResolution;
                    float cellArea = cellSizeX * cellSizeZ;

                    Debug.Log($"[Detail Unity] Patch ({coord.x},{coord.y}) Layer {layer}: " +
                              $"prototype.density={prototype.density:F3}, " +
                              $"detailObjectDensity={_terrain.detailObjectDensity:F3}, " +
                              $"useDensityScaling={prototype.useDensityScaling}, " +
                              $"scatterMode={_terrainData.detailScatterMode}, " +
                              $"patchSize={_detailResolutionPerPatch}x{_detailResolutionPerPatch} ({cellsPerPatch} cells), " +
                              $"cellArea={cellArea:F3}m^2, totalRaw={totalRaw}, avgRawPerCell={avgRawPerCell:F2}, " +
                              $"Unity spawned={transforms.Length} instances");
                }
#endif

                foreach (var t in transforms)
                {
                    float3 worldPos = (float3)_terrainPosition + new float3(t.posX, t.posY, t.posZ);

                    // the api exposes a yaw angle, so its full tilted matrix cannot be recovered here
                    float3 terrainNormal = default;
                    if (alignToGround != 0f)
                    {
                        float normX = t.posX * invTerrainSizeX;
                        float normZ = t.posZ * invTerrainSizeZ;
                        terrainNormal = DetailExtractionHelpers.ComputeNormal(in hm, normX, normZ, normalScaleX, normalScaleZ);
                    }
                    quaternion rotation = DetailExtractionHelpers.ComputeAlignedRotation(t.rotationY, terrainNormal, alignToGround);

                    _detailExtractBuffer.Add(new InstanceData
                    {
                        position = worldPos,
                        rotation = rotation,
                        scale = new float3(t.scaleXZ, t.scaleY, t.scaleXZ),
                        signatureIndex = globalProtoIdx,
                    });

                    // expand bounds
                    if (!boundsInitialized)
                    {
                        bounds = new Bounds(worldPos, Vector3.zero);
                        boundsInitialized = true;
                    }
                    else
                    {
                        bounds.Encapsulate(worldPos);
                    }
                }
            }
        }

        #endregion

        #region custom job-based extraction

        private class PendingPatchJob
        {
            public Vector2Int coord;
            public JobHandle handle;
            // job outputs, read after completion then returned to pool
            public NativeList<InstanceData> instances;
            public NativeArray<float> boundsMinMax;
        }

        private List<PendingPatchJob> _pendingJobs = new();
        private HashSet<Vector2Int> _pendingCoords = new();  // fast lookup for coords with in-flight jobs

        // static output buffer pool shared across all terrains, avoids NativeList alloc/dealloc per patch
        private const int kMaxJobBufferPoolSize = 32;
        private static Stack<PendingPatchJob> s_jobBufferPool = new();

        // static scratch for synchronous single-patch extraction
        private static NativeArray<float> s_syncBoundsMinMax;

        private static PendingPatchJob AcquireJobBuffers()
        {
            if (s_jobBufferPool.Count > 0)
            {
                var job = s_jobBufferPool.Pop();
                job.instances.Clear();
                return job;
            }
            return new PendingPatchJob
            {
                instances = new NativeList<InstanceData>(4096, Allocator.Persistent),
                boundsMinMax = new NativeArray<float>(6, Allocator.Persistent),
            };
        }

        private static void ReleaseJobBuffers(PendingPatchJob job)
        {
            if (s_jobBufferPool.Count >= kMaxJobBufferPoolSize)
            {
                DisposeJobBuffers(job);
                return;
            }
            s_jobBufferPool.Push(job);
        }

        private static void DisposeJobBuffers(PendingPatchJob job)
        {
            if (job.instances.IsCreated) job.instances.Dispose();
            if (job.boundsMinMax.IsCreated) job.boundsMinMax.Dispose();
        }

        private static void DisposeAllJobBuffers()
        {
            foreach (var job in s_jobBufferPool)
                DisposeJobBuffers(job);
            s_jobBufferPool.Clear();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private Bounds ReconstructBoundsFromJob(NativeArray<float> boundsMinMax)
        {
            Vector3 pMin = new Vector3(boundsMinMax[0], boundsMinMax[1], boundsMinMax[2]) - _detailProtrusionNeg;
            Vector3 pMax = new Vector3(boundsMinMax[3], boundsMinMax[4], boundsMinMax[5]) + _detailProtrusionPos;
            return new Bounds((pMin + pMax) * 0.5f, pMax - pMin);
        }

        private DetailExtractionJobInstanceCount CreateJobInstanceCount(
            int cellStartX, int cellStartZ, int cellsPerAxis,
            NativeList<InstanceData> instances, NativeArray<float> boundsMinMax)
        {
            float sampleSize = (1f / _detailResolutionPerPatch) / _patchCount;
            float cellSizeX = sampleSize * _terrainSize.x;
            float cellSizeZ = sampleSize * _terrainSize.z;
            return new DetailExtractionJobInstanceCount
            {
                heightmap = _cachedHeightmap,
                heightmapRegionX = 0, heightmapRegionZ = 0,
                heightmapRegionW = _cachedHeightmapRes, heightmapRegionH = _cachedHeightmapRes,
                heightmapResolution = _cachedHeightmapRes,
                detailLayers = _cachedDetailLayers, layerCount = _cachedLayerConfigs.Length,
                holes = _cachedHoles,
                holeRegionX = 0, holeRegionZ = 0,
                holeRegionW = _cachedHolesRes, holeRegionH = _cachedHolesRes,
                holesResolution = _cachedHolesRes, hasHoles = _cachedHolesRes > 0,
                layerConfigs = _cachedLayerConfigs,
                patchLayerOrder = _cachedPatchLayerOrder,
                patchOrderStarts = _cachedPatchOrderStarts,
                terrainPosition = _terrainPosition, terrainSize = _terrainSize,
                detailResolution = _detailResolution,
                detailResPerPatch = _detailResolutionPerPatch,
                legacyDistribution = QualitySettings.useLegacyDetailDistribution,
                cellsPerAxis = cellsPerAxis,
                patchStartX = cellStartX, patchStartZ = cellStartZ,
                cellSizeX = cellSizeX, cellSizeZ = cellSizeZ,
                instances = instances, boundsMinMax = boundsMinMax,
            };
        }

        private DetailExtractionJobCoverage CreateJobCoverage(
            int cellStartX, int cellStartZ, int cellsPerAxis,
            NativeList<InstanceData> instances, NativeArray<float> boundsMinMax)
        {
            float sampleSize = (1f / _detailResolutionPerPatch) / _patchCount;
            float cellSizeX = sampleSize * _terrainSize.x;
            float cellSizeZ = sampleSize * _terrainSize.z;
            return new DetailExtractionJobCoverage
            {
                heightmap = _cachedHeightmap,
                heightmapRegionX = 0, heightmapRegionZ = 0,
                heightmapRegionW = _cachedHeightmapRes, heightmapRegionH = _cachedHeightmapRes,
                heightmapResolution = _cachedHeightmapRes,
                detailLayers = _cachedDetailLayers, layerCount = _cachedLayerConfigs.Length,
                holes = _cachedHoles,
                holeRegionX = 0, holeRegionZ = 0,
                holeRegionW = _cachedHolesRes, holeRegionH = _cachedHolesRes,
                holesResolution = _cachedHolesRes, hasHoles = _cachedHolesRes > 0,
                layerConfigs = _cachedLayerConfigs,
                patchLayerOrder = _cachedPatchLayerOrder,
                patchOrderStarts = _cachedPatchOrderStarts,
                terrainPosition = _terrainPosition, terrainSize = _terrainSize,
                detailResolution = _detailResolution,
                detailResPerPatch = _detailResolutionPerPatch,
                legacyDistribution = QualitySettings.useLegacyDetailDistribution,
                cellsPerAxis = cellsPerAxis,
                patchStartX = cellStartX, patchStartZ = cellStartZ,
                cellSizeX = cellSizeX, cellSizeZ = cellSizeZ,
                instances = instances, boundsMinMax = boundsMinMax,
            };
        }

        private void ScheduleChunkJob(Vector2Int chunkCoord)
        {
            if (_pendingCoords.Contains(chunkCoord))
                return;

            int cellStartX = chunkCoord.x * _patchesPerDetailChunk * _detailResolutionPerPatch;
            int cellStartZ = chunkCoord.y * _patchesPerDetailChunk * _detailResolutionPerPatch;
            int cellsPerAxis = _detailResolutionPerPatch * _patchesPerDetailChunk;

            var pending = AcquireJobBuffers();
            pending.coord = chunkCoord;

            pending.handle = _useCoverageMode
                ? CreateJobCoverage(cellStartX, cellStartZ, cellsPerAxis, pending.instances, pending.boundsMinMax).Schedule()
                : CreateJobInstanceCount(cellStartX, cellStartZ, cellsPerAxis, pending.instances, pending.boundsMinMax).Schedule();

            _pendingJobs.Add(pending);
            _pendingCoords.Add(chunkCoord);
        }

        // runs extraction job synchronously via Run(), writes directly into _detailExtractBuffer
        private Bounds RunPatchJobSync(Vector2Int coord)
        {
            int cellStartX = coord.x * _detailResolutionPerPatch;
            int cellStartZ = coord.y * _detailResolutionPerPatch;

            if (!s_syncBoundsMinMax.IsCreated)
                s_syncBoundsMinMax = new NativeArray<float>(6, Allocator.Persistent);

            if (_useCoverageMode)
                CreateJobCoverage(cellStartX, cellStartZ, _detailResolutionPerPatch, _detailExtractBuffer, s_syncBoundsMinMax).Run();
            else
                CreateJobInstanceCount(cellStartX, cellStartZ, _detailResolutionPerPatch, _detailExtractBuffer, s_syncBoundsMinMax).Run();

            return _detailExtractBuffer.Length > 0
                ? ReconstructBoundsFromJob(s_syncBoundsMinMax)
                : new Bounds();
        }

        // uploads results from a completed detail chunk extraction job to BRG
        private void CompleteChunkJob(PendingPatchJob pending)
        {
            var detailChunkCoord = pending.coord;
            var instances = pending.instances;

#if DEBUG
            if (enableDebugLogging)
            {
                var (patchStartX, patchStartZ, _, _) = GetDetailChunkPatchRange(detailChunkCoord);
                int cellsPerDetailChunk = _detailResolutionPerPatch * _patchesPerDetailChunk;
                int totalCells = cellsPerDetailChunk * cellsPerDetailChunk;
                int cellStartX = patchStartX * _detailResolutionPerPatch;
                int cellStartZ = patchStartZ * _detailResolutionPerPatch;

                if (_cachedRelevantLayerCount > 0 && _cachedLayerConfigs.IsCreated)
                {
                    Debug.Log($"[Detail Manual] Chunk ({detailChunkCoord.x},{detailChunkCoord.y}) TOTAL: {instances.Length} instances across {_cachedRelevantLayerCount} layers");

                    for (int cfgIdx = 0; cfgIdx < _cachedLayerConfigs.Length; cfgIdx++)
                    {
                        var config = _cachedLayerConfigs[cfgIdx];
                        if (config.globalProtoIndex < 0) continue;
                        int layerIdx = config.terrainLayerIndex;
                        int layerBaseOffset = layerIdx * _detailResolution * _detailResolution;

                        int samples = math.min(5, totalCells);
                        string rawSamples = "";
                        int totalRaw = 0;
                        for (int i = 0; i < samples; i++)
                        {
                            int linearIdx = i * totalCells / samples;
                            int localX = linearIdx / cellsPerDetailChunk;
                            int localZ = linearIdx % cellsPerDetailChunk;
                            int globalX = math.min(cellStartX + localX, _detailResolution - 1);
                            int globalZ = math.min(cellStartZ + localZ, _detailResolution - 1);
                            int rawCount = _cachedDetailLayers[layerBaseOffset + globalZ * _detailResolution + globalX];
                            totalRaw += rawCount;
                            rawSamples += $"{rawCount},";
                        }
                        float avgRaw = totalRaw / (float)samples;

                        Debug.Log($"  Layer {layerIdx} (cfg{cfgIdx}): effectiveDensity={config.effectiveDensity:F3}, " +
                                  $"coverageDensity={config.coverageDensity:F3}, sample rawCounts=[{rawSamples}] avgRaw={avgRaw:F2}");
                    }
                }
                else
                {
                    Debug.Log($"TerrainBRGRegisterer[Details]: Job completed for detail chunk ({detailChunkCoord.x},{detailChunkCoord.y}) - {instances.Length} instances");
                }
            }
#endif

            Bounds chunkBounds = instances.Length > 0 ? ReconstructBoundsFromJob(pending.boundsMinMax) : default;
            CompleteDetailChunk(detailChunkCoord, instances.AsArray(), chunkBounds);
        }

        private void CompleteDetailChunk(Vector2Int detailChunkCoord, NativeArray<InstanceData> instances, Bounds bounds)
        {
            if (instances.Length == 0 || _skipBRGUploadActive)
            {
                _activeChunksSet.Remove(detailChunkCoord);
                _emptyDetailChunks.Add(detailChunkCoord);
                return;
            }

            uint generation = _cacheGeneration;
            if (!UploadDetailChunk(detailChunkCoord, instances, bounds) && generation == _cacheGeneration)
                _activeChunksSet.Remove(detailChunkCoord);
        }

        private void CompletePendingChunkJob(int index, bool upload)
        {
            var pending = _pendingJobs[index];
            _pendingJobs.RemoveAt(index);
            _pendingCoords.Remove(pending.coord);
            uint generation = _cacheGeneration;
            try
            {
                pending.handle.Complete();
                if (upload)
                    CompleteChunkJob(pending);
                else
                    _activeChunksSet.Remove(pending.coord);
            }
            catch
            {
                if (generation == _cacheGeneration) _activeChunksSet.Remove(pending.coord);
                throw;
            }
            finally
            {
                if (generation == _cacheGeneration)
                    ReleaseJobBuffers(pending);
                else
                    DisposeJobBuffers(pending);
            }
        }

        // force-completes and disposes all in-flight extraction jobs
        private void FlushPendingJobs()
        {
            while (_pendingJobs.Count > 0)
                CompletePendingChunkJob(_pendingJobs.Count - 1, false);
            _pendingCoords.Clear();
        }

        #endregion
    }
}
