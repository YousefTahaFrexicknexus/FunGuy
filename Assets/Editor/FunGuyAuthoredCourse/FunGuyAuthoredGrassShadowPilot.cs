#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Reversible Editor-only grass shadow profiling pilot in the isolated authored course.
/// No source prefabs, baked GI data, materials, or player builds are modified.
/// </summary>
[InitializeOnLoad]
public static class FunGuyAuthoredGrassShadowPilot
{
    const string ScenePath = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    const string MenuPath = "Tools/FunGuy/Authored Course/Profiling/Enable Grass Shadow Pilot";
    const double PollInterval = 0.35d;

    static readonly Dictionary<Renderer, ShadowCastingMode> originalModes = new();
    static readonly List<Renderer> destroyed = new();

    static GameObject authoredRoot;
    static bool isEnabled;
    static int totalChanged;
    static double nextPoll;

    public static bool IsEnabled => isEnabled;
    public static int TrackedRendererCount => originalModes.Count;

    static FunGuyAuthoredGrassShadowPilot()
    {
        EditorApplication.update -= OnEditorUpdate;
        EditorApplication.update += OnEditorUpdate;

        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

        AssemblyReloadEvents.beforeAssemblyReload -= RestoreAndDisable;
        AssemblyReloadEvents.beforeAssemblyReload += RestoreAndDisable;
    }

    [MenuItem(MenuPath)]
    static void Toggle()
    {
        SetEnabled(!isEnabled);
    }

    [MenuItem(MenuPath, true)]
    static bool ValidateToggle()
    {
        Menu.SetChecked(MenuPath, isEnabled);
        return isEnabled || CanRun();
    }

    public static bool SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            RestoreAndDisable();
            return true;
        }

        if (!CanRun())
        {
            Debug.LogWarning("[G06 Grass Shadows] Open the isolated authored course in Play Mode first.");
            return false;
        }

        if (isEnabled)
        {
            return true;
        }

        isEnabled = true;
        totalChanged = 0;
        nextPoll = 0d;
        ScanGrassRenderers();
        Menu.SetChecked(MenuPath, true);
        Debug.Log("[G06 Grass Shadows] Pilot ON; temporarily disabled casting for " +
                  originalModes.Count + " grass renderers.");
        return true;
    }

    public static string GetStatus()
    {
        int activeGrass = 0;
        int activeCasters = 0;
        GameObject root = GetAuthoredRoot();

        if (root != null)
        {
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    !IsGrassRenderer(renderer))
                {
                    continue;
                }

                activeGrass++;
                if (renderer.shadowCastingMode != ShadowCastingMode.Off)
                {
                    activeCasters++;
                }
            }
        }

        return "enabled=" + isEnabled + " tracked=" + originalModes.Count +
               " totalChanged=" + totalChanged + " activeGrass=" + activeGrass +
               " activeGrassCasters=" + activeCasters;
    }

    static bool CanRun()
    {
        return Application.isPlaying &&
               !EditorApplication.isCompiling &&
               SceneManager.GetActiveScene().path == ScenePath;
    }

    static GameObject GetAuthoredRoot()
    {
        if (!CanRun())
        {
            return null;
        }

        if (authoredRoot != null && authoredRoot.scene.path == ScenePath)
        {
            return authoredRoot;
        }

        authoredRoot = GameObject.Find("AuthoredEnvironment");
        if (authoredRoot == null || authoredRoot.scene.path != ScenePath)
        {
            authoredRoot = null;
        }

        return authoredRoot;
    }

    static bool IsGrassRenderer(Renderer renderer)
    {
        if (renderer.name == "__APV_BarkOnly_StaticGI" || renderer.gameObject.CompareTag("EditorOnly"))
        {
            return false;
        }

        if (renderer.name.IndexOf("grass", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        foreach (Material material in renderer.sharedMaterials)
        {
            if (material != null && material.shader != null &&
                material.shader.name.IndexOf("grass", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    static void OnEditorUpdate()
    {
        if (!isEnabled)
        {
            return;
        }

        if (!CanRun())
        {
            RestoreAndDisable();
            return;
        }

        if (EditorApplication.timeSinceStartup < nextPoll)
        {
            return;
        }

        nextPoll = EditorApplication.timeSinceStartup + PollInterval;
        ScanGrassRenderers();
    }

    static void ScanGrassRenderers()
    {
        PruneDestroyed();
        GameObject root = GetAuthoredRoot();
        if (root == null)
        {
            return;
        }

        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || originalModes.ContainsKey(renderer) ||
                !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                renderer.shadowCastingMode == ShadowCastingMode.Off || !IsGrassRenderer(renderer))
            {
                continue;
            }

            originalModes.Add(renderer, renderer.shadowCastingMode);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            totalChanged++;
        }
    }

    static void PruneDestroyed()
    {
        destroyed.Clear();
        foreach (KeyValuePair<Renderer, ShadowCastingMode> entry in originalModes)
        {
            if (entry.Key == null)
            {
                destroyed.Add(entry.Key);
            }
        }

        foreach (Renderer renderer in destroyed)
        {
            originalModes.Remove(renderer);
        }

        destroyed.Clear();
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode ||
            state == PlayModeStateChange.EnteredEditMode)
        {
            RestoreAndDisable();
        }
    }

    static void RestoreAndDisable()
    {
        foreach (KeyValuePair<Renderer, ShadowCastingMode> entry in originalModes)
        {
            if (entry.Key != null)
            {
                entry.Key.shadowCastingMode = entry.Value;
            }
        }

        originalModes.Clear();
        destroyed.Clear();
        authoredRoot = null;
        isEnabled = false;
        nextPoll = 0d;
        Menu.SetChecked(MenuPath, false);
    }
}
#endif
