// Copyright (c) 2026 Milk_Drinker01. All rights reserved.

using UnityEngine;
using UnityEditor;

namespace BRGInstancedRenderer.Editor
{
    /// <summary>
    /// Shared inspector chrome (script field, documentation links) for custom editors.
    /// </summary>
    internal static class BRGInspectorGUI
    {
        private static GUIStyle s_linkStyle;

        // disabled "Script" field, matching Unity's default inspector header
        public static void DrawScriptField(SerializedObject serializedObject)
        {
            EditorGUI.BeginDisabledGroup(true);
            SerializedProperty scriptProp = serializedObject.GetIterator();
            scriptProp.NextVisible(true);
            EditorGUILayout.PropertyField(scriptProp, new GUIContent(scriptProp.displayName, scriptProp.tooltip), true);
            EditorGUI.EndDisabledGroup();
        }

        // primary documentation link, right-aligned, for the top of an inspector
        public static void DrawDocLink(string url, string label = "Online Documentation")
        {
            EnsureStyle();
            var content = new GUIContent(label, "Open the online documentation in your browser.");
            float width = s_linkStyle.CalcSize(content).x;

            var rect = GUILayoutUtility.GetRect(content, s_linkStyle);
            var linkRect = new Rect(rect.xMax - width, rect.y, width, rect.height);
            EditorGUIUtility.AddCursorRect(linkRect, MouseCursor.Link);
            if (GUI.Button(linkRect, content, s_linkStyle))
                Application.OpenURL(url);
        }

        // bold section header with a right-aligned Docs link on the same line
        public static void DrawSectionHeader(string title, string url, string label = "Docs")
        {
            EnsureStyle();
            var content = new GUIContent(label, "Open the online documentation for this section in your browser.");
            float width = s_linkStyle.CalcSize(content).x;

            var rect = EditorGUILayout.GetControlRect();
            var labelRect = new Rect(rect.x, rect.y, rect.width - width, rect.height);
            var linkRect = new Rect(rect.xMax - width, rect.y, width, rect.height);

            EditorGUI.LabelField(labelRect, title, EditorStyles.boldLabel);
            EditorGUIUtility.AddCursorRect(linkRect, MouseCursor.Link);
            if (GUI.Button(linkRect, content, s_linkStyle))
                Application.OpenURL(url);
        }

        // checkbox plus value on one line; the value greys out when the checkbox is off
        public static void DrawOverrideField(SerializedProperty toggleProp, SerializedProperty valueProp, GUIContent label)
        {
            var rect = EditorGUILayout.GetControlRect();
            float toggleWidth = EditorStyles.toggle.CalcSize(GUIContent.none).x + 2;

            // checkbox on the far left
            var toggleRect = new Rect(rect.x, rect.y, toggleWidth, rect.height);
            toggleProp.boolValue = EditorGUI.Toggle(toggleRect, toggleProp.boolValue);

            // shrink label width so the value field lines up with standard fields
            var fieldRect = new Rect(rect.x + toggleWidth, rect.y,
                rect.width - toggleWidth, rect.height);
            float prevLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = prevLabelWidth - toggleWidth;
            EditorGUI.BeginDisabledGroup(!toggleProp.boolValue);
            EditorGUI.PropertyField(fieldRect, valueProp, label);
            EditorGUI.EndDisabledGroup();
            EditorGUIUtility.labelWidth = prevLabelWidth;
        }

        // generic left-aligned link with a custom label and optional tooltip
        public static void DrawLink(string url, string label, string tooltip = null)
        {
            EnsureStyle();
            var content = new GUIContent(label, tooltip);
            var rect = GUILayoutUtility.GetRect(content, s_linkStyle, GUILayout.Width(s_linkStyle.CalcSize(content).x));
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, content, s_linkStyle))
                Application.OpenURL(url);
        }

        private static void EnsureStyle()
        {
            s_linkStyle ??= new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = new Color(0.35f, 0.55f, 0.95f) }
            };
        }
    }
}
