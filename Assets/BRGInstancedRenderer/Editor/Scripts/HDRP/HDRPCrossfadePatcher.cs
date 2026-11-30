// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Compilation;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    public static class HDRPCrossfadePatcher
    {
        const string kHDRPPackageName = "com.unity.render-pipelines.high-definition";
        const string kSurfaceSubTargetRelPath = "Editor/Material/ShaderGraph/SurfaceSubTarget.cs";
        const string kPatchMarker = "BRG Patch] LOD crossfade needs positionRWS";
        const string kLegacyPatchMessage = "[BRG HDRP] The manual crossfade patch is no longer necessary. " +
            "The crossfade fix is now added automatically during compilation.\n" +
            BRGRenderer.HDRPUnembedInstructions;

        static readonly HDRPLegacyPatchWarning s_LegacyWarning =
            new(0x42524743, kLegacyPatchMessage, CheckLegacyPatch);
        static bool s_Reimporting;

        static string ReimportStateKey => "BRGIR.HDRPCrossfade." + Hash128.Compute(Application.dataPath);

        [InitializeOnLoadMethod]
        static void OnDomainReload() => s_LegacyWarning.Initialize();

        static bool ReportLegacyPatch(PackageInfo info)
        {
            bool legacy = false;
            if (info != null)
            {
                string path = Path.Combine(info.resolvedPath, kSurfaceSubTargetRelPath);
                if (File.Exists(path))
                {
                    string source = File.ReadAllText(path);
                    if (source.Contains(kPatchMarker))
                    {
                        string code = Regex.Replace(source, @"//[^\r\n]*|/\*.*?\*/", "", RegexOptions.Singleline);
                        code = Regex.Replace(code, @"\s+", "");
                        legacy = Regex.IsMatch(code,
                            @"if\(builtinData\.supportLodCrossFade\)\{?context\.AddField\(HDStructFields\.FragInputs\.positionRWS\);");
                    }
                }
            }
            return s_LegacyWarning.Report(legacy);
        }

        static void CheckLegacyPatch()
        {
            if (!ReportLegacyPatch(PackageInfo.FindForPackageName(kHDRPPackageName)))
                QueueReimport();
        }

        static int GetHookVersion()
        {
            var type = Type.GetType("UnityEditor.Rendering.HighDefinition.ShaderGraph.SurfaceSubTarget, Unity.RenderPipelines.HighDefinition.Editor");
            var marker = type?.GetField("BRGIRCrossfadeHookVersion", BindingFlags.Public | BindingFlags.Static);
            return marker != null && marker.IsLiteral && marker.FieldType == typeof(int)
                ? (int)marker.GetRawConstantValue() : 0;
        }

        static string GetReimportSignature(PackageInfo info, int hookVersion) =>
            Application.unityVersion + "|" + info.version + "|" + hookVersion;

        static void QueueReimport()
        {
            EditorApplication.delayCall -= ReimportIfNeeded;
            EditorApplication.delayCall += ReimportIfNeeded;
        }

        static void ReimportIfNeeded()
        {
            if (s_Reimporting || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                QueueReimport();
                return;
            }
            var info = PackageInfo.FindForPackageName(kHDRPPackageName);
            if (info == null || ReportLegacyPatch(info)) return;
            int version = GetHookVersion();
            if (version == 0 && !EditorPrefs.HasKey(ReimportStateKey)) return;
            string signature = GetReimportSignature(info, version);
            if (EditorPrefs.GetString(ReimportStateKey, "") == signature) return;
            ReimportShaderGraphs(signature);
        }

        static string ResolveAssetPath(string assetPath)
        {
            if (!assetPath.StartsWith("Packages/", StringComparison.Ordinal)) return assetPath;
            var package = PackageInfo.FindForAssetPath(assetPath);
            return package == null ? null : Path.Combine(package.resolvedPath,
                assetPath.Substring(package.assetPath.Length + 1));
        }

        static void ReimportShaderGraphs(string signature)
        {
            if (s_Reimporting) return;
            s_Reimporting = true;
            try
            {
                int imported = 0;
                foreach (string assetPath in AssetDatabase.GetAllAssetPaths())
                {
                    if (!assetPath.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase)
                        || AssetDatabase.IsValidFolder(assetPath)) continue;
                    string path = ResolveAssetPath(assetPath);
                    if (path == null || !File.Exists(path)
                        || !File.ReadAllText(path).Contains("UnityEditor.Rendering.HighDefinition.ShaderGraph.HDTarget")) continue;
                    AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
                    imported++;
                }
                EditorPrefs.SetString(ReimportStateKey, signature);
                if (imported > 0)
                    Debug.Log($"[BRG HDRP] Reimported {imported} HDRP ShaderGraphs for the crossfade fix.");
            }
            finally { s_Reimporting = false; }
        }

        [MenuItem("Tools/BRG Instanced Renderer/HDRP/Cross Fade Fix/Check Status")]
        static void MenuCheckStatus()
        {
            var info = PackageInfo.FindForPackageName(kHDRPPackageName);
            if (info == null)
            {
                Debug.Log("[BRG HDRP] HDRP package not found in this project.");
                return;
            }
            if (ReportLegacyPatch(info)) return;
            string status = GetHookVersion() == 1 ? "automatic crossfade fix available"
                : "automatic crossfade fix not installed; HDRP may already provide an equivalent fix";
            Debug.Log($"[BRG HDRP] {status} | HDRP {info.version}");
        }

        [MenuItem("Tools/BRG Instanced Renderer/HDRP/Cross Fade Fix/Recompile")]
        static void MenuRecompile()
        {
            EditorPrefs.SetString(ReimportStateKey, "");
            CompilationPipeline.RequestScriptCompilation(RequestScriptCompilationOptions.CleanBuildCache);
            Debug.Log("[BRG HDRP] Requested clean script compilation. HDRP ShaderGraphs will be reimported when the crossfade fix is available.");
        }

        [MenuItem("Tools/BRG Instanced Renderer/HDRP/Cross Fade Fix/Reimport ShaderGraphs")]
        static void MenuReimport()
        {
            var info = PackageInfo.FindForPackageName(kHDRPPackageName);
            if (info == null || ReportLegacyPatch(info)) return;
            ReimportShaderGraphs(GetReimportSignature(info, GetHookVersion()));
        }
    }
}
