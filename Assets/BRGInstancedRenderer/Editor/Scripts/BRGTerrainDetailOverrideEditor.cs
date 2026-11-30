// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    [CustomEditor(typeof(BRGTerrainDetailOverride))]
    [CanEditMultipleObjects]
    internal class BRGTerrainDetailOverrideEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            BRGInspectorGUI.DrawDocLink(BRGTerrainDetailOverride.DocumentationUrl);
            DrawDefaultInspector();
        }
    }
}
