using System.Collections.Generic;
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
            return _font.IsValid;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (string.IsNullOrEmpty(_text) || !EnsureNativeState()) return;

            _glyphs.Clear();
            _shaper.Shape(_font, _text, _glyphs);

            float scale = _fontSize / _font.UnitsPerEm;
            var rect = GetPixelAdjustedRect();
            float penX = rect.xMin;
            float baseline = rect.center.y;
            var c = (Color32)color;

            foreach (var glyph in _glyphs)
            {
                var loc = _atlas.GetOrAdd(_font, glyph.GlyphId);
                if (loc.HasPixels)
                {
                    float x = penX + (glyph.XOffset + loc.OriginUnits.x) * scale;
                    float y = baseline + (glyph.YOffset + loc.OriginUnits.y) * scale;
                    float w = loc.SizeUnits.x * scale;
                    float h = loc.SizeUnits.y * scale;
                    var uv = loc.UvRect;

                    int start = vh.currentVertCount;
                    vh.AddVert(new Vector3(x, y), c, new Vector4(uv.xMin, uv.yMin, loc.Layer, 0));
                    vh.AddVert(new Vector3(x, y + h), c, new Vector4(uv.xMin, uv.yMax, loc.Layer, 0));
                    vh.AddVert(new Vector3(x + w, y + h), c, new Vector4(uv.xMax, uv.yMax, loc.Layer, 0));
                    vh.AddVert(new Vector3(x + w, y), c, new Vector4(uv.xMax, uv.yMin, loc.Layer, 0));
                    vh.AddTriangle(start, start + 1, start + 2);
                    vh.AddTriangle(start, start + 2, start + 3);
                }

                penX += glyph.XAdvance * scale;
            }

            _atlas.Flush();
        }
    }
}
