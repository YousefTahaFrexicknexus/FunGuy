// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Profiling;
#endif

namespace BRGInstancedRenderer
{
    /// <summary>registers trees and details with the BRGInstancedRenderer. Attach to a Terrain GameObject.</summary>
    [RequireComponent(typeof(Terrain))]
#if UNITY_EDITOR
    [HelpURL(DocumentationUrl)]
#endif
    public partial class TerrainBRGRegisterer : BRGRegisterer
    {
#if UNITY_EDITOR
        public const string DocumentationUrl = "https://milk-drinker01.github.io/BRGInstancedRenderer/articles/components/brg-terrain-registerer.html";
#endif

        #region shared fields

        [Header("Settings")]
        [Tooltip("Disable Unity's built-in tree and detail rendering (sets drawTreesAndFoliage = false).")]
        [SerializeField] private bool disableBuiltInRendering = true;

        [Tooltip("Snap animated crossfade to target LOD on initialization. " +
                 "Prevents mass fade-in on scene load. Has no effect if animated crossfade is disabled on the prototypes.")]
        [SerializeField] private bool snapCrossfadeOnStart = true;

#if DEBUG
        [SerializeField] private bool enableDebugLogging = false;
#endif

        [Header("Detail Chunks")]
        [Tooltip("World-space size of detail chunks in meters. Larger chunks = fewer draw calls but coarser culling. Will be snapped to a multiple of Unity's patch size.")]
        [SerializeField] private float detailChunkSize = 32f;

        // shared references
        private Terrain _terrain;
        private TerrainData _terrainData;
        [SerializeField, HideInInspector] private Terrain _builtInRenderingOwner;
        private bool _restoreBuiltInRendering;

        #endregion

        #region cache management

#if UNITY_EDITOR
        private static TerrainData s_refreshingPrototypes;
#endif

        private static void RefreshUnityPrototypes(TerrainData terrainData)
        {
            if (terrainData == null) return;
#if UNITY_EDITOR
            var previous = s_refreshingPrototypes;
            s_refreshingPrototypes = terrainData;
            try
            {
                terrainData.RefreshPrototypes();
            }
            finally
            {
                s_refreshingPrototypes = previous;
            }
#else
            terrainData.RefreshPrototypes();
#endif
        }

        // refresh cached TerrainData property arrays
        private void RefreshTerrainDataCaches()
        {
            if (_terrain == null || _terrain.terrainData == null) return;

            var terrainData = _terrain.terrainData;

            _cachedDetailPrototypes = terrainData.detailPrototypes;
            // invalidate only: the getter allocates the whole array, and the extracted cache may never need it
            _cachedTreeInstances = null;
        }

        #endregion

        #region extracted signature cache

        // weak refs only - a purged proto's prefab and signature must stay collectible
        private struct CachedSignature
        {
            public int protoIndex;
            public WeakReference<GameObject> prefab;
            public WeakReference<RenderSignature> signature;
        }
        // tree and detail sigs for the same prefab can be byte-identical, so the key separates them explicitly
        private static readonly Dictionary<(int prefabId, int layer, bool detail), CachedSignature> s_signatureCache = new();

        // retains the live proto for (prefab, layer) and returns its canonical signature, else null.
        // a retained signature is shared - never mutate it
        private RenderSignature TryRetainCachedSignature(GameObject prefab, int layer, bool detail, out int protoIndex)
        {
            protoIndex = -1;
            var key = (BRGHelpers.IdentityHash(prefab), layer, detail);
            if (!s_signatureCache.TryGetValue(key, out var entry)) return null;

            if (entry.prefab.TryGetTarget(out var cachedPrefab) && cachedPrefab == prefab
                && entry.signature.TryGetTarget(out var sig)
                && TryRetainRenderSignature(entry.protoIndex, sig))
            {
                protoIndex = entry.protoIndex;
                return sig;
            }
            s_signatureCache.Remove(key);
            return null;
        }

        // called after a fresh registration so later terrains skip extraction
        private void CacheRegisteredSignature(GameObject prefab, int layer, bool detail, int protoIndex)
        {
            var canonical = BRGSystem?.GetPrototype(protoIndex);
            if (canonical == null) return;
            s_signatureCache[(BRGHelpers.IdentityHash(prefab), layer, detail)] = new CachedSignature
            {
                protoIndex = protoIndex,
                prefab = new WeakReference<GameObject>(prefab),
                signature = new WeakReference<RenderSignature>(canonical),
            };
        }

#if UNITY_EDITOR
        // config defaults are baked into extraction, so any config edit invalidates
        internal static void InvalidateSignatureCache() => s_signatureCache.Clear();
#endif

        #endregion

        // static set of active registerers
        private static readonly HashSet<TerrainBRGRegisterer> s_activeRegisterers = new();

        // global streaming budget, shared across all terrains per frame
        private static uint s_budgetResetFrame;
        private static int s_extractBudget;
        private static int s_unloadBudget;
        private static int s_pendingJobCount; // total in-flight jobs across all terrains

#if UNITY_EDITOR
        static readonly ProfilerMarker s_MarkerRefreshCaches = new ProfilerMarker("TerrainRegisterer.RefreshCaches");
        static readonly ProfilerMarker s_MarkerInitTrees = new ProfilerMarker("TreeRegisterer.Init");
        static readonly ProfilerMarker s_MarkerInitDetails = new ProfilerMarker("DetailRegisterer.Init");
#endif

        #region lifecycle

        protected override void OnEnable()
        {
            s_activeRegisterers.Add(this);
#if UNITY_EDITOR
            if (s_activeRegisterers.Count == 1)
                BRGTerrainDetailOverride.onAnyOverrideChanged += OnAnyDetailOverrideChanged;
#endif
            TryGetComponent(out _terrain);
            _restoreBuiltInRendering = _terrain != null && _builtInRenderingOwner == _terrain;
            SetBuiltInRenderingSuppressed(disableBuiltInRendering);
            base.OnEnable(); // triggers Initialize -> OnInitialize, or deferred in editor
        }

        private void SetBuiltInRenderingSuppressed(bool suppress)
        {
            if (_terrain == null) return;
            if (suppress)
            {
                if (_terrain.drawTreesAndFoliage)
                {
                    _restoreBuiltInRendering = true;
                    _terrain.drawTreesAndFoliage = false;
                }
            }
            else if (_restoreBuiltInRendering)
            {
                _restoreBuiltInRendering = false;
                if (gameObject.scene.isLoaded)
                    _terrain.drawTreesAndFoliage = true;
            }
            _builtInRenderingOwner = _restoreBuiltInRendering ? _terrain : null;
        }

        protected override void OnInitialize()
        {
#if UNITY_EDITOR
            s_MarkerRefreshCaches.Begin();
#endif
            RefreshTerrainDataCaches();
#if UNITY_EDITOR
            s_MarkerRefreshCaches.End();
            s_MarkerInitTrees.Begin();
#endif
            uint generation = _cacheGeneration;
            InitializeTrees();
#if UNITY_EDITOR
            s_MarkerInitTrees.End();
#endif
            if (generation != _cacheGeneration || BRGSystem == null) return;
#if UNITY_EDITOR
            s_MarkerInitDetails.Begin();
#endif
            InitializeDetails();
#if UNITY_EDITOR
            s_MarkerInitDetails.End();
#endif

            if (BRGSystem == null) return;

            if (snapCrossfadeOnStart)
                BRGSystem.RequestSnapAllViews();

#if UNITY_EDITOR
            // register for periodic updates in edit mode
            if (!Application.isPlaying)
            {
                UnityEditor.EditorApplication.update -= EditorUpdate;
                UnityEditor.EditorApplication.update += EditorUpdate;
                UnityEditor.SceneView.duringSceneGui -= OnSceneGUI;
                UnityEditor.SceneView.duringSceneGui += OnSceneGUI;
            }
#endif
        }

        protected override void OnShutdown()
        {
            // shutdown details first
            ShutdownDetails();

            ShutdownTrees();
        }

        protected override void OnDisable()
        {
            s_activeRegisterers.Remove(this);
#if UNITY_EDITOR
            if (s_activeRegisterers.Count == 0)
                BRGTerrainDetailOverride.onAnyOverrideChanged -= OnAnyDetailOverrideChanged;
            UnityEditor.EditorApplication.update -= EditorUpdate;
            UnityEditor.SceneView.duringSceneGui -= OnSceneGUI;
#endif
            base.OnDisable(); // triggers Shutdown -> OnShutdown
            SetBuiltInRenderingSuppressed(false);
        }

        #endregion

        #region combined public API

        public void Refresh()
        {
            Shutdown();
            if (isActiveAndEnabled)
                Initialize();
        }

        // trees-only refresh - avoids tearing down and rebuilding detail streaming state
        private void RefreshTrees()
        {
            if (BRGSystem == null) return;
            ShutdownTrees();
            RefreshTerrainDataCaches();
            InitializeTrees();
        }

        // returns null if trees aren't registered yet
        public InstanceLink[] GetTreeInstanceLinks()
        {
            if (!_treesRegistered) return null;
            var all = new List<InstanceLink>();
            foreach (var kvp in _treeChunkData)
            {
                var chunkLink = new ChunkLink(kvp.Key);
                int count = kvp.Value.instanceCount;
                for (int i = 0; i < count; i++)
                {
                    var link = GetInstanceLink(chunkLink, i);
                    if (link.IsValid) all.Add(link);
                }
            }
            return all.Count > 0 ? all.ToArray() : null;
        }

        protected override void OnChunkWritten(int chunkId)
        {
            if (!_treeChunkData.ContainsKey(chunkId)) return;
            OnTreeChunkWrittenInternal(chunkId);
        }

        #endregion

        #region static initialization

        // dispose static NativeCollections before domain reload to prevent leaks
        internal static void DisposeStaticNativeCollections()
        {
            if (s_targetChunkBits.IsCreated) s_targetChunkBits.Dispose();
            if (s_targetChunkList.IsCreated) s_targetChunkList.Dispose();
            if (s_syncBoundsMinMax.IsCreated) s_syncBoundsMinMax.Dispose();
            DisposeAllJobBuffers();
        }

        // clear static caches on subsystem registration
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void RuntimeStaticInitialize()
        {
#if UNITY_EDITOR
            BRGTerrainDetailOverride.onAnyOverrideChanged -= OnAnyDetailOverrideChanged;
#endif
            s_activeRegisterers.Clear();
            s_streamingRegisterers.Clear();
            s_streamingSnapshot.Clear();
            s_streamingTurnFrame = 0;
            s_streamingTurn = 0;
            s_updatingStreaming = false;
            s_deferDetailScheduling = false;
            s_budgetResetFrame = 0;
            s_extractBudget = 0;
            s_unloadBudget = 0;
            s_pendingJobCount = 0;
            s_treeRenderDistance = float.MaxValue;
            s_detailRenderDistance = float.MaxValue;
            DisposeStaticNativeCollections();
            s_chunkSortBuffer.Clear();
            s_detailLayerScratch = null;
            s_heightsScratch = null;
            s_holesScratch = null;
        }

#if UNITY_EDITOR
        private static void OnAnyDetailOverrideChanged()
        {
            foreach (var reg in s_activeRegisterers)
            {
                if (reg == null) continue;
                reg._rendererHashDirty = true;
                reg.CheckForDetailPrototypeChanges();
            }
        }
#endif

        #endregion
    }
}
