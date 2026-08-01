using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// A glyph SDF bitmap plus the mapping back into glyph units.
    /// The bitmap covers [OriginUnits, OriginUnits + (Width,Height) *
    /// UnitsPerPixel], row 0 at the bottom (y-up, matching Unity textures).
    /// </summary>
    public struct RasterizedGlyph
    {
        public byte[] Pixels;        // Width * Height, R8 SDF
        public int Width, Height;
        public Vector2 OriginUnits;  // glyph-space position of the tile's bottom-left
        public float UnitsPerPixel;
        public bool IsEmpty;         // no contours (space etc.)
    }

    /// <summary>
    /// Turns a glyph outline into an SDF tile via the Burst rasterize job.
    /// Rasterization density is caller-chosen (pixels per font unit) and
    /// uniform across glyphs: consistent density is what keeps abutting
    /// joints in connected scripts registered to each other.
    /// Main-thread synchronous for now; the async pipeline comes later.
    /// </summary>
    public static class GlyphRasterizer
    {
        public const int Padding = 4;
        public const float SpreadPixels = 4f;
        public const int MaxTileEdge = 512;

        private static readonly GlyphOutline s_outline = new GlyphOutline();

        public static RasterizedGlyph Rasterize(FontData font, uint glyphId, float pixelsPerUnit)
        {
            s_outline.Clear();
            OutlineExtractor.Extract(font, glyphId, s_outline);
            return RasterizeContours(s_outline.Contours, null, pixelsPerUnit);
        }

        /// <summary>
        /// Rasterizes a set of already-positioned contours (glyph units) into
        /// one SDF tile. Used both for single glyphs and for merged clusters
        /// of connected glyphs — a cluster baked as one field has its joints
        /// in the SDF interior, which is what makes them seam-proof.
        /// <paramref name="groups"/> assigns each contour to its source glyph
        /// (ascending; null = all one group): signed distance is resolved per
        /// group and unioned, so edges buried inside another glyph's ink
        /// cannot dent the field.
        /// </summary>
        public static RasterizedGlyph RasterizeContours(List<List<Vector2>> contours,
            List<int> groups, float pixelsPerUnit)
        {
            int pointCount = 0;
            foreach (var contour in contours)
                if (contour.Count >= 2) pointCount += contour.Count;

            if (pointCount == 0)
                return new RasterizedGlyph { IsEmpty = true };

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var contour in contours)
            {
                foreach (var p in contour)
                {
                    min = Vector2.Min(min, p);
                    max = Vector2.Max(max, p);
                }
            }

            int width = Mathf.Min(MaxTileEdge, Mathf.CeilToInt((max.x - min.x) * pixelsPerUnit) + 2 * Padding);
            int height = Mathf.Min(MaxTileEdge, Mathf.CeilToInt((max.y - min.y) * pixelsPerUnit) + 2 * Padding);
            float unitsPerPixel = 1f / pixelsPerUnit;
            var origin = min - new Vector2(Padding, Padding) * unitsPerPixel;

            int contourCount = CountContours(contours);
            var points = new NativeArray<float2>(pointCount, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var ranges = new NativeArray<int2>(contourCount, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var contourGroups = new NativeArray<int>(contourCount, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var output = new NativeArray<byte>(width * height, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);

            int pi = 0, ci = 0;
            for (int k = 0; k < contours.Count; k++)
            {
                var contour = contours[k];
                if (contour.Count < 2) continue;
                contourGroups[ci] = groups?[k] ?? 0;
                ranges[ci++] = new int2(pi, contour.Count);
                foreach (var p in contour)
                    points[pi++] = new float2(p.x, p.y);
            }

            var job = new SdfRasterizeJob
            {
                Points = points,
                ContourRanges = ranges,
                ContourGroups = contourGroups,
                Width = width,
                OriginUnits = new float2(origin.x, origin.y),
                UnitsPerPixel = unitsPerPixel,
                SpreadPixels = SpreadPixels,
                Output = output,
            };
            job.Schedule(width * height, 64).Complete();

            var result = new RasterizedGlyph
            {
                Pixels = output.ToArray(),
                Width = width,
                Height = height,
                OriginUnits = origin,
                UnitsPerPixel = unitsPerPixel,
            };

            points.Dispose();
            ranges.Dispose();
            contourGroups.Dispose();
            output.Dispose();
            return result;
        }

        private static int CountContours(List<List<Vector2>> contours)
        {
            int n = 0;
            foreach (var contour in contours)
                if (contour.Count >= 2) n++;
            return n;
        }
    }
}
