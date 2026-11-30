// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace BRGInstancedRenderer
{
    [AddComponentMenu("BRG Instanced Renderer/Add Terrain Registerer To All")]
    public class AddTerrainRegistererToAll : MonoBehaviour
    {
    }

#if UNITY_EDITOR
    [CustomEditor(typeof(AddTerrainRegistererToAll))]
    internal class AddTerrainRegistererToAllEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            if (GUILayout.Button("Add TerrainBRGRegisterer To All Terrains", GUILayout.Height(32)))
                Run();
        }

        private static void Run()
        {
#if UNITY_6000_4_OR_NEWER
            var terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include);
#else
            var terrains = Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#endif
            int added = 0, skipped = 0;
            foreach (var t in terrains)
            {
                if (t.TryGetComponent<TerrainBRGRegisterer>(out _)) { skipped++; continue; }
                Undo.AddComponent<TerrainBRGRegisterer>(t.gameObject);
                added++;
            }
            Debug.Log($"[AddTerrainRegistererToAll] Added {added}, skipped {skipped} (already had one).");
        }
    }
#endif
}
#endif
