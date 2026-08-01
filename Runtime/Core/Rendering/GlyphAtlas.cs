using System;
using System.Collections.Generic;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// Where a glyph lives in the atlas, plus how to build its quad:
    /// the quad spans [OriginUnits, OriginUnits + SizeUnits] in glyph space
    /// (relative to the pen position) and samples UvRect on Layer.
    /// </summary>
    public readonly struct GlyphLocation
    {
        public readonly bool HasPixels;
        public readonly Vector2 OriginUnits;
        public readonly Vector2 SizeUnits;
        public readonly Rect UvRect;
        public readonly int Layer;

        internal GlyphLocation(bool hasPixels, Vector2 originUnits, Vector2 sizeUnits, Rect uvRect, int layer)
        {
            HasPixels = hasPixels;
            OriginUnits = originUnits;
            SizeUnits = sizeUnits;
            UvRect = uvRect;
            Layer = layer;
        }
    }

    /// <summary>
    /// Shared glyph SDF cache. Glyphs rasterize at a uniform density
    /// (quantized pixels-per-em), producing snugly-sized rectangular tiles
    /// that are shelf-packed into a Texture2DArray. Uniform density is what
    /// keeps neighboring glyphs' edges registered to each other at joints
    /// (connected scripts overlap their joins by design — resolve the
    /// overlap and there is nothing left to seam). When space runs out, the
    /// least-recently-used layer is recycled wholesale.
    /// </summary>
    public sealed class GlyphAtlas : IDisposable
    {
        private const int TextureSize = 1024;
        private const int LayerCount = 4;
        // Dense enough that magnification stays under ~1.2x: junction
        // details are ~1-2px features and blur visibly beyond that.
        private static readonly int[] PpemBuckets =
            { 24, 28, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256 };

        public Texture2DArray Texture { get; }

        /// <summary>
        /// Largest rasterization bucket NOT exceeding the requested size:
        /// SDFs reconstruct smoothly under magnification, but minification
        /// aliases (phase-dependent edge wobble — the last seam residue).
        /// </summary>
        public static int QuantizePixelsPerEm(float pixelsPerEm)
        {
            int best = PpemBuckets[0];
            foreach (var b in PpemBuckets)
            {
                if (b <= pixelsPerEm) best = b;
                else break;
            }
            return best;
        }

        private readonly struct Key : IEquatable<Key>
        {
            private readonly IntPtr _font;
            private readonly long _id; // glyph id, or a cluster hash (top bit set)
            private readonly int _ppem;
            private readonly int _generation; // variable-font instance

            public Key(FontData font, long id, int ppem)
            {
                _font = font.Font;
                _id = id;
                _ppem = ppem;
                _generation = font.Generation;
            }

            public bool Equals(Key o) => _font == o._font && _id == o._id &&
                _ppem == o._ppem && _generation == o._generation;

            public override int GetHashCode() => HashCode.Combine(_font, _id, _ppem, _generation);
        }

        private sealed class Entry
        {
            public GlyphLocation Location;
            public bool HasSlot;
        }

        private struct Shelf
        {
            public int Y, Height, X;
        }

        private sealed class LayerState
        {
            public readonly List<Shelf> Shelves = new();
            public int YCursor;
            public long LastUse;
        }

        private readonly Dictionary<Key, Entry> _entries = new();
        private readonly LayerState[] _layers = new LayerState[LayerCount];
        private long _useStamp;
        private bool _dirty;

        public GlyphAtlas()
        {
            Texture = new Texture2DArray(TextureSize, TextureSize, LayerCount,
                TextureFormat.R8, mipChain: false, linear: true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "HappyText Glyph Atlas",
            };

            for (int layer = 0; layer < LayerCount; layer++)
            {
                _layers[layer] = new LayerState();
                ClearLayerPixels(layer);
            }
            Texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        /// <summary>
        /// Returns the glyph's atlas location at a density bucket chosen from
        /// <paramref name="pixelsPerEm"/> (typically the label's font size),
        /// rasterizing on first use.
        /// </summary>
        public GlyphLocation GetOrAdd(FontData font, uint glyphId, float pixelsPerEm = 64f)
        {
            int ppem = QuantizePixelsPerEm(pixelsPerEm);
            var key = new Key(font, glyphId, ppem);
            if (_entries.TryGetValue(key, out var hit))
            {
                if (hit.HasSlot)
                    _layers[hit.Location.Layer].LastUse = ++_useStamp;
                return hit.Location;
            }

            float pixelsPerUnit = ppem / (float)font.UnitsPerEm;
            var raster = GlyphRasterizer.Rasterize(font, glyphId, pixelsPerUnit);
            return Commit(key, raster, ppem);
        }

        /// <summary>
        /// Returns the atlas location of a cluster of connected glyphs baked
        /// as ONE merged SDF (joints live in the field interior — seam-proof).
        /// Offsets inside the tile are relative to the cluster's pen start.
        /// </summary>
        public GlyphLocation GetOrAddCluster(FontData font, float pixelsPerEm,
            List<PositionedGlyph> positioned, int start, int count, long hash)
        {
            int ppem = QuantizePixelsPerEm(pixelsPerEm);
            var key = new Key(font, hash, ppem);
            if (_entries.TryGetValue(key, out var hit))
            {
                if (hit.HasSlot)
                    _layers[hit.Location.Layer].LastUse = ++_useStamp;
                return hit.Location;
            }

            s_merged.Clear();
            s_mergedGroups.Clear();
            for (int i = start; i < start + count; i++)
            {
                var g = positioned[i];
                s_scratch.Clear();
                OutlineExtractor.Extract(font, g.GlyphId, s_scratch);
                foreach (var contour in s_scratch.Contours)
                {
                    if (contour.Count < 2) continue;
                    var moved = new List<Vector2>(contour.Count);
                    var offset = new Vector2(g.X, g.Y);
                    foreach (var p in contour)
                        moved.Add(p + offset);
                    s_merged.Add(moved);
                    s_mergedGroups.Add(i - start); // per-glyph signed-distance group
                }
            }

            float pixelsPerUnit = ppem / (float)font.UnitsPerEm;
            var raster = GlyphRasterizer.RasterizeContours(s_merged, s_mergedGroups, pixelsPerUnit);
            return Commit(key, raster, ppem);
        }

        private static readonly GlyphOutline s_scratch = new();
        private static readonly List<List<Vector2>> s_merged = new();
        private static readonly List<int> s_mergedGroups = new();

        private GlyphLocation Commit(Key key, RasterizedGlyph raster, int ppem)
        {
            // Empty content (spaces, control glyphs) is cached without a tile.
            if (raster.IsEmpty)
            {
                var emptyLocation = new GlyphLocation(false, Vector2.zero, Vector2.zero, default, 0);
                _entries[key] = new Entry { Location = emptyLocation };
                return emptyLocation;
            }

            if (!TryAlloc(raster.Width, raster.Height, out int layer, out int x, out int y))
            {
                RecycleOldestLayer();
                if (!TryAlloc(raster.Width, raster.Height, out layer, out x, out y))
                {
                    Debug.LogError($"HappyText: {raster.Width}x{raster.Height}@{ppem}ppem tile does not fit the atlas.");
                    var missing = new GlyphLocation(false, Vector2.zero, Vector2.zero, default, 0);
                    _entries[key] = new Entry { Location = missing };
                    return missing;
                }
            }

            var location = WriteSlot(layer, x, y, raster);
            _layers[layer].LastUse = ++_useStamp;
            _entries[key] = new Entry { Location = location, HasSlot = true };
            return location;
        }

        /// <summary>True when tiles have been written but not yet uploaded.</summary>
        public bool HasPendingUpload => _dirty;

        /// <summary>
        /// Uploads pending tile writes to the GPU. This costs a full texture
        /// upload, so call it once per frame after every rebuild that ran —
        /// not once per label. Frontends should go through their own scheduler
        /// (see HappyText.UGUI.AtlasFlushScheduler).
        /// </summary>
        public void Flush()
        {
            if (!_dirty) return;
            Texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            _dirty = false;
        }

        private bool TryAlloc(int w, int h, out int layer, out int x, out int y)
        {
            for (int li = 0; li < LayerCount; li++)
            {
                var state = _layers[li];
                for (int si = 0; si < state.Shelves.Count; si++)
                {
                    var shelf = state.Shelves[si];
                    // Height guard keeps tall shelves from filling with short tiles.
                    if (h > shelf.Height || shelf.Height > h * 2) continue;
                    if (shelf.X + w > TextureSize) continue;
                    x = shelf.X;
                    y = shelf.Y;
                    layer = li;
                    shelf.X += w;
                    state.Shelves[si] = shelf;
                    return true;
                }

                if (state.YCursor + h <= TextureSize)
                {
                    var shelf = new Shelf { Y = state.YCursor, Height = h, X = w };
                    state.YCursor += h;
                    state.Shelves.Add(shelf);
                    x = 0;
                    y = shelf.Y;
                    layer = li;
                    return true;
                }
            }
            layer = x = y = 0;
            return false;
        }

        private void RecycleOldestLayer()
        {
            int oldest = 0;
            for (int li = 1; li < LayerCount; li++)
                if (_layers[li].LastUse < _layers[oldest].LastUse)
                    oldest = li;

            var stale = new List<Key>();
            foreach (var kv in _entries)
                if (kv.Value.HasSlot && kv.Value.Location.Layer == oldest)
                    stale.Add(kv.Key);
            foreach (var key in stale)
                _entries.Remove(key);

            _layers[oldest].Shelves.Clear();
            _layers[oldest].YCursor = 0;
            ClearLayerPixels(oldest);
            _dirty = true;
        }

        private void ClearLayerPixels(int layer)
        {
            var pixels = Texture.GetPixelData<byte>(0, layer);
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = 0;
        }

        private GlyphLocation WriteSlot(int layer, int x, int y, RasterizedGlyph raster)
        {
            var dst = Texture.GetPixelData<byte>(0, layer);
            for (int row = 0; row < raster.Height; row++)
            {
                int dstStart = (y + row) * TextureSize + x;
                for (int col = 0; col < raster.Width; col++)
                    dst[dstStart + col] = raster.Pixels[row * raster.Width + col];
            }
            _dirty = true;

            var uv = new Rect(
                x / (float)TextureSize, y / (float)TextureSize,
                raster.Width / (float)TextureSize, raster.Height / (float)TextureSize);
            var sizeUnits = new Vector2(
                raster.Width * raster.UnitsPerPixel, raster.Height * raster.UnitsPerPixel);
            return new GlyphLocation(true, raster.OriginUnits, sizeUnits, uv, layer);
        }

        public void Dispose()
        {
            if (Texture != null)
                UnityEngine.Object.DestroyImmediate(Texture);
            _entries.Clear();
        }
    }
}
