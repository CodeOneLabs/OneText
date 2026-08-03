using System.Collections.Generic;
using HappyText.UGUI;
using UnityEditor;
using UnityEditor.UI;
using UnityEngine;

namespace HappyText.Editor
{
    /// <summary>
    /// Inspector for <see cref="HappyTextLabel"/>.
    ///
    /// The text area stays on top — it is what a label is — and everything
    /// else lives in four tabs: Style, Layout, Animation, Interaction. Tabs
    /// rather than one long scroll because most of what this engine can do
    /// was invisible in the flat list: named styles, sprite sheets, kinsoku,
    /// the typewriter, the whole animation system. A feature nobody can see
    /// in the inspector is a feature that does not exist.
    /// </summary>
    [CustomEditor(typeof(HappyTextLabel))]
    [CanEditMultipleObjects]
    public sealed class HappyTextLabelEditor : GraphicEditor
    {
        private const string TabPref = "HappyText.LabelEditorTab";
        private static readonly string[] s_tabs = { "Style", "Layout", "Animation", "Interaction" };

        private SerializedProperty _text, _fontAssetProperty, _fallbackFonts, _fontSize;
        private SerializedProperty _style, _namedStyles, _namedFonts, _sprites;
        private SerializedProperty _alignment, _verticalAlignment, _wrap, _overflow, _lineSpacing;
        private SerializedProperty _language, _kinsoku, _cjkLatinSpacing, _punctuationCompression;
        private SerializedProperty _richText, _linkClicked, _graphemeRevealed;
        private SerializedProperty _animateProperty, _maxVisibleGraphemes;

        private FontAxis[] _axes;
        private float[] _axisValues;
        private HappyTextLabel _label;
        private bool _showLinks;
        private bool _showMarkupHelp;

        private PreviewDriver _driver;
        private bool _previewing => _driver != null;

        protected override void OnEnable()
        {
            base.OnEnable();
            _label = target as HappyTextLabel;
            _text = serializedObject.FindProperty("_text");
            _fontAssetProperty = serializedObject.FindProperty("_font");
            _fallbackFonts = serializedObject.FindProperty("_fallbackFonts");
            _fontSize = serializedObject.FindProperty("_fontSize");
            _style = serializedObject.FindProperty("_style");
            _namedStyles = serializedObject.FindProperty("_namedStyles");
            _namedFonts = serializedObject.FindProperty("_namedFonts");
            _sprites = serializedObject.FindProperty("_sprites");
            _alignment = serializedObject.FindProperty("_alignment");
            _verticalAlignment = serializedObject.FindProperty("_verticalAlignment");
            _wrap = serializedObject.FindProperty("_wrap");
            _overflow = serializedObject.FindProperty("_overflow");
            _lineSpacing = serializedObject.FindProperty("_lineSpacing");
            _language = serializedObject.FindProperty("_language");
            _kinsoku = serializedObject.FindProperty("_kinsoku");
            _cjkLatinSpacing = serializedObject.FindProperty("_cjkLatinSpacing");
            _punctuationCompression = serializedObject.FindProperty("_punctuationCompression");
            _richText = serializedObject.FindProperty("_richText");
            _linkClicked = serializedObject.FindProperty("_linkClicked");
            _graphemeRevealed = serializedObject.FindProperty("_graphemeRevealed");
            _animateProperty = serializedObject.FindProperty("_animate");
            _maxVisibleGraphemes = serializedObject.FindProperty("_maxVisibleGraphemes");
            _axes = null;
        }

        protected override void OnDisable()
        {
            StopPreview();
            base.OnDisable();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(_text);
            EditorGUILayout.PropertyField(_richText, new GUIContent("Rich text",
                "Parse markup tags. Off, angle brackets are just text."));
            if (_richText.boolValue) DrawMarkupHelp();

            EditorGUILayout.Space(6f);
            int tab = EditorPrefs.GetInt(TabPref, 0);
            int newTab = GUILayout.Toolbar(tab, s_tabs);
            if (newTab != tab) EditorPrefs.SetInt(TabPref, newTab);
            EditorGUILayout.Space(4f);

            switch (newTab)
            {
                case 0: DrawStyleTab(); break;
                case 1: DrawLayoutTab(); break;
                case 2: DrawAnimationTab(); break;
                case 3: DrawInteractionTab(); break;
            }

            serializedObject.ApplyModifiedProperties();

            // Keeps the clock readout live during a preview without asking the
            // whole editor to repaint — this window only.
            if (_previewing) Repaint();
        }

        // ---------------------------------------------------------------- tabs

        private void DrawStyleTab()
        {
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
            EditorGUILayout.PropertyField(_fallbackFonts, new GUIContent("Extra fallbacks",
                "Fonts tried, in order, for characters the main font does not cover."), true);
            EditorGUILayout.PropertyField(_fontSize, new GUIContent("Size"));
            DrawVariationAxes();

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Styles", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_style, new GUIContent("Base style",
                "A style asset applied to the whole label. Editing the asset updates " +
                "every label that references it — themes are a style swap."));
            EditorGUILayout.PropertyField(_namedStyles, new GUIContent("Named styles",
                "Styles <style=name> can reach from markup."), true);
            EditorGUILayout.PropertyField(_namedFonts, new GUIContent("Named fonts",
                "Fonts <font=name> can reach from markup."), true);
            EditorGUILayout.PropertyField(_sprites, new GUIContent("Sprite sheet",
                "Sheet for inline <sprite=name> icons. Drawn through the same " +
                "atlas and material as text — no extra draw call."));

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Rendering", EditorStyles.boldLabel);
            AppearanceControlsGUI();
        }

        private void DrawLayoutTab()
        {
            EditorGUILayout.PropertyField(_alignment, new GUIContent("Horizontal"));
            EditorGUILayout.PropertyField(_verticalAlignment, new GUIContent("Vertical"));
            EditorGUILayout.PropertyField(_wrap);
            EditorGUILayout.PropertyField(_overflow);
            EditorGUILayout.PropertyField(_lineSpacing, new GUIContent("Line spacing"));

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Typography", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(_language, new GUIContent("Language",
                "BCP-47 tag (ja, zh-Hans, ko…). Picks the right regional glyphs " +
                "for Han characters and locale-specific forms. Empty = neutral."));
            EditorGUILayout.PropertyField(_kinsoku, new GUIContent("Kinsoku",
                "Asian line-break prohibition rules: characters a line must not " +
                "start or end with."));
            EditorGUILayout.PropertyField(_cjkLatinSpacing, new GUIContent("CJK-Latin spacing",
                "Automatic thin space where CJK and Latin text meet."));
            EditorGUILayout.PropertyField(_punctuationCompression, new GUIContent("Punctuation compression",
                "Narrows full-width punctuation where it doubles up."));
        }

        private void DrawAnimationTab()
        {
            EditorGUILayout.PropertyField(_animateProperty, new GUIContent("Animate",
                "Advance the animation clock automatically in play mode. Off, " +
                "drive AnimationTime yourself — a paused game pauses its text."));

            if (!_richText.boolValue)
            {
                EditorGUILayout.HelpBox("Effect tags need Rich text on.", MessageType.Info);
            }
            else if (targets.Length == 1)
            {
                DrawEffectToggles();
            }

            if (targets.Length == 1 && !Application.isPlaying) DrawPreviewControls();

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField("Typewriter", EditorStyles.boldLabel);
            DrawReveal();
            EditorGUILayout.PropertyField(_graphemeRevealed, new GUIContent("On grapheme revealed",
                "Fired once per revealed cluster — the hook for per-letter " +
                "sounds and dialogue pauses."));
        }

        private void DrawInteractionTab()
        {
            EditorGUILayout.PropertyField(_linkClicked, new GUIContent("On link clicked",
                "Fired with the id of the <link=id> span that was clicked."));
            DrawLinkSummary();

            EditorGUILayout.Space(4f);
            RaycastControlsGUI();
            MaskableControlsGUI();
        }

        // ----------------------------------------------------------- animation

        private const float NameWidth = 78f, CellWidth = 54f;

        /// <summary>
        /// The effect table: one row per built-in effect, one column per tag
        /// parameter. The name toggles the tag around the whole text; the
        /// cells show the tag's values — defaults greyed in until a cell is
        /// edited, dashes where an effect does not read that parameter. The
        /// tag string in the text stays the truth; this is a window onto it.
        /// </summary>
        private void DrawEffectToggles()
        {
            EditorGUILayout.LabelField("Effects (wrap whole text — or tag a span in the text yourself)",
                EditorStyles.miniBoldLabel);

            var wraps = PeelWraps(_text.stringValue, out string core);
            bool changed = false;

            var names = new List<string>(BuiltInEffects.Names);
            names.Sort();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("", GUILayout.Width(NameWidth));
            foreach (string column in new[] { "amp", "freq", "speed", "for" })
                GUILayout.Label(column, EditorStyles.centeredGreyMiniLabel, GUILayout.Width(CellWidth));
            EditorGUILayout.EndHorizontal();

            foreach (string name in names)
            {
                int at = wraps.FindIndex(w => w.Name == name);
                var defaults = BuiltInEffects.DefaultsOf(name);
                var uses = BuiltInEffects.UsesOf(name);
                var current = at >= 0
                    ? RichTextParser.ParseEffectParameters(wraps[at].Args.TrimStart())
                    : new TextEffectParameters(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN);

                EditorGUILayout.BeginHorizontal();
                bool active = GUILayout.Toggle(at >= 0, name, EditorStyles.miniButton,
                    GUILayout.Width(NameWidth));
                if (active != at >= 0)
                {
                    if (active) { wraps.Insert(0, (name, "")); at = 0; }
                    else { wraps.RemoveAt(at); at = -1; }
                    changed = true;
                }

                bool rowChanged = false;
                using (new EditorGUI.DisabledScope(at < 0))
                {
                    float amp = ParamCell((uses & EffectParamUse.Amplitude) != 0,
                        current.Amplitude, defaults.Amplitude, ref rowChanged);
                    float freq = ParamCell((uses & EffectParamUse.Frequency) != 0,
                        current.Frequency, defaults.Frequency, ref rowChanged);
                    float speed = ParamCell((uses & EffectParamUse.Speed) != 0,
                        current.Speed, defaults.Speed, ref rowChanged);
                    // "for" applies to every effect (the animator's envelope,
                    // not the effect); no duration shows as 0 = for ever.
                    float duration = ParamCell(true, current.Duration, 0f, ref rowChanged);

                    if (rowChanged && at >= 0)
                    {
                        wraps[at] = (name, BuildArgs(new TextEffectParameters(
                            amp, freq, speed, current.Extra, duration <= 0f ? float.NaN : duration)));
                        changed = true;
                    }
                }
                EditorGUILayout.EndHorizontal();
            }

            if (!changed) return;
            // The text area may still hold keyboard focus, and a focused IMGUI
            // field writes its own buffer back over the property on the next
            // frame — silently undoing this edit. Commit and release it first.
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            for (int i = wraps.Count - 1; i >= 0; i--)
                core = $"<{wraps[i].Name}{wraps[i].Args}>{core}</{wraps[i].Name}>";
            _text.stringValue = core;
        }

        /// <summary>
        /// One table cell. Unused parameters draw as a dash; unset ones show
        /// the default the tag will run with. Editing a cell back to exactly
        /// the default un-sets it — the tag stays as short as what it says.
        /// </summary>
        private static float ParamCell(bool used, float value, float fallback, ref bool changed)
        {
            if (!used)
            {
                GUILayout.Label("—", EditorStyles.centeredGreyMiniLabel, GUILayout.Width(CellWidth));
                return float.NaN;
            }
            float shown = float.IsNaN(value) ? fallback : value;
            float now = EditorGUILayout.DelayedFloatField(shown, GUILayout.Width(CellWidth));
            if (Mathf.Approximately(now, shown)) return value;
            changed = true;
            return Mathf.Approximately(now, fallback) ? float.NaN : now;
        }

        /// <summary>
        /// The shortest tag argument string meaning these values. Invariant
        /// culture, because the parser reads invariant — a comma-decimal
        /// locale must not write tags the runtime cannot read back.
        /// </summary>
        private static string BuildArgs(in TextEffectParameters p)
        {
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            var parts = new List<string>(4);
            if (!float.IsNaN(p.Amplitude)) parts.Add("amp=" + p.Amplitude.ToString("0.###", invariant));
            if (!float.IsNaN(p.Frequency)) parts.Add("freq=" + p.Frequency.ToString("0.###", invariant));
            if (!float.IsNaN(p.Speed)) parts.Add("speed=" + p.Speed.ToString("0.###", invariant));
            if (!float.IsNaN(p.Extra)) parts.Add("extra=" + p.Extra.ToString("0.###", invariant));
            if (!float.IsNaN(p.Duration)) parts.Add("for=" + p.Duration.ToString("0.###", invariant));
            return parts.Count > 0 ? " " + string.Join(" ", parts) : "";
        }

        /// <summary>
        /// Splits leading whole-text effect wraps off <paramref name="text"/>:
        /// <c>&lt;shake&gt;&lt;wave amp=3&gt;hi&lt;/wave&gt;&lt;/shake&gt;</c>
        /// becomes [shake, wave amp=3] over a core of <c>hi</c>. Only effect
        /// tags that wrap the ENTIRE text peel; anything else stays in the
        /// core untouched.
        /// </summary>
        private static List<(string Name, string Args)> PeelWraps(string text, out string core)
        {
            var wraps = new List<(string, string)>();
            while (text.Length > 3 && text[0] == '<')
            {
                int open = text.IndexOf('>');
                if (open <= 1) break;
                string token = text.Substring(1, open - 1);
                int space = token.IndexOf(' ');
                string name = space < 0 ? token : token.Substring(0, space);
                if (!BuiltInEffects.Has(name)) break;
                string close = $"</{name}>";
                if (!text.EndsWith(close, System.StringComparison.Ordinal)) break;
                if (open + 1 > text.Length - close.Length) break;
                wraps.Add((name, space < 0 ? "" : token.Substring(space)));
                text = text.Substring(open + 1, text.Length - close.Length - open - 1);
            }
            core = text;
            return wraps;
        }

        /// <summary>
        /// Runs the animation clock outside play mode, so seeing a wave means
        /// clicking a button rather than entering play mode. The clock rides
        /// <see cref="EditorApplication.update"/> and resets to zero on stop —
        /// zero is the "show effects finished" state the label already knows.
        /// </summary>
        private void DrawPreviewControls()
        {
            EditorGUILayout.Space(2f);
            bool now = GUILayout.Toggle(_previewing, _previewing ? "■ Stop preview" : "▶ Preview animation",
                GUI.skin.button);
            // The clock and the first drawn quad, visible: the clock running
            // proves the tick loop is alive, the quad position moving proves
            // the mesh is actually being rebuilt with that clock — leaving a
            // still screen as purely a repaint problem. Diagnosing a preview
            // needs the same split the preview itself needed.
            if (_previewing && _label != null)
            {
                EditorGUILayout.LabelField("Clock", $"{_label.AnimationTime:F2}s");
                if (_label.DrawnQuads.Count > 0)
                {
                    var quad = _label.DrawnQuads[0];
                    EditorGUILayout.LabelField("First quad",
                        $"x={quad.Position.x:F1} y={quad.Position.y:F1}");
                }
            }
            if (now == _previewing) return;
            if (now)
            {
                var go = new GameObject("HappyText Preview") { hideFlags = HideFlags.HideAndDontSave };
                _driver = go.AddComponent<PreviewDriver>();
                _driver.Label = _label;
                // The first kick; the driver keeps the loop alive from inside.
                EditorApplication.QueuePlayerLoopUpdate();
            }
            else
            {
                StopPreview();
            }
        }

        private void StopPreview()
        {
            if (_driver != null) Object.DestroyImmediate(_driver.gameObject);
            _driver = null;
            if (_label != null) _label.AnimationTime = 0f;
            Canvas.ForceUpdateCanvases();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        /// <summary>
        /// The preview clock, advanced from INSIDE the player loop rather than
        /// from <see cref="EditorApplication.update"/>. Driving the clock from
        /// outside and then forcing canvas updates and repaints piece by piece
        /// left views showing stale batches until a play-mode session had
        /// warmed something up; running the real loop — update, canvas pass,
        /// render, the same frame play mode runs — is the sequence every part
        /// of the editor already knows how to show. Each iteration queues the
        /// next, so the loop sustains itself until the driver is destroyed.
        /// </summary>
        [ExecuteAlways]
        private sealed class PreviewDriver : MonoBehaviour
        {
            public HappyTextLabel Label;
            private double _last;

            private void OnEnable() => _last = EditorApplication.timeSinceStartup;

            private void Update()
            {
                if (Application.isPlaying || Label == null) return;
                double now = EditorApplication.timeSinceStartup;
                Label.AnimationTime += (float)(now - _last);
                _last = now;
                EditorApplication.QueuePlayerLoopUpdate();
                // The queued loop repaints game views on its own. Scene views
                // need asking — and ONLY scene views: repainting every editor
                // window per frame (RepaintAllViews) is what turns a smooth
                // preview into a slideshow.
                SceneView.RepaintAll();
            }
        }

        /// <summary>
        /// The typewriter, scrubbable: a slider over grapheme clusters with the
        /// count read from the real layout, so an Arabic ligature or a Hangul
        /// syllable is one step — exactly what MaxVisibleGraphemes will do at
        /// runtime.
        /// </summary>
        private void DrawReveal()
        {
            bool all = _maxVisibleGraphemes.intValue < 0;
            bool nowAll = EditorGUILayout.Toggle(new GUIContent("Show all",
                "Off exposes the reveal slider — the typewriter primitive. " +
                "Drive MaxVisibleGraphemes from a script for the real thing."), all);
            if (nowAll != all)
                _maxVisibleGraphemes.intValue = nowAll ? -1 : 0;

            if (nowAll || targets.Length > 1) return;
            int count = _label != null ? _label.GraphemeCount : 0;
            _maxVisibleGraphemes.intValue = EditorGUILayout.IntSlider(
                new GUIContent("Revealed"), Mathf.Min(_maxVisibleGraphemes.intValue, count), 0, count);
        }

        // ---------------------------------------------------------------- font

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
                float value = EditorGUILayout.Slider(
                    _axes[i].Tag, _axisValues[i], _axes[i].Minimum, _axes[i].Maximum);
                // Weight and width snap to steps of 10. Every distinct axis
                // value is its own font instance and its own set of atlas
                // tiles, so a raw drag is a bake per tick — an atlas full of
                // near-identical glyphs nobody will draw again. Snapping turns
                // a drag into a handful of instances, and the eye cannot tell
                // wght 403 from 400 anyway.
                float step = SliderStep(_axes[i].Tag);
                if (step > 0f)
                    value = Mathf.Clamp(Mathf.Round(value / step) * step,
                        _axes[i].Minimum, _axes[i].Maximum);
                // Only a change in the value that will actually be applied
                // counts — a drag inside one snap bucket must not rebuild.
                if (!Mathf.Approximately(value, _axisValues[i]))
                {
                    _axisValues[i] = value;
                    changed = true;
                }
            }
            EditorGUI.indentLevel--;

            if (!changed) return;
            var variations = new FontVariation[_axes.Length];
            for (int i = 0; i < _axes.Length; i++)
                variations[i] = new FontVariation(_axes[i].Tag, _axisValues[i]);
            _label.SetVariations(variations);
            EditorUtility.SetDirty(_label);
        }

        /// <summary>
        /// Snap size for an axis slider, 0 for continuous. Only the axes whose
        /// fine values are visually indistinguishable get a step; slant in
        /// degrees or italic 0..1 would be ruined by a step of 10.
        /// </summary>
        private static float SliderStep(string tag) =>
            tag == "wght" || tag == "wdth" ? 10f : 0f;

        // -------------------------------------------------------------- markup

        /// <summary>
        /// The tag reference, in the one place someone wondering "what can I
        /// type in here" is already looking.
        /// </summary>
        private void DrawMarkupHelp()
        {
            _showMarkupHelp = EditorGUILayout.Foldout(_showMarkupHelp, "Markup reference", true);
            if (!_showMarkupHelp) return;

            EditorGUI.indentLevel++;
            EditorGUILayout.LabelField("<b> <i> <u> <s>", "bold, italic, underline, strikethrough", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("<color=#f80> <size=32> <mark=#ff0>", "colour, size, highlight", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("<style=name> <font=name>", "named style / font (lists in Style tab)", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("<sprite=name>", "inline icon from the sprite sheet", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("<link=id>…</link>", "clickable span (event in Interaction tab)", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("<align=center> <nobr>", "paragraph alignment, no-break span", EditorStyles.miniLabel);
            EditorGUILayout.LabelField("<josa=을>", "Korean particle picked from the previous word", EditorStyles.miniLabel);
            EditorGUILayout.LabelField($"<{string.Join("> <", BuiltInEffects.Names)}>",
                "animation effects (try them in the Animation tab)", EditorStyles.miniLabel);
            EditorGUI.indentLevel--;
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
