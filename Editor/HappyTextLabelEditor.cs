using HappyText.UGUI;
using UnityEditor;
using UnityEditor.UI;
using UnityEngine;

namespace HappyText.Editor
{
    /// <summary>
    /// Inspector for <see cref="HappyTextLabel"/>: text and font on top, the
    /// layout controls grouped the way you reach for them, and — for variable
    /// fonts — a live slider per axis the font actually exposes.
    /// </summary>
    [CustomEditor(typeof(HappyTextLabel))]
    [CanEditMultipleObjects]
    public sealed class HappyTextLabelEditor : GraphicEditor
    {
        private SerializedProperty _text, _fontAssetProperty, _fallbackFonts, _fontSize;
        private SerializedProperty _alignment, _verticalAlignment, _wrap, _overflow, _lineSpacing;
        private SerializedProperty _parseLinks, _linkClicked;

        private FontAxis[] _axes;
        private float[] _axisValues;
        private HappyTextLabel _label;
        private bool _showLinks;

        protected override void OnEnable()
        {
            base.OnEnable();
            _label = target as HappyTextLabel;
            _text = serializedObject.FindProperty("_text");
            _fontAssetProperty = serializedObject.FindProperty("_font");
            _fallbackFonts = serializedObject.FindProperty("_fallbackFonts");
            _fontSize = serializedObject.FindProperty("_fontSize");
            _alignment = serializedObject.FindProperty("_alignment");
            _verticalAlignment = serializedObject.FindProperty("_verticalAlignment");
            _wrap = serializedObject.FindProperty("_wrap");
            _overflow = serializedObject.FindProperty("_overflow");
            _lineSpacing = serializedObject.FindProperty("_lineSpacing");
            _parseLinks = serializedObject.FindProperty("_parseLinks");
            _linkClicked = serializedObject.FindProperty("_linkClicked");
            _axes = null;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.LabelField("Text", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_text);

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Font", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_fontAssetProperty, new GUIContent("Font"));
            if (_fontAssetProperty.objectReferenceValue == null)
            {
                var settings = HappyTextSettingsProvider.Find();
                if (settings != null && settings.DefaultFont != null)
                {
                    EditorGUILayout.LabelField(" ", $"Using project default: {settings.DefaultFont.name}",
                        EditorStyles.miniLabel);
                }
                else
                {
                    EditorGUILayout.HelpBox(
                        "No font. Right-click a .ttf/.otf in the project and choose " +
                        "HappyText > Create Font Asset, then assign it here (or set a project " +
                        "default in Project Settings > HappyText).", MessageType.Warning);
                }
            }
            EditorGUILayout.PropertyField(_fallbackFonts, new GUIContent("Extra fallbacks"), true);
            EditorGUILayout.PropertyField(_fontSize, new GUIContent("Size"));
            DrawVariationAxes();

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Layout", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_alignment, new GUIContent("Horizontal"));
            EditorGUILayout.PropertyField(_verticalAlignment, new GUIContent("Vertical"));
            EditorGUILayout.PropertyField(_wrap);
            EditorGUILayout.PropertyField(_overflow);
            EditorGUILayout.PropertyField(_lineSpacing, new GUIContent("Line spacing"));

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Interaction", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_parseLinks, new GUIContent("Parse <link> tags"));
            if (_parseLinks.boolValue)
            {
                EditorGUILayout.PropertyField(_linkClicked, new GUIContent("On link clicked"));
                DrawLinkSummary();
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Rendering", EditorStyles.boldLabel);
            AppearanceControlsGUI();
            RaycastControlsGUI();
            MaskableControlsGUI();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Variable fonts get one slider per axis, clamped to the ranges in the
        /// font's own fvar table — no guessing at valid weights.
        /// </summary>
        private void DrawVariationAxes()
        {
            if (_label == null || targets.Length > 1) return;

            if (_axes == null)
            {
                _axes = _label.GetVariationAxes();
                _axisValues = new float[_axes.Length];
                for (int i = 0; i < _axes.Length; i++) _axisValues[i] = _axes[i].Default;
            }
            if (_axes.Length == 0) return;

            EditorGUILayout.LabelField("Variable axes", EditorStyles.miniBoldLabel);
            EditorGUI.indentLevel++;
            bool changed = false;
            for (int i = 0; i < _axes.Length; i++)
            {
                EditorGUI.BeginChangeCheck();
                _axisValues[i] = EditorGUILayout.Slider(
                    _axes[i].Tag, _axisValues[i], _axes[i].Minimum, _axes[i].Maximum);
                changed |= EditorGUI.EndChangeCheck();
            }
            EditorGUI.indentLevel--;

            if (!changed) return;
            var variations = new FontVariation[_axes.Length];
            for (int i = 0; i < _axes.Length; i++)
                variations[i] = new FontVariation(_axes[i].Tag, _axisValues[i]);
            _label.SetVariations(variations);
            EditorUtility.SetDirty(_label);
        }

        private void DrawLinkSummary()
        {
            if (_label == null || targets.Length > 1) return;
            var links = _label.Links;
            if (links.Count == 0) return;

            _showLinks = EditorGUILayout.Foldout(_showLinks, $"Links ({links.Count})", true);
            if (!_showLinks) return;

            EditorGUI.indentLevel++;
            string display = _label.DisplayText;
            foreach (var link in links)
            {
                int length = Mathf.Min(link.Length, Mathf.Max(0, display.Length - link.Start));
                EditorGUILayout.LabelField(link.Id, display.Substring(link.Start, length));
            }
            EditorGUI.indentLevel--;
        }
    }
}
