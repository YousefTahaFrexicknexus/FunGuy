#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Trunk-only EditorOnly renderers contribute GI during Edit Mode APV bakes.
/// They are omitted from player builds by their EditorOnly tag; hide them
/// during Editor Play Mode too, so the original tree renders and casts shadows
/// without an extra, duplicate bark-only shadow pass.
/// </summary>
[InitializeOnLoad]
public static class FunGuyAPVTrunkProxyPlayGuard
{
    const string AuthoredScenePath = "Assets/_Game/Scenes/MushroomRunnerAuthoredCoursePrototype.unity";
    const string TrunkProxyName = "__APV_BarkOnly_StaticGI";

    static FunGuyAPVTrunkProxyPlayGuard()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.EnteredPlayMode)
        {
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != AuthoredScenePath)
        {
            return;
        }

        MeshRenderer[] renderers = Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (MeshRenderer renderer in renderers)
        {
            if (renderer.gameObject.scene != scene || renderer.name != TrunkProxyName || renderer.gameObject.tag != "EditorOnly")
            {
                continue;
            }

            renderer.enabled = false;
        }
    }
}
#endif
