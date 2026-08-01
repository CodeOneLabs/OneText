using System.IO;
using UnityEditor;
using UnityEngine;

namespace HappyText.Editor
{
    /// <summary>
    /// Project Settings &gt; HappyText: the default font and the project-wide
    /// fallback chain, created on demand so a new project never has to know
    /// where the settings asset lives.
    /// </summary>
    public static class HappyTextSettingsProvider
    {
        private const string SettingsFolder = "Assets/Resources";
        private const string SettingsPath = SettingsFolder + "/HappyTextSettings.asset";

        [SettingsProvider]
        public static SettingsProvider Create()
        {
            return new SettingsProvider("Project/HappyText", SettingsScope.Project)
            {
                label = "HappyText",
                keywords = new[] { "text", "font", "fallback", "happytext" },
                guiHandler = _ => DrawSettings(),
            };
        }

        private static UnityEditor.Editor s_editor;

        private static void DrawSettings()
        {
            var settings = Find();
            if (settings == null)
            {
                EditorGUILayout.HelpBox(
                    "No settings asset yet. Create one to set the font new labels start with " +
                    "and the fallback fonts every label inherits.", MessageType.Info);
                if (GUILayout.Button("Create settings asset"))
                    Selection.activeObject = GetOrCreate();
                return;
            }

            UnityEditor.Editor.CreateCachedEditor(settings, null, ref s_editor);
            EditorGUI.BeginChangeCheck();
            s_editor.OnInspectorGUI();
            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(settings);
                HappyTextSettings.Invalidate();
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Fonts are HappyText Font Assets: right-click any .ttf/.otf in the project and " +
                "choose HappyText > Create Font Asset.", MessageType.None);
        }

        /// <summary>The project's settings asset, or null if it does not exist.</summary>
        public static HappyTextSettings Find() =>
            AssetDatabase.LoadAssetAtPath<HappyTextSettings>(SettingsPath) ??
            Resources.Load<HappyTextSettings>(HappyTextSettings.ResourcePath);

        /// <summary>The project's settings asset, creating it if needed.</summary>
        public static HappyTextSettings GetOrCreate()
        {
            var existing = Find();
            if (existing != null) return existing;

            Directory.CreateDirectory(SettingsFolder);
            var settings = ScriptableObject.CreateInstance<HappyTextSettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);
            AssetDatabase.SaveAssets();
            HappyTextSettings.Invalidate();
            return settings;
        }

        [MenuItem("Assets/HappyText/Set as Default Font", true)]
        private static bool ValidateSetDefault() => Selection.activeObject is HappyFontAsset;

        [MenuItem("Assets/HappyText/Set as Default Font", false, 1201)]
        private static void SetDefault()
        {
            var settings = GetOrCreate();
            var serialized = new SerializedObject(settings);
            serialized.FindProperty("_defaultFont").objectReferenceValue = Selection.activeObject;
            serialized.ApplyModifiedProperties();
            HappyTextSettings.Invalidate();
            Debug.Log($"HappyText: default font is now {Selection.activeObject.name}.");
        }
    }
}
