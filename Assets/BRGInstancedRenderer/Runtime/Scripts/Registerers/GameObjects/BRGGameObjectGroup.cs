// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace BRGInstancedRenderer
{
    public enum ChunkMode
    {
        /// <summary>Single chunk with tight encapsulated bounds. Best for small groups of static instances.</summary>
        [InspectorName("Static (Single Chunk)")]
        StaticSingleChunk,
        /// <summary>Tight encapsulated bounds per spatial chunk. Best for large groups of static instances.</summary>
        [InspectorName("Static (Multi Chunk)")]
        Static,
        /// <summary>Single chunk with world-sized bounds. Best for instances that move frequently.</summary>
        [InspectorName("Dynamic Global Chunk")]
        DynamicGlobalChunk,
    }

    /// <summary>walks child hierarchies and registers each MeshRenderer/LODGroup as a separate BRG instance.</summary>
    [AddComponentMenu("BRG Instanced Renderer/BRG GameObject Group")]
    [ExecuteAlways]
#if UNITY_EDITOR
    [HelpURL(DocumentationUrl)]
#endif
    public class BRGGameObjectGroup : BRGRegisterer
    {
#if UNITY_EDITOR
        public const string DocumentationUrl = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/components/brg-gameobject-group.html";
#endif

        [Serializable]
        struct CachedChunk
        {
            public InstanceData[] instances;
            public Bounds bounds;
            public int[] sourceObjectIndices; // maps each chunk instance -> index in _sourceObjects
        }

#if UNITY_EDITOR
        [SerializeField] ChunkMode _chunkMode = ChunkMode.StaticSingleChunk;
#endif
        [SerializeField, Min(10f)] float _chunkSize = 256f;
        [SerializeField, Tooltip("Max render distance per chunk (0 = no limit)")]
        float _cullDistance;
#if UNITY_EDITOR
        [SerializeField, Tooltip("When enabled, instances with different property overrides (e.g. crossfade, shadow settings) " +
            "will register as separate prototypes. When disabled, all instances of the same prefab share one prototype.")]
        bool _detectPrefabOverrides = false;
#endif
        [SerializeField] List<GameObject> _sourceObjects = new(); // individual renderer/LODGroup GOs
        [SerializeField] List<int> _sourceProtoIndices = new(); // parallel to _sourceObjects
        [SerializeField] List<GameObject> _prototypeSources = new(); // one representative GO per unique prototype
        [SerializeField, HideInInspector] CachedChunk[] _cachedChunks;
        [SerializeField] bool _converted;

        // runtime state (rebuilt on OnEnable from cached data)
        int[] _globalProtoIndices;
        readonly Dictionary<long, int> _clonePrototypes = new();
        Dictionary<int, int> _chunkIdToCachedIndex; // chunkId -> index in _cachedChunks
        ChunkLink _primaryChunk = ChunkLink.Invalid; // first allocated chunk, used for AddInstance on clones
        readonly HashSet<BRGGameObjectLink> _trackedLinks = new(); // every wired link this group owns, cleared on Shutdown
        readonly HashSet<BRGGameObjectLink> _runtimeClones = new();
        bool _primaryChunkReady;

        public bool IsConverted => _converted;
        public int ChunkCount => _cachedChunks?.Length ?? 0;
        public int PrototypeCount => _prototypeSources.Count;
        public IReadOnlyList<GameObject> PrototypeSources => _prototypeSources;
        public float ChunkSize { get => _chunkSize; set => _chunkSize = value; }

        public int GetGlobalProtoIndex(int localIndex)
        {
            if (_globalProtoIndices == null || localIndex < 0 || localIndex >= _globalProtoIndices.Length)
                return -1;
            return _globalProtoIndices[localIndex];
        }

        public int InstanceCount
        {
            get
            {
                if (_cachedChunks == null) return 0;
                int c = 0;
                foreach (var ch in _cachedChunks)
                    c += ch.instances?.Length ?? 0;
                return c;
            }
        }

        protected override void OnEnable()
        {
            if (!_converted || _cachedChunks == null || _cachedChunks.Length == 0) return;
            base.OnEnable();
        }

        protected override void OnInitialize()
        {
            if (!_converted || _cachedChunks == null || _cachedChunks.Length == 0) return;

            uint version = RegistrationVersion;

            // forceRenderingOff isn't serialized - re-apply each init
            SetSourceRenderersHidden(true);

            if (_globalProtoIndices == null || _globalProtoIndices.Length != _prototypeSources.Count)
                _globalProtoIndices = new int[_prototypeSources.Count];
            for (int i = 0; i < _prototypeSources.Count; i++)
            {
                var src = _prototypeSources[i];
                if (src == null) { _globalProtoIndices[i] = -1; continue; }

                var mf = src.GetComponentInChildren<MeshFilter>();
                if (mf == null || mf.sharedMesh == null)
                {
                    Debug.LogWarning($"BRGGameObjectGroup: Prototype source '{src.name}' has no mesh, skipping");
                    _globalProtoIndices[i] = -1;
                    continue;
                }

                _globalProtoIndices[i] = RegisterRenderSignatureFromPrefab(src);
                if (version != RegistrationVersion || BRGSystem == null) return;
            }

            CacheClonePrototypes();
            UploadCachedChunks();
            if (version != RegistrationVersion || BRGSystem == null) return;

            BRGSystem.RequestSnapAllViews();
        }

        // write GPU chunks from _cachedChunks; prototypes must already be registered
        void UploadCachedChunks()
        {
            uint version = RegistrationVersion;
            _primaryChunkReady = false;
            _chunkIdToCachedIndex = new Dictionary<int, int>(_cachedChunks.Length);

            for (int c = 0; c < _cachedChunks.Length; c++)
            {
                var cached = _cachedChunks[c];
                if (cached.instances == null || cached.instances.Length == 0) continue;

                var link = AllocChunk();
                if (!link.IsValid)
                {
                    Debug.LogWarning($"BRGGameObjectGroup: Failed to allocate chunk, {cached.instances.Length} instances dropped");
                    continue;
                }

                if (!_primaryChunk.IsValid)
                    _primaryChunk = link;

                _chunkIdToCachedIndex[link.Id] = c;

                // remap local prototype indices to global
                var instances = new NativeArray<InstanceData>(cached.instances.Length, Allocator.TempJob);
                try
                {
                    Bounds bounds = cached.bounds;
                    for (int i = 0; i < cached.instances.Length; i++)
                    {
                        var inst = cached.instances[i];
                        int localProto = inst.signatureIndex;
                        inst.signatureIndex = (localProto >= 0 && localProto < _globalProtoIndices.Length)
                            ? _globalProtoIndices[localProto] : -1;
                        instances[i] = inst;
                        if (BRGSystem.TryGetPrototypeCullBounds(inst.signatureIndex, out float3 center, out float radius))
                        {
                            float extent = (math.length(center) + radius) * math.cmax(math.abs(inst.scale));
                            bounds.Encapsulate((Vector3)(inst.position - extent));
                            bounds.Encapsulate((Vector3)(inst.position + extent));
                        }
                    }

                    WriteChunk(link, instances, bounds, _cullDistance);
                    if (version != RegistrationVersion) return;
                }
                finally
                {
                    instances.Dispose();
                }
            }
        }

        protected override void OnShutdown()
        {
            // restore source renderers unless they're being torn down with the scene (play-mode unload/quit)
            if (!Application.isPlaying || gameObject.scene.isLoaded)
                SetSourceRenderersHidden(false);
            _runtimeClones.RemoveWhere(clone => clone == null || clone.Group != this);
            foreach (var clone in _runtimeClones)
                if (!Application.isPlaying || clone.gameObject.scene.isLoaded)
                    HideSourceRenderers(clone.gameObject, false);

            foreach (var link in _trackedLinks)
                if (link != null && link.Group == this) link.InstanceLink = InstanceLink.Invalid;
            _trackedLinks.Clear();

            _globalProtoIndices = null;
            _clonePrototypes.Clear();
            _chunkIdToCachedIndex = null;
            _primaryChunk = ChunkLink.Invalid;
            _primaryChunkReady = false;
        }

        internal void RegisterClonedInstance(BRGGameObjectLink link)
        {
            if (link == null || _sourceObjects.Contains(link.gameObject)) return;
            _runtimeClones.Add(link);
            if (link.InstanceLink.IsValid) return;
            HideSourceRenderers(link.gameObject, false);
            if (!_registered || !_primaryChunk.IsValid || !_primaryChunkReady) return;

            int globalProto = ResolveCloneGlobalProto(link.gameObject);
            if (globalProto < 0)
            {
                Debug.LogWarning($"BRGGameObjectGroup: cloned instance '{link.gameObject.name}' did not match any registered prototype, skipping");
                return;
            }

            var t = link.transform;
            var instanceData = new InstanceData
            {
                position = t.position,
                rotation = t.rotation,
                scale = t.lossyScale,
                signatureIndex = globalProto
            };

            var instanceLink = AddInstance(_primaryChunk, instanceData);
            if (instanceLink.IsValid)
            {
                link.InstanceLink = instanceLink;
                link.Group = this;
                link.GlobalProtoIndex = globalProto; // refresh stale serialized value to current session
                _trackedLinks.Add(link);
                HideSourceRenderers(link.gameObject, true);
                if (!link.ShouldRender) Registration.SetEnabledUnsafe(instanceLink, false);
#if UNITY_EDITOR
                BRGSystem.SetEntityId(instanceLink.GlobalBRGSlotIndex,
                    GetPickingId(link.gameObject),
                    globalProto, link.transform);
#endif
            }
        }

        internal bool UntrackInstanceLink(BRGGameObjectLink link)
        {
            _trackedLinks.Remove(link);
            bool runtimeClone = _runtimeClones.Remove(link);
            if (runtimeClone && link.gameObject.scene.isLoaded)
                HideSourceRenderers(link.gameObject, false);
            return runtimeClone;
        }

        static readonly List<Mesh> s_hashMeshes = new();
        static readonly List<Matrix4x4> s_hashMatrices = new();
        static readonly List<Material> s_hashMaterials = new();

        internal static long ComputeSourceDataHash(GameObject go)
        {
            try
            {
                var h = new Hash64();
                h.Add(go.layer);

                if (go.TryGetComponent<LODGroup>(out var lodGroup))
                {
                    h.Add(lodGroup.fadeMode);
                    h.Add(lodGroup.animateCrossFading);
                    h.Add(lodGroup.size);
                    var root = lodGroup.transform;
                    var lods = lodGroup.GetLODs();
                    for (int i = 0; i < lods.Length; i++)
                    {
                        h.Add(lods[i].screenRelativeTransitionHeight);
                        h.Add(lods[i].fadeTransitionWidth);
                        if (lods[i].renderers == null) continue;

                        s_hashMeshes.Clear();
                        s_hashMatrices.Clear();
                        s_hashMaterials.Clear();
                        foreach (var r in lods[i].renderers)
                        {
                            if (r is not MeshRenderer mr) continue;
                            if (!mr.enabled) continue;
                            if (!mr.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null) continue;
                            s_hashMeshes.Add(mf.sharedMesh);
                            s_hashMatrices.Add(BRGHelpers.LocalMatrixRelativeTo(mr.transform, root));
                            h.Add(mr.shadowCastingMode);
                            h.Add(mr.motionVectorGenerationMode);
                            h.Add(mr.renderingLayerMask);
                            foreach (var mat in mr.sharedMaterials)
                                s_hashMaterials.Add(mat);
                        }
                        h.Add(MeshCombineCache.ComputeKey(s_hashMeshes, s_hashMatrices));
                        foreach (var mat in s_hashMaterials)
                            h.Add(mat != null ? BRGHelpers.IdentityHash(mat) : 0);
                    }
                }
                else
                {
                    MeshRenderer mr = null;
                    foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                        if (r.enabled) { mr = r; break; }
                    var mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
                    h.Add(mf?.sharedMesh != null ? BRGHelpers.IdentityHash(mf.sharedMesh) : 0);
                    if (mr != null)
                    {
                        h.Add(mr.shadowCastingMode);
                        h.Add(mr.motionVectorGenerationMode);
                        h.Add(mr.renderingLayerMask);
                        foreach (var mat in mr.sharedMaterials)
                            h.Add(mat != null ? BRGHelpers.IdentityHash(mat) : 0);
#if UNITY_6000_2_OR_NEWER
                        if (mf?.sharedMesh != null && mf.sharedMesh.lodCount > 1
                            && mr.TryGetComponent<BRGMeshLodData>(out var meshLod))
                        {
                            h.Add(meshLod.meshLodNumLevels);
                            h.Add(meshLod.meshLodFadeMode);
                            if (meshLod.meshLodIndices != null)
                                foreach (int index in meshLod.meshLodIndices) h.Add(index);
                            if (meshLod.meshLodScreenSizes != null)
                                foreach (float size in meshLod.meshLodScreenSizes) h.Add(size);
                            if (meshLod.meshLodFadeWidths != null)
                                foreach (float width in meshLod.meshLodFadeWidths) h.Add(width);
                        }
#endif
                    }
                }

                if (go.TryGetComponent<BRGPrototypeExtraData>(out var extra) && extra.enabled)
                {
                    h.Add(extra.forceDisableShadows);
                    h.Add(extra.maxShadowCascade);
                    h.Add(extra.minShadowLOD);
                    h.Add(extra.overrideMaxShadowCrossfadeCascade);
                    h.Add(extra.maxShadowCrossfadeCascade);
                    h.Add(extra.enableDistanceDensity);
                    h.Add(extra.distanceDensityMode);
                    h.Add(extra.densityStartScreenSize);
                    h.Add(extra.densityStartDistance);
                    h.Add(extra.densityEndDistance);
                    h.Add(extra.densityMinFraction);
                    h.Add(extra.densityFadeWidth);
                    h.Add(extra.overrideLodFadeDuration);
                    h.Add(extra.lodFadeDuration);
                    h.Add(extra.prototypeGroup != null ? BRGHelpers.IdentityHash(extra.prototypeGroup) : 0);
                    h.Add(extra.minScreenSize);
                    h.Add(extra.minScreenSizeFadeMode);
                    h.Add(extra.minScreenSizeFadeWidth);
                }

                return h.ToHashCode();
            }
            finally
            {
                s_hashMeshes.Clear();
                s_hashMatrices.Clear();
                s_hashMaterials.Clear();
            }
        }

        void CacheClonePrototypes()
        {
            _clonePrototypes.Clear();
            for (int i = 0; i < _prototypeSources.Count; i++)
            {
                var source = _prototypeSources[i];
                if (source != null && _globalProtoIndices[i] >= 0)
                    _clonePrototypes[ComputeSourceDataHash(source)] = _globalProtoIndices[i];
            }
            for (int i = 0; i < _sourceObjects.Count; i++)
            {
                var source = _sourceObjects[i];
                int localProto = i < _sourceProtoIndices.Count ? _sourceProtoIndices[i] : -1;
                if (source == null || localProto < 0 || localProto >= _globalProtoIndices.Length) continue;
                if (_globalProtoIndices[localProto] >= 0)
                    _clonePrototypes[ComputeSourceDataHash(source)] = _globalProtoIndices[localProto];
            }
        }

        int ResolveCloneGlobalProto(GameObject clone)
        {
            if (clone == null) return -1;
            return _clonePrototypes.TryGetValue(ComputeSourceDataHash(clone), out int globalProto)
                ? globalProto : -1;
        }

        protected override void OnChunkWritten(int chunkId)
        {
            if (_chunkIdToCachedIndex == null || !_chunkIdToCachedIndex.TryGetValue(chunkId, out int cachedIdx))
                return;

            var chunkLink = new ChunkLink(chunkId);
            var sourceIndices = _cachedChunks[cachedIdx].sourceObjectIndices;
            if (sourceIndices == null) return;

            for (int i = 0; i < sourceIndices.Length; i++)
            {
                int srcIdx = sourceIndices[i];
                if (srcIdx < 0 || srcIdx >= _sourceObjects.Count) continue;

                var go = _sourceObjects[srcIdx];
                if (go == null)
                {
                    // dead source on a build re-upload: disable the re-written ghost slot
                    var deadLink = GetInstanceLink(chunkLink, i);
                    if (deadLink.IsValid)
                        Registration.SetEnabledUnsafe(deadLink, false);
                    continue;
                }

                if (go.TryGetComponent<BRGGameObjectLink>(out var goLink))
                {
                    var link = GetInstanceLink(chunkLink, i);
                    goLink.InstanceLink = link;

                    int srcProtoIdx = (srcIdx < _sourceProtoIndices.Count) ? _sourceProtoIndices[srcIdx] : -1;
                    goLink.GlobalProtoIndex = (srcProtoIdx >= 0 && srcProtoIdx < _globalProtoIndices.Length)
                        ? _globalProtoIndices[srcProtoIdx] : -1;

                    if (!link.IsValid) continue;

                    _trackedLinks.Add(goLink);

                    if (!goLink.ShouldRender)
                        Registration.SetEnabledUnsafe(link, false);

#if UNITY_EDITOR
                    BRGSystem.SetEntityId(link.GlobalBRGSlotIndex,
                        GetPickingId(go),
                        goLink.GlobalProtoIndex, go.transform);
#endif
                }
            }

            if (chunkId == _primaryChunk.Id)
            {
                _primaryChunkReady = true;
                _runtimeClones.RemoveWhere(clone => clone == null || clone.Group != this);
                foreach (var clone in _runtimeClones)
                    RegisterClonedInstance(clone);
            }
        }

        // forceRenderingOff isn't serialized (no m_Enabled prefab override) so it's re-applied each Initialize
        void SetSourceRenderersHidden(bool hidden)
        {
            foreach (var go in _sourceObjects)
            {
                if (go == null) continue;
                HideSourceRenderers(go, hidden);
            }
        }

        void HideSourceRenderers(GameObject go, bool hidden)
        {
            if (go.TryGetComponent<LODGroup>(out var lodGroup))
            {
                // forceRenderingOff hides the renderers; disable the LODGroup itself only at runtime to skip
                // its per-frame LOD work. play/build changes aren't serialized, so no prefab override is written.
                if (!hidden) lodGroup.enabled = true; // restore + clear any legacy enabled=false override
                else if (Application.isPlaying) lodGroup.enabled = false;
                var lods = lodGroup.GetLODs();
                foreach (var lod in lods)
                {
                    if (lod.renderers == null) continue;
                    foreach (var r in lod.renderers)
                        if (r != null) HideRenderer(r, hidden);
                }
                return;
            }

            if (go.TryGetComponent<MeshRenderer>(out var mr))
                HideRenderer(mr, hidden);
        }

        static void HideRenderer(Renderer r, bool hidden)
        {
            r.forceRenderingOff = hidden;
            if (!hidden) r.enabled = true; // restore + clear any legacy enabled=false override
        }

        internal void NotifyInstanceDestroyed(BRGGameObjectLink link)
        {
            if (!_converted) return;

            // shifting _sourceObjects only makes sense paired with the BuildCache rebuild below
#if UNITY_EDITOR
            var go = link.gameObject;
            int idx = _sourceObjects.IndexOf(go);
            if (idx >= 0)
            {
                _sourceObjects.RemoveAt(idx);
                _sourceProtoIndices.RemoveAt(idx);
                // invalidate cached index map
                _chunkIdToCachedIndex?.Clear();
            }

            // schedule rebuild - multiple destroys in same frame coalesce into one
            if (!_pendingRebuild)
            {
                _pendingRebuild = true;
                EditorApplication.delayCall += () =>
                {
                    _pendingRebuild = false;
                    if (this == null || !_converted) return;

                    if (_sourceObjects.Count == 0)
                    {
                        Shutdown();
                        _cachedChunks = null;
                        _converted = false;
                        EditorUtility.SetDirty(this);
                        return;
                    }

                    Shutdown();
                    BuildCache();
                    EditorUtility.SetDirty(this);
                    if (isActiveAndEnabled) Initialize();
                };
            }
#endif
        }

#if UNITY_EDITOR
        // called by BRGGameObjectLink when mesh/material changes in editor
        internal void NotifySourceChanged()
        {
            if (!_converted) return;
            RebuildPrototypes();
        }

        // called by BRGGameObjectLink when a clone is created in editor
        bool _pendingCloneRebuild;

        internal void NotifyCloneCreated(BRGGameObjectLink link)
        {
            if (!_converted) return;

            var go = link.gameObject;
            if (_sourceObjects.Contains(go)) return;

            _sourceObjects.Add(go);
            _sourceProtoIndices.Add(0); // placeholder, RebuildPrototypes fixes it
            link.Group = this;

            if (!_pendingCloneRebuild)
            {
                _pendingCloneRebuild = true;
                EditorApplication.delayCall += () =>
                {
                    _pendingCloneRebuild = false;
                    if (this == null || !_converted) return;
                    RebuildPrototypes();
                };
            }
        }

        // rebuild prototype dedup from current source objects (picks up mesh/material changes)
        void RebuildPrototypes()
        {
            Shutdown();
            CleanNullSourceObjects();

            bool changed = false;
            int oldProtoCount = _prototypeSources.Count;
            _prototypeSources.Clear();
            var keyToLocalIndex = new Dictionary<long, int>();

            for (int i = 0; i < _sourceObjects.Count; i++)
            {
                var go = _sourceObjects[i];
                var key = ComputeSourceSignatureKey(go);
                if (!keyToLocalIndex.TryGetValue(key, out int localIndex))
                {
                    localIndex = _prototypeSources.Count;
                    _prototypeSources.Add(_detectPrefabOverrides ? go : (GetPrefabSource(go) ?? go));
                    keyToLocalIndex[key] = localIndex;
                }
                if (_sourceProtoIndices[i] != localIndex)
                {
                    _sourceProtoIndices[i] = localIndex;
                    changed = true;
                }
            }

            if (_prototypeSources.Count != oldProtoCount)
                changed = true;

            BuildCache();
            if (changed) EditorUtility.SetDirty(this);
            if (isActiveAndEnabled) Initialize();
        }
#endif

        // chunk gizmos handled by base class

        #region editor-only: conversion, cache building, revert

#if UNITY_EDITOR
        float _prevChunkSize;
        float _prevCullDistance;
        ChunkMode _prevChunkMode;
        bool _prevDetectPrefabOverrides;
        bool _prevFieldsInitialized;
        bool _pendingRebuild;
        bool _rebuildNeedsProtos; // pending rebuild changed the prototype set (overrides toggle)
        double _rebuildTime;
        bool _pendingReregister;

        void OnValidate()
        {
            if (!_prevFieldsInitialized)
            {
                _prevChunkSize = _chunkSize;
                _prevCullDistance = _cullDistance;
                _prevChunkMode = _chunkMode;
                _prevDetectPrefabOverrides = _detectPrefabOverrides;
                _prevFieldsInitialized = true;
            }

            if (!_converted)
            {
                _prevChunkSize = _chunkSize;
                _prevCullDistance = _cullDistance;
                _prevChunkMode = _chunkMode;
                _prevDetectPrefabOverrides = _detectPrefabOverrides;
                return;
            }

            bool chunkModeChanged = _chunkMode != _prevChunkMode;
            bool chunkSizeChanged = _prevChunkSize > 0 && !BRGBurstHelpers.Approximately(_chunkSize, _prevChunkSize);
            bool cullDistChanged = !BRGBurstHelpers.Approximately(_cullDistance, _prevCullDistance);
            bool overridesChanged = _detectPrefabOverrides != _prevDetectPrefabOverrides;

            _prevChunkSize = _chunkSize;
            _prevCullDistance = _cullDistance;
            _prevChunkMode = _chunkMode;
            _prevDetectPrefabOverrides = _detectPrefabOverrides;

            if (chunkModeChanged || chunkSizeChanged || overridesChanged)
            {
                // only an overrides change alters the prototype set; size/mode just regroup
                if (overridesChanged) _rebuildNeedsProtos = true;
                _rebuildTime = EditorApplication.timeSinceStartup + 0.3;
                if (!_pendingRebuild)
                {
                    _pendingRebuild = true;
                    EditorApplication.update += DebouncedRebuild;
                }
            }
            else if (cullDistChanged && _registered && !_pendingReregister)
            {
                _pendingReregister = true;
                EditorApplication.delayCall += () =>
                {
                    _pendingReregister = false;
                    if (this == null || !_converted) return;
                    Shutdown();
                    if (isActiveAndEnabled) Initialize();
                };
            }
        }

        void DebouncedRebuild()
        {
            if (EditorApplication.timeSinceStartup < _rebuildTime) return;
            EditorApplication.update -= DebouncedRebuild;
            _pendingRebuild = false;
            bool needsProtos = _rebuildNeedsProtos;
            _rebuildNeedsProtos = false;
            if (this == null || !_converted) return;

            if (needsProtos)
            {
                CleanNullSourceObjects();
                if (_sourceObjects.Count > 0)
                {
                    RebuildPrototypes();
                    return;
                }
            }

            // fast path: size/mode changed but prototypes didn't - re-chunk without the full rebuild
            if (!needsProtos && _registered && _sourceObjects.Count > 0
                && _globalProtoIndices != null && _globalProtoIndices.Length == _prototypeSources.Count)
            {
                RechunkInPlace();
                EditorUtility.SetDirty(this);
                return;
            }

            Shutdown();
            BuildCache();
            if (_sourceObjects.Count == 0)
            {
                _cachedChunks = null;
                _converted = false;
                EditorUtility.SetDirty(this);
                return;
            }
            EditorUtility.SetDirty(this);
            if (isActiveAndEnabled) Initialize();
        }

        // regroup + re-upload chunks without re-registering prototypes (skips the mesh re-combine)
        void RechunkInPlace()
        {
            // detach links and release chunks; prototypes stay registered
            foreach (var link in _trackedLinks)
                if (link != null) link.InstanceLink = InstanceLink.Invalid;
            _trackedLinks.Clear();

            if (_chunkIdToCachedIndex != null)
            {
                foreach (var chunkId in _chunkIdToCachedIndex.Keys)
                    ReleaseChunk(new ChunkLink(chunkId));
            }
            _primaryChunk = ChunkLink.Invalid;

            BuildCache();
            UploadCachedChunks(); // reassigns _chunkIdToCachedIndex

            BRGSystem.RequestSnapAllViews();
        }

        public void ConvertChildren()
        {
            if (_converted) return;

            _sourceObjects.Clear();
            _sourceProtoIndices.Clear();
            _prototypeSources.Clear();

            var keyToLocalIndex = new Dictionary<long, int>();

            foreach (Transform child in transform)
                CollectFromHierarchy(child.gameObject, keyToLocalIndex);

            if (_sourceObjects.Count == 0)
            {
                Debug.LogWarning("BRGGameObjectGroup: No valid renderers found among children");
                return;
            }

            SetSourceRenderersHidden(true);
            AddInstanceLinks();
            BuildCache();
            _converted = true;
            EditorUtility.SetDirty(this);

            if (isActiveAndEnabled) Initialize();
        }

        public void ConvertObjects(GameObject[] objects)
        {
            if (_converted) return;

            _sourceObjects.Clear();
            _sourceProtoIndices.Clear();
            _prototypeSources.Clear();

            var keyToLocalIndex = new Dictionary<long, int>();

            foreach (var go in objects)
            {
                if (go != null) CollectFromHierarchy(go, keyToLocalIndex);
            }

            if (_sourceObjects.Count == 0)
            {
                Debug.LogWarning("BRGGameObjectGroup: No valid renderers found");
                return;
            }

            SetSourceRenderersHidden(true);
            AddInstanceLinks();
            BuildCache();
            _converted = true;
            EditorUtility.SetDirty(this);

            if (isActiveAndEnabled) Initialize();
        }

        public void RevertToGameObjects()
        {
            Shutdown();
            SetSourceRenderersHidden(false);
            RemoveInstanceLinks();
            _sourceObjects.Clear();
            _sourceProtoIndices.Clear();
            _prototypeSources.Clear();
            _cachedChunks = null;
            _converted = false;
            EditorUtility.SetDirty(this);
        }

        public void Refresh()
        {
            if (!_converted) return;
            CleanNullSourceObjects();
            Shutdown();
            BuildCache();
            EditorUtility.SetDirty(this);
            if (isActiveAndEnabled) Initialize();
        }

        public void RegisterNewChildren()
        {
            if (!_converted) return;

            var existingSet = new HashSet<GameObject>(_sourceObjects);

            // rebuild dedup map from current prototype list
            var keyToLocalIndex = new Dictionary<long, int>();
            for (int i = 0; i < _prototypeSources.Count; i++)
            {
                var proto = _prototypeSources[i];
                if (proto == null) continue;
                keyToLocalIndex[ComputeSourceSignatureKey(proto)] = i;
            }

            int prevCount = _sourceObjects.Count;
            foreach (Transform child in transform)
                CollectFromHierarchy(child.gameObject, keyToLocalIndex, existingSet);

            int addedCount = _sourceObjects.Count - prevCount;
            if (addedCount == 0)
            {
                Debug.Log("BRGGameObjectGroup: No new renderers found to register.");
                return;
            }

            // hide renderers and add links for new sources
            for (int i = prevCount; i < _sourceObjects.Count; i++)
            {
                var go = _sourceObjects[i];
                if (go == null) continue;

                HideSourceRenderers(go, true);

                if (!go.TryGetComponent<BRGGameObjectLink>(out var link))
                    link = go.AddComponent<BRGGameObjectLink>();
                link.Group = this;
            }

            Shutdown();
            BuildCache();
            EditorUtility.SetDirty(this);
            if (isActiveAndEnabled) Initialize();

            Debug.Log($"BRGGameObjectGroup: Registered {addedCount} new renderers ({_sourceObjects.Count} total).");
        }

        // walk a root GO's hierarchy and register each LODGroup and standalone renderer as a source
        void CollectFromHierarchy(GameObject root, Dictionary<long, int> keyToLocalIndex,
            HashSet<GameObject> existingSourceObjects = null)
        {
            var existingGroup = root.GetComponentInChildren<BRGGameObjectGroup>();
            if (existingGroup != null && existingGroup != this) return;

            var lodGroups = root.GetComponentsInChildren<LODGroup>();

            // build exclusion set of renderers claimed by any LODGroup
            var excludedRenderers = new HashSet<MeshRenderer>();
            foreach (var lg in lodGroups)
            {
                var lods = lg.GetLODs();
                foreach (var lod in lods)
                    if (lod.renderers != null)
                        foreach (var r in lod.renderers)
                            if (r is MeshRenderer mr)
                                excludedRenderers.Add(mr);
            }

            // track GOs added this call to prevent duplicates (e.g. LODGroup GO also has a standalone renderer)
            var addedGOs = new HashSet<GameObject>();

            // register each LODGroup
            foreach (var lg in lodGroups)
            {
                var go = lg.gameObject;
                if (existingSourceObjects != null && existingSourceObjects.Contains(go)) continue;
                if (!addedGOs.Add(go)) continue;

                var key = ComputeSourceSignatureKey(go);
                if (!keyToLocalIndex.TryGetValue(key, out int localIndex))
                {
                    localIndex = _prototypeSources.Count;
                    _prototypeSources.Add(_detectPrefabOverrides ? go : (GetPrefabSource(go) ?? go));
                    keyToLocalIndex[key] = localIndex;
                }
                _sourceObjects.Add(go);
                _sourceProtoIndices.Add(localIndex);
            }

            // register standalone renderers
            var renderers = root.GetComponentsInChildren<MeshRenderer>();
            foreach (var mr in renderers)
            {
                if (!mr.enabled) continue;
                if (excludedRenderers.Contains(mr)) continue;

                if (!mr.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null) continue;

                var go = mr.gameObject;
                if (existingSourceObjects != null && existingSourceObjects.Contains(go)) continue;
                if (!addedGOs.Add(go)) continue;

                var key = ComputeSourceSignatureKey(go);
                if (!keyToLocalIndex.TryGetValue(key, out int localIndex))
                {
                    localIndex = _prototypeSources.Count;
                    _prototypeSources.Add(_detectPrefabOverrides ? go : (GetPrefabSource(go) ?? go));
                    keyToLocalIndex[key] = localIndex;
                }
                _sourceObjects.Add(go);
                _sourceProtoIndices.Add(localIndex);
            }
        }

        // picking ID for scene view selection
#if UNITY_6000_2_OR_NEWER
        static EntityId GetPickingId(GameObject go)
        {
            return go.TryGetComponent<MeshRenderer>(out var mr) ? mr.GetEntityId() : go.GetEntityId();
        }
#else
        static int GetPickingId(GameObject go)
        {
            return go.TryGetComponent<MeshRenderer>(out var mr) ? mr.GetInstanceID() : go.GetInstanceID();
        }
#endif

        long ComputeSourceSignatureKey(GameObject go)
        {
            if (go == null) return 0;
            if (!_detectPrefabOverrides)
            {
                var prefab = GetPrefabSource(go) ?? go;
                return BRGHelpers.IdentityHash(prefab);
            }
            return ComputeSourceDataHash(go);
        }

        static GameObject GetPrefabSource(GameObject go)
            => PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);

        void AddInstanceLinks()
        {
            foreach (var go in _sourceObjects)
            {
                if (go == null) continue;
                if (!go.TryGetComponent<BRGGameObjectLink>(out var link))
                    link = go.AddComponent<BRGGameObjectLink>();
                link.Group = this;
            }
        }

        void RemoveInstanceLinks()
        {
            foreach (var go in _sourceObjects)
            {
                if (go == null) continue;
                if (go.TryGetComponent<BRGGameObjectLink>(out var link))
                {
                    link.Group = null; // prevent OnDestroy callback from modifying _sourceObjects
                    DestroyImmediate(link);
                }
            }
        }

        void CleanNullSourceObjects()
        {
            for (int i = _sourceObjects.Count - 1; i >= 0; i--)
            {
                if (_sourceObjects[i] == null)
                {
                    _sourceObjects.RemoveAt(i);
                    _sourceProtoIndices.RemoveAt(i);
                }
            }

            // if a prototype source was deleted, promote another source with the same local index
            for (int p = 0; p < _prototypeSources.Count; p++)
            {
                if (_prototypeSources[p] != null) continue;
                for (int i = 0; i < _sourceObjects.Count; i++)
                {
                    if (_sourceProtoIndices[i] == p)
                    {
                        _prototypeSources[p] = _sourceObjects[i];
                        break;
                    }
                }
            }
        }

        void BuildCache()
        {
            CleanNullSourceObjects();

            var allInstances = new List<InstanceData>(_sourceObjects.Count);

            for (int i = 0; i < _sourceObjects.Count; i++)
            {
                var go = _sourceObjects[i];
                if (go == null) continue;

                var t = go.transform;
                allInstances.Add(new InstanceData
                {
                    position = t.position,
                    rotation = t.rotation,
                    scale = t.lossyScale,
                    signatureIndex = _sourceProtoIndices[i]
                });
            }

            if (allInstances.Count == 0)
            {
                _cachedChunks = Array.Empty<CachedChunk>();
                return;
            }

            var protoExtents = ComputePerPrototypeExtent();
            var cfg = BRGInstancedRendererConfig.Instance;
            int maxPerChunk = cfg != null ? cfg.maxPoolRefsPerChunk * BRGRenderer.kPoolSize : MaxInstancesPerChunk;
            var chunks = new List<CachedChunk>();

            switch (_chunkMode)
            {
                case ChunkMode.StaticSingleChunk:
                {
                    var allIndices = new List<int>(allInstances.Count);
                    for (int i = 0; i < allInstances.Count; i++)
                        allIndices.Add(i);
                    BuildChunksFromIndices(allInstances, allIndices, 0, allIndices.Count,
                        protoExtents, maxPerChunk, chunks, globalBounds: false);
                    break;
                }

                case ChunkMode.DynamicGlobalChunk:
                {
                    var allIndices = new List<int>(allInstances.Count);
                    for (int i = 0; i < allInstances.Count; i++)
                        allIndices.Add(i);
                    BuildChunksFromIndices(allInstances, allIndices, 0, allIndices.Count,
                        protoExtents, maxPerChunk, chunks, globalBounds: true);
                    break;
                }

                case ChunkMode.Static:
                {
                    var chunkGroups = new Dictionary<int2, List<int>>();
                    for (int i = 0; i < allInstances.Count; i++)
                    {
                        var pos = allInstances[i].position;
                        int2 gridCoord = new int2(
                            (int)math.floor(pos.x / _chunkSize),
                            (int)math.floor(pos.z / _chunkSize)
                        );

                        if (!chunkGroups.TryGetValue(gridCoord, out var list))
                        {
                            list = new List<int>();
                            chunkGroups[gridCoord] = list;
                        }
                        list.Add(i);
                    }

                    foreach (var kvp in chunkGroups)
                    {
                        BuildChunksFromIndices(allInstances, kvp.Value, 0, kvp.Value.Count,
                            protoExtents, maxPerChunk, chunks, globalBounds: false);
                    }
                    break;
                }

            }

            _cachedChunks = chunks.ToArray();
        }

        void BuildChunksFromIndices(List<InstanceData> allInstances, List<int> indices,
            int start, int total, float[] protoExtents, int maxPerChunk,
            List<CachedChunk> chunks, bool globalBounds)
        {
            int offset = start;
            int end = start + total;

            while (offset < end)
            {
                int count = math.min(end - offset, maxPerChunk);
                var chunkInstances = new InstanceData[count];
                var chunkSourceIndices = new int[count];

                Vector3 bMin = Vector3.positiveInfinity;
                Vector3 bMax = Vector3.negativeInfinity;

                for (int i = 0; i < count; i++)
                {
                    int srcIdx = indices[offset + i];
                    chunkInstances[i] = allInstances[srcIdx];
                    chunkSourceIndices[i] = srcIdx;
                    var inst = chunkInstances[i];
                    Vector3 pos = (Vector3)inst.position;

                    float protoExtent = (inst.signatureIndex >= 0 && inst.signatureIndex < protoExtents.Length)
                        ? protoExtents[inst.signatureIndex] : 1f;
                    float maxScale = math.cmax(math.abs(inst.scale));
                    float expand = protoExtent * maxScale;

                    bMin = Vector3.Min(bMin, pos - Vector3.one * expand);
                    bMax = Vector3.Max(bMax, pos + Vector3.one * expand);
                }

                Bounds bounds;
                if (globalBounds)
                {
                    Vector3 center = (bMin + bMax) * 0.5f;
                    bounds = new Bounds(center, Vector3.one * 100000f);
                }
                else
                {
                    bounds = new Bounds((bMin + bMax) * 0.5f, bMax - bMin);
                }

                chunks.Add(new CachedChunk
                {
                    instances = chunkInstances,
                    bounds = bounds,
                    sourceObjectIndices = chunkSourceIndices
                });

                offset += count;
            }
        }

        float[] ComputePerPrototypeExtent()
        {
            var extents = new float[_prototypeSources.Count];

            for (int i = 0; i < _prototypeSources.Count; i++)
            {
                var proto = _prototypeSources[i];
                if (proto == null) { extents[i] = 1f; continue; }

                if (proto.TryGetComponent<LODGroup>(out var lodGroup))
                {
                    extents[i] = math.max(lodGroup.size * 0.5f, 1f);
                    continue;
                }

                if (proto.TryGetComponent<MeshFilter>(out var meshFilter) && meshFilter.sharedMesh != null)
                {
                    var meshBounds = meshFilter.sharedMesh.bounds;
                    extents[i] = math.max(math.cmax((float3)meshBounds.extents), 1f);
                }
                else
                {
                    extents[i] = 1f;
                }
            }

            return extents;
        }
#endif

        #endregion
    }
}
