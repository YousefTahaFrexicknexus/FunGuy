// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
#if UNITY_EDITOR
using Unity.Profiling;
#endif

namespace BRGInstancedRenderer
{
    /// <summary>per-instance SH light probe sampling, packing, and GPU staging.</summary>
    internal class BRGLightProbes : IDisposable
    {
        private BRGRenderer _renderer;
        private bool _initialized;

        // position cache for re-sampling on light probe bake
        private NativeArray<float3> _cachedPositions;
        private int _totalSlots;

        private GraphicsBuffer _stagingSHBuffer;
        private int _stagingSHUintCapacity;
        private int _stagingSHUintCursor;

        // live slot per staged instance, identity-mapped to the SH arena. -1 marks an entry
        // superseded by a later stage of the same slot within this window
        private NativeList<int> _shDstSlots;
        private NativeArray<ulong> _shSlotStamp;   // slot -> (epoch << 32) | arena index
        private uint _shEpoch;
        private GraphicsBuffer _shDstSlotBuffer;
        private int _shDstSlotCapacity;
        private NativeArray<int> _slotScratch;

        private SphericalHarmonicsL2 _cachedAmbientProbe;
        private bool _ambientProbeCached;

        // grow-only sampling scratch; the query samples one probe per positions element, so every
        // call slices all four to exactly count
        private NativeArray<Vector3> _samplePositions;
        private NativeArray<int> _tetraScratch;
        private NativeArray<SphericalHarmonicsL2> _shResults;
        private NativeArray<Vector4> _occlusionResults;

        private bool _tetraSeedsValid;

        // rebuilt each Tick - the query snapshots the ambient probe at construction, so holding one
        // across frames freezes lighting for every instance that falls back to ambient
        private LightProbesQuery _query;

        // packing scratch - 8 float4 per instance, AoS
        private NativeArray<float4> _packBuffer;

        private const int kFloat4sPerInstance = BRGRenderer.kSHFloat4sPerInstance;
        private const int kBytesPerInstance = BRGRenderer.kSHBytesPerInstance;      // 128
        private const int kInitialScratchSize = 256;
        private const int kInitialStagingUintCapacity = 32768;

        // below this the schedule + fence round trip costs more than the walk it parallelises
        private const int kMinParallelSamples = 256;

#if UNITY_EDITOR
        static readonly ProfilerMarker s_MarkerResample = new ProfilerMarker("BRGIR.LightProbeResample");
        static readonly ProfilerMarker s_MarkerQuery = new ProfilerMarker("BRGIR.LightProbeQuery");
        // fence time, not walk time - do not compare this against LightProbeQuery
        static readonly ProfilerMarker s_MarkerQueryWait = new ProfilerMarker("BRGIR.LightProbeQueryWait");
        static readonly ProfilerMarker s_MarkerPack = new ProfilerMarker("BRGIR.LightProbePack");
#endif

        // SH coefficient index reference:
        // sphericalHarmonicsL2[channel, coefficient]:
        //   channel: 0=R, 1=G, 2=B
        //   coefficients: 0=Y00(DC), 1=Y1-1, 2=Y10, 3=Y11, 4=Y2-2, 5=Y2-1, 6=Y20, 7=Y21, 8=Y22

        public void Initialize(BRGRenderer renderer, int totalSlots)
        {
            if (_initialized) return;

            _renderer = renderer;
            _totalSlots = totalSlots;

            _cachedPositions = new NativeArray<float3>(totalSlots, Allocator.Persistent);

            _shDstSlots = new NativeList<int>(1024, Allocator.Persistent);
            _shSlotStamp = new NativeArray<ulong>(math.max(1, totalSlots), Allocator.Persistent);
            _shEpoch = 1; // a zero-initialised stamp must never match
            _stagingSHUintCapacity = 0;
            _stagingSHUintCursor = 0;

            int initialArraySize = math.max(BRGRenderer.kPoolSize, kInitialScratchSize);
            AllocScratch(initialArraySize);
#if DEBUG
            AssertSHLayout();
#endif
            _packBuffer = new NativeArray<float4>(initialArraySize * kFloat4sPerInstance, Allocator.Persistent);

            LightProbes.lightProbesUpdated += OnLightProbesUpdated;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;

            _initialized = true;
        }

        public void Dispose()
        {
            LightProbes.lightProbesUpdated -= OnLightProbesUpdated;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;

            _cachedPositions.DisposeIfCreated();
            _shDstSlots.DisposeIfCreated();
            _shSlotStamp.DisposeIfCreated();
            _slotScratch.DisposeIfCreated();
            _shDstSlotBuffer?.Dispose();
            _shDstSlotBuffer = null;
            _shDstSlotCapacity = 0;
            _packBuffer.DisposeIfCreated();

            _stagingSHBuffer?.Dispose();
            _stagingSHBuffer = null;

            DisposeScratch();
            if (_query.IsCreated) _query.Dispose();

            _renderer = null;
            _initialized = false;
        }

        public void OnPoolResize(int newTotalSlots)
        {
            if (!_initialized) return;

            var newPositions = new NativeArray<float3>(newTotalSlots, Allocator.Persistent);
            if (_cachedPositions.IsCreated)
            {
                int copyCount = math.min(_totalSlots, newTotalSlots);
                NativeArray<float3>.Copy(_cachedPositions, 0, newPositions, 0, copyCount);
                _cachedPositions.Dispose();
            }
            _cachedPositions = newPositions;
            _totalSlots = newTotalSlots;
            _stagingSHUintCapacity = 0;

            // indexed by live slot, so it has to grow with the slot space
            _shSlotStamp.DisposeIfCreated();
            _shSlotStamp = new NativeArray<ulong>(math.max(1, newTotalSlots), Allocator.Persistent);
            _shEpoch++;
        }

        // keeps cached sample positions valid across a floating origin shift
        public void ShiftCachedPositions(float3 offset)
        {
            if (!_initialized || !_cachedPositions.IsCreated) return;

            for (int i = 0; i < _cachedPositions.Length; i++)
                _cachedPositions[i] += offset;
        }

        public void SampleAndStageSingle(in InstanceData instance, int liveSlotIndex)
        {
            if (!_initialized) return;

            var pos = instance.position;
            _samplePositions[0] = new Vector3(pos.x, pos.y, pos.z);
            _cachedPositions[liveSlotIndex] = pos;

            SampleRange(1);
            unsafe { PackAndStage(_shResults, _occlusionResults, 0, 1, null, liveSlotIndex); }
        }

        // one probe query for a whole chunk write; stage per slot range via StageBatchScatter/Run
        public void BeginBatchSample(NativeArray<InstanceData> instances, int srcOffset, int count)
        {
            if (!_initialized || count <= 0) return;

            EnsureArrayCapacity(count);

            for (int i = 0; i < count; i++)
            {
                var pos = instances[srcOffset + i].position;
                _samplePositions[i] = new Vector3(pos.x, pos.y, pos.z);
            }

            SampleRange(count);
        }

        /// <summary>
        /// Chunk path. Destinations come straight from the scatter array the fused job builds,
        /// so pool order is irrelevant - firstSlot + i would be wrong for a fragmented chunk.
        /// </summary>
        public unsafe void StageBatchScatter(int batchIndex, int count, NativeArray<uint> dstSlots, int dstOffset)
        {
            if (!_initialized || count <= 0) return;

            for (int i = 0; i < count; i++)
            {
                uint slot = dstSlots[dstOffset + i];
                if (slot >= (uint)_totalSlots) continue;
                var p = _samplePositions[batchIndex + i];
                _cachedPositions[(int)slot] = new float3(p.x, p.y, p.z);
            }

            EnsureSlotScratch(count);
            for (int i = 0; i < count; i++) _slotScratch[i] = (int)dstSlots[dstOffset + i];
            PackAndStage(_shResults, _occlusionResults, batchIndex, count,
                (int*)_slotScratch.GetUnsafePtr(), 0);
        }

        /// <summary>Contiguous run - AppendInstances fills one fresh pool at a time.</summary>
        public unsafe void StageBatchRun(int batchIndex, int count, int firstSlot)
        {
            if (!_initialized || count <= 0) return;

            for (int i = 0; i < count; i++)
            {
                var p = _samplePositions[batchIndex + i];
                _cachedPositions[firstSlot + i] = new float3(p.x, p.y, p.z);
            }

            PackAndStage(_shResults, _occlusionResults, batchIndex, count, null, firstSlot);
        }

        public void ClearSlots(int slotOffset, int count)
        {
            if (!_initialized || !_cachedPositions.IsCreated) return;

            for (int i = 0; i < count && slotOffset + i < _totalSlots; i++)
                _cachedPositions[slotOffset + i] = float3.zero;
        }

        public void Flush()
        {
            int n = _shDstSlots.IsCreated ? _shDstSlots.Length : 0;
            if (n == 0) { _stagingSHUintCursor = 0; return; }
#if DEBUG
            Debug.Assert(_stagingSHUintCursor == n * kFloat4sPerInstance * 4,
                "BRGLightProbes: SH arena and destination list are desynced");
#endif
            int totalSlots = _renderer.PoolCapacity * _renderer.PoolSize;
            if (totalSlots > 0)
            {
                EnsureDstSlotBuffer(n);
                _shDstSlotBuffer.SetData(_shDstSlots.AsArray(), 0, 0, n);

                // byte offset after O2W + W2O + PrevM
                int shBaseBytes = totalSlots * 3 * 12 * sizeof(float);
                _renderer.DispatchScatterSH(_stagingSHBuffer, _shDstSlotBuffer, n, shBaseBytes);
            }

            _shDstSlots.Clear();
            _stagingSHUintCursor = 0;
            // stale stamps point at arena indices that no longer exist. without this bump the
            // next append would sentinel a live destination through a stale index
            _shEpoch++;
        }

        private void EnsureDstSlotBuffer(int needed)
        {
            if (_shDstSlotBuffer != null && needed <= _shDstSlotCapacity) return;
            int newCap = math.max(needed, math.max(_shDstSlotCapacity * 2, 1024));
            _shDstSlotBuffer?.Dispose();
            _shDstSlotBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, newCap, sizeof(int));
            _shDstSlotBuffer.name = "BRGIR_SHDstSlots";
            _shDstSlotCapacity = newCap;
        }

        private void EnsureSlotScratch(int needed)
        {
            if (_slotScratch.IsCreated && _slotScratch.Length >= needed) return;
            _slotScratch.DisposeIfCreated();
            _slotScratch = new NativeArray<int>(math.ceilpow2(math.max(needed, 256)), Allocator.Persistent);
        }

        public void ResampleAllLightProbes()
        {
            if (!_initialized || _renderer == null) return;

            _tetraSeedsValid = false;

            var poolInUse = _renderer.PoolInUse;
            var slotMask = _renderer.PoolSlotMask;
            int poolCapacity = _renderer.PoolCapacity;

            if (!poolInUse.IsCreated || !slotMask.IsCreated || !_cachedPositions.IsCreated)
                return;

#if UNITY_EDITOR
            using var _rs = s_MarkerResample.Auto();
#endif

            using var activeSlots = new NativeList<int>(1024, Allocator.Temp);

            for (int poolIdx = 0; poolIdx < poolCapacity; poolIdx++)
            {
                if (!poolInUse[poolIdx]) continue;

                ulong mask = slotMask[poolIdx];
                int slotBase = poolIdx * BRGRenderer.kPoolSize;
                while (mask != 0)
                {
                    int bit = math.tzcnt(mask);
                    mask &= mask - 1;

                    int globalSlot = slotBase + bit;
                    if (globalSlot < _totalSlots)
                        activeSlots.Add(globalSlot);
                }
            }

            if (activeSlots.Length == 0) return;

            int batchSize = 1024;
            for (int batchStart = 0; batchStart < activeSlots.Length; batchStart += batchSize)
            {
                int count = math.min(batchSize, activeSlots.Length - batchStart);
                EnsureArrayCapacity(count);

                for (int i = 0; i < count; i++)
                {
                    var pos = _cachedPositions[activeSlots[batchStart + i]];
                    _samplePositions[i] = (Vector3)pos;
                }

                SampleRange(count);

                // the scatter form takes arbitrary destinations, so the run coalescing that
                // existed only to keep region copies long is gone. no _cachedPositions write-back
                // here: _samplePositions was filled FROM _cachedPositions above
                unsafe
                {
                    PackAndStage(_shResults, _occlusionResults, 0, count,
                        (int*)activeSlots.GetUnsafePtr() + batchStart, 0);
                }
            }
        }

        public void Tick()
        {
            if (!_initialized) return;

            // drop last frame's query first - it holds a stale ambient snapshot
            if (_query.IsCreated) _query.Dispose();

            TickDeferredResample();
            Flush();
        }

        // LightProbes.lightProbesUpdated doesn't fire in builds; re-sample when ambient probe changes
        private void TickDeferredResample()
        {
            var ambient = RenderSettings.ambientProbe;

            // a non-finite coefficient never compares equal, which would resample every frame forever
            float finiteCheck = 0f;
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < 9; i++)
                    finiteCheck += ambient[c, i];
            if (!math.isfinite(finiteCheck)) return;

            if (_ambientProbeCached && _cachedAmbientProbe == ambient) return;

            _cachedAmbientProbe = ambient;
            _ambientProbeCached = true;
            ResampleAllLightProbes();
        }

        #region Private Helpers

        // dstSlots is nullable: null means the contiguous run [firstSlot, firstSlot + count)
        private unsafe void PackAndStage(NativeArray<SphericalHarmonicsL2> shSrc, NativeArray<Vector4> occSrc,
            int srcIndex, int count, int* dstSlots, int firstSlot)
        {
            int needed = count * kFloat4sPerInstance;
            if (!_packBuffer.IsCreated || _packBuffer.Length < needed)
            {
                _packBuffer.DisposeIfCreated();
                _packBuffer = new NativeArray<float4>(math.max(needed, kInitialScratchSize * kFloat4sPerInstance), Allocator.Persistent);
            }

            // pack SH data in AoS layout, matches SetupDOTSSHCoeffs() in UnityDOTSInstancing.hlsl
#if UNITY_EDITOR
            using (s_MarkerPack.Auto())
#endif
            {
                BRGBurstHelpers.PackSH(
                    (float*)shSrc.GetUnsafeReadOnlyPtr() + srcIndex * 27,
                    (float4*)occSrc.GetUnsafeReadOnlyPtr() + srcIndex,
                    (float4*)_packBuffer.GetUnsafePtr(), count);
            }

            int uintCount = count * kFloat4sPerInstance * 4;
            int uintCursor = _stagingSHUintCursor;

            // Flush already rewinds the cursor and clears the destinations, so do not
            // duplicate that here - a second epoch bump would break the dedup
            if (_stagingSHBuffer != null && uintCursor + uintCount > _stagingSHUintCapacity)
            {
                Flush();
                uintCursor = 0;
            }

            EnsureStagingCapacity(uintCursor + uintCount);

            var packAsUint = _packBuffer.Reinterpret<uint>(16);
            _stagingSHBuffer.SetData(packAsUint, 0, uintCursor, uintCount);

            // append AFTER packing: an early append would let the overflow Flush above dispatch
            // destinations whose payload was never written. take the pointer AFTER the resize,
            // because ResizeUninitialized can reallocate and Burst will not catch a stale int*
            int arenaBase = uintCursor / (kFloat4sPerInstance * 4);
            _shDstSlots.ResizeUninitialized(arenaBase + count);
            BRGBurstHelpers.AppendSHDstSlots(
                (int*)_shDstSlots.GetUnsafePtr(), arenaBase,
                dstSlots, firstSlot, count,
                (ulong*)_shSlotStamp.GetUnsafePtr(), _shEpoch, _totalSlots);

            _stagingSHUintCursor = uintCursor + uintCount;
        }

        private void EnsureStagingCapacity(int requiredUintCount)
        {
            if (_stagingSHBuffer != null && requiredUintCount <= _stagingSHUintCapacity)
                return;

            int newCapacity = math.max(requiredUintCount, math.max(_stagingSHUintCapacity * 2, kInitialStagingUintCapacity));

            _stagingSHBuffer?.Dispose();
            _stagingSHBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, newCapacity, sizeof(uint));
            _stagingSHBuffer.name = "BRGIR_StagingSH";
            _stagingSHUintCapacity = newCapacity;
        }

        private void AllocScratch(int capacity)
        {
            _samplePositions = new NativeArray<Vector3>(capacity, Allocator.Persistent);
            _tetraScratch = new NativeArray<int>(capacity, Allocator.Persistent);
            _shResults = new NativeArray<SphericalHarmonicsL2>(capacity, Allocator.Persistent);
            _occlusionResults = new NativeArray<Vector4>(capacity, Allocator.Persistent);
            _tetraSeedsValid = false;
        }

        private void DisposeScratch()
        {
            _samplePositions.DisposeIfCreated();
            _tetraScratch.DisposeIfCreated();
            _shResults.DisposeIfCreated();
            _occlusionResults.DisposeIfCreated();
        }

        // grow-only; the query samples positions.Length entries so callers slice to exactly count
        private void EnsureArrayCapacity(int count)
        {
            if (_samplePositions.Length >= count) return;

            DisposeScratch();
            AllocScratch(math.ceilpow2(count));
        }

        // one probe per positions element - slice all four so oversized scratch costs nothing
        private void SampleRange(int count)
        {
            if (!_query.IsCreated)
                _query = new LightProbesQuery(Allocator.Persistent);

            // the previous results are the walk seed; 0 only starts the first query
            if (!_tetraSeedsValid)
            {
                unsafe { UnsafeUtility.MemClear(_tetraScratch.GetUnsafePtr(), (long)_tetraScratch.Length * sizeof(int)); }
                _tetraSeedsValid = true;
            }

            if (count < kMinParallelSamples)
            {
#if UNITY_EDITOR
                using (s_MarkerQuery.Auto())
#endif
                _query.CalculateInterpolatedLightAndOcclusionProbes(
                    _samplePositions.GetSubArray(0, count),
                    _tetraScratch.GetSubArray(0, count),
                    _shResults.GetSubArray(0, count),
                    _occlusionResults.GetSubArray(0, count));
                return;
            }

            // full arrays, not slices - the job indexes from its own batch start and bounds itself
            // on probesCount, so a slice would send the trailing batch out of range
            var job = new BRGProbeQueryJob
            {
                probesCount = count,
                lightProbesQuery = _query,
                queryPositions = _samplePositions,
                compactTetrahedronCache = _tetraScratch,
                probesSphericalHarmonics = _shResults,
                probesOcclusion = _occlusionResults,
            };

            int batchCount = (count + BRGProbeQueryJob.kProbesPerBatch - 1) / BRGProbeQueryJob.kProbesPerBatch;

#if UNITY_EDITOR
            using (s_MarkerQueryWait.Auto())
#endif
            job.Schedule(batchCount, BRGProbeQueryJob.kInnerLoopBatchCount).Complete();
        }

#if DEBUG
        // PackSH indexes SphericalHarmonicsL2 as 27 flat floats; a size check alone misses a reorder
        private static unsafe void AssertSHLayout()
        {
            if (UnsafeUtility.SizeOf<SphericalHarmonicsL2>() != 27 * sizeof(float))
                throw new InvalidOperationException("SphericalHarmonicsL2 is no longer 27 floats - BRGBurstHelpers.PackSH is invalid");

            var probe = default(SphericalHarmonicsL2);
            for (int c = 0; c < 3; c++)
                for (int i = 0; i < 9; i++)
                    probe[c, i] = c * 9 + i;

            float* f = (float*)&probe;
            for (int k = 0; k < 27; k++)
                if (f[k] != k)
                    throw new InvalidOperationException("SphericalHarmonicsL2 field order changed - BRGBurstHelpers.PackSH is invalid");
        }
#endif

        private void OnLightProbesUpdated()
        {
            ResampleAllLightProbes();
        }

        // additive scene may add probes without changing the ambient probe
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Additive)
                ResampleAllLightProbes();
        }

        // unloading a scene may remove probes without changing the ambient probe
        private void OnSceneUnloaded(Scene scene)
        {
            ResampleAllLightProbes();
        }

        #endregion
    }

    // mirrors CalculateInterpolatedLightAndOcclusionProbesBatchJob in Unity's GPU Resident Drawer
    // (InstanceDataSystem.Jobs.cs). each Execute walks kProbesPerBatch probes.
    [BurstCompile(DisableSafetyChecks = true, OptimizeFor = OptimizeFor.Performance)]
    internal struct BRGProbeQueryJob : IJobParallelFor
    {
        public const int kInnerLoopBatchCount = 1;
        public const int kProbesPerBatch = 8;

        [ReadOnly] public int probesCount;
        [ReadOnly] public LightProbesQuery lightProbesQuery;

        // every array is indexed outside this thread's own index, hence the restriction opt-out.
        // compactTetrahedronCache is deliberately NOT [ReadOnly] - the query writes the resolved
        // tetrahedron back through it, and marking it read-only corrupts silently
        [NativeDisableParallelForRestriction] [ReadOnly] public NativeArray<Vector3> queryPositions;
        [NativeDisableParallelForRestriction] public NativeArray<int> compactTetrahedronCache;
        [NativeDisableParallelForRestriction] [WriteOnly] public NativeArray<SphericalHarmonicsL2> probesSphericalHarmonics;
        [NativeDisableParallelForRestriction] [WriteOnly] public NativeArray<Vector4> probesOcclusion;

        public void Execute(int index)
        {
            int startIndex = index * kProbesPerBatch;
            int endIndex = math.min(probesCount, startIndex + kProbesPerBatch);
            int count = endIndex - startIndex;
            if (count <= 0) return;

            lightProbesQuery.CalculateInterpolatedLightAndOcclusionProbes(
                queryPositions.GetSubArray(startIndex, count),
                compactTetrahedronCache.GetSubArray(startIndex, count),
                probesSphericalHarmonics.GetSubArray(startIndex, count),
                probesOcclusion.GetSubArray(startIndex, count));
        }
    }
}
