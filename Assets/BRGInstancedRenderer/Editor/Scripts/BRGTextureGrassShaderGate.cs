// the texture-grass shader is URP-only, so a raw .shader errors on import without URP. this gate
// toggles the single file by extension for the active pipeline:
//   URP  -> BRGIRTerrainTextureGrass.shader            live
//   else -> BRGIRTerrainTextureGrass.shader.disabled   DefaultAsset, never compiled

using UnityEditor;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    static class BRGTextureGrassShaderGate
    {
        const string kTag = "[BRG TextureGrass Gate]";
        const string kLiveName = "BRGIRTerrainTextureGrass.shader";
        const string kDisabledSuffix = ".disabled";

        [InitializeOnLoadMethod]
        static void Init() => EditorApplication.delayCall += Sync;

        static void Sync()
        {
            string directory = FindShaderDirectory();
            if (directory == null) return;
            string livePath = directory + "/" + kLiveName;
            string disabledPath = livePath + kDisabledSuffix;
            bool liveExists = AssetDatabase.LoadMainAssetAtPath(livePath) != null;
            bool disabledExists = AssetDatabase.LoadMainAssetAtPath(disabledPath) != null;
            // both exist only after a package import; the live file is the newer copy
            if (liveExists && disabledExists && !AssetDatabase.DeleteAsset(disabledPath))
            {
                Debug.LogWarning($"{kTag} could not delete old shader: {disabledPath}");
                return;
            }

#if URP_INSTALLED
            if (!liveExists && disabledExists)
            {
                string err = AssetDatabase.MoveAsset(disabledPath, livePath);
                if (!string.IsNullOrEmpty(err))
                    Debug.LogWarning($"{kTag} could not enable shader: {err}");
            }
#else
            if (liveExists)
            {
                string err = AssetDatabase.MoveAsset(livePath, disabledPath);
                if (!string.IsNullOrEmpty(err))
                    Debug.LogWarning($"{kTag} could not disable shader: {err}");
            }
#endif
        }

        static string FindShaderDirectory()
        {
            foreach (string guid in AssetDatabase.FindAssets("BRGTextureGrassShaderGate t:MonoScript"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                if (script == null || script.GetClass() != typeof(BRGTextureGrassShaderGate)) continue;
                string root = System.IO.Path.GetDirectoryName(path);
                root = System.IO.Path.GetDirectoryName(root);
                root = System.IO.Path.GetDirectoryName(root);
                if (string.IsNullOrEmpty(root)) return null;
                return root.Replace('\\', '/') + "/Runtime/Shaders";
            }
            return null;
        }
    }
}
