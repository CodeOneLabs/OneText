using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// A glyph SDF bitmap plus the mapping back into glyph units.
    /// The bitmap covers [OriginUnits, OriginUnits + Size * UnitsPerPixel],
    /// row 0 at the bottom (y-up, matching Unity texture layout).
    /// </summary>
    public struct RasterizedGlyph
    {
        public byte[] Pixels;        // Size * Size, R8 SDF
        public int Size;             // square tile edge in px
        public Vector2 OriginUnits;  // glyph-space position of the tile's bottom-left
        public float UnitsPerPixel;
        public bool IsEmpty;         // no contours (space etc.)
    }

    /// <summary>
    /// Turns a glyph outline into an SDF tile via the Burst rasterize job.
    /// Main-thread synchronous for M2; the async atlas pipeline comes later.
    /// </summary>
    public static class GlyphRasterizer
    {
        public const int Padding = 4;
        public const float SpreadPixels = 4f;

        private static readonly GlyphOutline s_outline = new GlyphOutline();

        public static RasterizedGlyph Rasterize(FontData font, uint glyphId, int tileSize)
        {
            s_outline.Clear();
            OutlineExtractor.Extract(font, glyphId, s_outline);

            int pointCount = 0;
            foreach (var contour in s_outline.Contours)
                if (contour.Count >= 2) pointCount += contour.Count;

            if (pointCount == 0)
                return new RasterizedGlyph { IsEmpty = true, Size = tileSize };

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var contour in s_outline.Contours)
            {
                foreach (var p in contour)
                {
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
            }

            int content = tileSize - 2 * Padding;
            float extent = Mathf.Max(max.x - min.x, max.y - min.y, 1f);
            float unitsPerPixel = extent / content;
            var origin = min - new Vector2(Padding, Padding) * unitsPerPixel;

            var points = new NativeArray<float2>(pointCount, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var ranges = new NativeArray<int2>(CountContours(), Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var output = new NativeArray<byte>(tileSize * tileSize, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);

            int pi = 0, ci = 0;
            foreach (var contour in s_outline.Contours)
            {
                if (contour.Count < 2) continue;
                ranges[ci++] = new int2(pi, contour.Count);
                foreach (var p in contour)
                    points[pi++] = new float2(p.x, p.y);
            }

            var job = new SdfRasterizeJob
            {
                Points = points,
                ContourRanges = ranges,
                Width = tileSize,
                OriginUnits = new float2(origin.x, origin.y),
                UnitsPerPixel = unitsPerPixel,
                SpreadPixels = SpreadPixels,
                Output = output,
            };
            job.Schedule(tileSize * tileSize, 64).Complete();

            var result = new RasterizedGlyph
            {
                Pixels = output.ToArray(),
                Size = tileSize,
                OriginUnits = origin,
                UnitsPerPixel = unitsPerPixel,
            };

            points.Dispose();
            ranges.Dispose();
            output.Dispose();
            return result;
        }

        private static int CountContours()
        {
            int n = 0;
            foreach (var contour in s_outline.Contours)
                if (contour.Count >= 2) n++;
            return n;
        }
    }
}
