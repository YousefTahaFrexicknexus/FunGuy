// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

#if !UNITY_SERVER
using UnityEngine;
using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    [CustomEditor(typeof(BRGRegistererExample))]
    internal class BRGRegistererExampleEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var example = (BRGRegistererExample)target;

            EditorGUILayout.Space(8);

            if (!example.AutoRegister)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("Manual Lifecycle", EditorStyles.boldLabel);

                EditorGUILayout.BeginHorizontal();
                EditorGUI.BeginDisabledGroup(example.IsRegistered);
                if (GUILayout.Button("Initialize"))
                    example.ManualInitialize();
                EditorGUI.EndDisabledGroup();

                EditorGUI.BeginDisabledGroup(!example.IsRegistered);
                if (GUILayout.Button("Shutdown"))
                    example.ManualShutdown();
                EditorGUI.EndDisabledGroup();
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.LabelField(
                    example.IsRegistered ? "Status: Registered" : "Status: Not registered",
                    EditorStyles.miniLabel);
                EditorGUILayout.EndVertical();

                EditorGUILayout.Space(4);
            }

            EditorGUI.BeginDisabledGroup(!example.IsRegistered);

            EditorGUILayout.LabelField("Runtime Controls", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Create Grid Chunk"))
                example.CreateGridChunk();
            if (GUILayout.Button("Create Empty Chunk"))
                example.CreateEmptyChunk();
            EditorGUILayout.EndHorizontal();

            EditorGUI.EndDisabledGroup();

            if (example._chunks.Count == 0)
            {
                if (example.IsRegistered)
                    EditorGUILayout.HelpBox("No chunks yet. Create one above.", MessageType.Info);
                else if (example.AutoRegister)
                    EditorGUILayout.HelpBox("Not registered. Enter Play Mode to auto-initialize.", MessageType.Info);
                return;
            }

            int removeIdx = -1;
            for (int i = 0; i < example._chunks.Count; i++)
            {
                var state = example._chunks[i];
                EditorGUILayout.Space(4);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);

                EditorGUILayout.LabelField(
                    $"Chunk {i}  (id={state.link.Id}, instances={state.instanceCount})",
                    EditorStyles.boldLabel);

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Add Instance"))
                    example.AddRandomInstance(i);
                if (GUILayout.Button("Remove Random"))
                    example.RemoveRandomInstance(i);
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Randomize Colors"))
                    example.RandomizeColors(i);
                if (GUILayout.Button("Randomize Scales"))
                    example.RandomizeScales(i);
                EditorGUILayout.EndHorizontal();

                if (GUILayout.Button("Scatter Positions"))
                    example.ScatterInstances(i);

                EditorGUILayout.Space(2);
                GUI.color = new Color(1f, 0.6f, 0.6f);
                if (GUILayout.Button("Delete Chunk"))
                    removeIdx = i;
                GUI.color = Color.white;

                EditorGUILayout.EndVertical();
            }

            if (removeIdx >= 0)
                example.DeleteChunk(removeIdx);
        }
    }
}
#endif
