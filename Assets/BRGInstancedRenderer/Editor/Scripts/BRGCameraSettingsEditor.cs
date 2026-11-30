// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    [CustomEditor(typeof(BRGCameraSettings))]
    [CanEditMultipleObjects]
    internal class BRGCameraSettingsEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            BRGInspectorGUI.DrawDocLink(BRGCameraSettings.DocumentationUrl);
            DrawDefaultInspector();
        }
    }
}
