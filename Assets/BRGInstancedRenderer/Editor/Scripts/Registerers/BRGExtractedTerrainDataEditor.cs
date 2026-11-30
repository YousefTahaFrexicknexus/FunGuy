// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using System;
using UnityEditor;
using UnityEngine;

namespace BRGInstancedRenderer.Editor
{
    [CustomEditor(typeof(BRGExtractedTerrainData))]
    internal class BRGExtractedTerrainDataEditor : UnityEditor.Editor
    {
        private SerializedProperty _propSourceTerrainData;

        private void OnEnable()
        {
            _propSourceTerrainData = serializedObject.FindProperty("sourceTerrainData");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var asset = (BRGExtractedTerrainData)target;

            if (_propSourceTerrainData != null)
            {
                EditorGUILayout.PropertyField(_propSourceTerrainData, new GUIContent("Source Terrain Data",
                    "Editor-only; dropped from player builds so this asset never pulls TerrainData into them."));
            }
            else
            {
                EditorGUILayout.HelpBox("sourceTerrainData not found - the runtime assembly is out of date.",
                                        MessageType.Error);
            }

            EditorGUILayout.Space();
            DrawPayloadStatus(asset);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Sections", EditorStyles.boldLabel);
            DrawDetailSection(asset);
            DrawTreeSection(asset);
            DrawGridSection(asset, BRGExtractedTerrainData.Section.Holes, "Holes");
            DrawGridSection(asset, BRGExtractedTerrainData.Section.Heightmap, "Heightmap");

            EditorGUILayout.Space();
            DrawClearCacheButton(asset);
            DrawSavedPayloadWarning(asset);

            serializedObject.ApplyModifiedProperties();
        }

        // shared with TerrainBRGRegistererEditor so the two inspectors cannot disagree about the same asset
        internal static void DrawPayloadStatus(BRGExtractedTerrainData asset)
        {
            EditorGUILayout.LabelField("Payloads", EditorStyles.boldLabel);

            int serialized = asset.payload != null ? asset.payload.Length : 0;
            var editorBytes = asset.EditorPayload;
            int cached = editorBytes != null ? editorBytes.Length : 0;

            EditorGUILayout.LabelField("Serialized", serialized > 0
                ? $"{BRGInstancedRendererConfig.FormatBytes(serialized)}"
                : "none");
            EditorGUILayout.LabelField("Editor cache", cached > 0
                ? $"{BRGInstancedRendererConfig.FormatBytes(cached)} in {asset.EditorSectionCount} sections"
                : "none");
        }

        internal static void DrawClearCacheButton(BRGExtractedTerrainData asset)
        {
            using (new EditorGUI.DisabledScope(asset.EditorSectionCount == 0))
            {
                if (GUILayout.Button("Clear Editor Cache"))
                    asset.InvalidateEditorCache();
            }
        }

        internal static void DrawSavedPayloadWarning(BRGExtractedTerrainData asset)
        {
            if (asset.payload == null || asset.payload.Length == 0) return;

            EditorGUILayout.HelpBox("This asset carries a saved payload, which is what a bake produces. Keep it "
                                    + "out of version control - it duplicates data already in the TerrainData.",
                                    MessageType.Info);
            if (GUILayout.Button("Clear Saved Payload"))
                BRGExtractedTerrainDataBaker.Clear(asset);
        }

        private static void DrawDetailSection(BRGExtractedTerrainData asset)
        {
            if (!asset.TryGetSection(BRGExtractedTerrainData.Section.DetailLayers, out int offset, out int length)
                || length < TerrainBRGRegisterer.kSectionHeader)
            {
                EditorGUILayout.LabelField("Detail layers", "absent");
                return;
            }

            var p = asset.Payload;
            int detRes = (int)BitConverter.ToUInt32(p, offset);
            int layerCount = (int)BitConverter.ToUInt32(p, offset + 4);
            ulong mask = BitConverter.ToUInt64(p, offset + 8);

            int painted = 0;
            for (int l = 0; l < layerCount && l < 64; l++)
                if ((mask & (1ul << l)) != 0) painted++;

            EditorGUILayout.LabelField("Detail layers",
                $"{detRes} x {detRes}, {painted} of {layerCount} painted, {BRGInstancedRendererConfig.FormatBytes(length)}");
        }

        private static void DrawTreeSection(BRGExtractedTerrainData asset)
        {
            if (!asset.TryGetSection(BRGExtractedTerrainData.Section.TreeChunks, out int offset, out int length)
                || length < TerrainBRGRegisterer.kTreeSectionHeader)
            {
                EditorGUILayout.LabelField("Trees", "absent");
                return;
            }

            var p = asset.Payload;
            int instanceCount = (int)BitConverter.ToUInt32(p, offset);
            int cellCount = (int)BitConverter.ToUInt32(p, offset + 4);
            float chunkSize = BitConverter.ToSingle(p, offset + 8);

            EditorGUILayout.LabelField("Trees",
                $"{instanceCount:N0} instances in {cellCount} cells ({chunkSize:0}m), {BRGInstancedRendererConfig.FormatBytes(length)}");
        }

        private static void DrawGridSection(BRGExtractedTerrainData asset, BRGExtractedTerrainData.Section id,
                                            string label)
        {
            if (!asset.TryGetSection(id, out int offset, out int length)
                || length < TerrainBRGRegisterer.kSectionHeader)
            {
                EditorGUILayout.LabelField(label, "absent");
                return;
            }

            int res = (int)BitConverter.ToUInt32(asset.Payload, offset);
            EditorGUILayout.LabelField(label, $"{res} x {res}, {BRGInstancedRendererConfig.FormatBytes(length)}");
        }
    }
}
