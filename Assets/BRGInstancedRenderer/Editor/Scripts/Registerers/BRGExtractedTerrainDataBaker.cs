// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    /// <summary>Creates <see cref="BRGExtractedTerrainData"/> instances and promotes their editor cache to the
    /// serialized payload. There is no reader here: the registerer fills the editor cache as it initializes,
    /// so TerrainData is only ever read by the runtime path.</summary>
    public static class BRGExtractedTerrainDataBaker
    {
        private const string kSuffix = "_BRGExtracted";

        /// <summary>Creates an unsaved instance. Use for procedurally built terrain, where the TerrainData has
        /// no asset path - the caller decides whether it lives in a scene or gets written somewhere.</summary>
        public static BRGExtractedTerrainData CreateUnsaved(TerrainData terrainData = null)
        {
            var asset = ScriptableObject.CreateInstance<BRGExtractedTerrainData>();
            asset.name = (terrainData != null ? terrainData.name : "Terrain") + kSuffix;
            asset.sourceTerrainData = terrainData;
            return asset;
        }

        /// <summary>Creates the asset next to the TerrainData so the pair stays together when either is moved.
        /// Returns null when the TerrainData is not a saved asset; use <see cref="CreateUnsaved"/> for that case.</summary>
        public static BRGExtractedTerrainData CreateFor(TerrainData terrainData)
        {
            string terrainPath = AssetDatabase.GetAssetPath(terrainData);
            if (string.IsNullOrEmpty(terrainPath))
            {
                Debug.LogError("BRGExtractedTerrainData: the TerrainData is not a saved asset, cannot place the file. "
                               + "Use CreateUnsaved() for procedurally generated terrain.");
                return null;
            }

            string dir = Path.GetDirectoryName(terrainPath).Replace('\\', '/');
            string name = Path.GetFileNameWithoutExtension(terrainPath) + kSuffix + ".asset";
            string path = AssetDatabase.GenerateUniqueAssetPath(dir + "/" + name);

            var asset = CreateUnsaved(terrainData);
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            return asset;
        }

        public static void Rebind(BRGExtractedTerrainData asset, TerrainData terrainData)
        {
            asset.sourceTerrainData = terrainData;
            // whatever was cached describes the old terrain
            Clear(asset);
        }

        /// <summary>Creates and binds an asset if the registerer has none, forces a fresh extract, then promotes
        /// it to the serialized payload. The whole bake for one terrain. Edit mode only, and the registerer must
        /// be active and enabled.</summary>
        public static bool BakeFor(TerrainBRGRegisterer registerer)
        {
            if (registerer == null) return false;
            if (!registerer.isActiveAndEnabled)
            {
                Debug.LogError($"BRGExtractedTerrainData: '{registerer.name}' is inactive or disabled, so it "
                               + "cannot read its terrain. Enable it before baking.", registerer);
                return false;
            }

            var terrain = registerer.GetComponent<Terrain>();
            var terrainData = terrain != null ? terrain.terrainData : null;
            if (terrainData == null)
            {
                Debug.LogError($"BRGExtractedTerrainData: '{registerer.name}' has no terrain to bake.", registerer);
                return false;
            }

            var asset = registerer.ExtractedTerrainData;
            if (asset == null) asset = CreateUnsaved(terrainData);
            var previousSource = asset.sourceTerrainData;
            asset.sourceTerrainData = terrainData;

            var previousPayload = asset.payload;
            asset.payload = null;
            asset.InvalidateEditorCache();

            // the registerer is the only reader of TerrainData; a refresh is what fills the cache
            registerer.ExtractedTerrainData = asset;
            if (asset.EditorPayload == null) registerer.Refresh();

            if (!BakeToAsset(asset))
            {
                // restore so a later save cannot commit the wipe or relabel the old payload
                asset.payload = previousPayload;
                asset.sourceTerrainData = previousSource;
                return false;
            }

            // a floating SO cannot dirty itself, so the scene holding the reference has to be marked
            EditorUtility.SetDirty(registerer);
            var scene = registerer.gameObject.scene;
            if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
            return true;
        }

        /// <summary>Bake entry point for a build. When the assigned asset is a project asset it bakes into an
        /// unsaved clone instead, so the payload ships with the scene and the project file stays empty.
        /// Returns false when the registerer opted out by having no asset assigned.</summary>
        public static bool BakeForBuild(TerrainBRGRegisterer registerer)
        {
            if (registerer == null || !registerer.isActiveAndEnabled) return false;

            var asset = registerer.ExtractedTerrainData;
            if (asset == null) return false;

            // a project asset would be dirtied by the bake and could then be saved into version control
            if (AssetDatabase.Contains(asset))
            {
                var clone = Object.Instantiate(asset);
                clone.name = asset.name;
                registerer.ExtractedTerrainData = clone;
            }
            return BakeFor(registerer);
        }

        /// <summary>Promotes the warm editor cache to the serialized payload. Intended for a build step that
        /// reverts it afterwards, or for a scene-embedded instance that ships with its scene.</summary>
        public static bool BakeToAsset(BRGExtractedTerrainData asset)
        {
            if (asset == null) return false;

            var bytes = asset.EditorPayload;
            if (bytes == null)
            {
                Debug.LogError($"BRGExtractedTerrainData: '{asset.name}' has no editor cache to promote. "
                               + "Refresh the terrain registerer first.", asset);
                return false;
            }

            asset.payload = bytes;
            EditorUtility.SetDirty(asset);
            // an unsaved instance belongs to whatever scene or asset references it
            if (AssetDatabase.Contains(asset)) AssetDatabase.SaveAssets();
            return true;
        }

        public static void Clear(BRGExtractedTerrainData asset)
        {
            asset.payload = null;
            asset.InvalidateEditorCache();
            EditorUtility.SetDirty(asset);
            if (AssetDatabase.Contains(asset)) AssetDatabase.SaveAssets();
        }
    }
}
