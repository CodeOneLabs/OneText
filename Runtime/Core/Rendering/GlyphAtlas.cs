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
    /// Shared glyph SDF cache: a Texture2DArray of fixed-size tiles with
    /// on-demand rasterization and LRU eviction when full.
    ///
    /// M2 scope: single tile size, synchronous rasterization, whole-texture
    /// Apply on flush. Adaptive tile sizes and partial uploads come later.
    /// </summary>
    public sealed class GlyphAtlas : IDisposable
    {
        public const int TileSize = 64;
        private const int TextureSize = 1024;
        private const int LayerCount = 2;
        private const int TilesPerRow = TextureSize / TileSize;
        private const int Capacity = TilesPerRow * TilesPerRow * LayerCount;

        public Texture2DArray Texture { get; }

        private sealed class Entry
        {
            public GlyphLocation Location;
            public int SlotIndex;
            public LinkedListNode<(IntPtr font, uint glyphId)> LruNode;
        }

        private readonly Dictionary<(IntPtr font, uint glyphId), Entry> _entries = new();
        private readonly LinkedList<(IntPtr font, uint glyphId)> _lru = new();
        private int _nextFreeSlot;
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

            // Texture memory starts undefined; clear every layer to
            // "fully outside" so unused tiles never render as solid ink.
            for (int layer = 0; layer < LayerCount; layer++)
            {
                var pixels = Texture.GetPixelData<byte>(0, layer);
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i] = 0;
            }
            Texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        public GlyphLocation GetOrAdd(FontData font, uint glyphId)
        {
            var key = (font.Font, glyphId);
            if (_entries.TryGetValue(key, out var hit))
            {
                if (hit.LruNode != null)
                {
                    _lru.Remove(hit.LruNode);
                    _lru.AddFirst(hit.LruNode);
                }
                return hit.Location;
            }

            var raster = GlyphRasterizer.Rasterize(font, glyphId, TileSize);

            // Empty glyphs (spaces, control glyphs) are cached without
            // consuming a tile and never enter the LRU list.
            if (raster.IsEmpty)
            {
                var emptyLocation = new GlyphLocation(false, Vector2.zero, Vector2.zero, default, 0);
                _entries[key] = new Entry { Location = emptyLocation, SlotIndex = -1 };
                return emptyLocation;
            }

            int slot;
            if (_nextFreeSlot < Capacity)
            {
                slot = _nextFreeSlot++;
            }
            else
            {
                var evictKey = _lru.Last.Value;
                var evicted = _entries[evictKey];
                slot = evicted.SlotIndex;
                _entries.Remove(evictKey);
                _lru.RemoveLast();
            }

            var location = WriteSlot(slot, raster);

            var entry = new Entry
            {
                Location = location,
                SlotIndex = slot,
                LruNode = new LinkedListNode<(IntPtr, uint)>(key),
            };
            _lru.AddFirst(entry.LruNode);
            _entries[key] = entry;
            return location;
        }

        /// <summary>Upload pending tile writes to the GPU. Call once per rebuild.</summary>
        public void Flush()
        {
            if (!_dirty) return;
            Texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            _dirty = false;
        }

        private GlyphLocation WriteSlot(int slot, RasterizedGlyph raster)
        {
            int layer = slot / (TilesPerRow * TilesPerRow);
            int inLayer = slot % (TilesPerRow * TilesPerRow);
            int tileX = (inLayer % TilesPerRow) * TileSize;
            int tileY = (inLayer / TilesPerRow) * TileSize;

            if (raster.IsEmpty)
                return new GlyphLocation(false, Vector2.zero, Vector2.zero, default, layer);

            var dst = Texture.GetPixelData<byte>(0, layer);
            for (int row = 0; row < TileSize; row++)
            {
                int dstStart = (tileY + row) * TextureSize + tileX;
                for (int col = 0; col < TileSize; col++)
                    dst[dstStart + col] = raster.Pixels[row * TileSize + col];
            }
            _dirty = true;

            var uv = new Rect(
                tileX / (float)TextureSize, tileY / (float)TextureSize,
                TileSize / (float)TextureSize, TileSize / (float)TextureSize);
            var sizeUnits = new Vector2(
                TileSize * raster.UnitsPerPixel, TileSize * raster.UnitsPerPixel);
            return new GlyphLocation(true, raster.OriginUnits, sizeUnits, uv, layer);
        }

        public void Dispose()
        {
            if (Texture != null)
                UnityEngine.Object.DestroyImmediate(Texture);
            _entries.Clear();
            _lru.Clear();
        }
    }
}
