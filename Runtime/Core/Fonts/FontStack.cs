using System;
using System.Collections.Generic;

namespace HappyText
{
    /// <summary>
    /// An ordered list of fonts: the first one that has a glyph for a
    /// character wins. Fallback is configured once, here, instead of being
    /// chained per font asset — the pain point this project set out to remove.
    /// </summary>
    public sealed class FontStack : IDisposable
    {
        private readonly List<FontData> _fonts = new List<FontData>();
        private readonly Dictionary<int, int> _coverage = new Dictionary<int, int>();
        private readonly bool _ownsFonts;

        /// <param name="ownsFonts">
        /// When true the stack disposes its fonts; pass false for fonts whose
        /// lifetime is owned elsewhere.
        /// </param>
        public FontStack(bool ownsFonts = false)
        {
            _ownsFonts = ownsFonts;
        }

        public IReadOnlyList<FontData> Fonts => _fonts;

        /// <summary>The font used for characters no font in the stack covers.</summary>
        public FontData Primary => _fonts.Count > 0 ? _fonts[0] : null;

        public int Count => _fonts.Count;

        public void Add(FontData font)
        {
            if (font == null || !font.IsValid) return;
            _fonts.Add(font);
            _coverage.Clear();
        }

        public void Clear()
        {
            if (_ownsFonts)
                foreach (var font in _fonts) font.Dispose();
            _fonts.Clear();
            _coverage.Clear();
        }

        /// <summary>
        /// The first font covering <paramref name="codepoint"/>, or
        /// <see cref="Primary"/> when none does (so the caller still gets
        /// notdef boxes rather than nothing).
        /// </summary>
        public FontData Resolve(int codepoint)
        {
            if (_fonts.Count <= 1) return Primary;
            if (!_coverage.TryGetValue(codepoint, out int index))
            {
                index = 0;
                for (int i = 0; i < _fonts.Count; i++)
                {
                    if (_fonts[i].HasGlyph(codepoint)) { index = i; break; }
                }
                _coverage[codepoint] = index;
            }
            return _fonts[index];
        }

        /// <summary>Convenience: a stack holding a single font.</summary>
        public static FontStack Single(FontData font)
        {
            var stack = new FontStack();
            stack.Add(font);
            return stack;
        }

        public void Dispose()
        {
            Clear();
            GC.SuppressFinalize(this);
        }
    }
}
