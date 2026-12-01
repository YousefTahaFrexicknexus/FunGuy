using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Explicit, fail-closed opt-in for the single experimental authored-course scene.
/// Attach ONLY beside the existing BlockSpawner in the authored prototype; no asset
/// dependency or runtime scene lookup changes affect the finite/Infinite production scenes.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(BlockSpawner))]
public sealed class AuthoredFixedEnvironmentProvider : MonoBehaviour
{
    public const string PrototypeScenePath = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    public const string APVTrialScenePath = "Assets/_Game/LightingExperiments/AuthoredCourse/APVTrial/A05_GI_STAGING_NOT_FOR_BAKE.unity";

    public static bool IsIsolatedCourseScene(string scenePath)
    {
        return scenePath == PrototypeScenePath || scenePath == APVTrialScenePath;
    }

    [SerializeField, Tooltip("AuthoredEnvironment root with exactly 15 stable linked segment instances.")]
    private Transform authoredRoot;

    [SerializeField, Min(1)] private int expectedSegmentCount = 15;

    private readonly List<BlockData> validatedSequence = new List<BlockData>();
    private float validatedStart;
    private float authoredEnd;
    private bool initialized;

    public bool IsEnvironmentReady => initialized;
    public int ResetCalls { get; private set; }
    public int EnsureCalls { get; private set; }
    public int StreamingCalls { get; private set; }
    public int LastResetFrame { get; private set; } = -1;
    public int LastEnsureFrame { get; private set; } = -1;
    public int LastColliderSyncFrame { get; private set; } = -1;
    public int SegmentCount => authoredRoot != null ? authoredRoot.childCount : 0;
    public float AuthoredEndZ => authoredEnd;

    private void RequirePrototype()
    {
        if (!IsIsolatedCourseScene(gameObject.scene.path))
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] Refusing fixed mode outside the isolated prototype scene: " +
                gameObject.scene.path);
        if (!isActiveAndEnabled || authoredRoot == null || authoredRoot.gameObject.scene != gameObject.scene)
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] Prototype's fixed root is missing, inactive or in a different scene. " +
                "Refusing fallback streaming and duplicated environment.");
        if (authoredRoot.parent != null || authoredRoot.name != "AuthoredEnvironment" ||
            authoredRoot.position != Vector3.zero ||
            Quaternion.Angle(authoredRoot.rotation, Quaternion.identity) > 0.01f ||
            (authoredRoot.localScale - Vector3.one).sqrMagnitude > 0.00001f)
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] The authored root identity/transform changed.");
    }

    /// <summary>Run in the BlockSpawner.ResetSpawner slot, before any grid raycast.</summary>
    public void ResetFixedEnvironment(IReadOnlyList<BlockData> sequence, float startZ, float finiteLimitZ)
    {
        RequirePrototype();
        if (sequence == null || sequence.Count != expectedSegmentCount ||
            authoredRoot.childCount != expectedSegmentCount ||
            !(finiteLimitZ > 0f) || float.IsNaN(finiteLimitZ) || float.IsInfinity(finiteLimitZ))
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] Sequence/root count or finite endpoint does not match authored manifest.");

        validatedSequence.Clear();
        float z = startZ;
        int activeColliders = 0;
        for (int i = 0; i < expectedSegmentCount; ++i)
        {
            BlockData data = sequence[i];
            if (data == null || data.prefab == null || data.zLength <= 0f ||
                float.IsNaN(data.zLength) || float.IsInfinity(data.zLength))
                throw new InvalidOperationException("[AuthoredFixedEnvironmentProvider] Invalid source at " + i);
            Transform segment = authoredRoot.GetChild(i);
            float end = z + data.zLength;
            string id = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ACSEG_{0:000}_SRC_{1:00}_Z{2:0000000}_{3:0000000}",
                i, i, Mathf.RoundToInt(z), Mathf.RoundToInt(end));
            if (segment.name != id || !segment.gameObject.activeInHierarchy ||
                Vector3.Distance(segment.position, new Vector3(0f, 0f, z)) > 0.01f ||
                Quaternion.Angle(segment.rotation, Quaternion.identity) > 0.01f ||
                (segment.localScale - data.prefab.transform.localScale).sqrMagnitude > 0.0001f)
                throw new InvalidOperationException(
                    "[AuthoredFixedEnvironmentProvider] Authored instance " + i +
                    " mismatch or inactive; expected " + id);

            Collider[] colliders = segment.GetComponentsInChildren<Collider>(true);
            int expectedColliders = data.prefab.GetComponentsInChildren<Collider>(true).Length;
            if (colliders.Length != expectedColliders)
                throw new InvalidOperationException(
                    "[AuthoredFixedEnvironmentProvider] Missing/added collider in authored segment " + i);
            foreach (Collider col in colliders)
                if (col != null && col.enabled && col.gameObject.activeInHierarchy) ++activeColliders;
            validatedSequence.Add(data);
            z = end;
        }
        if (activeColliders < 1 || z < finiteLimitZ)
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] No active colliders or incomplete authored geometry.");
        validatedStart = startZ;
        authoredEnd = z;
        initialized = true;
        ++ResetCalls;
        LastResetFrame = Time.frameCount;
        // Ensure pre-authored terrain/hazard colliders are synchronized before grid raycasts.
        Physics.SyncTransforms();
        LastColliderSyncFrame = Time.frameCount;
    }

    /// <summary>
    /// Existing coordinator requires an EnsureSpawnedThrough call before BuildInitialGrid.
    /// No extra instances are ever created here.
    /// </summary>
    public void EnsureReadyThrough(float z)
    {
        RequirePrototype();
        if (!initialized)
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] Grid requested a fixed environment before ResetFixedEnvironment.");
        if (!(!float.IsNaN(z) && !float.IsInfinity(z)))
            throw new InvalidOperationException("[AuthoredFixedEnvironmentProvider] Requested Z is not finite.");
        if (authoredRoot.childCount != expectedSegmentCount || !authoredRoot.gameObject.activeInHierarchy)
            throw new InvalidOperationException("[AuthoredFixedEnvironmentProvider] Fixed root mutated while playing.");
        if (z > authoredEnd + 0.01f)
            throw new InvalidOperationException(
                "[AuthoredFixedEnvironmentProvider] Requested grid terrain beyond authored end Z=" + authoredEnd);
        ++EnsureCalls;
        LastEnsureFrame = Time.frameCount;
        // Fixed terrain was synced on ResetFixedEnvironment.
        // The existing grid syncs transforms for its own surface-raycast batches.
        // Never resync every Update for all authored environment colliders.
    }

    /// <summary>No-op environment streaming, preserving the 15 permanently authored prefabs.</summary>
    public void UpdateFixedStreaming()
    {
        if (!initialized) return; // Same early-start behavior as the source spawner.
        RequirePrototype();
        ++StreamingCalls;
        if (authoredRoot.childCount != expectedSegmentCount)
            throw new InvalidOperationException("[AuthoredFixedEnvironmentProvider] Fixed segment count changed.");
    }

    public void ClearFixedEnvironment()
    {
        // Do not delete or disable linked scene GameObjects on reset or startup warmup.
        initialized = false;
        validatedSequence.Clear();
    }

    public void CopyFixedViews(List<BlockSpawner.ActiveBlockView> output)
    {
        if (!initialized || output == null) return;
        float z = validatedStart;
        for (int i = 0; i < validatedSequence.Count; i++)
        {
            BlockData data = validatedSequence[i];
            output.Add(new BlockSpawner.ActiveBlockView(
                authoredRoot.GetChild(i).gameObject, data.prefab, i, z, z + data.zLength));
            z += data.zLength;
        }
    }
}
