#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Optional, Editor-only coin shadow A/B pilot for the isolated authored course.
/// Never edits source prefabs, assets, scene serialization, or player builds.
/// Handles newly spawned and pooled coin bundles and restores all original modes.
/// </summary>
[InitializeOnLoad]
public static class FunGuyAuthoredCoinShadowPilot
{
    const string ScenePath = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    const string MenuPath = "Tools/FunGuy/Authored Course/Profiling/Enable Coin Shadow Pilot";
    const string CoinNamePrefix = "bundle of coins";
    const double PollSeconds = 0.15;

    static readonly Dictionary<Renderer, ShadowCastingMode> originalModes = new();
    static readonly List<Renderer> destroyedRenderers = new();
    static bool isEnabled;
    static double nextPoll;
    static int totalChanged;

    public static bool IsEnabled => isEnabled;
    public static int TrackedRendererCount => originalModes.Count;
    public static int TotalChangedSinceEnabled => totalChanged;

    static FunGuyAuthoredCoinShadowPilot()
    {
        EditorApplication.update -= OnEditorUpdate;
        EditorApplication.update += OnEditorUpdate;
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        AssemblyReloadEvents.beforeAssemblyReload -= DisableAndRestore;
        AssemblyReloadEvents.beforeAssemblyReload += DisableAndRestore;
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

    public static bool SetEnabled(bool value)
    {
        if (!value)
        {
            DisableAndRestore();
            return true;
        }

        if (!CanRun())
        {
            Debug.LogWarning("[G02 Coin Shadows] Only available in Play Mode in the authored prototype.");
            return false;
        }

        if (isEnabled)
        {
            return true;
        }

        isEnabled = true;
        totalChanged = 0;
        nextPoll = 0;
        ScanCoinRenderers();
        Menu.SetChecked(MenuPath, true);
        Debug.Log("[G02 Coin Shadows] Pilot ON; applied to " + originalModes.Count +
                  " coin renderers (including inactive pooled instances).");
        return true;
    }

    public static string GetStatus()
    {
        int activeCoins = 0;
        int shadowedCoins = 0;
        Transform root = GetCoinRoot();
        if (root != null)
        {
            foreach (Transform coin in root)
            {
                if (!coin.name.StartsWith(CoinNamePrefix, StringComparison.OrdinalIgnoreCase) ||
                    !coin.gameObject.activeInHierarchy)
                {
                    continue;
                }

                foreach (Renderer renderer in coin.GetComponentsInChildren<Renderer>(true))
                {
                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy)
                    {
                        continue;
                    }

                    activeCoins++;
                    if (renderer.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        shadowedCoins++;
                    }
                }
            }
        }

        return "enabled=" + isEnabled + " tracked=" + originalModes.Count +
               " totalChanged=" + totalChanged + " activeCoinRenderers=" + activeCoins +
               " activeCoinShadowCasters=" + shadowedCoins;
    }

    static bool CanRun()
    {
        return Application.isPlaying &&
               !EditorApplication.isCompiling &&
               SceneManager.GetActiveScene().path == ScenePath;
    }

    static Transform GetCoinRoot()
    {
        if (!CanRun())
        {
            return null;
        }

        GameObject root = GameObject.Find("GeneratedMushrooms");
        if (root == null || root.scene.path != ScenePath ||
            root.transform.parent == null || root.transform.parent.name != "_Runtime")
        {
            return null;
        }

        return root.transform;
    }

    static void OnEditorUpdate()
    {
        if (!isEnabled)
        {
            return;
        }

        if (!CanRun())
        {
            DisableAndRestore();
            return;
        }

        if (EditorApplication.timeSinceStartup < nextPoll)
        {
            return;
        }

        nextPoll = EditorApplication.timeSinceStartup + PollSeconds;
        ScanCoinRenderers();
    }

    static void ScanCoinRenderers()
    {
        PruneDestroyedRenderers();
        Transform root = GetCoinRoot();
        if (root == null)
        {
            return;
        }

        // Runtime children include both active spawned coins and inactive pool members.
        foreach (Transform child in root)
        {
            if (!child.name.StartsWith(CoinNamePrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (Renderer renderer in child.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || originalModes.ContainsKey(renderer) ||
                    renderer.shadowCastingMode == ShadowCastingMode.Off)
                {
                    continue;
                }

                originalModes.Add(renderer, renderer.shadowCastingMode);
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                totalChanged++;
            }
        }
    }

    static void PruneDestroyedRenderers()
    {
        // Course resets can destroy old runtime coins. Never retain stale renderer references.
        destroyedRenderers.Clear();
        foreach (KeyValuePair<Renderer, ShadowCastingMode> entry in originalModes)
        {
            if (entry.Key == null)
            {
                destroyedRenderers.Add(entry.Key);
            }
        }

        foreach (Renderer renderer in destroyedRenderers)
        {
            originalModes.Remove(renderer);
        }

        destroyedRenderers.Clear();
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode ||
            state == PlayModeStateChange.EnteredEditMode)
        {
            DisableAndRestore();
        }
    }

    static void DisableAndRestore()
    {
        foreach (KeyValuePair<Renderer, ShadowCastingMode> entry in originalModes)
        {
            if (entry.Key != null)
            {
                entry.Key.shadowCastingMode = entry.Value;
            }
        }

        originalModes.Clear();
        destroyedRenderers.Clear();
        isEnabled = false;
        nextPoll = 0;
        Menu.SetChecked(MenuPath, false);
    }
}
#endif
