// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Compilation;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    public static class HDRPDepthPrepassPatcher
    {
        const string kHDRPPackageName = "com.unity.render-pipelines.high-definition";
        const int kStickyLogIdentifier = 0x42524748;
        const string kLegacyPatchMessage = "[BRG HDRP] The manual depth prepass patch is no longer necessary. " +
            "The depth prepass hook is now added automatically during compilation.\n" +
            BRGRenderer.HDRPUnembedInstructions;

        static readonly HDRPLegacyPatchWarning s_LegacyWarning =
            new(kStickyLogIdentifier, kLegacyPatchMessage, CheckLegacyPatch);

        [InitializeOnLoadMethod]
        static void OnDomainReload()
        {
            s_LegacyWarning.Initialize();
        }

        static Type GetPipelineType() =>
            Type.GetType("UnityEngine.Rendering.HighDefinition.HDRenderPipeline, Unity.RenderPipelines.HighDefinition.Runtime");

        static void CheckLegacyPatch()
        {
            ReportLegacyPatch(PackageInfo.FindForPackageName(kHDRPPackageName), GetPipelineType());
        }

        static bool ReportLegacyPatch(PackageInfo info, Type pipelineType)
        {
            bool legacy = pipelineType?.GetEvent("OnAfterDepthPrepass", BindingFlags.Public | BindingFlags.Static) != null;
            if (!legacy && info != null)
            {
                string prepassPath = Path.Combine(info.resolvedPath, "Runtime/RenderPipeline/HDRenderPipeline.Prepass.cs");
                string patchPath = Path.Combine(info.resolvedPath, "Runtime/RenderPipeline/BRG_Patch_AfterDepthPrepass.cs");
                legacy = File.Exists(patchPath);
                if (!legacy && File.Exists(prepassPath))
                    foreach (string line in File.ReadLines(prepassPath))
                        if (line.TrimStart().StartsWith("OnAfterDepthPrepass?.Invoke(", StringComparison.Ordinal))
                        {
                            legacy = true;
                            break;
                        }
            }
            return s_LegacyWarning.Report(legacy);
        }

        [MenuItem("Tools/BRG Instanced Renderer/HDRP/Check Status")]
        static void MenuCheckStatus()
        {
            var info = PackageInfo.FindForPackageName(kHDRPPackageName);
            if (info == null)
            {
                Debug.Log("[BRG HDRP] HDRP package not found in this project.");
                return;
            }

            var pipelineType = GetPipelineType();
            if (ReportLegacyPatch(info, pipelineType))
                return;

            var marker = pipelineType?.GetField("BRGIRDepthPrepassHookVersion", BindingFlags.Public | BindingFlags.Static);
            bool woven = marker != null && marker.IsLiteral && marker.FieldType == typeof(int)
                && (int)marker.GetRawConstantValue() == 1;
            string status = woven ? "automatic depth prepass hook available" : "automatic depth prepass hook unavailable";
            Debug.Log($"[BRG HDRP] {status} | HDRP {info.version}");
        }

        [MenuItem("Tools/BRG Instanced Renderer/HDRP/Recompile Depth Prepass Hook")]
        static void MenuRecompile()
        {
            CompilationPipeline.RequestScriptCompilation(RequestScriptCompilationOptions.CleanBuildCache);
            Debug.Log("[BRG HDRP] Requested clean script compilation. Check Status after compilation completes.");
        }
    }
}
