using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HappyText.Native;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// A font loaded from raw bytes (TTF/OTF/TTC), holding the native
    /// HarfBuzz blob/face/font handles. Fonts load from memory only —
    /// no file I/O at runtime.
    /// </summary>
    public sealed class FontData : IDisposable
    {
        private GCHandle _bytesHandle;
        // Variant instances borrow the face and blob from the font they came from.
        private bool _ownsFace;
        internal IntPtr Blob { get; private set; }
        internal IntPtr Face { get; private set; }
        internal IntPtr Font { get; private set; }

        /// <summary>Design units per em (typically 1000 or 2048).</summary>
        public uint UnitsPerEm { get; private set; }

        /// <summary>Horizontal font metrics in design units (ascender is positive, descender negative).</summary>
        public int Ascender { get; private set; }

        public int Descender { get; private set; }

        public int LineGap { get; private set; }

        /// <summary>
        /// Bumped whenever the outlines change (variation settings), so
        /// rasterized-glyph caches can tell one instance of a variable font
        /// from another.
        /// </summary>
        public int Generation { get; private set; }

        public bool IsValid => Font != IntPtr.Zero;

        /// <summary>True if the font carries an OpenType variations table.</summary>
        public bool IsVariable => Face != IntPtr.Zero && HarfBuzzApi.hb_ot_var_has_data(Face) != 0;

        public static FontData Load(byte[] fontBytes, uint faceIndex = 0)
        {
            if (fontBytes == null || fontBytes.Length == 0)
                throw new ArgumentException("Font bytes are empty.", nameof(fontBytes));

            var data = new FontData();
            // Pin the managed array instead of copying; the blob reads it in place.
            data._bytesHandle = GCHandle.Alloc(fontBytes, GCHandleType.Pinned);
            data.Blob = HarfBuzzApi.hb_blob_create(
                data._bytesHandle.AddrOfPinnedObject(), (uint)fontBytes.Length,
                HarfBuzzApi.HB_MEMORY_MODE_READONLY, IntPtr.Zero, IntPtr.Zero);
            data.Face = HarfBuzzApi.hb_face_create(data.Blob, faceIndex);
            data.Font = HarfBuzzApi.hb_font_create(data.Face);
            data.UnitsPerEm = HarfBuzzApi.hb_face_get_upem(data.Face);
            data._ownsFace = true;
            data.ReadMetrics();
            return data;
        }

        /// <summary>
        /// A second font handle over the same parsed face, with its own
        /// variation settings. Two labels can render one variable font at
        /// different weights without fighting over one handle, and the face
        /// (the expensive part) is parsed only once.
        /// </summary>
        public FontData CreateVariant(params FontVariation[] variations)
        {
            if (!IsValid) throw new InvalidOperationException("Font is not loaded.");

            var variant = new FontData
            {
                Face = Face,
                Font = HarfBuzzApi.hb_font_create(Face),
                UnitsPerEm = UnitsPerEm,
                _ownsFace = false,
            };
            variant.ReadMetrics();
            if (variations is { Length: > 0 }) variant.SetVariations(variations);
            return variant;
        }

        private void ReadMetrics()
        {
            if (HarfBuzzApi.hb_font_get_h_extents(Font, out var extents) != 0)
            {
                Ascender = extents.Ascender;
                Descender = extents.Descender;
                LineGap = extents.LineGap;
            }
            else
            {
                // Fonts without hhea/OS2 extents still need a sane line box.
                Ascender = (int)(UnitsPerEm * 0.8f);
                Descender = -(int)(UnitsPerEm * 0.2f);
                LineGap = 0;
            }
        }

        /// <summary>True if the font has a glyph for this codepoint.</summary>
        public bool HasGlyph(int codepoint) =>
            IsValid && HarfBuzzApi.hb_font_get_nominal_glyph(Font, (uint)codepoint, out uint glyph) != 0
            && glyph != 0;

        /// <summary>The variation axes this font exposes (empty for static fonts).</summary>
        public FontAxis[] GetVariationAxes()
        {
            if (!IsVariable) return System.Array.Empty<FontAxis>();
            unsafe
            {
                // The axis count is an in/out parameter: it has to say how much
                // room the array has, so query the real count first.
                uint count = HarfBuzzApi.hb_ot_var_get_axis_count(Face);
                if (count == 0) return System.Array.Empty<FontAxis>();

                var infos = stackalloc HBVarAxisInfo[(int)count];
                HarfBuzzApi.hb_ot_var_get_axis_infos(Face, 0, ref count, infos);
                var axes = new FontAxis[count];
                for (int i = 0; i < count; i++)
                {
                    axes[i] = new FontAxis(TagToString(infos[i].Tag),
                        infos[i].MinValue, infos[i].DefaultValue, infos[i].MaxValue);
                }
                return axes;
            }
        }

        /// <summary>
        /// Applies variation axis settings (e.g. <c>wght</c> 700, <c>wdth</c> 87.5).
        /// Outlines, advances and cached metrics all change, so this bumps
        /// <see cref="Generation"/> and drops the ink-bounds cache.
        /// </summary>
        public void SetVariations(params FontVariation[] variations)
        {
            if (!IsValid) return;
            unsafe
            {
                int count = variations?.Length ?? 0;
                var native = stackalloc HBVariation[count > 0 ? count : 1];
                for (int i = 0; i < count; i++)
                    native[i] = new HBVariation { Tag = StringToTag(variations[i].Tag), Value = variations[i].Value };
                HarfBuzzApi.hb_font_set_variations(Font, native, (uint)count);
            }
            _inkBounds?.Clear();
            ReadMetrics();
            Generation++;
        }

        private static uint StringToTag(string tag)
        {
            uint value = 0;
            for (int i = 0; i < 4; i++)
                value = (value << 8) | (uint)(byte)(i < tag.Length ? tag[i] : ' ');
            return value;
        }

        private static string TagToString(uint tag) => new string(new[]
        {
            (char)((tag >> 24) & 0xFF), (char)((tag >> 16) & 0xFF),
            (char)((tag >> 8) & 0xFF), (char)(tag & 0xFF),
        });

        private Dictionary<uint, (Vector2 min, Vector2 max, bool hasInk)> _inkBounds;
        private static readonly GlyphOutline s_boundsScratch = new GlyphOutline();

        /// <summary>
        /// Ink bounding box of a glyph in font units (cached). Returns false
        /// for glyphs without contours (spaces, controls).
        ///
        /// This asks HarfBuzz for the box directly rather than flattening the
        /// outline to measure it. Clustering calls this for every glyph of
        /// every line, and a font's glyphs are not all resident: in a CJK chat
        /// stream the misses alone cost about as much as rasterizing, for a
        /// number the font already stores. The outline walk stays as a
        /// fallback for faces whose extents HarfBuzz cannot report.
        /// </summary>
        public bool TryGetInkBounds(uint glyphId, out Vector2 min, out Vector2 max)
        {
            _inkBounds ??= new Dictionary<uint, (Vector2, Vector2, bool)>();
            if (!_inkBounds.TryGetValue(glyphId, out var cached))
            {
                cached = HarfBuzzApi.hb_font_get_glyph_extents(Font, glyphId, out var extents) != 0
                    ? FromExtents(extents)
                    : FromOutline(glyphId);
                _inkBounds[glyphId] = cached;
            }
            min = cached.min;
            max = cached.max;
            return cached.hasInk;
        }

        private static (Vector2, Vector2, bool) FromExtents(HBGlyphExtents e)
        {
            // Height runs downward from the bearing.
            var lo = new Vector2(e.XBearing, e.YBearing + e.Height);
            var hi = new Vector2(e.XBearing + e.Width, e.YBearing);
            bool hasInk = e.Width != 0 && e.Height != 0;
            return (lo, hi, hasInk);
        }

        private (Vector2, Vector2, bool) FromOutline(uint glyphId)
        {
            s_boundsScratch.Clear();
            OutlineExtractor.Extract(this, glyphId, s_boundsScratch);
            var lo = new Vector2(float.MaxValue, float.MaxValue);
            var hi = new Vector2(float.MinValue, float.MinValue);
            bool hasInk = false;
            foreach (var contour in s_boundsScratch.Contours)
            {
                if (contour.Count < 2) continue;
                hasInk = true;
                foreach (var p in contour)
                {
                    lo = Vector2.Min(lo, p);
                    hi = Vector2.Max(hi, p);
                }
            }
            return (lo, hi, hasInk);
        }

        public void Dispose()
        {
            if (Font != IntPtr.Zero) { HarfBuzzApi.hb_font_destroy(Font); Font = IntPtr.Zero; }
            if (_ownsFace)
            {
                if (Face != IntPtr.Zero) { HarfBuzzApi.hb_face_destroy(Face); }
                if (Blob != IntPtr.Zero) { HarfBuzzApi.hb_blob_destroy(Blob); }
                if (_bytesHandle.IsAllocated) _bytesHandle.Free();
            }
            Face = IntPtr.Zero;
            Blob = IntPtr.Zero;
            GC.SuppressFinalize(this);
        }

        ~FontData()
        {
            Dispose();
        }
    }
}
