using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace HappyText
{
    /// <summary>One tile to rasterize: positioned contours at a chosen density.</summary>
    public struct RasterizeRequest
    {
        public List<List<Vector2>> Contours;
        public List<int> Groups;      // source glyph per contour (null = one group)
        public float PixelsPerUnit;
    }

    public static partial class GlyphRasterizer
    {
        /// <summary>
        /// Rasterizes several tiles in one dispatch, appending one
        /// <see cref="RasterizedGlyph"/> per request.
        ///
        /// This is the path that matters for cost. A single glyph pays the job
        /// scheduling and temporary allocations in full — measured at 18 ppem, a
        /// Hangul tile spent about 132 ns per texel against 34 ns for a tile
        /// five times larger, and the difference is all fixed overhead. Every
        /// tile a frame needs therefore goes up together.
        /// </summary>
        public static void RasterizeBatch(IReadOnlyList<RasterizeRequest> requests,
            List<RasterizedGlyph> results)
        {
            results.Clear();
            if (requests == null || requests.Count == 0) return;

            long startedAt = AtlasDiagnostics.Now;

            int totalPoints = 0, totalContours = 0, totalTexels = 0;
            var descs = new List<SdfTileDesc>(requests.Count);
            var origins = new List<Vector2>(requests.Count);

            // First pass: size everything and lay out the tiles.
            foreach (var request in requests)
            {
                int points = 0, contours = 0;
                var min = new Vector2(float.MaxValue, float.MaxValue);
                var max = new Vector2(float.MinValue, float.MinValue);
                foreach (var contour in request.Contours)
                {
                    if (contour.Count < 2) continue;
                    points += contour.Count;
                    contours++;
                    foreach (var p in contour)
                    {
                        min = Vector2.Min(min, p);
                        max = Vector2.Max(max, p);
                    }
                }

                if (points == 0)
                {
                    results.Add(new RasterizedGlyph { IsEmpty = true });
                    descs.Add(default);
                    origins.Add(Vector2.zero);
                    continue;
                }

                float unitsPerPixel = 1f / request.PixelsPerUnit;
                int width = Mathf.Min(MaxTileEdge,
                    Mathf.CeilToInt((max.x - min.x) * request.PixelsPerUnit) + 2 * Padding);
                int height = Mathf.Min(MaxTileEdge,
                    Mathf.CeilToInt((max.y - min.y) * request.PixelsPerUnit) + 2 * Padding);
                var origin = min - new Vector2(Padding, Padding) * unitsPerPixel;

                descs.Add(new SdfTileDesc
                {
                    ContourStart = totalContours,
                    ContourCount = contours,
                    OutputStart = totalTexels,
                    Width = width,
                    Height = height,
                    OriginUnits = new float2(origin.x, origin.y),
                    UnitsPerPixel = unitsPerPixel,
                });
                origins.Add(origin);
                results.Add(new RasterizedGlyph
                {
                    Width = width,
                    Height = height,
                    OriginUnits = origin,
                    UnitsPerPixel = unitsPerPixel,
                });

                totalPoints += points;
                totalContours += contours;
                totalTexels += width * height;
            }

            if (totalTexels == 0)
            {
                AtlasDiagnostics.Add(ref AtlasDiagnostics.RasterizeTicks, startedAt);
                return;
            }

            var pointArray = new NativeArray<float2>(totalPoints, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var ranges = new NativeArray<int2>(totalContours, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var groupArray = new NativeArray<int>(totalContours, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var bounds = new NativeArray<float4>(totalContours, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var tiles = new NativeArray<SdfTileDesc>(descs.Count, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var tileEnds = new NativeArray<int>(descs.Count, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);
            var output = new NativeArray<byte>(totalTexels, Allocator.TempJob,
                NativeArrayOptions.UninitializedMemory);

            int pi = 0, ci = 0, texelEnd = 0;
            for (int r = 0; r < requests.Count; r++)
            {
                var request = requests[r];
                var desc = descs[r];
                for (int k = 0; k < request.Contours.Count; k++)
                {
                    var contour = request.Contours[k];
                    if (contour.Count < 2) continue;
                    groupArray[ci] = request.Groups?[k] ?? 0;
                    ranges[ci] = new int2(pi, contour.Count);

                    var lo = new Vector2(float.MaxValue, float.MaxValue);
                    var hi = new Vector2(float.MinValue, float.MinValue);
                    foreach (var p in contour)
                    {
                        lo = Vector2.Min(lo, p);
                        hi = Vector2.Max(hi, p);
                        pointArray[pi++] = new float2(p.x, p.y);
                    }
                    bounds[ci++] = new float4(lo.x, lo.y, hi.x, hi.y);
                }

                tiles[r] = desc;
                texelEnd += desc.Width * desc.Height;
                tileEnds[r] = texelEnd;
            }

            var job = new SdfBatchJob
            {
                Points = pointArray,
                ContourRanges = ranges,
                ContourGroups = groupArray,
                ContourBounds = bounds,
                Tiles = tiles,
                TileEnds = tileEnds,
                SpreadPixels = SpreadPixels,
                Cull = Cull,
                Output = output,
            };
            job.Schedule(totalTexels, 128).Complete();

            for (int r = 0; r < results.Count; r++)
            {
                var result = results[r];
                if (result.IsEmpty) continue;
                int count = result.Width * result.Height;
                result.Pixels = new byte[count];
                NativeArray<byte>.Copy(output, descs[r].OutputStart, result.Pixels, 0, count);
                results[r] = result;
            }

            pointArray.Dispose();
            ranges.Dispose();
            groupArray.Dispose();
            bounds.Dispose();
            tiles.Dispose();
            tileEnds.Dispose();
            output.Dispose();

            AtlasDiagnostics.Add(ref AtlasDiagnostics.RasterizeTicks, startedAt);
            if (AtlasDiagnostics.Enabled)
            {
                AtlasDiagnostics.RasterizeCount += requests.Count;
                AtlasDiagnostics.DispatchCount++;
                AtlasDiagnostics.RasterizedPixels += totalTexels;
            }
        }
    }
}
