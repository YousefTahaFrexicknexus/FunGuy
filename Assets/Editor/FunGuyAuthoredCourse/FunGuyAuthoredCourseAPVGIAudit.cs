#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Read-only APV contributor audit for the separate authored course prototype.
/// Does not change Static flags, materials, scene lighting, probe volumes or baked data.
/// A candidate is NEVER automatically approved as a GI contributor.
/// </summary>
public static class FunGuyAuthoredCourseAPVGIAudit
{
    const string PrototypeScene = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    const string ReportPath = "work/authored-course-phase8-20261113/A05_static_contributor_audit.csv";
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    static readonly string[] MotionScripts =
    {
        "LilypadMotion", "MushroomLauncher", "RotationOverTime", "TransformMimic"
    };
    static readonly string[] DynamicNameHints =
    {
        "Lotus", "Lilypad", "LilyPad", "Water", "Splash", "Coin", "Player", "Frog",
        "Launcher", "Particle", "VFX", "Sunbeam", "Shaft", "Hammock"
    };

    [MenuItem("Tools/FunGuy/Authored Course/APV/Export GI Contributor Audit (Read Only)")]
    public static void Export()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[FunGuy APV] Stop Play Mode before auditing.");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || scene.path != PrototypeScene)
        {
            Debug.LogError("[FunGuy APV] Open the authored-course PROTOTYPE scene; no production scenes will be audited or changed.");
            return;
        }

        var output = new StringBuilder(512 * 1024);
        output.AppendLine("path,gameObject,rendererType,active,enabled,contributeGI,staticFlags,lightProbeUsage,receiveGI,materialCount,missingMetaMaterials,transparentMaterials,classification,notes,centerX,centerY,centerZ,boundsX,boundsY,boundsZ");

        int total = 0;
        int contributors = 0;
        int candidates = 0;
        int needMeta = 0;
        int excluded = 0;
        int invalid = 0;

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null) { continue; }
                total++;

                var flags = GameObjectUtility.GetStaticEditorFlags(renderer.gameObject);
                bool contributeGI = (flags & StaticEditorFlags.ContributeGI) != 0;
                if (contributeGI) { contributors++; }

                string whyDynamic = DynamicReason(renderer);
                int missingMeta = 0;
                int transparent = 0;
                Material[] materials = renderer.sharedMaterials;
                foreach (Material material in materials)
                {
                    if (material == null || material.shader == null || material.FindPass("Meta") < 0)
                    {
                        missingMeta++;
                    }
                    if (material != null && material.renderQueue >= 3000) { transparent++; }
                }

                string classification;
                string notes = whyDynamic;
                if (contributeGI && !string.IsNullOrEmpty(whyDynamic))
                {
                    classification = "INVALID_CONTRIBUTOR_REVIEW";
                    invalid++;
                }
                else if (contributeGI)
                {
                    classification = missingMeta > 0 ? "CONTRIBUTOR_META_REVIEW" : "EXISTING_CONTRIBUTOR";
                }
                else if (!renderer.gameObject.activeInHierarchy || !renderer.enabled || !string.IsNullOrEmpty(whyDynamic) || transparent > 0)
                {
                    classification = "EXCLUDED_OR_MANUAL_REVIEW";
                    excluded++;
                    if (transparent > 0) { notes += "; Transparent material"; }
                }
                else if (missingMeta > 0)
                {
                    classification = "NEEDS_META_PASS_REVIEW";
                    needMeta++;
                }
                else
                {
                    classification = "POTENTIAL_STATIC_GI_REVIEW";
                    candidates++;
                }

                var so = new SerializedObject(renderer);
                var receiveGI = so.FindProperty("m_ReceiveGI");
                string receive = receiveGI != null ? receiveGI.intValue.ToString(CI) : "n/a";

                AddRow(output,
                    HierarchyPath(renderer.transform), renderer.gameObject.name,
                    renderer.GetType().Name, renderer.gameObject.activeInHierarchy ? "1" : "0",
                    renderer.enabled ? "1" : "0", contributeGI ? "1" : "0",
                    ((int)flags).ToString(CI), renderer.lightProbeUsage.ToString(), receive,
                    materials.Length.ToString(CI), missingMeta.ToString(CI), transparent.ToString(CI),
                    classification, notes.Trim(';', ' '),
                    renderer.bounds.center.x.ToString("F3", CI),
                    renderer.bounds.center.y.ToString("F3", CI),
                    renderer.bounds.center.z.ToString("F3", CI),
                    renderer.bounds.size.x.ToString("F3", CI),
                    renderer.bounds.size.y.ToString("F3", CI),
                    renderer.bounds.size.z.ToString("F3", CI));
            }
        }

        string fullPath = Path.GetFullPath(ReportPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath));
        File.WriteAllText(fullPath, output.ToString(), new UTF8Encoding(false));
        Debug.Log(string.Format(CI,
            "[FunGuy APV] READ-ONLY audit: {0} renderers, {1} existing GI contributors, {2} potential fixed candidates, {3} lacking a Meta pass, {4} excluded/review and {5} suspicious dynamic GI contributors. CSV: {6}. Unsaved scene changes: {7}",
            total, contributors, candidates, needMeta, excluded, invalid, fullPath,
            scene.isDirty ? "YES (included in audit)" : "NO"));
        Debug.Log("[FunGuy APV] No Static flags, Volume settings, materials, lighting data, or scenes were changed. Check all potential candidates manually before applying GI flags or rebaking.");
    }

    static string DynamicReason(Renderer renderer)
    {
        if (!(renderer is MeshRenderer)) { return "Not a fixed MeshRenderer"; }

        Transform t = renderer.transform;
        while (t != null)
        {
            string name = t.gameObject.name;
            foreach (string hint in DynamicNameHints)
            {
                if (name.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return "Dynamic/transparent name: " + hint;
                }
            }

            if (t.GetComponent<Animator>() != null || t.GetComponent<Animation>() != null ||
                t.GetComponent<Rigidbody>() != null || t.GetComponent<Rigidbody2D>() != null ||
                t.GetComponent<ParticleSystem>() != null)
            {
                return "Animation/physics/particle component in hierarchy";
            }

            foreach (MonoBehaviour component in t.GetComponents<MonoBehaviour>())
            {
                if (component == null) { continue; }
                foreach (string script in MotionScripts)
                {
                    if (component.GetType().Name == script) { return "Motion script: " + script; }
                }
            }

            if (t.gameObject.name == "AuthoredEnvironment") { break; }
            t = t.parent;
        }
        return "";
    }

    static string HierarchyPath(Transform transform)
    {
        var names = new List<string>();
        while (transform != null)
        {
            names.Add(transform.name);
            transform = transform.parent;
        }
        names.Reverse();
        return string.Join("/", names);
    }

    static void AddRow(StringBuilder output, params string[] cells)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            if (i > 0) { output.Append(','); }
            output.Append('"').Append((cells[i] ?? "").Replace("\"", "\"\"")).Append('"');
        }
        output.AppendLine();
    }
}
#endif
