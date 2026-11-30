// Copyright (c) 2026 Milk_Drinker01. All rights reserved.
// Optional patcher: fixes GPU-driven indirect BRG rendering on Qualcomm/Adreno, where every instance
// collapses onto instance 0. Embeds SRP Core and applies an edit to SetupDOTSVisibleInstancingData in
// UnityDOTSInstancing.hlsl: on Vulkan/GL, resolve our indirect draws' instance index at unity_InstanceID

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    public static class URPMobileIndirectFixPatcher
    {
        const string kCorePackageName = "com.unity.render-pipelines.core";
        const string kShaderRelPath = "ShaderLibrary/UnityDOTSInstancing.hlsl";
        const string kPatchMarker = "[BRG Adreno fix]";

        // define (via asmdef versionDefine) gating the asset's Part A startInstance writes
        const string kDefine = "ADRENO_DRIVER_WORKAROUND";
        const string kGatedAsmdef = "BRGInstancedRenderer";
        const string kGatePackage = "com.unity.render-pipelines.universal";
        const string kGateExpression = "17.0.0";

        #region Shader patch strings (line endings normalized at runtime)

        const string kAnchor =
            "    unity_SampledDOTSIndirectVisibleIndex = (packedIndirectVisibleOffset & ~kIndirectVisibleOffsetEnabledBit) + unity_InstanceID;\n" +
            "\n" +
            "    if (packedIndirectVisibleOffset != 0)\n" +
            "        unity_SampledDOTSInstanceIndex = LoadDOTSIndirectInstanceIndex(unity_SampledDOTSIndirectVisibleIndex);\n" +
            "    else\n" +
            "        unity_SampledDOTSInstanceIndex = unity_DOTSVisibleInstances[unity_InstanceID].VisibleData.x;";

        const string kPatched =
            "#if defined(SHADER_API_VULKAN)\n" +
            "    // [BRG Adreno fix]\n" +
            "    if (packedIndirectVisibleOffset != 0)\n" +
            "    {\n" +
            "        // our indirect draws (enabled bit set; bucket offset rides in startInstance -> unity_InstanceID).\n" +
            "        // resolve at a PURE unity_InstanceID - do NOT put packed in the address (that is what collapses on Adreno).\n" +
            "        unity_SampledDOTSIndirectVisibleIndex = unity_InstanceID;\n" +
            "        unity_SampledDOTSInstanceIndex = LoadDOTSIndirectInstanceIndex(unity_InstanceID);\n" +
            "    }\n" +
            "    else\n" +
            "    {\n" +
            "        // direct / non-indirect draws (packed == 0): stock cbuffer-array path, untouched.\n" +
            "        unity_SampledDOTSIndirectVisibleIndex = (packedIndirectVisibleOffset & ~kIndirectVisibleOffsetEnabledBit) + unity_InstanceID;\n" +
            "        unity_SampledDOTSInstanceIndex = unity_DOTSVisibleInstances[unity_InstanceID].VisibleData.x;\n" +
            "    }\n" +
            "#else\n" +
            "    unity_SampledDOTSIndirectVisibleIndex = (packedIndirectVisibleOffset & ~kIndirectVisibleOffsetEnabledBit) + unity_InstanceID;\n" +
            "\n" +
            "    if (packedIndirectVisibleOffset != 0)\n" +
            "        unity_SampledDOTSInstanceIndex = LoadDOTSIndirectInstanceIndex(unity_SampledDOTSIndirectVisibleIndex);\n" +
            "    else\n" +
            "        unity_SampledDOTSInstanceIndex = unity_DOTSVisibleInstances[unity_InstanceID].VisibleData.x;\n" +
            "#endif";

        #endregion

        #region Menu Items

        const string kMenuRoot = "Tools/BRG Instanced Renderer/URP/Mobile Indirect Fix/";

        [MenuItem(kMenuRoot + "Apply")]
        static void MenuApplyPatch()
        {
            string corePath = GetCorePackagePath();
            if (corePath == null)
            {
                EditorUtility.DisplayDialog("SRP Core Not Found",
                    "Could not find com.unity.render-pipelines.core in this project.", "OK");
                return;
            }

            if (IsPatchApplied(corePath))
            {
                EditorUtility.DisplayDialog("Already Patched", "The Adreno indirect fix is already applied.", "OK");
                return;
            }

            if (!IsCoreEmbedded())
            {
                if (!EditorUtility.DisplayDialog("Embed SRP Core Package",
                    "SRP Core must be embedded (copied to Packages/) before patching.\n\n" +
                    "An embedded package does not auto-update - re-run Apply after any SRP upgrade.",
                    "Embed & Patch", "Cancel"))
                    return;

                SessionState.SetBool(kPendingPatchPref, true);
                Advance();
                return;
            }

            ApplyPatch(corePath);
        }

        [MenuItem(kMenuRoot + "Revert")]
        static void MenuRevertPatch()
        {
            string corePath = GetCorePackagePath();
            if (corePath == null)
            {
                EditorUtility.DisplayDialog("SRP Core Not Found", "Could not find the SRP Core package.", "OK");
                return;
            }

            if (!IsPatchApplied(corePath) && !HasDefine())
            {
                EditorUtility.DisplayDialog("Not Patched", "The Adreno indirect fix is not currently applied.", "OK");
                return;
            }

            if (!EditorUtility.DisplayDialog("Revert Adreno Fix",
                "This restores the stock UnityDOTSInstancing.hlsl.\n\n" +
                "The Core package stays embedded - remove it via Package Manager for the registry version.",
                "Revert", "Cancel"))
                return;

            RevertPatch(corePath);
        }

        [MenuItem(kMenuRoot + "Check Status")]
        static void MenuCheckStatus()
        {
            string corePath = GetCorePackagePath();
            if (corePath == null)
            {
                Debug.Log("[BRG Adreno Patcher] SRP Core package not found in this project.");
                return;
            }

            string shaderPath = Path.Combine(corePath, kShaderRelPath);
            Debug.Log($"[BRG Adreno Patcher] {(IsPatchApplied(corePath) ? "PATCHED" : "NOT PATCHED")} | " +
                $"Embedded: {IsCoreEmbedded()} | {kDefine} in asmdef: {HasDefine()} | " +
                $"Core version: {ReadPackageVersion(corePath) ?? "(unknown)"} | " +
                $"Shader present: {File.Exists(shaderPath)} | Path: {corePath}");
        }

        [MenuItem(kMenuRoot + "Info")]
        static void MenuInfo()
        {
            Debug.Log("[BRG Adreno Patcher] Fixes indirect BRG rendering on Qualcomm/Adreno, where every instance " +
                "collapses onto instance 0. Patches SetupDOTSVisibleInstancingData in UnityDOTSInstancing.hlsl. The " +
                "embedded SRP Core does not auto-update, so re-apply after any SRP upgrade. CRITICAL: edits to this " +
                "included .hlsl do not reliably recompile shaders, and player builds read the stale variant cache too " +
                "- DELETE Library/ShaderCache and 'Reimport All' before the first build.\n" +
                "Setup guide: https://milk-drinker01.github.io/BRGInstancedRenderer/articles/getting-started/mobile.html\n" +
                "Unity bug: https://issuetracker.unity3d.com/issues/visible-instance-buffer-returns-0-for-every-instance-when-using-batchdrawcommandindirect-on-adreno-devices-with-vulkan-api");
        }

        #endregion

        #region Embed Flow (add-as-direct -> embed -> patch)

        const string kPendingPatchPref = "BRG_Adreno_PendingPatch";

        // reset on every domain reload
        static bool s_requestInFlight;

        [InitializeOnLoadMethod]
        static void OnDomainReload()
        {
            if (SessionState.GetBool(kPendingPatchPref, false))
            {
                EditorApplication.delayCall += Advance;   // defer so the Package Manager is ready
                return;
            }
            //for package updates
            EditorApplication.delayCall += SyncDefineToPatchState;
        }

        //apply define if shader is patched but define doesnt exist (for updates)
        static void SyncDefineToPatchState()
        {
            string corePath = GetCorePackagePath();
            if (corePath == null) return;

            bool patched = IsCoreEmbedded() && IsPatchApplied(corePath);
            if (patched != HasDefine())
            {
                EnsureDefine(patched);
                Debug.Log($"[BRG Adreno Patcher] Synced {kDefine} to patched-package state: {patched}");
            }
        }

        static void Advance()
        {
            if (s_requestInFlight || !SessionState.GetBool(kPendingPatchPref, false))
                return;

            string corePath = GetCorePackagePath();
            if (corePath == null)
            {
                FailFlow("SRP Core package not found in the project.");
                return;
            }

            if (IsCoreEmbedded())
            {
                SessionState.EraseBool(kPendingPatchPref);
                if (!IsPatchApplied(corePath))
                    ApplyPatch(corePath);
                return;
            }

            if (IsCoreDirectDependency())
            {
                StartRequest(Client.Embed(kCorePackageName),
                    "Embedding SRP Core", "Copying com.unity.render-pipelines.core to Packages/ ...");
            }
            else
            {
                // pin to the currently resolved version so it stays in sync with URP
                string ver = ReadPackageVersion(corePath);
                string addId = string.IsNullOrEmpty(ver) ? kCorePackageName : $"{kCorePackageName}@{ver}";
                StartRequest(Client.Add(addId),
                    "Adding SRP Core", "Adding com.unity.render-pipelines.core as a direct dependency ...");
            }
        }

        static void StartRequest(Request request, string title, string body)
        {
            s_requestInFlight = true;
            EditorUtility.DisplayProgressBar(title, body, 0f);
            EditorApplication.update += Poll;

            void Poll()
            {
                if (!request.IsCompleted)
                {
                    float t = (float)((EditorApplication.timeSinceStartup * 0.5) % 1.0);
                    EditorUtility.DisplayProgressBar(title, body, t);
                    return;
                }

                EditorApplication.update -= Poll;
                EditorUtility.ClearProgressBar();
                s_requestInFlight = false;

                if (request.Status == StatusCode.Failure)
                {
                    FailFlow(request.Error != null ? request.Error.message : "unknown Package Manager error");
                    return;
                }

                EditorApplication.delayCall += Advance;
            }
        }

        static void FailFlow(string message)
        {
            s_requestInFlight = false;
            SessionState.EraseBool(kPendingPatchPref);
            EditorUtility.ClearProgressBar();
            Debug.LogError($"[BRG Adreno Patcher] Patch flow failed: {message}");
            EditorUtility.DisplayDialog("Patch Failed", message, "OK");
        }

        static bool IsCoreDirectDependency()
        {
            string manifest = Path.Combine("Packages", "manifest.json");
            if (!File.Exists(manifest)) return false;
            return File.ReadAllText(manifest).Contains("\"" + kCorePackageName + "\"");
        }

        #endregion

        #region Patch Operations

        static void ApplyPatch(string corePath)
        {
            string shaderPath = Path.Combine(corePath, kShaderRelPath);
            if (!File.Exists(shaderPath))
            {
                EditorUtility.DisplayDialog("File Not Found",
                    $"Could not find UnityDOTSInstancing.hlsl at:\n{shaderPath}\n\nSRP Core version may be incompatible.",
                    "OK");
                return;
            }

            string content = File.ReadAllText(shaderPath);
            string lineEnding = DetectLineEnding(content);
            string anchor = AdaptLineEnding(kAnchor, lineEnding);
            string patched = AdaptLineEnding(kPatched, lineEnding);

            if (content.Contains(kPatchMarker))
            {
                Debug.Log("[BRG Adreno Patcher] Shader fix already present.");
            }
            else
            {
                if (!content.Contains(anchor))
                {
                    EditorUtility.DisplayDialog("Anchor Not Found",
                        "Could not find SetupDOTSVisibleInstancingData in UnityDOTSInstancing.hlsl.\n\n" +
                        "This SRP Core version may be incompatible with the patcher.",
                        "OK");
                    return;
                }

                File.WriteAllText(shaderPath, content.Replace(anchor, patched));
            }

            EnsureDefine(true);
            AssetDatabase.Refresh();

            Debug.Log("[BRG Adreno Patcher] Adreno indirect fix applied to UnityDOTSInstancing.hlsl.");
            EditorUtility.DisplayDialog("Patch Applied",
                "The shader fix is applied.\n\n" +
                "Edits to this included .hlsl do NOT reliably recompile shaders, and player builds read the stale " +
                "variant cache too. Delete the Library folder or Library/ShaderCache and 'Reimport All' before your next build.",
                "OK");
        }

        static void RevertPatch(string corePath)
        {
            string shaderPath = Path.Combine(corePath, kShaderRelPath);
            if (File.Exists(shaderPath))
            {
                string content = File.ReadAllText(shaderPath);
                string lineEnding = DetectLineEnding(content);
                string anchor = AdaptLineEnding(kAnchor, lineEnding);
                string patched = AdaptLineEnding(kPatched, lineEnding);

                if (content.Contains(patched))
                    File.WriteAllText(shaderPath, content.Replace(patched, anchor));
                else if (content.Contains(kPatchMarker))
                    Debug.LogWarning("[BRG Adreno Patcher] Could not find the exact patched block to revert " +
                        "(context changed). Manually restore the function from stock UnityDOTSInstancing.hlsl.");
            }

            EnsureDefine(false);
            AssetDatabase.Refresh();
            Debug.Log("[BRG Adreno Patcher] Adreno indirect fix reverted.");
        }

        #endregion

        #region Asmdef Define (gates Part A)

        [Serializable]
        class VersionDefineJson
        {
            public string name;
            public string expression;
            public string define;
        }

        [Serializable]
        class AsmdefJson
        {
            public string name;
            public string rootNamespace;
            public string[] references;
            public string[] includePlatforms;
            public string[] excludePlatforms;
            public bool allowUnsafeCode;
            public bool overrideReferences;
            public string[] precompiledReferences;
            public bool autoReferenced;
            public string[] defineConstraints;
            public VersionDefineJson[] versionDefines;
            public bool noEngineReferences;
        }

        static bool HasDefine()
        {
            string path = FindAsmdefPathByName(kGatedAsmdef);
            if (path == null) return false;
            var def = ReadAsmdef(path);
            if (def?.versionDefines == null) return false;
            foreach (var vd in def.versionDefines)
                if (vd != null && vd.define == kDefine) return true;
            return false;
        }

        static void EnsureDefine(bool present)
        {
            string path = FindAsmdefPathByName(kGatedAsmdef);
            if (path == null)
            {
                Debug.LogWarning($"[BRG Adreno Patcher] Could not find asmdef '{kGatedAsmdef}' to {(present ? "add" : "remove")} {kDefine}.");
                return;
            }

            var def = ReadAsmdef(path);
            if (def == null) return;

            var list = new List<VersionDefineJson>(def.versionDefines ?? Array.Empty<VersionDefineJson>());
            int existing = list.FindIndex(v => v != null && v.define == kDefine);

            if (present && existing < 0)
                list.Add(new VersionDefineJson { name = kGatePackage, expression = kGateExpression, define = kDefine });
            else if (!present && existing >= 0)
                list.RemoveAll(v => v != null && v.define == kDefine);
            else
                return;

            def.versionDefines = list.ToArray();
            File.WriteAllText(path, JsonUtility.ToJson(def, true));
            Debug.Log($"[BRG Adreno Patcher] {(present ? "Added" : "Removed")} {kDefine} {(present ? "to" : "from")} {path}");
        }

        static AsmdefJson ReadAsmdef(string path)
        {
            try { return JsonUtility.FromJson<AsmdefJson>(File.ReadAllText(path)); }
            catch (Exception e)
            {
                Debug.LogWarning($"[BRG Adreno Patcher] Failed to parse asmdef '{path}': {e.Message}");
                return null;
            }
        }

        static string FindAsmdefPathByName(string asmName)
        {
            foreach (string guid in AssetDatabase.FindAssets("t:AssemblyDefinitionAsset"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                var def = ReadAsmdef(path);
                if (def != null && def.name == asmName) return path;
            }
            return null;
        }

        #endregion

        #region Helpers

        static string GetCorePackagePath()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForPackageName(kCorePackageName);
            return info != null ? info.resolvedPath : null;
        }

        static bool IsCoreEmbedded()
        {
            var info = UnityEditor.PackageManager.PackageInfo.FindForPackageName(kCorePackageName);
            return info != null && info.source == PackageSource.Embedded;
        }

        static bool IsPatchApplied(string corePath)
        {
            string shaderPath = Path.Combine(corePath, kShaderRelPath);
            if (!File.Exists(shaderPath)) return false;
            return File.ReadAllText(shaderPath).Contains(kPatchMarker);
        }

        // status display only
        static string ReadPackageVersion(string corePath)
        {
            string pkgPath = Path.Combine(corePath, "package.json");
            if (!File.Exists(pkgPath)) return null;

            foreach (string line in File.ReadAllLines(pkgPath))
            {
                int idx = line.IndexOf("\"version\"", StringComparison.Ordinal);
                if (idx < 0) continue;
                int firstQuote = line.IndexOf('"', idx + "\"version\"".Length);
                if (firstQuote < 0) continue;
                int secondQuote = line.IndexOf('"', firstQuote + 1);
                if (secondQuote < 0) continue;
                return line.Substring(firstQuote + 1, secondQuote - firstQuote - 1);
            }
            return null;
        }

        static string DetectLineEnding(string content)
        {
            return content.Contains("\r\n") ? "\r\n" : "\n";
        }

        static string AdaptLineEnding(string s, string lineEnding)
        {
            return lineEnding == "\r\n" ? s.Replace("\n", "\r\n") : s;
        }

        #endregion
    }
}
