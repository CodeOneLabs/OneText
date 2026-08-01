using System.Collections.Generic;
using HappyText.Unicode;
using UnityEngine;
using UnityEngine.UI;

namespace HappyText.UGUI
{
    /// <summary>
    /// SDF-rendered shaped text inside a uGUI canvas — the first real
    /// HappyText renderer. Single line, single font for M2; layout and
    /// fallback land in M3/M4.
    /// </summary>
    [AddComponentMenu("HappyText/HappyText Label")]
    public sealed class HappyTextLabel : MaskableGraphic
    {
        [Tooltip("Font file bytes (rename .ttf to .ttf.bytes to import as TextAsset).")]
        [SerializeField] private TextAsset _fontAsset;

        [TextArea]
        [SerializeField] private string _text = "مرحبا بالعالم";

        [SerializeField] private float _fontSize = 64f;

        private FontData _font;
        private byte[] _fontBytesOverride;
        private Shaper _shaper;
        private GlyphAtlas _atlas;
        private Material _sdfMaterial;
        private readonly List<ShapedGlyph> _glyphs = new List<ShapedGlyph>();
        private readonly List<BidiRuns.Run> _runs = new List<BidiRuns.Run>();

        public string Text
        {
            get => _text;
            set { _text = value; SetVerticesDirty(); }
        }

        public float FontSize
        {
            get => _fontSize;
            set { _fontSize = value; SetVerticesDirty(); }
        }

        /// <summary>Set the font from raw TTF/OTF bytes (overrides the TextAsset).</summary>
        public void SetFont(byte[] fontBytes)
        {
            _fontBytesOverride = fontBytes;
            _font?.Dispose();
            _font = null;
            SetVerticesDirty();
        }

        protected override void OnDestroy()
        {
            _font?.Dispose();
            _font = null;
            _shaper?.Dispose();
            _shaper = null;
            _atlas?.Dispose();
            _atlas = null;
            if (_sdfMaterial != null)
                DestroyImmediate(_sdfMaterial);
            base.OnDestroy();
        }

        private bool EnsureNativeState()
        {
            if (_font == null || !_font.IsValid)
            {
                byte[] bytes = _fontBytesOverride ?? (_fontAsset != null ? _fontAsset.bytes : null);
                if (bytes == null) return false;
                _font = FontData.Load(bytes);
            }
            _shaper ??= new Shaper();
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
                    AdditionalCanvasShaderChannels.TexCoord2;
            }
            return _font.IsValid;
        }

        private struct QuadInfo
        {
            public bool HasPixels;
            public float XMin, XMax, YMin, YMax;
            public Rect Uv;
            public int Layer;

            public float U(float x) => Uv.xMin + (x - XMin) / (XMax - XMin) * Uv.width;
            public float V(float y) => Uv.yMin + (y - YMin) / (YMax - YMin) * Uv.height;
        }

        private static readonly Vector3 s_Normal = new Vector3(0f, 0f, -1f);
        private static readonly Vector4 s_Tangent = new Vector4(1f, 0f, 0f, -1f);
        private readonly List<QuadInfo> _quads = new List<QuadInfo>();

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (string.IsNullOrEmpty(_text) || !EnsureNativeState()) return;

            float scale = _fontSize / _font.UnitsPerEm;
            var rect = GetPixelAdjustedRect();
            float penX = rect.xMin;
            float baseline = rect.center.y;
            var c = (Color32)color;

            // Pass 1: BiDi-split the paragraph into visual runs, shape each
            // with its resolved direction, and place quads left to right.
            BidiRuns.GetVisualRuns(_text, BidiAlgorithm.AutoDirection, _runs);
            _quads.Clear();
            foreach (var run in _runs)
            {
                _glyphs.Clear();
                _shaper.Shape(_font, _text, run.Start, run.Length,
                    run.IsRightToLeft ? Shaper.Direction.RightToLeft : Shaper.Direction.LeftToRight,
                    _glyphs);

                foreach (var glyph in _glyphs)
                {
                    var loc = _atlas.GetOrAdd(_font, glyph.GlyphId);
                    var quad = new QuadInfo { HasPixels = loc.HasPixels };
                    if (loc.HasPixels)
                    {
                        quad.XMin = penX + (glyph.XOffset + loc.OriginUnits.x) * scale;
                        quad.YMin = baseline + (glyph.YOffset + loc.OriginUnits.y) * scale;
                        quad.XMax = quad.XMin + loc.SizeUnits.x * scale;
                        quad.YMax = quad.YMin + loc.SizeUnits.y * scale;
                        quad.Uv = loc.UvRect;
                        quad.Layer = loc.Layer;
                    }
                    _quads.Add(quad);
                    penX += glyph.XAdvance * scale;
                }
            }

            // Pass 2: emit. Where neighboring quads overlap in x (connected
            // scripts, marks), the overlap becomes a dual-sampled joint strip
            // so the shader can union the two SDFs seamlessly; each glyph's
            // remaining x-range is emitted as regular single-sample segments.
            for (int i = 0; i < _quads.Count; i++)
            {
                var quad = _quads[i];
                if (!quad.HasPixels) continue;

                bool prevOverlaps = TryGetStrip(i - 1, i, out float ps0, out float ps1);
                bool nextOverlaps = TryGetStrip(i, i + 1, out float ns0, out float ns1);

                float ownStart = quad.XMin;
                if (prevOverlaps)
                {
                    EmitSegment(vh, quad, ownStart, ps0, c); // left of prev strip (marks)
                    ownStart = ps1;
                }
                float ownEnd = nextOverlaps ? ns0 : quad.XMax;
                EmitSegment(vh, quad, ownStart, ownEnd, c);
                if (nextOverlaps)
                {
                    EmitSegment(vh, quad, ns1, quad.XMax, c); // right of next strip (marks)
                    EmitStrip(vh, quad, _quads[i + 1], ns0, ns1, c);
                }
            }

            _atlas.Flush();
        }

        private bool TryGetStrip(int a, int b, out float x0, out float x1)
        {
            x0 = x1 = 0f;
            if (a < 0 || b >= _quads.Count) return false;
            if (!_quads[a].HasPixels || !_quads[b].HasPixels) return false;
            x0 = Mathf.Max(_quads[a].XMin, _quads[b].XMin);
            x1 = Mathf.Min(_quads[a].XMax, _quads[b].XMax);
            return x1 > x0;
        }

        private void EmitSegment(VertexHelper vh, in QuadInfo q, float x0, float x1, Color32 c)
        {
            if (x1 <= x0) return;
            int start = vh.currentVertCount;
            AddVert(vh, q, q, x0, q.YMin, c, 0f);
            AddVert(vh, q, q, x0, q.YMax, c, 0f);
            AddVert(vh, q, q, x1, q.YMax, c, 0f);
            AddVert(vh, q, q, x1, q.YMin, c, 0f);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }

        private void EmitStrip(VertexHelper vh, in QuadInfo a, in QuadInfo b, float x0, float x1, Color32 c)
        {
            float y0 = Mathf.Min(a.YMin, b.YMin);
            float y1 = Mathf.Max(a.YMax, b.YMax);
            int start = vh.currentVertCount;
            AddVert(vh, a, b, x0, y0, c, 1f);
            AddVert(vh, a, b, x0, y1, c, 1f);
            AddVert(vh, a, b, x1, y1, c, 1f);
            AddVert(vh, a, b, x1, y0, c, 1f);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }

        private static void AddVert(VertexHelper vh, in QuadInfo a, in QuadInfo b,
            float x, float y, Color32 c, float bWeight)
        {
            // v is linearly extrapolated outside each quad's own y-range; the
            // shader clamps it back into [uv.w, valid v-max] (padding ring).
            var uvA = new Vector4(a.U(x), a.V(y), a.Layer, a.Uv.yMin);
            var uvB = new Vector4(b.U(x), b.V(y), b.Layer, b.Uv.yMin);
            var valid = new Vector4(a.Uv.yMax, b.Uv.yMax, bWeight, 0f);
            vh.AddVert(new Vector3(x, y), c, uvA, uvB, valid, Vector4.zero, s_Normal, s_Tangent);
        }
    }
}
