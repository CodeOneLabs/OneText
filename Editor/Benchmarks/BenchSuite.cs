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
