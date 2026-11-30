// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.Collections.Generic;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    /// <summary>
    /// Bakes prefit cull bounds into prototype prefabs. Driven by BRGPrefabPostprocessor, which
    /// reports the prefabs an import batch actually touched. Nothing here joins the prefab import
    /// pipeline, so a package change re-imports nothing.
    /// </summary>
    internal static class BRGPrefitBaker
    {
        // a bake saves the prefab, which re-imports it and lands back here. the value compare in
        // ApplyBake ends that on the second pass; this only bounds a mesh that measures unstably
        private const int kMaxPassesPerPath = 3;

        private static readonly Dictionary<string, int> _passes = new();
        private static readonly List<string> _queue = new();
        private static readonly List<string> _deferred = new();
        private static bool _drainScheduled;
        private static string _closingStagePath;
        private static readonly HashSet<string> _registrationTried = new();

        /// <summary>Called per imported prefab. Cheap reject first - most prefabs are not prototypes.</summary>
        internal static void QueueIfPrototype(string assetPath, GameObject prefab)
        {
            if (prefab == null || prefab.GetComponentInChildren<BRGPrototypeExtraData>(true) == null) return;
            if (_queue.Contains(assetPath)) return;

            _queue.Add(assetPath);
            if (_drainScheduled) return;
            _drainScheduled = true;
            EditorApplication.delayCall += Drain;
        }

        /// <summary>
        /// Queues a prototype that registered without a usable bake. One attempt per prefab per
        /// domain reload - a prefab that cannot bake would otherwise re-extract on every scene load.
        /// </summary>
        internal static void QueueFromRegistration(string assetPath)
        {
            if (!_registrationTried.Add(assetPath)) return;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab != null) QueueIfPrototype(assetPath, prefab);
        }

        // asset writes are illegal inside the import callback, so the queue drains afterwards
        private static void Drain()
        {
            _drainScheduled = false;
            if (_queue.Count == 0) return;

            var paths = _queue.ToArray();
            _queue.Clear();

            // no StartAssetEditing here - it defers imports, which the prefab contents APIs need
            foreach (string path in paths) BakePath(path);
            _closingStagePath = null;
        }

        private static void BakePath(string path)
        {
            // saving a prefab that is open for edit fights the stage, so wait for it to close
            // the stage may still report itself open while it is tearing down, and deferring a
            // second time would wait on a close event that has already fired
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && stage.assetPath == path && path != _closingStagePath) { Defer(path); return; }

            _passes.TryGetValue(path, out int passes);
            if (passes >= kMaxPassesPerPath) return;

            GameObject root = PrefabUtility.LoadPrefabContents(path);
            if (root == null) return;
            try
            {
                // already current, so the save that brought us here ends the chain
                if (!ApplyBake(root)) { _passes.Remove(path); return; }

                _passes[path] = passes + 1;
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void Defer(string path)
        {
            if (_deferred.Contains(path)) return;
            if (_deferred.Count == 0) PrefabStage.prefabStageClosing += OnPrefabStageClosing;
            _deferred.Add(path);
        }

        private static void OnPrefabStageClosing(PrefabStage stage)
        {
            PrefabStage.prefabStageClosing -= OnPrefabStageClosing;
            _closingStagePath = stage != null ? stage.assetPath : null;

            foreach (string path in _deferred)
                if (!_queue.Contains(path)) _queue.Add(path);
            _deferred.Clear();

            if (_queue.Count == 0 || _drainScheduled) return;
            _drainScheduled = true;
            EditorApplication.delayCall += Drain;
        }

        /// <summary>Measures the prototype and writes it into the components. False when nothing changed.</summary>
        internal static bool ApplyBake(GameObject root)
        {
            var extraDatas = root.GetComponentsInChildren<BRGPrototypeExtraData>(true);
            if (extraDatas.Length == 0) return false;

            var combineCache = new MeshCombineCache();
            MeshBoundFitter fitter = null;
            try
            {
                var sigs = BRGRenderer.ExtractRenderSignatures(root, combineCache);
                // multi-prototype prefabs cannot map per-LOD bounds to one component; they measure at runtime
                if (sigs == null || sigs.Count != 1) return false;

                Mesh[] lodMeshes = sigs[0].asset?.lodMeshes;
                if (lodMeshes == null || lodMeshes.Length == 0) return false;

                fitter = new MeshBoundFitter();
                PrefitCullBounds[] baked = Measure(fitter, lodMeshes);
                if (baked == null) return false;

                bool changed = false;
                foreach (var extraData in extraDatas)
                {
                    if (Matches(extraData.prefitCullBounds, baked)) continue;
                    extraData.prefitCullBounds = (PrefitCullBounds[])baked.Clone();
                    changed = true;
                }
                return changed;
            }
            finally
            {
                fitter?.Dispose();
                combineCache.Clear();
            }
        }

        private static PrefitCullBounds[] Measure(MeshBoundFitter fitter, Mesh[] lodMeshes)
        {
            var perLod = new RegisteredMesh[lodMeshes.Length];
            for (int i = 0; i < lodMeshes.Length; i++)
            {
                if (lodMeshes[i] == null) continue;
                // mesh LOD prototypes repeat one mesh across every level
                for (int j = 0; j < i; j++)
                    if (lodMeshes[j] == lodMeshes[i]) { perLod[i] = perLod[j]; break; }
                if (perLod[i] != null) continue;

                perLod[i] = new RegisteredMesh { mesh = lodMeshes[i] };
                fitter.FitInline(perLod[i]);
            }

            var baked = new PrefitCullBounds[lodMeshes.Length];
            int measured = 0;
            for (int i = 0; i < perLod.Length; i++)
            {
                var reg = perLod[i];
                if (reg == null || !reg.fitted || float.IsInfinity(reg.fitRadius)) continue;
                baked[i] = new PrefitCullBounds
                {
                    centre = reg.fitCentre,
                    radius = reg.fitRadius,
                    cylRadius = reg.fitCylRadius
                };
                measured++;
            }
            return measured > 0 ? baked : null;
        }

        // "would a write change anything", not "is the bake valid" - an unmeasurable LOD stays
        // invalid on every pass, so a validity test would save, re-import and measure forever
        private static bool Matches(PrefitCullBounds[] stored, PrefitCullBounds[] baked)
        {
            if (stored == null || stored.Length != baked.Length) return false;
            for (int i = 0; i < baked.Length; i++)
            {
                if (stored[i].IsValid != baked[i].IsValid) return false;
                if (!baked[i].IsValid) continue;
                if (math.abs(stored[i].radius - baked[i].radius) > 1e-6f) return false;
                if (math.abs(stored[i].cylRadius - baked[i].cylRadius) > 1e-6f) return false;
                if (math.any(math.abs(stored[i].centre - baked[i].centre) > 1e-6f)) return false;
            }
            return true;
        }
    }
}
