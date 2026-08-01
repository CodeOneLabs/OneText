using System.Diagnostics;

namespace HappyText
{
    /// <summary>
    /// Where the time inside a text rebuild actually goes.
    ///
    /// Mesh building, outline extraction, SDF rasterization and the atlas
    /// upload are four different costs with four different fixes, and a single
    /// millisecond figure hides which one is the problem. Off by default: the
    /// counters cost a timestamp per call, which is small but not free.
    /// </summary>
    public static class AtlasDiagnostics
    {
        public static bool Enabled;

        public static long OutlineTicks, OutlineCount;
        public static long RasterizeTicks, RasterizeCount, RasterizedPixels, DispatchCount;
        public static long UploadTicks, UploadCount, UploadedTiles;
        public static long CopyTicks;

        public static long Now => Enabled ? Stopwatch.GetTimestamp() : 0L;

        public static void Add(ref long accumulator, long startedAt)
        {
            if (!Enabled) return;
            accumulator += Stopwatch.GetTimestamp() - startedAt;
        }

        public static void Reset()
        {
            OutlineTicks = OutlineCount = 0;
            RasterizeTicks = RasterizeCount = RasterizedPixels = DispatchCount = 0;
            UploadTicks = UploadCount = UploadedTiles = 0;
            CopyTicks = 0;
        }

        public static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

        public static string Report(int frames)
        {
            double perFrame(long ticks) => frames > 0 ? Ms(ticks) / frames : 0;
            return
                $"outline {Ms(OutlineTicks):F1} ms total ({perFrame(OutlineTicks) * 1000:F0} us/frame, " +
                $"{OutlineCount:n0} glyphs); " +
                $"rasterize {Ms(RasterizeTicks):F1} ms ({perFrame(RasterizeTicks) * 1000:F0} us/frame, " +
                $"{RasterizeCount:n0} tiles, {RasterizedPixels / 1024:n0} kpx, " +
                $"{(RasterizeCount > 0 ? Ms(RasterizeTicks) * 1000 / RasterizeCount : 0):F0} us/tile, " +
                $"{DispatchCount:n0} dispatches of " +
                $"{(DispatchCount > 0 ? RasterizeCount / (double)DispatchCount : 0):F1} tiles); " +
                $"tile copy {Ms(CopyTicks):F1} ms ({perFrame(CopyTicks) * 1000:F0} us/frame); " +
                $"upload {Ms(UploadTicks):F1} ms ({perFrame(UploadTicks) * 1000:F0} us/frame, " +
                $"{UploadCount:n0} uploads, {UploadedTiles:n0} tiles)";
        }
    }
}
