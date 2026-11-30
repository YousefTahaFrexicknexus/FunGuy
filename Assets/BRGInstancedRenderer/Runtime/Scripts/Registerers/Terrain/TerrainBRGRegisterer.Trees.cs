// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
#if DEBUG
using Unity.Profiling;
#endif

namespace BRGInstancedRenderer
{
    public partial class TerrainBRGRegisterer
    {
#if DEBUG
        static readonly ProfilerMarker s_MarkerTreeResolvePrefabs = new ProfilerMarker("TreeRegisterer.ResolvePrefabs");
        static readonly ProfilerMarker s_MarkerTreeRegisterProtos = new ProfilerMarker("TreeRegisterer.RegisterPrototypes");
        static readonly ProfilerMarker s_MarkerTreeExtractInstances = new ProfilerMarker("TreeRegisterer.ExtractInstances");
        static readonly ProfilerMarker s_MarkerTreeReadInstances = new ProfilerMarker("TreeRegisterer.ReadInstances");
        static readonly ProfilerMarker s_MarkerTreeBuildCells = new ProfilerMarker("TreeRegisterer.BuildCells");
        static readonly ProfilerMarker s_MarkerTreeMeshExtent = new ProfilerMarker("TreeRegisterer.MeshExtent");
        static readonly ProfilerMarker s_MarkerTreeUploadChunks = new ProfilerMarker("TreeRegisterer.UploadChunks");

        // one of these names the tree step whenever an extracted asset is assigned
        static readonly ProfilerMarker s_MarkerTreeCacheToScriptableObject = new ProfilerMarker("TreeRegisterer.CacheToScriptableObject");
        static readonly ProfilerMarker s_MarkerTreeLoadFromScriptableObject = new ProfilerMarker("TreeRegisterer.LoadFromScriptableObject");
#endif
#if UNITY_EDITOR
        static readonly ProfilerMarker s_MarkerTreeStateCache = new ProfilerMarker("TreeRegisterer.StateCache");
#endif

        #region configuration

        // cached TerrainData properties, used at runtime and in editor change detection
        private TreeInstance[] _cachedTreeInstances;

        [Header("Chunking")]
        [Tooltip("World-space size of each spatial chunk (meters). " +
                 "Smaller = more chunks = better culling but more overhead. " +
                 "A 2048m terrain with 256m chunks gives 8x8 = 64 chunks.")]
        [Min(1f)]
        [SerializeField] private float treeChunkSize = 256f;

        [SerializeField] private bool debugSkipTreeBRGUpload = false;

        private static float s_treeRenderDistance = float.MaxValue;

        /// <summary>Global per-instance tree render distance. Assigning re-applies to all registered tree chunks.</summary>
        public static float TreeRenderDistance
        {
            get => s_treeRenderDistance;
            set
            {
                if (s_treeRenderDistance == value) return;
                s_treeRenderDistance = value;
                foreach (var reg in s_activeRegisterers)
                    reg.ApplyTreeRenderDistance();
            }
        }

        private GameObject[] _resolvedTreePrefabs;

        #endregion

        #region runtime state

        private bool _treesRegistered;
        private uint _treeGeneration;

        // extracted instances with signatureIndex set to global BRG proto index
        private NativeList<InstanceData> _treeCachedInstances;
        // sigs we registered, iterated by ComputeMaxMeshExtent
        private List<RenderSignature> _treeCachedPrototypes = new();
        private List<int> _treeCachedProtoGlobalIdx = new();
        private NativeArray<float3> _protoProtrusionTable; // global proto index -> (posY, negY, horiz)
        // terrain proto index -> global BRG proto index, size = treePrototypes.Length, -1 = unmapped
        private int[] _treeProtoToGlobal;

        // chunk state: chunkId -> (bounds, instanceCount)
        private Dictionary<int, (Bounds bounds, int instanceCount)> _treeChunkData = new();
        private int _totalTreeInstances;

        // parallel to _treeCachedInstances: _cachedToTerrainTreeIndex[i] = terrain treeInstances index
        private NativeList<int> _cachedToTerrainTreeIndex;

        //(start, count) into the sorted _treeCachedInstances, one per spatial cell
        private NativeArray<int2> _treeCellRanges;
        // primary chunk ID -> range in _cachedToTerrainTreeIndex, same order as InstanceLinks for that chunk
        private Dictionary<int, (int start, int count)> _chunkIdToTerrainTreeRange = new();
        // per-axis asymmetric mesh protrusion from instance origin
        private Vector3 _maxMeshProtrusionPos = Vector3.one;  // max positive protrusion (+X,+Y,+Z)
        private Vector3 _maxMeshProtrusionNeg = Vector3.one;  // max negative protrusion (-X,-Y,-Z) stored as positive
        private float _maxHorizontalProtrusion = 1f;

        #endregion

        #region initialization & shutdown

        private void InitializeTrees()
        {
#if DEBUG
            // named before any work so the profiler shows which path the whole step took
            bool named = false;
            ProfilerMarker stepMarker = default;
            if (!_treesRegistered && _terrain != null && _terrain.terrainData != null)
            {
                if (TryGetExtractedSection(BRGExtractedTerrainData.Section.TreeChunks, out _, out _))
                {
                    stepMarker = s_MarkerTreeLoadFromScriptableObject;
                    named = true;
                }
#if UNITY_EDITOR
                else if (extractedTerrainData != null)
                {
                    stepMarker = s_MarkerTreeCacheToScriptableObject;
                    named = true;
                }
#endif
                if (named) stepMarker.Begin();
            }
#endif
            InitializeTreesCore();
#if DEBUG
            if (named) stepMarker.End();
#endif
        }

        private void InitializeTreesCore()
        {
            if (_treesRegistered) return;
            if (_terrain == null || _terrain.terrainData == null)
            {
                Debug.LogWarning("TerrainBRGRegisterer[Trees]: Cannot initialize - terrain or terrainData is null");
                return;
            }

            uint generation = _treeGeneration;
            try
            {
                // int property, so the cache path never touches the treeInstances array
                ResetTreeCaches(_terrain.terrainData.treeInstanceCount);
                _treeCachedPrototypes.Clear();
                _treeCachedProtoGlobalIdx.Clear();

#if DEBUG
                s_MarkerTreeResolvePrefabs.Begin();
#endif
                ResolveTreePrefabs();
#if DEBUG
                s_MarkerTreeResolvePrefabs.End();
#endif

                ExtractTrees();

                if (_treeCachedInstances.Length == 0)
                {
#if DEBUG
                    if (enableDebugLogging)
                        Debug.LogWarning($"TerrainBRGRegisterer[Trees]: No trees extracted from {gameObject.name}");
#endif
                    // ExtractTrees already registered the signatures, so the refcounts must come back down
                    Unregister();
                    return;
                }

#if DEBUG
                if (enableDebugLogging)
                    Debug.Log($"TerrainBRGRegisterer[Trees]: Extracted {_treeCachedInstances.Length} trees from {gameObject.name}");
#endif

                Register();
                if (generation != _treeGeneration) return;

                _treesRegistered = true;

#if UNITY_EDITOR
                s_MarkerTreeStateCache.Begin();
                UpdateTreeStateCache();
                s_MarkerTreeStateCache.End();
#endif
            }
            catch (Exception e)
            {
                if (generation == _treeGeneration)
                {
                    foreach (int chunkId in _treeChunkData.Keys)
                        ReleaseChunk(new ChunkLink(chunkId));
                    Unregister();
                    _treesRegistered = false;
                }
                Debug.LogError($"TerrainBRGRegisterer[Trees]: Failed to register {gameObject.name}: {e.Message}\n{e.StackTrace}");
            }
        }

        private void ShutdownTrees()
        {
            _treeGeneration++;
            _treesRegistered = false;

            // release chunks from BRG system
            foreach (int chunkId in _treeChunkData.Keys)
                ReleaseChunk(new ChunkLink(chunkId));

            Unregister();
        }

        #endregion

        #region registration

        private void Register()
        {
            uint generation = _treeGeneration;
#if DEBUG
            s_MarkerTreeMeshExtent.Begin();
#endif
            ComputeMaxMeshExtent();
#if DEBUG
            s_MarkerTreeMeshExtent.End();
            s_MarkerTreeUploadChunks.Begin();
#endif
            UploadChunks();
#if DEBUG
            s_MarkerTreeUploadChunks.End();
#endif
            if (generation != _treeGeneration) return;

#if DEBUG
            if (enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Trees]: Registered {_totalTreeInstances:N0} trees in {_treeChunkData.Count} chunks");
#endif
        }

        private void Unregister()
        {
            // callers free the chunks first, this only clears local metadata
            if (_treeProtoToGlobal != null)
            {
                for (int i = 0; i < _treeProtoToGlobal.Length; i++)
                {
                    int globalIdx = _treeProtoToGlobal[i];
                    if (globalIdx >= 0) UnregisterRenderSignature(globalIdx);
                }
                _treeProtoToGlobal = null;
            }
            // drop signature refs so a disabled registerer pins no purged proto's assets
            _treeCachedPrototypes.Clear();
            _treeCachedProtoGlobalIdx.Clear();
            _treeChunkData.Clear();
            _chunkIdToTerrainTreeRange.Clear();
            _totalTreeInstances = 0;

            DisposeTreeCaches();
            _protoProtrusionTable.DisposeIfCreated();
        }

        // ExtractTrees fills these before Register runs
        private void ResetTreeCaches(int capacity)
        {
            if (!_treeCachedInstances.IsCreated)
                _treeCachedInstances = new NativeList<InstanceData>(capacity, Allocator.Persistent);
            if (!_cachedToTerrainTreeIndex.IsCreated)
                _cachedToTerrainTreeIndex = new NativeList<int>(capacity, Allocator.Persistent);
            _treeCachedInstances.Clear();
            _cachedToTerrainTreeIndex.Clear();
            _treeCellRanges.DisposeIfCreated();
            _treeCellRanges = default;
        }

        private void DisposeTreeCaches()
        {
            _treeCachedInstances.DisposeIfCreated();
            _cachedToTerrainTreeIndex.DisposeIfCreated();
            _treeCellRanges.DisposeIfCreated();
            _treeCellRanges = default;
        }

        #endregion

        #region extraction

        // resolve tree prefabs from terrain prototypes
        public GameObject[] ResolveTreePrefabs()
        {
            if (_terrain == null) TryGetComponent(out _terrain);
            var td = _terrain != null ? _terrain.terrainData : null;
            if (td == null) return _resolvedTreePrefabs = Array.Empty<GameObject>();

            var protos = td.treePrototypes;
            var resolved = new GameObject[protos.Length];
            for (int i = 0; i < protos.Length; i++)
                resolved[i] = protos[i].prefab;
            return _resolvedTreePrefabs = resolved;
        }

        private void ExtractTrees()
        {
            var terrainData = _terrain.terrainData;
            var terrainPos = _terrain.transform.position;

#if UNITY_EDITOR
            if (_terrain.transform.rotation != Quaternion.identity)
                Debug.LogWarning($"TerrainBRGRegisterer[Trees]: Terrain '{_terrain.name}' has non-identity rotation. " +
                    "Unity terrains are axis-aligned; rotation is ignored and tree positions may appear incorrect.", _terrain);
#endif

            if (_resolvedTreePrefabs == null) ResolveTreePrefabs();

#if DEBUG
            s_MarkerTreeRegisterProtos.Begin();
#endif
            int protoCount = _resolvedTreePrefabs.Length;
            _treeProtoToGlobal = new int[protoCount];
            Array.Fill(_treeProtoToGlobal, -1);
            var prefabScales = new NativeArray<float3>(protoCount, Allocator.Temp);
            for (int i = 0; i < protoCount; i++)
            {
                GameObject prefab = _resolvedTreePrefabs[i];
                if (prefab == null) continue;

                int layer = _terrain.preserveTreePrototypeLayers ? prefab.layer : _terrain.gameObject.layer;
                var sig = TryRetainCachedSignature(prefab, layer, detail: false, out int globalIdx);
                if (sig == null)
                {
                    sig = ExtractRenderSignature(prefab);
                    if (sig == null) continue;

                    if (!_terrain.preserveTreePrototypeLayers)
                        sig.OverrideLayer(_terrain.gameObject.layer);

                    if (sig.mesh == null)
                    {
                        Debug.LogError($"TerrainBRGRegisterer[Trees]: SKIPPED tree[{i}] '{prefab.name}' - mesh is NULL!");
                        continue;
                    }

                    globalIdx = RegisterExtractedRenderSignature(sig);
                    if (globalIdx < 0) continue;
                    CacheRegisteredSignature(prefab, layer, detail: false, globalIdx);
                }

                _treeProtoToGlobal[i] = globalIdx;
                _treeCachedPrototypes.Add(sig);
                _treeCachedProtoGlobalIdx.Add(globalIdx);
                prefabScales[i] = (float3)prefab.transform.localScale;

#if DEBUG
                if (enableDebugLogging)
                    Debug.Log($"TerrainBRGRegisterer[Trees]: Registered tree[{i}] '{prefab.name}' as global proto[{globalIdx}] with {sig.LODCount} LODs");
#endif
            }

#if DEBUG
            s_MarkerTreeRegisterProtos.End();
#endif
            var protoMap = new NativeArray<int>(_treeProtoToGlobal, Allocator.Temp);
            try
            {
                if (TryLoadExtractedTrees(ref protoMap, (float3)terrainPos, (float3)terrainData.size))
                    return;

#if DEBUG
                s_MarkerTreeExtractInstances.Begin();
#endif
                var trees = EnsureCachedTreeInstances();
                if (trees == null)
                {
                    Debug.LogError("TerrainBRGRegisterer[Trees]: terrainData.treeInstances returned null");
                    return;
                }

                var nativeTreeInstances = new NativeArray<TreeInstance>(trees, Allocator.Temp);
                // appends, ResetTreeCaches did the clearing
                TreeExtractionBurstHelpers.ExtractTreeInstances(
                    ref nativeTreeInstances, ref protoMap, ref prefabScales,
                    terrainPos, (float3)terrainData.size,
                    ref _treeCachedInstances, ref _cachedToTerrainTreeIndex);

                nativeTreeInstances.Dispose();
#if DEBUG
                s_MarkerTreeExtractInstances.End();
#endif
            }
            finally
            {
                protoMap.Dispose();
                prefabScales.Dispose();
            }
        }

        #endregion

        #region chunking & upload

        private void ComputeMaxMeshExtent()
        {
            _maxMeshProtrusionPos = Vector3.one;
            _maxMeshProtrusionNeg = Vector3.one;

            int maxGlobal = -1;
            for (int k = 0; k < _treeCachedProtoGlobalIdx.Count; k++)
                maxGlobal = math.max(maxGlobal, _treeCachedProtoGlobalIdx[k]);
            _protoProtrusionTable.DisposeIfCreated();
            _protoProtrusionTable = new NativeArray<float3>(maxGlobal + 1, Allocator.Persistent);

            // per-prototype mesh protrusion from origin, no instance scale baked in - per-instance
            // scale applied in CalculateTreeBounds. global max kept as a fallback for unknown sigs
            for (int k = 0; k < _treeCachedPrototypes.Count; k++)
            {
                var proto = _treeCachedPrototypes[k];
                if (proto.mesh == null) continue;

                Vector3 posProtrusion = Vector3.zero;
                Vector3 negProtrusion = Vector3.zero;
                for (int lod = 0; lod < proto.LODCount; lod++)
                {
                    var mesh = proto.GetLODMesh(lod);
                    if (mesh == null) continue;
                    var meshBounds = mesh.bounds;
                    posProtrusion = Vector3.Max(posProtrusion, meshBounds.max);
                    negProtrusion = Vector3.Max(negProtrusion, -meshBounds.min);
                }

                _maxMeshProtrusionPos = Vector3.Max(_maxMeshProtrusionPos, posProtrusion);
                _maxMeshProtrusionNeg = Vector3.Max(_maxMeshProtrusionNeg, negProtrusion);

                if (k < _treeCachedProtoGlobalIdx.Count)
                {
                    float horiz = math.max(1f, math.length(new float2(
                        math.max(posProtrusion.x, negProtrusion.x),
                        math.max(posProtrusion.z, negProtrusion.z))));
                    _protoProtrusionTable[_treeCachedProtoGlobalIdx[k]] = new float3(
                        math.max(1f, posProtrusion.y), math.max(1f, negProtrusion.y), horiz);
                }
            }

            // horizontal radius covers every tree yaw
            _maxHorizontalProtrusion = math.length(new float2(
                math.max(_maxMeshProtrusionPos.x, _maxMeshProtrusionNeg.x),
                math.max(_maxMeshProtrusionPos.z, _maxMeshProtrusionNeg.z)));

            // written entries are always >= 1, so a zero x marks an unmapped proto
            for (int i = 0; i < _protoProtrusionTable.Length; i++)
                if (_protoProtrusionTable[i].x == 0f) _protoProtrusionTable[i] = ProtrusionFallback;

#if DEBUG
            if (enableDebugLogging)
                Debug.Log($"TerrainBRGRegisterer[Trees]: Mesh protrusion pos={_maxMeshProtrusionPos} neg={_maxMeshProtrusionNeg}");
#endif
        }

        // used for unmapped table entries and for signatures the table does not cover; the two must agree
        private float3 ProtrusionFallback
            => new float3(_maxMeshProtrusionPos.y, _maxMeshProtrusionNeg.y, _maxHorizontalProtrusion);

        private Bounds CalculateTreeBounds(NativeArray<InstanceData> instances)
        {
            if (instances.Length == 0)
                return new Bounds();

            var fallback = ProtrusionFallback;
            TreeExtractionBurstHelpers.CalculateTreeBounds(ref instances, ref _protoProtrusionTable,
                in fallback, out float3 min, out float3 max);

            return new Bounds((Vector3)((min + max) * 0.5f), (Vector3)(max - min));
        }

        private void UploadChunks()
        {
            uint generation = _treeGeneration;
            _treeChunkData.Clear();
            _chunkIdToTerrainTreeRange.Clear();
            _totalTreeInstances = 0;

            if (_treeCachedInstances.Length == 0)
                return;

            UploadWithGrid();
            if (generation != _treeGeneration) return;

#if DEBUG
            if (enableDebugLogging)
            {
                int avg = _treeChunkData.Count > 0 ? _totalTreeInstances / _treeChunkData.Count : 0;
                Debug.Log($"TerrainBRGRegisterer[Trees]: Grid ({treeChunkSize}m) produced {_treeChunkData.Count} chunks " +
                          $"for {_totalTreeInstances} instances (avg {avg} per chunk, max {BRGSystem.MaxInstancesPerChunk})");
            }
#endif
        }

        // grid-based chunking: one chunk per spatial cell, auto-split by WriteChunk if oversized
        private void UploadWithGrid()
        {
            if (!_treeCellRanges.IsCreated) BuildTreeCells();
            if (!_treeCellRanges.IsCreated) return;

            // Clear() keeps capacity, so these only allocate on a first load
            _treeChunkData.EnsureCapacity(_treeCellRanges.Length);
            _chunkIdToTerrainTreeRange.EnsureCapacity(_treeCellRanges.Length);

            uint generation = _treeGeneration;
            var instances = _treeCachedInstances.AsArray();
            for (int c = 0; c < _treeCellRanges.Length; c++)
            {
                int2 range = _treeCellRanges[c];

                // writeChunk auto-splits if instances exceed MaxInstancesPerChunk
                int chunkId = UploadChunkRange(instances, range.x, range.y);
                if (generation != _treeGeneration) return;
                if (chunkId < 0)
                {
                    var pos = instances[range.x].position;
                    Debug.LogWarning($"TerrainBRGRegisterer[Trees]: Chunk allocation failed for cell " +
                        $"({(int)math.floor(pos.x / treeChunkSize)},{(int)math.floor(pos.z / treeChunkSize)}), " +
                        $"{range.y} instances lost. Pool may be full.");
                }
            }
        }

        // counting-sorts _treeCachedInstances into fixed-size spatial cells, recording each cell's range
        private void BuildTreeCells()
        {
#if DEBUG
            s_MarkerTreeBuildCells.Begin();
#endif
            int n = _treeCachedInstances.Length;
            var cellIds = default(NativeArray<int>);
            var cellCounts = default(NativeArray<int>);
            var cellMap = default(NativeHashMap<int2, int>);
            var srcInstances = default(NativeArray<InstanceData>);
            var srcIndices = default(NativeArray<int>);

            try
            {
                cellIds = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                cellCounts = new NativeArray<int>(n, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                // capacity n so Add can never realloc inside burst
                cellMap = new NativeHashMap<int2, int>(n, Allocator.TempJob);

                var instances = _treeCachedInstances.AsArray();
                var terrainIndices = _cachedToTerrainTreeIndex.AsArray();

                // ids are handed out in first-appearance order, which is the chunk write order
                int numCells = BRGChunkBuilder.AssignCells(ref instances, treeChunkSize,
                    ref cellMap, ref cellIds, ref cellCounts);

                srcInstances = new NativeArray<InstanceData>(instances, Allocator.TempJob);
                srcIndices = new NativeArray<int>(terrainIndices, Allocator.TempJob);
                _treeCellRanges = new NativeArray<int2>(numCells, Allocator.Persistent,
                    NativeArrayOptions.UninitializedMemory);

                // cellCounts holds run lengths going in and scatter cursors coming out
                int offset = 0;
                for (int c = 0; c < numCells; c++)
                {
                    int runCount = cellCounts[c];
                    _treeCellRanges[c] = new int2(offset, runCount);
                    cellCounts[c] = offset;
                    offset += runCount;
                }

                TreeExtractionBurstHelpers.ScatterTreesByCell(ref srcInstances, ref srcIndices,
                    ref cellIds, ref cellCounts, ref instances, ref terrainIndices);
            }
            finally
            {
                srcIndices.DisposeIfCreated();
                srcInstances.DisposeIfCreated();
                cellMap.DisposeIfCreated();
                cellCounts.DisposeIfCreated();
                cellIds.DisposeIfCreated();
            }

#if UNITY_EDITOR
            FillEditorTreeSection();
#endif
#if DEBUG
            s_MarkerTreeBuildCells.End();
#endif
        }

        // upload one cell's contiguous range as a single chunk
        private int UploadChunkRange(NativeArray<InstanceData> instances, int start, int count)
        {
            uint generation = _treeGeneration;
            var link = AllocChunk();
            if (!link.IsValid) return -1;

            // write chunk data - OTW+WTO matrices computed on GPU from TRS
            var instSlice = instances.GetSubArray(start, count);

            Bounds chunkBounds = CalculateTreeBounds(instSlice);

            _treeChunkData[link.Id] = (chunkBounds, count);

            // populated before WriteChunk since OnChunkWritten may fire synchronously
            _chunkIdToTerrainTreeRange[link.Id] = (start, count);

            if (!debugSkipTreeBRGUpload)
            {
                float chunkCull = Mathf.Min(_terrain.treeDistance, s_treeRenderDistance);
                WriteChunk(link, instSlice, chunkBounds, chunkCull, s_treeRenderDistance);
            }

            if (generation != _treeGeneration) return -1;
            _totalTreeInstances += count;

            return link.Id;
        }

        // re-applies TreeRenderDistance to every registered tree chunk after a runtime change
        private void ApplyTreeRenderDistance()
        {
            if (_terrain == null) return;
            float chunkCull = Mathf.Min(_terrain.treeDistance, s_treeRenderDistance);
            foreach (int chunkId in _treeChunkData.Keys)
                SetChunkCullDistances(new ChunkLink(chunkId), chunkCull, s_treeRenderDistance);
        }

        #endregion

        #region extracted cache

        private TreeInstance[] EnsureCachedTreeInstances()
        {
            if (_cachedTreeInstances != null) return _cachedTreeInstances;
            var td = _terrain != null ? _terrain.terrainData : null;
            return _cachedTreeInstances = td != null ? td.treeInstances : null;
        }

        //[instanceCount][cellCount][treeChunkSize][protoCount][usedProtoMask][terrainSize], then the sorted
        // InstanceData[], the terrain tree index[], and the cell range int2[]. positions are relative to the
        // terrain origin and signatureIndex holds the local prototype index; both are fixed up on load
        internal const int kTreeSectionHeader = 40;

        private static void TreeSectionRegions(int instanceCount, int cellCount,
            out long instBytes, out long idxBytes, out long cellBytes)
        {
            instBytes = (long)instanceCount * UnsafeUtility.SizeOf<InstanceData>();
            idxBytes = (long)instanceCount * UnsafeUtility.SizeOf<int>();
            cellBytes = (long)cellCount * UnsafeUtility.SizeOf<int2>();
        }

        // always false, so a rejection reads as one statement at the call site
        private bool WarnTreeSectionRejected(string why)
        {
            Debug.LogWarning($"TerrainBRGRegisterer[Trees]: '{extractedTerrainData.name}' holds trees that no "
                             + $"longer match this terrain ({why}). Reading TerrainData instead - re-bake to "
                             + "restore the fast path.", extractedTerrainData);
            return false;
        }

        private bool TryLoadExtractedTrees(ref NativeArray<int> protoMap, float3 terrainPos, float3 terrainSize)
        {
            if (!TryGetExtractedSection(BRGExtractedTerrainData.Section.TreeChunks, out int offset, out int length))
                return false;
            if (length < kTreeSectionHeader) return false;

            var payload = extractedTerrainData.Payload;
            int instanceCount = (int)BitConverter.ToUInt32(payload, offset);
            int cellCount = (int)BitConverter.ToUInt32(payload, offset + 4);
            float bakedChunkSize = BitConverter.ToSingle(payload, offset + 8);
            int protoCount = (int)BitConverter.ToUInt32(payload, offset + 12);
            ulong usedProtos = BitConverter.ToUInt64(payload, offset + 16);
            var bakedSize = new float3(BitConverter.ToSingle(payload, offset + 24),
                                       BitConverter.ToSingle(payload, offset + 28),
                                       BitConverter.ToSingle(payload, offset + 32));

            // a count >= 2^31 wraps negative and would slip past the size check
            if ((instanceCount | cellCount) < 0) return false;

            TreeSectionRegions(instanceCount, cellCount, out long instBytes, out long idxBytes, out long cellBytes);
            if (kTreeSectionHeader + instBytes + idxBytes + cellBytes > length) return false;

            // a moved terrain still loads, a resized or re-gridded one cannot
            if (bakedChunkSize != treeChunkSize)
                return WarnTreeSectionRejected($"baked with tree chunk size {bakedChunkSize}, this registerer uses {treeChunkSize}");
            if (!math.all(bakedSize == terrainSize))
                return WarnTreeSectionRejected($"baked for terrain size {bakedSize}, this terrain is {terrainSize}");
            if (protoCount != protoMap.Length)
                return WarnTreeSectionRejected($"baked with {protoCount} tree prototypes, this terrain has {protoMap.Length}");

            // dropping an unregistered prototype's instances would shift every baked cell range
            for (int l = 0; l < protoCount && l < 64; l++)
                if ((usedProtos & (1ul << l)) != 0 && protoMap[l] < 0)
                    return WarnTreeSectionRejected($"tree prototype {l} did not register");

#if DEBUG
            s_MarkerTreeReadInstances.Begin();
#endif
            _treeCachedInstances.ResizeUninitialized(instanceCount);
            _cachedToTerrainTreeIndex.ResizeUninitialized(instanceCount);
            _treeCellRanges = new NativeArray<int2>(cellCount, Allocator.Persistent,
                NativeArrayOptions.UninitializedMemory);

            var instances = _treeCachedInstances.AsArray();
            int cursor = offset + kTreeSectionHeader;
            NativeArray<byte>.Copy(payload, cursor, instances.Reinterpret<InstanceData, byte>(), 0, (int)instBytes);
            cursor += (int)instBytes;
            NativeArray<byte>.Copy(payload, cursor,
                _cachedToTerrainTreeIndex.AsArray().Reinterpret<int, byte>(), 0, (int)idxBytes);
            cursor += (int)idxBytes;
            NativeArray<byte>.Copy(payload, cursor, _treeCellRanges.Reinterpret<int2, byte>(), 0, (int)cellBytes);

            TreeExtractionBurstHelpers.RemapExtractedTrees(ref instances, ref protoMap, terrainPos);
#if DEBUG
            s_MarkerTreeReadInstances.End();
#endif
            return true;
        }

#if UNITY_EDITOR
        // mirrors the sorted instances into the asset's non-serialized cache, so the next Refresh() skips
        // the treeInstances getter, the extraction job and the cell sort
        private void FillEditorTreeSection()
        {
            if (extractedTerrainData == null || _terrain == null || _terrain.terrainData == null) return;
            if (!_treeCachedInstances.IsCreated || !_treeCellRanges.IsCreated) return;
            if (_treeProtoToGlobal == null || _treeProtoToGlobal.Length > 64) return;

            int maxGlobal = -1;
            for (int i = 0; i < _treeProtoToGlobal.Length; i++)
                maxGlobal = math.max(maxGlobal, _treeProtoToGlobal[i]);
            if (maxGlobal < 0) return;

            var globalToLocal = new NativeArray<int>(maxGlobal + 1, Allocator.Temp);
            for (int i = 0; i < globalToLocal.Length; i++) globalToLocal[i] = -1;
            for (int l = 0; l < _treeProtoToGlobal.Length; l++)
                if (_treeProtoToGlobal[l] >= 0) globalToLocal[_treeProtoToGlobal[l]] = l;

            // the live instances stay global and world-space, so the unmap runs on a copy
            var baked = new NativeArray<InstanceData>(_treeCachedInstances.AsArray(), Allocator.Temp);
            var usedProtos = new NativeArray<ulong>(1, Allocator.Temp);
            TreeExtractionBurstHelpers.UnmapExtractedTrees(ref baked, ref globalToLocal,
                (float3)_terrain.transform.position, ref usedProtos);

            TreeSectionRegions(baked.Length, _treeCellRanges.Length,
                out long instBytes, out long idxBytes, out long cellBytes);
            var section = new byte[kTreeSectionHeader + instBytes + idxBytes + cellBytes];

            var size = (float3)_terrain.terrainData.size;
            BitConverter.GetBytes((uint)baked.Length).CopyTo(section, 0);
            BitConverter.GetBytes((uint)_treeCellRanges.Length).CopyTo(section, 4);
            BitConverter.GetBytes(treeChunkSize).CopyTo(section, 8);
            BitConverter.GetBytes((uint)_treeProtoToGlobal.Length).CopyTo(section, 12);
            BitConverter.GetBytes(usedProtos[0]).CopyTo(section, 16);
            BitConverter.GetBytes(size.x).CopyTo(section, 24);
            BitConverter.GetBytes(size.y).CopyTo(section, 28);
            BitConverter.GetBytes(size.z).CopyTo(section, 32);

            int cursor = kTreeSectionHeader;
            NativeArray<byte>.Copy(baked.Reinterpret<InstanceData, byte>(), 0, section, cursor, (int)instBytes);
            cursor += (int)instBytes;
            NativeArray<byte>.Copy(_cachedToTerrainTreeIndex.AsArray().Reinterpret<int, byte>(),
                0, section, cursor, (int)idxBytes);
            cursor += (int)idxBytes;
            NativeArray<byte>.Copy(_treeCellRanges.Reinterpret<int2, byte>(), 0, section, cursor, (int)cellBytes);

            usedProtos.Dispose();
            baked.Dispose();
            globalToLocal.Dispose();

            extractedTerrainData.SetEditorSection(BRGExtractedTerrainData.Section.TreeChunks, section);
        }
#endif

        #endregion

        #region InstanceLink data

        public event Action<ChunkLink, NativeArray<int>> OnTreeChunkWritten;
        public ICollection<int> TreeChunkIds => _treeChunkData.Keys;
        public TreeInstance[] CachedTreeInstanceData => EnsureCachedTreeInstances();

        /// <summary>Terrain tree indices owned by a chunk, in the same order as its InstanceLinks; the view is valid until the next tree rebuild.
        /// Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/components/brg-terrain-registerer.html</summary>
        public NativeArray<int> GetChunkOwnedTrees(int chunkId)
        {
            if (!_cachedToTerrainTreeIndex.IsCreated) return default;
            if (!_chunkIdToTerrainTreeRange.TryGetValue(chunkId, out var range)) return default;
            if (range.start + range.count > _cachedToTerrainTreeIndex.Length) return default;
            return _cachedToTerrainTreeIndex.AsArray().GetSubArray(range.start, range.count);
        }

        private void OnTreeChunkWrittenInternal(int chunkId)
        {
            OnTreeChunkWritten?.Invoke(new ChunkLink(chunkId), GetChunkOwnedTrees(chunkId));
        }

        #endregion

    }

    [BurstCompile]
    internal static class TreeExtractionBurstHelpers
    {
        // Mathf.Min/Max form, accumulator first: math.min filters NaN, Vector3.Min propagates it
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        public static void CalculateTreeBounds(
            ref NativeArray<InstanceData> instances,
            ref NativeArray<float3> protrusionTable,
            in float3 fallback,
            out float3 boundsMin, out float3 boundsMax)
        {
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity, minZ = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity, maxZ = float.NegativeInfinity;

            for (int i = 0; i < instances.Length; i++)
            {
                var inst = instances[i];
                int sig = inst.signatureIndex;
                float3 pp = (uint)sig < (uint)protrusionTable.Length ? protrusionTable[sig] : fallback;

                float horiz = math.max(math.abs(inst.scale.x), math.abs(inst.scale.z)) * pp.z;
                float scaledMinY = -pp.y * inst.scale.y;
                float scaledMaxY = pp.x * inst.scale.y;
                float loX = inst.position.x - horiz;
                float loY = inst.position.y + math.min(scaledMinY, scaledMaxY);
                float loZ = inst.position.z - horiz;
                float hiX = inst.position.x + horiz;
                float hiY = inst.position.y + math.max(scaledMinY, scaledMaxY);
                float hiZ = inst.position.z + horiz;

                minX = minX < loX ? minX : loX;
                minY = minY < loY ? minY : loY;
                minZ = minZ < loZ ? minZ : loZ;
                maxX = maxX > hiX ? maxX : hiX;
                maxY = maxY > hiY ? maxY : hiY;
                maxZ = maxZ > hiZ ? maxZ : hiZ;
            }

            boundsMin = new float3(minX, minY, minZ);
            boundsMax = new float3(maxX, maxY, maxZ);
        }

        // baked instances carry a local prototype index and a terrain-relative position
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        public static void RemapExtractedTrees(ref NativeArray<InstanceData> instances,
            ref NativeArray<int> protoMap, in float3 terrainPos)
        {
            for (int i = 0; i < instances.Length; i++)
            {
                var inst = instances[i];
                inst.signatureIndex = protoMap[inst.signatureIndex];
                inst.position += terrainPos;
                instances[i] = inst;
            }
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        public static void UnmapExtractedTrees(ref NativeArray<InstanceData> instances,
            ref NativeArray<int> globalToLocal, in float3 terrainPos, ref NativeArray<ulong> usedProtoMask)
        {
            ulong mask = 0;
            for (int i = 0; i < instances.Length; i++)
            {
                var inst = instances[i];
                int local = globalToLocal[inst.signatureIndex];
                inst.signatureIndex = local;
                inst.position -= terrainPos;
                instances[i] = inst;
                if ((uint)local < 64u) mask |= 1ul << local;
            }
            usedProtoMask[0] = mask;
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        public static void ExtractTreeInstances(
            ref NativeArray<TreeInstance> treeInstances,
            ref NativeArray<int> protoMap,
            ref NativeArray<float3> prefabScales,
            in float3 terrainPos,
            in float3 terrainSize,
            ref NativeList<InstanceData> outInstances,
            ref NativeList<int> outTerrainIndices)
        {
            int protoCount = protoMap.Length;
            for (int i = 0; i < treeInstances.Length; i++)
            {
                var tree = treeInstances[i];
                if (tree.prototypeIndex < 0 || tree.prototypeIndex >= protoCount) continue;

                int globalProtoIdx = protoMap[tree.prototypeIndex];
                if (globalProtoIdx < 0) continue;

                float3 worldPos = terrainPos + (float3)tree.position * terrainSize;

                // Unity terrain widthScale/heightScale are multipliers on top of the prefab's own scale
                float3 ps = prefabScales[tree.prototypeIndex];
                float3 scale = new float3(tree.widthScale * ps.x, tree.heightScale * ps.y, tree.widthScale * ps.z);

                outInstances.Add(new InstanceData
                {
                    position = worldPos,
                    rotation = quaternion.Euler(0, tree.rotation, 0),
                    scale = scale,
                    signatureIndex = globalProtoIdx,
                });
                outTerrainIndices.Add(i);
            }
        }

        // stable: one cursor drives both arrays so a terrain index stays paired with its instance
        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        public static void ScatterTreesByCell(
            ref NativeArray<InstanceData> srcInstances,
            ref NativeArray<int> srcTerrainIndices,
            ref NativeArray<int> cellIds,
            ref NativeArray<int> cursors,
            ref NativeArray<InstanceData> dstInstances,
            ref NativeArray<int> dstTerrainIndices)
        {
            for (int i = 0; i < srcInstances.Length; i++)
            {
                int cell = cellIds[i];
                int write = cursors[cell];
                cursors[cell] = write + 1;
                dstInstances[write] = srcInstances[i];
                dstTerrainIndices[write] = srcTerrainIndices[i];
            }
        }
    }
}
