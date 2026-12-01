#if UNITY_EDITOR || (DEVELOPMENT_BUILD && UNITY_STANDALONE_WIN)
using System;
using System.Collections;
using System.Reflection;
using Unity.Cinemachine;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Prototype-scene developer starts. In Windows Development players requires -funguy-authored-profile.
/// The streamed grid advances from real Z0. Late rows use a fixed seed on its
/// existing non-serialized System.Random in this Editor prototype only.
/// No source profile, prefab or serialized asset reference is changed.
/// </summary>
[DisallowMultipleComponent]
public sealed class AuthoredCourseDevStarts : MonoBehaviour
{
    public enum Point
    {
        Hammock = 0,
        BeforeSpring = 1,
        AfterSpring = 2,
        SpringMain = 3,
        BeforeFall = 4,
        AfterFall = 5,
        FallMain = 6,
        BeforeLateSwamp = 7,
        AfterLateSwamp = 8,
        LateSwampMain = 9,
        NearFinale = 10
    }

    public const string PrototypeScene = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";

    [Header("Prototype developer start")]
    [SerializeField] Point startupPoint = Point.Hammock;
    [SerializeField, Tooltip("Only applies when startupPoint is not Hammock. Never changes production launch.")]
    bool applySelectedPointAfterWarmup = false;
    [SerializeField, Min(1)] int deterministicGridSeed = 1337;
    [SerializeField, Range(5f, 150f)]
    float gridAdvancePerFrame = 50f;
    [SerializeField, Range(8f, 28f)]
    float airborneSpawnHeight = 16f;
    [SerializeField, Range(0f, 30f)]
    float initialForwardVelocity = 18f;
    [SerializeField, Range(-5f, 8f)]
    float initialVerticalVelocity = 2f;

    // Only the non-serialized runtime RNG is seeded for developer preview rows.
    readonly static FieldInfo GridProfileField = typeof(GridCourseStreamer).GetField(
        "generationProfile", BindingFlags.Instance | BindingFlags.NonPublic);
    readonly static FieldInfo GridRandomField = typeof(GridCourseStreamer).GetField(
        "random", BindingFlags.Instance | BindingFlags.NonPublic);
    readonly static FieldInfo GridEmptyMushroomField = typeof(GridCourseStreamer).GetField(
        "consecutiveEmptyMushroomRows", BindingFlags.Instance | BindingFlags.NonPublic);
    readonly static FieldInfo GridEmptyCoinField = typeof(GridCourseStreamer).GetField(
        "consecutiveEmptyCoinRows", BindingFlags.Instance | BindingFlags.NonPublic);

    RunFlowCoordinator flow;
    BlockSpawner blockSpawner;
    AuthoredFixedEnvironmentProvider provider;
    GridCourseStreamer grid;
    MushroomRunnerPlayer player;
    HammockSlingshot hammock;
    DistanceScoreManager score;
    CinemachineCamera virtualCamera;
    Camera gameplayCamera;
    GridCourseGenerationProfile originalGridProfile;
    GameObject cursor;
    Coroutine routine;
    Point lastAppliedPoint;
    bool ready;
    bool preparing;
    int completedStarts;
    int lastSeed;

    public bool IsReady => ready && !preparing;
    public bool IsPreparing => preparing;
    public Point LastAppliedPoint => lastAppliedPoint;
    public int CompletedStarts => completedStarts;
    public int LastAppliedSeed => lastSeed;
    public float CurrentPlayerZ => player != null ? player.transform.position.z : float.NaN;
    public float GridReadyEndZ => grid != null ? grid.RequiredEnvironmentEndZ : float.NaN;
    public string LastStatus { get; private set; } = "Not running";
    public static float StartZ(Point point)
    {
        switch (point)
        {
            case Point.BeforeSpring: return 465f;
            case Point.AfterSpring: return 495f;
            case Point.SpringMain: return 815f;
            case Point.BeforeFall: return 1105f;
            case Point.AfterFall: return 1135f;
            case Point.FallMain: return 1450f;
            case Point.BeforeLateSwamp: return 1745f;
            case Point.AfterLateSwamp: return 1785f;
            case Point.LateSwampMain: return 1955f;
            case Point.NearFinale: return 2284f;
            default: return -0.4f;
        }
    }

    void OnEnable()
    {
        MushroomRunnerEvents.RunReset += HandleRunReset;
    }

    void HandleRunReset(RunLifecycleEvent e)
    {
        // Our own deliberate reset is part of building a requested dev start.
        // An external death/retry takes the player back to the normal hammock;
        // do not leave a misleading "dev start ready" state behind.
        if (e.Player != player || preparing) return;
        ready = false;
        lastAppliedPoint = Point.Hammock;
        LastStatus = "Gameplay reset: returned to hammock; choose a dev start again";
    }

    void Awake()
    {
#if !UNITY_EDITOR
        if (!Array.Exists(Environment.GetCommandLineArgs(), a => a == "-funguy-authored-profile") ||
            gameObject.scene.path != PrototypeScene)
        {
            enabled = false;
            return;
        }
#endif
        if (!AuthoredFixedEnvironmentProvider.IsIsolatedCourseScene(gameObject.scene.path))
        {
            enabled = false;
            Debug.LogError("[AuthoredCourseDevStarts] Editor dev starts cannot run outside the isolated prototype.", this);
            return;
        }
        flow = FindFirstObjectByType<RunFlowCoordinator>(FindObjectsInactive.Include);
        blockSpawner = FindFirstObjectByType<BlockSpawner>(FindObjectsInactive.Include);
        grid = FindFirstObjectByType<GridCourseStreamer>(FindObjectsInactive.Include);
        player = FindFirstObjectByType<MushroomRunnerPlayer>(FindObjectsInactive.Include);
        hammock = FindFirstObjectByType<HammockSlingshot>(FindObjectsInactive.Include);
        score = FindFirstObjectByType<DistanceScoreManager>(FindObjectsInactive.Include);
        virtualCamera = FindFirstObjectByType<CinemachineCamera>(FindObjectsInactive.Include);
        if (GridProfileField == null || GridRandomField == null ||
            GridEmptyMushroomField == null || GridEmptyCoinField == null || grid == null ||
            flow == null || blockSpawner == null || player == null || hammock == null ||
            virtualCamera == null || score == null ||
            !(provider = blockSpawner.GetComponent<AuthoredFixedEnvironmentProvider>()))
        {
            enabled = false;
            Debug.LogError("[AuthoredCourseDevStarts] Required prototype components or grid profile reflection field missing.", this);
            return;
        }
        originalGridProfile = GridProfileField.GetValue(grid) as GridCourseGenerationProfile;
        if (originalGridProfile == null)
        {
            enabled = false;
            Debug.LogError("[AuthoredCourseDevStarts] Original generated-grid profile missing.", this);
            return;
        }
        var cameraGO = GameObject.Find("Camera");
        gameplayCamera = cameraGO != null ? cameraGO.GetComponent<Camera>() : null;
    }

    IEnumerator Start()
    {
        if (!isActiveAndEnabled || !applySelectedPointAfterWarmup || startupPoint == Point.Hammock)
            yield break;
        while (isActiveAndEnabled && !flow.IsStartupReady)
            yield return null;
        if (isActiveAndEnabled)
            RequestStart(startupPoint);
    }

    /// <summary>Explicit Editor-only point request. Ordinary input and launch remain unchanged otherwise.</summary>
    public bool RequestStart(Point point)
    {
        if (!Application.isPlaying || !AuthoredFixedEnvironmentProvider.IsIsolatedCourseScene(gameObject.scene.path) ||
            !enabled || GridProfileField == null || GridRandomField == null ||
            GridEmptyMushroomField == null || GridEmptyCoinField == null)
        {
            LastStatus = "REFUSED: not active in the exact prototype Play Mode";
            return false;
        }
        CancelPreparation();
        ready = false;
        preparing = true;
        routine = StartCoroutine(ApplyStart(point));
        return true;
    }

    void SeedRuntimeGridForLateRows()
    {
        if (grid == null || originalGridProfile == null || GridRandomField == null)
            throw new InvalidOperationException("Missing grid or its runtime random generator.");
        // The original 48 starting rows are built by the unchanged reset.
        // All dev points start after Z465, beyond those original rows.
        // The following rows come from this private per-run RNG, not an asset.
        GridRandomField.SetValue(grid, new System.Random(deterministicGridSeed));
        // These consecutive-empty-row counters are also run-local RNG state.
        // The unmodified randomized first 48 rows must not affect developer
        // placement from Z465 onward or shift later rows between repetitions.
        GridEmptyMushroomField.SetValue(grid, 0);
        GridEmptyCoinField.SetValue(grid, 0);
        lastSeed = deterministicGridSeed;
    }

    IEnumerator ApplyStart(Point point)
    {
        LastStatus = "Preparing " + point;
        float expectedZ = StartZ(point);
        if (point != Point.Hammock && (expectedZ < 0 || expectedZ > 2300f))
        {
            LastStatus = "REFUSED: invalid dev start";
            preparing = false;
            yield break;
        }

        // A manual request can arrive before world warmup; never touch grid early.
        while (enabled && !flow.IsStartupReady)
            yield return null;
        if (!enabled)
            yield break;
        if (!provider.IsEnvironmentReady || !blockSpawner.IsAuthoredFixedMode ||
            provider.SegmentCount != 15)
        {
            LastStatus = "REFUSED: fixed scene colliders not ready";
            preparing = false;
            yield break;
        }

        // Stop at true start: restore the regular run, profile, camera, hammock and score.
        if (point == Point.Hammock)
        {
            GameplayEvents.GameplayReset?.Invoke();
            lastSeed = 0;
            lastAppliedPoint = Point.Hammock;
            completedStarts++;
            ready = true;
            preparing = false;
            LastStatus = "Restored original hammock start";
            routine = null;
            yield break;
        }

        // Run the original reset, then seed ONLY GridCourseStreamer's
        // non-serialized System.Random for the late rows created by dev streaming.
        GameplayEvents.GameplayReset?.Invoke();
        SeedRuntimeGridForLateRows();
        if (!flow.IsStartupReady || !hammock.IsHolding ||
            grid.ActiveSliceCount <= 0 || !provider.IsEnvironmentReady)
        {
            LastStatus = "REFUSED: reset did not restore player, grid and hammock";
            preparing = false;
            yield break;
        }

        cursor = new GameObject("__AuthoredCourseDevGridCursor");
        cursor.hideFlags = HideFlags.HideAndDontSave;
        cursor.transform.position = new Vector3(0f, 0f, 0f);
        grid.SetStreamingTarget(cursor.transform);
        blockSpawner.SetStreamingTarget(cursor.transform);

        float z = 0f;
        while (z < expectedZ)
        {
            if (!enabled || !Application.isPlaying) yield break;
            z = Mathf.Min(expectedZ, z + gridAdvancePerFrame);
            cursor.transform.position = new Vector3(0f, 0f, z);
            blockSpawner.EnsureSpawnedThrough(grid.RequiredEnvironmentEndZ);
            blockSpawner.UpdateStreaming();
            grid.UpdateStreaming();
            yield return null;
        }

        // Run starter invokes all standard input, camera and HUD transitions.
        Vector3 beforeFollow = player.CameraFollowTarget.position;
        hammock.LaunchImmediately(new Vector3(0f, initialVerticalVelocity, initialForwardVelocity));
        Rigidbody body = player.MovementMotor.rigidBody;
        if (body == null || body.isKinematic)
            throw new InvalidOperationException("Runner motor body did not enter dynamic gameplay");
        Vector3 destination = new Vector3(0f, airborneSpawnHeight, expectedZ);
        player.MovementMotor.ResetMotion(destination, Quaternion.identity);
        body.linearVelocity = new Vector3(0f, initialVerticalVelocity, initialForwardVelocity);

        // No thousands of free points for Z=1785 dev teleport: score has a
        // purpose-built teleport synchronization method.
        score.ResetScore();
        score.SyncPlayerPosition();

        Physics.SyncTransforms();
        Vector3 delta = player.CameraFollowTarget.position - beforeFollow;
        virtualCamera.OnTargetObjectWarped(player.CameraFollowTarget, delta);
        virtualCamera.PreviousStateIsValid = false;
        grid.SetStreamingTarget(player.transform);
        blockSpawner.SetStreamingTarget(player.transform);
        grid.UpdateStreaming();

        DestroyCursor();
        lastAppliedPoint = point;
        completedStarts++;
        ready = true;
        preparing = false;
        routine = null;
        LastStatus = "READY " + point + " Z=" + expectedZ + " grid=" + grid.ActiveSliceCount +
                     " seed=" + lastSeed + " sceneBlocks=" + provider.SegmentCount +
                     " HUDScore=" + score.CurrentScore;
        Debug.Log("[AuthoredCourseDevStarts] " + LastStatus, this);
#if UNITY_EDITOR
        if (gameObject.scene.path == AuthoredFixedEnvironmentProvider.APVTrialScenePath &&
            point == Point.SpringMain)
        {
            EditorApplication.isPaused = true;
            Debug.Log("[A05 APV] Paused the isolated Spring pilot immediately after the valid dev start.", this);
        }
#endif
    }

    void DestroyCursor()
    {
        if (grid != null && player != null) grid.SetStreamingTarget(player.transform);
        if (blockSpawner != null && player != null) blockSpawner.SetStreamingTarget(player.transform);
        if (cursor != null)
        {
            Destroy(cursor);
            cursor = null;
        }
    }

    void CancelPreparation()
    {
        if (routine != null)
        {
            StopCoroutine(routine);
            routine = null;
        }
        DestroyCursor();
        preparing = false;
    }

    void OnDisable()
    {
        MushroomRunnerEvents.RunReset -= HandleRunReset;
        CancelPreparation();
        ready = false;
    }
}
#endif