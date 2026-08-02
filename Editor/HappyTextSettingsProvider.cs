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
            // The settings page is where people arrive; the Hub is where the
            // tools are. A milestone about discoverability may as well say so
            // in the one place everybody already opens.
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Open the Hub", GUILayout.Width(120f)))
                    HappyTextHub.Open();
            }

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
                // A different budget means a different texture; rebuild it now
                // so the editor shows what the game will get.
                SharedGlyphAtlas.Reconfigure();
            }

            EditorGUILayout.Space();
            DrawAtlasStatus(settings);

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                "Fonts are HappyText Font Assets: right-click any .ttf/.otf in the project and " +
                "choose HappyText > Create Font Asset.", MessageType.None);
        }

        /// <summary>
        /// What the configured budget buys, and what the live atlas is doing
        /// with it. Tile counts are the number that decides whether a script
        /// fits, so they are worth showing before a project ships.
        /// </summary>
        private static void DrawAtlasStatus(HappyTextSettings settings)
        {
            var budget = settings.AtlasSettings;
            EditorGUILayout.LabelField("Atlas budget", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Texture memory", $"{budget.MemoryBytes / (1024f * 1024f):0.#} MB " +
                $"({budget.TextureSize}x{budget.TextureSize} x {budget.LayerCount})");

            // A CJK glyph at 48px rasterizes to roughly a 56px square once the
            // SDF padding is added; that ratio is what makes CJK the budget case.
            long capacity = (long)budget.TextureSize * budget.TextureSize * budget.LayerCount;
            EditorGUILayout.LabelField("Rough capacity",
                $"~{capacity / (56 * 56):n0} CJK tiles @48px, ~{capacity / (26 * 26):n0} Latin tiles @36px");

            if (!SharedGlyphAtlas.Exists)
            {
                EditorGUILayout.LabelField("Live atlas", "not created yet");
                return;
            }

            var stats = SharedGlyphAtlas.Atlas.GetStats();
            EditorGUILayout.LabelField("Live atlas",
                $"{stats.TileCount:n0} tiles, {stats.UsedFraction * 100f:0.#}% full, " +
                $"{stats.Evictions:n0} evictions, {stats.Compactions:n0} compactions");
            EditorGUILayout.LabelField("Partial upload",
                GlyphAtlas.SupportsPartialUpload ? "supported" : "not supported (full upload per flush)");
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
