#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Repeatable Phase 3 fixed-environment assertions. These are Editor menu checks,
/// not a player build or a replacement for full-course input-driven QA.
/// </summary>
public static class FunGuyAuthoredFixedModeTests
{
    const string Prototype = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    const string Finite = "Assets/_Game/Scenes/MushroomRunnerGameplay.unity";
    const string Infinite = "Assets/_Game/Scenes/MushroomRunnerGameplay_Infinite.unity";
    const string ProviderScript = "Assets/_Game/Scripts/Blocks/AuthoredFixedEnvironmentProvider.cs";
    static readonly string EvidenceFolder =
        Path.GetFullPath("work/authored-course-phase3-20261111");

    static int checks;
    static readonly List<string> lines = new List<string>();

    static void StartEvidence(string title)
    {
        checks = 0;
        lines.Clear();
        lines.Add(title);
    }

    static void Check(bool condition, string label)
    {
        if (!condition)
        {
            lines.Add("FAIL " + label);
            throw new InvalidOperationException("[AuthoredFixedModeTests] FAILED: " + label);
        }
        ++checks;
        lines.Add("PASS " + label);
    }

    static string EndEvidence(string file)
    {
        Directory.CreateDirectory(EvidenceFolder);
        lines.Add("PASS checks=" + checks);
        string output = Path.Combine(EvidenceFolder, file);
        File.WriteAllLines(output, lines.ToArray());
        return "PASS " + checks + " checks — " + output;
    }

    static void RequireScene(bool playing)
    {
        Scene active = SceneManager.GetActiveScene();
        Check(active.path == Prototype && active.isLoaded, "Correct isolated prototype scene");
        Check(Application.isPlaying == playing, "Required " + (playing ? "Play" : "Edit") + " Mode");
        if (!playing)
            Check(!active.isDirty, "Scene clean before test");
    }

    public static string RunEditMode()
    {
        StartEvidence("FunGuy R12 EditMode fixed-mode assertions");
        RequireScene(false);
        var spawner = UnityEngine.Object.FindFirstObjectByType<BlockSpawner>(
            FindObjectsInactive.Include);
        var provider = spawner != null
            ? spawner.GetComponent<AuthoredFixedEnvironmentProvider>() : null;
        var grid = UnityEngine.Object.FindFirstObjectByType<GridCourseStreamer>(
            FindObjectsInactive.Include);
        var root = GameObject.Find("AuthoredEnvironment");
        Check(spawner != null && provider != null && grid != null && root != null,
            "Prototype has explicit provider, spawner, grid and root");
        Check(spawner.IsAuthoredFixedMode, "Only explicit marker enables fixed-mode dispatch");
        Check(root.transform.childCount == 15, "15 authored linked instance roots");

        var serialized = new SerializedObject(spawner).FindProperty("blockSequence");
        Check(serialized != null && serialized.arraySize == 15,
            "Original spawner sequence has 15 entries");

        var seen = new HashSet<string>();
        int colliderCount = 0;
        for (int i = 0; i < 15; i++)
        {
            var data = serialized.GetArrayElementAtIndex(i).objectReferenceValue as BlockData;
            var instance = root.transform.GetChild(i);
            string identity = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ACSEG_{0:000}_SRC_{1:00}_Z{2:0000000}_{3:0000000}",
                i, i, i * 160, (i + 1) * 160);
            Check(data != null && data.prefab != null &&
                  instance.name == identity && seen.Add(identity),
                "Stable identity and source data for segment " + i);
            Check(PrefabUtility.IsAnyPrefabInstanceRoot(instance.gameObject) &&
                  PrefabUtility.GetCorrespondingObjectFromSource(instance.gameObject) == data.prefab &&
                  Mathf.Abs(instance.position.z - i * 160) < 0.01f,
                "Linked source and Z position for segment " + i);
            colliderCount += instance.GetComponentsInChildren<Collider>(true).Length;
        }
        Check(colliderCount == 375, "375 prefab-owned colliders retained");

        // In-memory runtime-style test: all public coordinator-facing methods.
        int[] ids = new int[15];
        for (int i = 0; i < 15; i++) ids[i] = root.transform.GetChild(i).GetInstanceID();
        spawner.ResetSpawner();
        spawner.EnsureSpawnedThrough(grid.GenerationEndZ);
        spawner.UpdateStreaming();
        Check(provider.IsEnvironmentReady && spawner.ActiveBlockCount == 15 &&
              spawner.NextSpawnZ == 2400 && spawner.TotalInstancesCreated == 0,
            "Reset/Ensure/Update dispatch to fixed provider without creating blocks");

        List<BlockSpawner.ActiveBlockView> views = new List<BlockSpawner.ActiveBlockView>();
        spawner.CopyActiveBlockViews(views);
        Check(views.Count == 15 && views[14].ZStart == 2240 &&
              views[14].ZEnd == 2400, "Fixed views cover all 15 source positions");

        spawner.ClearSpawnedBlocks();
        Check(!provider.IsEnvironmentReady && root.transform.childCount == 15,
            "Clear does not delete or disable scene-authored prefab instances");
        spawner.ResetSpawner();
        spawner.EnsureSpawnedThrough(2260);
        Check(provider.IsEnvironmentReady && spawner.ActiveBlockCount == 15,
            "Provider readiness returns after clear and reset");

        bool same = true;
        for (int i = 0; i < 15; i++)
            if (root.transform.GetChild(i).GetInstanceID() != ids[i]) same = false;
        Check(same, "Scene prefab instance identity stable across direct calls");

        // Check production scene asset YAML without opening/saving those scenes.
        string guid = AssetDatabase.AssetPathToGUID(ProviderScript);
        Check(!string.IsNullOrEmpty(guid) &&
              !File.ReadAllText(Finite).Contains(guid) &&
              !File.ReadAllText(Infinite).Contains(guid),
            "Finite and Infinite production scene assets have no fixed-mode marker");

        Check(!SceneManager.GetActiveScene().isDirty,
            "No serialized scene changes from Editor dry-run tests");
        return EndEvidence("R12_editmode_fixed_checks.txt");
    }

    public static string RunPlayMode()
    {
        StartEvidence("FunGuy R12 PlayMode fixed-mode assertions");
        RequireScene(true);
        var spawner = UnityEngine.Object.FindFirstObjectByType<BlockSpawner>(
            FindObjectsInactive.Include);
        var provider = spawner != null
            ? spawner.GetComponent<AuthoredFixedEnvironmentProvider>() : null;
        var flow = UnityEngine.Object.FindFirstObjectByType<RunFlowCoordinator>(
            FindObjectsInactive.Include);
        var grid = UnityEngine.Object.FindFirstObjectByType<GridCourseStreamer>(
            FindObjectsInactive.Include);
        var player = UnityEngine.Object.FindFirstObjectByType<MushroomRunnerPlayer>(
            FindObjectsInactive.Include);
        var root = GameObject.Find("AuthoredEnvironment");
        Check(spawner != null && provider != null && flow != null &&
              grid != null && player != null && root != null,
            "Runtime coordinator, provider, player, grid, root and spawner present");
        Check(flow.IsStartupReady && provider.IsEnvironmentReady,
            "Warmup/startup completed with fixed environment ready");
        Check(spawner.IsAuthoredFixedMode && spawner.TotalInstancesCreated == 0 &&
              root.transform.childCount == 15 && spawner.ActiveBlockCount == 15,
            "Fixed prefab count and zero streamed environment allocations");
        Check(grid.ActiveSliceCount == 48,
            "Original generated-grid visible slice count preserved");
        Check(provider.ResetCalls >= 1 && provider.EnsureCalls >= 1 &&
              provider.StreamingCalls >= 1 &&
              provider.LastColliderSyncFrame >= 0,
            "Coordinator used Reset/Ensure/Streaming and collider sync");

        int[] ids = new int[15];
        for (int i = 0; i < 15; i++)
            ids[i] = root.transform.GetChild(i).GetInstanceID();

        int eventCount = 0;
        Action<RunLifecycleEvent> onReset = e =>
        {
            if (e.Player == player) ++eventCount;
        };
        MushroomRunnerEvents.RunReset += onReset;
        try
        {
            for (int cycle = 0; cycle < 3; cycle++)
            {
                int prevEvents = eventCount;
                int prevResets = provider.ResetCalls;
                GameplayEvents.GameplayReset?.Invoke();
                Check(eventCount == prevEvents + 1 &&
                      provider.ResetCalls == prevResets + 1,
                    "Cycle " + cycle + " produces one lifecycle reset and one provider reset");
                Check(provider.LastResetFrame == Time.frameCount &&
                      provider.LastEnsureFrame == Time.frameCount &&
                      provider.LastColliderSyncFrame == Time.frameCount &&
                      grid.ActiveSliceCount > 0,
                    "Cycle " + cycle + " colliders ready before grid and grid rebuilt");
                bool same = root.transform.childCount == 15;
                for (int i = 0; i < 15 && same; i++)
                    if (root.transform.GetChild(i).GetInstanceID() != ids[i])
                        same = false;
                Check(same && spawner.TotalInstancesCreated == 0,
                    "Cycle " + cycle + " retains 15 identical prefab instances without duplication");
            }
        }
        finally { MushroomRunnerEvents.RunReset -= onReset; }

        Check(grid.GenerationEndZ == 2260 && spawner.GenerationEndZ == 2360 &&
              spawner.NextSpawnZ == 2400,
            "Grid endpoint, finite spawner cap and authored geometry remain distinct");
        return EndEvidence("R12_playmode_fixed_checks.txt");
    }

    [MenuItem("Tools/FunGuy/Authored Course/80 Run EditMode Fixed Checks")]
    static void MenuEditMode() { Debug.Log("[Authored Fixed QA] " + RunEditMode()); }

    [MenuItem("Tools/FunGuy/Authored Course/90 Run PlayMode Fixed Checks")]
    static void MenuPlayMode() { Debug.Log("[Authored Fixed QA] " + RunPlayMode()); }

    // Methods return evidence strings for remote Unity checks. Menu wrappers log them.
    [MenuItem("Tools/FunGuy/Authored Course/80 Run EditMode Fixed Checks", true)]
    static bool CanRunEditMode() => !Application.isPlaying &&
                                     SceneManager.GetActiveScene().path == Prototype;

    [MenuItem("Tools/FunGuy/Authored Course/90 Run PlayMode Fixed Checks", true)]
    static bool CanRunPlayMode() => Application.isPlaying &&
                                     SceneManager.GetActiveScene().path == Prototype;
}
#endif
