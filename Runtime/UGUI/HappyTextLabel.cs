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
                    AdditionalCanvasShaderChannels.TexCoord2 |
                    AdditionalCanvasShaderChannels.TexCoord3;
            }
            return _font.IsValid;
        }

        private static readonly Vector3 s_Normal = new Vector3(0f, 0f, -1f);
        private static readonly Vector4 s_Tangent = new Vector4(1f, 0f, 0f, -1f);
        private static readonly Vector4 s_UnusedSample = new Vector4(0f, 0f, -1f, 0f);
        private readonly List<GlyphClusters.Cluster> _clusters = new List<GlyphClusters.Cluster>();
        private readonly List<PositionedGlyph> _positioned = new List<PositionedGlyph>();

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (string.IsNullOrEmpty(_text) || !EnsureNativeState()) return;

            float scale = _fontSize / _font.UnitsPerEm;
            int ppem = GlyphAtlas.QuantizePixelsPerEm(_fontSize);
            float unitsPerTilePixel = _font.UnitsPerEm / (float)ppem;
            // A cluster's merged tile must fit the atlas; cap its ink width.
            float maxClusterUnits = 1000f * unitsPerTilePixel;
            // Glyphs whose tiles could visually interact must share a cluster.
            float mergeGapUnits = 2f * GlyphRasterizer.Padding * unitsPerTilePixel;

            var rect = GetPixelAdjustedRect();
            float penX = rect.xMin;
            float baseline = rect.center.y;
            var c = (Color32)color;

            // BiDi-split into visual runs, shape each with its resolved
            // direction, then bake each cluster of ink-overlapping glyphs as
            // ONE merged SDF tile — joints between connected glyphs live in
            // the field interior, so there is no boundary left to seam.
            BidiRuns.GetVisualRuns(_text, BidiAlgorithm.AutoDirection, _runs);
            foreach (var run in _runs)
            {
                _glyphs.Clear();
                _shaper.Shape(_font, _text, run.Start, run.Length,
                    run.IsRightToLeft ? Shaper.Direction.RightToLeft : Shaper.Direction.LeftToRight,
                    _glyphs);

                GlyphClusters.Split(_font, _glyphs, _clusters, _positioned, maxClusterUnits, mergeGapUnits);
                foreach (var cluster in _clusters)
                {
                    var loc = _atlas.GetOrAddCluster(_font, _fontSize,
                        _positioned, cluster.Start, cluster.Count, cluster.Hash);
                    if (!loc.HasPixels) continue;

                    float x = penX + (cluster.PenX + loc.OriginUnits.x) * scale;
                    float y = baseline + loc.OriginUnits.y * scale;
                    EmitQuad(vh, x, y,
                        loc.SizeUnits.x * scale, loc.SizeUnits.y * scale,
                        loc.UvRect, loc.Layer, c);
                }

                int runAdvance = 0;
                foreach (var glyph in _glyphs)
                    runAdvance += glyph.XAdvance;
                penX += runAdvance * scale;
            }

            _atlas.Flush();
        }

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
