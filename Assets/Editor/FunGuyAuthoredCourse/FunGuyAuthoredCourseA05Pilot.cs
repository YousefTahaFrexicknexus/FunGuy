#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Narrow A05 Meta / ContributeGI experiment for the separate authored prototype.
/// Only one Spring Aspen LOD0 and one fixed rock are selected. It NEVER runs a bake.
/// The scene and APV binary data must be backed up separately before applying.
/// </summary>
public static class FunGuyAuthoredCourseA05Pilot
{
    const string PrototypeScene = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    const string MetaFolder = "Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/MetaPilot";
    const string RockMaterialPath = MetaFolder + "/TFF_Atlas_1A_D_MetaUsePass.mat";
    const string VegetationShaderName = "FunGuy/APVTrial/ToonVegetationMetaUsePass";
    const string VegetationMaterialPath = MetaFolder + "/A05_SpringVegetation_MetaPilot.mat";

    static readonly Vector3 TreeCenter = new Vector3(-16.121f, 37.068f, 836.178f);
    static readonly Vector3 RockCenter = new Vector3(17.720f, -1.000f, 835.422f);

    [MenuItem("Tools/FunGuy/Authored Course/APV/A05 Preview Small Spring GI Pilot")]
    static void Preview() { Run(false); }

    [MenuItem("Tools/FunGuy/Authored Course/APV/A05 Apply Small Spring GI Pilot")]
    static void Apply() { Run(true); }

    static void Run(bool apply)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != PrototypeScene || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("A05 only operates on the authored prototype in Edit Mode.");

        if (scene.isDirty)
            throw new InvalidOperationException("A05 refuses to overwrite unsaved user scene changes.");

        MeshRenderer tree = FindExact("TFF_Aspen_Tree_03B_LOD0", TreeCenter);
        MeshRenderer rock = FindExact("TFF_Rock_Large_03A (5)", RockCenter);
        if (tree == rock)
            throw new InvalidOperationException("A05 selectors unexpectedly matched the same renderer.");

        if (!tree.gameObject.activeInHierarchy || !rock.gameObject.activeInHierarchy)
            throw new InvalidOperationException("A05 selected an inactive GI candidate.");
        CheckNoAnimatedAncestors(tree.transform);
        CheckNoAnimatedAncestors(rock.transform);

        Material rockMeta = AssetDatabase.LoadAssetAtPath<Material>(RockMaterialPath);
        Shader vegetationShader = Shader.Find(VegetationShaderName);
        if (rockMeta == null || rockMeta.FindPass("Meta") < 0 || vegetationShader == null)
            throw new InvalidOperationException("A05 required tested Meta materials/shader missing.");

        Material[] treeMaterials = tree.sharedMaterials;
        if (treeMaterials.Length != 2 || treeMaterials[0] == null || treeMaterials[1] == null)
            throw new InvalidOperationException("A05 Aspen expected exactly two valid bark/leaf materials.");

        int outlineIndex = -1;
        int vegetationIndex = -1;
        for (int i = 0; i < treeMaterials.Length; i++)
        {
            string shaderName = treeMaterials[i].shader != null ? treeMaterials[i].shader.name : "";
            if (shaderName == "Toon/TFF_CustomToonOutline" ||
                shaderName == "FunGuy/APVTrial/ToonOutlineMetaUsePass")
                outlineIndex = i;
            if (shaderName == "Toon/TFF_CustomToonVegetation" ||
                shaderName == VegetationShaderName)
                vegetationIndex = i;
        }
        if (outlineIndex < 0 || vegetationIndex < 0 || outlineIndex == vegetationIndex)
            throw new InvalidOperationException("A05 Aspen bark/foliage material shader mismatch.");

        Material[] rockMaterials = rock.sharedMaterials;
        if (rockMaterials.Length != 1 || rockMaterials[0] == null ||
            (rockMaterials[0].shader.name != "Toon/TFF_CustomToonOutline" &&
             rockMaterials[0].shader.name != "FunGuy/APVTrial/ToonOutlineMetaUsePass"))
            throw new InvalidOperationException("A05 fixed rock shader/material mismatch.");

        Debug.Log("[A05 Pilot] " + (apply ? "APPLY" : "PREVIEW") +
            " selected Aspen LOD0 " + tree.bounds.center + " materials [" +
            treeMaterials[outlineIndex].name + ", " + treeMaterials[vegetationIndex].name +
            "], fixed rock " + rock.bounds.center + " material " + rockMaterials[0].name +
            ". Excludes Aspen LOD1/LOD2, lily pads, water, moving props and shared prefabs.");
        if (!apply) { return; }

        Material vegetationMeta = AssetDatabase.LoadAssetAtPath<Material>(VegetationMaterialPath);
        if (vegetationMeta == null)
        {
            vegetationMeta = new Material(treeMaterials[vegetationIndex]);
            vegetationMeta.name = "A05_SpringVegetation_MetaPilot";
            vegetationMeta.shader = vegetationShader;
            AssetDatabase.CreateAsset(vegetationMeta, VegetationMaterialPath);
        }
        if (vegetationMeta.FindPass("Meta") < 0)
            throw new InvalidOperationException("A05 vegetation material Meta pass not available.");

        treeMaterials[outlineIndex] = rockMeta;
        treeMaterials[vegetationIndex] = vegetationMeta;
        Undo.RecordObject(tree, "A05 Aspen pilot material and probes");
        tree.sharedMaterials = treeMaterials;
        tree.lightProbeUsage = LightProbeUsage.BlendProbes;
        SetReceiveGIToProbes(tree);
        PrefabUtility.RecordPrefabInstancePropertyModifications(tree);
        SetContributeGI(tree.gameObject);

        Undo.RecordObject(rock, "A05 fixed rock pilot material and probes");
        rock.sharedMaterial = rockMeta;
        rock.lightProbeUsage = LightProbeUsage.BlendProbes;
        SetReceiveGIToProbes(rock);
        PrefabUtility.RecordPrefabInstancePropertyModifications(rock);
        SetContributeGI(rock.gameObject);

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene))
            throw new InvalidOperationException("A05 could not save prototype scene.");

        Debug.Log("[A05 Pilot] Saved exactly two selected renderer GI configurations in the authored prototype. User APV volume and existing baked probe data unchanged; no bake was started.");
    }

    static MeshRenderer FindExact(string name, Vector3 expectedCenter)
    {
        var matches = new List<MeshRenderer>();
        Scene scene = SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.name == name &&
                Vector3.Distance(renderer.bounds.center, expectedCenter) < 0.8f &&
                InAuthoredSegment(renderer.transform, "ACSEG_005_"))
                matches.Add(renderer);
        }
        if (matches.Count != 1)
            throw new InvalidOperationException("A05 expected exactly one " + name +
                " near " + expectedCenter + ", found " + matches.Count);
        return matches[0];
    }

    static bool InAuthoredSegment(Transform transform, string segmentPrefix)
    {
        for (Transform t = transform; t != null; t = t.parent)
            if (t.name.StartsWith(segmentPrefix, StringComparison.Ordinal))
                return true;
        return false;
    }

    static void CheckNoAnimatedAncestors(Transform transform)
    {
        for (Transform t = transform; t != null && !t.name.StartsWith("ACSEG_"); t = t.parent)
        {
            if (t.GetComponent<Animator>() != null ||
                t.GetComponent<Animation>() != null ||
                t.GetComponent<Rigidbody>() != null ||
                t.GetComponent<Rigidbody2D>() != null)
                throw new InvalidOperationException("A05 animated/physics ancestor: " + t.name);
        }
    }

    static void SetContributeGI(GameObject go)
    {
        Undo.RecordObject(go, "A05 opt-in fixed Contribute GI");
        GameObjectUtility.SetStaticEditorFlags(go,
            GameObjectUtility.GetStaticEditorFlags(go) | StaticEditorFlags.ContributeGI);
        PrefabUtility.RecordPrefabInstancePropertyModifications(go);
    }

    static void SetReceiveGIToProbes(MeshRenderer renderer)
    {
        var serialized = new SerializedObject(renderer);
        SerializedProperty property = serialized.FindProperty("m_ReceiveGI");
        if (property == null)
            throw new InvalidOperationException("A05 cannot resolve Receive GI on " + renderer.name);
        property.intValue = 2;
        serialized.ApplyModifiedProperties();
    }
}
#endif
