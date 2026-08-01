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
        internal IntPtr Blob { get; private set; }
        internal IntPtr Face { get; private set; }
        internal IntPtr Font { get; private set; }

        /// <summary>Design units per em (typically 1000 or 2048).</summary>
        public uint UnitsPerEm { get; private set; }

        public bool IsValid => Font != IntPtr.Zero;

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
            return data;
        }

        private Dictionary<uint, (Vector2 min, Vector2 max, bool hasInk)> _inkBounds;
        private static readonly GlyphOutline s_boundsScratch = new GlyphOutline();

        /// <summary>
        /// Ink bounding box of a glyph in font units (cached). Returns false
        /// for glyphs without contours (spaces, controls).
        /// </summary>
        public bool TryGetInkBounds(uint glyphId, out Vector2 min, out Vector2 max)
        {
            _inkBounds ??= new Dictionary<uint, (Vector2, Vector2, bool)>();
            if (!_inkBounds.TryGetValue(glyphId, out var cached))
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
                cached = (lo, hi, hasInk);
                _inkBounds[glyphId] = cached;
            }
            min = cached.min;
            max = cached.max;
            return cached.hasInk;
        }

        public void Dispose()
        {
            if (Font != IntPtr.Zero) { HarfBuzzApi.hb_font_destroy(Font); Font = IntPtr.Zero; }
            if (Face != IntPtr.Zero) { HarfBuzzApi.hb_face_destroy(Face); Face = IntPtr.Zero; }
            if (Blob != IntPtr.Zero) { HarfBuzzApi.hb_blob_destroy(Blob); Blob = IntPtr.Zero; }
            if (_bytesHandle.IsAllocated) _bytesHandle.Free();
            GC.SuppressFinalize(this);
        }

        ~FontData()
        {
            Dispose();
        }
    }
}
