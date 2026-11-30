// Copyright (c) 2026 Milk_Drinker01. All rights reserved.
// Editor-only partial: OnValidate, settings hash, editor update loop, undo/redo.

#if UNITY_EDITOR
using UnityEngine;

namespace BRGInstancedRenderer
{
    public partial class TerrainBRGRegisterer
    {
        #region OnValidate

        // cached previous values for change detection
        private int _prevSettingsHash = int.MinValue;
        private bool _refreshScheduled;

        private int ComputeSettingsHash()
        {
            var h = new System.HashCode();
            h.Add(treeChunkSize);
            h.Add(detailChunkSize);
            h.Add(useUnityTransforms);
            h.Add(useStreaming);
            h.Add(snapCrossfadeOnStart);
            h.Add(debugSkipBRGUpload);
            h.Add(extractedTerrainData != null ? BRGHelpers.IdentityHash(extractedTerrainData) : 0);
            var config = BRGInstancedRendererConfig.Instance;
            if (config != null)
            {
                h.Add(config.terrainMaxUploadsPerFrame);
                h.Add(config.terrainMaxUnloadsPerFrame);
                h.Add(config.terrainMaxConcurrentJobs);
            }
            return h.ToHashCode();
        }

        private void OnValidate()
        {
            if (treeChunkSize < 1f) treeChunkSize = 1f;

            SetBuiltInRenderingSuppressed(disableBuiltInRendering && isActiveAndEnabled);

            // don't refresh if not initialized yet
            if (!_registered) return;

            // check if any setting that affects registration changed
            int currentHash = ComputeSettingsHash();
            if (currentHash != _prevSettingsHash && _prevSettingsHash != int.MinValue)
            {
                _prevSettingsHash = currentHash;

                // batch changes with delayCall (OnValidate fires per-field)
                if (!_refreshScheduled)
                {
                    _refreshScheduled = true;
                    UnityEditor.EditorApplication.delayCall += () =>
                    {
                        _refreshScheduled = false;
                        if (this != null && enabled)
                        {
#if DEBUG
                            if (enableDebugLogging)
                                Debug.Log("TerrainBRGRegisterer: Settings changed, refreshing...");
#endif
                            Refresh();
                        }
                    };
                }
            }
            else
            {
                _prevSettingsHash = currentHash;
            }
        }

        #endregion

        #region OnTerrainChanged

        private TerrainChangedFlags _pendingTerrainFlags;

        // called by Unity when terrain data changes - just accumulates flags,
        // processed once per editor frame in EditorUpdate
        private void OnTerrainChanged(TerrainChangedFlags flags)
        {
            if (!_registered) return;
            // native refresh sends a synchronous flush to every terrain sharing this data
            if (s_refreshingPrototypes != null && _terrain != null && _terrain.terrainData == s_refreshingPrototypes)
                flags &= ~TerrainChangedFlags.FlushEverythingImmediately;
            _pendingTerrainFlags |= flags;
        }

        private void ProcessPendingTerrainChanges()
        {
            if (this == null || !enabled || !_registered) return;

            var flags = _pendingTerrainFlags;
            _pendingTerrainFlags = 0;

            if ((flags & TerrainChangedFlags.FlushEverythingImmediately) != 0)
            {
                InvalidateExtractedEditorCache();
                Refresh();
                return;
            }

            if ((flags & TerrainChangedFlags.TreeInstances) != 0)
                CheckForTreeChanges();

            if ((flags & TerrainChangedFlags.RemoveDirtyDetailsImmediately) != 0)
            {
                CheckForDetailPrototypeChanges();

                // while painting, the custom painting path handles detail layer changes
                // while NOT painting, scan all loaded patches (catches procedural tools, scripts, etc.)
                bool isActuallyPainting = _wasPainting
                    && UnityEditor.Selection.activeGameObject == _terrain.gameObject;
                if (!isActuallyPainting)
                    ScanAllLoadedPatches();
            }

            // heightmap/holes edits invalidate cached NativeArrays used by detail extraction
            if ((flags & TerrainChangedFlags.Heightmap) != 0 && _detailsInitialized)
            {
                // invalidate after the refresh: its readback wait can refill the cache with pre-edit bytes
                RefreshCachedHeightmap();
                InvalidateExtractedEditorCache();
                ForceReloadAllLoadedChunks();
            }

            if ((flags & TerrainChangedFlags.Holes) != 0 && _detailsInitialized)
            {
                RefreshCachedHoles();
                InvalidateExtractedEditorCache();
                ForceReloadAllLoadedChunks();
            }
        }

        #endregion

        #region Editor Update Loop

        private bool _detailPrototypeAssetsDirty;

        internal static void NotifyDetailPrototypeAssetsChanged()
        {
            foreach (var registerer in s_activeRegisterers)
            {
                if (registerer == null) continue;
                registerer._rendererHashDirty = true;
                registerer._detailPrototypeAssetsDirty = true;
            }
        }

        private void EditorUpdate()
        {
            if (this == null || !enabled)
            {
                UnityEditor.EditorApplication.update -= EditorUpdate;
                return;
            }

            if (BRGSystem != null && BRGInstancedRendererConfig.Instance.debugDisableCulling)
                return;

            if (_pendingTerrainFlags != 0)
                ProcessPendingTerrainChanges();

            if (_detailPrototypeAssetsDirty)
            {
                _detailPrototypeAssetsDirty = false;
                if (ComputePrototypePropertiesHash() != _detailPrototypePropertiesHash)
                    CheckForDetailPrototypeChanges();
            }

            UpdatePaintingState();
            DoDetailEditorUpdate();
        }

        #endregion

        #region Public Accessors (for custom inspector)

        public bool IsTreesRegistered => _treesRegistered;
        public bool IsDetailsRegistered => BRGSystem != null && _detailsInitialized;
        public int TreeChunkCount => _treeChunkData.Count;
        public int TreeInstanceCount => _totalTreeInstances;
        public float TreeCullDistance => _terrain != null ? _terrain.treeDistance : 0f;

        #endregion

        #region Static Editor Initialization

        [UnityEditor.InitializeOnLoadMethod]
        private static void EditorStaticInitialize()
        {
            // subscribe to undo/redo for terrain change detection
            UnityEditor.Undo.undoRedoPerformed -= OnGlobalUndoRedo;
            UnityEditor.Undo.undoRedoPerformed += OnGlobalUndoRedo;
        }

        private static void OnGlobalUndoRedo()
        {
            foreach (var registerer in s_activeRegisterers)
            {
                if (registerer != null && registerer.IsRegistered)
                {
                    registerer._rendererHashDirty = true;
                    registerer.CheckForTreeChanges();
                    registerer.CheckForDetailPrototypeChanges();
                    registerer.ScanAllLoadedPatches();
                }
            }
        }

        #endregion
    }
}
#endif
