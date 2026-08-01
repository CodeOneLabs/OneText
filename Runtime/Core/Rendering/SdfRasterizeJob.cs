using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace HappyText
{
    /// <summary>
    /// Burst job: signed distance field from flattened glyph contours.
    /// One invocation per texel; distance is exact to the polyline, sign by
    /// nonzero winding (TrueType fill rule). Output is 0..255 with 0.5 (128)
    /// on the contour, higher inside.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Fast)]
    internal struct SdfRasterizeJob : IJobParallelFor
    {
        [ReadOnly] public NativeArray<float2> Points;
        [ReadOnly] public NativeArray<int2> ContourRanges; // x = start index, y = point count
        [ReadOnly] public NativeArray<int> ContourGroups;  // source glyph per contour, ascending

        public int Width;
        public float2 OriginUnits;   // glyph-space position of texel (0,0)'s corner
        public float UnitsPerPixel;
        public float SpreadPixels;   // half-range of the encoded distance, in pixels

        [WriteOnly] public NativeArray<byte> Output;

        public void Execute(int index)
        {
            int px = index % Width;
            int py = index / Width;
            float2 p = OriginUnits + new float2(px + 0.5f, py + 0.5f) * UnitsPerPixel;

            // Signed distance is computed PER GROUP (source glyph) and the
            // groups are unioned at field level (min in outside-positive
            // convention). Measuring distance against all contours at once
            // would let edges buried inside another glyph's ink carve shallow
            // valleys into the union — the seam artifact this job exists to
            // prevent. Contours arrive sorted by group, so one pass suffices.
            float best = float.MaxValue;
            float minSq = float.MaxValue;
            int winding = 0;
            int currentGroup = ContourGroups.Length > 0 ? ContourGroups[0] : 0;

            for (int c = 0; c < ContourRanges.Length; c++)
            {
                if (ContourGroups[c] != currentGroup)
                {
                    best = math.min(best, FoldGroup(minSq, winding));
                    minSq = float.MaxValue;
                    winding = 0;
                    currentGroup = ContourGroups[c];
                }

                int start = ContourRanges[c].x;
                int count = ContourRanges[c].y;
                for (int i = 0; i < count - 1; i++)
                {
                    float2 a = Points[start + i];
                    float2 b = Points[start + i + 1];
                    float2 ab = b - a;
                    float2 ap = p - a;

                    float t = math.saturate(math.dot(ap, ab) / math.max(math.dot(ab, ab), 1e-12f));
                    float2 d = ap - ab * t;
                    minSq = math.min(minSq, math.dot(d, d));

                    float cross = ab.x * ap.y - ab.y * ap.x;
                    if (a.y <= p.y)
                    {
                        if (b.y > p.y && cross > 0f) winding++;
                    }
                    else
                    {
                        if (b.y <= p.y && cross < 0f) winding--;
                    }
                }
            }
            best = math.min(best, FoldGroup(minSq, winding));

            float sdPixels = best / UnitsPerPixel;
            float v = math.saturate(0.5f - sdPixels / (2f * SpreadPixels));
            Output[index] = (byte)math.round(v * 255f);
        }

        private static float FoldGroup(float minSq, int winding)
        {
            float sd = math.sqrt(minSq);
            return winding != 0 ? -sd : sd;
        }
    }
}
