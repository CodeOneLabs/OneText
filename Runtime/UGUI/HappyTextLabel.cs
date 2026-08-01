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
        [Tooltip("Font asset to render with. Create one from any .ttf/.otf: " +
                 "right-click the font file, HappyText > Create Font Asset.")]
        [SerializeField] private HappyFontAsset _font;

        [Tooltip("Extra fonts for characters the main font lacks, tried before the project fallbacks.")]
        [SerializeField] private List<HappyFontAsset> _fallbackFonts = new List<HappyFontAsset>();

        [TextArea]
        [SerializeField] private string _text = "مرحبا بالعالم";

        [SerializeField] private float _fontSize = 64f;
        [SerializeField] private TextAlignment _alignment = TextAlignment.Start;
        [SerializeField] private VerticalAlignment _verticalAlignment = VerticalAlignment.Middle;
        [SerializeField] private TextWrap _wrap = TextWrap.Wrap;
        [SerializeField] private TextOverflow _overflow = TextOverflow.Overflow;
        [SerializeField] private float _lineSpacing = 1f;

        [Tooltip("Parse rich-text markup: <b> <i> <u> <s> <color> <size> <mark> <nobr> " +
                 "<align> <voffset> <cspace> <link>. Malformed tags stay as literal text.")]
        [SerializeField] private bool _richText = true;

        [SerializeField] private UnityEvent<string> _linkClicked = new UnityEvent<string>();

        private byte[] _fontBytesOverride;
        private byte[][] _fallbackBytesOverride;
        private FontStack _fonts;
        private readonly List<FontData> _ownedFonts = new List<FontData>();
        private TextLayoutEngine _engine;
        private bool _atlasHeld; // this label's reference to the shared atlas
        private readonly List<FontVariation> _variations = new List<FontVariation>();
        private readonly TextLayoutResult _layout = new TextLayoutResult();
        private readonly TextLayoutResult _measure = new TextLayoutResult();
        private readonly List<TextLink> _links = new List<TextLink>();
        private readonly RichTextResult _markup = new RichTextResult();
        private string _displayText;
        private string _parsedFrom;
        private bool _parsedRich;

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

        /// <summary>Set the main font from raw TTF/OTF bytes (overrides the font asset).</summary>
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
            // The instance is picked up from the asset's variant cache, so two
            // labels at the same weight still share one set of atlas entries.
            ReleaseFonts();
            SetVerticesDirty();
            SetLayoutDirty();
        }

        /// <summary>The font asset this label renders with.</summary>
        public HappyFontAsset Font
        {
            get => _font;
            set
            {
                _font = value;
                ReleaseFonts();
                if (isActiveAndEnabled) EnsureMaterial();
                SetVerticesDirty();
                SetLayoutDirty();
            }
        }

        /// <summary>Variation axes the main font exposes (empty for static fonts).</summary>
        public FontAxis[] GetVariationAxes() =>
            EnsureNativeState() && _fonts.Primary != null
                ? _fonts.Primary.GetVariationAxes()
                : System.Array.Empty<FontAxis>();

        protected override void OnEnable()
        {
            base.OnEnable();
            // Tiles move when the atlas compacts or evicts; a baked mesh holds
            // their UVs and has to be told.
            AtlasInvalidation.Register(this);
            EnsureMaterial();
        }

        protected override void OnDisable()
        {
            AtlasInvalidation.Unregister(this);
            base.OnDisable();
        }

        protected override void OnDestroy()
        {
            AtlasInvalidation.Unregister(this);
            ReleaseFonts();
            _engine?.Dispose();
            _engine = null;
            if (_atlasHeld)
            {
                _atlasHeld = false;
                SharedGlyphAtlas.Release();
            }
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
            if (_parsedFrom == _text && _displayText != null && _parsedRich == _richText) return;
            _parsedFrom = _text;
            _parsedRich = _richText;

            if (_richText && RichTextParser.MightHaveMarkup(_text))
            {
                RichTextParser.Parse(_text, _markup);
                _displayText = _markup.Text;
                _links.Clear();
                _links.AddRange(_markup.Links);
            }
            else
            {
                _markup.Clear();
                _links.Clear();
                _displayText = _text ?? string.Empty;
            }
        }

        /// <summary>Style spans over <see cref="DisplayText"/>, or null for plain text.</summary>
        private IReadOnlyList<TextStyleSpan> Spans
        {
            get
            {
                EnsureDisplayText();
                return _markup.HasMarkup ? _markup.Spans : null;
            }
        }

        private void ReleaseFonts()
        {
            _fonts?.Dispose();
            _fonts = null;
            // Only fonts this label loaded from raw bytes are ours to destroy;
            // asset-owned faces are shared with every other label.
            foreach (var owned in _ownedFonts) owned.Dispose();
            _ownedFonts.Clear();
        }

        private bool EnsureNativeState()
        {
            if (_fonts == null || _fonts.Primary == null || !_fonts.Primary.IsValid)
                BuildFontStack();
            if (_fonts?.Primary == null || !_fonts.Primary.IsValid) return false;

            _engine ??= new TextLayoutEngine();
            if (!_atlasHeld)
            {
                SharedGlyphAtlas.Acquire();
                _atlasHeld = true;
            }

            return EnsureMaterial();
        }

        /// <summary>
        /// Points this label at the shared material and asks its canvas for the
        /// vertex channels the SDF shader reads.
        ///
        /// Assigning a material marks the graphic dirty, and uGUI logs an error
        /// for anything that asks to be rebuilt while it is already rebuilding
        /// — so this runs when the label enables or changes canvas, and the
        /// call from inside mesh generation only covers the case where the
        /// material is still missing (it cannot dirty what has not drawn yet).
        /// </summary>
        private bool EnsureMaterial()
        {
            // One shared material for every label: uGUI batches by material, so
            // a per-label instance would mean a draw call per label.
            var shared = SharedGlyphAtlas.Material;
            if (shared == null) return false;
            if (material != shared) material = shared;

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
            return true;
        }

        protected override void OnCanvasHierarchyChanged()
        {
            base.OnCanvasHierarchyChanged();
            if (isActiveAndEnabled) EnsureMaterial();
        }

        protected override void OnTransformParentChanged()
        {
            base.OnTransformParentChanged();
            if (isActiveAndEnabled) EnsureMaterial();
        }

        /// <summary>
        /// Assembles the fallback chain: this label's font, its own extra
        /// fonts, then the project-wide fallbacks from
        /// <see cref="HappyTextSettings"/>.
        /// </summary>
        private void BuildFontStack()
        {
            ReleaseFonts();
            _fonts = new FontStack();

            if (_fontBytesOverride != null)
            {
                var loaded = FontData.Load(_fontBytesOverride);
                _ownedFonts.Add(loaded);
                if (_variations.Count > 0) loaded.SetVariations(_variations.ToArray());
                _fonts.Add(loaded);

                if (_fallbackBytesOverride != null)
                {
                    foreach (var bytes in _fallbackBytesOverride)
                    {
                        if (bytes == null) continue;
                        var fallback = FontData.Load(bytes);
                        _ownedFonts.Add(fallback);
                        _fonts.Add(fallback);
                    }
                }
            }
            else
            {
                var settings = HappyTextSettings.Instance;
                var main = _font != null ? _font : settings != null ? settings.DefaultFont : null;
                if (main != null) _fonts.Add(main.GetVariant(_variations));

                foreach (var asset in _fallbackFonts)
                    if (asset != null) _fonts.Add(asset.Font);

                if (settings != null)
                {
                    foreach (var asset in settings.FallbackFonts)
                        if (asset != null) _fonts.Add(asset.Font);
                }
            }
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
                Spans = Spans,
                Alignments = _markup.HasMarkup && _markup.Alignments.Count > 0
                    ? _markup.Alignments
                    : null,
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
            if (_links.Count == 0 && !RichTextParser.MightHaveMarkup(_text)) return;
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
        private long _meshHeapMark;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            long startedAt = AtlasDiagnostics.Now;
            try { PopulateMesh(vh); }
            finally
            {
                AtlasDiagnostics.Add(ref AtlasDiagnostics.RebuildTicks, startedAt);
                if (AtlasDiagnostics.Enabled) AtlasDiagnostics.RebuildCount++;
            }
        }

        private void PopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (string.IsNullOrEmpty(_text) || !EnsureNativeState()) return;

            long layoutStartedAt = AtlasDiagnostics.Now;
            long heapBefore = AtlasDiagnostics.Heap;
            EnsureLayout();
            AtlasDiagnostics.Add(ref AtlasDiagnostics.LayoutTicks, layoutStartedAt);
            if (AtlasDiagnostics.Enabled)
            {
                AtlasDiagnostics.LayoutCount++;
                long afterLayout = AtlasDiagnostics.Heap;
                if (afterLayout > heapBefore) AtlasDiagnostics.LayoutBytes += afterLayout - heapBefore;
                _meshHeapMark = afterLayout;
            }

            var color32 = (Color32)color;
            // Fetched per rebuild, not cached: changing the atlas budget in
            // Project Settings replaces the atlas underneath us.
            var atlas = SharedGlyphAtlas.Atlas;
            CharsetRecorder.Record(DisplayText, _fontSize);

            foreach (var run in _layout.Runs)
            {
                var font = run.Font;
                // Per run, not per label: <size> means a run can be a different
                // size from the one the label was configured with, and the
                // atlas density bucket has to follow it or the tile is fetched
                // at the wrong resolution.
                float runSize = run.FontSize > 0f ? run.FontSize : _fontSize;
                int runPpem = GlyphAtlas.QuantizePixelsPerEm(runSize);
                float scale = runSize / font.UnitsPerEm;
                var runColor = run.Style.HasColor ? Multiply(color32, run.Style.Color) : color32;
                float unitsPerTilePixel = font.UnitsPerEm / (float)runPpem;
                // A cluster's merged tile must fit the atlas; cap its ink width.
                float maxClusterUnits = 1000f * unitsPerTilePixel;
                // Glyphs whose ink joins must share a cluster; anything further
                // apart stays its own tile so the cache survives text edits.
                float mergeGapUnits = GlyphClusters.DefaultMergeGapUnits(font);

                float penX = _blockOrigin.x + run.X;
                float baseline = _blockOrigin.y - run.Baseline + run.BaselineShift;

                // Each cluster of ink-overlapping glyphs bakes as ONE merged SDF,
                // so joints between connected glyphs live in the field's interior —
                // there is no boundary left to seam.
                long splitStartedAt = AtlasDiagnostics.Now;
                GlyphClusters.Split(font, _layout.Glyphs, run.GlyphStart, run.GlyphCount,
                    _clusters, _positioned, maxClusterUnits, mergeGapUnits);
                AtlasDiagnostics.Add(ref AtlasDiagnostics.SplitTicks, splitStartedAt);

                // Bake everything this run is missing in one dispatch: a job per
                // glyph spends more on scheduling than on the field itself.
                long lookupStartedAt = AtlasDiagnostics.Now;
                atlas.PrepareClusters(font, runSize, _positioned, _clusters);
                AtlasDiagnostics.Add(ref AtlasDiagnostics.LookupTicks, lookupStartedAt);

                foreach (var cluster in _clusters)
                {
                    lookupStartedAt = AtlasDiagnostics.Now;
                    var loc = atlas.GetOrAddCluster(font, runSize,
                        _positioned, cluster.Start, cluster.Count, cluster.Hash);
                    AtlasDiagnostics.Add(ref AtlasDiagnostics.LookupTicks, lookupStartedAt);
                    if (!loc.HasPixels) continue;

                    long emitStartedAt = AtlasDiagnostics.Now;
                    float x = penX + (cluster.PenX + loc.OriginUnits.x) * scale;
                    float y = baseline + loc.OriginUnits.y * scale;
                    EmitQuad(vh, x, y,
                        loc.SizeUnits.x * scale, loc.SizeUnits.y * scale,
                        loc.UvRect, loc.Layer, runColor);
                    AtlasDiagnostics.Add(ref AtlasDiagnostics.EmitTicks, emitStartedAt);
                }
            }

            if (AtlasDiagnostics.Enabled)
            {
                long afterMesh = AtlasDiagnostics.Heap;
                if (afterMesh > _meshHeapMark) AtlasDiagnostics.MeshBytes += afterMesh - _meshHeapMark;
            }

            // One upload per frame for the whole canvas, not one per label.
            AtlasFlushScheduler.Request();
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

#if HAPPYTEXT_UGUI_HAS_MAX_SIZE
        // uGUI 2.6 added max-size members to ILayoutElement. Implementing them
        // unconditionally would not compile against older uGUI, and not
        // implementing them stops the package compiling against newer uGUI —
        // hence the version define (see HappyText.UGUI.asmdef). A label imposes
        // no maximum of its own; negative means "not set", as it does for
        // flexible size.
        public float maxWidth => -1f;

        public float maxHeight => -1f;
#endif

        /// <summary>
        /// The label's colour tinted by a <c>&lt;color&gt;</c> tag. Multiplying
        /// rather than replacing is what makes fading a label out still fade
        /// its coloured words — the tag says "red", not "opaque red".
        /// </summary>
        private static Color32 Multiply(Color32 a, Color32 b) => new Color32(
            (byte)(a.r * b.r / 255), (byte)(a.g * b.g / 255),
            (byte)(a.b * b.b / 255), (byte)(a.a * b.a / 255));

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
