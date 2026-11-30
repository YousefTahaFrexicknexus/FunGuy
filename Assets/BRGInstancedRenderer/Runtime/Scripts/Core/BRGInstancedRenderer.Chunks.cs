// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;
#if DEBUG
using Unity.Profiling;
#endif

namespace BRGInstancedRenderer
{
    /// <summary>
    /// Chunk system: allocation, writing, freeing, pool/buffer resize,
    /// fade state management, and GPU buffer copy/init helpers.
    /// </summary>
    public partial class BRGRenderer
    {
        #region Types & Fields

        private bool _chunkSystemInitialized;

        // pool configuration
        private int _poolCapacity;           // current pool buffer capacity
        private int _initialPoolCapacity;    // initial capacity
        private int _initialChunkCapacity;   // initial chunk capacity
        private int _maxPoolRefsPerChunk;    // max pools a single chunk can own

        // pool allocation
        // todo: switch to NativeQueue so freed pools cycle to the back - reduces same-frame reuse hits in InvalidateStagedForPool
        private NativeList<int> _freePools;
        private NativeList<int> _deferredPoolFrees;
        private int _allocatedPoolCount;
        private NativeArray<bool> _poolInUse;
        private NativeArray<uint> _poolStagedFrame; // render cycle when last staged - for invalidation on reuse
        private NativeArray<uint> _poolRmwStagedFrame; // patches/colors/sig overrides only - gates the remove-time flush
        private NativeArray<int> _poolOccupancy;    // per-pool live instance count
        private NativeArray<int> _poolToChunk;  //pool index -> owning chunk ID. used for RemoveInstance()

        // chunk slot management
        private int _maxChunks;
        private NativeQueue<int> _freeChunkSlots;
        private NativeArray<bool> _chunkSlotActive;
        private NativeArray<bool> _chunkEnabled;     // user-togglable per-chunk enable
        private NativeArray<int> _chunkGeneration;   // ABA prevention: incremented on free
        private static int s_nextChunkGeneration;
        private int _allocatedCount;         // current active chunk count
        private int _chunkHighWaterMark;     // max(chunkId)+1, bounds GPU dispatch

        // compacted active chunk list
        private NativeArray<int> _activeChunks;         // [0.._allocatedCount) = active chunk IDs
        private NativeArray<int> _chunkIdToActiveIndex;  // chunkId -> index in _activeChunks

        // per-chunk data
        private NativeArray<ChunkData> _chunks;
        private GraphicsBuffer _chunkBuffer;
        // pool list per chunk; freed slots become -1 sentinels for InstanceLink stability
        private NativeArray<int> _chunkPools;
        private GraphicsBuffer _poolRefBuffer;

        // gpu instance data
        private GraphicsBuffer _instanceBuffer;          // InstanceInput (4B) - sigDensityPacked
        private GraphicsBuffer _instanceRotScaleBuffer;  // InstanceRotationScale (40B) - TRS
        private GraphicsBuffer _matrixBuffer;            // float3x4 matrices for rendering

        // test accessors
        public GraphicsBuffer InstanceBuffer => _instanceBuffer;
        public GraphicsBuffer InstanceRotScaleBuffer => _instanceRotScaleBuffer;
        public GraphicsBuffer PoolRefBuffer => _poolRefBuffer;
        public GraphicsBuffer ChunkBuffer => _chunkBuffer;
        public int MaxPoolRefsPerChunk => _maxPoolRefsPerChunk;
        public int ColorRegionByteOffset => _colorRegionByteOffset;
        public bool PerInstanceColorEnabled => _perInstanceColorEnabled;

        // reusable buffers for WriteChunk
        private NativeArray<GPUStagedInstanceData> _writeChunkGpuBuffer;
        private NativeArray<ChunkWriteResult> _chunkWriteResult;
        private NativeArray<int> _flipFirstScratch;

        // the fused job needs assigned containers even when the per-proto arrays are disposed,
        // the has*/track* flags gate every read so these are never indexed
        private NativeArray<int> _protoStandInCascade;
        private NativeArray<float> _protoStandInDist;
        private NativeArray<uint> _protoStandInMask;
        private NativeArray<int> _protoStandInFlipCounts;

        // shared across all counter resets
        private static readonly uint[] kCounterResetData = new uint[] { 0, 1, 1, 0 };
        
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct GPUChunk
        {
            public float2 boundsMinXZ;
            public float2 boundsMaxXZ;
            public float boundsMinY;
            public float boundsMaxY;
            public uint poolRefStart;
            public uint poolCount;
            public float cullDistanceSq;
            public float instanceCullDistanceSq;
        }

        private struct ChunkData
        {
            public int instanceCount;
            public int poolCount;        // length of stable pool list (includes -1 holes)
            public Bounds bounds;
            public float cullDistanceSq;
            public float shadowDistanceSq;
            // false whenever any caster here is unlimited, so the per-view distance cannot re-enable the gate
            public bool anyProtoUsesSceneShadowDistance;
            public uint maxShadowCascade;
            public float instanceCullDistanceSq;
            public bool isWritten;

            // set only when every caster proto in the chunk opted in; padding is the widest of them
            public bool useImproperShadowFrustumCulling;
            public float improperShadowFrustumPadding;
        }

        // per-prototype instance counts
        private NativeArray<int> _protoInstanceCounts;
        private NativeArray<int> _protoInstanceCountHWM;  //max instances ever seen per proto

        // per-prototype flipped instance counts
        private NativeArray<int> _protoFlipCounts;
        private NativeArray<int> _protoFlipCountHWM;
        private NativeArray<int> _chunkProtoBreakdown; // per-chunk per-prototype instance counts
        private int _protoBreakdownStride; // row width of _chunkProtoBreakdown
        private NativeArray<bool> _chunkHasAnimatedCrossfade; // per-chunk flag for animated crossfade
        private NativeArray<uint> _chunkLayerMask; // per-chunk: bit N = layer N has instances in this chunk

        //used to find which slots in pools are empty
        //bit set = slot occupied. free slot = tzcnt(~mask)
        //[pool0 mask0][pool0 mask1]...[pool1 mask0]...
        private NativeArray<ulong> _poolSlotMask;

        // index into chunk's pool list to start scanning for free space
        private NativeArray<int> _chunkFirstFreePoolHint;

        //global instance slot index -> prototype index
        private NativeArray<int> _slotProtoIndex;
        private NativeArray<bool> _slotFlipped;

        // 44B staged instance data - matches GPU StagedInstance struct
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        internal struct GPUStagedInstanceData
        {
            public float3 position;
            public float4 rotation;
            public float3 scale;
            public uint sigDensityPacked; // [0:15] signatureIndex (0xFFFF = invalid), [16:31] densityHash as uint16

            public static uint Pack(int signatureIndex, float densityHash)
            {
                uint sigBits = signatureIndex < 0 ? 0xFFFFu : (uint)signatureIndex & 0xFFFFu;
                uint denBits = (uint)(densityHash * 65535f + 0.5f) & 0xFFFFu;
                return sigBits | (denBits << 16);
            }
        }

        // 4B live instance data - matches GPU InstanceInput struct
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct GPUInstanceData
        {
            public uint sigDensityPacked;
        }

        // 40B TRS - matches GPU InstanceRotationScale struct
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct GPUInstanceRotScaleData
        {
            public float4 rotation;
            public float3 scale;
            public float3 position;
        }

        internal static readonly int kGPUInstanceDataStride = UnsafeUtility.SizeOf<GPUInstanceData>();
        internal static readonly int kGPUStagedInstanceDataStride = UnsafeUtility.SizeOf<GPUStagedInstanceData>();
        internal static readonly int kGPUInstanceRotScaleStride = UnsafeUtility.SizeOf<GPUInstanceRotScaleData>();

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private struct PackInstanceDataJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<InstanceData> instances;
            public int srcOffset;  // offset into instances array
            [ReadOnly] public bool forcePositiveScale;

            [NativeDisableContainerSafetyRestriction] [NativeDisableParallelForRestriction] [WriteOnly]
            public NativeArray<GPUStagedInstanceData> gpuBuffer;

            public void Execute(int i)
            {
                var inst = instances[srcOffset + i];
                var s = inst.scale;
                if (forcePositiveScale && s.x * s.y * s.z < 0f) s.x = -s.x;

                gpuBuffer[i] = new GPUStagedInstanceData
                {
                    position = inst.position,
                    rotation = inst.rotation.value,
                    scale = s,
                    sigDensityPacked = GPUStagedInstanceData.Pack(inst.signatureIndex, BRGBurstHelpers.StableDensityHash(inst.position))
                };
            }
        }

        // per-chunk reductions the job cannot apply directly, drained by ExecuteChunkWrite
        private struct ChunkWriteResult
        {
            public int maxCascades;
            public float maxDist;
            public bool anyUnlimited;
            public bool anyScene;
            public float improperFrustumPadding;
            public bool improperFrustumOptIn;
            public bool improperFrustumOptOut;
            public int flipFirstCount;
            public int tailClearOffset;
            public int tailClearCount;
        }

        // running improper-frustum reduction over a chunk's caster protos
        private struct ImproperFrustumAccum
        {
            public float padding;
            public bool optIn;
            public bool optOut;
        }

        [BurstCompile(OptimizeFor = OptimizeFor.Performance)]
        private struct FusedChunkWriteJob : IJob
        {
            [ReadOnly] public NativeArray<InstanceData> instances;
            [ReadOnly] public NativeArray<int> chunkPools;

            // per-prototype shadow data
            [ReadOnly] public NativeArray<int> prototypeMaxShadowCascade;
            [ReadOnly] public NativeArray<float> prototypeMaxShadowDistance;
            [ReadOnly] public NativeArray<uint> prototypeShadowMaskCache;
            [ReadOnly] public NativeArray<float> prototypeImproperShadowFrustumPadding;

            [WriteOnly] public NativeArray<GPUStagedInstanceData> gpuBuffer;
            [WriteOnly] public NativeArray<uint> dstSlots; // live slot per gpuBuffer entry
            [WriteOnly] public NativeArray<int> slotProtoIndex;
            [WriteOnly] public NativeArray<bool> slotFlipped;
            [WriteOnly] public NativeArray<int> flipFirstScratch;
            [WriteOnly] public NativeArray<ChunkWriteResult> result;
            [WriteOnly] public NativeArray<int> poolOccupancy;
            [WriteOnly] public NativeArray<ulong> poolSlotMask;

            public NativeArray<int> chunkProtoBreakdown;
            public NativeArray<int> protoFlipCounts;

            public int count;
            public int poolCount;
            public int poolBaseIdx;
            public int breakdownBase;
            public int protoCount;

            public bool forcePositiveScale;
            public bool writeSlotFlipped;
            public bool trackProtoCounts;
            public bool trackProtoFlipCounts;
            public bool hasBreakdown;
            public bool clearBreakdown;
            public bool computeFlipBit;
            public bool hasCascadeData;
            public bool hasDistData;
            public bool hasImproperFrustumData;

            public void Execute()
            {
                if (clearBreakdown)
                {
                    for (int i = 0; i < protoCount; i++)
                        chunkProtoBreakdown[breakdownBase + i] = 0;
                }

                int maxCascades = 0;
                float maxDist = 0f;
                bool anyUnlimited = false;
                bool anyScene = false;
                bool cascadeMaxed = false;
                var improperFrustum = new ImproperFrustumAccum { padding = 0f, optIn = false, optOut = false };
                int flipFirstCount = 0;
                int tailClearOffset = 0;
                int tailClearCount = 0;

                int remaining = count;
                int srcIdx = 0;

                // proto-keyed work is applied per run, not per instance
                int runPi = -1;
                int runCount = 0;
                int runFlipped = 0;

                for (int p = 0; p < poolCount; p++)
                {
                    int poolIdx = chunkPools[poolBaseIdx + p];
                    int slotsFilled = math.min(remaining, kPoolSize);
                    int slotBase = poolIdx * kPoolSize;

                    poolOccupancy[poolIdx] = slotsFilled;
                    poolSlotMask[poolIdx] = slotsFilled > 0 ? (1UL << slotsFilled) - 1UL : 0UL;

                    for (int s = 0; s < slotsFilled; s++)
                    {
                        var inst = instances[srcIdx + s];
                        int pi = inst.signatureIndex;
                        var rawScale = inst.scale;

                        // pack may negate x, the flip test needs the original sign
                        var packScale = rawScale;
                        if (forcePositiveScale && packScale.x * packScale.y * packScale.z < 0f)
                            packScale.x = -packScale.x;

                        gpuBuffer[srcIdx + s] = new GPUStagedInstanceData
                        {
                            position = inst.position,
                            rotation = inst.rotation.value,
                            scale = packScale,
                            sigDensityPacked = GPUStagedInstanceData.Pack(pi, BRGBurstHelpers.StableDensityHash(inst.position))
                        };
                        dstSlots[srcIdx + s] = (uint)(slotBase + s);

                        slotProtoIndex[slotBase + s] = pi;

                        bool flipped = false;
                        if (computeFlipBit)
                            flipped = rawScale.x * rawScale.y * rawScale.z < 0f;
                        if (writeSlotFlipped)
                            slotFlipped[slotBase + s] = flipped;

                        if (pi != runPi)
                        {
                            FlushRun(runPi, runCount, runFlipped, ref maxCascades, ref maxDist,
                                ref anyUnlimited, ref anyScene, ref cascadeMaxed, ref improperFrustum, ref flipFirstCount);
                            runPi = pi;
                            runCount = 0;
                            runFlipped = 0;
                        }
                        runCount++;
                        if (flipped) runFlipped++;
                    }

                    for (int s = slotsFilled; s < kPoolSize; s++)
                    {
                        slotProtoIndex[slotBase + s] = -1;
                        if (writeSlotFlipped) slotFlipped[slotBase + s] = false;
                    }

                    if (slotsFilled < kPoolSize)
                    {
                        tailClearOffset = slotBase + slotsFilled;
                        tailClearCount = kPoolSize - slotsFilled;
                    }

                    remaining -= slotsFilled;
                    srcIdx += slotsFilled;
                }

                FlushRun(runPi, runCount, runFlipped, ref maxCascades, ref maxDist,
                    ref anyUnlimited, ref anyScene, ref cascadeMaxed, ref improperFrustum, ref flipFirstCount);

                result[0] = new ChunkWriteResult
                {
                    maxCascades = maxCascades,
                    maxDist = maxDist,
                    anyUnlimited = anyUnlimited,
                    anyScene = anyScene,
                    improperFrustumPadding = improperFrustum.padding,
                    improperFrustumOptIn = improperFrustum.optIn,
                    improperFrustumOptOut = improperFrustum.optOut,
                    flipFirstCount = flipFirstCount,
                    tailClearOffset = tailClearOffset,
                    tailClearCount = tailClearCount,
                };
            }

            // called at each run boundary and once after the pool loop
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private void FlushRun(int pi, int n, int nFlipped, ref int maxCascades, ref float maxDist,
                ref bool anyUnlimited, ref bool anyScene, ref bool cascadeMaxed,
                ref ImproperFrustumAccum improperFrustum, ref int flipFirstCount)
            {
                if (pi < 0 || n == 0) return;

                if (trackProtoCounts && hasBreakdown && pi < protoCount)
                    chunkProtoBreakdown[breakdownBase + pi] += n;

                if (!cascadeMaxed && hasCascadeData
                    && pi < prototypeMaxShadowCascade.Length && pi < prototypeShadowMaskCache.Length)
                {
                    if (prototypeShadowMaskCache[pi] != 0)
                    {
                        int c = prototypeMaxShadowCascade[pi];
                        if (c > maxCascades) maxCascades = c;
                        if (maxCascades >= 4) cascadeMaxed = true;
                    }
                }

                // non-casters carry maxShadowDistance 0, which would read as "unlimited" and disable the
                // whole chunk gate, so skip them here exactly as the cascade and frustum blocks do
                if (hasDistData && !anyUnlimited && pi < prototypeMaxShadowDistance.Length
                    && pi < prototypeShadowMaskCache.Length && prototypeShadowMaskCache[pi] != 0)
                {
                    float d = prototypeMaxShadowDistance[pi];
                    if (d == kUseSceneShadowDistance) anyScene = true;
                    else if (d <= 0f) anyUnlimited = true;
                    else if (d > maxDist) maxDist = d;
                }

                // non-casters are irrelevant to the shadow test, so they neither opt in nor veto
                if (hasImproperFrustumData && !improperFrustum.optOut
                    && pi < prototypeImproperShadowFrustumPadding.Length && pi < prototypeShadowMaskCache.Length
                    && prototypeShadowMaskCache[pi] != 0)
                {
                    float pad = prototypeImproperShadowFrustumPadding[pi];
                    if (pad < 0f) improperFrustum.optOut = true;
                    else
                    {
                        improperFrustum.optIn = true;
                        improperFrustum.padding = math.max(improperFrustum.padding, pad);
                    }
                }

                if (trackProtoFlipCounts && nFlipped > 0 && pi < protoCount)
                {
                    int oldFlip = protoFlipCounts[pi];
                    protoFlipCounts[pi] = oldFlip + nFlipped;
                    if (oldFlip == 0)
                        flipFirstScratch[flipFirstCount++] = pi;
                }
            }
        }

        #endregion

        #region Public Properties

        public int MaxInstancesPerChunk
        {
            get
            {
                if (_chunkSystemInitialized)
                    return _maxPoolRefsPerChunk * kPoolSize;
                return Config.maxPoolRefsPerChunk * kPoolSize;
            }
        }

        public bool ChunkSystemInitialized => _chunkSystemInitialized;

        public int PoolCapacity => _poolCapacity;
        
        public int PoolSize => kPoolSize;

        public int GetChunkPoolCount(int chunkId)
        {
            if (!_chunkSystemInitialized || chunkId < 0 || chunkId >= _chunks.Length) return 0;
            return _chunks[chunkId].poolCount;
        }

        // returns -1 for hole positions (pool was freed but position retained for link stability)
        public int GetChunkPoolIndex(int chunkId, int localPoolIdx)
        {
            if (!_chunkSystemInitialized || chunkId < 0 || chunkId >= _chunks.Length) return -1;
            if (localPoolIdx < 0 || localPoolIdx >= _chunks[chunkId].poolCount) return -1;
            return _chunkPools[chunkId * _maxPoolRefsPerChunk + localPoolIdx];
        }

        public int GetPoolOccupancy(int globalPoolIndex)
        {
            if (!_chunkSystemInitialized || globalPoolIndex < 0 || globalPoolIndex >= _poolOccupancy.Length) return 0;
            return _poolOccupancy[globalPoolIndex];
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool IsPoolSlotOccupied(int globalPoolIndex, int localSlot)
            => (_poolSlotMask[globalPoolIndex] & (1UL << localSlot)) != 0;

        #endregion

        #region Initialization

        // called automatically on first AllocateChunk()
        private void InitializeChunkSystem()
        {
            if (_chunkSystemInitialized) return;
            
            int maxChunks = math.max(16, Config.initialChunkCount);
            int ps = kPoolSize;

            _maxChunks = maxChunks;
            _initialChunkCapacity = maxChunks;
            _maxPoolRefsPerChunk = Config.maxPoolRefsPerChunk;
            // ExecuteChunkWrite reserves one contiguous staging run per chunk, so a full chunk must fit
            if (_maxPoolRefsPerChunk * ps > kInstanceStagingCapacity)
            {
                int clamped = kInstanceStagingCapacity / ps;
                Debug.LogError($"BRGInstancedRenderer: maxPoolRefsPerChunk {_maxPoolRefsPerChunk} exceeds instance staging capacity, clamping to {clamped}");
                _maxPoolRefsPerChunk = clamped;
            }

            int initPoolCount = math.max(16, Config.initialPoolCapacity);
            _poolCapacity = initPoolCount;
            _initialPoolCapacity = initPoolCount;
            
            _freeChunkSlots = new NativeQueue<int>(Allocator.Persistent);
            _chunkSlotActive = new NativeArray<bool>(maxChunks, Allocator.Persistent);
            _chunkEnabled = new NativeArray<bool>(maxChunks, Allocator.Persistent);
            _chunkGeneration = new NativeArray<int>(maxChunks, Allocator.Persistent);
            _activeChunks = new NativeArray<int>(maxChunks, Allocator.Persistent);
            _visibilitySlotCapacity = maxChunks;
            _shadowActiveChunks = new NativeArray<int>(maxChunks, Allocator.Persistent);
            _shadowActiveCount = 0;
            _shadowChunksDirty = true;
            _cpuVisibleChunkIdsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxChunks, sizeof(int));
            _chunkIdToActiveIndex = new NativeArray<int>(maxChunks, Allocator.Persistent);
            unsafe { UnsafeUtility.MemSet(_chunkIdToActiveIndex.GetUnsafePtr(), 0xFF, maxChunks * sizeof(int)); } // -1 = inactive
            _chunks = new NativeArray<ChunkData>(maxChunks, Allocator.Persistent);
            _chunkPools = new NativeArray<int>(maxChunks * _maxPoolRefsPerChunk, Allocator.Persistent);
            unsafe { UnsafeUtility.MemSet(_chunkPools.GetUnsafePtr(), 0xFF, _chunkPools.Length * sizeof(int)); }

            for (int i = 0; i < maxChunks; i++)
                _freeChunkSlots.Enqueue(i);
            _allocatedCount = 0;
            _chunkHighWaterMark = 0;
        #if DEBUG
            _totalInstanceCount = 0;
        #endif
            int protoCount = _renderSignatures.Count;
            // stride 0 stays 0: the culling paths use it as the no-protos-yet guard
            _protoBreakdownStride = protoCount == 0 ? 0 : math.max(16, math.ceilpow2(protoCount));
            _chunkProtoBreakdown.DisposeIfCreated();
            // min length 1: EnsureProtoBreakdownStride requires IsCreated to grow the stride later
            _chunkProtoBreakdown = new NativeArray<int>(math.max(1, maxChunks * _protoBreakdownStride), Allocator.Persistent);
            _chunkHasAnimatedCrossfade = new NativeArray<bool>(maxChunks, Allocator.Persistent);
            _chunkLayerMask = new NativeArray<uint>(maxChunks, Allocator.Persistent);
            _animatedCrossfadePools = new NativeList<int>(64, Allocator.Persistent);
            // per-proto instance/flip arrays are owned by EnsureProtoArrayCapacity
            EnsureProtoArrayCapacity(protoCount);

            // seed free pool stack
            _freePools = new NativeList<int>(_poolCapacity, Allocator.Persistent);
            for (int i = _poolCapacity - 1; i >= 0; i--)
                _freePools.Add(i);
            _deferredPoolFrees = new NativeList<int>(64, Allocator.Persistent);
            _poolInUse = new NativeArray<bool>(_poolCapacity, Allocator.Persistent);
            _poolStagedFrame = new NativeArray<uint>(_poolCapacity, Allocator.Persistent);
            _poolRmwStagedFrame = new NativeArray<uint>(_poolCapacity, Allocator.Persistent);
            _allocatedPoolCount = 0;

            // incremental instance tracking
            _poolSlotMask = new NativeArray<ulong>(_poolCapacity, Allocator.Persistent);
            _poolOccupancy = new NativeArray<int>(_poolCapacity, Allocator.Persistent);
            _poolToChunk = new NativeArray<int>(_poolCapacity, Allocator.Persistent);
            unsafe { UnsafeUtility.MemSet(_poolToChunk.GetUnsafePtr(), 0xFF, _poolCapacity * sizeof(int)); } // -1 = free
            _chunkFirstFreePoolHint = new NativeArray<int>(maxChunks, Allocator.Persistent);
            _slotProtoIndex = new NativeArray<int>(_poolCapacity * ps, Allocator.Persistent);
            unsafe
            {
                UnsafeUtility.MemSet(_slotProtoIndex.GetUnsafePtr(), 0xFF, _slotProtoIndex.Length * sizeof(int));
            }
            _slotFlipped = new NativeArray<bool>(_poolCapacity * ps, Allocator.Persistent);
            
            // pool reference buffer, each chunk gets _maxPoolRefsPerChunk slots
            int totalPoolRefSlots = maxChunks * _maxPoolRefsPerChunk;

            try
            {
            _poolRefBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, totalPoolRefSlots, sizeof(int));
            _poolRefBuffer.name = "BRGIR_poolRefBuffer";
            _poolRefBuffer.SetData(_chunkPools);

            int totalInstanceSlots = _poolCapacity * ps;
            int instanceStride = kGPUInstanceDataStride;
            int rotScaleStride = kGPUInstanceRotScaleStride;
            int stagedStride = kGPUStagedInstanceDataStride;
            int chunkStride = UnsafeUtility.SizeOf<GPUChunk>();

            // instance data buffer for GPU culling
            _instanceBuffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Structured,
                totalInstanceSlots,
                instanceStride
            );
            _instanceBuffer.name = "BRGIR_instanceBuffer";

            // rotation + scale buffer
            _instanceRotScaleBuffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Structured,
                totalInstanceSlots,
                rotScaleStride
            );
            _instanceRotScaleBuffer.name = "BRGIR_instanceRotScaleBuffer";

            // matrix buffer layout: [O2W * N][W2O * N][PrevM * N][SH AoS (if LP)][Color (if enabled)][SpeedTree (if any)]
            int matrixElements = totalInstanceSlots * 3 * 12;  // 3 matrices per instance (O2W, W2O, PrevM), 12 floats each
            int shElements = LightProbesEnabled ? totalInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
            _perInstanceColorEnabled = Config.enablePerInstanceColor;
            int colorElements = _perInstanceColorEnabled ? totalInstanceSlots : 0; // 1 uint (packed RGBA) per instance

            // speedtree region: allocate only for speedtree prototypes (512 bytes each)
            // count once for sizing; InitSpeedTreeState will assign slots densely
            int initialSpeedTreeCount = 0;
            for (int i = 0; i < (_renderSignatures?.Count ?? 0); i++)
                if (_renderSignatures[i] != null && _renderSignatures[i].speedTreeRendererID != default)
                    initialSpeedTreeCount++;
            int speedTreeElements = initialSpeedTreeCount * kSpeedTreeParamsPerProto;
            _speedTreeRegionByteOffset = (matrixElements + shElements + colorElements) * sizeof(float);

            _matrixBuffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Raw,
                matrixElements + shElements + colorElements + speedTreeElements,
                sizeof(float)
            );
            _matrixBuffer.name = "BRGIR_matrixBuffer";
            // inverted encoding, zero = white
            _colorRegionByteOffset = _perInstanceColorEnabled ? (matrixElements + shElements) * sizeof(float) : 0;
            Shader.SetGlobalFloat(_ID_ColorRegionByteOffset, _colorRegionByteOffset);

            _lightProbes?.Initialize(this, totalInstanceSlots);

            InitSpeedTreeState();

            // reusable buffers for WriteChunk
            int writeBufferSize = _maxPoolRefsPerChunk * ps;
            _writeChunkGpuBuffer = new NativeArray<GPUStagedInstanceData>(writeBufferSize, Allocator.Persistent);
            _chunkWriteResult = new NativeArray<ChunkWriteResult>(1, Allocator.Persistent);
            _protoStandInCascade = new NativeArray<int>(1, Allocator.Persistent);
            _protoStandInDist = new NativeArray<float>(1, Allocator.Persistent);
            _protoStandInMask = new NativeArray<uint>(1, Allocator.Persistent);
            _protoStandInFlipCounts = new NativeArray<int>(1, Allocator.Persistent);

            // staged GPU uploads: CPU -> NativeArray -> staging -> live
            _stagingCapacity = kInstanceStagingCapacity;

            // CPU-side staging array + GPU buffer
            _stagingCpuArray = new NativeArray<GPUStagedInstanceData>(_stagingCapacity, Allocator.Persistent);
            _stagingInstanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _stagingCapacity, stagedStride);
            _stagingInstanceBuffer.name = "BRGIR_StagingInstance";

            // destination slot per staging entry, parallel to _stagingCpuArray
            _stagingDstSlot = new NativeArray<uint>(_stagingCapacity, Allocator.Persistent);
            _stagingDstBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _stagingCapacity, sizeof(uint));
            _stagingDstBuffer.name = "BRGIR_StagingDst";

            _stagingWriteCursor = 0;
            int stagingPrealloc = math.max(64, maxChunks / 4);
            _carryDstSlots = new NativeList<uint>(64, Allocator.Persistent);
            _stagedClears = new NativeList<StagedSlotSet>(stagingPrealloc, Allocator.Persistent);
            _stagedFadeResets = new NativeList<StagedSlotSet>(stagingPrealloc, Allocator.Persistent);
            // per-pool merge bookkeeping for the two slot-set lists. epochs seed at 1 so a
            // pool grown into zero-initialised stamp memory never matches
            _clearCursor = new NativeArray<int>(_poolCapacity, Allocator.Persistent);
            _clearStamp = new NativeArray<uint>(_poolCapacity, Allocator.Persistent);
            _fadeCursor = new NativeArray<int>(_poolCapacity, Allocator.Persistent);
            _fadeStamp = new NativeArray<uint>(_poolCapacity, Allocator.Persistent);
            _clearEpoch = 1;
            _fadeEpoch = 1;
            _poolRefSlotToCursor = new NativeHashMap<int, int>(kPoolRefStagingCapacity, Allocator.Persistent);
            _poolRefStagingCapacity = kPoolRefStagingCapacity;
            _poolRefStagingCpuArray = new NativeArray<int>(_poolRefStagingCapacity, Allocator.Persistent);
            _poolRefDstSlot = new NativeArray<uint>(_poolRefStagingCapacity, Allocator.Persistent);
            _poolRefDstBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _poolRefStagingCapacity, sizeof(uint));
            _poolRefDstBuffer.name = "BRGIR_PoolRefDst";
            _poolRefStagingWriteCursor = 0;
            _stagedChunkIndices = new NativeArray<int>(kChunkStagingCapacity, Allocator.Persistent);
            _stagedChunkData = new NativeArray<GPUChunk>(kChunkStagingCapacity, Allocator.Persistent);
            _chunkSlotToCursor = new NativeHashMap<int, int>(kChunkStagingCapacity, Allocator.Persistent);
            _chunkStagingWriteCursor = 0;
            _stagingChunkBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, kChunkStagingCapacity, chunkStride);
            _stagingChunkBuffer.name = "BRGIR_StagingChunk";
            _stagingChunkIndexBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, kChunkStagingCapacity, sizeof(int));
            _stagingChunkIndexBuffer.name = "BRGIR_StagingChunkIdx";
            _settleList = new NativeList<int>(64, Allocator.Persistent);
            // patch-based move staging, GPU patches only changed TRS components
            _trsPatchStagingCapacity = kTRSPatchStagingCapacity;
            _trsPatchStagingBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _trsPatchStagingCapacity,
                UnsafeUtility.SizeOf<GPUTRSPatchEntry>());
            _trsPatchStagingBuffer.name = "BRGIR_PatchStaging";
            _trsPatchEntries = new NativeArray<GPUTRSPatchEntry>(_trsPatchStagingCapacity, Allocator.Persistent);
            _trsPatchSlotIndices = new NativeArray<int>(_trsPatchStagingCapacity, Allocator.Persistent);
            int totalSlots = _poolCapacity * kPoolSize;
            _slotMovedThisFrame = new NativeArray<bool>(totalSlots, Allocator.Persistent);
            _slotNeedsMatrix = new NativeArray<bool>(totalSlots, Allocator.Persistent);
            _recomputeScratch = new NativeList<int>(256, Allocator.Persistent);
            _movedThisFrame = new NativeArray<int>(totalSlots, Allocator.Persistent);
            _movedThisFrameCount = 0;
            _trsPatchWriteCursor = 0;
            _deferredChunkWrites = new NativeList<DeferredChunkWrite>(16, Allocator.Persistent);
            _deferredInstances = new NativeList<InstanceData>(256, Allocator.Persistent);
            _resizeDeferred = false;

            _stagingPoolRefBuffer = new GraphicsBuffer(
                GraphicsBuffer.Target.Structured, _poolRefStagingCapacity, sizeof(int));
            _stagingPoolRefBuffer.name = "BRGIR_StagingPoolRef";

            // per-instance color staging
            if (_perInstanceColorEnabled)
            {
                _colorStagingCpuArray = new NativeArray<GPUColorEntry>(kColorStagingCapacity, Allocator.Persistent);
                _colorStagingWriteCursor = 0;
                _colorStagingBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, kColorStagingCapacity,
                    UnsafeUtility.SizeOf<GPUColorEntry>());
                _colorStagingBuffer.name = "BRGIR_ColorStaging";
            }

            // sig override staging (enable/disable instances via separate scatter write)
            _sigOverrideStagingCpuArray = new NativeArray<GPUSigOverrideEntry>(kSigOverrideStagingCapacity, Allocator.Persistent);
            _sigOverrideStagingWriteCursor = 0;
            _sigOverrideStagingBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, kSigOverrideStagingCapacity,
                UnsafeUtility.SizeOf<GPUSigOverrideEntry>());
            _sigOverrideStagingBuffer.name = "BRGIR_SigOverrideStaging";

            _chunkBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, maxChunks, chunkStride);
            _chunkBuffer.name = "BRGIR_chunkBuffer";

            var emptyChunks = new NativeArray<GPUChunk>(maxChunks, Allocator.Temp);
            _chunkBuffer.SetData(emptyChunks);
            emptyChunks.Dispose();

            // invalidate pool entries
            _bufferPoolGeneration++;

            // bucket system will be sized in CreateBatches
            _bucketCount = 0;
            _drawCommandCount = 0;
            _maxVisibleInstances = 1;  // placeholder, set by CreateBatches

            _chunkSystemInitialized = true;
            _cachedNegativeScaleMode = Config.negativeScaleMode;
            RefreshCachedPointers();

            // resize pre-existing view fade buffers
            ResizeViewFadeStateBuffers(totalInstanceSlots);

            // trigger rebuild to create batches
            RequestBatchRebuild(BatchRebuildScope.FullRebuild);

            long memBytes = (long)totalInstanceSlots * instanceStride +
                            (long)totalInstanceSlots * 2 * 12 * sizeof(float) +
                            (long)maxChunks * chunkStride +
                            (long)totalPoolRefSlots * sizeof(int) +
                            (long)maxChunks * sizeof(uint) * 2 +
                            sizeof(uint) * 8;
            LogMessageDevelopment($"BRGInstancedRenderer: Chunk system initialized (pool-based) - {maxChunks} chunks, {_poolCapacity} pools * {ps} = {BRGInstancedRendererConfig.FormatBytes(memBytes)}");
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"BRGInstancedRenderer: Failed to allocate GPU buffers during initialization. VRAM may be exhausted. {ex.Message}");
                throw;
            }
        }

        #endregion

        #region Capacity Management

        private static void ResizeNativeArray<T>(ref NativeArray<T> arr, int newSize, int copyCount) where T : struct
        {
            var newArr = new NativeArray<T>(newSize, Allocator.Persistent);
            if (arr.IsCreated && copyCount > 0)
                NativeArray<T>.Copy(arr, 0, newArr, 0, copyCount);
            arr.DisposeIfCreated();
            arr = newArr;
        }

        private void ResizeChunkCapacity(int newMaxChunks, bool allowShrink = false)
        {
            if (newMaxChunks == _maxChunks)
                return;

            if (!allowShrink && newMaxChunks < _maxChunks)
                return;
#if DEBUG
            using var _rcc = s_MarkerResizeChunkCapacity.Auto();
#endif

            int oldMax = _maxChunks;
            
            int copyCount = math.min(oldMax, newMaxChunks);
            int newPoolRefSlots = newMaxChunks * _maxPoolRefsPerChunk;
            int chunkStride = UnsafeUtility.SizeOf<GPUChunk>();

            // allocate gpu buffers up front so a VRAM failure aborts before any state is mutated
            GraphicsBuffer newCpuVisibleChunkIdsBuffer = null;
            GraphicsBuffer newPoolRefBuffer = null;
            GraphicsBuffer newChunkBuffer = null;
            try
            {
                newCpuVisibleChunkIdsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newMaxChunks, sizeof(int));
                newPoolRefBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newPoolRefSlots, sizeof(int));
                newPoolRefBuffer.name = "BRGIR_poolRefBuffer";
                newChunkBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newMaxChunks, chunkStride);
                newChunkBuffer.name = "BRGIR_chunkBuffer";
            }
            catch (System.Exception ex)
            {
                newCpuVisibleChunkIdsBuffer?.Dispose();
                newPoolRefBuffer?.Dispose();
                newChunkBuffer?.Dispose();
                Debug.LogError($"BRGInstancedRenderer: Failed to resize chunk capacity to {newMaxChunks}. VRAM may be exhausted. {ex.Message}");
                return;
            }

            // the shadow sweep reads _chunks / _shadowActiveChunks / _chunkProtoBreakdown with safety checks off
            _shadowSweepHandle.Complete();
            // the cull jobs read _chunks / _activeChunks / _chunkIdToActiveIndex the same way
            CompleteInFlightChunkCullJobs();

            // cpu arrays
            ResizeNativeArray(ref _chunkSlotActive, newMaxChunks, copyCount);
            ResizeNativeArray(ref _chunkEnabled, newMaxChunks, copyCount);
            ResizeNativeArray(ref _chunkGeneration, newMaxChunks, copyCount);
            ResizeNativeArray(ref _activeChunks, newMaxChunks, _allocatedCount); // only copy active portion
            // visibility slot pool is sized to old capacity - drain and re-allocate on demand
            DrainVisibilitySlotPool();
            _visibilitySlotCapacity = newMaxChunks;
            ResizeNativeArray(ref _shadowActiveChunks, newMaxChunks, 0);
            _shadowActiveCount = 0;
            _shadowChunksDirty = true;
            _cpuVisibleChunkIdsBuffer?.Dispose();
            _cpuVisibleChunkIdsBuffer = newCpuVisibleChunkIdsBuffer;
            ResizeNativeArray(ref _chunkIdToActiveIndex, newMaxChunks, copyCount);
            // fill new reverse map slots with -1
            unsafe { UnsafeUtility.MemSet((byte*)_chunkIdToActiveIndex.GetUnsafePtr() + copyCount * sizeof(int), 0xFF, (newMaxChunks - copyCount) * sizeof(int)); }
            ResizeNativeArray(ref _chunks, newMaxChunks, copyCount);

            // chunk pool lists, fill new slots with -1
            ResizeNativeArray(ref _chunkPools, newMaxChunks * _maxPoolRefsPerChunk, copyCount * _maxPoolRefsPerChunk);
            unsafe { UnsafeUtility.MemSet((byte*)_chunkPools.GetUnsafePtr() + copyCount * _maxPoolRefsPerChunk * sizeof(int), 0xFF, (newMaxChunks - copyCount) * _maxPoolRefsPerChunk * sizeof(int)); }

            ResizeNativeArray(ref _chunkFirstFreePoolHint, newMaxChunks, copyCount);

            // per-chunk prototype breakdown; min length 1 keeps IsCreated true at stride 0
            if (_chunkProtoBreakdown.IsCreated)
                ResizeNativeArray(ref _chunkProtoBreakdown, math.max(1, newMaxChunks * _protoBreakdownStride), copyCount * _protoBreakdownStride);
            if (_chunkHasAnimatedCrossfade.IsCreated)
                ResizeNativeArray(ref _chunkHasAnimatedCrossfade, newMaxChunks, copyCount);
            if (_chunkLayerMask.IsCreated)
                ResizeNativeArray(ref _chunkLayerMask, newMaxChunks, copyCount);

            if (newMaxChunks < oldMax)
            {
                // rebuild free chunk slots after shrink
                while (_freeChunkSlots.Count > 0) _freeChunkSlots.Dequeue();
                for (int i = 0; i < newMaxChunks; i++)
                    if (!_chunkSlotActive[i]) _freeChunkSlots.Enqueue(i);

                // clamp HWM
                _chunkHighWaterMark = math.min(_chunkHighWaterMark, newMaxChunks);
            }
            else
            {
                for (int i = oldMax; i < newMaxChunks; i++)
                    _freeChunkSlots.Enqueue(i);
            }

            _poolRefBuffer?.Dispose();
            _poolRefBuffer = newPoolRefBuffer;
            _poolRefBuffer.SetData(_chunkPools);
            
            // staging pool ref buffer: fixed size, overflow flushes mid-frame - no resize needed

            // chunk metadata buffer
            var oldChunkBuffer = _chunkBuffer;
            _chunkBuffer = newChunkBuffer;
            
            if (oldChunkBuffer != null)
            {
                // copy existing chunks
                GPUCopyChunkRegion(oldChunkBuffer, _chunkBuffer, copyCount);
                oldChunkBuffer?.Dispose();
            }


            // per-view buffers recreated lazily on next acquire
            _bufferPoolGeneration++;
            _dirtyBufferBindings |= BufferBindingFlags.ChunkBuffer | BufferBindingFlags.PoolRefs;

            _maxChunks = newMaxChunks;
            RebuildShadowActiveChunks();
        }
        
        private void ResizePoolBuffer(int newPoolCapacity, bool allowShrink = false)
        {
#if DEBUG
            using var _rpb = s_MarkerResizePoolBuffer.Auto();
#endif
            if (newPoolCapacity == _poolCapacity)
                return;

            if (!allowShrink && newPoolCapacity < _poolCapacity)
                return;

#if DEBUG
            DebugResizedThisFrame = true;
#endif
            
            int oldCapacity = _poolCapacity;
            int totalInstanceSlots = newPoolCapacity * kPoolSize;

            GraphicsBuffer newInstanceBuffer = null;
            GraphicsBuffer newRotScaleBuffer = null;
            GraphicsBuffer newMatrixBuffer = null;
            try
            {
                newInstanceBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured,
                    totalInstanceSlots,
                    kGPUInstanceDataStride
                );
                newInstanceBuffer.name = "BRGIR_instanceBuffer";

                newRotScaleBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured,
                    totalInstanceSlots,
                    kGPUInstanceRotScaleStride
                );
                newRotScaleBuffer.name = "BRGIR_instanceRotScaleBuffer";

                int matrixElements = totalInstanceSlots * 3 * 12;  // O2W + W2O + PrevM
                int shElements = LightProbesEnabled ? totalInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
                int colorElements = _perInstanceColorEnabled ? totalInstanceSlots : 0;
                int speedTreeElements = _speedTreeSlotHWM * kSpeedTreeParamsPerProto;
                newMatrixBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Raw,
                    matrixElements + shElements + colorElements + speedTreeElements,
                    sizeof(float)
                );
                newMatrixBuffer.name = "BRGIR_matrixBuffer";
            }
            catch (System.Exception ex)
            {
                newInstanceBuffer?.Dispose();
                newRotScaleBuffer?.Dispose();
                newMatrixBuffer?.Dispose();
                Debug.LogError($"BRGInstancedRenderer: Failed to resize pool buffer to {newPoolCapacity} pools. VRAM may be exhausted. {ex.Message}");
                return;
            }

            int oldInstanceSlots = oldCapacity * kPoolSize;
            int copyInstanceSlots = math.min(oldInstanceSlots, totalInstanceSlots); // clamp for shrink
            if (copyInstanceSlots > 0)
            {
                GPUCopyInstanceBuffer(_instanceBuffer, 0, newInstanceBuffer, 0, copyInstanceSlots);
                GPUCopyRotScaleBuffer(_instanceRotScaleBuffer, 0, newRotScaleBuffer, 0, copyInstanceSlots);

                // matrix buffer: [O2W * N][W2O * N][PrevM * N][SH (if LP)]
                int matrixRegionBytes = copyInstanceSlots * 12 * sizeof(float);

                // O2W
                GPUCopyBufferRegion(_matrixBuffer, 0, newMatrixBuffer, 0, matrixRegionBytes);

                // W2O
                int oldW2OOffset = oldInstanceSlots * 12 * sizeof(float);
                int newW2OOffset = totalInstanceSlots * 12 * sizeof(float);
                GPUCopyBufferRegion(_matrixBuffer, oldW2OOffset, newMatrixBuffer, newW2OOffset,
                    matrixRegionBytes);

                // PrevM
                int oldPrevMOffset = oldInstanceSlots * 2 * 12 * sizeof(float);
                int newPrevMOffset = totalInstanceSlots * 2 * 12 * sizeof(float);
                GPUCopyBufferRegion(_matrixBuffer, oldPrevMOffset, newMatrixBuffer, newPrevMOffset,
                    matrixRegionBytes);

                // SH region
                if (LightProbesEnabled)
                {
                    int oldSHBase = oldInstanceSlots * 3 * 12 * sizeof(float);
                    int newSHBase = totalInstanceSlots * 3 * 12 * sizeof(float);
                    int shCopyBytes = copyInstanceSlots * kSHBytesPerInstance;
                    GPUCopyBufferRegion(_matrixBuffer, oldSHBase, newMatrixBuffer, newSHBase, shCopyBytes);
                }

                // color region
                if (_perInstanceColorEnabled)
                {
                    int oldSHElem = LightProbesEnabled ? oldInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
                    int newSHElem = LightProbesEnabled ? totalInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
                    int oldColorBase = (oldInstanceSlots * 3 * 12 + oldSHElem) * sizeof(float);
                    int newColorBase = (totalInstanceSlots * 3 * 12 + newSHElem) * sizeof(float);
                    int colorCopyBytes = copyInstanceSlots * sizeof(uint);
                    GPUCopyBufferRegion(_matrixBuffer, oldColorBase, newMatrixBuffer, newColorBase, colorCopyBytes);
                }

            }

            // copy wind region before replacing buffers
            if (_speedTreeSlotHWM > 0 && copyInstanceSlots > 0)
            {
                int oldSHElem = LightProbesEnabled ? oldInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
                int oldColorElem = _perInstanceColorEnabled ? oldInstanceSlots : 0;
                int oldWindBase = (oldInstanceSlots * 3 * 12 + oldSHElem + oldColorElem) * sizeof(float);

                int newSHElem2 = LightProbesEnabled ? totalInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
                int newColorElem2 = _perInstanceColorEnabled ? totalInstanceSlots : 0;
                int newWindBase = (totalInstanceSlots * 3 * 12 + newSHElem2 + newColorElem2) * sizeof(float);

                int windBytes = _speedTreeSlotHWM * kSpeedTreeParamsPerProto * sizeof(float);
                GPUCopyBufferRegion(_matrixBuffer, oldWindBase, newMatrixBuffer, newWindBase, windBytes);
            }

            _instanceBuffer?.Dispose();
            _instanceRotScaleBuffer?.Dispose();
            _matrixBuffer?.Dispose();
            _instanceBuffer = newInstanceBuffer;
            _instanceRotScaleBuffer = newRotScaleBuffer;
            _matrixBuffer = newMatrixBuffer;

            // recompute region byte offsets after resize
            {
                int newMatrixElem = totalInstanceSlots * 3 * 12;
                int newSHElem = LightProbesEnabled ? totalInstanceSlots * kSHFloat4sPerInstance * 4 : 0;
                int newColorElem = _perInstanceColorEnabled ? totalInstanceSlots : 0;
                if (_perInstanceColorEnabled)
                {
                    _colorRegionByteOffset = (newMatrixElem + newSHElem) * sizeof(float);
                    Shader.SetGlobalFloat(_ID_ColorRegionByteOffset, _colorRegionByteOffset);
                }
                _speedTreeRegionByteOffset = (newMatrixElem + newSHElem + newColorElem) * sizeof(float);

            }

            _lightProbes?.OnPoolResize(totalInstanceSlots);

            int copyPools = math.min(oldCapacity, newPoolCapacity);
            int copySlots = copyPools * kPoolSize;

            ResizeNativeArray(ref _poolInUse, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _poolStagedFrame, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _clearCursor, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _clearStamp, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _fadeCursor, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _fadeStamp, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _poolRmwStagedFrame, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _poolSlotMask, newPoolCapacity, copyPools);
            ResizeNativeArray(ref _poolOccupancy, newPoolCapacity, copyPools);

            // pool-to-chunk reverse map, fill new region with -1
            ResizeNativeArray(ref _poolToChunk, newPoolCapacity, copyPools);
            if (newPoolCapacity > oldCapacity)
                unsafe { UnsafeUtility.MemSet((byte*)_poolToChunk.GetUnsafePtr() + oldCapacity * sizeof(int), 0xFF, (newPoolCapacity - oldCapacity) * sizeof(int)); }

            // slot proto index, fill new region with -1
            ResizeNativeArray(ref _slotProtoIndex, totalInstanceSlots, copySlots);
            if (totalInstanceSlots > copySlots)
                unsafe { UnsafeUtility.MemSet((byte*)_slotProtoIndex.GetUnsafePtr() + copySlots * sizeof(int), 0xFF, (totalInstanceSlots - copySlots) * sizeof(int)); }

            if (_slotFlipped.IsCreated)
                ResizeNativeArray(ref _slotFlipped, totalInstanceSlots, copySlots);

            // moved-this-frame flat arrays
            if (_slotMovedThisFrame.IsCreated)
                ResizeNativeArray(ref _slotMovedThisFrame, totalInstanceSlots, copySlots);
            if (_slotNeedsMatrix.IsCreated)
                ResizeNativeArray(ref _slotNeedsMatrix, totalInstanceSlots, copySlots);

            // purge moved-this-frame entries that reference slots beyond new capacity (per-slot flags stay valid by index)
            if (newPoolCapacity < oldCapacity && _movedThisFrame.IsCreated && _movedThisFrameCount > 0)
            {
                int w = 0;
                for (int i = 0; i < _movedThisFrameCount; i++)
                    if (_movedThisFrame[i] < totalInstanceSlots)
                        _movedThisFrame[w++] = _movedThisFrame[i];
                _movedThisFrameCount = w;
            }

            if (_movedThisFrame.IsCreated)
                ResizeNativeArray(ref _movedThisFrame, totalInstanceSlots, _movedThisFrameCount);

            _poolCapacity = newPoolCapacity;

#if UNITY_EDITOR
            DebugMirrorOnPoolResize(totalInstanceSlots);
#endif

            // purge settle list entries that reference slots beyond new capacity
            if (newPoolCapacity < oldCapacity && _settleList.IsCreated && _settleList.Length > 0)
            {
                int w = 0;
                for (int i = 0; i < _settleList.Length; i++)
                    if (_settleList[i] < totalInstanceSlots)
                        _settleList[w++] = _settleList[i];
                _settleList.Length = w;
            }

            if (newPoolCapacity < oldCapacity)
                RebuildFreePoolStructures();  // shrink: full rebuild
            else
                for (int i = oldCapacity; i < newPoolCapacity; i++)
                    _freePools.Add(i);  // grow: add the new indices

            // resize per-view fade state buffers
            ResizeViewFadeStateBuffers(totalInstanceSlots);

            RemoveAllBatchIds();
            RebindBatchBufferHandle();
            _dirtyBufferBindings |= BufferBindingFlags.ChunkBuffer | BufferBindingFlags.PoolRefs | BufferBindingFlags.Instances;

            // suppress auto-compaction after grow to avoid shrink-grow ping-pong
            if (!allowShrink)
                _compactionCooldown = kCompactionCooldownCycles;

            RefreshCachedPointers();
        }

        // called after pool buffer resize
        private void RebuildFreePoolStructures()
        {
            _freePools.Clear();

            // FreePools clears _poolInUse before deferring the push, so deferred pools are
            // already covered by the scan below - draining after this would hand them out twice
            if (_deferredPoolFrees.IsCreated) _deferredPoolFrees.Clear();

            for (int i = 0; i < _poolCapacity; i++)
            {
                if (!_poolInUse[i])
                    _freePools.Add(i);
            }
        }

        private void ResizeViewFadeStateBuffers(int newCount)
        {
            foreach (var kvp in _viewFadeStates)
            {
                var state = kvp.Value;
                var oldBuffer = state.FadeStateBuffer;
                int oldCount = oldBuffer?.count ?? 0;
                
                if (oldCount == newCount)
                    continue; // exact match

                if (oldCount > newCount)
                {
                    // shrink only if savings exceed 50%
                    if (newCount >= oldCount / 2)
                        continue;

                    var shrunkBuffer = new GraphicsBuffer(
                        GraphicsBuffer.Target.Structured,
                        newCount,
                        sizeof(int) * 2
                    );
                    shrunkBuffer.name = $"BRGIR_FadeState_View{kvp.Key}";
                    GPUCopyFadeStateRegion(oldBuffer, shrunkBuffer, newCount);
                    oldBuffer?.Dispose();
                    state.FadeStateBuffer = shrunkBuffer;
                    continue;
                }
                
                var newBuffer = new GraphicsBuffer(
                    GraphicsBuffer.Target.Structured,
                    newCount,
                    sizeof(int) * 2
                );
                newBuffer.name = $"BRGIR_FadeState_View{kvp.Key}";
                
                if (oldBuffer != null && oldCount > 0)
                {
                    GPUCopyFadeStateRegion(oldBuffer, newBuffer, oldCount);
                    oldBuffer?.Dispose();

                    // init new slots to "culled, not fading"
                    GPUInitFadeStateTyped(newBuffer, oldCount, newCount - oldCount);
                }
                else
                {
                    oldBuffer?.Dispose();
                    GPUInitFadeStateTyped(newBuffer, 0, newCount);
                }
                
                state.FadeStateBuffer = newBuffer;
            }

            // recalculate tracked total
            _trackedTotalFadeStates = 0;
            foreach (var kvp2 in _viewFadeStates)
                _trackedTotalFadeStates += kvp2.Value.FadeStateBuffer?.count ?? 0;
        }

        #endregion

        #region Shutdown

        private void ShutdownChunkSystem()
        {
#if UNITY_EDITOR
            if (_showChunkCullInfo)
                ClearChunkCullInfo();
#endif
            // reject staging for the whole teardown, the cached pointers go stale below
            _totalSlots = 0;

            // fence sweep + shadow emit before template arrays are disposed
            _shadowSweepHandle.Complete();
            ClearBatchSlots();
            DisposeDrawOrderState();

            _instanceBuffer?.Dispose();
            _instanceRotScaleBuffer?.Dispose();
            _matrixBuffer?.Dispose();
            _colorRegionByteOffset = 0;
            _speedTreeRegionByteOffset = 0;
            _speedTreeSlotHWM = 0;
            _freeSpeedTreeSlots.Clear();
            _protoSpeedTreeSlotIndex = null;
            ShutdownSpeedTreeState();
#if UNITY_EDITOR
            _pickingEntries.Clear();
#endif
            Shader.SetGlobalFloat(_ID_ColorRegionByteOffset, 0);

            _writeChunkGpuBuffer.DisposeIfCreated();
            _chunkWriteResult.DisposeIfCreated();
            _protoStandInCascade.DisposeIfCreated();
            _protoStandInDist.DisposeIfCreated();
            _protoStandInMask.DisposeIfCreated();
            _protoStandInFlipCounts.DisposeIfCreated();

            _stagingCpuArray.DisposeIfCreated();
            _stagingDstSlot.DisposeIfCreated();
            _stagingDstBuffer?.Dispose();
            _stagingDstBuffer = null;
            _stagingInstanceBuffer?.Dispose();
            _stagingPoolRefBuffer?.Dispose();
            _stagingChunkBuffer?.Dispose();
            _stagingChunkIndexBuffer?.Dispose();
            _trsPatchStagingBuffer?.Dispose();
            _stagingInstanceBuffer = null;
            _stagingPoolRefBuffer = null;
            _stagingChunkBuffer = null;
            _stagingChunkIndexBuffer = null;
            _poolRefStagingCapacity = 0;
            _poolRefStagingWriteCursor = 0;
            _trsPatchStagingBuffer = null;
            _trsPatchStagingCapacity = 0;
            _trsPatchWriteCursor = 0;
            _trsPatchEntries.DisposeIfCreated();
            _gatherEntries.DisposeIfCreated();
            _gatherSlots.DisposeIfCreated();
            _gatherFlipChanged.DisposeIfCreated();
            _trsPatchSlotIndices.DisposeIfCreated();
            _sigOverrideStagingCpuArray.DisposeIfCreated();
            _sigOverrideStagingWriteCursor = 0;
            _sigOverrideStagingBuffer?.Dispose();
            _sigOverrideStagingBuffer = null;
            _carryDstSlots.DisposeIfCreated();
            _carryDstBuffer?.Dispose();
            _carryDstBuffer = null;
            _carryDstCapacity = 0;
            _stagedClears.DisposeIfCreated();
            _stagedFadeResets.DisposeIfCreated();
            _clearCursor.DisposeIfCreated();
            _clearStamp.DisposeIfCreated();
            _fadeCursor.DisposeIfCreated();
            _fadeStamp.DisposeIfCreated();
            _poolRefSlotToCursor.DisposeIfCreated();
            _poolRefStagingCpuArray.DisposeIfCreated();
            _poolRefDstSlot.DisposeIfCreated();
            _poolRefDstBuffer?.Dispose();
            _poolRefDstBuffer = null;
            _colorStagingCpuArray.DisposeIfCreated();
            _colorStagingWriteCursor = 0;
            _colorStagingBuffer?.Dispose();
            _colorStagingBuffer = null;
            _stagedChunkData.DisposeIfCreated();
            _stagedChunkIndices.DisposeIfCreated();
            _chunkSlotToCursor.DisposeIfCreated();
            _chunkStagingWriteCursor = 0;
            _movedThisFrame.DisposeIfCreated();
            _movedThisFrameCount = 0;
            _settleList.DisposeIfCreated();
            _slotMovedThisFrame.DisposeIfCreated();
            _slotNeedsMatrix.DisposeIfCreated();
            _recomputeScratch.DisposeIfCreated();
            _deferredChunkWrites.DisposeIfCreated();
            _deferredInstances.DisposeIfCreated();
            _resizeDeferred = false;
            _settleIndexBuffer?.Dispose();
            _settleIndexBuffer = null;
            _batchCmdBuffer?.Dispose();
            _batchCmdBuffer = null;
            _batchCmdCapacity = 0;
            _stagingWriteCursor = 0;
            _animatedPoolsBuffer?.Dispose();
            _animatedPoolsBuffer = null;
            _animatedPoolsBufferCapacity = 0;
            _animatedCrossfadePools.DisposeIfCreated();
            _animatedPoolListDirty = true;

#if UNITY_EDITOR
            DisposeUploadValidator();
#endif

            _protoCrossfadeBuffer?.Dispose();
            _protoCrossfadeBuffer = null;
            _protoCrossfadeStates = null;
            _protoCycleIndex = null;

            _chunkBuffer?.Dispose();
            _poolRefBuffer?.Dispose();
            
            // dispose per-view buffer pools
            if (_cameraBufferPool != null)
            {
                foreach (var set in _cameraBufferPool) set.Dispose();
                _cameraBufferPool.Clear();
            }
            if (_shadowBufferPool != null)
            {
                foreach (var set in _shadowBufferPool) set.Dispose();
                _shadowBufferPool.Clear();
            }
#if UNITY_EDITOR
            _sceneViewCameraBufferSet?.Dispose();
            _sceneViewCameraBufferSet = null;
            ResetShadowCaptures(release: true);
            foreach (var set in _sceneViewShadowBufferSets) set.Dispose();
            _sceneViewShadowBufferSets.Clear();
#endif
            if (_viewFadeStates != null)
            {
                foreach (var kvp in _viewFadeStates) kvp.Value.Dispose();
                _viewFadeStates.Clear();
                _viewFadeStateKeys.Clear();
                _trackedTotalFadeStates = 0;
            }
            _argsToBucketBuffer?.Dispose();
            _shadowArgsToBucketBuffer?.Dispose();
            
            _instanceBuffer = null;
            _instanceRotScaleBuffer = null;
            _matrixBuffer = null;
            _chunkBuffer = null;
            _poolRefBuffer = null;
            _argsToBucketBuffer = null;
            _shadowArgsToBucketBuffer = null;
            _buckets.DisposeIfCreated();
            _shadowBuckets.DisposeIfCreated();
            _cameraIndirectArgsTemplate.DisposeIfCreated();
            _shadowIndirectArgsTemplate.DisposeIfCreated();

            _freeChunkSlots.DisposeIfCreated();
            _chunkSlotActive.DisposeIfCreated();
            _chunkEnabled.DisposeIfCreated();
            _chunkGeneration.DisposeIfCreated();
            _activeChunks.DisposeIfCreated();
            DrainVisibilitySlotPool();
            _visibilitySlotCapacity = 0;
            _cpuVisibleChunkIdsBuffer?.Dispose();
            _cpuVisibleChunkIdsBuffer = null;
            _shadowActiveChunks.DisposeIfCreated();
            _shadowActiveCount = 0;
            _shadowEmitStats.DisposeIfCreated();
            DisposeShadowViewContexts();
            _chunkIdToActiveIndex.DisposeIfCreated();
            _chunks.DisposeIfCreated();
            _chunkPools.DisposeIfCreated();
            _freePools.DisposeIfCreated();
            _deferredPoolFrees.DisposeIfCreated();
            _poolInUse.DisposeIfCreated();
            _poolStagedFrame.DisposeIfCreated();
            _poolRmwStagedFrame.DisposeIfCreated();
            _poolSlotMask.DisposeIfCreated();
            _poolOccupancy.DisposeIfCreated();
            _poolToChunk.DisposeIfCreated();
            _chunkFirstFreePoolHint.DisposeIfCreated();
            _slotProtoIndex.DisposeIfCreated();
            _slotFlipped.DisposeIfCreated();
            _chunkProtoBreakdown.DisposeIfCreated();
            _chunkHasAnimatedCrossfade.DisposeIfCreated();
            _chunkLayerMask.DisposeIfCreated();
            _allocatedCount = 0;
            _chunkHighWaterMark = 0;
            _allocatedPoolCount = 0;
            _maxChunks = 0;
        #if DEBUG
            _totalInstanceCount = 0;
        #endif
            _chunkSystemInitialized = false;
            RefreshCachedPointers(); // null the aliases to the arrays disposed above

            LogMessageDevelopment("BRGInstancedRenderer: Chunk system shutdown");
        }

        #endregion

        #region Chunk & Pool Allocation

        /// <summary>Returns the instance count stored in the given chunk, or 0 if invalid.</summary>
        public int GetChunkInstanceCount(int chunkId)
        {
            if (!_chunks.IsCreated || chunkId < 0 || chunkId >= _chunks.Length) return 0;
            return _chunks[chunkId].instanceCount;
        }

        /// <summary>Returns the bounds of the given chunk, or default if invalid.</summary>
        public Bounds GetChunkBounds(int chunkId)
        {
            if (!_chunks.IsCreated || chunkId < 0 || chunkId >= _chunks.Length) return default;
            return _chunks[chunkId].bounds;
        }

        public struct ChunkDebugInfo
        {
            public Bounds bounds;
            public int instanceCount;
            public int poolCount;
            public float cullDistance;
            public float shadowDistance;
            public uint maxShadowCascade;
            public float instanceCullDistance;
        }

        /// <summary>Returns debug metadata for the given chunk, or default if invalid.</summary>
        public ChunkDebugInfo GetChunkDebugInfo(int chunkId)
        {
            if (!_chunks.IsCreated || chunkId < 0 || chunkId >= _chunks.Length) return default;
            var c = _chunks[chunkId];
            return new ChunkDebugInfo
            {
                bounds = c.bounds,
                instanceCount = c.instanceCount,
                poolCount = c.poolCount,
                cullDistance = c.cullDistanceSq > 0 ? math.sqrt(c.cullDistanceSq) : 0f,
                shadowDistance = c.shadowDistanceSq > 0 ? math.sqrt(c.shadowDistanceSq) : 0f,
                maxShadowCascade = c.maxShadowCascade,
                instanceCullDistance = c.instanceCullDistanceSq >= float.MaxValue ? float.MaxValue : math.sqrt(c.instanceCullDistanceSq),
            };
        }

        public int GetChunkGeneration(int chunkId)
        {
            if (!_chunkGeneration.IsCreated || chunkId < 0 || chunkId >= _chunkGeneration.Length) return -1;
            return _chunkGeneration[chunkId];
        }

        public bool IsChunkWritten(int chunkId)
        {
            if (!_chunks.IsCreated || chunkId < 0 || chunkId >= _chunks.Length) return false;
            return _chunks[chunkId].isWritten;
        }

        /// <summary>
        /// Returns true if the chunk is active and its generation matches. Use to detect stale ChunkLinks.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsChunkValid(int chunkId, int generation)
        {
            return chunkId >= 0 && chunkId < _maxChunks
                && _chunkSlotActive[chunkId]
                && _chunkGeneration[chunkId] == generation;
        }

        public int AllocateChunk()
        {
#if DEBUG
            using var _ac = s_MarkerAllocateChunk.Auto();
#endif
            if (_freeChunkSlots.Count == 0)
            {
                // auto-grow
                int newCapacity = _maxChunks * 2;
                ResizeChunkCapacity(newCapacity);
            }

            int slotId = _freeChunkSlots.Dequeue();
            int generation = unchecked(++s_nextChunkGeneration);
            if (generation == -1) generation = unchecked(++s_nextChunkGeneration);
            _chunkGeneration[slotId] = generation;
            _chunkSlotActive[slotId] = true;
            _chunkEnabled[slotId] = true;
            if (_chunkLayerMask.IsCreated) _chunkLayerMask[slotId] = 0;
            _chunkFirstFreePoolHint[slotId] = 0;
            _chunkIdToActiveIndex[slotId] = _allocatedCount;
            _activeChunks[_allocatedCount] = slotId;
            _chunks[slotId] = new ChunkData { instanceCount = 0, poolCount = 0, instanceCullDistanceSq = float.MaxValue };
            _allocatedCount++;
            _shadowChunksDirty = true;
            if (slotId + 1 > _chunkHighWaterMark)
                _chunkHighWaterMark = slotId + 1;

            return slotId;
        }
        
        // returns pool count, or -2 to request resize
        private int AllocatePools(int chunkId, int instanceCount, bool isRetry = false)
        {
#if DEBUG
            using var _ap = s_MarkerAllocatePools.Auto();
#endif
            int poolsNeeded = (int)math.ceil((float)instanceCount / kPoolSize);

            int baseIdx = chunkId * _maxPoolRefsPerChunk;
            int poolCount = 0;

            // never grow the arena while frees are pending - a free-then-write frame would
            // otherwise double the pool high water mark
            if (_freePools.Length < poolsNeeded && _deferredPoolFrees.Length > 0)
                DrainDeferredPoolFrees();

            // allocate from free pool queue
            if (_freePools.Length >= poolsNeeded)
            {
                // claim the whole run, then flush at most once - one flush drains every staging
                // system, so a per-pool check cannot find anything the first one missed
                int freeLen = _freePools.Length;
                bool anyStaged;
                unsafe
                {
                    int* doubleAlloc = stackalloc int[2];
                    anyStaged = BRGBurstHelpers.ClaimPoolRun(
                        (int*)_freePools.GetUnsafePtr(), freeLen, poolsNeeded, chunkId, baseIdx,
                        (int*)_chunkPools.GetUnsafePtr(), (bool*)_poolInUse.GetUnsafePtr(),
                        (int*)_poolToChunk.GetUnsafePtr(), (uint*)_poolStagedFrame.GetUnsafePtr(),
                        _renderCycleCounter, doubleAlloc);
#if DEBUG
                    if (doubleAlloc[0] >= 0)
                        Debug.LogError($"[BRG] DOUBLE-ALLOC pool {doubleAlloc[0]} already in use by chunk {doubleAlloc[1]}, now claimed by chunk {chunkId}");
#endif
                }
                _freePools.ResizeUninitialized(freeLen - poolsNeeded);
                poolCount = poolsNeeded;

                if (anyStaged) FlushStagedForPoolReuse();

                if (_slotNeedsMatrix.IsCreated)
                    unsafe
                    {
                        BRGBurstHelpers.ClearPoolRunMatrixFlags(
                            (int*)_chunkPools.GetUnsafePtr(), baseIdx, poolsNeeded,
                            (bool*)_slotNeedsMatrix.GetUnsafePtr(), kPoolSize);
                    }

                _allocatedPoolCount += poolsNeeded;
                var cd = _chunks[chunkId]; cd.poolCount = poolCount; _chunks[chunkId] = cd;
                _chunkFirstFreePoolHint[chunkId] = 0;
                return poolCount;
            }

            if (isRetry)
            {
                Debug.LogError($"BRGInstancedRenderer: AllocatePools: resize failed to free enough pools (needed {poolsNeeded}, cap {_poolCapacity})");
                return -1;
            }

            // not enough free pools, defer resize
            return -2;
        }
        
        private void FreePools(int chunkId)
        {
            var chunk = _chunks[chunkId];
            int baseIdx = chunkId * _maxPoolRefsPerChunk;
            int freedCount = 0;

            // mark pools as freed - staged data invalidation deferred to allocation time via _poolStagedFrame
            for (int i = 0; i < chunk.poolCount; i++)
            {
                int poolIdx = _chunkPools[baseIdx + i];
                if (poolIdx < 0) continue;
                if (poolIdx < _poolCapacity && _poolInUse[poolIdx])
                {
                    _poolInUse[poolIdx] = false;
                    _poolToChunk[poolIdx] = -1;
                    _allocatedPoolCount--;
                    freedCount++;

                    if (_poolOccupancy.IsCreated)
                        ClearPoolTrackingState(poolIdx);
                }
            }

            // return freed pools to the free list. every upload path scatters now, so no
            // consumer depends on the order these come back in
            if (freedCount > 0)
            {
                for (int i = 0; i < chunk.poolCount; i++)
                {
                    int poolIdx = _chunkPools[baseIdx + i];
                    if (poolIdx >= 0 && poolIdx < _poolCapacity)
                        ReturnPoolToFreeList(poolIdx);
                }
            }

            if (chunk.poolCount > 0)
            {
                unsafe { UnsafeUtility.MemSet((byte*)_chunkPools.GetUnsafePtr() + baseIdx * sizeof(int), 0xFF, chunk.poolCount * sizeof(int)); }
            }

            chunk.poolCount = 0;
            chunk.isWritten = false;
            _chunks[chunkId] = chunk;
            _chunkFirstFreePoolHint[chunkId] = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // drained into _freePools after the frame's staged uploads flush, or early by
        // AllocatePools when the free list would otherwise run dry
        private void ReturnPoolToFreeList(int poolIdx)
        {
            _deferredPoolFrees.Add(poolIdx);
        }

        internal void DrainDeferredPoolFrees()
        {
            if (!_deferredPoolFrees.IsCreated || _deferredPoolFrees.Length == 0) return;
            _freePools.AddRange(_deferredPoolFrees.AsArray());
            _deferredPoolFrees.Clear();
        }

        #endregion

        #region Chunk Write

        /// <summary>
        /// Write instances to a chunk. Matrices computed on GPU from TRS after upload.
        /// </summary>
        public void WriteChunk(int chunkId, NativeArray<InstanceData> instances, Bounds bounds, float cullDistance = 0f, float instanceCullDistance = float.MaxValue)
        {
#if DEBUG
            using var _wc = s_MarkerWriteChunk.Auto();
#endif
            if (!_chunkSystemInitialized)
            {
                Debug.LogError("BRGInstancedRenderer: Chunk system not initialized.");
                return;
            }

            if (chunkId < 0 || chunkId >= _maxChunks)
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid chunk ID {chunkId}");
                return;
            }

            if (!_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Chunk {chunkId} is not allocated.");
                return;
            }

            int count = instances.Length;
            int maxInstances = _maxPoolRefsPerChunk * kPoolSize;
            if (count > maxInstances)
            {
                Debug.LogWarning($"BRGInstancedRenderer: Chunk {chunkId} has {count} instances, exceeds max {maxInstances}. Truncating.");
                count = maxInstances;
            }

        #if DEBUG
            _totalInstanceCount -= _chunks[chunkId].instanceCount;
        #endif
            SubtractProtoInstanceCounts(chunkId);
            FreePools(chunkId);

            if (count == 0)
            {
                // drop any queued write; the empty state is the latest
                if (_resizeDeferred)
                    TombstoneDeferredWrites(chunkId);
                _chunks[chunkId] = new ChunkData
                {
                    instanceCount = 0, bounds = bounds,
                    cullDistanceSq = cullDistance * cullDistance,
                    instanceCullDistanceSq = instanceCullDistance >= float.MaxValue ? float.MaxValue : instanceCullDistance * instanceCullDistance,
                    isWritten = true,
                };
                UpdateGPUChunkMetadata(chunkId, bounds, 0, 0, cullDistanceSq: cullDistance * cullDistance,
                    instanceCullDistanceSq: instanceCullDistance >= float.MaxValue ? float.MaxValue : instanceCullDistance * instanceCullDistance);
                return;
            }

            if (_resizeDeferred)
            {
                QueueDeferredWrite(chunkId, instances, count, bounds, cullDistance, instanceCullDistance);
                return;
            }

            int poolCount = AllocatePools(chunkId, count);
            if (poolCount == -2)
            {
                _resizeDeferred = true;
                QueueDeferredWrite(chunkId, instances, count, bounds, cullDistance, instanceCullDistance);
                return;
            }
            if (poolCount <= 0)
            {
                Debug.LogError($"BRGInstancedRenderer: Failed to allocate pools for chunk {chunkId}");
                return;
            }

        #if DEBUG
            _totalInstanceCount += count;
        #endif
            ExecuteChunkWrite(chunkId, instances, count, poolCount, bounds, cullDistance, instanceCullDistance);
        }

        // tombstone any queued write for this chunk; only the latest write may replay
        private void TombstoneDeferredWrites(int chunkId)
        {
            for (int i = _deferredChunkWrites.Length - 1; i >= 0; i--)
            {
                if (_deferredChunkWrites[i].chunkId == chunkId)
                {
                    var dead = _deferredChunkWrites[i];
                    dead.chunkId = -1;
                    _deferredChunkWrites[i] = dead;
                    break;
                }
            }
        }

        private void QueueDeferredWrite(int chunkId, NativeArray<InstanceData> instances, int count,
            Bounds bounds, float cullDistance, float instanceCullDistance)
        {
            TombstoneDeferredWrites(chunkId);

            int offset = _deferredInstances.Length;
            _deferredInstances.AddRange(instances.GetSubArray(0, count));
            _deferredChunkWrites.Add(new DeferredChunkWrite
            {
                chunkId = chunkId,
                generation = _chunkGeneration[chunkId],
                instanceOffset = offset,
                instanceCount = count,
                bounds = bounds,
                cullDistance = cullDistance,
                instanceCullDistance = instanceCullDistance,
            });
        }

        // stage chunk's pool refs for GPU upload
        private void RebuildChunkPoolRefs(int chunkId, int count)
        {
            if (count <= 0) return;
            int poolRefStart = chunkId * _maxPoolRefsPerChunk;
            StagePoolRefUpload(poolRefStart, count);
        }

        private void ExecuteChunkWrite(int chunkId, NativeArray<InstanceData> instances, int count,
            int poolCount, Bounds bounds, float cullDistance,
            float instanceCullDistance = float.MaxValue)
        {
            int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;
            RebuildChunkPoolRefs(chunkId, poolCount);

            int protoCount = _renderSignatures.Count;
            int breakdownBase = chunkId * _protoBreakdownStride;
            bool trackProtoCounts = _protoInstanceCounts.IsCreated;
            bool hasBreakdown = _chunkProtoBreakdown.IsCreated;
            bool flipWinding = _cachedNegativeScaleMode == NegativeScaleMode.FlipWinding;
            bool writeSlotFlipped = flipWinding && _slotFlipped.IsCreated;
            bool trackProtoFlipCounts = flipWinding && _protoFlipCounts.IsCreated && trackProtoCounts;
            bool computeFlipBit = writeSlotFlipped || trackProtoFlipCounts;
            bool hasCascadeData = _prototypeMaxShadowCascade.IsCreated;
            bool hasDistData = _prototypeMaxShadowDistance.IsCreated;
            bool hasImproperFrustumData = _anyImproperShadowFrustumCulling && _prototypeImproperShadowFrustumPadding.IsCreated;

            // the job packs straight into the staging arena, so no per-pool copy is needed after it
            int stagingBase = ReserveInstanceStaging(count);

            // the bulk of a chunk write, unless legacy light probes are on
            new FusedChunkWriteJob
            {
                instances = instances,
                chunkPools = _chunkPools,
                prototypeMaxShadowCascade = hasCascadeData ? _prototypeMaxShadowCascade : _protoStandInCascade,
                prototypeMaxShadowDistance = hasDistData ? _prototypeMaxShadowDistance : _protoStandInDist,
                prototypeShadowMaskCache = _prototypeShadowMaskCache.IsCreated ? _prototypeShadowMaskCache : _protoStandInMask,
                prototypeImproperShadowFrustumPadding = hasImproperFrustumData ? _prototypeImproperShadowFrustumPadding : _protoStandInDist,
                gpuBuffer = _stagingCpuArray.GetSubArray(stagingBase, count),
                dstSlots = _stagingDstSlot.GetSubArray(stagingBase, count),
                slotProtoIndex = _slotProtoIndex,
                slotFlipped = _slotFlipped,
                flipFirstScratch = _flipFirstScratch,
                result = _chunkWriteResult,
                poolOccupancy = _poolOccupancy,
                poolSlotMask = _poolSlotMask,
                chunkProtoBreakdown = _chunkProtoBreakdown,
                protoFlipCounts = _protoFlipCounts.IsCreated ? _protoFlipCounts : _protoStandInFlipCounts,
                count = count,
                poolCount = poolCount,
                poolBaseIdx = poolBaseIdx,
                breakdownBase = breakdownBase,
                protoCount = protoCount,
                forcePositiveScale = _cachedNegativeScaleMode == NegativeScaleMode.ForcePositiveScale,
                writeSlotFlipped = writeSlotFlipped,
                trackProtoCounts = trackProtoCounts,
                trackProtoFlipCounts = trackProtoFlipCounts,
                hasBreakdown = hasBreakdown,
                clearBreakdown = trackProtoCounts && hasBreakdown && _protoBreakdownStride >= protoCount,
                computeFlipBit = computeFlipBit,
                hasCascadeData = hasCascadeData,
                hasDistData = hasDistData,
                hasImproperFrustumData = hasImproperFrustumData,
            }.Run();

            {
                int remaining = count;

                _lightProbes?.BeginBatchSample(instances, 0, count);
                // one pack and one SetData for the whole chunk
                _lightProbes?.StageBatchScatter(0, count, _stagingDstSlot, stagingBase);

                for (int poolLocalIdx = 0; poolLocalIdx < poolCount; poolLocalIdx++)
                {
                    int poolIdx = _chunkPools[poolBaseIdx + poolLocalIdx];
                    int poolInstanceCount = math.min(remaining, kPoolSize);

                    _poolStagedFrame[poolIdx] = _renderCycleCounter;
                    StageFadeResetRange(poolIdx * kPoolSize, poolInstanceCount);

                    remaining -= poolInstanceCount;
                }
            }

            var writeResult = _chunkWriteResult[0];
            int maxCascades = writeResult.maxCascades;
            float maxDist = writeResult.maxDist;
            bool anyUnlimited = writeResult.anyUnlimited;

            for (int k = 0; k < writeResult.flipFirstCount; k++)
            {
                _pendingProtoResizes.Add(_flipFirstScratch[k]);
                RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
            }

            if (writeResult.tailClearCount > 0)
                StageClear(writeResult.tailClearOffset, writeResult.tailClearCount);

            // per-proto instance count totals + HWM
            if (trackProtoCounts)
            {
                for (int i = 0; i < protoCount; i++)
                {
                    int addCount = hasBreakdown ? _chunkProtoBreakdown[breakdownBase + i] : 0;
                    _protoInstanceCounts[i] += addCount;

                    if (_protoInstanceCountHWM.IsCreated && i < _protoInstanceCountHWM.Length
                        && _protoInstanceCounts[i] > _protoInstanceCountHWM[i])
                    {
                        _protoInstanceCountHWM[i] = math.max(
                            _protoInstanceCounts[i] + _protoInstanceCounts[i] / 4,
                            _protoInstanceCounts[i] + 256);
                        _pendingProtoResizes.Add(i);
                        RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                    }

                    // proto gained instances but has no commands yet: materialize
                    if (addCount > 0 && !ProtoMaterialized(i))
                    {
                        _pendingProtoResizes.Add(i);
                        RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                    }
                }
            }

            // per-proto flip HWM
            if (trackProtoFlipCounts)
            {
                for (int i = 0; i < protoCount; i++)
                {
                    if (_protoFlipCountHWM.IsCreated && i < _protoFlipCountHWM.Length
                        && _protoFlipCounts[i] > _protoFlipCountHWM[i])
                    {
                        _protoFlipCountHWM[i] = math.max(
                            _protoFlipCounts[i] + _protoFlipCounts[i] / 4,
                            _protoFlipCounts[i] + 64);
                        _pendingProtoResizes.Add(i);
                        RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                    }
                }
            }

            // animated crossfade flag
            if (trackProtoCounts && _chunkHasAnimatedCrossfade.IsCreated
                && _prototypeAnimatedCrossfade.IsCreated && hasBreakdown)
            {
                bool has = false;
                int limit = math.min(protoCount, _prototypeAnimatedCrossfade.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (_prototypeAnimatedCrossfade[i] && _chunkProtoBreakdown[breakdownBase + i] > 0)
                    { has = true; break; }
                }
                if (has || _chunkHasAnimatedCrossfade[chunkId])
                    _animatedPoolListDirty = true;
                _chunkHasAnimatedCrossfade[chunkId] = has;
            }

            // layer mask
            if (trackProtoCounts && _chunkLayerMask.IsCreated && hasBreakdown)
            {
                uint mask = 0;
                int layerLimit = math.min(protoCount, _renderSignatures.Count);
                for (int i = 0; i < layerLimit; i++)
                    if (_chunkProtoBreakdown[breakdownBase + i] > 0)
                        mask |= 1u << _renderSignatures[i].layer;
                _chunkLayerMask[chunkId] = mask;
            }

            // path A fallback when no shadow data arrays exist
            uint chunkMaxCascades = (!hasCascadeData && !hasDistData) ? 4u : (uint)maxCascades;
            float chunkShadowDistSq = anyUnlimited ? 0f : maxDist * maxDist;
            bool chunkAnyScene = writeResult.anyScene && !anyUnlimited;

            // a 0 -> nonzero raise must re-enter the shadow sweep list
            if (_chunks[chunkId].maxShadowCascade == 0 && chunkMaxCascades > 0)
                _shadowChunksDirty = true;

            float cullDistSq = cullDistance * cullDistance;
            float instCullDistSq = instanceCullDistance >= float.MaxValue ? float.MaxValue : instanceCullDistance * instanceCullDistance;
            _chunks[chunkId] = new ChunkData
            {
                instanceCount = count, bounds = bounds,
                poolCount = poolCount,
                cullDistanceSq = cullDistSq, shadowDistanceSq = chunkShadowDistSq,
                anyProtoUsesSceneShadowDistance = chunkAnyScene,
                maxShadowCascade = chunkMaxCascades,
                instanceCullDistanceSq = instCullDistSq,
                isWritten = true,
                useImproperShadowFrustumCulling = writeResult.improperFrustumOptIn && !writeResult.improperFrustumOptOut,
                improperShadowFrustumPadding = writeResult.improperFrustumPadding,
            };

            UpdateGPUChunkMetadata(chunkId, bounds, (uint)poolBaseIdx, (uint)poolCount, cullDistSq, instCullDistSq);
        }

        // update chunk shadow params if a prototype exceeds current limits
        private void UpdateChunkShadowParamsForProto(ref ChunkData chunk, int protoIdx)
        {
            if (protoIdx >= 0 && protoIdx < _prototypeMaxShadowCascade.Length
                && _prototypeShadowMaskCache.IsCreated && protoIdx < _prototypeShadowMaskCache.Length
                && _prototypeShadowMaskCache[protoIdx] != 0)
            {
                int protoCascades = _prototypeMaxShadowCascade[protoIdx];
                if ((uint)protoCascades > chunk.maxShadowCascade)
                {
                    // a 0 -> nonzero raise must re-enter the shadow sweep list
                    if (chunk.maxShadowCascade == 0) _shadowChunksDirty = true;
                    chunk.maxShadowCascade = (uint)protoCascades;
                }

                // widen-or-disable only, like the fields above. shadowDistanceSq == 0 alone is ambiguous
                // ("unlimited caster" vs "no authored limit"), but either shadowDistanceSq > 0 or the scene
                // flag proves no unlimited caster is present, which is enough to widen safely in both branches
                float protoDist = _prototypeMaxShadowDistance[protoIdx];
                if (protoDist == kUseSceneShadowDistance)
                {
                    if (chunk.shadowDistanceSq > 0f)
                        chunk.anyProtoUsesSceneShadowDistance = true;
                }
                else if (protoDist <= 0f)
                {
                    chunk.shadowDistanceSq = 0f;
                    chunk.anyProtoUsesSceneShadowDistance = false;
                }
                else if ((chunk.anyProtoUsesSceneShadowDistance || chunk.shadowDistanceSq != 0f)
                         && protoDist * protoDist > chunk.shadowDistanceSq)
                    chunk.shadowDistanceSq = protoDist * protoDist;

                if (_prototypeImproperShadowFrustumPadding.IsCreated && protoIdx < _prototypeImproperShadowFrustumPadding.Length)
                {
                    float protoPad = _prototypeImproperShadowFrustumPadding[protoIdx];
                    if (protoPad < 0f)
                        chunk.useImproperShadowFrustumCulling = false;
                    else if (chunk.useImproperShadowFrustumCulling && protoPad > chunk.improperShadowFrustumPadding)
                        chunk.improperShadowFrustumPadding = protoPad;
                }
            }
        }

        // per-chunk signature range - packs (minSigIdx << 16 | count) for groupshared signature caching on GPU
        [MethodImpl(MethodImplOptions.AggressiveInlining)]


        private void UpdateGPUChunkMetadata(int chunkId, Bounds bounds, uint poolRefStart = 0, uint poolCount = 0, float cullDistanceSq = 0f, float instanceCullDistanceSq = float.MaxValue)
        {
            // overwrite existing entry for same chunk
            if (_chunkSlotToCursor.TryGetValue(chunkId, out int existingIdx))
            {
                _stagedChunkData[existingIdx] = new GPUChunk
                {
                    boundsMinXZ = new float2(bounds.min.x, bounds.min.z),
                    boundsMaxXZ = new float2(bounds.max.x, bounds.max.z),
                    boundsMinY = bounds.min.y,
                    boundsMaxY = bounds.max.y,
                    poolRefStart = poolRefStart,
                    poolCount = poolCount,

                    cullDistanceSq = cullDistanceSq,
                    instanceCullDistanceSq = instanceCullDistanceSq
                };
                return;
            }

            // overflow: flush chunk metadata, reset cursor
            if (_chunkStagingWriteCursor >= kChunkStagingCapacity)
            {
                StatChunkOverflowFlushes++;
                FlushChunkMetadataUploads();
            }

            int idx = _chunkStagingWriteCursor++;
            _chunkSlotToCursor[chunkId] = idx;
            _stagedChunkIndices[idx] = chunkId;
            _stagedChunkData[idx] = new GPUChunk
            {
                boundsMinXZ = new float2(bounds.min.x, bounds.min.z),
                boundsMaxXZ = new float2(bounds.max.x, bounds.max.z),
                boundsMinY = bounds.min.y,
                boundsMaxY = bounds.max.y,
                poolRefStart = poolRefStart,
                poolCount = poolCount,
                cullDistanceSq = cullDistanceSq,
                instanceCullDistanceSq = instanceCullDistanceSq
            };
        }

        #endregion
        
        #region Chunk Free

        public void FreeChunk(int chunkId)
        {
            if (!_chunkSystemInitialized)
            {
                // silently ignore during teardown
                return;
            }
            
            if (chunkId < 0 || chunkId >= _maxChunks)
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid chunk ID {chunkId}");
                return;
            }

            if (!_chunkSlotActive[chunkId])
            {
                Debug.LogWarning($"BRGInstancedRenderer: Chunk {chunkId} is already free.");
                return;
            }
            
#if DEBUG
            using var _fc = s_MarkerFreeChunk.Auto();
#endif
        #if DEBUG
            _totalInstanceCount -= _chunks[chunkId].instanceCount;
        #endif
            SubtractProtoInstanceCounts(chunkId);
            
            // clear fade states and light probes for freed pools
            var chunk = _chunks[chunkId];
            int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;
            bool clearFades = _anyPrototypeUsesAnimatedCrossfade;
            bool clearProbes = _lightProbes != null;

            if (clearFades || clearProbes)
            {
                for (int p = 0; p < chunk.poolCount; p++)
                {
                    int poolIdx = _chunkPools[poolBaseIdx + p];
                    if (poolIdx < 0) continue;
                    int offset = poolIdx * kPoolSize;

                    if (clearFades)
                        ResetFadeStatesForSlots(offset, kPoolSize);

                    if (clearProbes)
                        _lightProbes.ClearSlots(offset, kPoolSize);
                }
            }

#if UNITY_EDITOR
            // remove picking entries for all live slots in this chunk
            {
                var freeChunk = _chunks[chunkId];
                int freeBase = chunkId * _maxPoolRefsPerChunk;
                for (int p = 0; p < freeChunk.poolCount; p++)
                {
                    int poolIdx = _chunkPools[freeBase + p];
                    if (poolIdx < 0) continue;
                    ulong mask = _poolSlotMask[poolIdx];
                    int slotBase = poolIdx * kPoolSize;
                    while (mask != 0)
                    {
                        int bit = math.tzcnt(mask);
                        _pickingEntries.Remove(slotBase + bit);
                        mask &= mask - 1;
                    }
                }
            }
#endif

            FreePools(chunkId);

            _chunkSlotActive[chunkId] = false;
            _chunkEnabled[chunkId] = false;
            if (_chunkLayerMask.IsCreated) _chunkLayerMask[chunkId] = 0;
            _chunkGeneration[chunkId]++;

            // swap-remove from active list
            int activeIdx = _chunkIdToActiveIndex[chunkId];
            int lastActive = _allocatedCount - 1;
            if (activeIdx != lastActive)
            {
                int movedChunkId = _activeChunks[lastActive];
                _activeChunks[activeIdx] = movedChunkId;
                _chunkIdToActiveIndex[movedChunkId] = activeIdx;
            }
            _chunkIdToActiveIndex[chunkId] = -1;

            _chunks[chunkId] = new ChunkData { instanceCount = 0 };
            _allocatedCount--;
            _shadowChunksDirty = true;

            // lazy-shrink chunk high water mark
            if (chunkId + 1 == _chunkHighWaterMark)
            {
                while (_chunkHighWaterMark > 0 && !_chunkSlotActive[_chunkHighWaterMark - 1])
                    _chunkHighWaterMark--;
            }
            
            UpdateGPUChunkMetadata(chunkId, new Bounds(), 0);
            _freeChunkSlots.Enqueue(chunkId);
            _chunkCompactionDirty = true;
            _poolCompactionDirty = true;
            _protoCompactionDirty = true;
        }

        #endregion

        #region Pool Utilities

        // update GPU chunk metadata from current ChunkData state
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void UpdateChunkGPUState(int chunkId)
        {
            var chunk = _chunks[chunkId];
            int poolRefStart = chunkId * _maxPoolRefsPerChunk;
            UpdateGPUChunkMetadata(chunkId, chunk.bounds,
                (uint)poolRefStart, (uint)chunk.poolCount,
                chunk.cullDistanceSq,
                chunk.instanceCullDistanceSq);
        }

        // fills first hole, else appends. returns slot, or -1 if chunk has no room.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int PlacePoolInChunk(int chunkId, int poolIdx, ref ChunkData chunk)
        {
            int baseIdx = chunkId * _maxPoolRefsPerChunk;

            int slot = -1;
            for (int p = 0; p < chunk.poolCount; p++)
            {
                if (_chunkPools[baseIdx + p] < 0) { slot = p; break; }
            }
            if (slot < 0)
            {
                if (chunk.poolCount >= _maxPoolRefsPerChunk) return -1;
                slot = chunk.poolCount++;
            }
            _chunkPools[baseIdx + slot] = poolIdx;

            if (slot < _chunkFirstFreePoolHint[chunkId])
                _chunkFirstFreePoolHint[chunkId] = slot;

            if (_chunkHasAnimatedCrossfade.IsCreated && _chunkHasAnimatedCrossfade[chunkId])
                _animatedPoolListDirty = true;

            StagePoolRefUpload(baseIdx + slot, 1);
            return slot;
        }

        // returns a pool to the free list when PlacePoolInChunk fails post-allocation
        private void ReleaseUnusedPool(int poolIdx)
        {
            _poolInUse[poolIdx] = false;
            _poolToChunk[poolIdx] = -1;
            _allocatedPoolCount--;
            ReturnPoolToFreeList(poolIdx);
        }

        // returns pool index, or -1 on failure. resizes if needed.
        private int AllocateSinglePool()
        {
            if (_freePools.Length == 0 && _deferredPoolFrees.Length > 0)
                DrainDeferredPoolFrees();

            if (_freePools.Length > 0)
            {
                int idx = _freePools[_freePools.Length - 1]; _freePools.RemoveAtSwapBack(_freePools.Length - 1);
                InvalidateStagedForPool(idx);
                _poolInUse[idx] = true;
                _allocatedPoolCount++;
                return idx;
            }

            // resize
            int newCapacity = _poolCapacity + math.max(1, _poolCapacity / 2);
            ResizePoolBuffer(newCapacity);

            if (_freePools.Length > 0)
            {
                int idx = _freePools[_freePools.Length - 1]; _freePools.RemoveAtSwapBack(_freePools.Length - 1);
                // no InvalidateStagedForPool needed - freshly grown pools have never been staged
                _poolInUse[idx] = true;
                _allocatedPoolCount++;
                return idx;
            }

            return -1;
        }

        // expand chunk bounds to include a new instance. gpuScale is the staged scale, which can
        // differ from instance.scale under ForcePositiveScale
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Bounds ExpandBoundsForInstance(Bounds current, in InstanceData instance, float3 gpuScale, in NativeArray<float3> protoBoundsCenter, in NativeArray<float> protoBoundsRadius, bool isEmpty)
        {
            int pi = instance.signatureIndex;
            float radius;
            float3 localCentre;
            if (protoBoundsRadius.IsCreated && pi >= 0 && pi < protoBoundsRadius.Length)
            {
                radius = protoBoundsRadius[pi];
                localCentre = protoBoundsCenter[pi];
            }
            else
            {
                radius = 1f;
                localCentre = float3.zero;
            }

            float maxScale = math.max(math.max(math.abs(gpuScale.x), math.abs(gpuScale.y)), math.abs(gpuScale.z));
            float extent = radius * maxScale;
            // the fitted radius is measured from the mesh bounds centre, not the pivot
            float3 pos = instance.position + math.rotate(instance.rotation, localCentre * gpuScale);

            if (isEmpty)
            {
                return new Bounds((Vector3)pos, new Vector3(extent * 2f, extent * 2f, extent * 2f));
            }

            current.Encapsulate((Vector3)(pos - extent));
            current.Encapsulate((Vector3)(pos + extent));
            return current;
        }

        // clear pool tracking state
        private void ClearPoolTrackingState(int poolIdx)
        {
            _poolOccupancy[poolIdx] = 0;
            _poolSlotMask[poolIdx] = 0;
            unsafe { UnsafeUtility.MemSet((byte*)_slotProtoIndex.GetUnsafePtr() + poolIdx * kPoolSize * sizeof(int), 0xFF, kPoolSize * sizeof(int)); }
        }

        // set slot bitmask for occupied slot count
        private void SetPoolSlotMask(int poolIdx, int slotsOccupied)
        {
            _poolSlotMask[poolIdx] = slotsOccupied >= 64 ? ~0UL
                : slotsOccupied > 0 ? (1UL << slotsOccupied) - 1UL : 0UL;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void InitializeNewPool(int poolIndex, int chunkId)
        {
            StageClear(poolIndex * kPoolSize, kPoolSize);
            ClearPoolTrackingState(poolIndex);
            _poolToChunk[poolIndex] = chunkId;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void IncrementProtoInstanceCount(int chunkId, int protoIdx, int globalSlot, bool isFlipped)
        {
            if (protoIdx < 0 || protoIdx >= _protoInstanceCounts.Length) return;
            // first instance for a proto with no commands yet: materialize
            if (_protoInstanceCounts[protoIdx] == 0 && !ProtoMaterialized(protoIdx))
            {
                _pendingProtoResizes.Add(protoIdx);
                RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
            }
            _protoInstanceCounts[protoIdx]++;
            if (_chunkProtoBreakdown.IsCreated && protoIdx < _renderSignatures.Count && protoIdx < _protoBreakdownStride)
                _chunkProtoBreakdown[chunkId * _protoBreakdownStride + protoIdx]++;
            if (_chunkLayerMask.IsCreated && protoIdx < _renderSignatures.Count)
                _chunkLayerMask[chunkId] |= 1u << _renderSignatures[protoIdx].layer;
            if (_chunkHasAnimatedCrossfade.IsCreated && _prototypeAnimatedCrossfade.IsCreated
                && protoIdx < _prototypeAnimatedCrossfade.Length && _prototypeAnimatedCrossfade[protoIdx]
                && !_chunkHasAnimatedCrossfade[chunkId])
            {
                _chunkHasAnimatedCrossfade[chunkId] = true;
                _animatedPoolListDirty = true;
            }
            if (_protoInstanceCountHWM != null && protoIdx < _protoInstanceCountHWM.Length
                && _protoInstanceCounts[protoIdx] > _protoInstanceCountHWM[protoIdx])
            {
                _protoInstanceCountHWM[protoIdx] = math.max(
                    _protoInstanceCounts[protoIdx] + _protoInstanceCounts[protoIdx] / 4,
                    _protoInstanceCounts[protoIdx] + 256);
                _pendingProtoResizes.Add(protoIdx);
                RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
            }

            if (_cachedNegativeScaleMode == NegativeScaleMode.FlipWinding && _slotFlipped.IsCreated)
            {
                _slotFlipped[globalSlot] = isFlipped;
                if (isFlipped && _protoFlipCounts.IsCreated && protoIdx < _protoFlipCounts.Length)
                {
                    int oldFlip = _protoFlipCounts[protoIdx];
                    _protoFlipCounts[protoIdx] = oldFlip + 1;
                    if (oldFlip == 0)
                    { _pendingProtoResizes.Add(protoIdx); RequestBatchRebuild(BatchRebuildScope.IncrementalFlush); }
                    if (_protoFlipCountHWM.IsCreated && protoIdx < _protoFlipCountHWM.Length
                        && _protoFlipCounts[protoIdx] > _protoFlipCountHWM[protoIdx])
                    {
                        _protoFlipCountHWM[protoIdx] = math.max(
                            _protoFlipCounts[protoIdx] + _protoFlipCounts[protoIdx] / 4,
                            _protoFlipCounts[protoIdx] + 64);
                        _pendingProtoResizes.Add(protoIdx);
                        RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void DecrementProtoInstanceCount(int chunkId, int protoIdx, int globalSlot)
        {
            if (protoIdx < 0 || protoIdx >= _protoInstanceCounts.Length) return;
            _protoInstanceCounts[protoIdx] = math.max(0, _protoInstanceCounts[protoIdx] - 1);
            if (_chunkProtoBreakdown.IsCreated && protoIdx < _renderSignatures.Count && protoIdx < _protoBreakdownStride)
            {
                int idx = chunkId * _protoBreakdownStride + protoIdx;
                int newCount = math.max(0, _chunkProtoBreakdown[idx] - 1);
                _chunkProtoBreakdown[idx] = newCount;
                if (newCount == 0)
                {
                    if (_chunkHasAnimatedCrossfade.IsCreated
                        && _prototypeAnimatedCrossfade.IsCreated && protoIdx < _prototypeAnimatedCrossfade.Length
                        && _prototypeAnimatedCrossfade[protoIdx])
                    {
                        bool has = RecomputeChunkHasAnimatedCrossfade(chunkId);
                        if (_chunkHasAnimatedCrossfade[chunkId] != has)
                            _animatedPoolListDirty = true;
                        _chunkHasAnimatedCrossfade[chunkId] = has;
                    }
                    if (_chunkLayerMask.IsCreated)
                        _chunkLayerMask[chunkId] = RecomputeChunkLayerMask(chunkId);
                }
            }

            if (_slotFlipped.IsCreated && _slotFlipped[globalSlot]
                && _protoFlipCounts.IsCreated && protoIdx < _protoFlipCounts.Length)
            {
                _protoFlipCounts[protoIdx] = math.max(0, _protoFlipCounts[protoIdx] - 1);
                _slotFlipped[globalSlot] = false;
            }
        }

        private bool RecomputeChunkHasAnimatedCrossfade(int chunkId)
        {
            if (!_chunkProtoBreakdown.IsCreated || !_prototypeAnimatedCrossfade.IsCreated) return false;
            int baseOffset = chunkId * _protoBreakdownStride;
            int limit = math.min(_protoBreakdownStride, _prototypeAnimatedCrossfade.Length);
            for (int p = 0; p < limit; p++)
                if (_chunkProtoBreakdown[baseOffset + p] > 0 && _prototypeAnimatedCrossfade[p])
                    return true;
            return false;
        }

        private uint RecomputeChunkLayerMask(int chunkId)
        {
            if (!_chunkProtoBreakdown.IsCreated) return 0;
            uint mask = 0;
            int baseOffset = chunkId * _protoBreakdownStride;
            int limit = math.min(_protoBreakdownStride, _renderSignatures.Count);
            for (int p = 0; p < limit; p++)
                if (_chunkProtoBreakdown[baseOffset + p] > 0)
                    mask |= 1u << _renderSignatures[p].layer;
            return mask;
        }

        // re-derive maxShadowCascade / shadowDistanceSq for every active chunk after a prototype's shadow mask changed.
        // both are CPU-only (consumed by the shadow chunk sweep, never uploaded), so no GPU work here. only WriteChunk and
        // UpdateChunkShadowParamsForProto raise them, so a mask going 0 -> nonzero needs this full re-derive to widen them.
        private void RecomputeAllChunkShadowParams()
        {
            if (!_chunkSystemInitialized || !_chunks.IsCreated) return;
            // an in-flight sweep reads _chunks with safety checks disabled, so rewriting it here would race
            _shadowSweepHandle.Complete();
            bool hasCascadeData = _prototypeMaxShadowCascade.IsCreated;
            bool hasDistData = _prototypeMaxShadowDistance.IsCreated;
            for (int a = 0; a < _allocatedCount; a++)
            {
                int chunkId = _activeChunks[a];
                var chunk = _chunks[chunkId];
                if (!chunk.isWritten) continue;
                RecomputeChunkShadowParams(chunkId, ref chunk, hasCascadeData, hasDistData);
                _chunks[chunkId] = chunk;
            }
            // raised cascades must re-enter the shadow sweep list
            _shadowChunksDirty = true;
        }

        private void RecomputeChunkShadowParams(int chunkId, ref ChunkData chunk, bool hasCascadeData, bool hasDistData)
        {
            // no breakdown / mask to scan: stay conservative so shadows are never under-culled
            if (!_chunkProtoBreakdown.IsCreated || !_prototypeShadowMaskCache.IsCreated)
            {
                chunk.maxShadowCascade = 4u;
                chunk.shadowDistanceSq = 0f;
                chunk.anyProtoUsesSceneShadowDistance = false;
                chunk.useImproperShadowFrustumCulling = false;
                chunk.improperShadowFrustumPadding = 0f;
                return;
            }

            int maxCascades = 0;
            float maxDist = 0f;
            bool anyUnlimited = false;
            bool anyScene = false;
            bool hasImproperFrustumData = _prototypeImproperShadowFrustumPadding.IsCreated;
            float improperPad = 0f;
            bool improperOptIn = false;
            bool improperOptOut = false;

            int baseOffset = chunkId * _protoBreakdownStride;
            int limit = math.min(_protoBreakdownStride, _renderSignatures.Count);
            for (int p = 0; p < limit; p++)
            {
                if (_chunkProtoBreakdown[baseOffset + p] == 0) continue;
                if (p >= _prototypeShadowMaskCache.Length || _prototypeShadowMaskCache[p] == 0) continue;

                if (hasCascadeData && p < _prototypeMaxShadowCascade.Length)
                {
                    int c = _prototypeMaxShadowCascade[p];
                    if (c > maxCascades) maxCascades = c;
                }
                if (hasDistData && !anyUnlimited && p < _prototypeMaxShadowDistance.Length)
                {
                    // the loop above already skipped protos whose shadow mask is 0
                    float d = _prototypeMaxShadowDistance[p];
                    if (d == kUseSceneShadowDistance) anyScene = true;
                    else if (d <= 0f) anyUnlimited = true;
                    else if (d > maxDist) maxDist = d;
                }
                if (hasImproperFrustumData && !improperOptOut && p < _prototypeImproperShadowFrustumPadding.Length)
                {
                    float pad = _prototypeImproperShadowFrustumPadding[p];
                    if (pad < 0f) improperOptOut = true;
                    else { improperOptIn = true; improperPad = math.max(improperPad, pad); }
                }
            }

            chunk.maxShadowCascade = (!hasCascadeData && !hasDistData) ? 4u : (uint)maxCascades;
            chunk.shadowDistanceSq = anyUnlimited ? 0f : maxDist * maxDist;
            chunk.anyProtoUsesSceneShadowDistance = anyScene && !anyUnlimited;
            chunk.useImproperShadowFrustumCulling = improperOptIn && !improperOptOut;
            chunk.improperShadowFrustumPadding = improperPad;
        }

        #endregion

        #region Incremental Instance API

        /// <summary>
        /// Add a single instance to a chunk. Returns global slot index, or -1 if chunk is full.
        /// </summary>
        public int AddInstance(int chunkId, InstanceData instance)
        {
#if DEBUG
            using var _ai = s_MarkerAddInstance.Auto();
#endif
            if (!_chunkSystemInitialized)
            {
                Debug.LogError("BRGInstancedRenderer: Chunk system not initialized.");
                return -1;
            }
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid or inactive chunk ID {chunkId}");
                return -1;
            }

            var chunk = _chunks[chunkId];
            int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;

            // find pool with free slot - iterate stable, skip -1 holes
            int hint = _chunkFirstFreePoolHint[chunkId];
            int targetPool = -1;
            for (int p = hint; p < chunk.poolCount; p++)
            {
                int candidate = _chunkPools[poolBaseIdx + p];
                if (candidate < 0) continue;
                if (_poolOccupancy[candidate] < kPoolSize)
                {
                    targetPool = candidate;
                    _chunkFirstFreePoolHint[chunkId] = p;
                    break;
                }
            }

            // allocate new pool if needed
            if (targetPool < 0)
            {
                int newPool = AllocateSinglePool();
                if (newPool < 0) return -1;

                InitializeNewPool(newPool, chunkId);
                if (PlacePoolInChunk(chunkId, newPool, ref chunk) < 0)
                {
                    ReleaseUnusedPool(newPool);
                    return -1;
                }

                _chunks[chunkId] = chunk;
                targetPool = newPool;
            }

            int localSlot = BRGBurstHelpers.FindAndClaimFreeSlot(ref _poolSlotMask, targetPool);
#if DEBUG
            Debug.Assert(localSlot >= 0, "FindAndClaimFreeSlot returned -1 despite occupancy < kPoolSize");
#endif

            int globalSlot = targetPool * kPoolSize + localSlot;

            // pack and stage
#if DEBUG
            Debug.Assert(instance.signatureIndex >= 0 && instance.signatureIndex < _renderSignatures.Count);
#endif
            var s = instance.scale;
            if (_cachedNegativeScaleMode == NegativeScaleMode.ForcePositiveScale && s.x * s.y * s.z < 0f) s.x = -s.x;
            _writeChunkGpuBuffer[0] = new GPUStagedInstanceData
            {
                position = instance.position,
                rotation = instance.rotation.value,
                scale = s,
                sigDensityPacked = GPUStagedInstanceData.Pack(instance.signatureIndex, BRGBurstHelpers.StableDensityHash(instance.position))
            };
            StageUpload(_writeChunkGpuBuffer, 0, globalSlot, 1);
            _lightProbes?.SampleAndStageSingle(in instance, globalSlot);
            ResetFadeStatesForSlots(globalSlot, 1);

            _poolOccupancy[targetPool]++;
            // advance hint past full pool
            if (_poolOccupancy[targetPool] >= kPoolSize)
                _chunkFirstFreePoolHint[chunkId] = _chunkFirstFreePoolHint[chunkId] + 1;
            _slotProtoIndex[globalSlot] = instance.signatureIndex;
            IncrementProtoInstanceCount(chunkId, instance.signatureIndex, globalSlot, s.x * s.y * s.z < 0f);

            // expand bounds
            Bounds newBounds = ExpandBoundsForInstance(chunk.bounds, in instance, s, in _protoBoundsCenter, in _protoBoundsRadius, chunk.instanceCount == 0);
            chunk.instanceCount++;
            chunk.bounds = newBounds;
            chunk.isWritten = true;

            UpdateChunkShadowParamsForProto(ref chunk, instance.signatureIndex);

            _chunks[chunkId] = chunk;

        #if DEBUG
            _totalInstanceCount++;
        #endif

            UpdateChunkGPUState(chunkId);
            return globalSlot;
        }


        /// <summary>
        /// Add multiple instances to a chunk. Writes global slot indices to outSlotIndices (-1 if full).
        /// </summary>
        public void AddInstances(int chunkId, NativeArray<InstanceData> instances, int count, NativeArray<int> outSlotIndices)
        {
#if DEBUG
            using var _ais = s_MarkerAddInstances.Auto();
            Debug.Assert(count >= 0 && count <= instances.Length);
            Debug.Assert(outSlotIndices.Length >= count);
#endif
            if (!_chunkSystemInitialized)
            {
                Debug.LogError("BRGInstancedRenderer: Chunk system not initialized.");
                for (int i = 0; i < count; i++) outSlotIndices[i] = -1;
                return;
            }
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid or inactive chunk ID {chunkId}");
                for (int i = 0; i < count; i++) outSlotIndices[i] = -1;
                return;
            }

            var chunk = _chunks[chunkId];
            int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;
            Bounds bounds = chunk.bounds;
            int addedCount = 0;

            // contiguous ranges within same pool for batched staging
            int batchPool = -1;
            int batchStartSlot = -1;
            int batchCount = 0;

            for (int i = 0; i < count; i++)
            {
                var inst = instances[i];

                // find pool with free slot - iterate stable, skip -1 holes
                int hintP = _chunkFirstFreePoolHint[chunkId];
                int targetPool = -1;
                for (int p = hintP; p < chunk.poolCount; p++)
                {
                    int candidate = _chunkPools[poolBaseIdx + p];
                    if (candidate < 0) continue;
                    if (_poolOccupancy[candidate] < kPoolSize)
                    {
                        targetPool = candidate;
                        _chunkFirstFreePoolHint[chunkId] = p;
                        break;
                    }
                }

                // need new pool
                if (targetPool < 0)
                {
                    // flush pending batch before pool allocation
                    if (batchCount > 0)
                    {
                        StageUpload(_writeChunkGpuBuffer, 0, batchStartSlot, batchCount);
                        ResetFadeStatesForSlots(batchStartSlot, batchCount);
                        batchCount = 0;
                        batchPool = -1;
                    }

                    int newPool = AllocateSinglePool();
                    if (newPool < 0) { outSlotIndices[i] = -1; continue; }

                    InitializeNewPool(newPool, chunkId);
                    if (PlacePoolInChunk(chunkId, newPool, ref chunk) < 0)
                    {
                        ReleaseUnusedPool(newPool);
                        outSlotIndices[i] = -1;
                        continue;
                    }

                    targetPool = newPool;
                }

                // find free slot via bitmask
                int localSlot = BRGBurstHelpers.FindAndClaimFreeSlot(ref _poolSlotMask, targetPool);
#if DEBUG
                Debug.Assert(localSlot >= 0, "FindAndClaimFreeSlot returned -1 despite occupancy < kPoolSize");
#endif

                int globalSlot = targetPool * kPoolSize + localSlot;
                outSlotIndices[i] = globalSlot;

                // pack GPU data
                var s = inst.scale;
                if (_cachedNegativeScaleMode == NegativeScaleMode.ForcePositiveScale && s.x * s.y * s.z < 0f) s.x = -s.x;
                var gpuData = new GPUStagedInstanceData
                {
                    position = inst.position,
                    rotation = inst.rotation.value,
                    scale = s,
                    sigDensityPacked = GPUStagedInstanceData.Pack(inst.signatureIndex, BRGBurstHelpers.StableDensityHash(inst.position))
                };

                // try to extend current batch
                if (targetPool == batchPool && globalSlot == batchStartSlot + batchCount)
                {
                    _writeChunkGpuBuffer[batchCount] = gpuData;
                    batchCount++;
                }
                else
                {
                    // flush previous batch
                    if (batchCount > 0)
                    {
                        StageUpload(_writeChunkGpuBuffer, 0, batchStartSlot, batchCount);
                        ResetFadeStatesForSlots(batchStartSlot, batchCount);
                    }
                    // start new batch
                    _writeChunkGpuBuffer[0] = gpuData;
                    batchPool = targetPool;
                    batchStartSlot = globalSlot;
                    batchCount = 1;
                }

                _lightProbes?.SampleAndStageSingle(in inst, globalSlot);

                // update tracking
                _poolOccupancy[targetPool]++;
                if (_poolOccupancy[targetPool] >= kPoolSize)
                    _chunkFirstFreePoolHint[chunkId] = _chunkFirstFreePoolHint[chunkId] + 1;
                _slotProtoIndex[globalSlot] = inst.signatureIndex;
                IncrementProtoInstanceCount(chunkId, inst.signatureIndex, globalSlot, inst.scale.x * inst.scale.y * inst.scale.z < 0f);
                UpdateChunkShadowParamsForProto(ref chunk, inst.signatureIndex);

                bounds = ExpandBoundsForInstance(bounds, in inst, s, in _protoBoundsCenter, in _protoBoundsRadius, chunk.instanceCount == 0 && addedCount == 0);
                addedCount++;
            }

            // flush final batch
            if (batchCount > 0)
            {
                StageUpload(_writeChunkGpuBuffer, 0, batchStartSlot, batchCount);
                ResetFadeStatesForSlots(batchStartSlot, batchCount);
            }

            if (addedCount > 0)
            {
                chunk.instanceCount += addedCount;
                chunk.bounds = bounds;
                chunk.isWritten = true;
                _chunks[chunkId] = chunk;

            #if DEBUG
                _totalInstanceCount += addedCount;
            #endif

                UpdateChunkGPUState(chunkId);
            }
        }

        /// <summary>
        /// Append instances using only new pools. Returns number placed.
        /// </summary>
        public int AppendInstances(int chunkId, NativeArray<InstanceData> instances, int srcOffset, int count, NativeArray<int> outSlotIndices)
        {
            if (!_chunkSystemInitialized)
            {
                for (int i = 0; i < count; i++) outSlotIndices[i] = -1;
                return 0;
            }
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                for (int i = 0; i < count; i++) outSlotIndices[i] = -1;
                return 0;
            }
            if (count <= 0) return 0;

            var chunk = _chunks[chunkId];
            int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;
            Bounds bounds = chunk.bounds;
            int placed = 0;

            _lightProbes?.BeginBatchSample(instances, srcOffset, math.min(count, _maxPoolRefsPerChunk * kPoolSize));

            while (placed < count)
            {
                int newPool = AllocateSinglePool();
                if (newPool < 0) break;

                _poolToChunk[newPool] = chunkId;
                if (PlacePoolInChunk(chunkId, newPool, ref chunk) < 0)
                {
                    ReleaseUnusedPool(newPool);
                    break;
                }

                int slotBase = newPool * kPoolSize;
                int slotsToFill = math.min(count - placed, kPoolSize);

                // pack GPU data via Burst job
                new PackInstanceDataJob
                {
                    instances = instances,
                    srcOffset = srcOffset + placed,
                    forcePositiveScale = _cachedNegativeScaleMode == NegativeScaleMode.ForcePositiveScale,
                    gpuBuffer = _writeChunkGpuBuffer
                }.Run(slotsToFill);
                StageUpload(_writeChunkGpuBuffer, 0, slotBase, slotsToFill);
                _lightProbes?.StageBatchRun(placed, slotsToFill, slotBase);
                ResetFadeStatesForSlots(slotBase, slotsToFill);

                // set occupancy and bitmasks
                _poolOccupancy[newPool] = slotsToFill;
                SetPoolSlotMask(newPool, slotsToFill);

                // track slot -> proto mapping
                for (int s = 0; s < slotsToFill; s++)
                {
                    int globalSlot = slotBase + s;
                    outSlotIndices[placed + s] = globalSlot;
                    var inst = instances[srcOffset + placed + s];
                    int pi = inst.signatureIndex;
                    _slotProtoIndex[globalSlot] = pi;
                    IncrementProtoInstanceCount(chunkId, pi, globalSlot, inst.scale.x * inst.scale.y * inst.scale.z < 0f);

                    bounds = ExpandBoundsForInstance(bounds, in inst, _writeChunkGpuBuffer[s].scale, in _protoBoundsCenter, in _protoBoundsRadius, chunk.instanceCount == 0 && placed == 0 && s == 0);

                    UpdateChunkShadowParamsForProto(ref chunk, pi);
                }

                // clear trailing empty slots
                for (int s = slotsToFill; s < kPoolSize; s++)
                    _slotProtoIndex[slotBase + s] = -1;
                if (slotsToFill < kPoolSize)
                    StageClear(slotBase + slotsToFill, kPoolSize - slotsToFill);

                placed += slotsToFill;
            }

            // fill remaining outputs with -1
            for (int i = placed; i < count; i++)
                outSlotIndices[i] = -1;

            if (placed > 0)
            {
                chunk.instanceCount += placed;
                chunk.bounds = bounds;
                chunk.isWritten = true;
                _chunks[chunkId] = chunk;

            #if DEBUG
                _totalInstanceCount += placed;
            #endif

                UpdateChunkGPUState(chunkId);
            }

            return placed;
        }

        /// <summary>
        /// Remove a single instance by global slot index. Bounds are not recalculated.
        /// </summary>
        public void RemoveInstance(int chunkId, int globalSlotIndex)
        {
#if DEBUG
            using var _ri = s_MarkerRemoveInstance.Auto();
#endif
#if UNITY_EDITOR
            _pickingEntries.Remove(globalSlotIndex);
#endif
            if (!_chunkSystemInitialized)
            {
                Debug.LogError("BRGInstancedRenderer: Chunk system not initialized.");
                return;
            }
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid or inactive chunk ID {chunkId}");
                return;
            }
            if (globalSlotIndex < 0 || globalSlotIndex >= _poolCapacity * kPoolSize)
                return;

            int poolIdx = globalSlotIndex / kPoolSize;
            int localSlot = globalSlotIndex % kPoolSize;

            // ownership check via reverse map
            if (_poolToChunk[poolIdx] != chunkId)
            {
                Debug.LogError($"BRGInstancedRenderer: Pool {poolIdx} does not belong to chunk {chunkId}");
                return;
            }

            // check slot is occupied
            int bit = localSlot;
            if ((_poolSlotMask[poolIdx] & (1UL << bit)) == 0)
            {
                Debug.LogWarning($"BRGInstancedRenderer: Slot {globalSlotIndex} is already empty");
                return;
            }

            // pending direct patches/colors/overrides must not outlive the slot -
            // flush them onto the dying instance before the slot can be reused
            if (_poolRmwStagedFrame[poolIdx] == _renderCycleCounter
                && (_trsPatchWriteCursor != 0 || _colorStagingWriteCursor != 0 || _sigOverrideStagingWriteCursor != 0))
            {
                FlushInstanceUploads();
                FlushTRSPatchUploads();
                FlushColorUploads();
                FlushSigOverrideUploads();
            }

            // a flushed patch marks the dying slot for recompute; a same-frame reuse
            // must not double-consume the new occupant's position
            if (_slotNeedsMatrix.IsCreated)
                _slotNeedsMatrix[globalSlotIndex] = false;

            SplitUploadsAndClear(globalSlotIndex, 1);
            _lightProbes?.ClearSlots(globalSlotIndex, 1);
            ResetFadeStatesForSlots(globalSlotIndex, 1);

            _poolSlotMask[poolIdx] &= ~(1UL << bit);
            _poolOccupancy[poolIdx]--;
            // reset hint
            _chunkFirstFreePoolHint[chunkId] = 0;

            int encoded = _slotProtoIndex[globalSlotIndex];
            int protoIdx = encoded <= -2 ? -(encoded + 2) : encoded; // decode disabled slots
            _slotProtoIndex[globalSlotIndex] = -1;
            DecrementProtoInstanceCount(chunkId, protoIdx, globalSlotIndex);

            var rmCd = _chunks[chunkId];
            rmCd.instanceCount--;
            _chunks[chunkId] = rmCd;

        #if DEBUG
            _totalInstanceCount--;
        #endif

            if (_poolOccupancy[poolIdx] == 0)
                FreePoolFromChunk(chunkId, poolIdx);
            else
                UpdateChunkGPUState(chunkId);
        }

        /// <summary>
        /// Enable or disable a single instance. Disabled instances are invisible to culling
        /// but keep their slot, TRS data, and pool allocation. Re-enabling restores visibility.
        /// Direct usage of this method is not protected against multiple instance manipulations per frame.
        /// Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html
        /// </summary>
        public void SetInstanceEnabled(int globalSlotIndex, bool enabled)
        {
            if (!_chunkSystemInitialized) return;
            int totalSlots = _poolCapacity * kPoolSize;
            if (globalSlotIndex < 0 || globalSlotIndex >= totalSlots) return;

            int encoded = _slotProtoIndex[globalSlotIndex];

            if (enabled)
            {
                // already enabled or empty
                if (encoded >= 0 || encoded == -1) return;

                int realProto = -(encoded + 2);
                _slotProtoIndex[globalSlotIndex] = realProto;
                StageSigOverride(globalSlotIndex, realProto);
            }
            else
            {
                // already disabled or empty
                if (encoded < 0) return;

                _slotProtoIndex[globalSlotIndex] = -(encoded + 2);
                StageSigOverride(globalSlotIndex, -1);
            }
        }

        // returns true if the slot is occupied and enabled (positive _slotProtoIndex)
        public bool IsInstanceEnabled(int globalSlotIndex)
        {
            if (!_chunkSystemInitialized) return false;
            int totalSlots = _poolCapacity * kPoolSize;
            if (globalSlotIndex < 0 || globalSlotIndex >= totalSlots) return false;
            return _slotProtoIndex[globalSlotIndex] >= 0;
        }

        // free a single pool via sentinel write; position retained for InstanceLink stability
        private void FreePoolFromChunk(int chunkId, int poolIdx)
        {
            var chunk = _chunks[chunkId];
            int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;

            int freedPos = -1;
            for (int p = 0; p < chunk.poolCount; p++)
            {
                if (_chunkPools[poolBaseIdx + p] == poolIdx) { _chunkPools[poolBaseIdx + p] = -1; freedPos = p; break; }
            }
            if (freedPos < 0) return;

            // staged data invalidation deferred to allocation time via _poolStagedFrame
            if (_poolInUse[poolIdx])
            {
                _poolInUse[poolIdx] = false;
                _allocatedPoolCount--;
                _poolToChunk[poolIdx] = -1;
                ReturnPoolToFreeList(poolIdx);
            }

            if (freedPos < _chunkFirstFreePoolHint[chunkId])
                _chunkFirstFreePoolHint[chunkId] = freedPos;
            _poolSlotMask[poolIdx] = 0;

            if (_chunkHasAnimatedCrossfade.IsCreated && _chunkHasAnimatedCrossfade[chunkId])
                _animatedPoolListDirty = true;

            StagePoolRefUpload(poolBaseIdx + freedPos, 1);
            _chunks[chunkId] = chunk;

            UpdateChunkGPUState(chunkId);
            _poolCompactionDirty = true;
        }

        /// <summary>
        /// Update chunk bounds. Use after removals have made bounds too loose.
        /// </summary>
        public void RecalculateChunkBounds(int chunkId, Bounds newBounds)
        {
            if (!_chunkSystemInitialized) return;
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid or inactive chunk ID {chunkId}");
                return;
            }

            var rcCd = _chunks[chunkId];
            rcCd.bounds = newBounds;
            _chunks[chunkId] = rcCd;

            UpdateChunkGPUState(chunkId);
        }

        // for newly allocated overflow chunks
        internal void CopyChunkSettings(int sourceChunkId, int destChunkId)
        {
            var source = _chunks[sourceChunkId];
            var dest = _chunks[destChunkId];
            dest.cullDistanceSq = source.cullDistanceSq;
            dest.instanceCullDistanceSq = source.instanceCullDistanceSq;
            _chunks[destChunkId] = dest;
            _chunkEnabled[destChunkId] = _chunkEnabled[sourceChunkId];
        }

        /// <summary>
        /// Update a chunk's cull distances at runtime. cullDistance is the CPU chunk-level cull,
        /// instanceCullDistance is the per-instance GPU cull. Pass float.MaxValue to disable either.
        /// </summary>
        public void SetChunkCullDistances(int chunkId, float cullDistance, float instanceCullDistance)
        {
            if (!_chunkSystemInitialized) return;
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid or inactive chunk ID {chunkId}");
                return;
            }

            var cd = _chunks[chunkId];
            cd.cullDistanceSq = cullDistance * cullDistance;
            cd.instanceCullDistanceSq = instanceCullDistance >= float.MaxValue ? float.MaxValue : instanceCullDistance * instanceCullDistance;
            _chunks[chunkId] = cd;

            UpdateChunkGPUState(chunkId);
        }

        /// <summary>
        /// Enable or disable a chunk for rendering. Disabled chunks are culled on CPU before any GPU work.
        /// </summary>
        public void SetChunkEnabled(int chunkId, bool enabled)
        {
            if (!_chunkSystemInitialized) return;
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId])
            {
                Debug.LogError($"BRGInstancedRenderer: Invalid or inactive chunk ID {chunkId}");
                return;
            }
            _chunkEnabled[chunkId] = enabled;
            _shadowChunksDirty = true;
        }

        public bool GetChunkEnabled(int chunkId)
        {
            if (!_chunkSystemInitialized) return false;
            if (chunkId < 0 || chunkId >= _maxChunks || !_chunkSlotActive[chunkId]) return false;
            return _chunkEnabled[chunkId];
        }

        #endregion

    }
}
