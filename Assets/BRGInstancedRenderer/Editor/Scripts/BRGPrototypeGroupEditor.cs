// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    [CustomEditor(typeof(BRGPrototypeGroup))]
    [CanEditMultipleObjects]
    internal class BRGPrototypeGroupEditor : UnityEditor.Editor
    {
        static readonly GUIContent s_UseCasterDistanceCulling = new GUIContent("Use Shadow Caster Distance Culling");
        static readonly GUIContent s_UseSceneShadowDistance = new GUIContent("Use Scene Shadow Distance");
        static readonly GUIContent s_MaxShadowDistance = new GUIContent("Max Shadow Distance");
        static readonly GUIContent s_ImproperFrustumCull = new GUIContent("Lossy Shadow Frustum Culling",
            "Drop shadow casters once their bounds leave the camera frustum.");
        static readonly GUIContent s_ImproperFrustumPadding = new GUIContent("Padding");

        private SerializedProperty _propUseShadowCasterDistanceCulling;
        private SerializedProperty _propUseSceneShadowDistance;
        private SerializedProperty _propMaxShadowDistance;
        private SerializedProperty _propUseImproperShadowFrustumCulling;
        private SerializedProperty _propImproperShadowFrustumPadding;
        private SerializedProperty _propUseLossyShadowOcclusionCulling;
        private SerializedProperty _propLossyShadowOcclusionCullingBoundsSizeMultiplier;

        private void OnEnable()
        {
            _propUseShadowCasterDistanceCulling = serializedObject.FindProperty("useShadowCasterDistanceCulling");
            _propUseSceneShadowDistance = serializedObject.FindProperty("useSceneShadowDistance");
            _propMaxShadowDistance = serializedObject.FindProperty("maxShadowDistance");
            _propUseImproperShadowFrustumCulling = serializedObject.FindProperty("useImproperShadowFrustumCulling");
            _propImproperShadowFrustumPadding = serializedObject.FindProperty("improperShadowFrustumPadding");
            _propUseLossyShadowOcclusionCulling = serializedObject.FindProperty("useLossyShadowOcclusionCulling");
            _propLossyShadowOcclusionCullingBoundsSizeMultiplier = serializedObject.FindProperty("lossyShadowOcclusionCullingBoundsSizeMultiplier");
        }

        // the runtime block below reads live fields, not serialized ones
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            BRGInspectorGUI.DrawScriptField(serializedObject);
            BRGInspectorGUI.DrawDocLink(BRGPrototypeGroup.DocumentationUrl);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Lossy Shadow Culling", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                "These options are best for prototypes that cast short shadows, like grass and other details. " +
                "Read the tooltips of each option for more info.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(2);

            EditorGUILayout.PropertyField(_propUseShadowCasterDistanceCulling, s_UseCasterDistanceCulling);
            using (new EditorGUI.DisabledScope(!_propUseShadowCasterDistanceCulling.boolValue))
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(_propUseSceneShadowDistance, s_UseSceneShadowDistance);
                using (new EditorGUI.DisabledScope(_propUseSceneShadowDistance.boolValue))
                    EditorGUILayout.PropertyField(_propMaxShadowDistance, s_MaxShadowDistance);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(8);
            EditorGUILayout.PropertyField(_propUseImproperShadowFrustumCulling, s_ImproperFrustumCull);
            using (new EditorGUI.DisabledScope(!_propUseImproperShadowFrustumCulling.boolValue))
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(_propImproperShadowFrustumPadding, s_ImproperFrustumPadding);
                EditorGUI.indentLevel--;
            }
            if (_propUseImproperShadowFrustumCulling.boolValue)
            {
                EditorGUILayout.HelpBox(
                    "Casters outside the padded camera frustum stop casting entirely, so large prototypes " +
                    "with long shadows visibly lose them. Worst at low sun angles and when the camera " +
                    "rotates quickly.",
                    MessageType.Warning);
            }
            EditorGUILayout.Space(8);
            EditorGUILayout.PropertyField(_propUseLossyShadowOcclusionCulling);
            using (new EditorGUI.DisabledScope(!_propUseLossyShadowOcclusionCulling.boolValue))
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(_propLossyShadowOcclusionCullingBoundsSizeMultiplier);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.EndVertical();

            // lodBias / density / forceDisableShadows are runtime-only, so there is nothing to author
            if (Application.isPlaying && targets.Length == 1)
            {
                var group = (BRGPrototypeGroup)target;
                EditorGUILayout.Space(4);
                EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                EditorGUILayout.LabelField("Runtime Values", EditorStyles.boldLabel);
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.FloatField("LOD Bias", group.lodBias);
                    EditorGUILayout.FloatField("Density", group.density);
                    EditorGUILayout.Toggle("Shadows Disabled", group.forceDisableShadows);
                }
                EditorGUILayout.EndVertical();
            }

            serializedObject.ApplyModifiedProperties();
        }
    }
}
