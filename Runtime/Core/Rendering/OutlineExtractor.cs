using System;
using System.Collections.Generic;
using AOT;
using HappyText.Native;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// A glyph outline as flattened polyline contours, in font design units,
    /// y-up, origin at the glyph's own origin.
    /// </summary>
    public sealed class GlyphOutline
    {
        public readonly List<List<Vector2>> Contours = new List<List<Vector2>>();

        public void Clear() => Contours.Clear();
    }

    /// <summary>
    /// Extracts glyph outlines through HarfBuzz's draw API (hb-draw) and
    /// flattens Béziers into polylines. No FreeType needed for unhinted
    /// outlines of TrueType/CFF fonts.
    ///
    /// M1 scope: main-thread only (static callback state). The M2 atlas
    /// pipeline will replace this with per-thread native draw sessions.
    /// </summary>
    public static class OutlineExtractor
    {
        private const int CurveSegments = 8;

        private static IntPtr _dfuncs;
        private static GlyphOutline _current;
        private static List<Vector2> _contour;
        private static Vector2 _pen;

        // Delegates must be rooted so IL2CPP/Mono never collects the thunks.
        private static readonly HarfBuzzApi.DrawMoveToFunc s_moveTo = MoveTo;
        private static readonly HarfBuzzApi.DrawLineToFunc s_lineTo = LineTo;
        private static readonly HarfBuzzApi.DrawQuadraticToFunc s_quadTo = QuadTo;
        private static readonly HarfBuzzApi.DrawCubicToFunc s_cubicTo = CubicTo;
        private static readonly HarfBuzzApi.DrawClosePathFunc s_close = ClosePath;

        public static void Extract(FontData font, uint glyphId, GlyphOutline output)
        {
            if (font == null || !font.IsValid) throw new ArgumentException("Invalid font.", nameof(font));
            if (output == null) throw new ArgumentNullException(nameof(output));

            if (_dfuncs == IntPtr.Zero)
            {
                _dfuncs = HarfBuzzApi.hb_draw_funcs_create();
                HarfBuzzApi.hb_draw_funcs_set_move_to_func(_dfuncs, s_moveTo, IntPtr.Zero, IntPtr.Zero);
                HarfBuzzApi.hb_draw_funcs_set_line_to_func(_dfuncs, s_lineTo, IntPtr.Zero, IntPtr.Zero);
                HarfBuzzApi.hb_draw_funcs_set_quadratic_to_func(_dfuncs, s_quadTo, IntPtr.Zero, IntPtr.Zero);
                HarfBuzzApi.hb_draw_funcs_set_cubic_to_func(_dfuncs, s_cubicTo, IntPtr.Zero, IntPtr.Zero);
                HarfBuzzApi.hb_draw_funcs_set_close_path_func(_dfuncs, s_close, IntPtr.Zero, IntPtr.Zero);
            }

            _current = output;
            _contour = null;
            HarfBuzzApi.hb_font_draw_glyph(font.Font, glyphId, _dfuncs, IntPtr.Zero);
            _current = null;
            _contour = null;
        }

        [MonoPInvokeCallback(typeof(HarfBuzzApi.DrawMoveToFunc))]
        private static void MoveTo(IntPtr d, IntPtr dd, IntPtr st, float x, float y, IntPtr u)
        {
            _contour = new List<Vector2>();
            _current.Contours.Add(_contour);
            _pen = new Vector2(x, y);
            _contour.Add(_pen);
        }

        [MonoPInvokeCallback(typeof(HarfBuzzApi.DrawLineToFunc))]
        private static void LineTo(IntPtr d, IntPtr dd, IntPtr st, float x, float y, IntPtr u)
        {
            _pen = new Vector2(x, y);
            _contour.Add(_pen);
        }

        [MonoPInvokeCallback(typeof(HarfBuzzApi.DrawQuadraticToFunc))]
        private static void QuadTo(IntPtr d, IntPtr dd, IntPtr st, float cx, float cy, float x, float y, IntPtr u)
        {
            var p0 = _pen;
            var c = new Vector2(cx, cy);
            var p1 = new Vector2(x, y);
            for (int i = 1; i <= CurveSegments; i++)
            {
                float t = i / (float)CurveSegments;
                float s = 1f - t;
                _contour.Add(s * s * p0 + 2f * s * t * c + t * t * p1);
            }
            _pen = p1;
        }

        [MonoPInvokeCallback(typeof(HarfBuzzApi.DrawCubicToFunc))]
        private static void CubicTo(IntPtr d, IntPtr dd, IntPtr st, float c1x, float c1y, float c2x, float c2y, float x, float y, IntPtr u)
        {
            var p0 = _pen;
            var c1 = new Vector2(c1x, c1y);
            var c2 = new Vector2(c2x, c2y);
            var p1 = new Vector2(x, y);
            for (int i = 1; i <= CurveSegments; i++)
            {
                float t = i / (float)CurveSegments;
                float s = 1f - t;
                _contour.Add(s * s * s * p0 + 3f * s * s * t * c1 + 3f * s * t * t * c2 + t * t * t * p1);
            }
            _pen = p1;
        }

        [MonoPInvokeCallback(typeof(HarfBuzzApi.DrawClosePathFunc))]
        private static void ClosePath(IntPtr d, IntPtr dd, IntPtr st, IntPtr u)
        {
            if (_contour != null && _contour.Count > 0)
                _contour.Add(_contour[0]);
        }
    }
}
