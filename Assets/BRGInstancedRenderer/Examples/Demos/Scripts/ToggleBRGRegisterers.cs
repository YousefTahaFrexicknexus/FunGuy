using UnityEngine;
using BRGInstancedRenderer;

namespace BRGInstancedRenderer.DemoScenes
{
    public class ToggleBRGRegisterers : MonoBehaviour
    {
        public GameObject BRGEnabledObject;
        public GameObject BRGDisabledObject;

        private bool currentlyEnabled = true;

        public void ToggleBRGIRRendering()
        {
            ToggleAll(!currentlyEnabled);
        }
        
        public void ToggleAll(bool enabled)
        {
            currentlyEnabled = enabled;
#if UNITY_6000_4_OR_NEWER
            var registerers = FindObjectsByType<BRGRegisterer>();
#else
            var registerers = FindObjectsByType<BRGRegisterer>(FindObjectsSortMode.None);
#endif
            foreach (var reg in registerers)
                reg.enabled = enabled;

            if (BRGEnabledObject != null)
                BRGEnabledObject.SetActive(enabled);
            if (BRGDisabledObject != null)
                BRGDisabledObject.SetActive(!enabled);
        }
    }

#if UNITY_EDITOR
    [UnityEditor.CustomEditor(typeof(ToggleBRGRegisterers))]
    public class ToggleBRGRegisterersEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            var toggle = (ToggleBRGRegisterers)target;

            UnityEditor.EditorGUILayout.Space();
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Enable All"))
                    toggle.ToggleAll(true);
                if (GUILayout.Button("Disable All"))
                    toggle.ToggleAll(false);
            }
        }
    }
#endif
}