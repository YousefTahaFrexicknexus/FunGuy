// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
#if DEBUG
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine.Rendering;
#endif

#if UNITY_6000_4_OR_NEWER
using ViewID = UnityEngine.EntityId;
#else
using ViewID = System.Int32;
#endif

namespace BRGInstancedRenderer
{
    public partial class BRGRenderer
    {
        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        [System.Diagnostics.Conditional("DEBUG")]
        private static void LogMessageDevelopment(string message)
        {
#if DEBUG
            if (BRGInstancedRendererConfig.Instance.enableDebugLogging)
                Debug.Log(message);
#endif
        }

#if DEBUG

#if UNITY_EDITOR

        // editor integration hooks
        public static Action<GameObject> editorOnPrototypeDirty;

        // fires when a registered prototype has no usable prefit bake, so the editor can make one
        public static Action<GameObject> editorOnPrefitStale;

        /// <summary>fires after FlushStagedUploads completes.</summary>
        public event Action OnPostFlushStagedUploads;

        // called from BRGPrefabPostprocessor when prefab assets change
        public static void MarkPrototypeDirty(GameObject prefab)
            => editorOnPrototypeDirty?.Invoke(prefab);

        // per-camera rendered tri/vert counts via GPU readback
        private bool _computeRenderedTriangles;
        public bool ComputeRenderedTriangles
        {
            get => _computeRenderedTriangles;
            set
            {
                _computeRenderedTriangles = value;
                if (!value) ClearPerViewStats();
            }
        }

        internal struct PerCameraMeshStats
        {
            public long cameraTris, cameraVerts, cameraInstances, cameraGpuChunks, cameraCpuChunks;
            public int drawsEmitted, drawsBeforeFilter, drawsNonEmpty;
            public bool cameraPending;
        }

        internal struct PerLightShadowStats
        {
            public long tris, verts, instances, gpuChunks, cpuChunks;
            public long[] cascadeInstances;
            public int drawsEmitted, drawsBeforeFilter, drawsNonEmpty;
            public uint lastSeenFrame;
            public bool viewEarlyOut;
            public bool pending;
        }

        // a light culls once per camera, against that camera's cascade splits, so shadow stats
        // key on both - keying on the light alone collides the cameras into one entry
        internal readonly struct ShadowViewKey : IEquatable<ShadowViewKey>
        {
            public readonly ViewID cameraId;
            public readonly ViewID lightId;

            public ShadowViewKey(ViewID cameraId, ViewID lightId)
            {
                this.cameraId = cameraId;
                this.lightId = lightId;
            }

            public bool Equals(ShadowViewKey other)
                => cameraId.Equals(other.cameraId) && lightId.Equals(other.lightId);
            public override bool Equals(object obj) => obj is ShadowViewKey other && Equals(other);
            public override int GetHashCode()
                => unchecked((cameraId.GetHashCode() * 397) ^ lightId.GetHashCode());
        }

        internal void RecordCameraEmitStats(ViewID cameraId, int emitted, int beforeFilter)
        {
            if (!_computeRenderedTriangles) return;
            _perCameraMeshStats.TryGetValue(cameraId, out var s);
            s.drawsEmitted = emitted;
            s.drawsBeforeFilter = beforeFilter;
            _perCameraMeshStats[cameraId] = s;
        }

        internal void RecordShadowEmitStats(ShadowViewKey key, int emitted, int beforeFilter, bool earlyOut)
        {
            if (!_computeRenderedTriangles) return;
            _perLightShadowStats.TryGetValue(key, out var s);
            s.lastSeenFrame = _renderCycleCounter;
            s.drawsEmitted = emitted;
            s.drawsBeforeFilter = beforeFilter;
            s.viewEarlyOut = earlyOut;
            if (emitted == 0)
            {
                InvalidateShadowReadback(key);
                s.tris = s.verts = s.instances = s.gpuChunks = s.cpuChunks = 0;
                s.drawsNonEmpty = 0;
                s.cascadeInstances = null;
                s.pending = false;
            }
            _perLightShadowStats[key] = s;
        }

        internal void RecordCameraChunkCullStats(ViewID cameraId, int cpuVisible)
        {
            if (!_computeRenderedTriangles) return;
            _perCameraMeshStats.TryGetValue(cameraId, out var s);
            s.cameraCpuChunks = cpuVisible;
            // an empty cpu list skips the readback, so the gpu count would stay stale
            if (cpuVisible == 0) s.cameraGpuChunks = 0;
            _perCameraMeshStats[cameraId] = s;
        }

        internal void RecordShadowChunkCullStats(ShadowViewKey key, int cpuVisible)
        {
            if (!_computeRenderedTriangles) return;
            _perLightShadowStats.TryGetValue(key, out var s);
            s.lastSeenFrame = _renderCycleCounter;
            s.cpuChunks = cpuVisible;
            _perLightShadowStats[key] = s;
        }

        private readonly Dictionary<ViewID, PerCameraMeshStats> _perCameraMeshStats = new();
        internal IReadOnlyDictionary<ViewID, PerCameraMeshStats> PerCameraMeshStatsMap => _perCameraMeshStats;
        private readonly Dictionary<ShadowViewKey, PerLightShadowStats> _perLightShadowStats = new();
        internal IReadOnlyDictionary<ShadowViewKey, PerLightShadowStats> PerLightShadowStatsMap => _perLightShadowStats;

        private int GetVertexCountForCommand(Unity.Collections.NativeArray<BatchDrawCommandIndirect> templates, int cmdIdx)
        {
            if (!templates.IsCreated || cmdIdx >= templates.Length) return 0;
            var meshID = templates[cmdIdx].meshID;
            return _meshById.TryGetValue(meshID, out var reg) && reg.mesh != null ? reg.mesh.vertexCount : 0;
        }

        private void ComputeReadbackTotals(AsyncGPUReadbackRequest request, bool isShadow,
            out long tris, out long verts, out long instances, out int nonEmptyDraws, long[] perCascade = null)
        {
            tris = 0; verts = 0; instances = 0; nonEmptyDraws = 0;
            if (request.hasError) return;
#if UNITY_EDITOR
            using var _rt = s_MarkerReadbackTotals.Auto();
#endif
            var data = request.GetData<uint>();
            var ranges = isShadow ? _shdRanges : _camRanges;
            int rangeCount = isShadow ? _shdRangeCount : _camRangeCount;
            var templates = isShadow ? _shadowDrawCommandTemplate : _cameraDrawCommandTemplate;
            for (int ri = 0; ri < rangeCount; ri++)
            {
                var range = ranges[ri];
                for (int j = range.begin; j < range.begin + range.count; j++)
                {
                    if (j * 5 + 1 < data.Length)
                    {
                        long instanceCount = data[j * 5 + 1];
                        tris += (long)data[j * 5 + 0] * instanceCount / 3;
                        verts += (long)GetVertexCountForCommand(templates, j) * instanceCount;
                        instances += instanceCount;
                        if (instanceCount > 0) nonEmptyDraws++;

                        if (perCascade != null && _shadowCommandFilterInfo.IsCreated && j < _shadowCommandFilterInfo.Length)
                        {
                            int c = _shadowCommandFilterInfo[j].cascadeIndex;
                            if (c >= 0 && c < perCascade.Length)
                                perCascade[c] += instanceCount;
                        }
                    }
                }
            }
        }

        // per-view readback callbacks and arrays, built once and reused
        private sealed class CameraReadbackContext
        {
            public readonly Action<AsyncGPUReadbackRequest> onArgs;
            public readonly Action<AsyncGPUReadbackRequest> onChunkCount;

            public CameraReadbackContext(BRGRenderer owner, ViewID cameraId)
            {
                onArgs = (req) =>
                {
                    if (!owner._cameraReadbackContexts.TryGetValue(cameraId, out var current) || !ReferenceEquals(current, this)) return;
                    owner.ComputeReadbackTotals(req, false, out long tris, out long verts, out long inst, out int nonEmpty);
                    if (owner._perCameraMeshStats.TryGetValue(cameraId, out var s))
                    {
                        s.cameraTris = tris; s.cameraVerts = verts; s.cameraInstances = inst;
                        s.drawsNonEmpty = nonEmpty;
                        s.cameraPending = false;
                        owner._perCameraMeshStats[cameraId] = s;
                    }
                };
                onChunkCount = (req) =>
                {
                    if (!owner._cameraReadbackContexts.TryGetValue(cameraId, out var current) || !ReferenceEquals(current, this)) return;
                    if (req.hasError) return;
                    var d = req.GetData<uint>();
                    if (d.Length >= 4 && owner._perCameraMeshStats.TryGetValue(cameraId, out var s))
                    {
                        s.cameraGpuChunks = VisibleChunkCount(d);
                        owner._perCameraMeshStats[cameraId] = s;
                    }
                };
            }
        }

        private sealed class ShadowReadbackContext
        {
            public readonly Action<AsyncGPUReadbackRequest> onArgs;
            public readonly Action<AsyncGPUReadbackRequest> onChunkCount;
            private readonly long[] _cascadesWork = new long[kMaxCascades];
            private readonly long[] _cascadesPublish = new long[kMaxCascades];
            public bool valid;
            public int pendingRequests;
            public int generation;
            public ShadowReplayCapture capture;
            public uint captureVersion;

            public bool CanPublish(BRGRenderer owner) => valid && generation == owner._bufferPoolGeneration
                && (capture == null || (capture.state != ShadowCaptureState.Invalid
                    && capture.version == captureVersion && captureVersion == owner._shadowCaptureVersion));

            public ShadowReadbackContext(BRGRenderer owner, ShadowViewKey key)
            {
                onArgs = (req) =>
                {
                    pendingRequests--;
                    if (!owner._shadowReadbackContexts.TryGetValue(key, out var current) || !ReferenceEquals(current, this)
                        || !CanPublish(owner)) return;
                    Array.Clear(_cascadesWork, 0, _cascadesWork.Length);
                    owner.ComputeReadbackTotals(req, true, out long tris, out long verts, out long inst, out int nonEmpty, _cascadesWork);
                    if (owner._perLightShadowStats.TryGetValue(key, out var s))
                    {
                        // copy on publish: the ui holds cascadeInstances by reference
                        Array.Copy(_cascadesWork, _cascadesPublish, _cascadesWork.Length);
                        s.tris = tris; s.verts = verts; s.instances = inst;
                        s.drawsNonEmpty = nonEmpty;
                        s.cascadeInstances = _cascadesPublish;
                        s.pending = pendingRequests > 0;
                        owner._perLightShadowStats[key] = s;
                        if (capture != null)
                        {
                            var saved = capture.stats;
                            saved.tris = tris; saved.verts = verts; saved.instances = inst;
                            saved.drawsNonEmpty = nonEmpty;
                            saved.pending = pendingRequests > 0;
                            saved.cascadeInstances ??= new long[kMaxCascades];
                            Array.Copy(_cascadesWork, saved.cascadeInstances, kMaxCascades);
                            capture.stats = saved;
                        }
                    }
                };
                onChunkCount = (req) =>
                {
                    pendingRequests--;
                    if (!owner._shadowReadbackContexts.TryGetValue(key, out var current) || !ReferenceEquals(current, this)
                        || !CanPublish(owner)) return;
                    if (req.hasError) return;
                    var d = req.GetData<uint>();
                    if (d.Length >= 4 && owner._perLightShadowStats.TryGetValue(key, out var s))
                    {
                        s.gpuChunks = VisibleChunkCount(d);
                        s.pending = pendingRequests > 0;
                        owner._perLightShadowStats[key] = s;
                        if (capture != null)
                        {
                            capture.stats.gpuChunks = s.gpuChunks;
                            capture.stats.pending = pendingRequests > 0;
                        }
                    }
                };
            }
        }

        private readonly Dictionary<ViewID, CameraReadbackContext> _cameraReadbackContexts = new();
        private readonly Dictionary<ShadowViewKey, ShadowReadbackContext> _shadowReadbackContexts = new();

        private void InvalidateShadowReadback(ShadowViewKey key)
        {
            if (!_shadowReadbackContexts.TryGetValue(key, out var context)) return;
            context.valid = false;
            if (context.capture != null) context.capture.stats.pending = false;
        }

        private void InvalidateShadowReadbacks()
        {
            foreach (var context in _shadowReadbackContexts.Values)
            {
                if (context.capture == null) continue;
                context.valid = false;
                context.capture.stats.pending = false;
                context.capture = null;
            }
        }

        private void UpdateShadowReadbackStats()
        {
            var keys = new List<ShadowViewKey>(_perLightShadowStats.Keys);
            foreach (var key in keys)
            {
                var stats = _perLightShadowStats[key];
                if (_renderCycleCounter - stats.lastSeenFrame > kViewFadeEvictFrames)
                {
                    _perLightShadowStats.Remove(key);
                    _shadowReadbackContexts.Remove(key);
                    continue;
                }
                stats.pending = false;
                _perLightShadowStats[key] = stats;
            }
        }

        private void ClearPerViewStats()
        {
            _perCameraMeshStats.Clear();
            _perLightShadowStats.Clear();
            _cameraReadbackContexts.Clear();
            _shadowReadbackContexts.Clear();
        }

        internal void RequestCameraReadback(CommandBuffer cmd, CullingBufferSet viewSet, ViewID cameraId)
        {
            if (!_computeRenderedTriangles) return;
            if (_perCameraMeshStats.TryGetValue(cameraId, out var stats) && stats.cameraPending) return;
            stats.cameraPending = true;
            _perCameraMeshStats[cameraId] = stats;
            if (!_cameraReadbackContexts.TryGetValue(cameraId, out var ctx))
                _cameraReadbackContexts[cameraId] = ctx = new CameraReadbackContext(this, cameraId);
            cmd.RequestAsyncReadback(viewSet.IndirectArgsBuffer, ctx.onArgs);
            cmd.RequestAsyncReadback(viewSet.VisibleChunkCountBuffer, ctx.onChunkCount);
        }

        internal void RequestShadowReadback(CommandBuffer cmd, CullingBufferSet shadowSet, ShadowViewKey key)
        {
            if (!_computeRenderedTriangles) return;
            if (_perLightShadowStats.TryGetValue(key, out var stats) && stats.pending) return;
            if (!_shadowReadbackContexts.TryGetValue(key, out var ctx))
                _shadowReadbackContexts[key] = ctx = new ShadowReadbackContext(this, key);
            if (ctx.pendingRequests > 0) return;
            ctx.valid = true;
            ctx.pendingRequests = 2;
            ctx.generation = _bufferPoolGeneration;
            ctx.capture = shadowSet.shadowCapture;
            ctx.captureVersion = ctx.capture != null ? ctx.capture.version : 0;
            if (ctx.capture != null) ctx.capture.stats.pending = true;
            stats.lastSeenFrame = _renderCycleCounter;
            stats.pending = true;
            _perLightShadowStats[key] = stats;
            cmd.RequestAsyncReadback(shadowSet.IndirectArgsBuffer, ctx.onArgs);
            cmd.RequestAsyncReadback(shadowSet.VisibleChunkCountBuffer, ctx.onChunkCount);
        }
#endif

        #region Profiler Markers

        static readonly ProfilerMarker s_MarkerShadowCullPrepare = new ProfilerMarker("BRGIR.ShadowCullPrepare");
        static readonly ProfilerMarker s_MarkerWriteChunk = new ProfilerMarker("BRGIR.WriteChunk");
        static readonly ProfilerMarker s_MarkerFreeChunk = new ProfilerMarker("BRGIR.FreeChunk");
        static readonly ProfilerMarker s_MarkerResizePoolBuffer = new ProfilerMarker("BRGIR.ResizePoolBuffer");
        static readonly ProfilerMarker s_MarkerGPUFenceStall = new ProfilerMarker("BRGIR.GPUFenceStall");
        static readonly ProfilerMarker s_MarkerOcclusionCulling = new ProfilerMarker("BRGIR.OcclusionCulling");
        static readonly ProfilerMarker s_MarkerPreRender = new ProfilerMarker("BRGIR.PreRender");
        static readonly ProfilerMarker s_MarkerSystemUpdate = new ProfilerMarker("BRGIR.SystemUpdate");
        static readonly ProfilerMarker s_MarkerFlushStagedUploads = new ProfilerMarker("BRGIR.FlushStagedUploads");
        static readonly ProfilerMarker s_MarkerCreateBatches = new ProfilerMarker("BRGIR.CreateBatches");
        static readonly ProfilerMarker s_MarkerAllocateChunk = new ProfilerMarker("BRGIR.AllocateChunk");
        static readonly ProfilerMarker s_MarkerAllocatePools = new ProfilerMarker("BRGIR.AllocatePools");
        static readonly ProfilerMarker s_MarkerResizeChunkCapacity = new ProfilerMarker("BRGIR.ResizeChunkCapacity");
        static readonly ProfilerMarker s_MarkerAddInstance = new ProfilerMarker("BRGIR.AddInstance");
        static readonly ProfilerMarker s_MarkerAddInstances = new ProfilerMarker("BRGIR.AddInstances");
        static readonly ProfilerMarker s_MarkerRemoveInstance = new ProfilerMarker("BRGIR.RemoveInstance");

        // upload pipeline
        static readonly ProfilerMarker s_MarkerCommitDeferredWrites = new ProfilerMarker("BRGIR.CommitDeferredWrites");
        static readonly ProfilerMarker s_MarkerFlushInstanceUploads = new ProfilerMarker("BRGIR.FlushInstanceUploads");
        static readonly ProfilerMarker s_MarkerFlushPatches = new ProfilerMarker("BRGIR.FlushPatches");
        static readonly ProfilerMarker s_MarkerFlushPoolRefs = new ProfilerMarker("BRGIR.FlushPoolRefs");
        static readonly ProfilerMarker s_MarkerFlushChunkMetadata = new ProfilerMarker("BRGIR.FlushChunkMetadata");
        static readonly ProfilerMarker s_MarkerGPUComputeMatrices = new ProfilerMarker("BRGIR.GPUComputeMatrices");
        static readonly ProfilerMarker s_MarkerStagePatch = new ProfilerMarker("BRGIR.StagePatch");
#if UNITY_EDITOR
        static readonly ProfilerMarker s_MarkerFlushColors = new ProfilerMarker("BRGIR.FlushColors");
        static readonly ProfilerMarker s_MarkerFlushSigOverrides = new ProfilerMarker("BRGIR.FlushSigOverrides");
        static readonly ProfilerMarker s_MarkerSetDataPatches = new ProfilerMarker("BRGIR.SetDataPatches");
        static readonly ProfilerMarker s_MarkerSetDataColors = new ProfilerMarker("BRGIR.SetDataColors");
        static readonly ProfilerMarker s_MarkerSetDataInstances = new ProfilerMarker("BRGIR.SetDataInstances");
        static readonly ProfilerMarker s_MarkerSetDataBatchCmds = new ProfilerMarker("BRGIR.SetDataBatchCmds");
        static readonly ProfilerMarker s_MarkerSetDataSettleIdx = new ProfilerMarker("BRGIR.SetDataSettleIdx");
        static readonly ProfilerMarker s_MarkerBeginContext = new ProfilerMarker("BRGIR.BeginContext");
        static readonly ProfilerMarker s_MarkerBeginCamera = new ProfilerMarker("BRGIR.BeginCamera");
        static readonly ProfilerMarker s_MarkerTrackedTransforms = new ProfilerMarker("BRGIR.TrackedTransforms");
        static readonly ProfilerMarker s_MarkerProtoCrossfade = new ProfilerMarker("BRGIR.ProtoCrossfade");
        static readonly ProfilerMarker s_MarkerCompaction = new ProfilerMarker("BRGIR.Compaction");
        static readonly ProfilerMarker s_MarkerUpdateSpeedTree = new ProfilerMarker("BRGIR.UpdateSpeedTree");
        static readonly ProfilerMarker s_MarkerHZBBuildRecord = new ProfilerMarker("BRGIR.HZBBuildRecord");
        static readonly ProfilerMarker s_MarkerReadbackTotals = new ProfilerMarker("BRGIR.ReadbackTotals");
        // batch flush
        static readonly ProfilerMarker s_MarkerIncFlush = new ProfilerMarker("BRGIR.IncFlush");
        static readonly ProfilerMarker s_MarkerCachePrototypeBounds = new ProfilerMarker("BRGIR.CachePrototypeBounds");
        static readonly ProfilerMarker s_MarkerUpdateGPUSignatureBuffer = new ProfilerMarker("BRGIR.UpdateGPUSignatureBuffer");
        static readonly ProfilerMarker s_MarkerFlushDirtyState = new ProfilerMarker("BRGIR.FlushDirtyState");
#endif

        #endregion

        #region Debug Counters

        private int _totalInstanceCount;

        private int _statTotalFadeStates;

        #endregion

        #region Stat Properties

        public int StatInstances { get; private set; }
        public int StatChunksUsed { get; private set; }
        public int StatChunksFree { get; private set; }
        public int StatPoolsUsed { get; private set; }
        public int StatPoolsFree { get; private set; }
        public int StatPoolSize { get; private set; }
        public float StatUtilization { get; private set; }
        public int StatOcclusionPass { get; private set; }
        public int StatOcclusionFail { get; private set; }
        public int StatCameraPoolActive { get; private set; }
        public int StatCameraPoolTotal { get; private set; }
        public int StatShadowPoolActive { get; private set; }
        public int StatShadowPoolTotal { get; private set; }
        public int StatFadeStateViews { get; private set; }
        public int StatCameraDrawCommands => ActiveCameraCommandCount;
        public int StatShadowDrawCommands => ActiveShadowCommandCount;
        public int StatChunkHighWaterMark => _chunkHighWaterMark;
        public int StatWastedSlots => _chunkSystemInitialized ? (_allocatedPoolCount * kPoolSize - _totalInstanceCount) : 0;
        public int StatBatchCount => _batchSlotHWM - (_freeBatchSlots?.Count ?? 0);
        public int StatCameraBuckets => _bucketCount;
        public int StatShadowBuckets => _shadowBucketCount;
        public bool StatAnyAnimatedCrossfade => _anyPrototypeUsesAnimatedCrossfade;
        private int _statAnimatedProtoCount;
        public int StatAnimatedProtoCount => _statAnimatedProtoCount;
        public int StatTotalFadeStates => _statTotalFadeStates;
        public float StatLodFadeDuration => Config.defaultAnimatedCrossfadeDuration;
        public bool StatSkipIntermediateLODs => Config.skipIntermediateLODs;
        public bool StatDebugDisableCPUChunkCulling => Config.debugDisableCPUChunkCulling;
        public bool StatDebugDisableCulling => Config.debugDisableCulling;
        public bool StatDebugDisableRendering => Config.debugDisableRendering;
        public int StatRegisteredMeshes => _registeredMeshes?.Count ?? 0;
        public int StatRegisteredMaterials => _registeredMaterials?.Count ?? 0;

        public IReadOnlyCollection<RegisteredMesh> RegisteredMeshes => _registeredMeshes.Values;
        public IReadOnlyCollection<RegisteredMaterial> RegisteredMaterials => _registeredMaterials.Values;

#if UNITY_EDITOR
        public int DebugCameraDrawRangeCount => _cameraDrawRangeCount;
        public int DebugShadowDrawRangeCount => _shadowDrawRangeCount;

        public string DebugDescribeDrawRange(bool isShadow, int index)
        {
            var ranges = isShadow ? _shdRanges : _camRanges;
            int rangeCount = isShadow ? _shdRangeCount : _camRangeCount;
            if (ranges == null || index < 0 || index >= rangeCount) return "(invalid)";
            var r = ranges[index];
            return $"cmds[{r.begin}..{r.begin + r.count - 1}] " +
                   $"layer={r.layer} mask=0x{r.renderingLayerMask:X} motion={r.motionMode} shadow={r.shadowCastingMode}";
        }

        public void DebugGetDrawRangeSpan(bool isShadow, int index, out int begin, out int count)
        {
            var ranges = isShadow ? _shdRanges : _camRanges;
            int rangeCount = isShadow ? _shdRangeCount : _camRangeCount;
            if (ranges == null || index < 0 || index >= rangeCount) { begin = 0; count = 0; return; }
            begin = ranges[index].begin;
            count = ranges[index].count;
        }

        public string DebugDescribeDrawCommand(bool isShadow, int index)
        {
            var cmd2proto = isShadow ? _shdCmd2Proto : _camCmd2Proto;
            int cmdCount = isShadow ? _shdCmdCount : _camCmdCount;
            if (cmd2proto == null || index < 0 || index >= cmdCount) return "(invalid)";
            int protoIdx = cmd2proto[index];
            if (protoIdx < 0 || protoIdx >= _renderSignatures.Count) return "(invalid proto)";
            var proto = _renderSignatures[protoIdx];
            if (proto == null) return "(null proto)";
            string meshName = proto.asset?.mesh?.name ?? "?";
            return $"proto={protoIdx} mesh={meshName}";
        }
#endif

        #endregion

        #region Stat Update

        private void UpdateStats()
        {
            if (!_chunkSystemInitialized)
            {
                StatInstances = 0;
                StatChunksUsed = 0;
                StatChunksFree = 0;
                StatPoolsUsed = 0;
                StatPoolsFree = 0;
                StatPoolSize = 0;
                StatUtilization = 0f;
                StatOcclusionPass = 0;
                StatOcclusionFail = 0;
                StatCameraPoolActive = 0;
                StatCameraPoolTotal = 0;
                StatShadowPoolActive = 0;
                StatShadowPoolTotal = 0;
                StatFadeStateViews = 0;
                _statTotalFadeStates = 0;
                return;
            }

            StatInstances = _totalInstanceCount;
            StatChunksUsed = _allocatedCount;
            StatChunksFree = _freeChunkSlots.IsCreated ? _freeChunkSlots.Count : 0;
            StatPoolsUsed = _allocatedPoolCount;

            // free pools
            StatPoolsFree = _freePools.IsCreated ? _freePools.Length : 0;
            StatPoolSize = kPoolSize;

            // utilization
            int allocatedSlots = _allocatedPoolCount * kPoolSize;
            StatUtilization = allocatedSlots > 0
                ? (float)_totalInstanceCount / allocatedSlots * 100f
                : 0f;

            // view stats
            StatCameraPoolActive = _lastCameraPoolActive;
            StatCameraPoolTotal = _cameraBufferPool.Count;
            StatShadowPoolActive = _lastShadowPoolActive;
            StatShadowPoolTotal = _shadowBufferPool.Count;
            StatFadeStateViews = _viewFadeStates.Count;
            _statTotalFadeStates = _trackedTotalFadeStates;

#if UNITY_EDITOR
            if (Config.recordAllocations && Application.isPlaying && (_allocatedCount > 0 || _allocatedPoolCount > 0 || _totalInstanceCount > 0))
                Config.RecordHighWaterMarks(_allocatedCount, _allocatedPoolCount, _totalInstanceCount);
#endif
        }

        #endregion

        #region Diagnostics

        public struct MemoryBreakdown
        {
            public long PrototypeData;
            public long InstanceData;
            public long MatrixData;
            public long ChunkData;
            public long PoolRefData;
            public long CameraViewBuffers;
            public long RetestScratchAllocated;
            public long RetestScratchActive;
            public int RetestPeakInvocations;
            public long ShadowViewBuffers;
            public long FadeStateBuffers;
            public long BucketMapping;
            public long StagingBuffers;
            public long Total;
        }

        public int GetPrototypeInstanceCount(int prototypeIndex)
        {
            if (!_protoInstanceCounts.IsCreated || prototypeIndex < 0 || prototypeIndex >= _protoInstanceCounts.Length) return 0;
            return _protoInstanceCounts[prototypeIndex];
        }

        // hwm instance count
        public int GetPrototypeInstanceCountHWM(int prototypeIndex)
        {
            if (!_protoInstanceCountHWM.IsCreated || prototypeIndex < 0 || prototypeIndex >= _protoInstanceCountHWM.Length) return 0;
            return _protoInstanceCountHWM[prototypeIndex];
        }

        private static long SumPoolBufferSizes(List<CullingBufferSet> pool)
        {
            if (pool == null) return 0;
            long total = 0;
            foreach (var set in pool)
            {
                total += GetBufferSizeStatic(set.DrawBucketBuffer);
                total += GetBufferSizeStatic(set.VisibilityBuffer);
                total += GetBufferSizeStatic(set.IndirectArgsBuffer);
                total += GetBufferSizeStatic(set.VisibleChunksBuffer);
                total += GetBufferSizeStatic(set.VisibleChunkCountBuffer);
                total += GetBufferSizeStatic(set.RetestRejectedInstances);
                total += GetBufferSizeStatic(set.RetestDrawnInstances);
                total += GetBufferSizeStatic(set.RetestRejectedChunks);
            }
            return total;
        }

        private static long GetBufferSizeStatic(GraphicsBuffer buffer) =>
            buffer != null ? (long)buffer.count * buffer.stride : 0;

        private static long SumBufferSetSize(CullingBufferSet set) =>
            GetBufferSizeStatic(set.DrawBucketBuffer) + GetBufferSizeStatic(set.VisibilityBuffer) +
            GetBufferSizeStatic(set.IndirectArgsBuffer) + GetBufferSizeStatic(set.VisibleChunksBuffer) +
            GetBufferSizeStatic(set.VisibleChunkCountBuffer) + GetBufferSizeStatic(set.RetestRejectedInstances) +
            GetBufferSizeStatic(set.RetestDrawnInstances) + GetBufferSizeStatic(set.RetestRejectedChunks);

        private static long SumRetestBufferSize(CullingBufferSet set) => set == null ? 0 :
            GetBufferSizeStatic(set.RetestRejectedInstances) + GetBufferSizeStatic(set.RetestDrawnInstances) +
            GetBufferSizeStatic(set.RetestRejectedChunks);

        public MemoryBreakdown GetMemoryBreakdown()
        {
            var breakdown = new MemoryBreakdown();
            if (!_initialized) return breakdown;

            long GetBufferSize(GraphicsBuffer buffer) => buffer != null ? (long)buffer.count * buffer.stride : 0;

            breakdown.PrototypeData = GetBufferSize(_gpuSignatureBuffer);

            breakdown.InstanceData = GetBufferSize(_instanceBuffer) + GetBufferSize(_instanceRotScaleBuffer);
            breakdown.MatrixData = GetBufferSize(_matrixBuffer);
            breakdown.ChunkData = GetBufferSize(_chunkBuffer);
            breakdown.PoolRefData = GetBufferSize(_poolRefBuffer);

            breakdown.CameraViewBuffers = SumPoolBufferSizes(_cameraBufferPool);
            breakdown.ShadowViewBuffers = SumPoolBufferSizes(_shadowBufferPool);
            foreach (var set in _cameraBufferPool)
                breakdown.RetestScratchAllocated += SumRetestBufferSize(set);
            foreach (var context in _nativeRetestContexts.Values)
                breakdown.RetestScratchActive += SumRetestBufferSize(context.splits[0].viewSet);
            breakdown.RetestPeakInvocations = _peakNativeRetestInvocations;
#if UNITY_EDITOR
            if (_sceneViewCameraBufferSet != null)
            {
                breakdown.CameraViewBuffers += SumBufferSetSize(_sceneViewCameraBufferSet);
                breakdown.RetestScratchAllocated += SumRetestBufferSize(_sceneViewCameraBufferSet);
            }
            foreach (var set in _sceneViewShadowBufferSets)
                breakdown.ShadowViewBuffers += SumBufferSetSize(set);
#endif

            if (_viewFadeStates != null)
            {
                foreach (var kvp in _viewFadeStates)
                    breakdown.FadeStateBuffers += GetBufferSize(kvp.Value.FadeStateBuffer);
            }

            breakdown.BucketMapping = GetBufferSize(_argsToBucketBuffer) + GetBufferSize(_shadowArgsToBucketBuffer);

            breakdown.PrototypeData += GetBufferSize(_protoCrossfadeBuffer);

            breakdown.StagingBuffers = GetBufferSize(_stagingInstanceBuffer) + GetBufferSize(_trsPatchStagingBuffer);

            breakdown.Total = breakdown.PrototypeData + breakdown.InstanceData + breakdown.MatrixData +
                             breakdown.ChunkData + breakdown.PoolRefData + breakdown.CameraViewBuffers +
                             breakdown.ShadowViewBuffers +
                             breakdown.FadeStateBuffers + breakdown.BucketMapping + breakdown.StagingBuffers;

            return breakdown;
        }

        // per-entry view buffer info for editor display
        public struct ViewBufferEntry
        {
            public string label;
            public long bytes;
        }

        public void GetFadeStateEntries(List<ViewBufferEntry> results)
        {
            results.Clear();
            if (_viewFadeStates == null) return;
            foreach (var kvp in _viewFadeStates)
            {
                long bytes = GetBufferSizeStatic(kvp.Value.FadeStateBuffer);
                string label = $"View {kvp.Key}";
#if UNITY_EDITOR
                if (kvp.Value.isPersistent) label += " (scene view)";
#endif
                results.Add(new ViewBufferEntry { label = label, bytes = bytes });
            }
        }

        public void GetCameraBufferEntries(List<ViewBufferEntry> results)
        {
            results.Clear();
            if (_cameraBufferPool == null) return;
            for (int i = 0; i < _cameraBufferPool.Count; i++)
            {
                var set = _cameraBufferPool[i];
                long bytes = SumBufferSetSize(set);
                string label = i < _lastCameraPoolActive ? $"Camera [{i}] (active)" : $"Camera [{i}] (idle)";
                results.Add(new ViewBufferEntry { label = label, bytes = bytes });
            }
#if UNITY_EDITOR
            if (_sceneViewCameraBufferSet != null)
                results.Add(new ViewBufferEntry { label = "Scene view (persistent)", bytes = SumBufferSetSize(_sceneViewCameraBufferSet) });
#endif
        }

        public void GetShadowBufferEntries(List<ViewBufferEntry> results)
        {
            results.Clear();
            if (_shadowBufferPool == null) return;
            for (int i = 0; i < _shadowBufferPool.Count; i++)
            {
                var set = _shadowBufferPool[i];
                long bytes = SumBufferSetSize(set);
                string label = i < _lastShadowPoolActive ? $"Shadow [{i}] (active)" : $"Shadow [{i}] (idle)";
                results.Add(new ViewBufferEntry { label = label, bytes = bytes });
            }
#if UNITY_EDITOR
            for (int i = 0; i < _sceneViewShadowCount; i++)
            {
                if (i < _sceneViewShadowBufferSets.Count)
                    results.Add(new ViewBufferEntry { label = $"Scene shadow [{i}] (persistent)", bytes = SumBufferSetSize(_sceneViewShadowBufferSets[i]) });
            }
#endif
        }

        #endregion

#if UNITY_EDITOR
        #region Bounding Sphere Overlay

        private static readonly int _ID_DebugSphereList = Shader.PropertyToID("_DebugSphereList");
        private static readonly int _ID_DebugSphereArgs = Shader.PropertyToID("_DebugSphereArgs");
        private static readonly int _ID_DebugBucketLod = Shader.PropertyToID("_DebugBucketLod");
        private static readonly int _ID_DebugSphereIndexCount = Shader.PropertyToID("_DebugSphereIndexCount");
        private static readonly int _ID_DebugSphereMaxCount = Shader.PropertyToID("_DebugSphereMaxCount");
        private static readonly int _ID_DebugBucketCount = Shader.PropertyToID("_DebugBucketCount");
        private static readonly int _ID_DebugMatrices = Shader.PropertyToID("_DebugMatrices");
        private static readonly int _ID_DebugBoxArgs = Shader.PropertyToID("_DebugBoxArgs");
        private static readonly int _ID_DebugBoxIndexCount = Shader.PropertyToID("_DebugBoxIndexCount");
        private static readonly int _ID_DebugBoundsShape = Shader.PropertyToID("_DebugBoundsShape");

        private ComputeShader _debugSphereCompute;
        private int _clearDebugArgsKernel = -1;
        private int _buildDebugListKernel = -1;
        private Mesh _debugSphereMesh;
        private Mesh _debugBoxMesh;
        private Material _debugSphereMaterial;
        private MaterialPropertyBlock _debugSphereMPB;
        private MaterialPropertyBlock _debugBoxMPB;
        private GraphicsBuffer _debugSphereList;
        private GraphicsBuffer _debugSphereArgs;
        private GraphicsBuffer _debugBoxArgs;
        private GraphicsBuffer _debugBucketLodBuffer;
        private int _debugSphereListCapacity;
        private bool _prevDebugDrawSpheres;

        // sweep debug view: directional receiver spheres as wire circles, passing chunks as wire boxes,
        // perspective light range as circles + light-to-closest-point lines (red = out of range = bug)
        internal Vector4[] _debugSweepSpheres = new Vector4[kMaxCascades];
        internal int _debugSweepSphereCount;
        internal Bounds[] _debugSweepChunks = new Bounds[64];
        internal int _debugSweepChunkCount;
        internal Vector3 _debugSweepLightPos;
        internal float _debugSweepLightRange;

        private void DrawReceiverSphereDebug()
        {
            if (!Config.debugDrawReceiverSpheres) return;
            for (int i = 0; i < _debugSweepSphereCount; i++)
            {
                var s = _debugSweepSpheres[i];
                var center = new Vector3(s.x, s.y, s.z);
                DrawDebugCircle(center, s.w, Vector3.up, Color.cyan);
                DrawDebugCircle(center, s.w, Vector3.right, Color.cyan);
                DrawDebugCircle(center, s.w, Vector3.forward, Color.cyan);
            }

            for (int i = 0; i < _debugSweepChunkCount; i++)
                DrawDebugBox(_debugSweepChunks[i], Color.magenta);

            if (_debugSweepLightRange > 0f)
            {
                DrawDebugCircle(_debugSweepLightPos, _debugSweepLightRange, Vector3.up, Color.yellow);
                DrawDebugCircle(_debugSweepLightPos, _debugSweepLightRange, Vector3.right, Color.yellow);
                DrawDebugCircle(_debugSweepLightPos, _debugSweepLightRange, Vector3.forward, Color.yellow);

                for (int i = 0; i < _debugSweepChunkCount; i++)
                {
                    Vector3 closest = _debugSweepChunks[i].ClosestPoint(_debugSweepLightPos);
                    float dist = (closest - _debugSweepLightPos).magnitude;
                    bool inRange = dist <= _debugSweepLightRange * 1.001f;
                    Debug.DrawLine(_debugSweepLightPos, closest, inRange ? Color.green : Color.red);
                }
            }
        }

        private static void DrawDebugBox(Bounds b, Color color)
        {
            Vector3 mn = b.min, mx = b.max;
            var c = new Vector3[8]
            {
                new(mn.x, mn.y, mn.z), new(mx.x, mn.y, mn.z), new(mx.x, mn.y, mx.z), new(mn.x, mn.y, mx.z),
                new(mn.x, mx.y, mn.z), new(mx.x, mx.y, mn.z), new(mx.x, mx.y, mx.z), new(mn.x, mx.y, mx.z),
            };
            for (int i = 0; i < 4; i++)
            {
                Debug.DrawLine(c[i], c[(i + 1) & 3], color);
                Debug.DrawLine(c[4 + i], c[4 + ((i + 1) & 3)], color);
                Debug.DrawLine(c[i], c[4 + i], color);
            }
        }

        private static void DrawDebugCircle(Vector3 center, float radius, Vector3 axis, Color color)
        {
            Vector3 t = Vector3.Cross(axis, Vector3.up);
            if (t.sqrMagnitude < 1e-4f) t = Vector3.Cross(axis, Vector3.right);
            t.Normalize();
            Vector3 b = Vector3.Cross(axis, t);
            const int segments = 48;
            Vector3 prev = center + t * radius;
            for (int i = 1; i <= segments; i++)
            {
                float a = i * (2f * Mathf.PI / segments);
                Vector3 p = center + (t * Mathf.Cos(a) + b * Mathf.Sin(a)) * radius;
                Debug.DrawLine(prev, p, color);
                prev = p;
            }
        }

        // called once per frame from SystemUpdate; submits the overlay draw for this frame
        private void PrepareDebugSpheres()
        {
            bool drawSpheres = Config.debugDrawBoundingSpheres;
            bool drawBoxes = Config.debugDrawBoundingBoxes;
            bool enabled = drawSpheres || drawBoxes;
            // _camBucketLod is filled in EmitCameraCommands only while enabled; force a rebuild on enable
            if (enabled && !_prevDebugDrawSpheres) MarkBatchesDirtyForFullRebuild();
            _prevDebugDrawSpheres = enabled;

            if (!enabled || !_chunkSystemInitialized
                || _instanceBuffer == null || _gpuSignatureBuffer == null)
                return;
            if (!EnsureDebugSphereResources()) return;

            if (_camBucketLod != null && _bucketCount > 0)
                _debugBucketLodBuffer.SetData(_camBucketLod, 0, 0, math.min(_bucketCount, _camBucketLod.Length));

            BindDebugBoundsMPB(_debugSphereMPB, 0f);
            BindDebugBoundsMPB(_debugBoxMPB, 1f);

            var rp = new RenderParams(_debugSphereMaterial)
            {
                worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e7f),
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = false,
            };
            //this is just for debugging instance bounds
            if (drawSpheres)
            {
                rp.matProps = _debugSphereMPB;
                Graphics.RenderMeshIndirect(rp, _debugSphereMesh, _debugSphereArgs, 1);
            }
            if (drawBoxes)
            {
                rp.matProps = _debugBoxMPB;
                Graphics.RenderMeshIndirect(rp, _debugBoxMesh, _debugBoxArgs, 1);
            }
        }

        private void BindDebugBoundsMPB(MaterialPropertyBlock mpb, float shape)
        {
            mpb.SetBuffer(_ID_DebugSphereList, _debugSphereList);
            mpb.SetBuffer(_ID_Instances, _instanceBuffer);
            mpb.SetBuffer(_ID_Signatures, _gpuSignatureBuffer);
            if (_matrixBuffer != null) mpb.SetBuffer(_ID_DebugMatrices, _matrixBuffer);
            mpb.SetFloat(_ID_DebugBoundsShape, shape);
        }

        // appended to the camera cull command buffer; compacts the visible set after culling
        private void DispatchDebugSphereCompaction(CommandBuffer cmd, CullingBufferSet viewSet)
        {
            if (!Config.debugDrawBoundingSpheres && !Config.debugDrawBoundingBoxes) return;
            if (_debugSphereCompute == null || _debugSphereList == null || _debugSphereArgs == null
                || _debugBoxArgs == null || _debugBucketLodBuffer == null
                || _debugSphereMesh == null || _debugBoxMesh == null)
                return;
            if (_clearDebugArgsKernel < 0 || _buildDebugListKernel < 0) return;
            if (viewSet?.DrawBucketBuffer == null || viewSet.VisibilityBuffer == null) return;

            var cs = _debugSphereCompute;
            cmd.SetComputeIntParam(cs, _ID_DebugSphereIndexCount, (int)_debugSphereMesh.GetIndexCount(0));
            cmd.SetComputeIntParam(cs, _ID_DebugBoxIndexCount, (int)_debugBoxMesh.GetIndexCount(0));
            cmd.SetComputeBufferParam(cs, _clearDebugArgsKernel, _ID_DebugSphereArgs, _debugSphereArgs);
            cmd.SetComputeBufferParam(cs, _clearDebugArgsKernel, _ID_DebugBoxArgs, _debugBoxArgs);
            cmd.DispatchCompute(cs, _clearDebugArgsKernel, 1, 1, 1);

            cmd.SetComputeIntParam(cs, _ID_DebugSphereMaxCount, _debugSphereListCapacity);
            cmd.SetComputeIntParam(cs, _ID_DebugBucketCount, _bucketCount);
            cmd.SetComputeBufferParam(cs, _buildDebugListKernel, _ID_DrawBuckets, viewSet.DrawBucketBuffer);
            cmd.SetComputeBufferParam(cs, _buildDebugListKernel, _ID_VisibilityBuffer, viewSet.VisibilityBuffer);
            cmd.SetComputeBufferParam(cs, _buildDebugListKernel, _ID_DebugBucketLod, _debugBucketLodBuffer);
            cmd.SetComputeBufferParam(cs, _buildDebugListKernel, _ID_DebugSphereList, _debugSphereList);
            cmd.SetComputeBufferParam(cs, _buildDebugListKernel, _ID_DebugSphereArgs, _debugSphereArgs);
            cmd.SetComputeBufferParam(cs, _buildDebugListKernel, _ID_DebugBoxArgs, _debugBoxArgs);
            cmd.DispatchCompute(cs, _buildDebugListKernel, math.max(1, _bucketCount), 1, 1);
        }

        private bool EnsureDebugSphereResources()
        {
            if (_debugSphereCompute == null)
            {
                _debugSphereCompute = LoadDebugSphereCompute();
                _clearDebugArgsKernel = -1;
                _buildDebugListKernel = -1;
            }
            if (_debugSphereCompute == null) return false;

            if (_debugSphereMaterial == null)
            {
                var shader = Shader.Find("Hidden/BRG/DebugBoundingSphere");
                if (shader == null) return false;
                _debugSphereMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
#if HDRP_INSTALLED
                _debugSphereMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                _debugSphereMaterial.renderQueue = (int)RenderQueue.Transparent;
#endif
            }
            if (_debugSphereMesh == null) _debugSphereMesh = BuildDebugIcosphere();
            if (_debugBoxMesh == null) _debugBoxMesh = BuildDebugCube();
            _debugSphereMPB ??= new MaterialPropertyBlock();
            _debugBoxMPB ??= new MaterialPropertyBlock();
            if (_clearDebugArgsKernel < 0) _clearDebugArgsKernel = _debugSphereCompute.FindKernel("ClearDebugSphereArgs");
            if (_buildDebugListKernel < 0) _buildDebugListKernel = _debugSphereCompute.FindKernel("BuildDebugSphereList");

            int cap = math.max(1, _maxVisibleInstances);
            if (_debugSphereList == null || _debugSphereListCapacity < cap)
            {
                _debugSphereList?.Dispose();
                _debugSphereList = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, sizeof(uint));
                _debugSphereListCapacity = cap;
            }
            if (_debugSphereArgs == null)
            {
                _debugSphereArgs = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.IndirectArguments, 1, 5 * sizeof(uint));
                _debugSphereArgs.SetData(new uint[] { _debugSphereMesh.GetIndexCount(0), 0, 0, 0, 0 });
            }
            if (_debugBoxArgs == null)
            {
                _debugBoxArgs = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured | GraphicsBuffer.Target.IndirectArguments, 1, 5 * sizeof(uint));
                _debugBoxArgs.SetData(new uint[] { _debugBoxMesh.GetIndexCount(0), 0, 0, 0, 0 });
            }
            int bucketCap = math.max(1, _bucketCount);
            if (_debugBucketLodBuffer == null || _debugBucketLodBuffer.count < bucketCap)
            {
                _debugBucketLodBuffer?.Dispose();
                _debugBucketLodBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, bucketCap, sizeof(uint));
            }
            return true;
        }

        private static ComputeShader LoadDebugSphereCompute()
        {
            foreach (var guid in UnityEditor.AssetDatabase.FindAssets("BRGDebugBoundingSphere t:ComputeShader"))
            {
                var path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
                var cs = UnityEditor.AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
                if (cs != null && cs.name == "BRGDebugBoundingSphere") return cs;
            }
            return null;
        }

        private void CleanupDebugSpheres()
        {
            _debugSphereList?.Dispose(); _debugSphereList = null;
            _debugSphereArgs?.Dispose(); _debugSphereArgs = null;
            _debugBoxArgs?.Dispose(); _debugBoxArgs = null;
            _debugBucketLodBuffer?.Dispose(); _debugBucketLodBuffer = null;
            _debugSphereListCapacity = 0;
            _prevDebugDrawSpheres = false;
            _clearDebugArgsKernel = -1;
            _buildDebugListKernel = -1;
            _debugSphereCompute = null;
            if (_debugSphereMaterial != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_debugSphereMaterial);
                else UnityEngine.Object.DestroyImmediate(_debugSphereMaterial);
                _debugSphereMaterial = null;
            }
            if (_debugSphereMesh != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_debugSphereMesh);
                else UnityEngine.Object.DestroyImmediate(_debugSphereMesh);
                _debugSphereMesh = null;
            }
            if (_debugBoxMesh != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_debugBoxMesh);
                else UnityEngine.Object.DestroyImmediate(_debugBoxMesh);
                _debugBoxMesh = null;
            }
        }

        // unit cube spanning [-1,1], flat-shaded so each face gets its own normals
        private static Mesh BuildDebugCube()
        {
            var verts = new Vector3[24];
            var norms = new Vector3[24];
            var tris = new int[36];
            var axes = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            for (int f = 0; f < 6; f++)
            {
                Vector3 n = axes[f];
                Vector3 u = new Vector3(n.y, n.z, n.x);
                Vector3 v = Vector3.Cross(n, u);
                int b = f * 4;
                verts[b + 0] = n - u - v; verts[b + 1] = n + u - v;
                verts[b + 2] = n + u + v; verts[b + 3] = n - u + v;
                for (int k = 0; k < 4; k++) norms[b + k] = n;
                int t = f * 6;
                tris[t + 0] = b; tris[t + 1] = b + 1; tris[t + 2] = b + 2;
                tris[t + 3] = b; tris[t + 4] = b + 2; tris[t + 5] = b + 3;
            }
            var mesh = new Mesh { name = "BRGDebugCube", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private const int kDebugSphereSubdivisions = 2;

        // unit icosphere subdivided kDebugSphereSubdivisions times; normals = positions
        private static Mesh BuildDebugIcosphere()
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var verts = new List<Vector3>
            {
                new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
                new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
                new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1),
            };
            for (int i = 0; i < verts.Count; i++) verts[i] = verts[i].normalized;
            var tris = new List<int>
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
                1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
                4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1,
            };
            var mid = new Dictionary<long, int>();
            int Mid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (mid.TryGetValue(key, out var m)) return m;
                m = verts.Count;
                verts.Add(((verts[a] + verts[b]) * 0.5f).normalized);
                mid[key] = m;
                return m;
            }
            for (int s = 0; s < kDebugSphereSubdivisions; s++)
            {
                mid.Clear();
                var next = new List<int>(tris.Count * 4);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    next.Add(a); next.Add(ab); next.Add(ca);
                    next.Add(b); next.Add(bc); next.Add(ab);
                    next.Add(c); next.Add(ca); next.Add(bc);
                    next.Add(ab); next.Add(bc); next.Add(ca);
                }
                tris = next;
            }
            var mesh = new Mesh { name = "BRGDebugIcosphere", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.SetNormals(verts);
            mesh.RecalculateBounds();
            return mesh;
        }

        #endregion

        #region Upload Validator

        // cpu mirror of gpu instance state, applied from the same command lists the
        // flush dispatches - a mismatch means the gpu upload pipeline diverged from
        // staged intent. verifies TRS fully, sigDensityPacked (sig bits always,
        // density bits until a patch makes them gpu-derived), per-instance color, and
        // pool refs.

        public enum DebugUploadOp : byte { None, Upload, Clear, TRSPatch, SigOverride, Color }

        private struct DebugSlotWrite
        {
            public uint cycle;
            public DebugUploadOp op;
        }

        private bool _uploadValidationEnabled;
        private NativeArray<GPUInstanceRotScaleData> _mirrorRotScale;
        private NativeArray<uint> _mirrorPacked;
        private NativeArray<byte> _mirrorDensityUnknown;
        private NativeArray<uint> _mirrorColor;
        private NativeArray<DebugSlotWrite> _mirrorLastWrite;
        private NativeArray<DebugSlotWrite> _mirrorPrevWrite;
        private NativeArray<uint> _mirrorApplyLast;
        private NativeArray<byte> _mirrorRaced;
        private uint _mirrorApplyStamp;
        private int _uploadValidationCounter;

        /// <summary>flush passes between automatic validations. 0 = manual only.</summary>
        public int DebugUploadValidationInterval { get; set; } = 30;
        public int StatUploadValidationMismatches { get; private set; }
        public int StatUploadValidationPasses { get; private set; }

        /// <summary>
        /// Editor-only GPU upload validation. While enabled, a CPU mirror tracks every
        /// upload/clear/patch/override/color command at dispatch time and is compared
        /// against a GPU readback every DebugUploadValidationInterval render cycles.
        /// </summary>
        public bool DebugUploadValidation
        {
            get => _uploadValidationEnabled;
            set
            {
                if (_uploadValidationEnabled == value) return;
                _uploadValidationEnabled = value;
                if (!value) DisposeUploadValidator();
            }
        }

        private void DisposeUploadValidator()
        {
            _mirrorRotScale.DisposeIfCreated();
            _mirrorPacked.DisposeIfCreated();
            _mirrorDensityUnknown.DisposeIfCreated();
            _mirrorColor.DisposeIfCreated();
            _mirrorLastWrite.DisposeIfCreated();
            _mirrorPrevWrite.DisposeIfCreated();
            _mirrorApplyLast.DisposeIfCreated();
            _mirrorRaced.DisposeIfCreated();
        }

        // allocate + seed from current gpu state so mid-session enabling starts clean
        private bool EnsureUploadValidator()
        {
            if (!_uploadValidationEnabled || !_chunkSystemInitialized || uploadShader == null) return false;
            int totalSlots = _poolCapacity * kPoolSize;
            if (_mirrorRotScale.IsCreated && _mirrorRotScale.Length == totalSlots) return true;

            DisposeUploadValidator();
            _mirrorRotScale = new NativeArray<GPUInstanceRotScaleData>(totalSlots, Allocator.Persistent);
            _mirrorPacked = new NativeArray<uint>(totalSlots, Allocator.Persistent);
            _mirrorDensityUnknown = new NativeArray<byte>(totalSlots, Allocator.Persistent);
            _mirrorColor = new NativeArray<uint>(totalSlots, Allocator.Persistent);
            _mirrorLastWrite = new NativeArray<DebugSlotWrite>(totalSlots, Allocator.Persistent);
            _mirrorPrevWrite = new NativeArray<DebugSlotWrite>(totalSlots, Allocator.Persistent);
            _mirrorApplyLast = new NativeArray<uint>(totalSlots, Allocator.Persistent);
            _mirrorRaced = new NativeArray<byte>(totalSlots, Allocator.Persistent);

            var rotReq = AsyncGPUReadback.Request(_instanceRotScaleBuffer);
            var instReq = AsyncGPUReadback.Request(_instanceBuffer);
            rotReq.WaitForCompletion();
            instReq.WaitForCompletion();
            if (rotReq.hasError || instReq.hasError)
            {
                Debug.LogError("[BRGUploadValidator] seed readback failed - validator disabled");
                _uploadValidationEnabled = false;
                DisposeUploadValidator();
                return false;
            }
            rotReq.GetData<GPUInstanceRotScaleData>().CopyTo(_mirrorRotScale);
            var inst = instReq.GetData<GPUInstanceData>();
            for (int i = 0; i < totalSlots; i++)
                _mirrorPacked[i] = inst[i].sigDensityPacked;
            if (_perInstanceColorEnabled && _matrixBuffer != null)
            {
                var colReq = AsyncGPUReadback.Request(_matrixBuffer, totalSlots * 4, _colorRegionByteOffset);
                colReq.WaitForCompletion();
                if (colReq.hasError)
                {
                    Debug.LogError("[BRGUploadValidator] seed readback failed - validator disabled");
                    _uploadValidationEnabled = false;
                    DisposeUploadValidator();
                    return false;
                }
                colReq.GetData<uint>().CopyTo(_mirrorColor);
            }
            return true;
        }

        // preserve mirror + ledger across pool buffer resizes
        private void DebugMirrorOnPoolResize(int newTotalSlots)
        {
            if (!_mirrorRotScale.IsCreated || _mirrorRotScale.Length == newTotalSlots) return;
            ResizeMirrorArray(ref _mirrorRotScale, newTotalSlots);
            ResizeMirrorArray(ref _mirrorPacked, newTotalSlots);
            ResizeMirrorArray(ref _mirrorDensityUnknown, newTotalSlots);
            ResizeMirrorArray(ref _mirrorColor, newTotalSlots);
            ResizeMirrorArray(ref _mirrorLastWrite, newTotalSlots);
            ResizeMirrorArray(ref _mirrorPrevWrite, newTotalSlots);
            ResizeMirrorArray(ref _mirrorApplyLast, newTotalSlots);
            ResizeMirrorArray(ref _mirrorRaced, newTotalSlots);
        }

        private static void ResizeMirrorArray<T>(ref NativeArray<T> arr, int newLen) where T : struct
        {
            var next = new NativeArray<T>(newLen, Allocator.Persistent);
            NativeArray<T>.Copy(arr, next, math.min(arr.Length, newLen));
            arr.Dispose();
            arr = next;
        }

        private void DebugMirrorRecordWrite(int slot, DebugUploadOp op)
        {
            _mirrorPrevWrite[slot] = _mirrorLastWrite[slot];
            _mirrorLastWrite[slot] = new DebugSlotWrite { cycle = _renderCycleCounter, op = op };
        }

        // duplicate slots within one scatter dispatch race on the gpu (unordered threads);
        // the mirror keeps list-order-last, so those slots are masked until rewritten
        private void DebugMirrorMarkScatterWrite(int slot)
        {
            if (_mirrorApplyLast[slot] == _mirrorApplyStamp)
            {
                _mirrorRaced[slot] = 1;
                return;
            }
            _mirrorApplyLast[slot] = _mirrorApplyStamp;
            _mirrorRaced[slot] = 0;
        }

        // apply hooks - called at the exact dispatch sites with the same command lists the gpu receives

        // walks the arena window the scatter kernel just dispatched. entries holding
        // kNoStagedSlot were cancelled and the GPU skipped them, so the mirror must too
        private void DebugMirrorApplyUploads(int arenaCount)
        {
            if (!EnsureUploadValidator()) return;
            int totalSlots = _poolCapacity * kPoolSize;

            for (int i = 0; i < arenaCount; i++)
            {
                uint dst = _stagingDstSlot[i];
                if (dst >= (uint)totalSlots) continue;

                int slot = (int)dst;
                var s = _stagingCpuArray[i];
                _mirrorRotScale[slot] = new GPUInstanceRotScaleData { rotation = s.rotation, scale = s.scale, position = s.position };
                _mirrorPacked[slot] = s.sigDensityPacked;
                _mirrorDensityUnknown[slot] = 0;
                _mirrorRaced[slot] = 0;
                DebugMirrorRecordWrite(slot, DebugUploadOp.Upload);
            }
        }

        private void DebugMirrorApplyClears(NativeList<StagedSlotSet> cmds)
        {
            if (!EnsureUploadValidator()) return;
            for (int c = 0; c < cmds.Length; c++)
            {
                var cmd = cmds[c];
                ulong mask = (uint)cmd.maskLo | ((ulong)(uint)cmd.maskHi << 32);
                int poolBase = cmd.poolIdx * kPoolSize;
                for (int i = 0; i < kPoolSize; i++)
                {
                    if (((mask >> i) & 1UL) == 0UL) continue;
                    int slot = poolBase + i;
                    if (slot >= _mirrorPacked.Length) continue;
                    _mirrorRotScale[slot] = default;
                    _mirrorPacked[slot] = 0xFFFFu;
                    _mirrorDensityUnknown[slot] = 0;
                    _mirrorRaced[slot] = 0;
                    DebugMirrorRecordWrite(slot, DebugUploadOp.Clear);
                }
            }
        }

        // ShiftAllInstances moves rs.position on the gpu, so the mirror has to move with it
        private void DebugMirrorApplyWorldShift(float3 offset)
        {
            if (!EnsureUploadValidator()) return;
            for (int slot = 0; slot < _mirrorRotScale.Length; slot++)
            {
                var rs = _mirrorRotScale[slot];
                rs.position += offset;
                _mirrorRotScale[slot] = rs;
            }
        }

        private void DebugMirrorApplyTRSPatches(NativeArray<GPUTRSPatchEntry> entries, int count)
        {
            if (!EnsureUploadValidator()) return;
            _mirrorApplyStamp++;
            for (int i = 0; i < count; i++)
            {
                var e = entries[i];
                int slot = (int)e.slotIndex;
                DebugMirrorMarkScatterWrite(slot);
                var rs = _mirrorRotScale[slot];
                if ((e.flags & 1u) != 0) rs.position = e.position;
                if ((e.flags & 2u) != 0) rs.rotation = e.rotation;
                if ((e.flags & 4u) != 0) rs.scale = e.scale;
                _mirrorRotScale[slot] = rs;
                // kernel repacks density from a position the cpu cannot reproduce bit-exactly
                _mirrorPacked[slot] &= 0xFFFFu;
                _mirrorDensityUnknown[slot] = 1;
                DebugMirrorRecordWrite(slot, DebugUploadOp.TRSPatch);
            }
        }

        private void DebugMirrorApplySigOverrides(int count)
        {
            if (!EnsureUploadValidator()) return;
            _mirrorApplyStamp++;
            for (int i = 0; i < count; i++)
            {
                var e = _sigOverrideStagingCpuArray[i];
                int slot = (int)e.slotIndex;
                DebugMirrorMarkScatterWrite(slot);
                uint sigBits = e.sigIdx < 0 ? 0xFFFFu : (uint)e.sigIdx & 0xFFFFu;
                _mirrorPacked[slot] = (_mirrorPacked[slot] & 0xFFFF0000u) | sigBits;
                DebugMirrorRecordWrite(slot, DebugUploadOp.SigOverride);
            }
        }

        private void DebugMirrorApplyColors(int count)
        {
            if (!EnsureUploadValidator()) return;
            _mirrorApplyStamp++;
            for (int i = 0; i < count; i++)
            {
                var e = _colorStagingCpuArray[i];
                int slot = (int)e.slotIndex;
                DebugMirrorMarkScatterWrite(slot);
                _mirrorColor[slot] = e.packedColor;
                DebugMirrorRecordWrite(slot, DebugUploadOp.Color);
            }
        }

        // matrix compute with PrevM init resets the color region for covered slots
        // mirrors the kPrevMInit colour reset over a destination-slot list, arena or carry
        private void DebugMirrorApplyMatrixInitColorReset(NativeArray<uint> dstSlots, int count)
        {
            if (!_perInstanceColorEnabled || !EnsureUploadValidator()) return;
            int totalSlots = _poolCapacity * kPoolSize;

            for (int i = 0; i < count; i++)
            {
                uint dst = dstSlots[i];
                if (dst < (uint)totalSlots) _mirrorColor[(int)dst] = 0u;
            }
        }

        /// <summary>Compare gpu buffers against the mirror. Logs mismatches with last-writer info.</summary>
        public void DebugValidateUploadsNow()
        {
            if (!EnsureUploadValidator()) return;

            int totalSlots = _poolCapacity * kPoolSize;
            var rotReq = AsyncGPUReadback.Request(_instanceRotScaleBuffer);
            var instReq = AsyncGPUReadback.Request(_instanceBuffer);
            var refReq = AsyncGPUReadback.Request(_poolRefBuffer);
            bool checkColor = _perInstanceColorEnabled && _matrixBuffer != null;
            AsyncGPUReadbackRequest colReq = default;
            if (checkColor)
                colReq = AsyncGPUReadback.Request(_matrixBuffer, totalSlots * 4, _colorRegionByteOffset);

            rotReq.WaitForCompletion();
            instReq.WaitForCompletion();
            refReq.WaitForCompletion();
            if (checkColor) colReq.WaitForCompletion();
            if (rotReq.hasError || instReq.hasError || refReq.hasError || (checkColor && colReq.hasError))
            {
                Debug.LogError("[BRGUploadValidator] gpu readback failed");
                return;
            }

            var gpuRot = rotReq.GetData<GPUInstanceRotScaleData>();
            var gpuInst = instReq.GetData<GPUInstanceData>();
            var gpuRefs = refReq.GetData<int>();
            NativeArray<uint> gpuColor = checkColor ? colReq.GetData<uint>() : default;

            int mismatches = 0;
            const int kMaxLogs = 10;

            for (int slot = 0; slot < totalSlots; slot++)
            {
                if (!_poolInUse[slot / kPoolSize]) continue;
                if (_mirrorRaced[slot] != 0) continue;

                var mr = _mirrorRotScale[slot];
                var gr = gpuRot[slot];
                if (math.any(math.asuint(mr.rotation) != math.asuint(gr.rotation))
                    || math.any(math.asuint(mr.scale) != math.asuint(gr.scale))
                    || math.any(math.asuint(mr.position) != math.asuint(gr.position)))
                {
                    mismatches++;
                    if (mismatches <= kMaxLogs)
                        LogUploadMismatch(slot, "TRS",
                            $"expected pos={mr.position} rot={mr.rotation} scale={mr.scale}, got pos={gr.position} rot={gr.rotation} scale={gr.scale}");
                }

                uint mask = _mirrorDensityUnknown[slot] != 0 ? 0xFFFFu : 0xFFFFFFFFu;
                uint mp = _mirrorPacked[slot] & mask;
                uint gp = gpuInst[slot].sigDensityPacked & mask;
                if (mp != gp)
                {
                    mismatches++;
                    if (mismatches <= kMaxLogs)
                        LogUploadMismatch(slot, "sigDensityPacked", $"expected 0x{mp:X8}, got 0x{gp:X8} (mask 0x{mask:X8})");
                }

                if (checkColor && _mirrorColor[slot] != gpuColor[slot])
                {
                    mismatches++;
                    if (mismatches <= kMaxLogs)
                        LogUploadMismatch(slot, "color", $"expected 0x{_mirrorColor[slot]:X8}, got 0x{gpuColor[slot]:X8}");
                }
            }

            // pool refs: gpu must match cpu truth for every active chunk's ref range.
            // skipped while refs are staged but unflushed - cpu legitimately leads the gpu then
            if (_poolRefStagingWriteCursor == 0)
            {
                for (int a = 0; a < _allocatedCount; a++)
                {
                    int c = _activeChunks[a];
                    var chunk = _chunks[c];
                    int baseIdx = c * _maxPoolRefsPerChunk;
                    for (int p = 0; p < chunk.poolCount; p++)
                    {
                        if (gpuRefs[baseIdx + p] != _chunkPools[baseIdx + p])
                        {
                            mismatches++;
                            if (mismatches <= kMaxLogs)
                                Debug.LogError($"[BRGUploadValidator] poolRef MISMATCH chunk={c} ref={p}: cpu={_chunkPools[baseIdx + p]}, gpu={gpuRefs[baseIdx + p]}");
                        }
                    }
                }
            }

            StatUploadValidationPasses++;
            StatUploadValidationMismatches += mismatches;
            if (mismatches > 0)
                Debug.LogError($"[BRGUploadValidator] {mismatches} mismatch(es) at render cycle {_renderCycleCounter}" +
                    (mismatches > kMaxLogs ? $" ({mismatches - kMaxLogs} not shown)" : ""));
            else
                LogMessageDevelopment($"[BRGUploadValidator] pass {StatUploadValidationPasses}: clean ({totalSlots} slots)");
        }

        private void LogUploadMismatch(int slot, string field, string detail)
        {
            int pool = slot / kPoolSize;
            int chunk = pool < _poolToChunk.Length ? _poolToChunk[pool] : -1;
            int proto = slot < _slotProtoIndex.Length ? _slotProtoIndex[slot] : -1;
            var last = _mirrorLastWrite[slot];
            var prev = _mirrorPrevWrite[slot];
            Debug.LogError($"[BRGUploadValidator] {field} MISMATCH slot={slot} (pool {pool}, chunk {chunk}, proto {proto}): {detail}; last={last.op}@cycle{last.cycle} prev={prev.op}@cycle{prev.cycle}");
        }

        private bool _prevConfigValidateUploads;

        // called at the end of FlushStagedUploads
        private void DebugUploadValidationTick()
        {
            bool cfg = Config.debugValidateUploads;
            if (cfg != _prevConfigValidateUploads)
            {
                _prevConfigValidateUploads = cfg;
                DebugUploadValidation = cfg;
            }

            if (!_uploadValidationEnabled || DebugUploadValidationInterval <= 0) return;
            if (++_uploadValidationCounter < DebugUploadValidationInterval) return;
            _uploadValidationCounter = 0;
            DebugValidateUploadsNow();
        }

        #endregion
#endif

#endif
    }
}
