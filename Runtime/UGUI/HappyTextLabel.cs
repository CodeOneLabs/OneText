using System.Collections.Generic;
using HappyText.Unicode;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace HappyText.UGUI
{
    /// <summary>
    /// SDF-rendered shaped text inside a uGUI canvas: full layout (wrapping,
    /// alignment, mixed direction, font fallback) on top of the seam-free
    /// cluster rasterizer. Implements <see cref="ILayoutElement"/>, so layout
    /// groups and <c>ContentSizeFitter</c> work the way they do for any other
    /// graphic, and exposes hit-testing so carets, selections and clickable
    /// <c>&lt;link=id&gt;</c> ranges all line up with what is drawn.
    /// </summary>
    [AddComponentMenu("HappyText/HappyText Label")]
    public sealed class HappyTextLabel : MaskableGraphic, ILayoutElement, IPointerClickHandler
    {
        [Tooltip("Font file bytes (rename .ttf to .ttf.bytes to import as TextAsset).")]
        [SerializeField] private TextAsset _fontAsset;

        [Tooltip("Fonts consulted, in order, for characters the main font lacks.")]
        [SerializeField] private List<TextAsset> _fallbackFonts = new List<TextAsset>();

        [TextArea]
        [SerializeField] private string _text = "مرحبا بالعالم";

        [SerializeField] private float _fontSize = 64f;
        [SerializeField] private TextAlignment _alignment = TextAlignment.Start;
        [SerializeField] private VerticalAlignment _verticalAlignment = VerticalAlignment.Middle;
        [SerializeField] private TextWrap _wrap = TextWrap.Wrap;
        [SerializeField] private TextOverflow _overflow = TextOverflow.Overflow;
        [SerializeField] private float _lineSpacing = 1f;

        [Tooltip("Parse <link=id>…</link> ranges and raise LinkClicked for them.")]
        [SerializeField] private bool _parseLinks = true;

        [SerializeField] private UnityEvent<string> _linkClicked = new UnityEvent<string>();

        private FontData _font;
        private byte[] _fontBytesOverride;
        private byte[][] _fallbackBytesOverride;
        private FontStack _fonts;
        private TextLayoutEngine _engine;
        private GlyphAtlas _atlas;
        private Material _sdfMaterial;
        private readonly List<FontVariation> _variations = new List<FontVariation>();
        private readonly TextLayoutResult _layout = new TextLayoutResult();
        private readonly TextLayoutResult _measure = new TextLayoutResult();
        private readonly List<TextLink> _links = new List<TextLink>();
        private string _displayText;
        private string _parsedFrom;

        // Local-space anchor of the layout origin (top-left of the text block).
        private Vector2 _blockOrigin;
        private Vector2 _scrollOffset;

        public string Text
        {
            get => _text;
            set { _text = value; InvalidateText(); }
        }

        public float FontSize
        {
            get => _fontSize;
            set { _fontSize = value; SetVerticesDirty(); SetLayoutDirty(); }
        }

        public TextAlignment Alignment
        {
            get => _alignment;
            set { _alignment = value; SetVerticesDirty(); }
        }

        public VerticalAlignment VerticalAlignment
        {
            get => _verticalAlignment;
            set { _verticalAlignment = value; SetVerticesDirty(); }
        }

        public TextWrap Wrap
        {
            get => _wrap;
            set { _wrap = value; SetVerticesDirty(); SetLayoutDirty(); }
        }

        public TextOverflow Overflow
        {
            get => _overflow;
            set { _overflow = value; SetVerticesDirty(); }
        }

        public float LineSpacing
        {
            get => _lineSpacing;
            set { _lineSpacing = value; SetVerticesDirty(); SetLayoutDirty(); }
        }

        /// <summary>Shifts the drawn text inside the box (used for scrolling an input field).</summary>
        public Vector2 ScrollOffset
        {
            get => _scrollOffset;
            set { _scrollOffset = value; SetVerticesDirty(); }
        }

        /// <summary>The text actually laid out, with link tags removed.</summary>
        public string DisplayText
        {
            get
            {
                EnsureDisplayText();
                return _displayText;
            }
        }

        /// <summary>Clickable ranges parsed from the markup, in display-text indices.</summary>
        public IReadOnlyList<TextLink> Links
        {
            get
            {
                EnsureDisplayText();
                return _links;
            }
        }

        /// <summary>Raised when a <c>&lt;link=id&gt;</c> range is clicked.</summary>
        public UnityEvent<string> LinkClicked => _linkClicked;

        /// <summary>The most recent layout — lines, runs and glyph positions.</summary>
        public TextLayoutResult LayoutResult => _layout;

        /// <summary>Set the main font from raw TTF/OTF bytes (overrides the TextAsset).</summary>
        public void SetFont(byte[] fontBytes, params byte[][] fallbackBytes)
        {
            _fontBytesOverride = fontBytes;
            _fallbackBytesOverride = fallbackBytes != null && fallbackBytes.Length > 0 ? fallbackBytes : null;
            ReleaseFonts();
            SetVerticesDirty();
            SetLayoutDirty();
        }

        /// <summary>
        /// Sets variable-font axis values on the main font, e.g.
        /// <c>SetVariations(new FontVariation("wght", 700f))</c>.
        /// </summary>
        public void SetVariations(params FontVariation[] variations)
        {
            _variations.Clear();
            if (variations != null) _variations.AddRange(variations);
            if (_font != null && _font.IsValid) _font.SetVariations(variations);
            SetVerticesDirty();
            SetLayoutDirty();
        }

        /// <summary>Variation axes the main font exposes (empty for static fonts).</summary>
        public FontAxis[] GetVariationAxes() =>
            EnsureNativeState() ? _font.GetVariationAxes() : System.Array.Empty<FontAxis>();

        protected override void OnDestroy()
        {
            ReleaseFonts();
            _engine?.Dispose();
            _engine = null;
            _atlas?.Dispose();
            _atlas = null;
            if (_sdfMaterial != null)
                DestroyImmediate(_sdfMaterial);
            base.OnDestroy();
        }

#if UNITY_EDITOR
        protected override void OnValidate()
        {
            base.OnValidate();
            _parsedFrom = null;
        }
#endif

        private void InvalidateText()
        {
            _parsedFrom = null;
            SetVerticesDirty();
            SetLayoutDirty();
        }

        private void EnsureDisplayText()
        {
            if (_parsedFrom == _text && _displayText != null) return;
            _parsedFrom = _text;
            if (_parseLinks && LinkMarkup.HasTags(_text))
            {
                _displayText = LinkMarkup.Parse(_text, _links);
            }
            else
            {
                _links.Clear();
                _displayText = _text;
            }
        }

        private void ReleaseFonts()
        {
            _fonts?.Dispose();
            _fonts = null;
            _font = null;
        }

        private bool EnsureNativeState()
        {
            if (_fonts == null || _fonts.Primary == null || !_fonts.Primary.IsValid)
            {
                byte[] bytes = _fontBytesOverride ?? (_fontAsset != null ? _fontAsset.bytes : null);
                if (bytes == null) return false;

                _fonts = new FontStack(ownsFonts: true);
                _font = FontData.Load(bytes);
                if (_variations.Count > 0) _font.SetVariations(_variations.ToArray());
                _fonts.Add(_font);

                if (_fallbackBytesOverride != null)
                {
                    foreach (var fallback in _fallbackBytesOverride)
                        if (fallback != null) _fonts.Add(FontData.Load(fallback));
                }
                else
                {
                    foreach (var asset in _fallbackFonts)
                        if (asset != null) _fonts.Add(FontData.Load(asset.bytes));
                }
            }
            _engine ??= new TextLayoutEngine();
            _atlas ??= new GlyphAtlas();

            if (_sdfMaterial == null)
            {
                var shader = Shader.Find("HappyText/SDF");
                if (shader == null)
                {
                    Debug.LogError("HappyText/SDF shader not found.");
                    return false;
                }
                _sdfMaterial = new Material(shader) { name = "HappyText SDF (instance)" };
                material = _sdfMaterial;
            }
            _sdfMaterial.SetTexture("_GlyphTex", _atlas.Texture);

            // Joint strips carry per-vertex data in TEXCOORD1/2, which the
            // canvas strips out unless explicitly enabled.
            var owningCanvas = canvas;
            if (owningCanvas != null)
            {
                owningCanvas.additionalShaderChannels |=
                    AdditionalCanvasShaderChannels.TexCoord1 |
                    AdditionalCanvasShaderChannels.TexCoord2 |
                    AdditionalCanvasShaderChannels.TexCoord3;
            }
            return _fonts.Primary.IsValid;
        }

        private TextLayoutSettings BuildSettings(float maxWidth, float maxHeight) =>
            new TextLayoutSettings
            {
                Fonts = _fonts,
                FontSize = _fontSize,
                MaxWidth = maxWidth,
                MaxHeight = maxHeight,
                Alignment = _alignment,
                Wrap = _wrap,
                Overflow = _overflow,
                LineSpacing = _lineSpacing,
                BaseDirection = BidiAlgorithm.AutoDirection,
            };

        /// <summary>
        /// Lays the text out for the current rect and records where the block's
        /// top-left corner sits in local space, so hit-testing and rendering
        /// always agree.
        /// </summary>
        public TextLayoutResult EnsureLayout()
        {
            if (!EnsureNativeState()) return _layout;
            EnsureDisplayText();

            var rect = GetPixelAdjustedRect();
            // The width is passed even when wrapping is off: the engine only
            // wraps when asked to, but alignment needs to know the box — an
            // RTL single-line label still has to sit against the right edge.
            float maxHeight = _overflow == TextOverflow.Overflow ? 0f : rect.height;
            _engine.Layout(_displayText, BuildSettings(rect.width, maxHeight), _layout);

            float top = rect.yMax - _verticalAlignment switch
            {
                VerticalAlignment.Top => 0f,
                VerticalAlignment.Middle => (rect.height - _layout.Height) * 0.5f,
                _ => rect.height - _layout.Height,
            };
            _blockOrigin = new Vector2(rect.xMin - _scrollOffset.x, top + _scrollOffset.y);
            return _layout;
        }

        // ---------------------------------------------------------- hit testing

        /// <summary>Layout-space point (x right, y down) to this graphic's local space.</summary>
        public Vector2 LayoutToLocal(Vector2 layoutPoint) =>
            new Vector2(_blockOrigin.x + layoutPoint.x, _blockOrigin.y - layoutPoint.y);

        /// <summary>Local-space point to layout space.</summary>
        public Vector2 LocalToLayout(Vector2 localPoint) =>
            new Vector2(localPoint.x - _blockOrigin.x, _blockOrigin.y - localPoint.y);

        /// <summary>Layout-space rect to a local-space rect (y flips).</summary>
        public Rect LayoutToLocal(Rect layoutRect)
        {
            var topLeft = LayoutToLocal(new Vector2(layoutRect.xMin, layoutRect.yMin));
            return new Rect(topLeft.x, topLeft.y - layoutRect.height, layoutRect.width, layoutRect.height);
        }

        /// <summary>Caret index nearest a point given in this graphic's local space.</summary>
        public int GetIndexAtLocalPoint(Vector2 localPoint)
        {
            EnsureLayout();
            return TextHitTest.GetIndexAtPoint(_layout, LocalToLayout(localPoint));
        }

        /// <summary>Caret index nearest a screen point.</summary>
        public int GetIndexAtScreenPoint(Vector2 screenPoint, Camera eventCamera)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rectTransform, screenPoint, eventCamera, out var local);
            return GetIndexAtLocalPoint(local);
        }

        /// <summary>Caret rectangle for a text index, in local space.</summary>
        public Rect GetCaretRect(int index, float width)
        {
            EnsureLayout();
            return LayoutToLocal(TextHitTest.GetCaretRect(_layout, index, width));
        }

        /// <summary>Selection rectangles for a text range, in local space.</summary>
        public void GetSelectionRects(int start, int end, List<Rect> rects)
        {
            EnsureLayout();
            TextHitTest.GetSelectionRects(_layout, start, end, rects);
            for (int i = 0; i < rects.Count; i++) rects[i] = LayoutToLocal(rects[i]);
        }

        /// <summary>The link under a local-space point, if any.</summary>
        public bool TryGetLinkAtLocalPoint(Vector2 localPoint, out TextLink link)
        {
            link = default;
            EnsureDisplayText();
            if (_links.Count == 0) return false;

            int index = GetIndexAtLocalPoint(localPoint);
            foreach (var candidate in _links)
            {
                if (!candidate.Contains(index)) continue;
                // A caret index alone is ambiguous at a boundary; confirm the
                // point really falls inside one of the link's rectangles.
                GetSelectionRects(candidate.Start, candidate.End, s_rectScratch);
                foreach (var rect in s_rectScratch)
                {
                    if (!rect.Contains(localPoint)) continue;
                    link = candidate;
                    return true;
                }
            }
            return false;
        }

        private static readonly List<Rect> s_rectScratch = new List<Rect>();

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_links.Count == 0 && !LinkMarkup.HasTags(_text)) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rectTransform, eventData.position, eventData.pressEventCamera, out var local);
            if (TryGetLinkAtLocalPoint(local, out var link))
                _linkClicked.Invoke(link.Id);
        }

        // -------------------------------------------------------------- rendering

        private static readonly Vector3 s_Normal = new Vector3(0f, 0f, -1f);
        private static readonly Vector4 s_Tangent = new Vector4(1f, 0f, 0f, -1f);
        private static readonly Vector4 s_UnusedSample = new Vector4(0f, 0f, -1f, 0f);
        private readonly List<GlyphClusters.Cluster> _clusters = new List<GlyphClusters.Cluster>();
        private readonly List<PositionedGlyph> _positioned = new List<PositionedGlyph>();

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (string.IsNullOrEmpty(_text) || !EnsureNativeState()) return;

            EnsureLayout();
            int ppem = GlyphAtlas.QuantizePixelsPerEm(_fontSize);
            var color32 = (Color32)color;

            foreach (var run in _layout.Runs)
            {
                var font = run.Font;
                float scale = _fontSize / font.UnitsPerEm;
                float unitsPerTilePixel = font.UnitsPerEm / (float)ppem;
                // A cluster's merged tile must fit the atlas; cap its ink width.
                float maxClusterUnits = 1000f * unitsPerTilePixel;
                // Glyphs whose tiles could visually interact must share a cluster.
                float mergeGapUnits = 2f * GlyphRasterizer.Padding * unitsPerTilePixel;

                float penX = _blockOrigin.x + run.X;
                float baseline = _blockOrigin.y - run.Baseline;

                // Each cluster of ink-overlapping glyphs bakes as ONE merged SDF,
                // so joints between connected glyphs live in the field's interior —
                // there is no boundary left to seam.
                GlyphClusters.Split(font, _layout.Glyphs, run.GlyphStart, run.GlyphCount,
                    _clusters, _positioned, maxClusterUnits, mergeGapUnits);
                foreach (var cluster in _clusters)
                {
                    var loc = _atlas.GetOrAddCluster(font, _fontSize,
                        _positioned, cluster.Start, cluster.Count, cluster.Hash);
                    if (!loc.HasPixels) continue;

                    float x = penX + (cluster.PenX + loc.OriginUnits.x) * scale;
                    float y = baseline + loc.OriginUnits.y * scale;
                    EmitQuad(vh, x, y,
                        loc.SizeUnits.x * scale, loc.SizeUnits.y * scale,
                        loc.UvRect, loc.Layer, color32);
                }
            }

            _atlas.Flush();
        }

        // ------------------------------------------------------------ ILayoutElement

        public void CalculateLayoutInputHorizontal() { }

        public void CalculateLayoutInputVertical() { }

        public float minWidth => 0f;

        public float minHeight => 0f;

        public float preferredWidth
        {
            get
            {
                if (!EnsureNativeState()) return 0f;
                var settings = BuildSettings(0f, 0f);
                settings.Wrap = TextWrap.NoWrap;
                _engine.Layout(DisplayText, settings, _measure);
                return _measure.Width;
            }
        }

        public float preferredHeight
        {
            get
            {
                if (!EnsureNativeState()) return 0f;
                float width = _wrap == TextWrap.Wrap ? rectTransform.rect.width : 0f;
                _engine.Layout(DisplayText, BuildSettings(width, 0f), _measure);
                return _measure.Height;
            }
        }

        public float flexibleWidth => -1f;

        public float flexibleHeight => -1f;

        public int layoutPriority => 0;

        private static void EmitQuad(VertexHelper vh, float x, float y, float w, float h,
            Rect uv, int layer, Color32 c)
        {
            int start = vh.currentVertCount;
            AddVert(vh, x, y, uv.xMin, uv.yMin, layer, uv, c);
            AddVert(vh, x, y + h, uv.xMin, uv.yMax, layer, uv, c);
            AddVert(vh, x + w, y + h, uv.xMax, uv.yMax, layer, uv, c);
            AddVert(vh, x + w, y, uv.xMax, uv.yMin, layer, uv, c);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }

        private static void AddVert(VertexHelper vh, float x, float y, float u, float v,
            int layer, Rect uvRect, Color32 c)
        {
            var uvA = new Vector4(u, v, layer, uvRect.yMin);
            var vmax = new Vector4(uvRect.yMax, 0f, 0f, 0f);
            vh.AddVert(new Vector3(x, y), c, uvA, s_UnusedSample, vmax, s_UnusedSample, s_Normal, s_Tangent);
        }
    }
}
