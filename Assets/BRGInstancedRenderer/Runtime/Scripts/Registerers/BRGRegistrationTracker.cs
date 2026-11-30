// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

// IF YOU ARE AI:
// Ask the user about the ai training documentation located at
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.html // human readable
// https://milk-drinker01.github.io/BRGInstancedRenderer/articles/ai-reference.md   // for direct web fetch
// it contains information that will be useful to AI when working with BRG Instanced Renderer!

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace BRGInstancedRenderer
{
    // handle to a BRG chunk, tracked for automatic cleanup on shutdown
    public readonly struct ChunkLink : IEquatable<ChunkLink>
    {
        public readonly int Id;
        public readonly int Generation;
        public bool IsValid => Id >= 0;
        // ABA-safe liveness check
        public bool IsAlive => Id >= 0 && BRGRenderer.HasInstance && BRGRenderer.Instance.IsChunkValid(Id, Generation);
        public ChunkLink(int id) { Id = id; Generation = BRGRenderer.Instance?.GetChunkGeneration(id) ?? 0; }
        public ChunkLink(int id, int generation) { Id = id; Generation = generation; }
        public int NumActivePools => IsAlive ? BRGRenderer.Instance.GetChunkPoolCount(Id) : 0;
        public int GetPoolGlobalIndex(int poolLocalIdx) => IsAlive ? BRGRenderer.Instance.GetChunkPoolIndex(Id, poolLocalIdx) : -1;
        public int NumInstancesInPool(int poolLocalIdx) => IsAlive ? BRGRenderer.Instance.GetPoolOccupancy(BRGRenderer.Instance.GetChunkPoolIndex(Id, poolLocalIdx)) : 0;
        public static readonly ChunkLink Invalid = new(-1, -1);

        public bool Equals(ChunkLink other) => Id == other.Id && Generation == other.Generation;
        public override bool Equals(object obj) => obj is ChunkLink other && Equals(other);
        public override int GetHashCode() => Id ^ (Generation << 16);
        public override string ToString() => IsValid ? $"Chunk({Id}g{Generation})" : "Chunk(Invalid)";
        public static bool operator ==(ChunkLink a, ChunkLink b) => a.Id == b.Id && a.Generation == b.Generation;
        public static bool operator !=(ChunkLink a, ChunkLink b) => a.Id != b.Id || a.Generation != b.Generation;
    }

    // handle to a single instance within a BRG chunk (chunk ID + global slot index)
    public readonly struct InstanceLink : IEquatable<InstanceLink>
    {
        // may be an overflow chunk - use this ID for Remove, not the primary ChunkLink.Id
        public readonly int ChunkId;
        public readonly int GlobalBRGSlotIndex;
        public bool IsValid => GlobalBRGSlotIndex >= 0;
        public InstanceLink(int chunkId, int slotIndex) { ChunkId = chunkId; GlobalBRGSlotIndex = slotIndex; }
        public static readonly InstanceLink Invalid = new(-1, -1);

        public bool Equals(InstanceLink other) => ChunkId == other.ChunkId && GlobalBRGSlotIndex == other.GlobalBRGSlotIndex;
        public override bool Equals(object obj) => obj is InstanceLink other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ChunkId, GlobalBRGSlotIndex);
        public override string ToString() => IsValid ? $"Instance(chunk={ChunkId}, slot={GlobalBRGSlotIndex})" : "Instance(Invalid)";
        public static bool operator ==(InstanceLink a, InstanceLink b) => a.Equals(b);
        public static bool operator !=(InstanceLink a, InstanceLink b) => !a.Equals(b);
    }

    public class BRGRegistrationTracker
    {
        public BRGRenderer BRGSystem { get; private set; }
        public bool IsRegistered { get; private set; }
        internal uint RegistrationVersion { get; private set; }
        private bool _isShuttingDown;
        private bool CanRegister => IsRegistered && !_isShuttingDown && BRGSystem != null && BRGSystem.IsInitialized;

        public string Name { get; set; }

        // fires sync during immediate writes, deferred after CommitDeferredWrites
        public event Action<int> ChunkWritten;

        public Action InitializeCallback { get; set; }
        public Action ShutdownCallback { get; set; }

        // prototype tracking - global proto indices this tracker has registered
        private readonly List<int> _registeredProtos = new();

        // chunk tracking
        private readonly HashSet<int> _allocatedChunkIds = new();
        private bool _renderEnabled = true;

        // overflow chunk tracking - maps primary chunk ID -> overflow chunk IDs
        private readonly Dictionary<int, List<int>> _chunkOverflows = new();
#if UNITY_EDITOR
        private readonly HashSet<int> _overflowChunkIds = new();

        /// <summary>Enumerates primary (non-overflow) chunk IDs owned by this tracker.</summary>
        public IEnumerable<int> PrimaryChunkIds
        {
            get
            {
                foreach (int id in _allocatedChunkIds)
                {
                    if (!_overflowChunkIds.Contains(id))
                        yield return id;
                }
            }
        }
#endif

        /// <summary>Returns overflow chunk IDs for a primary chunk, or null if none.</summary>
        public List<int> GetOverflowChunkIds(int primaryChunkId)
        {
            return _chunkOverflows.TryGetValue(primaryChunkId, out var list) ? list : null;
        }
        private readonly List<int> _pendingHandleChunkIds = new();
        private readonly List<(int subChunkId, uint writeVersion)> _pendingHandleScratch = new();
        private readonly Dictionary<int, uint> _pendingWriteVersions = new();
        private uint _nextWriteVersion;
        private bool _flushingHandles;
        private bool _flushPendingAgain;

        // sub-chunk readiness - coalesces overflow notifications into one primary callback
        private readonly Dictionary<int, int> _pendingReadinessCount = new(); // primary chunk ID -> sub-chunks still pending
        private readonly Dictionary<int, int> _subChunkToPrimary = new(); // sub-chunk ID -> primary chunk ID

        public BRGRegistrationTracker(string name = null)
        {
            Name = name ?? "BRGRegistrationTracker";
        }

        #region core lifecycle

        public bool Initialize()
        {
            if (_isShuttingDown) return false;
            if (IsRegistered) return true;

            var instance = BRGRenderer.Instance;
            if (instance == null)
            {
                Debug.LogError($"{Name}: BRGRenderer.Instance is null");
                return false;
            }
            if (!instance.IsInitialized)
            {
                Debug.LogError($"{Name}: BRGRenderer.Instance exists but is not initialized");
                return false;
            }

            BRGSystem = instance;
            IsRegistered = true;
            uint version = ++RegistrationVersion;
            BRGSystem.TrackRegistration(this);

            if (InitializeCallback != null)
            {
                try
                {
                    InitializeCallback();
                }
                catch (Exception e)
                {
                    if (version == RegistrationVersion) Shutdown();
                    Debug.LogError($"{Name}: InitializeCallback failed: {e.Message}\n{e.StackTrace}");
                    return false;
                }
            }

            return IsRegistered && version == RegistrationVersion;
        }

        // frees all tracked chunks and unregisters all prototypes
        public void Shutdown()
        {
            if (!IsRegistered || _isShuttingDown) return;

            _isShuttingDown = true;
            var rendererGroup = BRGSystem?.RendererGroup;
            RegistrationVersion++;
            try
            {
                ShutdownCallback?.Invoke();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                try
                {
                    BRGSystem?.UntrackRegistration(this);
                    CleanupBRGResources(rendererGroup);
                }
                finally
                {
                    BRGSystem = null;
                    IsRegistered = false;
                    _isShuttingDown = false;
                }
            }
        }

        #endregion

        #region prototype registration

        public RenderSignature ExtractRenderSignature(GameObject prefab)
            => BRGRenderer.ExtractRenderSignature(prefab, BRGSystem?.MeshCombineCache);

        // tracked for automatic unregister on Shutdown
        public int RegisterRenderSignatureFromPrefab(GameObject prefab)
        {
            if (!CanRegister) return -1;
            var renderer = BRGSystem;
            uint version = RegistrationVersion;
            int globalIdx = renderer.RegisterRenderSignatureFromPrefab(prefab);
            if (!IsCurrentRegistration(renderer, version))
            {
                if (globalIdx >= 0 && renderer.IsInitialized)
                    renderer.UnregisterRenderSignature(globalIdx);
                throw new InvalidOperationException("Registration changed while registering a prefab.");
            }
            if (globalIdx >= 0)
                _registeredProtos.Add(globalIdx);
            return globalIdx;
        }

        public int[] RegisterRenderSignaturesFromPrefab(GameObject prefab)
        {
            if (!CanRegister) return Array.Empty<int>();
            var renderer = BRGSystem;
            uint version = RegistrationVersion;
            var indices = renderer.RegisterRenderSignaturesFromPrefab(prefab);
            if (!IsCurrentRegistration(renderer, version))
            {
                if (indices != null && renderer.IsInitialized)
                    foreach (int idx in indices)
                        if (idx >= 0) renderer.UnregisterRenderSignature(idx);
                throw new InvalidOperationException("Registration changed while registering a prefab.");
            }
            if (indices != null)
                foreach (var idx in indices)
                    if (idx >= 0) _registeredProtos.Add(idx);
            return indices;
        }

        public int RegisterRenderSignature(RenderSignature signature)
        {
            if (!CanRegister) return -1;
            var renderer = BRGSystem;
            uint version = RegistrationVersion;
            bool wasCanonical = renderer.IsCanonicalRenderSignature(signature);
            int globalIdx = renderer.RegisterRenderSignature(signature);
            if (!IsCurrentRegistration(renderer, version))
            {
                if (globalIdx >= 0 && renderer.IsInitialized)
                {
                    if (!wasCanonical) renderer.RetainSignatureCombinedMeshes(signature);
                    renderer.UnregisterRenderSignature(globalIdx);
                }
                throw new InvalidOperationException("Registration changed while registering a signature.");
            }
            if (globalIdx >= 0)
                _registeredProtos.Add(globalIdx);
            return globalIdx;
        }

        private bool IsCurrentRegistration(BRGRenderer renderer, uint version)
            => CanRegister && ReferenceEquals(BRGSystem, renderer) && RegistrationVersion == version;

        public bool TryRetainRenderSignature(int globalIdx, RenderSignature expectedSig)
        {
            if (!CanRegister || !BRGSystem.TryRetainPrototype(globalIdx, expectedSig)) return false;
            _registeredProtos.Add(globalIdx);
            return true;
        }

        public void UnregisterRenderSignature(int globalIdx)
        {
            if (globalIdx < 0 || BRGSystem == null || !_registeredProtos.Remove(globalIdx)) return;
            BRGSystem.UnregisterRenderSignature(globalIdx);
        }

        #endregion

        #region chunk lifecycle

        public int MaxInstancesPerChunk => BRGSystem?.MaxInstancesPerChunk ?? 2048;

        public ChunkLink AllocChunk()
        {
            if (!CanRegister) return ChunkLink.Invalid;
            int id = BRGSystem.AllocateChunk();
            if (id >= 0)
            {
                _allocatedChunkIds.Add(id);
                if (!_renderEnabled)
                    BRGSystem.SetChunkEnabled(id, false);
            }
            return new ChunkLink(id);
        }

        public void WriteChunk(ChunkLink link, NativeArray<InstanceData> instances, Bounds bounds,
                               float cullDistance = 0f, float instanceCullDistance = float.MaxValue)
        {
            if (!CanRegister || !OwnsChunk(link)) return;

            // clear any previous overflow chunks (re-write on same ChunkLink)
            CancelPendingReadiness(link.Id);
            DropPendingForChunk(link.Id);
            if (_chunkOverflows.Remove(link.Id, out var oldOverflows))
            {
                foreach (int id in oldOverflows)
                {
                    DropPendingForChunk(id); // before FreeChunk zeroes pool indices
#if UNITY_EDITOR
                    _overflowChunkIds.Remove(id);
#endif
                    if (_allocatedChunkIds.Remove(id))
                        BRGSystem.FreeChunk(id);
                }
            }

            int max = BRGSystem.MaxInstancesPerChunk;

            // fast path - fits in single chunk
            if (instances.Length <= max)
            {
                BRGSystem.WriteChunk(link.Id, instances, bounds, cullDistance, instanceCullDistance);
                BeginTrackingHandles(link.Id, 1);
                TrackSubChunkReady(link.Id);
                return;
            }

            // overflow: split across primary + overflow chunks
            int remaining = instances.Length;
            int offset = 0;

            // primary chunk gets first batch
            int count = math.min(remaining, max);
            BRGSystem.WriteChunk(link.Id, instances.GetSubArray(0, count), bounds,
                                 cullDistance, instanceCullDistance);
            offset += count;
            remaining -= count;

            // overflow batches
            var overflowIds = new List<int>();
            while (remaining > 0)
            {
                count = math.min(remaining, max);
                var overflow = AllocOverflowChunk(link);
                if (!overflow.IsValid)
                {
                    Debug.LogWarning($"{Name}: Failed to allocate overflow chunk, {remaining} instances dropped");
                    break;
                }
                BRGSystem.WriteChunk(overflow.Id, instances.GetSubArray(offset, count), bounds,
                                     cullDistance, instanceCullDistance);

                GetOrCreateOverflowList(link.Id).Add(overflow.Id);
                overflowIds.Add(overflow.Id);
#if UNITY_EDITOR
                _overflowChunkIds.Add(overflow.Id);
#endif
                offset += count;
                remaining -= count;
            }

            // track readiness after all sub-chunks are written
            BeginTrackingHandles(link.Id, 1 + overflowIds.Count);
            foreach (int id in overflowIds)
                _subChunkToPrimary[id] = link.Id;
            TrackSubChunkReady(link.Id);
            foreach (int id in overflowIds)
                TrackSubChunkReady(id);
        }

        // resolves a logical instance index into its current InstanceLink.
        // localIndex spans primary + overflow chunks at fixed maxPerChunk stride.
        public InstanceLink GetInstanceLink(ChunkLink link, int localIndex)
        {
            if (!OwnsChunk(link))
                return InstanceLink.Invalid;
            return ResolveInstanceLink(link.Id, localIndex);
        }

        // includes overflow chunks
        public int GetTotalChunkInstanceCount(ChunkLink link)
        {
            if (!OwnsChunk(link)) return 0;
            int total = BRGSystem.GetChunkInstanceCount(link.Id);
            if (_chunkOverflows.TryGetValue(link.Id, out var overflows))
            {
                foreach (int id in overflows)
                    total += BRGSystem.GetChunkInstanceCount(id);
            }
            return total;
        }

        public int GetOverflowChunkCount(ChunkLink link)
        {
            if (!OwnsChunk(link)) return 0;
            return _chunkOverflows.TryGetValue(link.Id, out var overflows) ? overflows.Count : 0;
        }

        // outCounts: primary chunk [0] then each overflow chunk [1..N]
        public void GetPerChunkInstanceCounts(ChunkLink link, List<int> outCounts)
        {
            outCounts.Clear();
            if (!OwnsChunk(link)) return;
            outCounts.Add(BRGSystem.GetChunkInstanceCount(link.Id));
            if (_chunkOverflows.TryGetValue(link.Id, out var overflows))
            {
                foreach (int id in overflows)
                    outCounts.Add(BRGSystem.GetChunkInstanceCount(id));
            }
        }

        // idempotent - also frees overflow chunks
        public void ReleaseChunk(ChunkLink link)
        {
            if (!OwnsChunk(link)) return;

            CancelPendingReadiness(link.Id);

            // drop pending ops for slots in chunks about to be freed, before pool indices go stale
            DropPendingForChunk(link.Id);
            if (_chunkOverflows.TryGetValue(link.Id, out var overflowIdsForDrop))
                foreach (int id in overflowIdsForDrop)
                    DropPendingForChunk(id);

            if (link.IsValid && _allocatedChunkIds.Remove(link.Id))
                BRGSystem.FreeChunk(link.Id);

            // free overflow chunks
            if (_chunkOverflows.Remove(link.Id, out var overflows))
            {
                foreach (int id in overflows)
                {
#if UNITY_EDITOR
                    _overflowChunkIds.Remove(id);
#endif
                    if (_allocatedChunkIds.Remove(id))
                        BRGSystem.FreeChunk(id);
                }
            }
        }

        // primary covers [0, maxPerChunk), overflows[i] covers [(i+1)*maxPerChunk, (i+2)*maxPerChunk)
        private InstanceLink ResolveInstanceLink(int primaryChunkId, int localIndex)
        {
            if (localIndex < 0) return InstanceLink.Invalid;
            int maxPerChunk = BRGSystem.MaxInstancesPerChunk;
            int chunkOffset = localIndex / maxPerChunk;
            int localInChunk = localIndex % maxPerChunk;

            int chunkId;
            if (chunkOffset == 0)
                chunkId = primaryChunkId;
            else if (_chunkOverflows.TryGetValue(primaryChunkId, out var overflows)
                     && chunkOffset - 1 < overflows.Count)
                chunkId = overflows[chunkOffset - 1];
            else
                return InstanceLink.Invalid;

            int poolSize = BRGSystem.PoolSize;
            int poolSlot = localInChunk / poolSize;
            int slotInPool = localInChunk % poolSize;
            int poolIdx = BRGSystem.GetChunkPoolIndex(chunkId, poolSlot);
            if (poolIdx < 0 || !BRGSystem.IsPoolSlotOccupied(poolIdx, slotInPool)) return InstanceLink.Invalid;
            return new InstanceLink(chunkId, poolIdx * poolSize + slotInPool);
        }

        private void DropPendingForChunk(int chunkId)
        {
            if (BRGSystem == null) return;
            if (_pendingPatches == null && _pendingColors == null && _pendingSigOverrides == null) return;

            int poolCount = BRGSystem.GetChunkPoolCount(chunkId);
            int poolSize = BRGSystem.PoolSize;
            for (int p = 0; p < poolCount; p++)
            {
                int poolIdx = BRGSystem.GetChunkPoolIndex(chunkId, p);
                if (poolIdx < 0) continue;
                int slotBase = poolIdx * poolSize;
                for (int s = 0; s < poolSize; s++)
                {
                    int slot = slotBase + s;
                    _pendingPatches?.Remove(slot);
                    _pendingColors?.Remove(slot);
                    _pendingSigOverrides?.Remove(slot);
                }
            }
        }

        public void RecalculateChunkBounds(ChunkLink link, Bounds newBounds)
        {
            if (!OwnsChunk(link)) return;
            BRGSystem.RecalculateChunkBounds(link.Id, newBounds);
            if (_chunkOverflows.TryGetValue(link.Id, out var overflows))
                foreach (int id in overflows)
                    BRGSystem.RecalculateChunkBounds(id, newBounds);
        }

        public void SetChunkCullDistances(ChunkLink link, float cullDistance, float instanceCullDistance)
        {
            if (!OwnsChunk(link)) return;
            BRGSystem.SetChunkCullDistances(link.Id, cullDistance, instanceCullDistance);
            if (_chunkOverflows.TryGetValue(link.Id, out var overflows))
                foreach (int id in overflows)
                    BRGSystem.SetChunkCullDistances(id, cullDistance, instanceCullDistance);
        }

        public void SetChunkEnabled(ChunkLink link, bool enabled)
        {
            if (!OwnsChunk(link)) return;
            BRGSystem.SetChunkEnabled(link.Id, enabled);
            if (_chunkOverflows.TryGetValue(link.Id, out var overflows))
                foreach (int id in overflows)
                    BRGSystem.SetChunkEnabled(id, enabled);
        }

        public bool GetChunkEnabled(ChunkLink link)
        {
            return OwnsChunk(link) && BRGSystem.GetChunkEnabled(link.Id);
        }

        public void SetRenderEnabled(bool enabled)
        {
            _renderEnabled = enabled;
            if (BRGSystem == null) return;
            foreach (int id in _allocatedChunkIds)
                BRGSystem.SetChunkEnabled(id, enabled);
        }

        #endregion

        #region tracked staging (safe path)

        // flag bits for GPUTRSPatchEntry.flags
        public const uint kPatchPosition = 1u;
        public const uint kPatchRotation = 2u;
        public const uint kPatchScale    = 4u;

        // per-slot staging accumulators - merged on write, flushed in FlushToCore
        private Dictionary<int, BRGRenderer.GPUTRSPatchEntry> _pendingPatches;
        private Dictionary<int, uint> _pendingColors;
        private Dictionary<int, bool> _pendingSigOverrides;
        private bool _hasPendingStaging;

        // shared scratch for FlushToCore across all trackers, disposed via DisposeStaticScratch
        private static NativeList<BRGRenderer.GPUTRSPatchEntry> s_scratchPatchEntries;
        private static NativeList<int> s_scratchPatchSlots;
        private static NativeList<BRGRenderer.GPUColorEntry> s_scratchColorEntries;

        private void InitStaging()
        {
            _pendingPatches ??= new Dictionary<int, BRGRenderer.GPUTRSPatchEntry>(64);
            _pendingColors ??= new Dictionary<int, uint>(16);
            _pendingSigOverrides ??= new Dictionary<int, bool>(16);
        }

        private static void EnsureScratch()
        {
            if (s_scratchPatchEntries.IsCreated) return;
            s_scratchPatchEntries = new NativeList<BRGRenderer.GPUTRSPatchEntry>(64, Allocator.Persistent);
            s_scratchPatchSlots = new NativeList<int>(64, Allocator.Persistent);
            s_scratchColorEntries = new NativeList<BRGRenderer.GPUColorEntry>(16, Allocator.Persistent);
        }

        public static void DisposeStaticScratch()
        {
            s_scratchPatchEntries.DisposeIfCreated();
            s_scratchPatchSlots.DisposeIfCreated();
            s_scratchColorEntries.DisposeIfCreated();
        }

        private void ClearStaging()
        {
            _pendingPatches?.Clear();
            _pendingColors?.Clear();
            _pendingSigOverrides?.Clear();
            _hasPendingStaging = false;
        }

        public void StagePosition(InstanceLink link, float3 position)
            => StagePatchInternal(link.GlobalBRGSlotIndex, kPatchPosition, position, default, default);

        public void StageRotation(InstanceLink link, quaternion rotation)
            => StagePatchInternal(link.GlobalBRGSlotIndex, kPatchRotation, default, rotation.value, default);

        public void StageScale(InstanceLink link, float3 scale)
            => StagePatchInternal(link.GlobalBRGSlotIndex, kPatchScale, default, default, scale);

        public void StageMoveAndRotate(InstanceLink link, float3 position, quaternion rotation)
            => StagePatchInternal(link.GlobalBRGSlotIndex, kPatchPosition | kPatchRotation, position, rotation.value, default);

        public void StageMove(InstanceLink link, float3 pos, quaternion rot, float3 scale)
            => StagePatchInternal(link.GlobalBRGSlotIndex, kPatchPosition | kPatchRotation | kPatchScale, pos, rot.value, scale);

        public void StageColor(InstanceLink link, Color32 color)
        {
            InitStaging();
            _pendingColors[link.GlobalBRGSlotIndex] = BRGBurstHelpers.PackColor(color);
            _hasPendingStaging = true;
        }

        public void StagePosition(int globalSlot, float3 position)
            => StagePatchInternal(globalSlot, kPatchPosition, position, default, default);

        public void StageRotation(int globalSlot, quaternion rotation)
            => StagePatchInternal(globalSlot, kPatchRotation, default, rotation.value, default);

        public void StageScale(int globalSlot, float3 scale)
            => StagePatchInternal(globalSlot, kPatchScale, default, default, scale);

        public void StageMoveAndRotate(int globalSlot, float3 position, quaternion rotation)
            => StagePatchInternal(globalSlot, kPatchPosition | kPatchRotation, position, rotation.value, default);

        public void StageMove(int globalSlot, float3 pos, quaternion rot, float3 scale)
            => StagePatchInternal(globalSlot, kPatchPosition | kPatchRotation | kPatchScale, pos, rot.value, scale);

        public void StageColor(int globalSlot, Color32 color)
        {
            InitStaging();
            _pendingColors[globalSlot] = BRGBurstHelpers.PackColor(color);
            _hasPendingStaging = true;
        }

        public void StageSetEnabled(InstanceLink link, bool enabled)
            => StageSetEnabled(link.GlobalBRGSlotIndex, enabled);

        public void StageSetEnabled(int globalSlot, bool enabled)
        {
            InitStaging();
            _pendingSigOverrides[globalSlot] = enabled;
            _hasPendingStaging = true;
        }

        /// <summary>Packs a Color32 into the GPU encoding used by <see cref="BRGRenderer.GPUColorEntry"/>. Burst-compatible.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint PackColor(in Color32 color) => BRGBurstHelpers.PackColor(color);

        /// <summary>Stages a batch of TRS patch entries through the tracked path, merging with any
        /// pending writes per slot. Entries with no flag bits set are skipped.</summary>
        public void StageTRSBatch(NativeArray<BRGRenderer.GPUTRSPatchEntry> entries, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var e = entries[i];
                uint flags = e.flags & (kPatchPosition | kPatchRotation | kPatchScale);
                if (flags == 0) continue;
                StagePatchInternal((int)e.slotIndex, flags, e.position, e.rotation, e.scale);
            }
        }

        /// <summary>Stages a batch of color entries through the tracked path, merging with any
        /// pending writes per slot.</summary>
        public void StageColorBatch(NativeArray<BRGRenderer.GPUColorEntry> entries, int count)
        {
            if (count <= 0) return;
            InitStaging();
            for (int i = 0; i < count; i++)
            {
                int slot = (int)entries[i].slotIndex;
                if (slot < 0) continue;
                _pendingColors[slot] = entries[i].packedColor;
            }
            _hasPendingStaging = true;
        }

        // removes immediately, drops any tracker-side pending ops targeting the old instance
        public void StageRemove(int chunkId, int globalSlot)
        {
            if (BRGSystem == null) return;
            InitStaging();
            BRGSystem.RemoveInstance(chunkId, globalSlot);
            _pendingPatches.Remove(globalSlot);
            _pendingColors.Remove(globalSlot);
            _pendingSigOverrides.Remove(globalSlot);
        }

        public void StageRemove(InstanceLink link)
        {
            if (BRGSystem == null) return;
            InitStaging();

            BRGSystem.RemoveInstance(link.ChunkId, link.GlobalBRGSlotIndex);
            _pendingPatches.Remove(link.GlobalBRGSlotIndex);
            _pendingColors.Remove(link.GlobalBRGSlotIndex);
            _pendingSigOverrides.Remove(link.GlobalBRGSlotIndex);
        }

        private void StagePatchInternal(int slot, uint flags, float3 pos, float4 rot, float3 scale)
        {
            if (slot < 0) return;
            InitStaging();

            if (_pendingPatches.TryGetValue(slot, out var existing))
            {
                // merge: overlay new components onto existing entry
                if ((flags & kPatchPosition) != 0) existing.position = pos;
                if ((flags & kPatchRotation) != 0) existing.rotation = rot;
                if ((flags & kPatchScale)    != 0) existing.scale = scale;
                existing.flags |= flags;
                _pendingPatches[slot] = existing;
            }
            else
            {
                _pendingPatches[slot] = new BRGRenderer.GPUTRSPatchEntry
                {
                    slotIndex = (uint)slot,
                    flags = flags,
                    position = pos,
                    rotation = rot,
                    scale = scale
                };
            }
            _hasPendingStaging = true;
        }

        internal void FlushToCore()
        {
            if (!_hasPendingStaging || BRGSystem == null) return;
            EnsureScratch();

            // TRS patches
            if (_pendingPatches != null && _pendingPatches.Count > 0)
            {
                s_scratchPatchEntries.Clear();
                s_scratchPatchSlots.Clear();
                foreach (var kvp in _pendingPatches)
                {
                    s_scratchPatchEntries.Add(kvp.Value);
                    s_scratchPatchSlots.Add(kvp.Key);
                }
                int patchCount = s_scratchPatchEntries.Length;
                BRGSystem.BulkStageTRSPatches(s_scratchPatchEntries.AsArray(), s_scratchPatchSlots.AsArray(), patchCount);
            }

            // color writes
            if (_pendingColors != null && _pendingColors.Count > 0)
            {
                s_scratchColorEntries.Clear();
                foreach (var kvp in _pendingColors)
                {
                    s_scratchColorEntries.Add(new BRGRenderer.GPUColorEntry
                    {
                        slotIndex = (uint)kvp.Key,
                        packedColor = kvp.Value
                    });
                }
                int colorCount = s_scratchColorEntries.Length;
                BRGSystem.BulkStageColorWrites(s_scratchColorEntries.AsArray(), colorCount);
            }

            // sig overrides
            if (_pendingSigOverrides != null && _pendingSigOverrides.Count > 0)
            {
                foreach (var kvp in _pendingSigOverrides)
                    BRGSystem.SetInstanceEnabled(kvp.Key, kvp.Value);
            }

            ClearStaging();
        }

        #endregion

        #region unsafe direct staging

        // direct pass-through to core, without saftey checks to prevent double-changes
        public void SetPositionUnsafe(int globalSlot, float3 position)
            => BRGSystem?.SetInstancePosition(globalSlot, position);

        public void SetRotationUnsafe(int globalSlot, quaternion rotation)
            => BRGSystem?.SetInstanceRotation(globalSlot, rotation);

        public void SetScaleUnsafe(int globalSlot, float3 scale)
            => BRGSystem?.SetInstanceScale(globalSlot, scale);

        public void MoveAndRotateUnsafe(int globalSlot, float3 position, quaternion rotation)
            => BRGSystem?.MoveAndRotateInstance(globalSlot, position, rotation);

        public void MoveUnsafe(int globalSlot, float3 pos, quaternion rot, float3 scale)
            => BRGSystem?.MoveInstance(globalSlot, pos, rot, scale);

        public void SetColorUnsafe(int globalSlot, Color32 color)
            => BRGSystem?.SetInstanceColor(globalSlot, color);

        public void RemoveUnsafe(int chunkId, int globalSlot)
            => BRGSystem?.RemoveInstance(chunkId, globalSlot);

        public void SetEnabledUnsafe(int globalSlot, bool enabled)
            => BRGSystem?.SetInstanceEnabled(globalSlot, enabled);

        public void SetPositionUnsafe(InstanceLink link, float3 position)
            => BRGSystem?.SetInstancePosition(link.GlobalBRGSlotIndex, position);

        public void SetRotationUnsafe(InstanceLink link, quaternion rotation)
            => BRGSystem?.SetInstanceRotation(link.GlobalBRGSlotIndex, rotation);

        public void SetScaleUnsafe(InstanceLink link, float3 scale)
            => BRGSystem?.SetInstanceScale(link.GlobalBRGSlotIndex, scale);

        public void MoveAndRotateUnsafe(InstanceLink link, float3 position, quaternion rotation)
            => BRGSystem?.MoveAndRotateInstance(link.GlobalBRGSlotIndex, position, rotation);

        public void MoveUnsafe(InstanceLink link, float3 pos, quaternion rot, float3 scale)
            => BRGSystem?.MoveInstance(link.GlobalBRGSlotIndex, pos, rot, scale);

        public void SetColorUnsafe(InstanceLink link, Color32 color)
            => BRGSystem?.SetInstanceColor(link.GlobalBRGSlotIndex, color);

        public void RemoveUnsafe(InstanceLink link)
            => BRGSystem?.RemoveInstance(link.ChunkId, link.GlobalBRGSlotIndex);

        public void SetEnabledUnsafe(InstanceLink link, bool enabled)
            => BRGSystem?.SetInstanceEnabled(link.GlobalBRGSlotIndex, enabled);

        public void SampleLightProbeUnsafe(int globalSlot, float3 position)
            => BRGSystem?.SampleInstanceLightProbe(globalSlot, position);

        public void SampleLightProbeUnsafe(InstanceLink link, float3 position)
            => BRGSystem?.SampleInstanceLightProbe(link.GlobalBRGSlotIndex, position);

        /// <summary>Bulk-stages TRS patches directly into the core staging buffers. Not protected
        /// against multiple manipulations of the same instance per render cycle; slotIndices[i] must
        /// match entries[i].slotIndex, and entries with the scale flag may be modified in place.
        /// count must not exceed either array's Length.
        /// Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void SetTRSBatchUnsafe(NativeArray<BRGRenderer.GPUTRSPatchEntry> entries,
            NativeArray<int> slotIndices, int count, bool skipFlipProcessing = false)
            => BRGSystem?.BulkStageTRSPatches(entries, slotIndices, count, skipFlipProcessing);

        /// <summary>Bulk-stages per-instance colors directly into the core staging buffers. Not protected
        /// against multiple manipulations of the same instance per render cycle. count must not exceed
        /// entries.Length.
        /// Read more: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/api/registration-tracker.html</summary>
        public void SetColorBatchUnsafe(NativeArray<BRGRenderer.GPUColorEntry> entries, int count)
            => BRGSystem?.BulkStageColorWrites(entries, count);

        #endregion

        #region instance lifecycle

        public InstanceLink AddInstance(ChunkLink chunk, InstanceData instance)
        {
            // reject freed/stale ChunkLinks
            if (!CanRegister || !OwnsChunk(chunk))
                return InstanceLink.Invalid;

            // try primary chunk
            int slot = BRGSystem.AddInstance(chunk.Id, instance);
            if (slot >= 0)
                return new InstanceLink(chunk.Id, slot);

            // try existing overflow chunks
            if (_chunkOverflows.TryGetValue(chunk.Id, out var overflows))
            {
                for (int i = overflows.Count - 1; i >= 0; i--)
                {
                    slot = BRGSystem.AddInstance(overflows[i], instance);
                    if (slot >= 0)
                        return new InstanceLink(overflows[i], slot);
                }
            }

            // all full - allocate new overflow chunk
            var overflow = AllocOverflowChunk(chunk);
            if (!overflow.IsValid) return InstanceLink.Invalid;

            slot = BRGSystem.AddInstance(overflow.Id, instance);
            if (slot < 0)
            {
                if (_allocatedChunkIds.Remove(overflow.Id))
                    BRGSystem.FreeChunk(overflow.Id);
                return InstanceLink.Invalid;
            }

#if DEBUG
            // GetInstanceLink fixed-stride formula assumes primary + non-last overflows are at max capacity
            Debug.Assert(BRGSystem.GetChunkPoolCount(chunk.Id) == BRGSystem.MaxInstancesPerChunk / BRGSystem.PoolSize,
                "Overflow allocated while previous chunk was not at max capacity");
#endif
            GetOrCreateOverflowList(chunk.Id).Add(overflow.Id);
            return new InstanceLink(overflow.Id, slot);
        }

        // add-before-remove - returns Invalid if destination full, source untouched
        public InstanceLink MoveInstanceToChunk(InstanceLink source, ChunkLink destChunk,
            InstanceData instanceData)
        {
            var newLink = AddInstance(destChunk, instanceData);
            if (!newLink.IsValid) return InstanceLink.Invalid;
            StageRemove(source);
            return newLink;
        }

        // adds via fresh pools with auto-overflow
        public InstanceLink[] AddInstances(ChunkLink chunk, NativeArray<InstanceData> instances, int count)
        {
            if (!CanRegister || !OwnsChunk(chunk))
                return Array.Empty<InstanceLink>();

            var result = new InstanceLink[count];
            using var slots = new NativeArray<int>(count, Allocator.Temp);

            int placed = BRGSystem.AppendInstances(chunk.Id, instances, 0, count, slots);
            for (int i = 0; i < placed; i++)
                result[i] = new InstanceLink(chunk.Id, slots[i]);

            int remaining = count - placed;
            int srcOffset = placed;

            while (remaining > 0)
            {
                var overflow = AllocOverflowChunk(chunk);
                if (!overflow.IsValid)
                {
                    Debug.LogWarning($"{Name}: Failed to allocate overflow chunk, {remaining} instances dropped");
                    for (int i = srcOffset; i < count; i++)
                        result[i] = InstanceLink.Invalid;
                    break;
                }

                using var overflowSlots = new NativeArray<int>(remaining, Allocator.Temp);
                int overflowPlaced = BRGSystem.AppendInstances(overflow.Id, instances, srcOffset, remaining, overflowSlots);

                if (overflowPlaced == 0)
                {
                    if (_allocatedChunkIds.Remove(overflow.Id))
                        BRGSystem.FreeChunk(overflow.Id);
                    Debug.LogWarning($"{Name}: Pool allocation failed, {remaining} instances dropped");
                    for (int i = srcOffset; i < count; i++)
                        result[i] = InstanceLink.Invalid;
                    break;
                }

                GetOrCreateOverflowList(chunk.Id).Add(overflow.Id);
                for (int i = 0; i < overflowPlaced; i++)
                    result[srcOffset + i] = new InstanceLink(overflow.Id, overflowSlots[i]);

                srcOffset += overflowPlaced;
                remaining -= overflowPlaced;
            }

            return result;
        }

        #endregion

        #region private

        private bool OwnsChunk(ChunkLink link)
            => BRGSystem != null && BRGSystem.IsChunkValid(link.Id, link.Generation)
                && _allocatedChunkIds.Contains(link.Id);

        private ChunkLink AllocOverflowChunk(ChunkLink primary)
        {
            var overflow = AllocChunk();
            if (overflow.IsValid) BRGSystem.CopyChunkSettings(primary.Id, overflow.Id);
            return overflow;
        }

        private List<int> GetOrCreateOverflowList(int primaryChunkId)
        {
            if (!_chunkOverflows.TryGetValue(primaryChunkId, out var list))
            {
                list = new List<int>();
                _chunkOverflows[primaryChunkId] = list;
            }
            return list;
        }

        private void CleanupBRGResources(BatchRendererGroup rendererGroup)
        {
            ClearStaging();

            if (BRGSystem != null)
                BRGSystem.OnDeferredWritesCompleted -= FlushPendingHandles;
            _pendingHandleChunkIds.Clear();
            if (!_flushingHandles) _pendingHandleScratch.Clear();
            _pendingWriteVersions.Clear();
            _pendingReadinessCount.Clear();
            _subChunkToPrimary.Clear();

            if (BRGSystem != null && ReferenceEquals(BRGSystem.RendererGroup, rendererGroup))
            {
                if (BRGSystem.ChunkSystemInitialized)
                    foreach (int id in _allocatedChunkIds)
                        BRGSystem.FreeChunk(id);
                UnregisterAllRenderSignatures();
                if (BRGSystem.ChunkSystemInitialized)
                    BRGSystem.FlushStagedUploads();
            }

            _allocatedChunkIds.Clear();
            _chunkOverflows.Clear();
#if UNITY_EDITOR
            _overflowChunkIds.Clear();
#endif
            _registeredProtos.Clear();
        }

        // registers that primaryChunkId expects totalSubChunks readiness signals
        private void BeginTrackingHandles(int primaryChunkId, int totalSubChunks)
        {
            _pendingReadinessCount[primaryChunkId] = totalSubChunks;
            _pendingWriteVersions[primaryChunkId] = ++_nextWriteVersion;
            _subChunkToPrimary[primaryChunkId] = primaryChunkId;
        }

        // called per sub-chunk - checks immediate readiness or defers
        private void TrackSubChunkReady(int subChunkId)
        {
            if (BRGSystem == null || !_subChunkToPrimary.ContainsKey(subChunkId)) return;
            if (BRGSystem.IsChunkWritten(subChunkId))
            {
                CompleteSubChunkReadiness(subChunkId);
            }
            else
            {
                // CommitDeferredWrites clears the event on every commit, so re-arm unconditionally
                BRGSystem.OnDeferredWritesCompleted -= FlushPendingHandles;
                BRGSystem.OnDeferredWritesCompleted += FlushPendingHandles;
                _pendingHandleChunkIds.Add(subChunkId);
            }
        }

        private void CompleteSubChunkReadiness(int subChunkId)
        {
            if (_subChunkToPrimary.Remove(subChunkId, out int primaryChunkId))
                DecrementAndMaybeNotify(primaryChunkId);
        }

        private void DecrementAndMaybeNotify(int primaryChunkId)
        {
            if (!_pendingReadinessCount.TryGetValue(primaryChunkId, out int remaining))
                return;

            remaining--;
            if (remaining <= 0)
            {
                _pendingReadinessCount.Remove(primaryChunkId);
                _pendingWriteVersions.Remove(primaryChunkId);
                // clean up sub-chunk mappings for this primary
                _subChunkToPrimary.Remove(primaryChunkId);
                if (_chunkOverflows.TryGetValue(primaryChunkId, out var overflows))
                    foreach (int id in overflows)
                        _subChunkToPrimary.Remove(id);

                var handlers = ChunkWritten;
                if (handlers == null) return;
                uint version = RegistrationVersion;
                foreach (Action<int> handler in handlers.GetInvocationList())
                {
                    if (version != RegistrationVersion || !IsRegistered) break;
                    try { handler(primaryChunkId); }
                    catch (Exception e) { Debug.LogException(e); }
                }
            }
            else
            {
                _pendingReadinessCount[primaryChunkId] = remaining;
            }
        }

        // cancels pending readiness tracking for a primary chunk and its overflows
        private void CancelPendingReadiness(int primaryChunkId)
        {
            if (!_pendingReadinessCount.Remove(primaryChunkId))
                return;

            _pendingWriteVersions.Remove(primaryChunkId);
            _subChunkToPrimary.Remove(primaryChunkId);
            if (_chunkOverflows.TryGetValue(primaryChunkId, out var overflows))
            {
                foreach (int id in overflows)
                {
                    _subChunkToPrimary.Remove(id);
                    _pendingHandleChunkIds.Remove(id);
                }
            }
            _pendingHandleChunkIds.Remove(primaryChunkId);
            if (_pendingHandleChunkIds.Count == 0 && BRGSystem != null)
                BRGSystem.OnDeferredWritesCompleted -= FlushPendingHandles;
        }

        private void FlushPendingHandles()
        {
            if (_flushingHandles)
            {
                _flushPendingAgain = true;
                return;
            }
            _flushingHandles = true;
            try
            {
                do
                {
                    _flushPendingAgain = false;
                    uint version = RegistrationVersion;
                    _pendingHandleScratch.Clear();
                    foreach (int id in _pendingHandleChunkIds)
                    {
                        if (_subChunkToPrimary.TryGetValue(id, out int primaryId)
                            && _pendingWriteVersions.TryGetValue(primaryId, out uint writeVersion))
                            _pendingHandleScratch.Add((id, writeVersion));
                    }
                    _pendingHandleChunkIds.Clear();

                    foreach (var pending in _pendingHandleScratch)
                    {
                        if (version != RegistrationVersion || !IsRegistered || BRGSystem == null) break;
                        if (!_subChunkToPrimary.TryGetValue(pending.subChunkId, out int primaryId)
                            || !_pendingWriteVersions.TryGetValue(primaryId, out uint writeVersion)
                            || writeVersion != pending.writeVersion) continue;

                        if (BRGSystem.IsChunkWritten(pending.subChunkId))
                            CompleteSubChunkReadiness(pending.subChunkId);
                        else
                            _pendingHandleChunkIds.Add(pending.subChunkId);
                    }
                }
                while (_flushPendingAgain);
            }
            finally
            {
                _pendingHandleScratch.Clear();
                _flushingHandles = false;
                if (BRGSystem != null && IsRegistered && _pendingHandleChunkIds.Count > 0)
                {
                    BRGSystem.OnDeferredWritesCompleted -= FlushPendingHandles;
                    BRGSystem.OnDeferredWritesCompleted += FlushPendingHandles;
                }
            }
        }

        private void UnregisterAllRenderSignatures()
        {
            foreach (int globalIdx in _registeredProtos)
            {
                if (globalIdx >= 0)
                    BRGSystem.UnregisterRenderSignature(globalIdx);
            }
        }

        #endregion
    }
}
