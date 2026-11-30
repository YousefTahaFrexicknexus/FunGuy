#if UNITY_6000_4_OR_NEWER
using UnityEditor;
using UnityEngine.UIElements;

namespace BRGInstancedRenderer.Editor
{
    // "clear" on tracked shaders, in either window below, resets compute shader state (6000.4+) and raises no event
    [InitializeOnLoad]
    static class BRGComputeStateGuard
    {
        static BRGComputeStateGuard()
        {
            EditorWindow.windowFocusChanged += WatchFocusedWindow;
            EditorApplication.delayCall += WatchFocusedWindow;
        }

        static void WatchFocusedWindow()
        {
            var window = EditorWindow.focusedWindow;
            if (window == null) return;
            string type = window.GetType().Name;
            if (type != "ProjectSettingsWindow" && type != "BuildProfileWindow") return;

            var root = window.rootVisualElement;
            root.UnregisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            root.RegisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
        }

        static void OnClick(ClickEvent evt)
        {
            if (BRGRenderer.HasInstance) BRGRenderer.Instance.InvalidateBufferBindings();
        }
    }
}
#endif
