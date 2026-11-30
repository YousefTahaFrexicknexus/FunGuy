// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
#if DEBUG
using Unity.Profiling;
#endif

namespace BRGInstancedRenderer
{
    /// <summary>
    /// Upload / staging pipeline: GPU buffer copies, compute dispatch wrappers
    /// for BRG_Upload.compute, deferred disposal, and flush orchestration.
    /// </summary>
    public partial class BRGRenderer
    {
        #region Upload Fields
        
        // staging capacities - fixed size, flush on full, never resize
        private const int kChunkStagingCapacity = 256; // diag: 2
        private const int kPoolRefStagingCapacity = 4096; // diag: 8
        private const int kInstanceStagingCapacity = 65536; // diag: 256
        private const int kTRSPatchStagingCapacity = 8192; // diag: 128
        private const int kColorStagingCapacity = 2048; // diag: 128
        private const int kSigOverrideStagingCapacity = 512; // diag: 32


        // mid-frame overflow flush counters (reset each frame in FlushStagedUploads)
        public int StatInstanceOverflowFlushes { get; private set; }
        public int StatPoolRefOverflowFlushes { get; private set; }
        public int StatTRSPatchOverflowFlushes { get; private set; }
        public int StatChunkOverflowFlushes { get; private set; }
        public int StatColorOverflowFlushes { get; private set; }

        // staged GPU uploads: CPU array -> single SetData -> GPU copy -> live buffer
        private NativeArray<GPUStagedInstanceData> _stagingCpuArray; // CPU-side accumulator
        private GraphicsBuffer _stagingInstanceBuffer;               // GPU buffer - written once per flush
        private int _stagingCapacity;

        // live slot each staging entry targets, parallel to _stagingCpuArray. every producer that
        // advances _stagingWriteCursor must fill it; unclaimed entries hold kNoStagedSlot
        private NativeArray<uint> _stagingDstSlot;
        private GraphicsBuffer _stagingDstBuffer;                    // GPU mirror, written once per flush
        internal const uint kNoStagedSlot = 0xFFFFFFFFu;

        // destinations whose payload was already dispatched by an overflow rewind but which
        // still owe a matrix pass. the arena underneath them has been overwritten
        private NativeList<uint> _carryDstSlots;
        private GraphicsBuffer _carryDstBuffer;
        private int _carryDstCapacity;
        private int _stagingWriteCursor;


        // a set of slots inside one pool. both consumers write a compile-time constant, so
        // duplicate destinations are harmless and no dedup stamp is needed on the payload side
        internal struct StagedSlotSet
        {
            public int poolIdx;
            public int maskLo;   // slots 0-31
            public int maskHi;   // slots 32-63
        }

        private NativeList<StagedSlotSet> _stagedClears;
        private NativeArray<int> _clearCursor;   // pool -> index into _stagedClears
        private NativeArray<uint> _clearStamp;   // pool -> epoch the cursor belongs to
        private uint _clearEpoch;                // seeds at 1, a grown pool's zero stamp must not match

        private NativeList<StagedSlotSet> _stagedFadeResets;
        private NativeArray<int> _fadeCursor;
        private NativeArray<uint> _fadeStamp;
        private uint _fadeEpoch;

        // patch-based move staging: GPU read-modify-write for changed TRS components
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct GPUTRSPatchEntry
        {
            public uint slotIndex;   // 4
            public uint flags;       // 4  (bit 0=position, bit 1=rotation, bit 2=scale)
            public float3 position;  // 12
            public float4 rotation;  // 16
            public float3 scale;     // 12
        }                            // total = 48

        private NativeArray<GPUTRSPatchEntry> _trsPatchEntries;       // fixed-size CPU staging array
        private NativeArray<int> _trsPatchSlotIndices;              // parallel compact slot index array for flush bookkeeping
        private int _trsPatchWriteCursor;
        private GraphicsBuffer _trsPatchStagingBuffer;
        private int _trsPatchStagingCapacity;
        private NativeArray<int> _poolRefStagingCpuArray;           // compact CPU-side pool ref accumulator
        private NativeArray<uint> _poolRefDstSlot;                  // destination index per accumulator entry
        private GraphicsBuffer _poolRefDstBuffer;
        private int _poolRefStagingWriteCursor;
        private int _poolRefStagingCapacity;                       // fixed capacity of staging array + GPU buffer
        private GraphicsBuffer _stagingPoolRefBuffer;              // GPU staging buffer
        private NativeHashMap<int, int> _poolRefSlotToCursor;      // liveOffset -> cursor for dedup

        // staged chunk metadata (fixed-size, flush-on-full)
        private NativeArray<int> _stagedChunkIndices;
        private NativeArray<GPUChunk> _stagedChunkData;
        private int _chunkStagingWriteCursor;
        private NativeHashMap<int, int> _chunkSlotToCursor;  // chunkId -> cursor index for dedup
        private GraphicsBuffer _stagingChunkBuffer;
        private GraphicsBuffer _stagingChunkIndexBuffer;

        // batched dispatch command buffer
        private GraphicsBuffer _batchCmdBuffer;
        private int _batchCmdCapacity;

        // motion vector settle tracking
        private NativeArray<int> _movedThisFrame;  // flat array indexed by write cursor, max = totalSlots
        private int _movedThisFrameCount;
        private NativeList<int> _settleList;
        private NativeArray<bool> _slotMovedThisFrame;   // flat array indexed by slot
        private NativeArray<bool> _slotNeedsMatrix;      // patched this flush -> holds raw position, must be recomputed
        private NativeList<int> _recomputeScratch;
        private GraphicsBuffer _settleIndexBuffer;

        // cached config values - refreshed once per flush cycle to avoid 400K+ singleton lookups per frame
        private NegativeScaleMode _cachedNegativeScaleMode;

        // cached unsafe pointers - refreshed on init, resize, and flush to avoid per-call GetUnsafePtr overhead
        private unsafe int* _ptrSlotProtoIndex;
        private unsafe bool* _ptrSlotFlipped;
        private unsafe int* _ptrProtoFlipCounts;
        private unsafe int* _ptrProtoFlipCountHWM;
        private unsafe GPUTRSPatchEntry* _ptrTRSPatchEntries;
        private unsafe bool* _ptrSlotMovedThisFrame;
        private unsafe bool* _ptrSlotNeedsMatrix;
        private unsafe int* _ptrTRSPatchSlotIndices;
        private unsafe int* _ptrMovedThisFrame;
        private unsafe uint* _ptrPoolStagedFrame;
        private unsafe uint* _ptrPoolRmwStagedFrame;
        private int _totalSlots;

        private int _lastStampedPool = -1;
        private uint _lastStampedPoolCycle;

#if DEBUG
        // diagnostic: upload history for debugging stale data issues
        public struct DebugUploadRecord
        {
            public int liveOffset;
            public int count;
            public bool isClear; // true = clear, false = upload
            public bool isOverflow; // true = dispatched during overflow flush
        }
        public readonly List<DebugUploadRecord> DebugUploadHistory = new();
        public bool DebugResizedThisFrame { get; private set; }
        public int DebugTRSPatchesDispatchedPreDiag { get; private set; }

#endif

        // deferred resize: writes queued when pool resize is needed
        private struct DeferredChunkWrite
        {
            public int chunkId;         // -1 = tombstoned
            public int generation;      // _chunkGeneration at queue time
            public int instanceOffset;  // into _deferredInstances
            public int instanceCount;
            public Bounds bounds;
            public float cullDistance;
            public float instanceCullDistance;
        }
        private NativeList<DeferredChunkWrite> _deferredChunkWrites;
        private NativeList<InstanceData> _deferredInstances;
        private bool _resizeDeferred;

        // one-shot event, cleared after invocation
        public event Action OnDeferredWritesCompleted;

        // per-instance color staging (only allocated when _perInstanceColorEnabled)
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct GPUColorEntry
        {
            public uint slotIndex;
            public uint packedColor;
        }

        private NativeArray<GPUColorEntry> _colorStagingCpuArray;
        private int _colorStagingWriteCursor;
        private GraphicsBuffer _colorStagingBuffer;

        // sig override scatter write (enable/disable instances)
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        internal struct GPUSigOverrideEntry
        {
            public uint slotIndex;
            public int sigIdx;
        }
        private NativeArray<GPUSigOverrideEntry> _sigOverrideStagingCpuArray;
        private int _sigOverrideStagingWriteCursor;
        private GraphicsBuffer _sigOverrideStagingBuffer;

        // animated crossfade pool list (rebuilt when membership changes)
        private NativeList<int> _animatedCrossfadePools;
        private GraphicsBuffer _animatedPoolsBuffer;
        private int _animatedPoolsBufferCapacity;
        private bool _animatedPoolListDirty = true;

        // per-prototype crossfade cycle state (PerPrototype mode)
        private GraphicsBuffer _protoCrossfadeBuffer;
        private GPUProtoCrossfadeState[] _protoCrossfadeStates;
        private int[] _protoCycleIndex;
        private bool _anyPrototypeBoundary;  // true if any prototype has hit a cycle boundary (sticky until all views consume)
        private uint _protoBoundarySetCycle; // _renderCycleCounter when the latest boundary was detected

        // upload shader property IDs
        private static readonly int _ID_CopySrc = Shader.PropertyToID("_CopySrc");
        private static readonly int _ID_CopyDst = Shader.PropertyToID("_CopyDst");
        private static readonly int _ID_CopySrcOffsetBytes = Shader.PropertyToID("_CopySrcOffsetBytes");
        private static readonly int _ID_CopyDstOffsetBytes = Shader.PropertyToID("_CopyDstOffsetBytes");
        private static readonly int _ID_CopyCountUint4 = Shader.PropertyToID("_CopyCountUint4");
        private static readonly int _ID_CopyTailUints = Shader.PropertyToID("_CopyTailUints");
        private static readonly int _ID_TRSTotalSlots = Shader.PropertyToID("_TRSTotalSlots");
        private static readonly int _ID_TRSPrevMMode = Shader.PropertyToID("_TRSPrevMMode");
        private static readonly int _ID_TRSBatchCount = Shader.PropertyToID("_TRSBatchCount");
        private static readonly int _ID_UploadSrcOffset = Shader.PropertyToID("_UploadSrcOffset");
        private static readonly int _ID_UploadDstOffset = Shader.PropertyToID("_UploadDstOffset");
        private static readonly int _ID_UploadCount = Shader.PropertyToID("_UploadCount");
        private static readonly int _ID_UploadInstanceDst = Shader.PropertyToID("_UploadInstanceDst");
        private static readonly int _ID_UploadIntSrc = Shader.PropertyToID("_UploadIntSrc");
        private static readonly int _ID_UploadIntDst = Shader.PropertyToID("_UploadIntDst");
        private static readonly int _ID_ClearInstanceDst = Shader.PropertyToID("_ClearInstanceDst");
        private static readonly int _ID_InitFadeDst = Shader.PropertyToID("_InitFadeDst");
        private static readonly int _ID_InitFadeDstOffset = Shader.PropertyToID("_InitFadeDstOffset");
        private static readonly int _ID_InitFadeCount = Shader.PropertyToID("_InitFadeCount");
        private static readonly int _ID_CopyChunkSrc = Shader.PropertyToID("_CopyChunkSrc");
        private static readonly int _ID_CopyChunkDst = Shader.PropertyToID("_CopyChunkDst");
        private static readonly int _ID_CopyFadeSrc = Shader.PropertyToID("_CopyFadeSrc");
        private static readonly int _ID_CopyFadeDst = Shader.PropertyToID("_CopyFadeDst");
        private static readonly int _ID_ChunkStagingSrc = Shader.PropertyToID("_ChunkStagingSrc");
        private static readonly int _ID_ChunkStagingIndices = Shader.PropertyToID("_ChunkStagingIndices");
        private static readonly int _ID_ChunkScatterDst = Shader.PropertyToID("_ChunkScatterDst");
        private static readonly int _ID_ChunkScatterCount = Shader.PropertyToID("_ChunkScatterCount");
        private static readonly int _ID_SettleSlotIndices = Shader.PropertyToID("_SettleSlotIndices");
        private static readonly int _ID_SettleCount = Shader.PropertyToID("_SettleCount");
        private static readonly int _ID_SettlePrevMBaseBytes = Shader.PropertyToID("_SettlePrevMBaseBytes");
        private static readonly int _ID_ScatterDst = Shader.PropertyToID("_ScatterDst");
        private static readonly int _ID_ScatterCount = Shader.PropertyToID("_ScatterCount");
        private static readonly int _ID_IntScatterDst = Shader.PropertyToID("_IntScatterDst");
        private static readonly int _ID_IntScatterCount = Shader.PropertyToID("_IntScatterCount");
        private static readonly int _ID_SlotSetCmds = Shader.PropertyToID("_SlotSetCmds");
        private static readonly int _ID_SlotSetCount = Shader.PropertyToID("_SlotSetCount");
        private static readonly int _ID_InitFadeDstCapacity = Shader.PropertyToID("_InitFadeDstCapacity");
        private static readonly int _ID_SHScatterSrc = Shader.PropertyToID("_SHScatterSrc");
        private static readonly int _ID_SHScatterSlots = Shader.PropertyToID("_SHScatterSlots");
        private static readonly int _ID_SHScatterCount = Shader.PropertyToID("_SHScatterCount");
        private static readonly int _ID_SHRegionOffsetBytes = Shader.PropertyToID("_SHRegionOffsetBytes");
        private static readonly int _ID_TRSPatchSrc = Shader.PropertyToID("_TRSPatchSrc");
        private static readonly int _ID_TRSPatchCount = Shader.PropertyToID("_TRSPatchCount");
        private static readonly int _ID_SigOverrideSrc = Shader.PropertyToID("_SigOverrideSrc");
        private static readonly int _ID_SigOverrideCount = Shader.PropertyToID("_SigOverrideCount");

        // split buffer property IDs
        private static readonly int _ID_UploadStagedSrc = Shader.PropertyToID("_UploadStagedSrc");
        private static readonly int _ID_UploadRotScaleDst = Shader.PropertyToID("_UploadRotScaleDst");
        private static readonly int _ID_ClearRotScaleDst = Shader.PropertyToID("_ClearRotScaleDst");
        private static readonly int _ID_InstanceRotScale = Shader.PropertyToID("_InstanceRotScale");
        private static readonly int _ID_CopyInstanceSrc = Shader.PropertyToID("_CopyInstanceSrc");
        private static readonly int _ID_CopyInstanceDst = Shader.PropertyToID("_CopyInstanceDst");
        private static readonly int _ID_CopyRotScaleSrc = Shader.PropertyToID("_CopyRotScaleSrc");
        private static readonly int _ID_CopyRotScaleDst = Shader.PropertyToID("_CopyRotScaleDst");

        private static readonly int _ID_ShiftOffset = Shader.PropertyToID("_ShiftOffset");
        private static readonly int _ID_ShiftCount = Shader.PropertyToID("_ShiftCount");
        private static readonly int _ID_ShiftTotalSlots = Shader.PropertyToID("_ShiftTotalSlots");

        #endregion

        #region Cached Pointer Refresh

        // call after init, resize, or any operation that reallocates NativeArrays
        private unsafe void RefreshCachedPointers()
        {
            _ptrSlotProtoIndex = _slotProtoIndex.IsCreated ? (int*)_slotProtoIndex.GetUnsafeReadOnlyPtr() : null;
            _ptrSlotFlipped = _slotFlipped.IsCreated ? (bool*)_slotFlipped.GetUnsafePtr() : null;
            _ptrProtoFlipCounts = _protoFlipCounts.IsCreated ? (int*)_protoFlipCounts.GetUnsafePtr() : null;
            _ptrProtoFlipCountHWM = _protoFlipCountHWM.IsCreated ? (int*)_protoFlipCountHWM.GetUnsafePtr() : null;
            _ptrTRSPatchEntries = _trsPatchEntries.IsCreated ? (GPUTRSPatchEntry*)_trsPatchEntries.GetUnsafePtr() : null;
            _ptrSlotMovedThisFrame = _slotMovedThisFrame.IsCreated ? (bool*)_slotMovedThisFrame.GetUnsafePtr() : null;
            _ptrSlotNeedsMatrix = _slotNeedsMatrix.IsCreated ? (bool*)_slotNeedsMatrix.GetUnsafePtr() : null;
            _ptrTRSPatchSlotIndices = _trsPatchSlotIndices.IsCreated ? (int*)_trsPatchSlotIndices.GetUnsafePtr() : null;
            _ptrMovedThisFrame = _movedThisFrame.IsCreated ? (int*)_movedThisFrame.GetUnsafePtr() : null;
            _ptrPoolStagedFrame = _poolStagedFrame.IsCreated ? (uint*)_poolStagedFrame.GetUnsafePtr() : null;
            _ptrPoolRmwStagedFrame = _poolRmwStagedFrame.IsCreated ? (uint*)_poolRmwStagedFrame.GetUnsafePtr() : null;
            _totalSlots = _poolStagedFrame.IsCreated ? _poolCapacity * kPoolSize : 0;
            _lastStampedPool = -1;
        }

        // stamps both staged-frame arrays, skipped when the pool was already stamped this cycle
        private unsafe void StampPoolStagedFrames(int poolIdx)
        {
            if (poolIdx == _lastStampedPool && _lastStampedPoolCycle == _renderCycleCounter) return;
            _ptrPoolStagedFrame[poolIdx] = _renderCycleCounter;
            _ptrPoolRmwStagedFrame[poolIdx] = _renderCycleCounter;
            _lastStampedPool = poolIdx;
            _lastStampedPoolCycle = _renderCycleCounter;
        }

        #endregion

        #region GPU Dispatch Helpers

        // GPU-side buffer region copy (both buffers must have Target.Raw)
        private void GPUCopyBufferRegion(GraphicsBuffer src, int srcOffsetBytes,
                                          GraphicsBuffer dst, int dstOffsetBytes,
                                          int sizeBytes)
        {
            if (_copyBufferRegionKernel < 0 || uploadShader == null || sizeBytes <= 0)
                return;

            int countUint4 = sizeBytes / 16;
            int tailBytes = sizeBytes - countUint4 * 16;
            int tailUints = tailBytes / 4;
            int totalThreads = countUint4 + tailUints;
            if (totalThreads <= 0) return;

            uploadShader.SetBuffer(_copyBufferRegionKernel, _ID_CopySrc, src);
            uploadShader.SetBuffer(_copyBufferRegionKernel, _ID_CopyDst, dst);
            uploadShader.SetInt(_ID_CopySrcOffsetBytes, srcOffsetBytes);
            uploadShader.SetInt(_ID_CopyDstOffsetBytes, dstOffsetBytes);
            uploadShader.SetInt(_ID_CopyCountUint4, countUint4);
            uploadShader.SetInt(_ID_CopyTailUints, tailUints);

            DispatchSafe(uploadShader, _copyBufferRegionKernel, (totalThreads + 255) / 256);
        }

        // _TRSPrevMMode: how the matrix kernel updates PrevM. snapshotting is NOT done here - the settle kernel solely owns PrevM
        const int kPrevMPreserve = 0; // compute O2W, leave PrevM untouched (moved slot - PrevM already snapshotted at patch time)
        const int kPrevMInit = 1;     // PrevM = new O2W (new instance -> zero motion this frame)

        // batched matrix compute (prevMMode-driven) for scattered slot indices; returns false if it could not dispatch
        private bool GPUComputeMatricesFromTRSBatched(NativeArray<int> slots, int count, int prevMMode)
        {
#if DEBUG
            using var _gm = s_MarkerGPUComputeMatrices.Auto();
#endif
            if (_computeMatricesBatchedKernel < 0 || uploadShader == null || count <= 0
                || _instanceRotScaleBuffer == null || _matrixBuffer == null)
                return false;

            // grow-on-demand
            if (_settleIndexBuffer == null || _settleIndexBuffer.count < count)
            {
                _settleIndexBuffer?.Dispose();
                int cap = math.ceilpow2(count);
                _settleIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, sizeof(int));
                _settleIndexBuffer.name = "BRGIR_SettleIdx";
            }
#if UNITY_EDITOR
            s_MarkerSetDataSettleIdx.Begin();
#endif
            _settleIndexBuffer.SetData(slots, 0, 0, count);
#if UNITY_EDITOR
            s_MarkerSetDataSettleIdx.End();
#endif

            int totalInstanceSlots = _poolCapacity * kPoolSize;
            uploadShader.SetBuffer(_computeMatricesBatchedKernel, _ID_InstanceRotScale, _instanceRotScaleBuffer);
            uploadShader.SetBuffer(_computeMatricesBatchedKernel, _ID_CopyDst, _matrixBuffer);
            uploadShader.SetBuffer(_computeMatricesBatchedKernel, _ID_SettleSlotIndices, _settleIndexBuffer);
            uploadShader.SetInt(_ID_TRSBatchCount, count);
            uploadShader.SetInt(_ID_TRSTotalSlots, totalInstanceSlots);
            uploadShader.SetInt(_ID_TRSPrevMMode, prevMMode);
            // ComputeMatrixForInstance resets color under prevMMode 1, so these must not be inherited
            uploadShader.SetInt(_ID_ColorEnabled, _perInstanceColorEnabled ? 1 : 0);
            if (_perInstanceColorEnabled)
                uploadShader.SetInt(_ID_ColorRegionOffsetUint, _colorRegionByteOffset / 4);

            DispatchSafe(uploadShader, _computeMatricesBatchedKernel, (count + 255) / 256);
            return true;
        }

        // typed upload dispatches
        private void DispatchTypedCopy(int kernel, int srcBufId, GraphicsBuffer src,
            int dstBufId, GraphicsBuffer dst, int srcOffset, int dstOffset, int count)
        {
            if (kernel < 0 || uploadShader == null || count <= 0) return;
            uploadShader.SetBuffer(kernel, srcBufId, src);
            uploadShader.SetBuffer(kernel, dstBufId, dst);
            uploadShader.SetInt(_ID_UploadSrcOffset, srcOffset);
            uploadShader.SetInt(_ID_UploadDstOffset, dstOffset);
            uploadShader.SetInt(_ID_UploadCount, count);
            DispatchSafe(uploadShader, kernel, (count + 255) / 256);
        }

        private void DispatchTypedInit(int kernel, int dstBufId, GraphicsBuffer dst,
            int offsetId, int offset, int countId, int count)
        {
            if (kernel < 0 || uploadShader == null || count <= 0) return;
            uploadShader.SetBuffer(kernel, dstBufId, dst);
            uploadShader.SetInt(offsetId, offset);
            uploadShader.SetInt(countId, count);
            DispatchSafe(uploadShader, kernel, (count + 255) / 256);
        }

        // copy 20B InstanceInput between buffers
        private void GPUCopyInstanceBuffer(GraphicsBuffer src, int srcOffset, GraphicsBuffer dst, int dstOffset, int count)
            => DispatchTypedCopy(_copyInstanceBufferKernel, _ID_CopyInstanceSrc, src, _ID_CopyInstanceDst, dst, srcOffset, dstOffset, count);

        // copy 28B InstanceRotationScale between buffers
        private void GPUCopyRotScaleBuffer(GraphicsBuffer src, int srcOffset, GraphicsBuffer dst, int dstOffset, int count)
            => DispatchTypedCopy(_copyRotScaleBufferKernel, _ID_CopyRotScaleSrc, src, _ID_CopyRotScaleDst, dst, srcOffset, dstOffset, count);

        private void GPUCopyChunkRegion(GraphicsBuffer src, GraphicsBuffer dst, int count)
            => DispatchTypedCopy(_copyChunkRegionKernel, _ID_CopyChunkSrc, src, _ID_CopyChunkDst, dst, 0, 0, count);

        private void GPUCopyFadeStateRegion(GraphicsBuffer src, GraphicsBuffer dst, int count)
            => DispatchTypedCopy(_copyFadeStateRegionKernel, _ID_CopyFadeSrc, src, _ID_CopyFadeDst, dst, 0, 0, count);

        // contiguous fade-state init, used on buffer create and resize
        private void GPUInitFadeStateTyped(GraphicsBuffer dst, int dstOffset, int count)
            => DispatchTypedInit(_initFadeStateTypedKernel, _ID_InitFadeDst, dst, _ID_InitFadeDstOffset, dstOffset, _ID_InitFadeCount, count);

        private void GPUTRSPatchInstances(GraphicsBuffer patchSrc, int patchCount, GraphicsBuffer instanceDst)
        {
            if (_trsPatchInstancesKernel < 0 || uploadShader == null || patchCount <= 0) return;
            uploadShader.SetBuffer(_trsPatchInstancesKernel, _ID_TRSPatchSrc, patchSrc);
            uploadShader.SetBuffer(_trsPatchInstancesKernel, _ID_UploadInstanceDst, instanceDst);
            uploadShader.SetBuffer(_trsPatchInstancesKernel, _ID_UploadRotScaleDst, _instanceRotScaleBuffer);
            uploadShader.SetBuffer(_trsPatchInstancesKernel, _ID_CopyDst, _matrixBuffer); // OTW position recovery
            uploadShader.SetInt(_ID_TRSPatchCount, patchCount);
            uploadShader.SetInt(_ID_TRSTotalSlots, _poolCapacity * kPoolSize);
            DispatchSafe(uploadShader, _trsPatchInstancesKernel, (patchCount + 255) / 256);
        }

        private void EnsureCarryDstBuffer(int needed)
        {
            if (_carryDstBuffer != null && needed <= _carryDstCapacity) return;
            int newCap = math.max(needed, math.max(_carryDstCapacity * 2, 256));
            _carryDstBuffer?.Dispose();
            _carryDstBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, sizeof(uint));
            _carryDstBuffer.name = "BRGIR_CarryDst";
            _carryDstCapacity = newCap;
        }

        // a rewind is about to overwrite the arena, so destinations that still owe a matrix
        // pass have to survive it. punched entries carry too and are skipped on the GPU
        private void CarryStagedDestinations(int count)
        {
            if (count <= 0 || !_stagingDstSlot.IsCreated || !_carryDstSlots.IsCreated) return;
            _carryDstSlots.AddRange(_stagingDstSlot.GetSubArray(0, count));
        }

        private void GPUScatterWriteChunks(GraphicsBuffer stagingSrc, GraphicsBuffer indexBuffer,
            GraphicsBuffer dst, int count)
        {
            if (_scatterWriteChunksKernel < 0 || uploadShader == null || count <= 0)
                return;

            uploadShader.SetBuffer(_scatterWriteChunksKernel, _ID_ChunkStagingSrc, stagingSrc);
            uploadShader.SetBuffer(_scatterWriteChunksKernel, _ID_ChunkStagingIndices, indexBuffer);
            uploadShader.SetBuffer(_scatterWriteChunksKernel, _ID_ChunkScatterDst, dst);
            uploadShader.SetInt(_ID_ChunkScatterCount, count);

            DispatchSafe(uploadShader, _scatterWriteChunksKernel, (count + 255) / 256);
        }

        // scatter form: one thread per staging entry, each carrying its own destination slot
        private void GPUScatterUploadInstances(int entryCount, GraphicsBuffer stagedSrc, GraphicsBuffer instanceDst)
        {
            if (_scatterUploadInstancesKernel < 0 || uploadShader == null || entryCount <= 0) return;
            uploadShader.SetBuffer(_scatterUploadInstancesKernel, _ID_ScatterDst, _stagingDstBuffer);
            uploadShader.SetBuffer(_scatterUploadInstancesKernel, _ID_UploadStagedSrc, stagedSrc);
            uploadShader.SetBuffer(_scatterUploadInstancesKernel, _ID_UploadInstanceDst, instanceDst);
            uploadShader.SetBuffer(_scatterUploadInstancesKernel, _ID_UploadRotScaleDst, _instanceRotScaleBuffer);
            uploadShader.SetInt(_ID_ScatterCount, entryCount);
            uploadShader.SetInt(_ID_TRSTotalSlots, _poolCapacity * kPoolSize); // the kernel bounds-checks against this
            DispatchSafe(uploadShader, _scatterUploadInstancesKernel, (entryCount + 255) / 256);
        }

        // matrix pass over an already-populated slot-index buffer. sentinel entries fail the
        // kernel's bounds test and are skipped, so punched slots get no matrix
        private bool GPUComputeMatricesFromBuffer(GraphicsBuffer slotBuffer, int count, int prevMMode)
        {
            if (_computeMatricesBatchedKernel < 0 || uploadShader == null || count <= 0) return false;
            if (_instanceRotScaleBuffer == null || _matrixBuffer == null) return false;

            uploadShader.SetBuffer(_computeMatricesBatchedKernel, _ID_InstanceRotScale, _instanceRotScaleBuffer);
            uploadShader.SetBuffer(_computeMatricesBatchedKernel, _ID_CopyDst, _matrixBuffer);
            uploadShader.SetBuffer(_computeMatricesBatchedKernel, _ID_SettleSlotIndices, slotBuffer);
            uploadShader.SetInt(_ID_TRSBatchCount, count);
            uploadShader.SetInt(_ID_TRSTotalSlots, _poolCapacity * kPoolSize);
            uploadShader.SetInt(_ID_TRSPrevMMode, prevMMode);
            uploadShader.SetInt(_ID_ColorEnabled, _perInstanceColorEnabled ? 1 : 0);
            if (_perInstanceColorEnabled)
                uploadShader.SetInt(_ID_ColorRegionOffsetUint, _colorRegionByteOffset / 4);

            DispatchSafe(uploadShader, _computeMatricesBatchedKernel, (count + 255) / 256);
            return true;
        }

        // slot-set form: one thread per pool slot, kPoolSize entries per group
        private void GPUScatterClearInstances(GraphicsBuffer cmdBuffer, int entryCount, GraphicsBuffer instanceDst)
        {
            if (_scatterClearInstancesKernel < 0 || uploadShader == null || entryCount <= 0) return;
            uploadShader.SetBuffer(_scatterClearInstancesKernel, _ID_SlotSetCmds, cmdBuffer);
            uploadShader.SetBuffer(_scatterClearInstancesKernel, _ID_ClearInstanceDst, instanceDst);
            uploadShader.SetBuffer(_scatterClearInstancesKernel, _ID_ClearRotScaleDst, _instanceRotScaleBuffer);
            uploadShader.SetInt(_ID_SlotSetCount, entryCount);
            uploadShader.SetInt(_ID_TRSTotalSlots, _poolCapacity * kPoolSize); // never inherit this one
            DispatchSafe(uploadShader, _scatterClearInstancesKernel, (entryCount * kPoolSize + 255) / 256);
        }

        private void GPUScatterInitFadeStates(GraphicsBuffer cmdBuffer, int entryCount, GraphicsBuffer fadeDst, int dstCapacity)
        {
            if (_scatterInitFadeStatesKernel < 0 || uploadShader == null || entryCount <= 0) return;
            uploadShader.SetBuffer(_scatterInitFadeStatesKernel, _ID_SlotSetCmds, cmdBuffer);
            uploadShader.SetBuffer(_scatterInitFadeStatesKernel, _ID_InitFadeDst, fadeDst);
            uploadShader.SetInt(_ID_SlotSetCount, entryCount);
            uploadShader.SetInt(_ID_InitFadeDstCapacity, dstCapacity);
            DispatchSafe(uploadShader, _scatterInitFadeStatesKernel, (entryCount * kPoolSize + 255) / 256);
        }

        // scatter form: one thread per staged pool ref, destination carried alongside
        private void GPUScatterUploadInts(int entryCount, GraphicsBuffer src, GraphicsBuffer dst)
        {
            if (_scatterUploadIntsKernel < 0 || uploadShader == null || entryCount <= 0) return;
            uploadShader.SetBuffer(_scatterUploadIntsKernel, _ID_IntScatterDst, _poolRefDstBuffer);
            uploadShader.SetBuffer(_scatterUploadIntsKernel, _ID_UploadIntSrc, src);
            uploadShader.SetBuffer(_scatterUploadIntsKernel, _ID_UploadIntDst, dst);
            uploadShader.SetInt(_ID_IntScatterCount, entryCount);
            DispatchSafe(uploadShader, _scatterUploadIntsKernel, (entryCount + 255) / 256);
        }

        // copies O2W -> PrevM for the given slots (the sole writer of PrevM: at first-move and at stop-move)
        private void GPUSettleMotionVectors(NativeArray<int> slots, int count)
        {
            if (_settleMotionVectorsKernel < 0 || uploadShader == null || count <= 0)
                return;

            // grow-on-demand
            if (_settleIndexBuffer == null || _settleIndexBuffer.count < count)
            {
                _settleIndexBuffer?.Dispose();
                int cap = math.ceilpow2(count);
                _settleIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, sizeof(int));
                _settleIndexBuffer.name = "BRGIR_SettleIdx";
            }
#if UNITY_EDITOR
            s_MarkerSetDataSettleIdx.Begin();
#endif
            _settleIndexBuffer.SetData(slots, 0, 0, count);
#if UNITY_EDITOR
            s_MarkerSetDataSettleIdx.End();
#endif

            int totalSlots = _poolCapacity * kPoolSize;
            uploadShader.SetBuffer(_settleMotionVectorsKernel, _ID_CopyDst, _matrixBuffer);
            uploadShader.SetBuffer(_settleMotionVectorsKernel, _ID_SettleSlotIndices, _settleIndexBuffer);
            uploadShader.SetInt(_ID_SettleCount, count);
            uploadShader.SetInt(_ID_TRSTotalSlots, totalSlots); // the kernel bounds-checks against this
            uploadShader.SetInt(_ID_SettlePrevMBaseBytes, totalSlots * 2 * kSizeOfPackedMatrix);

            DispatchSafe(uploadShader, _settleMotionVectorsKernel, (count + 255) / 256);
        }

        // dispatch upload shader with profiler markers
        private void CmdDispatchUpload(CommandBuffer cmd, string name, int kernel, int groupsX)
        {
#if DEBUG
            cmd.BeginSample(name);
#endif
            DispatchSafe(cmd, uploadShader, kernel, groupsX);
#if DEBUG
            cmd.EndSample(name);
#endif
        }

        #endregion

        #region Staging Pipeline

        // dispatches whatever is already staged and rewinds the cursor
        private void OverflowFlushInstanceStaging()
        {
            StatInstanceOverflowFlushes++;

            // clears must run before uploads - freed+reallocated slots need zeroing
            FlushPendingClears();

            if (_stagingWriteCursor > 0)
            {
#if UNITY_EDITOR
                s_MarkerSetDataInstances.Begin();
#endif
                _stagingInstanceBuffer.SetData(_stagingCpuArray, 0, 0, _stagingWriteCursor);
                _stagingDstBuffer.SetData(_stagingDstSlot, 0, 0, _stagingWriteCursor);
#if UNITY_EDITOR
                s_MarkerSetDataInstances.End();
#endif
                GPUScatterUploadInstances(_stagingWriteCursor, _stagingInstanceBuffer, _instanceBuffer);
#if UNITY_EDITOR
                DebugMirrorApplyUploads(_stagingWriteCursor);
#endif
                CarryStagedDestinations(_stagingWriteCursor);
            }

            _stagingWriteCursor = 0;
        }

        /// <summary>
        /// Reserves a contiguous staging run for a caller that writes the payload itself,
        /// flushing first if the run does not fit. Returns the staging index to write at.
        /// </summary>
        private int ReserveInstanceStaging(int count)
        {
            if (_stagingCapacity - _stagingWriteCursor < count)
                OverflowFlushInstanceStaging();

            int cursorBase = _stagingWriteCursor;
            _stagingWriteCursor += count;
            return cursorBase;
        }

        private void StageUpload(
            NativeArray<GPUStagedInstanceData> instanceSrc, int instanceSrcOffset,
            int liveOffset, int count)
        {
            if (count <= 0 || !_stagingCpuArray.IsCreated) return;
            _poolStagedFrame[liveOffset / kPoolSize] = _renderCycleCounter;

            int remaining = count;
            int srcOffset = 0;

            while (remaining > 0)
            {
                int available = _stagingCapacity - _stagingWriteCursor;

                // staging buffer full - flush and reset
                if (available <= 0)
                {
                    OverflowFlushInstanceStaging();
                    available = _stagingCapacity;
                }

                int batch = math.min(remaining, available);

                NativeArray<GPUStagedInstanceData>.Copy(instanceSrc, instanceSrcOffset + srcOffset,
                    _stagingCpuArray, _stagingWriteCursor, batch);

                int uploadStart = liveOffset + srcOffset;

                for (int i = 0; i < batch; i++)
                    _stagingDstSlot[_stagingWriteCursor + i] = (uint)(uploadStart + i);


                _stagingWriteCursor += batch;
                srcOffset += batch;
                remaining -= batch;
            }
        }

        // split a slot range into one entry per pool, merging into the pool's existing entry
        // when it already has one this epoch. callers keep their (offset, count) signatures
        private void StageSlotSetRange(NativeList<StagedSlotSet> list, NativeArray<int> cursor,
            NativeArray<uint> stamp, uint epoch, int liveOffset, int count)
        {
            if (count <= 0 || !cursor.IsCreated) return;

            int end = liveOffset + count;
            while (liveOffset < end)
            {
                int p = liveOffset / kPoolSize;
                if (p < 0 || p >= cursor.Length) return; // a pool shrink dropped this range
                int poolBase = p * kPoolSize;
                int lo = liveOffset - poolBase;
                int hi = math.min(end - poolBase, kPoolSize);

                // ulong so a future kPoolSize above 32 stays correct
                ulong mask = ((1UL << hi) - 1UL) & ~((1UL << lo) - 1UL);

                if (stamp[p] == epoch)
                {
                    var e = list[cursor[p]];
                    e.maskLo |= (int)(uint)mask;
                    e.maskHi |= (int)(uint)(mask >> 32);
                    list[cursor[p]] = e;
                }
                else
                {
                    stamp[p] = epoch;
                    cursor[p] = list.Length;
                    list.Add(new StagedSlotSet
                    {
                        poolIdx = p,
                        maskLo = (int)(uint)mask,
                        maskHi = (int)(uint)(mask >> 32)
                    });
                }

                liveOffset = poolBase + hi;
            }
        }

        private void StageClearRange(int liveOffset, int count)
        {
            StageSlotSetRange(_stagedClears, _clearCursor, _clearStamp, _clearEpoch, liveOffset, count);
        }

        private void StageFadeResetRange(int liveOffset, int count)
        {
            if (_viewFadeStates.Count == 0) return;
            StageSlotSetRange(_stagedFadeResets, _fadeCursor, _fadeStamp, _fadeEpoch, liveOffset, count);
        }

        // cancels every staged entry targeting [fromSlot, toSlot) so the scatter kernels skip
        // them. O(cursor) - the run commands that used to give an O(commands) lookup are gone
        private void PunchStagedSlots(int fromSlot, int toSlot)
        {
            if (!_stagingDstSlot.IsCreated) return;

            for (int i = 0; i < _stagingWriteCursor; i++)
            {
                uint dst = _stagingDstSlot[i];
                if (dst >= (uint)fromSlot && dst < (uint)toSlot) _stagingDstSlot[i] = kNoStagedSlot;
            }
        }


        #region Bulk Staging APIs (for tracker-side staging)

        /// <summary>
        /// Bulk-submit TRS patches from a tracker. No per-slot dedup - tracker already merged.
        /// Entries are appended directly to the core staging array.
        /// </summary>
        public unsafe void BulkStageTRSPatches(NativeArray<GPUTRSPatchEntry> entries,
            NativeArray<int> slotIndices, int count, bool skipFlipProcessing = false)
        {
            if (count <= 0 || !_chunkSystemInitialized) return;

            // the sweep below indexes both arrays through raw pointers
            if (count > entries.Length || count > slotIndices.Length)
            {
                Debug.LogError($"BRGInstancedRenderer: BulkStageTRSPatches count {count} exceeds entries {entries.Length} / slotIndices {slotIndices.Length}");
                return;
            }

            int totalSlots = _totalSlots;
            uint cycle = _renderCycleCounter;
            int* slotPtr = (int*)slotIndices.GetUnsafeReadOnlyPtr();
            GPUTRSPatchEntry* entryPtr = (GPUTRSPatchEntry*)entries.GetUnsafeReadOnlyPtr();
            GPUTRSPatchEntry* entryWritePtr = null; // taken lazily, so callers with no scale entries keep read-only access

            // pool guard stamps, up to the first entry with the scale flag
            uint* flagPtr = null;
            if (!skipFlipProcessing) flagPtr = &entryPtr->flags;
            int lastPool = _lastStampedPoolCycle == cycle ? _lastStampedPool : -1;
            int i = BRGBurstHelpers.StampPools((uint*)slotPtr, sizeof(int), flagPtr, sizeof(GPUTRSPatchEntry),
                count, totalSlots, cycle, _ptrPoolStagedFrame, _ptrPoolRmwStagedFrame, ref lastPool);

            // tail: stamps + flip winding / ForcePositiveScale
            for (; i < count; i++)
            {
                uint slot = (uint)slotPtr[i];
                if (slot >= (uint)totalSlots) continue;

                int pool = (int)(slot / (uint)kPoolSize);
                if (pool != lastPool) // consecutive slots share a pool
                {
                    _ptrPoolStagedFrame[pool] = cycle;
                    _ptrPoolRmwStagedFrame[pool] = cycle;
                    lastPool = pool;
                }

                if ((entryPtr[i].flags & 4u) != 0)
                {
                    if (entryWritePtr == null) entryWritePtr = (GPUTRSPatchEntry*)entries.GetUnsafePtr();
                    entryWritePtr[i].scale = ProcessScaleFlip((int)slot, entryPtr[i].scale);
                }
            }
            _lastStampedPool = lastPool;
            _lastStampedPoolCycle = cycle;

            int remaining = count;
            int srcOffset = 0;

            while (remaining > 0)
            {
                int available = _trsPatchStagingCapacity - _trsPatchWriteCursor;

                // staging buffer full - flush and reset
                if (available <= 0)
                {
                    StatTRSPatchOverflowFlushes++;
                    FlushInstanceUploads();
                    FlushTRSPatchUploads();
                    available = _trsPatchStagingCapacity;
                }

                int batch = math.min(remaining, available);

                NativeArray<GPUTRSPatchEntry>.Copy(entries, srcOffset, _trsPatchEntries, _trsPatchWriteCursor, batch);
                NativeArray<int>.Copy(slotIndices, srcOffset, _trsPatchSlotIndices, _trsPatchWriteCursor, batch);

                _trsPatchWriteCursor += batch;
                srcOffset += batch;
                remaining -= batch;
            }
        }

        /// <summary>
        /// Bulk-submit color writes from a tracker. No per-slot dedup.
        /// </summary>
        public unsafe void BulkStageColorWrites(NativeArray<GPUColorEntry> entries, int count)
        {
            if (count <= 0 || !_perInstanceColorEnabled || !_chunkSystemInitialized) return;

            // the stamp pass below indexes entries through a raw pointer
            if (count > entries.Length)
            {
                Debug.LogError($"BRGInstancedRenderer: BulkStageColorWrites count {count} exceeds entries {entries.Length}");
                return;
            }

            GPUColorEntry* src = (GPUColorEntry*)entries.GetUnsafeReadOnlyPtr();
            uint cycle = _renderCycleCounter;
            int totalSlots = _totalSlots;

            int lastPool = _lastStampedPoolCycle == cycle ? _lastStampedPool : -1;
            BRGBurstHelpers.StampPools(&src->slotIndex, sizeof(GPUColorEntry), null, 0,
                count, totalSlots, cycle, _ptrPoolStagedFrame, _ptrPoolRmwStagedFrame, ref lastPool);
            _lastStampedPool = lastPool;
            _lastStampedPoolCycle = cycle;

            int remaining = count;
            int srcOffset = 0;

            while (remaining > 0)
            {
                int available = kColorStagingCapacity - _colorStagingWriteCursor;

                if (available <= 0)
                {
                    StatColorOverflowFlushes++;
                    FlushInstanceUploads(); // matrix compute resets colors - must run first
                    FlushColorUploads();
                    available = kColorStagingCapacity;
                }

                int batch = math.min(remaining, available);
                NativeArray<GPUColorEntry>.Copy(entries, srcOffset, _colorStagingCpuArray, _colorStagingWriteCursor, batch);

                _colorStagingWriteCursor += batch;
                srcOffset += batch;
                remaining -= batch;
            }
        }

        #endregion

        private void StageColorWrite(int globalSlot, uint packedColor)
        {
            if (!_chunkSystemInitialized) return;
            if (globalSlot < 0 || globalSlot >= _totalSlots) return;
            StampPoolStagedFrames(globalSlot / kPoolSize);

            if (_colorStagingWriteCursor >= kColorStagingCapacity)
            {
                StatColorOverflowFlushes++;
                FlushInstanceUploads(); // matrix compute resets colors - must run first
                FlushColorUploads();
            }

            _colorStagingCpuArray[_colorStagingWriteCursor++] = new GPUColorEntry
            {
                slotIndex = (uint)globalSlot,
                packedColor = packedColor
            };
        }

        /// <summary>Sets per-instance color. No-op if per-instance color is disabled.
        /// Direct usage of this method is not protected against multiple instance manipulations
        /// per frame. Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void SetInstanceColor(int globalSlotIndex, Color32 color)
        {
            if (!_perInstanceColorEnabled) return;
            StageColorWrite(globalSlotIndex, BRGBurstHelpers.PackColor(color));
        }

#if UNITY_EDITOR
        // picking registry: globalSlot -> (protoIndex, entityId, transform)
        internal struct PickingEntry
        {
            public int protoIndex;
#if UNITY_6000_2_OR_NEWER
            public EntityId entityId;
#else
            public int entityId;       // renderer instance ID for Unity picking resolution
#endif
            public Transform transform; // for CPU frustum culling (Transform.position)
        }
        internal readonly Dictionary<int, PickingEntry> _pickingEntries = new();

        /// <summary>Registers a picking entry for scene view click/drag selection. Editor-only.</summary>
#if UNITY_6000_2_OR_NEWER
        public void SetEntityId(int globalSlotIndex, EntityId entityId, int protoIndex = -1, Transform transform = null)
#else
        public void SetEntityId(int globalSlotIndex, int entityId, int protoIndex = -1, Transform transform = null)
#endif
        {
            _pickingEntries[globalSlotIndex] = new PickingEntry
            {
                protoIndex = protoIndex, entityId = entityId, transform = transform
            };
        }
#endif

        // stage pool ref update - deduplicates writes to the same live offset
        private void StagePoolRefUpload(int offset, int count)
        {
            if (count <= 0) return;

            for (int i = 0; i < count; i++)
            {
                int liveOffset = offset + i;
                int value = _chunkPools[liveOffset];

                // dedup: if this offset was already staged, overwrite in-place
                if (_poolRefSlotToCursor.TryGetValue(liveOffset, out int existingCursor))
                {
                    _poolRefStagingCpuArray[existingCursor] = value;
                    continue;
                }

                // overflow: flush staged pool refs, reset cursor
                if (_poolRefStagingWriteCursor >= _poolRefStagingCapacity)
                {
                    StatPoolRefOverflowFlushes++;
                    FlushPoolRefUploads();
                }

                // the dedup above keeps destinations unique, which the scatter kernel relies on
                int cursor = _poolRefStagingWriteCursor++;
                _poolRefStagingCpuArray[cursor] = value;
                _poolRefDstSlot[cursor] = (uint)liveOffset;
                _poolRefSlotToCursor[liveOffset] = cursor;
            }
        }

        private void FlushTRSPatchUploads()
        {
            int count = _trsPatchWriteCursor;
            if (count <= 0) return;
#if DEBUG
            using var _fp = s_MarkerFlushPatches.Auto();
#endif

            // sig buffer must exist - TRS patch kernel reads position from OTW matrix
            FlushSignatureUploads();

#if DEBUG
            DebugTRSPatchesDispatchedPreDiag += count;
#endif
#if UNITY_EDITOR
            s_MarkerSetDataPatches.Begin();
#endif
            _trsPatchStagingBuffer.SetData(_trsPatchEntries, 0, 0, count);
#if UNITY_EDITOR
            s_MarkerSetDataPatches.End();
#endif
            GPUTRSPatchInstances(_trsPatchStagingBuffer, count, _instanceBuffer);
#if UNITY_EDITOR
            DebugMirrorApplyTRSPatches(_trsPatchEntries, count);
#endif

            // accumulate moved slots; needsMatrix marks slots holding raw position for the recompute.
            // dedup across flushes: only add to _movedThisFrame (and snapshot) on a slot's first move this frame.
            int firstMovedStart = _movedThisFrameCount;
            unsafe
            {
                // live capacity, not the cached _totalSlots - that is 0 before the pool arrays exist
                _movedThisFrameCount = BRGBurstHelpers.AccumulateMovedSlots(
                    _ptrTRSPatchSlotIndices, count, _poolCapacity * kPoolSize,
                    _ptrSlotNeedsMatrix, _ptrSlotMovedThisFrame,
                    _ptrMovedThisFrame, _movedThisFrameCount);
            }

            // snapshot frame-start O2W -> PrevM for first-moved slots, before the recompute overwrites O2W (settle owns PrevM)
            int firstMovedCount = _movedThisFrameCount - firstMovedStart;
            if (firstMovedCount > 0)
                GPUSettleMotionVectors(_movedThisFrame.GetSubArray(firstMovedStart, firstMovedCount), firstMovedCount);

            _trsPatchWriteCursor = 0;
        }

        private void FlushColorUploads()
        {
            int count = _colorStagingWriteCursor;
            if (count <= 0) return;
#if UNITY_EDITOR
            using var _fc = s_MarkerFlushColors.Auto();
            s_MarkerSetDataColors.Begin();
#endif
            _colorStagingBuffer.SetData(_colorStagingCpuArray, 0, 0, count);
#if UNITY_EDITOR
            s_MarkerSetDataColors.End();
#endif
            GPUScatterWriteColors(_colorStagingBuffer, count);
#if UNITY_EDITOR
            DebugMirrorApplyColors(count);
#endif

            _colorStagingWriteCursor = 0;
        }

        private void GPUScatterWriteColors(GraphicsBuffer colorSrc, int count)
        {
            if (_scatterWriteColorsKernel < 0 || uploadShader == null || count <= 0) return;
            uploadShader.SetBuffer(_scatterWriteColorsKernel, _ID_ColorStagingSrc, colorSrc);
            uploadShader.SetBuffer(_scatterWriteColorsKernel, _ID_CopyDst, _matrixBuffer);
            uploadShader.SetInt(_ID_ColorScatterCount, count);
            uploadShader.SetInt(_ID_ColorRegionOffsetUint, _colorRegionByteOffset / 4);
            uploadShader.SetInt(_ID_TRSTotalSlots, _poolCapacity * kPoolSize);
            DispatchSafe(uploadShader, _scatterWriteColorsKernel, (count + 255) / 256);
        }

        private void FlushChunkMetadataUploads()
        {
#if DEBUG
            using var _cm = s_MarkerFlushChunkMetadata.Auto();
#endif
            int count = _chunkStagingWriteCursor;
            if (count <= 0) return;

            _stagingChunkBuffer.SetData(_stagedChunkData, 0, 0, count);
            _stagingChunkIndexBuffer.SetData(_stagedChunkIndices, 0, 0, count);
            GPUScatterWriteChunks(_stagingChunkBuffer, _stagingChunkIndexBuffer,
                _chunkBuffer, count);

            _chunkStagingWriteCursor = 0;
            _chunkSlotToCursor.Clear();
        }

        private void FlushPoolRefUploads()
        {
#if DEBUG
            using var _pr = s_MarkerFlushPoolRefs.Auto();
#endif
            if (_poolRefStagingWriteCursor <= 0) return;
            int cursor = _poolRefStagingWriteCursor;
            _stagingPoolRefBuffer.SetData(_poolRefStagingCpuArray, 0, 0, cursor);
            _poolRefDstBuffer.SetData(_poolRefDstSlot, 0, 0, cursor);
            GPUScatterUploadInts(cursor, _stagingPoolRefBuffer, _poolRefBuffer);
            _poolRefSlotToCursor.Clear();
            _poolRefStagingWriteCursor = 0;
        }

        // stage a clear - invalidates overlapping staged uploads to prevent scatter races
        // every caller clears slots of a pool AllocatePools just handed out, and that path runs
        // InvalidateStagedForPool per pool, so nothing staged this window can target them.
        // RemoveInstance is the only case that needs cancelling - see SplitUploadsAndClear
        private void StageClear(int liveOffset, int count)
        {
            if (count <= 0) return;

            StageClearRange(liveOffset, count);
        }

        // one flush drains every staging system, so a whole pool run needs at most one
        private void FlushStagedForPoolReuse()
        {
#if DEBUG
            LogMessageDevelopment("FlushStagedForPoolReuse: reused pools had pending staging - flushing all staging arrays");
#endif
            FlushInstanceUploads();
            FlushTRSPatchUploads();
            FlushColorUploads();
            FlushSigOverrideUploads();
        }

        // flush all pending staged data if the pool had anything staged this frame.
        // called at allocation time to prevent stale entries from leaking to the new occupant.
        private void InvalidateStagedForPool(int poolIdx)
        {
            if (_poolStagedFrame[poolIdx] == _renderCycleCounter)
                FlushStagedForPoolReuse();

            // flushed patches mark this pool's dying slots for recompute; the new
            // occupants must not double-consume their positions
            if (_slotNeedsMatrix.IsCreated)
            {
                unsafe
                {
                    UnsafeUtility.MemClear((byte*)_slotNeedsMatrix.GetUnsafePtr() + poolIdx * kPoolSize, kPoolSize);
                }
            }
        }
        private void SplitUploadsAndClear(int liveOffset, int count)
        {
            if (count <= 0) return;
            PunchStagedSlots(liveOffset, liveOffset + count);
            StageClearRange(liveOffset, count);
        }

        private void EnsureBatchCmdBuffer(int needed)
        {
            if (_batchCmdBuffer != null && needed <= _batchCmdCapacity) return;
            int newCap = math.max(needed, math.max(_batchCmdCapacity * 2, 64));
            _batchCmdBuffer?.Dispose();
            _batchCmdBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, sizeof(int) * 3);
            _batchCmdBuffer.name = "BRGIR_BatchCmd";
            _batchCmdCapacity = newCap;
        }

        private void CommitDeferredWrites()
        {
#if DEBUG
            using var _cd = s_MarkerCommitDeferredWrites.Auto();
#endif
            if (!_resizeDeferred || _deferredChunkWrites.Length == 0)
            {
                _resizeDeferred = false;
                return;
            }

            _resizeDeferred = false;

            int totalDeferredPools = 0;
            for (int i = 0; i < _deferredChunkWrites.Length; i++)
            {
                var dwp = _deferredChunkWrites[i];
                if (dwp.chunkId < 0 || !_chunkSlotActive[dwp.chunkId] || _chunkGeneration[dwp.chunkId] != dwp.generation)
                    continue;
                totalDeferredPools += (int)math.ceil((float)dwp.instanceCount / kPoolSize);
            }

            // check if we have enough free pools
            int totalAvailable = _freePools.Length;

            if (totalAvailable < totalDeferredPools)
            {
                // grow capacity
                int needed = _allocatedPoolCount + totalDeferredPools;
                int newCapacity = math.max(needed, _poolCapacity + _poolCapacity / 2);
                LogMessageDevelopment($"BRGInstancedRenderer: Resizing pools from {_poolCapacity} to {newCapacity} (needed {totalDeferredPools} for {_deferredChunkWrites.Length} deferred writes, available: {totalAvailable} free)");
                ResizePoolBuffer(newCapacity);
            }

            int droppedChunks = 0;
            int droppedInstances = 0;
            // a throw below must not leave entries behind: _resizeDeferred is already false, so the
            // next commit would early-out on them forever
            try
            {
                for (int i = 0; i < _deferredChunkWrites.Length; i++)
                {
                    var dw = _deferredChunkWrites[i];

                    // skip tombstoned, freed, or stale entries
                    if (dw.chunkId < 0)
                        continue;
                    if (!_chunkSlotActive[dw.chunkId])
                        continue;
                    if (_chunkGeneration[dw.chunkId] != dw.generation)
                        continue;

                    var instances = _deferredInstances.AsArray().GetSubArray(dw.instanceOffset, dw.instanceCount);

                    // the chunk may have changed since queue time; same teardown as WriteChunk
                    SubtractProtoInstanceCounts(dw.chunkId);
                    FreePools(dw.chunkId);

                    int poolCount = AllocatePools(dw.chunkId, dw.instanceCount);
                    if (poolCount == -2)
                    {
                        // secondary resize needed
                        int poolsNeeded = (int)math.ceil((float)dw.instanceCount / kPoolSize);
                        int newCap = math.max(_allocatedPoolCount + poolsNeeded, _poolCapacity + _poolCapacity / 2);
                        LogMessageDevelopment($"BRGInstancedRenderer: Secondary resize for chunk {dw.chunkId} ({dw.instanceCount} instances, {poolsNeeded} pools). Resizing to {newCap}");
                        ResizePoolBuffer(newCap);
                        poolCount = AllocatePools(dw.chunkId, dw.instanceCount, isRetry: true);
                    }
                    if (poolCount <= 0)
                    {
                        int poolsNeeded = (int)math.ceil((float)dw.instanceCount / kPoolSize);
                        Debug.LogError($"BRGInstancedRenderer: CommitDeferredWrites failed to allocate pools for chunk {dw.chunkId} ({dw.instanceCount} instances, needs {poolsNeeded} pools) - capacity: {_poolCapacity}, allocated: {_allocatedPoolCount}, free: {_freePools.Length}");
                        droppedChunks++;
                        droppedInstances += dw.instanceCount;
                        continue;
                    }

                #if DEBUG
                    _totalInstanceCount += dw.instanceCount;
                #endif
                    ExecuteChunkWrite(dw.chunkId, instances, dw.instanceCount, poolCount,
                        dw.bounds, dw.cullDistance, dw.instanceCullDistance);
                }

                if (droppedChunks > 0)
                    Debug.LogWarning($"BRGInstancedRenderer: CommitDeferredWrites dropped {droppedChunks} chunk(s) ({droppedInstances} instances) due to pool allocation failure.");
            }
            finally
            {
                _deferredChunkWrites.Clear();
                _deferredInstances.Clear();
            }

            // clear before invoking so handlers can re-subscribe; each target runs isolated
            var deferredHandlers = OnDeferredWritesCompleted;
            OnDeferredWritesCompleted = null;
            if (deferredHandlers != null)
            {
                foreach (var d in deferredHandlers.GetInvocationList())
                {
                    try { ((Action)d)(); }
                    catch (Exception e) { Debug.LogException(e); }
                }
            }
        }

        // flush staged clears to GPU. idempotent - no-op if empty.
        // called before any dispatch that writes to slots that may have been freed+reallocated.
        private void FlushPendingClears()
        {
            if (_stagedClears.Length <= 0) return;
#if DEBUG
            for (int i = 0; i < _stagedClears.Length; i++)
            {
                var c = _stagedClears[i];
                DebugUploadHistory.Add(new DebugUploadRecord {
                    liveOffset = c.poolIdx * kPoolSize, count = math.countbits((uint)c.maskLo) + math.countbits((uint)c.maskHi),
                    isClear = true, isOverflow = StatInstanceOverflowFlushes > 0
                });
            }
#endif
            EnsureBatchCmdBuffer(_stagedClears.Length);
            _batchCmdBuffer.SetData(_stagedClears.AsArray(), 0, 0, _stagedClears.Length);
            GPUScatterClearInstances(_batchCmdBuffer, _stagedClears.Length, _instanceBuffer);
#if UNITY_EDITOR
            DebugMirrorApplyClears(_stagedClears);
#endif
            _stagedClears.Clear();
            _clearEpoch++; // must be co-located with the Clear, both can happen twice per cycle
        }

        // flush only instance uploads + matrix compute. safe to call from CommitDeferredWrites.
        private void FlushInstanceUploads()
        {
#if DEBUG
            using var _fi = s_MarkerFlushInstanceUploads.Auto();
#endif
            // sig buffer must exist before matrix compute can run
            FlushSignatureUploads();

            // clears must run before uploads - freed+reallocated slots need zeroing first
            FlushPendingClears();

            bool hasCarry = _carryDstSlots.IsCreated && _carryDstSlots.Length > 0;

            // the cursor is the authority: ReserveInstanceStaging advances it without staging an op
            if (_stagingWriteCursor == 0 && !hasCarry) return;


            // gated on the cursor, not the command list: the matrix pass reads _stagingDstBuffer
            // and would otherwise see a stale window when every command was cancelled
            if (_stagingWriteCursor > 0)
            {
#if DEBUG
                DebugUploadHistory.Add(new DebugUploadRecord { liveOffset = -1, count = _stagingWriteCursor,
                    isClear = false, isOverflow = StatInstanceOverflowFlushes > 0 });
#endif
#if UNITY_EDITOR
                s_MarkerSetDataInstances.Begin();
#endif
                _stagingInstanceBuffer.SetData(_stagingCpuArray, 0, 0, _stagingWriteCursor);
                _stagingDstBuffer.SetData(_stagingDstSlot, 0, 0, _stagingWriteCursor);
#if UNITY_EDITOR
                s_MarkerSetDataInstances.End();
#endif
                GPUScatterUploadInstances(_stagingWriteCursor, _stagingInstanceBuffer, _instanceBuffer);
#if UNITY_EDITOR
                // the mirror still replays the run commands, so it stays an independent oracle
                DebugMirrorApplyUploads(_stagingWriteCursor);
#endif
            }

            if (_gpuSignatureBuffer == null)
            {
                // defense: sig buffer still null after FlushSignatureUploads (no prototypes).
                // defer matrix compute - instance data is on GPU, next flush will process.
                if (_stagingWriteCursor > 0)
                    CarryStagedDestinations(_stagingWriteCursor);
            }
            else
            {
                // the arena window, then the destinations carried across an earlier rewind
                if (_stagingWriteCursor > 0)
                    GPUComputeMatricesFromBuffer(_stagingDstBuffer, _stagingWriteCursor, kPrevMInit);

                int carryCount = hasCarry ? _carryDstSlots.Length : 0;
                if (hasCarry)
                {
                    EnsureCarryDstBuffer(carryCount);
                    _carryDstBuffer.SetData(_carryDstSlots.AsArray(), 0, 0, carryCount);
                    GPUComputeMatricesFromBuffer(_carryDstBuffer, carryCount, kPrevMInit);
                }
#if UNITY_EDITOR
                DebugMirrorApplyMatrixInitColorReset(_stagingDstSlot, _stagingWriteCursor);
                if (hasCarry) DebugMirrorApplyMatrixInitColorReset(_carryDstSlots.AsArray(), carryCount);
#endif
                _carryDstSlots.Clear();
            }

            _stagingWriteCursor = 0;
        }

        /// <summary>
        /// Flush all staged GPU uploads. Called before culling reads live buffers.
        /// </summary>
        public void FlushStagedUploads()
        {
#if DEBUG
            using var _flush = s_MarkerFlushStagedUploads.Auto();
#endif
            if (!_chunkSystemInitialized) return;
            _cachedNegativeScaleMode = Config.negativeScaleMode;
            StatInstanceOverflowFlushes = 0;
            StatPoolRefOverflowFlushes = 0;
            StatTRSPatchOverflowFlushes = 0;
            StatChunkOverflowFlushes = 0;
            StatColorOverflowFlushes = 0;
#if DEBUG
            DebugUploadHistory.Clear();
            DebugResizedThisFrame = false;
            DebugTRSPatchesDispatchedPreDiag = 0;
#endif
            // resize pools/chunks if needed (replayed writes stage more data)
            var committedBRG = _brg;
            CommitDeferredWrites();
            if (!_chunkSystemInitialized || !ReferenceEquals(_brg, committedBRG)) return;

            // sig buffer must be ready before matrix compute or TRS patches
            FlushSignatureUploads();

            // flush tracked staging from all registered trackers (patches, colors)
            // runs after resize/sig so buffers are valid, before GPU upload dispatch
            for (int i = 0; i < _registrations.Count; i++)
                _registrations[i].FlushToCore();

            // instance uploads - patches override on top
            FlushInstanceUploads();

            FlushPoolRefUploads();

            if (_perInstanceColorEnabled)
                FlushColorUploads();

            FlushChunkMetadataUploads();

            // SH light probe uploads
            _lightProbes?.Tick();

            // batched fade state resets (one dispatch per view)
            if (_stagedFadeResets.Length > 0)
            {
                // one SetData regardless of view count, then a dispatch per view
                EnsureBatchCmdBuffer(_stagedFadeResets.Length);
                _batchCmdBuffer.SetData(_stagedFadeResets.AsArray(), 0, 0, _stagedFadeResets.Length);
                int fadeCapacity = _poolCapacity * kPoolSize;
                for (int i = 0; i < _viewFadeStateKeys.Count; i++)
                {
                    if (_viewFadeStates.TryGetValue(_viewFadeStateKeys[i], out var fadeState))
                    {
                        var buf = fadeState.FadeStateBuffer;
                        if (buf != null)
                            GPUScatterInitFadeStates(_batchCmdBuffer, _stagedFadeResets.Length, buf, fadeCapacity);
                    }
                }
            }

            _stagedFadeResets.Clear();
            _fadeEpoch++;

            FlushTRSPatchUploads();

            // must precede recompute: recompute skips the cull write for sig < 0
            FlushSigOverrideUploads();

            // recompute ONLY slots patched this flush (consume-once: the instance buffer holds raw position only until
            // the matrix kernel overwrites it with bounds-center). PrevM was already snapshotted at patch time, so always preserve.
            if (_movedThisFrame.IsCreated && _movedThisFrameCount > 0)
            {
                unsafe
                {
                    // size to the max and shrink after, growing Length memclears the gathered slots
                    _recomputeScratch.ResizeUninitialized(_movedThisFrameCount);
                    int recompute = BRGBurstHelpers.GatherFlaggedSlots(_ptrMovedThisFrame, _ptrSlotNeedsMatrix,
                        _recomputeScratch.GetUnsafePtr(), _movedThisFrameCount);
                    _recomputeScratch.Length = recompute;

                    // flags stay set when the dispatch bails so the next flush retries
                    if (recompute > 0
                        && GPUComputeMatricesFromTRSBatched(_recomputeScratch.AsArray(), recompute, kPrevMPreserve))
                        BRGBurstHelpers.ClearSlotFlags(_recomputeScratch.GetUnsafeReadOnlyPtr(), _ptrSlotNeedsMatrix, recompute);
                }
            }

#if UNITY_EDITOR
            DebugUploadValidationTick();
            OnPostFlushStagedUploads?.Invoke();
#endif
        }

        /// <summary>
        /// Settle motion vectors for moved slots. Called once per frame in SystemUpdate,
        /// AFTER the final FlushStagedUploads, so all TRS patches are guaranteed dispatched.
        /// </summary>
        private unsafe void SettleMotionVectors()
        {
            // settle previous frame's moved slots, the filter must precede the dispatch or still-moving slots lose PrevM
            if (_settleList.IsCreated && _settleList.Length > 0)
            {
                if (_movedThisFrameCount > 0)
                {
                    int kept = BRGBurstHelpers.CompactUnflaggedSlots(_settleList.GetUnsafePtr(),
                        _ptrSlotMovedThisFrame, _settleList.Length);
                    _settleList.Length = kept;
                }

                if (_settleList.Length > 0)
                    GPUSettleMotionVectors(_settleList.AsArray(), _settleList.Length);
            }

            // targeted clear: reset moved flags before clearing the list
            if (_slotMovedThisFrame.IsCreated && _movedThisFrame.IsCreated)
                BRGBurstHelpers.ClearSlotFlags(_ptrMovedThisFrame, _ptrSlotMovedThisFrame, _movedThisFrameCount);

            // transfer to settle list for next frame, then clear
            if (_settleList.IsCreated) _settleList.Clear();
            if (_movedThisFrame.IsCreated && _movedThisFrameCount > 0)
            {
                _settleList.AddRange(_movedThisFrame.GetSubArray(0, _movedThisFrameCount));
                _movedThisFrameCount = 0;
            }
        }

        #endregion

        #region Animated Crossfade Pool List

        // called once per render cycle after FlushStagedUploads, no-op until membership changes
        private void RebuildAnimatedCrossfadePoolList()
        {
            if (!_chunkSystemInitialized || !_animatedPoolListDirty)
                return;
            _animatedPoolListDirty = false;

            _animatedCrossfadePools.Clear();

            if (_anyPrototypeUsesAnimatedCrossfade)
            {
                for (int a = 0; a < _allocatedCount; a++)
                {
                    int c = _activeChunks[a];
                    if (!_chunkHasAnimatedCrossfade[c]) continue;

                    // add all pools
                    var chunk = _chunks[c];
                    int poolBase = c * _maxPoolRefsPerChunk;
                    for (int i = 0; i < chunk.poolCount; i++)
                    {
                        int poolIdx = _chunkPools[poolBase + i];
                        if (poolIdx >= 0) _animatedCrossfadePools.Add(poolIdx);
                    }
                }
            }

            // upload to GPU buffer
            int count = _animatedCrossfadePools.Length;
            if (count > 0)
            {
                if (_animatedPoolsBuffer == null || count > _animatedPoolsBufferCapacity)
                {
                    _animatedPoolsBuffer?.Dispose();
                    _animatedPoolsBufferCapacity = math.max(count, math.max(_animatedPoolsBufferCapacity * 2, 64));
                    _animatedPoolsBuffer = new GraphicsBuffer(
                        GraphicsBuffer.Target.Structured,
                        _animatedPoolsBufferCapacity,
                        sizeof(int));
                }
                _animatedPoolsBuffer.SetData(_animatedCrossfadePools.AsArray(), 0, 0, count);
            }
        }

        #endregion

        #region Instance Transform API

        /// <summary>
        /// Apply ForcePositiveScale / FlipWinding logic for a scale change. Returns the
        /// (possibly corrected) scale. Called from StageTRSPatch and BulkStageTRSPatches.
        /// </summary>
        internal unsafe float3 ProcessScaleFlip(int globalSlotIndex, float3 scale)
        {
            if (_cachedNegativeScaleMode == NegativeScaleMode.ForcePositiveScale
                && scale.x * scale.y * scale.z < 0f)
                scale.x = -scale.x;

            if (_cachedNegativeScaleMode == NegativeScaleMode.FlipWinding
                && _ptrSlotFlipped != null && _ptrProtoFlipCounts != null)
            {
                bool wasFlipped = _ptrSlotFlipped[globalSlotIndex];
                bool nowFlipped = scale.x * scale.y * scale.z < 0f;
                if (wasFlipped != nowFlipped)
                {
                    int enc = _ptrSlotProtoIndex[globalSlotIndex];
                    int protoIdx = enc <= -2 ? -(enc + 2) : enc; // decode disabled slots
                    if (protoIdx >= 0 && protoIdx < _protoFlipCounts.Length)
                    {
                        if (nowFlipped)
                        {
                            int oldFlip = _ptrProtoFlipCounts[protoIdx];
                            _ptrProtoFlipCounts[protoIdx] = oldFlip + 1;
                            if (oldFlip == 0) { _pendingProtoResizes.Add(protoIdx); RequestBatchRebuild(BatchRebuildScope.IncrementalFlush); }
                            if (_ptrProtoFlipCountHWM != null && protoIdx < _protoFlipCountHWM.Length
                                && _ptrProtoFlipCounts[protoIdx] > _ptrProtoFlipCountHWM[protoIdx])
                            {
                                _ptrProtoFlipCountHWM[protoIdx] = math.max(
                                    _ptrProtoFlipCounts[protoIdx] + _ptrProtoFlipCounts[protoIdx] / 4,
                                    _ptrProtoFlipCounts[protoIdx] + 64);
                                _pendingProtoResizes.Add(protoIdx);
                                RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                            }
                        }
                        else
                        {
                            _ptrProtoFlipCounts[protoIdx] = math.max(0, _ptrProtoFlipCounts[protoIdx] - 1);
                        }
                        _ptrSlotFlipped[globalSlotIndex] = nowFlipped;
                    }
                }
            }
            return scale;
        }

        // scratch for the matrix gather path
        private NativeArray<GPUTRSPatchEntry> _gatherEntries;
        private NativeArray<int> _gatherSlots;
        private NativeArray<int> _gatherFlipChanged;

        private void EnsureGatherScratch(int count)
        {
            if (_gatherEntries.IsCreated && _gatherEntries.Length >= count) return;

            int cap = math.max(count, math.max(_gatherEntries.IsCreated ? _gatherEntries.Length * 2 : 0, 256));
            _gatherEntries.DisposeIfCreated();
            _gatherSlots.DisposeIfCreated();
            _gatherFlipChanged.DisposeIfCreated();
            _gatherEntries = new NativeArray<GPUTRSPatchEntry>(cap, Allocator.Persistent);
            _gatherSlots = new NativeArray<int>(cap, Allocator.Persistent);
            _gatherFlipChanged = new NativeArray<int>(cap, Allocator.Persistent);
        }

        // stage TRS patches from world matrices. pairs.x indexes matrices, pairs.y is the global slot
        internal unsafe void StageTRSPatchesFromMatrices(
            NativeArray<Matrix4x4> matrices, NativeArray<int2> pairs, int pairCount)
        {
            if (!_chunkSystemInitialized || pairCount <= 0) return;
            if (pairCount > pairs.Length || _ptrSlotProtoIndex == null) return;

            EnsureGatherScratch(pairCount);

            bool flipWinding = _cachedNegativeScaleMode == NegativeScaleMode.FlipWinding
                && _ptrSlotFlipped != null && _ptrProtoFlipCounts != null;
            int flipChangedCount = 0;

            int count = BRGBurstHelpers.GatherTRSFromMatrices(
                (float4x4*)matrices.GetUnsafeReadOnlyPtr(),
                (int2*)pairs.GetUnsafeReadOnlyPtr(), pairCount,
                _ptrSlotProtoIndex, _totalSlots,
                _cachedNegativeScaleMode == NegativeScaleMode.ForcePositiveScale,
                flipWinding, _ptrSlotFlipped,
                (GPUTRSPatchEntry*)_gatherEntries.GetUnsafePtr(),
                (int*)_gatherSlots.GetUnsafePtr(),
                (int*)_gatherFlipChanged.GetUnsafePtr(), ref flipChangedCount);

            for (int i = 0; i < flipChangedCount; i++)
                ApplyFlipTransition(_gatherFlipChanged[i]);

            // flip state is already resolved above
            BulkStageTRSPatches(_gatherEntries, _gatherSlots, count, skipFlipProcessing: true);
        }

        // proto-side half of a flip transition - _slotFlipped is already updated by the gather
        private unsafe void ApplyFlipTransition(int globalSlotIndex)
        {
            int protoIdx = _ptrSlotProtoIndex[globalSlotIndex];
            if (protoIdx < 0 || protoIdx >= _protoFlipCounts.Length) return;

            if (!_ptrSlotFlipped[globalSlotIndex])
            {
                _ptrProtoFlipCounts[protoIdx] = math.max(0, _ptrProtoFlipCounts[protoIdx] - 1);
                return;
            }

            int oldFlip = _ptrProtoFlipCounts[protoIdx];
            _ptrProtoFlipCounts[protoIdx] = oldFlip + 1;
            if (oldFlip == 0) { _pendingProtoResizes.Add(protoIdx); RequestBatchRebuild(BatchRebuildScope.IncrementalFlush); }
            if (_ptrProtoFlipCountHWM != null && protoIdx < _protoFlipCountHWM.Length
                && _ptrProtoFlipCounts[protoIdx] > _ptrProtoFlipCountHWM[protoIdx])
            {
                _ptrProtoFlipCountHWM[protoIdx] = math.max(
                    _ptrProtoFlipCounts[protoIdx] + _ptrProtoFlipCounts[protoIdx] / 4,
                    _ptrProtoFlipCounts[protoIdx] + 64);
                _pendingProtoResizes.Add(protoIdx);
                RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
            }
        }

        // patch-based instance update: append-only, caller (tracker) handles dedup
        // uses unsafe pointers to bypass NativeArray safety checks in this hot path
        private unsafe void StageTRSPatch(int globalSlotIndex, uint flags, float3 pos, float4 rot, float3 scale)
        {
            if (!_chunkSystemInitialized) return;

            if (globalSlotIndex < 0 || globalSlotIndex >= _totalSlots) return;
            if (_ptrSlotProtoIndex[globalSlotIndex] < 0) return; // slot not in use
            StampPoolStagedFrames(globalSlotIndex / kPoolSize);

            if ((flags & 4u) != 0)
                scale = ProcessScaleFlip(globalSlotIndex, scale);

            if (_trsPatchWriteCursor >= _trsPatchStagingCapacity)
            {
                StatTRSPatchOverflowFlushes++;
                FlushInstanceUploads();
                FlushTRSPatchUploads();
            }

            _ptrTRSPatchSlotIndices[_trsPatchWriteCursor] = globalSlotIndex;
            _ptrTRSPatchEntries[_trsPatchWriteCursor++] = new GPUTRSPatchEntry
            {
                slotIndex = (uint)globalSlotIndex,
                flags = flags,
                position = pos,
                rotation = rot,
                scale = scale
            };
        }

        // stage a sig override for enable/disable via separate scatter write kernel.
        // does not go through the _slotProtoIndex guard - caller is responsible for state management.
        private void StageSigOverride(int globalSlotIndex, int sigOverride)
        {
            if (!_chunkSystemInitialized) return;
            if (globalSlotIndex < 0 || globalSlotIndex >= _totalSlots) return;
            StampPoolStagedFrames(globalSlotIndex / kPoolSize);

            if (_sigOverrideStagingWriteCursor >= kSigOverrideStagingCapacity)
            {
                FlushInstanceUploads();
                FlushSigOverrideUploads();
            }

            _sigOverrideStagingCpuArray[_sigOverrideStagingWriteCursor++] = new GPUSigOverrideEntry
            {
                slotIndex = (uint)globalSlotIndex,
                sigIdx = sigOverride
            };
        }

        private void FlushSigOverrideUploads()
        {
            int count = _sigOverrideStagingWriteCursor;
            if (count <= 0) return;
#if UNITY_EDITOR
            using var _fs = s_MarkerFlushSigOverrides.Auto();
#endif

            _sigOverrideStagingBuffer.SetData(_sigOverrideStagingCpuArray, 0, 0, count);
            GPUScatterWriteSigOverrides(_sigOverrideStagingBuffer, count);
#if UNITY_EDITOR
            DebugMirrorApplySigOverrides(count);
#endif
            _sigOverrideStagingWriteCursor = 0;
        }

        private void GPUScatterWriteSigOverrides(GraphicsBuffer src, int count)
        {
            if (_scatterWriteSigOverridesKernel < 0 || uploadShader == null || count <= 0) return;
            uploadShader.SetBuffer(_scatterWriteSigOverridesKernel, _ID_SigOverrideSrc, src);
            uploadShader.SetBuffer(_scatterWriteSigOverridesKernel, _ID_UploadInstanceDst, _instanceBuffer);
            uploadShader.SetInt(_ID_SigOverrideCount, count);
            DispatchSafe(uploadShader, _scatterWriteSigOverridesKernel, (count + 255) / 256);
        }

        /// <summary>Set position only. Direct usage of this method is not protected against multiple
        /// instance manipulations per frame. Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void SetInstancePosition(int globalSlotIndex, float3 position)
            => StageTRSPatch(globalSlotIndex, 1u, position, default, default);

        /// <summary>Set rotation only. Direct usage of this method is not protected against multiple
        /// instance manipulations per frame. Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void SetInstanceRotation(int globalSlotIndex, quaternion rotation)
            => StageTRSPatch(globalSlotIndex, 2u, default, rotation.value, default);

        /// <summary>Set scale only. Direct usage of this method is not protected against multiple
        /// instance manipulations per frame. Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void SetInstanceScale(int globalSlotIndex, float3 scale)
            => StageTRSPatch(globalSlotIndex, 4u, default, default, scale);

        /// <summary>Set position and rotation. Direct usage of this method is not protected against multiple
        /// instance manipulations per frame. Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void MoveAndRotateInstance(int globalSlotIndex, float3 position, quaternion rotation)
            => StageTRSPatch(globalSlotIndex, 3u, position, rotation.value, default);

        /// <summary>
        /// Set full TRS. Light probes are not re-sampled - call SampleInstanceLightProbe if needed.
        /// Direct usage of this method is not protected against multiple instance manipulations per frame.
        /// Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html
        /// </summary>
        public void MoveInstance(int globalSlotIndex, float3 newPosition, quaternion newRotation, float3 newScale)
            => StageTRSPatch(globalSlotIndex, 7u, newPosition, newRotation.value, newScale);

        /// <summary>Re-sample light probes for an instance. Not called automatically by move APIs.</summary>
        public void SampleInstanceLightProbe(int globalSlotIndex, float3 position)
        {
            if (_lightProbes == null || !_chunkSystemInitialized) return;

            int totalSlots = _poolCapacity * kPoolSize;
            if (globalSlotIndex < 0 || globalSlotIndex >= totalSlots) return;

            int protoIdx = _slotProtoIndex[globalSlotIndex];
            if (protoIdx < 0) return;

            var inst = new InstanceData
            {
                position = position,
                rotation = quaternion.identity,
                scale = new float3(1, 1, 1),
                signatureIndex = protoIdx
            };
            _lightProbes.SampleAndStageSingle(in inst, globalSlotIndex);
        }

        #endregion
    }
}
