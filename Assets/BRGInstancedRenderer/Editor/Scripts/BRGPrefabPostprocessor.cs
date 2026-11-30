// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    // handles prefab edits in the Project window (non-isolation mode) to refresh BRG prototypes
    internal class BRGPrefabPostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(
            string[] importedAssets,
            string[] deletedAssets,
            string[] movedAssets,
            string[] movedFromAssetPaths)
        {
            // plugin deleted externally
            foreach (string assetPath in deletedAssets)
            {
                if (assetPath.EndsWith("BRGInstancedRendererConfig.cs"))
                {
                    BRGInstancedRendererConfig.SuppressAssetCreation();
                    BRGRenderer.Shutdown();
                    return;
                }
            }

            // prefit bakes run without a renderer, so the loop below sits above this guard
            bool hasInstance = BRGRenderer.HasInstance;

            // any asset reimport can trigger shader variant recompilation,
            // which silently unbinds all ComputeShader.SetBuffer bindings
            if (hasInstance) BRGRenderer.Instance.InvalidateBufferBindings();

            bool anyMaterialChanged = false;
            bool detailAssetsChanged = deletedAssets.Length > 0;

            foreach (string assetPath in importedAssets)
            {
                var assetType = AssetDatabase.GetMainAssetTypeAtPath(assetPath);
                detailAssetsChanged |= assetType == typeof(GameObject)
                    || assetType == typeof(Mesh) || assetType == typeof(Material);

                // detect prefab changes
                if (assetPath.EndsWith(".prefab"))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    if (prefab == null) continue;

                    BRGPrefitBaker.QueueIfPrototype(assetPath, prefab);
                    if (hasInstance) BRGRenderer.MarkPrototypeDirty(prefab);
                }
                // detect material changes (.mat files)
                else if (assetPath.EndsWith(".mat"))
                {
                    anyMaterialChanged = true;
                }
            }

            if (detailAssetsChanged)
                TerrainBRGRegisterer.NotifyDetailPrototypeAssetsChanged();

            if (!hasInstance) return;

            // deletions destroy assets the BRG may still have registered
            bool anyDestroyed = deletedAssets.Length > 0
                && BRGRenderer.Instance.IsInitialized
                && BRGRenderer.Instance.HasDestroyedRegisteredAssets();

            // if any material changed, mark system dirty for batch rebuild
            // (can't cheaply map material -> prefab)
            if ((anyMaterialChanged || anyDestroyed) && BRGRenderer.HasInstance && BRGRenderer.Instance.IsInitialized)
            {
                BRGRenderer.Instance.MarkBatchesDirtyForFullRebuild();
            }
        }
    }

    // shuts the system down before the plugin is deleted in the editor,
    // so config auto-create can't resurrect the folder mid-delete
    internal class BRGAssetDeleteProcessor : AssetModificationProcessor
    {
        static AssetDeleteResult OnWillDeleteAsset(string assetPath, RemoveAssetOptions options)
        {
            if (!assetPath.EndsWith(".cs") && !AssetDatabase.IsValidFolder(assetPath))
                return AssetDeleteResult.DidNotDelete;

            var guids = AssetDatabase.FindAssets("BRGInstancedRendererConfig t:MonoScript");
            foreach (var guid in guids)
            {
                string scriptPath = AssetDatabase.GUIDToAssetPath(guid);
                if (scriptPath == assetPath || scriptPath.StartsWith(assetPath + "/", System.StringComparison.Ordinal))
                {
                    BRGInstancedRendererConfig.SuppressAssetCreation();
                    BRGRenderer.Shutdown();
                    break;
                }
            }
            return AssetDeleteResult.DidNotDelete;
        }
    }
}
