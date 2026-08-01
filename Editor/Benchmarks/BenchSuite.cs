using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace HappyText.Benchmarks
{
    /// <summary>
    /// Runs the compound scenarios and writes one report.
    ///
    /// The HappyText side lives here, in the package. The TextMeshPro side
    /// implements <see cref="ITextSubject"/> in the dev project and calls the
    /// same scenarios, so the package never depends on TMP — and both systems
    /// still run the identical scene, strings and frame loop.
    ///
    /// Run: Unity -batchmode -quit -projectPath &lt;dev&gt; -executeMethod
    ///      HappyText.Benchmarks.BenchSuite.RunAll -happyOut &lt;dir&gt;
    /// </summary>
    public static class BenchSuite
    {
        public static void RunAll()
        {
            string outDir = GetArg("-happyOut") ??
                Path.Combine(Path.GetTempPath(), "happytext-bench");
            var runs = new List<BenchRun>();
            runs.AddRange(Run(() => Subjects()));
            BenchReport.Write(outDir, "HappyText compound benchmarks", runs);
        }

        /// <summary>
        /// Runs the churn scenario with the cost breakdown on, which is the only
        /// way to tell "the mesh path is slow" from "we are paying to bake
        /// glyphs nobody has seen yet" — different numbers, different fixes.
        /// </summary>
        public static void Breakdown()
        {
            const int frames = 2000;
            AtlasDiagnostics.Reset();
            AtlasDiagnostics.Enabled = true;
            var previousFilter = UnityEngine.Debug.unityLogger.filterLogType;
            UnityEngine.Debug.unityLogger.filterLogType = LogType.Assert;

            BenchRun run;
            try
            {
                run = BenchScenarios.ChatStream(new HappyTextSubject(
                    new GlyphAtlasSettings { TextureSize = 1024, LayerCount = 4 }, prewarm: true), frames);
            }
            finally
            {
                UnityEngine.Debug.unityLogger.filterLogType = previousFilter;
                AtlasDiagnostics.Enabled = false;
            }

            double totalMs = 0;
            foreach (var sample in run.Samples) totalMs += sample.Milliseconds;
            double glyphMs = AtlasDiagnostics.Ms(AtlasDiagnostics.OutlineTicks +
                AtlasDiagnostics.RasterizeTicks + AtlasDiagnostics.CopyTicks);
            double layoutMs = AtlasDiagnostics.Ms(AtlasDiagnostics.LayoutTicks);
            double rebuildMs = AtlasDiagnostics.Ms(AtlasDiagnostics.RebuildTicks);
            double uploadMs = AtlasDiagnostics.Ms(AtlasDiagnostics.UploadTicks);

            Debug.Log($"[breakdown] C2 over {frames} frames: {totalMs:F0} ms total " +
                $"({totalMs / frames * 1000:F0} us/frame, median {run.Median * 1000:F0} us, " +
                $"p99 {run.P99 * 1000:F0} us)\n" +
                $"[breakdown] {AtlasDiagnostics.Report(frames)}\n" +
                $"[breakdown] inside the rebuild ({rebuildMs:F0} ms): layout+shape {layoutMs:F0} ms, " +
                $"glyph baking {glyphMs:F0} ms, mesh {rebuildMs - layoutMs - glyphMs:F0} ms; " +
                $"outside it: upload {uploadMs:F0} ms, " +
                $"canvas and scene {totalMs - rebuildMs - uploadMs:F0} ms of {totalMs:F0} ms");
        }

        /// <summary>
        /// The same breakdown for the scenario that allocates most: 200 labels
        /// rebuilding every frame, where any per-label cost is multiplied.
        /// </summary>
        public static void BreakdownWorldSpace()
        {
            const int frames = 600;
            AtlasDiagnostics.Reset();
            AtlasDiagnostics.Enabled = true;
            var previousFilter = UnityEngine.Debug.unityLogger.filterLogType;
            UnityEngine.Debug.unityLogger.filterLogType = LogType.Assert;

            BenchRun run;
            try
            {
                run = BenchScenarios.WorldSpaceLabels(new HappyTextSubject(
                    new GlyphAtlasSettings { TextureSize = 1024, LayerCount = 4 }, prewarm: true), frames);
            }
            finally
            {
                UnityEngine.Debug.unityLogger.filterLogType = previousFilter;
                AtlasDiagnostics.Enabled = false;
            }

            Debug.Log($"[breakdown] C3 over {frames} frames: median {run.Median * 1000:F0} us, " +
                $"p99 {run.P99 * 1000:F0} us\n[breakdown] {AtlasDiagnostics.Report(frames)}");
        }

        /// <summary>
        /// Times the same glyphs rasterized inline and through the job
        /// scheduler, so the fixed cost of scheduling can be separated from the
        /// distance-field work itself.
        /// </summary>
        public static void RasterizeModes()
        {
            string path = BenchFonts.CjkPath;
            if (path == null)
            {
                Debug.Log("[raster] no system CJK font on this machine");
                return;
            }

            using var font = FontData.Load(System.IO.File.ReadAllBytes(path));
            var glyphs = new List<uint>();
            using (var shaper = new Shaper())
            {
                var shaped = new List<ShapedGlyph>();
                for (int cp = 0xAC00; cp < 0xAC00 + 400; cp++)
                {
                    shaped.Clear();
                    shaper.Shape(font, char.ConvertFromUtf32(cp), shaped);
                    foreach (var glyph in shaped) glyphs.Add(glyph.GlyphId);
                }
            }

            // Burst compiles asynchronously in the editor: the first hundreds of
            // calls run the managed fallback and are worthless as measurements.
            // Warm every code path before timing anything, then alternate the
            // modes so any remaining drift hits both equally.
            foreach (int warmPpem in new[] { 24, 48 })
            {
                foreach (bool cull in new[] { true, false })
                {
                    GlyphRasterizer.Cull = cull;
                    foreach (uint gid in glyphs)
                        GlyphRasterizer.Rasterize(font, gid, warmPpem / (float)font.UnitsPerEm);
                }
            }

            foreach (int ppem in new[] { 18, 24, 36, 48, 64 })
            {
                float pixelsPerUnit = ppem / (float)font.UnitsPerEm;
                double scheduled = 0, inline = 0;
                long pixels = 0;
                const int passes = 2;
                for (int pass = 0; pass < passes; pass++)
                {
                    scheduled += Time(() =>
                    {
                        GlyphRasterizer.Cull = true;
                        foreach (uint gid in glyphs) GlyphRasterizer.Rasterize(font, gid, pixelsPerUnit);
                    });
                    inline += Time(() =>
                    {
                        GlyphRasterizer.Cull = false;
                        long total = 0;
                        foreach (uint gid in glyphs)
                        {
                            var raster = GlyphRasterizer.Rasterize(font, gid, pixelsPerUnit);
                            total += raster.Width * raster.Height;
                        }
                        pixels = total;
                    });
                }

                Debug.Log($"[raster] {ppem}ppem ({pixels / glyphs.Count} px avg): " +
                    $"culled {scheduled * 1000 / (passes * glyphs.Count):F0} us/glyph, " +
                    $"naive {inline * 1000 / (passes * glyphs.Count):F0} us/glyph " +
                    $"({inline / System.Math.Max(scheduled, 1e-6):F1}x)");
            }
            GlyphRasterizer.Cull = true;
        }

        private static double Time(Action action)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            action();
            watch.Stop();
            return watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>The HappyText variants under test: two budgets, prewarm on and off.</summary>
        public static IEnumerable<Func<ITextSubject>> Subjects()
        {
            yield return () => new HappyTextSubject(
                new GlyphAtlasSettings { TextureSize = 1024, LayerCount = 4 });
            yield return () => new HappyTextSubject(
                new GlyphAtlasSettings { TextureSize = 1024, LayerCount = 4 }, prewarm: true);
            yield return () => new HappyTextSubject(
                new GlyphAtlasSettings { TextureSize = 2048, LayerCount = 4 }, prewarm: true);
        }

        /// <summary>
        /// Every scenario for every subject. Subjects are built fresh per run so
        /// one scenario cannot warm the atlas for the next.
        /// </summary>
        public static List<BenchRun> Run(Func<IEnumerable<Func<ITextSubject>>> subjects, int repeats = 3)
        {
            var runs = new List<BenchRun>();
            // A text system that logs once per missing glyph writes millions of
            // lines over a few thousand frames — enough to sink the run, and
            // enough to distort what is being timed.
            var previousFilter = UnityEngine.Debug.unityLogger.filterLogType;
            UnityEngine.Debug.unityLogger.filterLogType = LogType.Assert;
            try
            {
                foreach (var make in subjects())
                {
                    runs.Add(Repeat(repeats, () => BenchScenarios.ChatStream(make())));
                    runs.Add(Repeat(repeats, () => BenchScenarios.GlobalUi(make())));
                    runs.Add(Repeat(repeats, () => BenchScenarios.WorldSpaceLabels(make())));
                }
            }
            finally
            {
                UnityEngine.Debug.unityLogger.filterLogType = previousFilter;
            }
            return runs;
        }

        /// <summary>
        /// Runs a scenario several times and keeps the middle one by p99. A
        /// single repetition catches whatever the machine happened to be doing
        /// — an editor GC pause showed up as one 76 ms frame in an otherwise
        /// 0.6 ms run — and a mean would carry that noise into the headline.
        /// </summary>
        private static BenchRun Repeat(int times, Func<BenchRun> once)
        {
            var results = new List<BenchRun>();
            for (int i = 0; i < Math.Max(1, times); i++) results.Add(once());
            results.Sort((a, b) => a.P99.CompareTo(b.P99));
            var chosen = results[results.Count / 2];
            chosen.Notes = $"{chosen.Notes} (median of {results.Count} runs by p99)";
            return chosen;
        }

        private static string GetArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
