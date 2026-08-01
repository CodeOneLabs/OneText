using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace HappyText.Tests
{
    public class SdfTests
    {
        private const string ArabicFontPath = "Packages/com.happytext.core/Tests/Fonts/NotoSansArabic.ttf";
        private const string LatinFontPath = "Packages/com.happytext.core/Tests/Fonts/NotoSans.ttf";

        private static FontData LoadFont(string packagePath) =>
            FontData.Load(File.ReadAllBytes(Path.GetFullPath(packagePath)));

        private static uint FirstGlyph(FontData font, string text)
        {
            using var shaper = new Shaper();
            var glyphs = new List<ShapedGlyph>();
            shaper.Shape(font, text, glyphs);
            return glyphs[0].GlyphId;
        }

        [Test]
        public void Rasterizer_ProducesFullDistanceRange()
        {
            using var font = LoadFont(ArabicFontPath);
            var raster = GlyphRasterizer.Rasterize(font, FirstGlyph(font, "ب"), GlyphAtlas.TileSize);

            Assert.IsFalse(raster.IsEmpty);
            Assert.AreEqual(GlyphAtlas.TileSize * GlyphAtlas.TileSize, raster.Pixels.Length);
            // A healthy SDF must reach well inside (bright) and well outside (dark).
            Assert.GreaterOrEqual(raster.Pixels.Max(), 200, "no deep-inside texels — sign/winding broken?");
            Assert.LessOrEqual(raster.Pixels.Min(), 55, "no outside texels — bbox mapping broken?");
        }

        [Test]
        public void Rasterizer_EmptyGlyph_ReportsEmpty()
        {
            using var font = LoadFont(LatinFontPath);
            var raster = GlyphRasterizer.Rasterize(font, FirstGlyph(font, " "), GlyphAtlas.TileSize);
            Assert.IsTrue(raster.IsEmpty);
        }

        [Test]
        public void Atlas_CachesGlyphs_AndReportsLocations()
        {
            using var font = LoadFont(LatinFontPath);
            using var atlas = new GlyphAtlas();
            uint gid = FirstGlyph(font, "A");

            var first = atlas.GetOrAdd(font, gid);
            var second = atlas.GetOrAdd(font, gid);

            Assert.IsTrue(first.HasPixels);
            Assert.AreEqual(first.UvRect, second.UvRect, "cache miss on identical glyph");
            Assert.AreEqual(first.Layer, second.Layer);
            Assert.Greater(first.SizeUnits.x, 0f);
        }

        [Test]
        public void Atlas_DistinctGlyphs_GetDistinctSlots()
        {
            using var font = LoadFont(LatinFontPath);
            using var atlas = new GlyphAtlas();

            var a = atlas.GetOrAdd(font, FirstGlyph(font, "A"));
            var b = atlas.GetOrAdd(font, FirstGlyph(font, "B"));
            Assert.AreNotEqual(a.UvRect.position, b.UvRect.position);
        }
    }
}
