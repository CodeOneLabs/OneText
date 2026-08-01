using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using HappyText.UGUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace HappyText.Tests
{
    /// <summary>
    /// Throughput budgets for the hot paths, plus the sharing guarantees that
    /// make many labels cheap. The thresholds are deliberately loose — they are
    /// there to catch an order-of-magnitude regression in CI, not to measure a
    /// machine. Every test logs its real number so trends are visible in the
    /// run output.
    /// </summary>
    public class PerformanceTests
    {
        private const string LatinFontPath = "Packages/com.happytext.core/Tests/Fonts/NotoSans.ttf";
        private const string ArabicFontPath = "Packages/com.happytext.core/Tests/Fonts/NotoSansArabic.ttf";

        private static FontData LoadFont(string packagePath) =>
            FontData.Load(File.ReadAllBytes(Path.GetFullPath(packagePath)));

        private static string Paragraph(int repeats)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < repeats; i++)
                builder.Append("The quick brown fox jumps over the lazy dog. ");
            return builder.ToString();
        }

        private static double Measure(int iterations, System.Action action)
        {
            action(); // warm up JIT, caches and native handles
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++) action();
            watch.Stop();
            return watch.Elapsed.TotalMilliseconds / iterations;
        }

        [Test]
        public void Layout_Throughput()
        {
            using var font = LoadFont(LatinFontPath);
            using var fonts = FontStack.Single(font);
            using var engine = new TextLayoutEngine();

            string text = Paragraph(100); // ~4.5k characters
            var settings = TextLayoutSettings.Default(fonts, 24f);
            settings.MaxWidth = 800f;
            var result = new TextLayoutResult();

            double ms = Measure(10, () => engine.Layout(text, settings, result));
            Debug.Log($"[perf] layout: {text.Length} chars in {ms:F2} ms " +
                      $"({text.Length / ms:F0} chars/ms, {result.Lines.Count} lines)");

            Assert.Less(ms, 250.0, "full-paragraph layout regressed by an order of magnitude");
        }

        [Test]
        public void Shaping_Throughput()
        {
            using var latin = LoadFont(LatinFontPath);
            using var arabic = LoadFont(ArabicFontPath);
            using var shaper = new Shaper();
            var glyphs = new List<ShapedGlyph>();

            string latinText = Paragraph(20);
            var arabicBuilder = new StringBuilder();
            for (int i = 0; i < 60; i++) arabicBuilder.Append("السلام عليكم ورحمة الله وبركاته ");
            string arabicText = arabicBuilder.ToString();

            double latinMs = Measure(20, () =>
            {
                glyphs.Clear();
                shaper.Shape(latin, latinText, glyphs);
            });
            double arabicMs = Measure(20, () =>
            {
                glyphs.Clear();
                shaper.Shape(arabic, arabicText, 0, arabicText.Length,
                    Shaper.Direction.RightToLeft, glyphs);
            });

            Debug.Log($"[perf] shaping latin: {latinText.Length / latinMs:F0} chars/ms, " +
                      $"arabic: {arabicText.Length / arabicMs:F0} chars/ms");

            Assert.Less(latinMs, 100.0);
            Assert.Less(arabicMs, 100.0);
        }

        [Test]
        public void Atlas_Cached_Lookup_Is_Far_Cheaper_Than_Rasterizing()
        {
            using var font = LoadFont(LatinFontPath);
            using var shaper = new Shaper();
            using var atlas = new GlyphAtlas();

            var glyphs = new List<ShapedGlyph>();
            shaper.Shape(font, "The quick brown fox jumps over the lazy dog 0123456789", glyphs);

            var watch = Stopwatch.StartNew();
            foreach (var glyph in glyphs) atlas.GetOrAdd(font, glyph.GlyphId, 48f);
            atlas.Flush();
            double coldMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            for (int i = 0; i < 100; i++)
                foreach (var glyph in glyphs) atlas.GetOrAdd(font, glyph.GlyphId, 48f);
            double warmMs = watch.Elapsed.TotalMilliseconds / 100.0;

            Debug.Log($"[perf] atlas: {glyphs.Count} glyphs rasterized in {coldMs:F2} ms, " +
                      $"cached lookup {warmMs:F3} ms ({coldMs / System.Math.Max(warmMs, 1e-4):F0}x)");

            Assert.Less(warmMs, coldMs, "a cache hit must beat rasterizing");
            Assert.Less(coldMs, 3000.0, "cold rasterization regressed badly");
        }

        [Test]
        public void Cluster_Granularity_Diagnostic()
        {
            // How much of a line ends up merged into one atlas tile decides how
            // well the cache survives changing text: a tile that covers a whole
            // word has to be re-rasterized whenever any letter in it changes.
            using var latin = LoadFont(LatinFontPath);
            using var arabic = LoadFont(ArabicFontPath);
            using var shaper = new Shaper();

            // Latin letters stand apart, so they must stay one tile each — that
            // is what lets the cache survive an edit. Arabic letters join, so
            // they must still merge or the joint seams.
            int latinLargest = Tiles(shaper, latin, "The quick brown fox", Shaper.Direction.LeftToRight);
            int arabicLargest = Tiles(shaper, arabic, "ورحمة الله", Shaper.Direction.RightToLeft);

            Assert.AreEqual(1, latinLargest, "separate letters must not share a tile");
            Assert.Greater(arabicLargest, 1, "joined letters must share a tile");
        }

        private static int Tiles(Shaper shaper, FontData font, string text, Shaper.Direction direction)
        {
            var glyphs = new List<ShapedGlyph>();
            shaper.Shape(font, text, 0, text.Length, direction, glyphs);
            var clusters = new List<GlyphClusters.Cluster>();
            var positioned = new List<PositionedGlyph>();

            int largest = 0;
            foreach (float size in new[] { 16f, 24f, 48f, 96f })
            {
                int ppem = GlyphAtlas.QuantizePixelsPerEm(size);
                float unitsPerTilePixel = font.UnitsPerEm / (float)ppem;
                GlyphClusters.Split(font, glyphs, clusters, positioned,
                    1000f * unitsPerTilePixel, GlyphClusters.DefaultMergeGapUnits(font));

                int biggest = 0;
                foreach (var cluster in clusters) biggest = System.Math.Max(biggest, cluster.Count);
                largest = System.Math.Max(largest, biggest);
                Debug.Log($"[perf] clusters '{text}' at {size}px: {clusters.Count} tiles for " +
                          $"{glyphs.Count} glyphs (largest tile holds {biggest})");
            }
            return largest;
        }

        [Test]
        public void Many_Labels_Share_One_Atlas_And_One_Material()
        {
            var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            var labels = new List<HappyTextLabel>();
            byte[] fontBytes = File.ReadAllBytes(Path.GetFullPath(LatinFontPath));

            try
            {
                for (int i = 0; i < 8; i++)
                {
                    var go = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer));
                    go.transform.SetParent(canvasGo.transform, false);
                    go.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, 60f);
                    var label = go.AddComponent<HappyTextLabel>();
                    label.SetFont(fontBytes);
                    label.FontSize = 28f;
                    label.Text = $"shared atlas {i}";
                    label.EnsureLayout();
                    labels.Add(label);
                }

                var material = labels[0].material;
                foreach (var label in labels)
                {
                    Assert.AreSame(material, label.material,
                        "labels must share one material or uGUI cannot batch them");
                }
                Assert.AreSame(SharedGlyphAtlas.Material, material);
                Assert.AreSame(SharedGlyphAtlas.Atlas.Texture, material.GetTexture("_GlyphTex"),
                    "the shared material must sample the shared atlas");
            }
            finally
            {
                Object.DestroyImmediate(canvasGo);
            }
        }

        [Test]
        public void Mesh_Rebuild_Cost_For_A_Screenful_Of_Labels()
        {
            var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas));
            byte[] fontBytes = File.ReadAllBytes(Path.GetFullPath(LatinFontPath));
            var labels = new List<HappyTextLabel>();
            const int count = 50;

            try
            {
                for (int i = 0; i < count; i++)
                {
                    var go = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer));
                    go.transform.SetParent(canvasGo.transform, false);
                    go.GetComponent<RectTransform>().sizeDelta = new Vector2(400f, 40f);
                    var label = go.AddComponent<HappyTextLabel>();
                    label.SetFont(fontBytes);
                    label.FontSize = 24f;
                    label.Text = "Status line " + i;
                    labels.Add(label);
                }

                var populate = typeof(Graphic).GetMethod("OnPopulateMesh",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                    null, new[] { typeof(VertexHelper) }, null);
                var helper = new VertexHelper();

                // First pass rasterizes; steady state is what a running game pays.
                foreach (var label in labels) populate.Invoke(label, new object[] { helper });

                var watch = Stopwatch.StartNew();
                foreach (var label in labels)
                {
                    helper.Clear();
                    populate.Invoke(label, new object[] { helper });
                }
                double ms = watch.Elapsed.TotalMilliseconds;

                Debug.Log($"[perf] mesh rebuild: {count} labels in {ms:F2} ms ({ms / count:F3} ms each)");
                Assert.Less(ms / count, 5.0, "per-label mesh rebuild regressed");
            }
            finally
            {
                Object.DestroyImmediate(canvasGo);
            }
        }
    }
}
