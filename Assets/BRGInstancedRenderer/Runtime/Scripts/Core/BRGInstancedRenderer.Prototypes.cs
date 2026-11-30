// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using Unity.Profiling;
#endif

namespace BRGInstancedRenderer
{
    // prototype management: registration, extraction, LOD/material setup, instance tracking
    public partial class BRGRenderer
    {
        #region Prototype Fields

        private List<RenderSignature> _renderSignatures = new();
        private Dictionary<long, int> _protoDedup = new();
#if UNITY_EDITOR
        private Dictionary<GameObject, List<int>> _prefabToAllIndices = new();
#endif
        private NativeArray<float> _prototypeMaxShadowDistance;
        private NativeArray<int> _prototypeMaxShadowCascade;
        private NativeArray<bool> _prototypeCrossfadeEnabled;
        private NativeArray<bool> _prototypeAnimatedCrossfade;
        private NativeArray<uint> _prototypeShadowMaskCache;
        // frustum padding from the proto's group, -1 when the group opted out
        private NativeArray<float> _prototypeImproperShadowFrustumPadding;
        private int _protoArrayCapacity;
        private bool _anyPrototypeUsesAnimatedCrossfade;
        private bool _anyImproperShadowFrustumCulling;
        private bool[] _prototypeVacant;
        private int[] _protoRefCount;
        private Dictionary<int, float> _pendingProtoPurge = new(); // protoIndex -> timestamp when refcount hit 0
        private List<int> _tempPurgeList = new(); // reusable scratch list
        private Stack<int> _freeProtoIndices = new();
        private readonly MeshBoundFitter _boundFitter = new();
        private readonly MeshCombineCache _combineCache = new();

        private MeshCombineCache CombineCache => _combineCache;
        internal MeshCombineCache MeshCombineCache => _combineCache;

        // prototype bounds cache
        private NativeArray<float3> _protoBoundsCenter;
        private NativeArray<float> _protoBoundsRadius;
        private NativeArray<float3> _protoBoundsExtents;
        private NativeArray<float> _protoBoundsCylRadius;
        private NativeArray<float> _protoLodReferenceSize;

        private GraphicsBuffer _gpuSignatureBuffer;

        #endregion

        #region Prototype Queries

#if UNITY_EDITOR
        public bool IsRegisteredPrototype(GameObject prefab)
        {
            if (prefab == null || _renderSignatures == null) return false;
            return _prefabToAllIndices.ContainsKey(prefab);
        }
#endif

        public int PrototypeCount => _renderSignatures?.Count ?? 0;

        public bool TryGetPrototypeCullBounds(int globalProtoIndex, out float3 boundsCenter, out float boundsRadius)
            => TryGetPrototypeCullBounds(globalProtoIndex, out boundsCenter, out boundsRadius, out _);

        /// <summary>
        /// Mesh-space cull bounds spanning every LOD mesh. The frustum and cascade tests use the
        /// oriented box; the radius still drives the HZB footprint and the shadow capsule.
        /// </summary>
        public bool TryGetPrototypeCullBounds(int globalProtoIndex, out float3 boundsCenter, out float boundsRadius,
            out float3 boundsExtents)
        {
            // the arrays are capacity-sized
            if (_protoBoundsCenter.IsCreated && globalProtoIndex >= 0 && globalProtoIndex < _renderSignatures.Count
                && globalProtoIndex < _protoBoundsCenter.Length)
            {
                boundsCenter = _protoBoundsCenter[globalProtoIndex];
                boundsRadius = _protoBoundsRadius[globalProtoIndex];
                boundsExtents = _protoBoundsExtents[globalProtoIndex];
                return true;
            }
            boundsCenter = default;
            boundsRadius = 0;
            boundsExtents = default;
            return false;
        }

        public int ActivePrototypeCount
        {
            get
            {
                if (_renderSignatures == null) return 0;
                int count = _renderSignatures.Count;
                if (_prototypeVacant != null)
                {
                    for (int i = 0; i < _prototypeVacant.Length && i < _renderSignatures.Count; i++)
                        if (_prototypeVacant[i]) count--;
                }
                return count;
            }
        }

        public RenderSignature GetPrototype(int prototypeIndex)
        {
            if (_renderSignatures == null || prototypeIndex < 0 || prototypeIndex >= _renderSignatures.Count) return null;
            if (_prototypeVacant != null && prototypeIndex < _prototypeVacant.Length && _prototypeVacant[prototypeIndex])
                return null;
            return _renderSignatures[prototypeIndex];
        }

        public bool IsPrototypeRemoved(int prototypeIndex)
        {
            if (prototypeIndex < 0 || _renderSignatures == null || prototypeIndex >= _renderSignatures.Count) return true;
            return _prototypeVacant != null && prototypeIndex < _prototypeVacant.Length && _prototypeVacant[prototypeIndex];
        }

        public int GetPrototypeRefCount(int prototypeIndex)
        {
            if (prototypeIndex < 0 || _protoRefCount == null || prototypeIndex >= _protoRefCount.Length) return 0;
            return _protoRefCount[prototypeIndex];
        }


        #endregion

        #region Prototype Removal & Unregistration

        internal bool IsCanonicalRenderSignature(RenderSignature signature)
            => signature != null && _protoDedup.TryGetValue(signature.GetSignatureKey(), out int index)
               && ReferenceEquals(GetPrototype(index), signature);

        internal void RetainSignatureCombinedMeshes(RenderSignature signature)
        {
            if (signature?.asset?.lodMeshes == null) return;
            foreach (var mesh in signature.asset.lodMeshes)
                CombineCache.AddRef(mesh);
        }

        internal void ReleaseSignatureCombinedMeshes(RenderSignature sig)
            => ReleaseSignatureCombinedMeshes(sig, CombineCache);

        internal static void ReleaseSignatureCombinedMeshes(RenderSignature sig, MeshCombineCache combineCache)
        {
            if (combineCache == null || sig?.asset?.lodMeshes == null) return;
            for (int i = 0; i < sig.asset.lodMeshes.Length; i++)
                if (sig.asset.lodMeshes[i] != null)
                    combineCache.Release(sig.asset.lodMeshes[i]);
        }

        private void TrulyRemovePrototype(int protoIndex, bool releaseCombinedMeshes = true)
        {
            // ensure vacant array is large enough
            if (_prototypeVacant == null || _prototypeVacant.Length < _renderSignatures.Count)
                Array.Resize(ref _prototypeVacant, _renderSignatures.Count);

            while (_pendingProtoAdds.Remove(protoIndex)) { }
            _pendingProtoResizes.Remove(protoIndex);
            _pendingProtoPurge.Remove(protoIndex);

            // remove commands + allocations before batch slots
            IncRemovePrototypeCommands(protoIndex);
            IncRemovePrototype(protoIndex);

            RemoveBatchesForPrototype(protoIndex);

            // release SpeedTree slot (no-op for non-SpeedTree protos)
            UnregisterSpeedTreeProto(protoIndex);

            _prototypeVacant[protoIndex] = true;

            var sig = _renderSignatures[protoIndex];
#if UNITY_EDITOR
            _dotsCheckedProtos?.Remove(sig);
            _crossfadeCheckedProtos?.Remove(sig);
            _emptyLodCheckedProtos?.Remove(sig);
#endif
            if (sig?.asset != null)
            {
                long key = sig.GetSignatureKey();
                if (_protoDedup.TryGetValue(key, out int mapped) && mapped == protoIndex)
                {
                    bool hasUnmappedPrototype = _protoDedup.Count < _renderSignatures.Count - _freeProtoIndices.Count;
                    _protoDedup.Remove(key);
                    for (int i = 0; hasUnmappedPrototype && i < _renderSignatures.Count; i++)
                    {
                        if (i == protoIndex || GetPrototype(i) is not RenderSignature candidate
                            || candidate.GetSignatureKey() != key) continue;
                        _protoDedup[key] = i;
                        break;
                    }
                }

                if (releaseCombinedMeshes) ReleaseSignatureCombinedMeshes(sig);

#if UNITY_EDITOR
                var prefab = sig.asset.sourcePrefab;
                if (prefab != null && _prefabToAllIndices.TryGetValue(prefab, out var list))
                {
                    list.Remove(protoIndex);
                    if (list.Count == 0)
                        _prefabToAllIndices.Remove(prefab);
                }
#endif
            }
            _renderSignatures[protoIndex] = null;

            if (_protoRefCount != null && protoIndex < _protoRefCount.Length)
                _protoRefCount[protoIndex] = 0;

            _freeProtoIndices.Push(protoIndex);

            RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
            _prototypeBufferDirty = true;

            _dirtySignatureProtos.Add(protoIndex);

#if DEBUG
            if (_protoInstanceCounts.IsCreated && protoIndex < _protoInstanceCounts.Length
                && _protoInstanceCounts[protoIndex] > 0)
                Debug.LogWarning($"BRGInstancedRenderer: Removing prototype {protoIndex} but {_protoInstanceCounts[protoIndex]} instances still reference it - free chunks first");
#endif
        }

        /// decrement refcount. returns true if reached 0.
        public bool UnregisterRenderSignature(int protoIndex)
        {
            if (protoIndex < 0 || _renderSignatures == null || protoIndex >= _renderSignatures.Count)
                return false;
            if (_prototypeVacant != null && protoIndex < _prototypeVacant.Length && _prototypeVacant[protoIndex])
                return false; // truly removed

            if (_protoRefCount == null || protoIndex >= _protoRefCount.Length)
                return false;
            if (_protoRefCount[protoIndex] <= 0)
                return false; // already at zero, don't re-arm grace period

            _protoRefCount[protoIndex]--;

            bool reachedZero = _protoRefCount[protoIndex] == 0;
            if (reachedZero)
                _pendingProtoPurge[protoIndex] = Time.realtimeSinceStartup;

            LogMessageDevelopment($"BRGInstancedRenderer: Unregistered render signature {protoIndex} (refcount now {_protoRefCount[protoIndex]})");
            return reachedZero;
        }

        /// <summary>Increment an existing prototype's refcount without re-extraction. Fails when the
        /// slot no longer holds the given signature.</summary>
        public bool TryRetainPrototype(int protoIndex, RenderSignature expectedSig)
        {
            if (expectedSig == null || _renderSignatures == null
                || protoIndex < 0 || protoIndex >= _renderSignatures.Count)
                return false;
            if (!ReferenceEquals(_renderSignatures[protoIndex], expectedSig))
                return false;
            if (_prototypeVacant != null && protoIndex < _prototypeVacant.Length && _prototypeVacant[protoIndex])
                return false;

            EnsureRefCountArray(protoIndex);
            _protoRefCount[protoIndex]++;
            _pendingProtoPurge.Remove(protoIndex);
            return true;
        }

/// <summary>Force-remove a prototype regardless of reference count. Other registerers may break.</summary>
        public bool RemovePrototype(int protoIndex)
        {
            if (protoIndex < 0 || _renderSignatures == null || protoIndex >= _renderSignatures.Count)
                return false;
            if (_prototypeVacant != null && protoIndex < _prototypeVacant.Length && _prototypeVacant[protoIndex])
                return false; // already removed

#if DEBUG
            int refCount = (_protoRefCount != null && protoIndex < _protoRefCount.Length) ? _protoRefCount[protoIndex] : 0;
            if (refCount > 1)
                Debug.LogWarning($"BRGInstancedRenderer: Force-removing prototype {protoIndex} with refcount {refCount}");
#endif

            TrulyRemovePrototype(protoIndex);
            return true;
        }

        public int PurgeUnusedPrototypes()
        {
            if (_renderSignatures == null || _protoRefCount == null) return 0;

            int purged = 0;
            for (int i = 0; i < _renderSignatures.Count; i++)
            {
                if (_prototypeVacant != null && i < _prototypeVacant.Length && _prototypeVacant[i])
                    continue; // already vacant
                if (i >= _protoRefCount.Length || _protoRefCount[i] > 0)
                    continue; // still in use

                TrulyRemovePrototype(i);
                purged++;
            }

            if (purged > 0)
            {
                _pendingProtoPurge.Clear();
                LogMessageDevelopment($"BRGInstancedRenderer: Purged {purged} unused prototypes");
            }
            return purged;
        }

        internal void ProcessPendingPrototypePurges()
        {
            if (_pendingProtoPurge.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            float grace = Config.prototypeIdleGracePeriod;

            _tempPurgeList.Clear();
            foreach (var kvp in _pendingProtoPurge)
            {
                if (now - kvp.Value >= grace)
                    _tempPurgeList.Add(kvp.Key);
            }

            if (_tempPurgeList.Count == 0) return;

            foreach (int idx in _tempPurgeList)
            {
                _pendingProtoPurge.Remove(idx);
                if (_protoRefCount != null && idx < _protoRefCount.Length && _protoRefCount[idx] == 0
                    && !(_prototypeVacant != null && idx < _prototypeVacant.Length && _prototypeVacant[idx]))
                {
                    TrulyRemovePrototype(idx);
                }
            }

            LogMessageDevelopment($"BRGInstancedRenderer: Auto-purged {_tempPurgeList.Count} idle prototypes");
        }

        #endregion

        #region Prototype Registration

        /// increments refcount if already registered.
        public int RegisterRenderSignatureFromPrefab(GameObject prefab)
        {
            if (prefab == null)
            {
                Debug.LogError("BRGInstancedRenderer: Cannot register null prefab");
                return -1;
            }

            RenderSignature sig = ExtractRenderSignature(prefab, CombineCache);
            if (sig == null)
                return -1;

            try
            {
                return RegisterRenderSignature(sig);
            }
            catch
            {
                ReleaseSignatureCombinedMeshes(sig);
                throw;
            }
        }

        /// <summary>Register all render signatures from a multi-renderer prefab. Returns global indices per extracted prototype.</summary>
        public int[] RegisterRenderSignaturesFromPrefab(GameObject prefab)
        {
            if (prefab == null)
            {
                Debug.LogError("BRGInstancedRenderer: Cannot register null prefab");
                return System.Array.Empty<int>();
            }

            var sigs = ExtractRenderSignatures(prefab, CombineCache);
            if (sigs == null || sigs.Count == 0)
                return System.Array.Empty<int>();

            var indices = new int[sigs.Count];
            var registeredSignatures = new RenderSignature[sigs.Count];
            var brg = _brg;
            int registeredCount = 0;
            try
            {
                for (; registeredCount < sigs.Count; registeredCount++)
                {
                    indices[registeredCount] = RegisterRenderSignature(sigs[registeredCount]);
                    registeredSignatures[registeredCount] = GetPrototype(indices[registeredCount]);
                    if (registeredCount == 0) brg = _brg;
                }
                return indices;
            }
            catch
            {
                for (int i = 0; i < registeredCount; i++)
                    if (IsCurrentPrototype(indices[i], registeredSignatures[i], brg))
                        UnregisterRenderSignature(indices[i]);
                for (int i = registeredCount; i < sigs.Count; i++)
                    ReleaseSignatureCombinedMeshes(sigs[i]);
                throw;
            }
        }

        /// increments refcount if already registered.
        public int RegisterRenderSignature(RenderSignature signature)
        {
            if (!IsValidSignature(signature))
            {
                Debug.LogError("BRGInstancedRenderer: Cannot register null signature or signature without mesh");
                return -1;
            }

            if (!_initialized) Initialize();

            var brg = _brg;
            if (signature.speedTreeRendererID != default && _chunkSystemInitialized && _matrixBuffer != null
                && _freeSpeedTreeSlots.Count == 0 && !_protoDedup.ContainsKey(signature.GetSignatureKey()))
            {
                FlushStagedUploads();
                if (_disposing || _disposed || !ReferenceEquals(_brg, brg))
                    throw new InvalidOperationException("Renderer changed while completing deferred writes for SpeedTree registration.");
            }

            int index = AllocOrDedup(signature, out bool isNewSlot);
            if (isNewSlot)
            {
                try
                {
                    FinalizeNewProtoSlot(index);
                    LogMessageDevelopment($"BRGInstancedRenderer: Registered prototype {index} ({signature.LODCount} LODs), refcount=1");
                }
                catch
                {
                    if (IsCurrentPrototype(index, signature, brg))
                        TrulyRemovePrototype(index, releaseCombinedMeshes: false);
                    throw;
                }
            }
            return index;
        }

        private bool IsCurrentPrototype(int index, RenderSignature signature, BatchRendererGroup brg)
            => !_disposing && !_disposed && ReferenceEquals(_brg, brg) && signature != null
               && ReferenceEquals(GetPrototype(index), signature);

        static bool IsValidSignature(RenderSignature sig)
            => sig?.asset != null && sig.mesh != null && sig.materials != null && sig.materials.Length > 0;

        internal static RenderSignature ValidateExtractedSignature(RenderSignature sig, MeshCombineCache combineCache)
        {
            if (IsValidSignature(sig)) return sig;
            ReleaseSignatureCombinedMeshes(sig, combineCache);
            Debug.LogError("BRGInstancedRenderer: Cannot extract signature without an LOD0 mesh and materials");
            return null;
        }

        // dedup hit: bumps refcount + releases discarded combined-mesh refs, returns existing index.
        // dedup miss: allocates a new slot, returns its index.
        private int AllocOrDedup(RenderSignature signature, out bool isNewSlot)
        {
            long key = signature.GetSignatureKey();

            if (_protoDedup.TryGetValue(key, out int existIdx))
            {
                EnsureRefCountArray(existIdx);
                _protoRefCount[existIdx]++;
                _pendingProtoPurge.Remove(existIdx);
                if (!ReferenceEquals(_renderSignatures[existIdx], signature))
                    ReleaseSignatureCombinedMeshes(signature);
                isNewSlot = false;
                return existIdx;
            }

            int index = AllocProtoSlot(signature);
            _protoDedup[key] = index;

#if UNITY_EDITOR
            var prefab = signature.asset.sourcePrefab;
            if (prefab != null)
            {
                if (!_prefabToAllIndices.TryGetValue(prefab, out var list))
                {
                    list = new List<int>();
                    _prefabToAllIndices[prefab] = list;
                }
                list.Add(index);
            }
#endif
            isNewSlot = true;
            return index;
        }

        // post-processing for a newly allocated slot
        private void FinalizeNewProtoSlot(int slot)
        {
            UpdatePrototypeFlag(slot);

            if (_chunkSystemInitialized && _matrixBuffer != null)
            {
                // claim SpeedTree slot first - must precede batch creation so GetBatchID resolves
                if (_renderSignatures[slot].speedTreeRendererID != default)
                    RegisterSpeedTreeProto(slot);
                CreateBatchesForPrototype(slot);
            }

            _pendingProtoAdds.Add(slot);
            _dirtySignatureProtos.Add(slot);
            RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
        }
        
        // reuse free slot or append
        private int AllocProtoSlot(RenderSignature sig)
        {
            int index;
            if (_freeProtoIndices.Count > 0)
            {
                index = _freeProtoIndices.Pop();

#if DEBUG
                if (_protoInstanceCounts.IsCreated && index < _protoInstanceCounts.Length && _protoInstanceCounts[index] > 0)
                    Debug.LogWarning($"BRGInstancedRenderer: Reusing proto slot {index} but {_protoInstanceCounts[index]} instances still reference it");
#endif

                // reset counters so new proto starts clean
                _materializedProtos.Remove(index);
                if (_protoInstanceCounts.IsCreated && index < _protoInstanceCounts.Length)
                    _protoInstanceCounts[index] = 0;
                if (_protoInstanceCountHWM.IsCreated && index < _protoInstanceCountHWM.Length)
                    _protoInstanceCountHWM[index] = 0;
                if (_protoFlipCountHWM.IsCreated && index < _protoFlipCountHWM.Length)
                    _protoFlipCountHWM[index] = 0;
                if (_protoFlipCounts.IsCreated && index < _protoFlipCounts.Length)
                    _protoFlipCounts[index] = 0;

                _renderSignatures[index] = sig;

                if (_prototypeVacant != null && index < _prototypeVacant.Length)
                    _prototypeVacant[index] = false;
            }
            else
            {
                index = _renderSignatures.Count;
                _renderSignatures.Add(sig);
            }

            EnsureRefCountArray(index);
            _protoRefCount[index] = 1;

            return index;
        }

        private void EnsureRefCountArray(int index)
        {
            if (_protoRefCount == null || index >= _protoRefCount.Length)
            {
                int newLen = math.max(8, _protoRefCount?.Length ?? 0);
                while (newLen <= index) newLen *= 2;
                Array.Resize(ref _protoRefCount, newLen);
            }
        }

#if UNITY_EDITOR
        private static long GetSourceLocalId(UnityEngine.Object source)
        {
            if (UnityEditor.AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source, out string _, out long localId))
                return localId;
            return BRGHelpers.IdentityHash(source);
        }

        /// <summary>Refresh all variants of a prototype from its prefab. Respects override masks.</summary>
        public bool RefreshPrototype(GameObject prefab)
        {
            if (prefab == null) return false;

            string assetPath = UnityEditor.AssetDatabase.GetAssetPath(prefab);
            if (!string.IsNullOrEmpty(assetPath))
            {
                var freshPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (freshPrefab != null)
                    prefab = freshPrefab;
            }

            if (!_prefabToAllIndices.TryGetValue(prefab, out var indices) || indices.Count == 0)
                return false;

            DrainOrphanedDeferredContexts();
            _shadowSweepHandle.Complete();

            var freshSigs = ExtractRenderSignatures(prefab, CombineCache);
            if (freshSigs == null || freshSigs.Count == 0)
            {
                Debug.LogWarning($"BRGInstancedRenderer: Failed to re-extract prototype '{prefab.name}'");
                return false;
            }

            var freshBySource = new Dictionary<long, RenderSignature>();
            foreach (var fresh in freshSigs)
                freshBySource[fresh.asset.sourceLocalId] = fresh;
            var registeredIndices = indices.ToArray();
            var registeredSignatures = new RenderSignature[registeredIndices.Length];
            for (int i = 0; i < registeredIndices.Length; i++)
                registeredSignatures[i] = GetPrototype(registeredIndices[i]);
            var brg = _brg;
            bool anyCrossfadeChanged = false;
            bool allSourcesMatched = true;
            int assignedVariants = 0;

            try
            {
                for (int v = 0; v < registeredIndices.Length; v++)
                {
                    int protoIndex = registeredIndices[v];
                    if (_prototypeVacant != null && protoIndex < _prototypeVacant.Length && _prototypeVacant[protoIndex])
                        continue;

                    var oldSig = registeredSignatures[v];
                    if (oldSig == null) continue;
                    if (!IsCurrentPrototype(protoIndex, oldSig, brg))
                        throw new InvalidOperationException("Prototype registration changed during refresh.");

                    if (!freshBySource.TryGetValue(oldSig.asset.sourceLocalId, out var freshSig))
                    {
                        allSourcesMatched = false;
                        continue;
                    }

                    int oldLodCount = _gpuSignatureScratch.IsCreated && protoIndex < _gpuSignatureScratch.Length
                        ? (int)(_gpuSignatureScratch[protoIndex].flags0 & 7u) + 1
                        : oldSig.LODCount;
                    bool oldAnimatedCrossfade = oldSig.animateCrossFading;
                    var oldFadeMode = oldSig.fadeMode;

                    // capture old key before update
                    long oldKey = oldSig.GetSignatureKey();

                    RemoveBatchesForPrototype(protoIndex);
                    ReleaseSignatureCombinedMeshes(oldSig);

                    oldSig.asset = freshSig.asset;

                    // every variant takes its own ref; freshSig's transient is dropped after the loop
                    if (freshSig.asset?.lodMeshes != null)
                    {
                        for (int m = 0; m < freshSig.asset.lodMeshes.Length; m++)
                            if (freshSig.asset.lodMeshes[m] != null)
                                CombineCache.AddRef(freshSig.asset.lodMeshes[m]);
                    }
                    assignedVariants++;

                    // update non-overridden config fields
                    oldSig.ApplyDefaults(freshSig);

                    // re-key dedup if signature changed
                    long newKey = oldSig.GetSignatureKey();
                    if (newKey != oldKey)
                    {
                        if (_protoDedup.TryGetValue(oldKey, out int mapped) && mapped == protoIndex)
                            _protoDedup.Remove(oldKey);
                        if (!_protoDedup.ContainsKey(newKey))
                            _protoDedup[newKey] = protoIndex;
                    }

                    bool crossfadeSettingsChanged = oldLodCount != oldSig.LODCount ||
                                                   oldAnimatedCrossfade != oldSig.animateCrossFading ||
                                                   oldFadeMode != oldSig.fadeMode;

                    if (_prototypeMaxShadowDistance.IsCreated && _protoBoundsCenter.IsCreated
                        && protoIndex < _protoArrayCapacity && CachePrototypeSlot(protoIndex))
                        _chunkAnimatedFlagsStale = true;

                    if (_chunkSystemInitialized && _matrixBuffer != null)
                        CreateBatchesForPrototype(protoIndex);

                    if (crossfadeSettingsChanged)
                    {
                        ResetFadeStatesForPrototype(protoIndex);
                        anyCrossfadeChanged = true;
                    }
                }
            }
            finally
            {
                // drop each fresh sig's transient extract refs
                for (int f = 0; f < freshSigs.Count; f++)
                    ReleaseSignatureCombinedMeshes(freshSigs[f]);

                if (!_disposing && !_disposed && ReferenceEquals(_brg, brg))
                {
                    _batchFullRecomputeNeeded = true; // replace removes+re-adds protos, need full recompute
                    RequestBatchRebuild(BatchRebuildScope.IncrementalFlush);
                    _gpuCullingReady = false; // prevent stale templates from being used before SystemUpdate rebuilds them

                    if (_chunkSystemInitialized && assignedVariants > 0)
                    {
                        RecomputeAllChunkShadowParams();
                        if (_chunkLayerMask.IsCreated)
                            for (int a = 0; a < _allocatedCount; a++)
                                _chunkLayerMask[_activeChunks[a]] = RecomputeChunkLayerMask(_activeChunks[a]);
                    }

                    if (anyCrossfadeChanged)
                    {
                        foreach (var kvp in _viewFadeStates)
                            kvp.Value.snapRequested = true;
                    }
                }
            }

            if (!allSourcesMatched)
                Debug.LogWarning($"BRGInstancedRenderer: Prefab '{prefab.name}' changed its renderer structure. Refresh its registerers to rebuild the instance mappings.", prefab);
            return assignedVariants > 0 && allSourcesMatched;
        }
#endif

        private readonly List<int> _resetFadePoolIndices = new List<int>();
        private readonly List<(int start, int count)> _resetFadeRanges = new List<(int, int)>();

        private void ResetFadeStatesForPrototype(int prototypeIndex)
        {
            if (_viewFadeStates == null || _viewFadeStates.Count == 0) return;
            if (!_chunkPools.IsCreated || !_chunkProtoBreakdown.IsCreated) return;

            _resetFadePoolIndices.Clear();
            var poolIndices = _resetFadePoolIndices;
            for (int a = 0; a < _allocatedCount; a++)
            {
                int c = _activeChunks[a];
                if (prototypeIndex >= _protoBreakdownStride) continue;
                if (_chunkProtoBreakdown[c * _protoBreakdownStride + prototypeIndex] <= 0) continue;

                // this chunk has instances of the target prototype, collect its pools
                var chunk = _chunks[c];
                int poolBaseIdx = c * _maxPoolRefsPerChunk;
                for (int p = 0; p < chunk.poolCount; p++)
                {
                    int poolIdx = _chunkPools[poolBaseIdx + p];
                    if (poolIdx >= 0) poolIndices.Add(poolIdx);
                }
            }
            
            if (poolIndices.Count == 0) return;
            
            poolIndices.Sort();
            _resetFadeRanges.Clear();
            var ranges = _resetFadeRanges;
            int ps = kPoolSize;
            int rangeStart = poolIndices[0] * ps;
            int rangeEnd = rangeStart + ps;
            
            for (int i = 1; i < poolIndices.Count; i++)
            {
                int slotStart = poolIndices[i] * ps;
                if (slotStart == rangeEnd)
                {
                    // contiguous with previous, extend
                    rangeEnd += ps;
                }
                else
                {
                    ranges.Add((rangeStart, rangeEnd - rangeStart));
                    rangeStart = slotStart;
                    rangeEnd = slotStart + ps;
                }
            }
            ranges.Add((rangeStart, rangeEnd - rangeStart));
            
            foreach (var kvp in _viewFadeStates)
            {
                var buf = kvp.Value.FadeStateBuffer;
                if (buf == null) continue;
                
                foreach (var (start, count) in ranges)
                {
                    if (start + count <= buf.count)
                        GPUInitFadeStateTyped(buf, start, count);
                }
            }
        }
        
        public void MarkBatchesDirtyForFullRebuild()
        {
            RequestBatchRebuild(BatchRebuildScope.FullRebuild);
        }
        
        /// <summary>Mark GPU prototype buffer as dirty. Use when material properties change.</summary>
        public void MarkSignatureBufferDirty()
        {
            _prototypeBufferDirty = true;

            _allSignaturesDirty = true;
        }
        
        // walk up from a transform to find the nearest BRGPrototypeExtraData
        static BRGPrototypeExtraData FindNearestExtraData(Transform from)
        {
            var t = from;
            while (t != null)
            {
                if (t.TryGetComponent<BRGPrototypeExtraData>(out var data) && data.enabled) return data;
                t = t.parent;
            }
            return null;
        }

#if UNITY_EDITOR
        public void RefreshDefaultCrossfadeDuration()
        {
            if (_renderSignatures == null) return;
            float def = math.clamp(BRGInstancedRendererConfig.Instance.defaultAnimatedCrossfadeDuration, 0f, 10f);
            bool changed = false;
            for (int i = 0; i < _renderSignatures.Count; i++)
            {
                var sig = GetPrototype(i);
                if (sig == null || !sig.isDefaultCrossfadeDuration
                    || (sig.overrideMask & RenderSignature.OverrideField.LodFadeDuration) != 0
                    || sig.lodFadeDuration == def) continue;
                sig.lodFadeDuration = def;
                _dirtySignatureProtos.Add(i);
                changed = true;
            }
            if (!changed) return;

            _protoDedup.Clear();
            for (int i = 0; i < _renderSignatures.Count; i++)
            {
                var sig = GetPrototype(i);
                if (sig != null) _protoDedup.TryAdd(sig.GetSignatureKey(), i);
            }
            _prototypeBufferDirty = true;
        }
#endif

        static void ApplyExtraData(RenderSignature sig, BRGPrototypeExtraData extraData)
        {
            bool useConfigDefault = extraData == null || !extraData.overrideLodFadeDuration;
            sig.lodFadeDuration = math.clamp(
                useConfigDefault
                    ? BRGInstancedRendererConfig.Instance.defaultAnimatedCrossfadeDuration
                    : extraData.lodFadeDuration,
                0f, 10f);
#if UNITY_EDITOR
            sig.isDefaultCrossfadeDuration = useConfigDefault;
#endif

            if (extraData == null) return;
            sig.prototypeGroup = extraData.prototypeGroup;
            sig.maxShadowCascade = extraData.maxShadowCascade;
            sig.minShadowLOD = extraData.minShadowLOD;
            sig.maxShadowDistance = GroupMaxShadowDistance(extraData.prototypeGroup);
            sig.maxShadowCrossfadeCascade = extraData.EffectiveMaxShadowCrossfadeCascade; // -99 = use global config
            sig.forceDisableShadows = extraData.forceDisableShadows;
            sig.enableDistanceDensity = extraData.enableDistanceDensity;
            sig.distanceDensityMode = extraData.distanceDensityMode;
            sig.densityStartScreenSize = math.max(0f, extraData.densityStartScreenSize * 0.01f);
            sig.densityStartDistance = math.max(0f, extraData.densityStartDistance);
            sig.densityEndDistance = math.max(sig.densityStartDistance + 0.01f, extraData.densityEndDistance);
            sig.densityMinFraction = math.saturate(extraData.densityMinFraction);
            sig.densityFadeWidth = math.max(0f, extraData.densityFadeWidth);
            sig.asset.prefitCullBounds = (PrefitCullBounds[])extraData.prefitCullBounds?.Clone();
        }

        static void ApplyMinScreenSize(RenderSignature sig, PrototypeData proto,
            BRGPrototypeExtraData extraData, bool hasLodGroup)
        {
            float minScreenSizeRatio = extraData != null ? extraData.minScreenSize * 0.01f : 0f;
            if (minScreenSizeRatio > 0f)
            {
                int lastLod = proto.lodScreenSizes.Length - 1;
#if UNITY_6000_2_OR_NEWER
                // mesh LOD: minScreenSize already applied as last LOD's lower bound during extraction
                if (!proto.usesMeshLod)
#endif
                if (proto.lodScreenSizes[lastLod] < minScreenSizeRatio)
                    proto.lodScreenSizes[lastLod] = minScreenSizeRatio;

                // fade mode only applies to non-LOD prototypes
                if (proto.fadeMode == LODFadeMode.None && !hasLodGroup
#if UNITY_6000_2_OR_NEWER
                    && !proto.usesMeshLod
#endif
                )
                {
                    switch (extraData.minScreenSizeFadeMode)
                    {
                        case MinScreenSizeFadeMode.Crossfade:
                            proto.lodFadeTransitionWidths[lastLod] = extraData.minScreenSizeFadeWidth;
                            proto.fadeMode = LODFadeMode.CrossFade;
                            break;
                        case MinScreenSizeFadeMode.AnimatedCrossfade:
                            proto.fadeMode = LODFadeMode.CrossFade;
                            sig.animateCrossFading = true;
                            break;
                    }
                }
            }
            // default small mesh culling from config
            else if (!hasLodGroup
#if UNITY_6000_2_OR_NEWER
                     && !proto.usesMeshLod
#endif
                     && BRGInstancedRendererConfig.Instance.defaultSmallMeshSize > 0f)
            {
                float defaultRatio = BRGInstancedRendererConfig.Instance.defaultSmallMeshSize * 0.01f;
                int lastLod = proto.lodScreenSizes.Length - 1;
                if (proto.lodScreenSizes[lastLod] < defaultRatio)
                    proto.lodScreenSizes[lastLod] = defaultRatio;

                switch (BRGInstancedRendererConfig.Instance.defaultSmallMeshFadeMode)
                {
                    case MinScreenSizeFadeMode.Crossfade:
                        proto.lodFadeTransitionWidths[lastLod] = BRGInstancedRendererConfig.Instance.defaultSmallMeshFadeWidth;
                        proto.fadeMode = LODFadeMode.CrossFade;
                        break;
                    case MinScreenSizeFadeMode.AnimatedCrossfade:
                        proto.fadeMode = LODFadeMode.CrossFade;
                        sig.animateCrossFading = true;
                        break;
                }
            }
        }

        static void ApplyMotionVectorMode(RenderSignature sig, PrototypeData proto)
        {
            if (proto.lodMotionVectorModes != null && proto.lodMotionVectorModes.Length > 0)
                sig.motionVectorMode = proto.lodMotionVectorModes[0];
            else
                sig.motionVectorMode = MotionVectorGenerationMode.Camera;

#if HDRP_INSTALLED
            if (BRGInstancedRendererConfig.Instance.hdrpForwardDepthFix
                && sig.motionVectorMode == MotionVectorGenerationMode.Camera)
            {
                bool anyMaterialHasMVPass = false;
                for (int l = 0; l < proto.lodMaterials.Length; l++)
                {
                    var mats = proto.lodMaterials[l];
                    if (mats == null) continue;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        if (mats[m] != null && mats[m].GetShaderPassEnabled("MotionVectors"))
                        {
                            anyMaterialHasMVPass = true;
                            break;
                        }
                    }
                    if (anyMaterialHasMVPass) break;
                }
                if (anyMaterialHasMVPass)
                    sig.motionVectorMode = MotionVectorGenerationMode.Object;
            }
#endif
        }

        internal static RenderSignature ExtractRenderSignature(GameObject prefab)
            => ExtractRenderSignature(prefab, null);

        internal static RenderSignature ExtractRenderSignature(GameObject prefab, MeshCombineCache combineCache)
        {
            var sig = new RenderSignature { asset = new PrototypeData() };
            RenderSignature extracted;
            try
            {
                extracted = ExtractRenderSignature(prefab, combineCache, sig);
            }
            catch
            {
                ReleaseSignatureCombinedMeshes(sig, combineCache);
                throw;
            }
            return extracted != null ? ValidateExtractedSignature(extracted, combineCache) : null;
        }

        private static RenderSignature ExtractRenderSignature(GameObject prefab, MeshCombineCache combineCache,
            RenderSignature sig)
        {
            prefab.TryGetComponent(out LODGroup lodGroup);

            MeshRenderer renderer = null;
            foreach (var mr in prefab.GetComponentsInChildren<MeshRenderer>())
                if (mr.enabled) { renderer = mr; break; }
            MeshFilter meshFilter = null;
            if (renderer != null) renderer.TryGetComponent(out meshFilter);

            if (renderer == null || meshFilter == null)
            {
                Debug.LogError($"BRGInstancedRenderer: Prefab '{prefab.name}' has no MeshRenderer/MeshFilter");
                return null;
            }

            var proto = sig.asset;
#if UNITY_EDITOR
            proto.sourcePrefab = prefab;
            proto.sourceLocalId = GetSourceLocalId(lodGroup != null ? (UnityEngine.Object)lodGroup : renderer);
#endif

            sig.layer = prefab.layer;
            sig.renderingLayerMask = renderer.renderingLayerMask;
            prefab.TryGetComponent(out BRGPrototypeExtraData extraData);
            if (extraData != null && !extraData.enabled) extraData = null;
            ApplyExtraData(sig, extraData);
            
            if (lodGroup != null)
            {
                // extract from LODGroup
                var lods = lodGroup.GetLODs();
                proto.LodReferenceSize = lodGroup.size;
                proto.fadeMode = lodGroup.fadeMode;
                sig.animateCrossFading = lodGroup.animateCrossFading;

#if DEBUG
                if (lodGroup.size <= 0f)
                    Debug.LogError($"BRGInstancedRenderer: LODGroup on '{prefab.name}' has size=0 at registration time. " +
                        "LOD screen sizes will be incorrect. This can happen if the prefab is not fully loaded (e.g. asset bundles).");
#endif

                proto.lodMeshes = new Mesh[lods.Length];
                proto.lodMaterials = new Material[lods.Length][];
                proto.lodScreenSizes = new float[lods.Length];
                proto.lodFadeTransitionWidths = new float[lods.Length];
                proto.lodShadowCastingModes = new ShadowCastingMode[lods.Length];
                proto.lodMotionVectorModes = new MotionVectorGenerationMode[lods.Length];
                
                for (int i = 0; i < lods.Length; i++)
                {
                    var lod = lods[i];
                    proto.lodScreenSizes[i] = lod.screenRelativeTransitionHeight;
                    proto.lodFadeTransitionWidths[i] = lod.fadeTransitionWidth;

                    ExtractLODRenderers(lod, prefab.transform, combineCache, prefab.name, i,
                        out proto.lodMeshes[i], out proto.lodMaterials[i],
                        out proto.lodShadowCastingModes[i], out proto.lodMotionVectorModes[i]);
                }

                proto.mesh = proto.lodMeshes[0];
                proto.materials = proto.lodMaterials[0];

                // SpeedTree: mesh LODs use percentage fade, billboard transition uses dithered crossfade
                if (proto.fadeMode == LODFadeMode.SpeedTree)
                {
                    int billboardIdx = -1;
                    for (int i = 0; i < proto.lodMeshes.Length; i++)
                    {
                        if (proto.lodMeshes[i] == null) { billboardIdx = i; break; }
                    }
                    int pctCount = (billboardIdx >= 0) ? billboardIdx - 1 : proto.lodMeshes.Length - 1;
                    proto.percentageFadeMask = pctCount > 0 ? (1u << pctCount) - 1u : 0u;
                }

                // capture renderer ID for SpeedTree wind
                if (BRGInstancedRendererConfig.Instance.enableSpeedTreeWind)
                {
                    var tree = prefab.GetComponentInChildren<Tree>();
                    bool hasLod0Renderer = lods[0].renderers?.Length > 0 && lods[0].renderers[0] != null;
                    if (tree != null && hasLod0Renderer)
                        proto.AssignRendererID(lods[0].renderers[0]);
                }
            }
#if UNITY_6000_2_OR_NEWER
            else if (meshFilter.sharedMesh != null && meshFilter.sharedMesh.lodCount > 1
                     && prefab.GetComponentInChildren<BRGMeshLodData>() is BRGMeshLodData meshLodData)
            {
                // mesh LOD path - single mesh with internal LOD ranges (Unity 6.2+)
                Mesh mesh = meshFilter.sharedMesh;
                int numLevels = meshLodData.meshLodNumLevels;
                int maxMeshLod = mesh.lodCount - 1;

                proto.mesh = mesh;
                proto.materials = renderer.sharedMaterials;
                proto.usesMeshLod = true;
                proto.meshLodIndices = new int[numLevels];

                proto.lodMeshes = new Mesh[numLevels];
                proto.lodMaterials = new Material[numLevels][];
                proto.lodScreenSizes = new float[numLevels];
                proto.lodFadeTransitionWidths = new float[numLevels];
                proto.lodShadowCastingModes = new ShadowCastingMode[numLevels];
                proto.lodMotionVectorModes = new MotionVectorGenerationMode[numLevels];

                float meshLodMinScreen = extraData != null ? extraData.minScreenSize * 0.01f : 0f;

                for (int i = 0; i < numLevels; i++)
                {
                    proto.lodMeshes[i] = mesh;
                    proto.lodMaterials[i] = renderer.sharedMaterials;

                    // shift: UI stores upper bounds, GPU expects lower bounds
                    // LOD i's lower bound = LOD (i+1)'s upper bound; last LOD = minScreenSize
                    if (i < numLevels - 1)
                    {
                        proto.lodScreenSizes[i] = (meshLodData.meshLodScreenSizes != null && i + 1 < meshLodData.meshLodScreenSizes.Length)
                            ? meshLodData.meshLodScreenSizes[i + 1] : 0f;
                    }
                    else
                    {
                        proto.lodScreenSizes[i] = meshLodMinScreen;
                    }

                    // fade widths NOT shifted - each controls fade at its own lower boundary
                    proto.lodFadeTransitionWidths[i] = (meshLodData.meshLodFadeWidths != null && i < meshLodData.meshLodFadeWidths.Length)
                        ? meshLodData.meshLodFadeWidths[i] : 0.5f;
                    proto.lodShadowCastingModes[i] = renderer.shadowCastingMode;
                    proto.lodMotionVectorModes[i] = renderer.motionVectorGenerationMode;
                    proto.meshLodIndices[i] = (meshLodData.meshLodIndices != null && i < meshLodData.meshLodIndices.Length)
                        ? math.clamp(meshLodData.meshLodIndices[i], 0, maxMeshLod) : math.min(i, maxMeshLod);
                }

                proto.LodReferenceSize = mesh.bounds.size.magnitude;    //matches GRD

                switch (meshLodData.meshLodFadeMode)
                {
                    case MinScreenSizeFadeMode.Crossfade:
                        proto.fadeMode = LODFadeMode.CrossFade;
                        break;
                    case MinScreenSizeFadeMode.AnimatedCrossfade:
                        proto.fadeMode = LODFadeMode.CrossFade;
                        sig.animateCrossFading = true;
                        break;
                    default:
                        proto.fadeMode = LODFadeMode.None;
                        break;
                }
            }
#endif
            else
            {
                // single LOD
                proto.mesh = meshFilter.sharedMesh;
                proto.materials = renderer.sharedMaterials;
                proto.lodMeshes = new Mesh[] { proto.mesh };
                proto.lodMaterials = new Material[][] { proto.materials };
                proto.lodScreenSizes = new float[] { 0f };
                proto.lodFadeTransitionWidths = new float[] { 0f };
                proto.lodShadowCastingModes = new ShadowCastingMode[] { renderer.shadowCastingMode };
                proto.lodMotionVectorModes = new MotionVectorGenerationMode[] { renderer.motionVectorGenerationMode };
                proto.fadeMode = LODFadeMode.None;
                if (meshFilter.sharedMesh != null)
                {
                    var s = meshFilter.sharedMesh.bounds.size;
                    proto.LodReferenceSize = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
                }
            }
            
            ApplyMinScreenSize(sig, proto, extraData, lodGroup != null);
            ApplyMotionVectorMode(sig, proto);

            return sig;
        }

        /// <summary>Extract all prototypes from a prefab hierarchy. Each LODGroup becomes a LOD prototype,
        /// each unclaimed MeshRenderer becomes a single-LOD prototype. Extra data inherited from nearest parent.</summary>
        internal static List<RenderSignature> ExtractRenderSignatures(GameObject prefab, MeshCombineCache combineCache)
        {
            var results = new List<RenderSignature>();
            try
            {
                return ExtractRenderSignatures(prefab, combineCache, results);
            }
            catch
            {
                foreach (var sig in results)
                    ReleaseSignatureCombinedMeshes(sig, combineCache);
                throw;
            }
        }

        private static List<RenderSignature> ExtractRenderSignatures(GameObject prefab, MeshCombineCache combineCache,
            List<RenderSignature> results)
        {
            // collect all LODGroups and build exclusion set of claimed renderers
            var lodGroups = prefab.GetComponentsInChildren<LODGroup>();
            HashSet<Renderer> claimedRenderers = null;

            if (lodGroups.Length > 0)
            {
                claimedRenderers = new HashSet<Renderer>();
                foreach (var lodGroup in lodGroups)
                {
                    var lods = lodGroup.GetLODs();
                    foreach (var lod in lods)
                        if (lod.renderers != null)
                            foreach (var r in lod.renderers)
                                if (r != null) claimedRenderers.Add(r);
                }
            }

            // extract LODGroup prototypes
            foreach (var lodGroup in lodGroups)
            {
                var extraData = FindNearestExtraData(lodGroup.transform);
                var sig = ExtractLODGroupSignature(lodGroup, extraData, combineCache, prefab);
                if (sig != null)
                    results.Add(sig);
            }

            // extract unclaimed MeshRenderers
            var renderers = prefab.GetComponentsInChildren<MeshRenderer>();
            foreach (var renderer in renderers)
            {
                if (!renderer.enabled) continue;
                if (claimedRenderers != null && claimedRenderers.Contains(renderer))
                    continue;

                if (!renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;

                var extraData = FindNearestExtraData(renderer.transform);
                renderer.TryGetComponent(out BRGMeshLodData meshLodData);
                var sig = ExtractSingleRendererSignature(renderer, filter, extraData, meshLodData, prefab);
                if (sig != null)
                    results.Add(sig);
            }

            return results;
        }

        // extract a LODGroup into a single RenderSignature
        static RenderSignature ExtractLODGroupSignature(LODGroup lodGroup,
            BRGPrototypeExtraData extraData, MeshCombineCache combineCache, GameObject prefab)
        {
            var sig = new RenderSignature { asset = new PrototypeData() };
            RenderSignature extracted;
            try
            {
                extracted = ExtractLODGroupSignature(lodGroup, extraData, combineCache, prefab, sig);
            }
            catch
            {
                ReleaseSignatureCombinedMeshes(sig, combineCache);
                throw;
            }
            return extracted != null ? ValidateExtractedSignature(extracted, combineCache) : null;
        }

        private static RenderSignature ExtractLODGroupSignature(LODGroup lodGroup,
            BRGPrototypeExtraData extraData, MeshCombineCache combineCache, GameObject prefab, RenderSignature sig)
        {
            var lods = lodGroup.GetLODs();

            // find a valid renderer to get renderingLayerMask from
            MeshRenderer firstRenderer = null;
            foreach (var lod in lods)
                if (lod.renderers != null)
                    foreach (var r in lod.renderers)
                        if (r is MeshRenderer mr && mr.enabled) { firstRenderer = mr; goto foundRenderer; }
            foundRenderer:

            if (firstRenderer == null) return null;

            var proto = sig.asset;
#if UNITY_EDITOR
            proto.sourcePrefab = prefab;
            proto.sourceLocalId = GetSourceLocalId(lodGroup);
#endif

            sig.layer = lodGroup.gameObject.layer;
            sig.renderingLayerMask = firstRenderer.renderingLayerMask;
            ApplyExtraData(sig, extraData);

            proto.LodReferenceSize = lodGroup.size;
            proto.fadeMode = lodGroup.fadeMode;
            sig.animateCrossFading = lodGroup.animateCrossFading;

            proto.lodMeshes = new Mesh[lods.Length];
            proto.lodMaterials = new Material[lods.Length][];
            proto.lodScreenSizes = new float[lods.Length];
            proto.lodFadeTransitionWidths = new float[lods.Length];
            proto.lodShadowCastingModes = new ShadowCastingMode[lods.Length];
            proto.lodMotionVectorModes = new MotionVectorGenerationMode[lods.Length];

            for (int i = 0; i < lods.Length; i++)
            {
                var lod = lods[i];
                proto.lodScreenSizes[i] = lod.screenRelativeTransitionHeight;
                proto.lodFadeTransitionWidths[i] = lod.fadeTransitionWidth;

                ExtractLODRenderers(lod, lodGroup.transform, combineCache, prefab.name, i,
                    out proto.lodMeshes[i], out proto.lodMaterials[i],
                    out proto.lodShadowCastingModes[i], out proto.lodMotionVectorModes[i]);
            }

            proto.mesh = proto.lodMeshes[0];
            proto.materials = proto.lodMaterials[0];

            // SpeedTree percentage fade
            if (proto.fadeMode == LODFadeMode.SpeedTree)
            {
                int billboardIdx = -1;
                for (int i = 0; i < proto.lodMeshes.Length; i++)
                {
                    if (proto.lodMeshes[i] == null) { billboardIdx = i; break; }
                }
                int pctCount = (billboardIdx >= 0) ? billboardIdx - 1 : proto.lodMeshes.Length - 1;
                proto.percentageFadeMask = pctCount > 0 ? (1u << pctCount) - 1u : 0u;
            }

            // SpeedTree renderer ID (for wind)
            if (BRGInstancedRendererConfig.Instance.enableSpeedTreeWind)
            {
                var tree = lodGroup.GetComponentInChildren<Tree>();
                bool hasLod0Renderer = lods[0].renderers?.Length > 0 && lods[0].renderers[0] != null;
                if (tree != null && hasLod0Renderer)
                    proto.AssignRendererID(lods[0].renderers[0]);
            }

            ApplyMinScreenSize(sig, proto, extraData, true);
            ApplyMotionVectorMode(sig, proto);

            return sig;
        }

        // extract a single MeshRenderer into a RenderSignature, with optional mesh LOD
        static RenderSignature ExtractSingleRendererSignature(MeshRenderer renderer, MeshFilter filter,
            BRGPrototypeExtraData extraData, BRGMeshLodData meshLodData, GameObject prefab)
        {
            var proto = new PrototypeData();
#if UNITY_EDITOR
            proto.sourcePrefab = prefab;
            proto.sourceLocalId = GetSourceLocalId(renderer);
#endif

            var sig = new RenderSignature { asset = proto };
            sig.layer = renderer.gameObject.layer;
            sig.renderingLayerMask = renderer.renderingLayerMask;
            ApplyExtraData(sig, extraData);

#if UNITY_6000_2_OR_NEWER
            if (meshLodData != null && filter.sharedMesh.lodCount > 1)
            {
                // mesh LOD path
                Mesh mesh = filter.sharedMesh;
                int numLevels = meshLodData.meshLodNumLevels;
                int maxMeshLod = mesh.lodCount - 1;

                proto.mesh = mesh;
                proto.materials = renderer.sharedMaterials;
                proto.usesMeshLod = true;
                proto.meshLodIndices = new int[numLevels];

                proto.lodMeshes = new Mesh[numLevels];
                proto.lodMaterials = new Material[numLevels][];
                proto.lodScreenSizes = new float[numLevels];
                proto.lodFadeTransitionWidths = new float[numLevels];
                proto.lodShadowCastingModes = new ShadowCastingMode[numLevels];
                proto.lodMotionVectorModes = new MotionVectorGenerationMode[numLevels];

                float minScreen = extraData != null ? extraData.minScreenSize * 0.01f : 0f;

                for (int i = 0; i < numLevels; i++)
                {
                    proto.lodMeshes[i] = mesh;
                    proto.lodMaterials[i] = renderer.sharedMaterials;

                    if (i < numLevels - 1)
                    {
                        proto.lodScreenSizes[i] = (meshLodData.meshLodScreenSizes != null && i + 1 < meshLodData.meshLodScreenSizes.Length)
                            ? meshLodData.meshLodScreenSizes[i + 1] : 0f;
                    }
                    else
                    {
                        proto.lodScreenSizes[i] = minScreen;
                    }

                    proto.lodFadeTransitionWidths[i] = (meshLodData.meshLodFadeWidths != null && i < meshLodData.meshLodFadeWidths.Length)
                        ? meshLodData.meshLodFadeWidths[i] : 0.5f;
                    proto.lodShadowCastingModes[i] = renderer.shadowCastingMode;
                    proto.lodMotionVectorModes[i] = renderer.motionVectorGenerationMode;
                    proto.meshLodIndices[i] = (meshLodData.meshLodIndices != null && i < meshLodData.meshLodIndices.Length)
                        ? math.clamp(meshLodData.meshLodIndices[i], 0, maxMeshLod) : math.min(i, maxMeshLod);
                }

                proto.LodReferenceSize = mesh.bounds.size.magnitude;

                switch (meshLodData.meshLodFadeMode)
                {
                    case MinScreenSizeFadeMode.Crossfade:
                        proto.fadeMode = LODFadeMode.CrossFade;
                        break;
                    case MinScreenSizeFadeMode.AnimatedCrossfade:
                        proto.fadeMode = LODFadeMode.CrossFade;
                        sig.animateCrossFading = true;
                        break;
                    default:
                        proto.fadeMode = LODFadeMode.None;
                        break;
                }
            }
            else
#endif
            {
                // single LOD path
                proto.mesh = filter.sharedMesh;
                proto.materials = renderer.sharedMaterials;
                proto.lodMeshes = new Mesh[] { proto.mesh };
                proto.lodMaterials = new Material[][] { proto.materials };
                proto.lodScreenSizes = new float[] { 0f };
                proto.lodFadeTransitionWidths = new float[] { 0f };
                proto.lodShadowCastingModes = new ShadowCastingMode[] { renderer.shadowCastingMode };
                proto.lodMotionVectorModes = new MotionVectorGenerationMode[] { renderer.motionVectorGenerationMode };
                proto.fadeMode = LODFadeMode.None;
                if (filter.sharedMesh != null)
                {
                    var s = filter.sharedMesh.bounds.size;
                    proto.LodReferenceSize = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
                }
            }

            ApplyMinScreenSize(sig, proto, extraData, false);
            ApplyMotionVectorMode(sig, proto);

            return sig;
        }

        private static readonly List<(MeshRenderer mr, MeshFilter mf)> s_extractValidRenderers = new();
        private static readonly List<Material> s_extractMaterials = new();

        // extract mesh/materials from a single LOD level
        internal static void ExtractLODRenderers(LOD lod, Transform root, MeshCombineCache combineCache,
            string prefabName, int lodIndex,
            out Mesh mesh, out Material[] materials,
            out ShadowCastingMode shadowMode, out MotionVectorGenerationMode motionVectorMode)
        {
            mesh = null;
            materials = null;
            shadowMode = ShadowCastingMode.On;
            motionVectorMode = MotionVectorGenerationMode.Camera;

            if (lod.renderers == null || lod.renderers.Length == 0) return;

            var validRenderers = s_extractValidRenderers;
            validRenderers.Clear();
            for (int r = 0; r < lod.renderers.Length; r++)
            {
                if (lod.renderers[r] == null) continue;
                var mr = lod.renderers[r] as MeshRenderer;
                if (mr == null) continue;
                if (!mr.enabled) continue;
                if (!mr.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null) continue;
                validRenderers.Add((mr, mf));
            }

            if (validRenderers.Count == 0) return;

            bool needsCombine = false;
            // combining disabled: fall through to first-renderer fast path, ignore offset transforms
            if (BRGInstancedRendererConfig.Instance.combineMultiMeshLODs)
            {
                if (validRenderers.Count > 1)
                {
                    needsCombine = true;
                }
                else if (root != null)
                {
                    // single renderer - check for non-identity local transform relative to root
                    var t = validRenderers[0].mr.transform;
                    if (t != root && !IsApproxIdentity(BRGHelpers.LocalMatrixRelativeTo(t, root)))
                        needsCombine = true;
                }
            }

            if (!needsCombine)
            {
                // fast path: single renderer, identity transform
                mesh = validRenderers[0].mf.sharedMesh;
                materials = validRenderers[0].mr.sharedMaterials;
                shadowMode = validRenderers[0].mr.shadowCastingMode;
                motionVectorMode = validRenderers[0].mr.motionVectorGenerationMode;
                return;
            }

            // combine path: merge meshes and collect all materials
            var meshes = new Mesh[validRenderers.Count];
            var localMatrices = new Matrix4x4[validRenderers.Count];
            var allMaterials = s_extractMaterials;
            allMaterials.Clear();

            shadowMode = ShadowCastingMode.Off;
            for (int r = 0; r < validRenderers.Count; r++)
            {
                var (mr, mf) = validRenderers[r];
                meshes[r] = mf.sharedMesh;
                localMatrices[r] = root != null ? BRGHelpers.LocalMatrixRelativeTo(mr.transform, root) : mr.transform.localToWorldMatrix;

                // collect materials from each renderer in order
                var mats = mr.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                    allMaterials.Add(mats[m]);

                if (mr.shadowCastingMode > shadowMode)
                    shadowMode = mr.shadowCastingMode;

                // use first renderer's motion vector mode
                if (r == 0)
                    motionVectorMode = mr.motionVectorGenerationMode;
            }

            materials = allMaterials.ToArray();

            if (combineCache != null)
            {
                string debugName = $"{prefabName}_LOD{lodIndex}_Combined";
                mesh = combineCache.GetOrCombine(meshes, localMatrices, debugName);
            }
            else
            {
                // no cache available - create a one-off combined mesh
                Debug.LogWarning($"BRGInstancedRenderer: Mesh combining for '{prefabName}' LOD{lodIndex} without cache (mesh will leak)");
                var combines = new CombineInstance[validRenderers.Count];
                for (int r = 0; r < validRenderers.Count; r++)
                {
                    combines[r].mesh = meshes[r];
                    combines[r].transform = localMatrices[r];
                    combines[r].subMeshIndex = 0;
                }
                mesh = new Mesh();
                mesh.CombineMeshes(combines, mergeSubMeshes: false, useMatrices: true);
                mesh.name = $"{prefabName}_LOD{lodIndex}_Combined";
                mesh.RecalculateBounds();
            }
        }

        static bool IsApproxIdentity(Matrix4x4 m)
        {
            const float eps = 0.001f;
            return math.abs(m.m00 - 1f) < eps && math.abs(m.m01) < eps && math.abs(m.m02) < eps && math.abs(m.m03) < eps
                && math.abs(m.m10) < eps && math.abs(m.m11 - 1f) < eps && math.abs(m.m12) < eps && math.abs(m.m13) < eps
                && math.abs(m.m20) < eps && math.abs(m.m21) < eps && math.abs(m.m22 - 1f) < eps && math.abs(m.m23) < eps;
        }

        private void UpdatePrototypeFlag(int slot)
        {
            int protoCount = _renderSignatures.Count;
            EnsureProtoArrayCapacity(protoCount);
            EnsureProtoBreakdownStride(protoCount);

            if (_prototypeVacant != null && slot < _prototypeVacant.Length && _prototypeVacant[slot])
                return;

            if (CachePrototypeSlot(slot))
                _chunkAnimatedFlagsStale = true;
            // latch here too: chunks can be written before the first CachePrototypeBounds
            if (_prototypeImproperShadowFrustumPadding[slot] >= 0f) _anyImproperShadowFrustumCulling = true;
        }

        // 0 = no limit, > 0 = authored metres, -1 = resolve per view from the scene shadow distance
        internal const float kUseSceneShadowDistance = -1f;

        internal static float GroupMaxShadowDistance(BRGPrototypeGroup group)
        {
            if (group == null || !group.useShadowCasterDistanceCulling) return 0f;
            if (group.useSceneShadowDistance) return kUseSceneShadowDistance;
            return math.max(0f, group.maxShadowDistance);
        }

        // -1 marks an opt-out, which disables the test for every chunk the proto lands in.
        // the upper clamp is the half max: f32tof16 wraps finite overflow to a negative padding,
        // which would contract the frustum and cull on-screen casters
        internal static float ImproperShadowFrustumPadding(RenderSignature sig)
        {
            var group = sig?.prototypeGroup;
            return group != null && group.useImproperShadowFrustumCulling
                ? math.clamp(group.improperShadowFrustumPadding, 0f, 65504f) : -1f;
        }

        private void EnsureProtoArrayCapacity(int required)
        {
            if (_protoArrayCapacity >= required && _prototypeMaxShadowDistance.IsCreated)
                return;

            int newCap = math.max(8, _protoArrayCapacity);
            while (newCap < required) newCap *= 2;

            int copyCount = math.min(_protoArrayCapacity, required);
            ResizeNativeArray(ref _prototypeMaxShadowDistance, newCap, copyCount);
            ResizeNativeArray(ref _prototypeCrossfadeEnabled, newCap, copyCount);
            ResizeNativeArray(ref _prototypeAnimatedCrossfade, newCap, copyCount);
            ResizeNativeArray(ref _prototypeMaxShadowCascade, newCap, copyCount);
            ResizeNativeArray(ref _prototypeShadowMaskCache, newCap, copyCount);
            ResizeNativeArray(ref _prototypeImproperShadowFrustumPadding, newCap, copyCount);
            ResizeNativeArray(ref _protoInstanceCounts, newCap, copyCount);
            ResizeNativeArray(ref _protoInstanceCountHWM, newCap, copyCount);
            ResizeNativeArray(ref _protoFlipCounts, newCap, copyCount);
            ResizeNativeArray(ref _protoFlipCountHWM, newCap, copyCount);
            ResizeNativeArray(ref _flipFirstScratch, newCap, copyCount);
            ResizeNativeArray(ref _protoBoundsCenter, newCap, copyCount);
            ResizeNativeArray(ref _protoBoundsRadius, newCap, copyCount);
            ResizeNativeArray(ref _protoBoundsExtents, newCap, copyCount);
            ResizeNativeArray(ref _protoBoundsCylRadius, newCap, copyCount);
            ResizeNativeArray(ref _protoLodReferenceSize, newCap, copyCount);

            // zero would read as "opted in with no padding"; grown slots must stay opted out until written
            for (int i = copyCount; i < newCap; i++)
                _prototypeImproperShadowFrustumPadding[i] = -1f;

            _protoArrayCapacity = newCap;
            RefreshCachedPointers();
        }

        // per-chunk breakdown 2D array. the stride is a pow2 capacity; tail columns stay zero
        private void EnsureProtoBreakdownStride(int newStride)
        {
            if (!_chunkProtoBreakdown.IsCreated || newStride <= _protoBreakdownStride) return;

            // an in-flight sweep reads _chunkProtoBreakdown with safety checks off
            _shadowSweepHandle.Complete();

            int capStride = math.max(16, math.ceilpow2(newStride));
            int chunkCount = _maxChunks;
            var newBreakdown = new NativeArray<int>(chunkCount * capStride, Allocator.Persistent);
            int copyBytes = _protoBreakdownStride * sizeof(int);
            unsafe
            {
                byte* src = (byte*)_chunkProtoBreakdown.GetUnsafeReadOnlyPtr();
                byte* dst = (byte*)newBreakdown.GetUnsafePtr();
                for (int c = 0; c < chunkCount; c++)
                    UnsafeUtility.MemCpy(dst + c * capStride * sizeof(int),
                                         src + c * _protoBreakdownStride * sizeof(int),
                                         copyBytes);
            }
            _chunkProtoBreakdown.Dispose();
            _chunkProtoBreakdown = newBreakdown;
            _protoBreakdownStride = capStride;
        }

        #endregion

        #region Instance Tracking

        // subtract a chunk's per-prototype counts when freed
        private void SubtractProtoInstanceCounts(int chunkId)
        {
            if (!_protoInstanceCounts.IsCreated || !_chunkProtoBreakdown.IsCreated) return;

            int breakdownBase = chunkId * _protoBreakdownStride;
            int limit = math.min(_protoBreakdownStride, _protoInstanceCounts.Length);
            for (int i = 0; i < limit; i++)
            {
                _protoInstanceCounts[i] = math.max(0, _protoInstanceCounts[i] - _chunkProtoBreakdown[breakdownBase + i]);
                _chunkProtoBreakdown[breakdownBase + i] = 0;
            }
            if (_chunkHasAnimatedCrossfade.IsCreated)
            {
                if (_chunkHasAnimatedCrossfade[chunkId])
                    _animatedPoolListDirty = true;
                _chunkHasAnimatedCrossfade[chunkId] = false;
            }
            if (_chunkLayerMask.IsCreated)
                _chunkLayerMask[chunkId] = 0;

            // subtract flip counts by scanning pool slots
            if (_slotFlipped.IsCreated && _protoFlipCounts.IsCreated)
            {
                int poolBaseIdx = chunkId * _maxPoolRefsPerChunk;
                var chunk = _chunks[chunkId];
                for (int p = 0; p < chunk.poolCount; p++)
                {
                    int poolIdx = _chunkPools[poolBaseIdx + p];
                    if (poolIdx < 0) continue;
                    int slotBase = poolIdx * kPoolSize;
                    for (int s = 0; s < kPoolSize; s++)
                    {
                        int globalSlot = slotBase + s;
                        int enc = _slotProtoIndex[globalSlot];
                        if (_slotFlipped[globalSlot] && enc != -1)
                        {
                            int pi = enc <= -2 ? -(enc + 2) : enc; // decode disabled slots
                            if (pi < _protoFlipCounts.Length)
                                _protoFlipCounts[pi] = math.max(0, _protoFlipCounts[pi] - 1);
                            _slotFlipped[globalSlot] = false;
                        }
                    }
                }
            }
        }

        #endregion
    }
}
