using System.Collections.Generic;

namespace HappyText
{
    /// <summary>Horizontal placement of each line inside the layout box.</summary>
    public enum TextAlignment
    {
        /// <summary>Aligned to the paragraph's own start edge (left for LTR, right for RTL).</summary>
        Start,
        Left,
        Center,
        Right,
        /// <summary>Aligned to the paragraph's own end edge.</summary>
        End,
        /// <summary>Stretched to the full width, except on a paragraph's last line.</summary>
        Justified,
    }

    /// <summary>Vertical placement of the text block inside its box.</summary>
    public enum VerticalAlignment
    {
        Top,
        Middle,
        Bottom,
    }

    /// <summary>Whether lines wrap at the layout width.</summary>
    public enum TextWrap
    {
        /// <summary>Only mandatory breaks (newlines) start a new line.</summary>
        NoWrap,
        Wrap,
    }

    /// <summary>What happens to lines that do not fit the layout height.</summary>
    public enum TextOverflow
    {
        /// <summary>Keep every line; the block may exceed the box.</summary>
        Overflow,
        /// <summary>Drop lines past the bottom of the box.</summary>
        Truncate,
        /// <summary>Drop them, and mark the last visible line with an ellipsis.</summary>
        Ellipsis,
    }

    /// <summary>Everything the layout engine needs besides the text itself.</summary>
    public struct TextLayoutSettings
    {
        /// <summary>Fonts to use, in fallback order.</summary>
        public FontStack Fonts;

        /// <summary>Em size in render units.</summary>
        public float FontSize;

        /// <summary>Layout width; 0 or less means unbounded (no wrapping).</summary>
        public float MaxWidth;

        /// <summary>Layout height; 0 or less means unbounded.</summary>
        public float MaxHeight;

        public TextAlignment Alignment;
        public TextWrap Wrap;
        public TextOverflow Overflow;

        /// <summary>Multiplier on the font's natural line height; 0 means 1.</summary>
        public float LineSpacing;

        /// <summary>
        /// Paragraph direction: 0 = LTR, 1 = RTL,
        /// <see cref="Unicode.BidiAlgorithm.AutoDirection"/> = from content (default).
        /// </summary>
        public byte BaseDirection;

        public static TextLayoutSettings Default(FontStack fonts, float fontSize) =>
            new TextLayoutSettings
            {
                Fonts = fonts,
                FontSize = fontSize,
                LineSpacing = 1f,
                Wrap = TextWrap.Wrap,
                BaseDirection = Unicode.BidiAlgorithm.AutoDirection,
            };
    }

    /// <summary>
    /// A maximal stretch of glyphs sharing one font and one bidi level,
    /// already placed on its line.
    /// </summary>
    public struct TextRun
    {
        public FontData Font;

        /// <summary>Range into <see cref="TextLayoutResult.Glyphs"/>.</summary>
        public int GlyphStart, GlyphCount;

        /// <summary>Source text range, in UTF-16 code units.</summary>
        public int TextStart, TextLength;

        /// <summary>Left edge of the run, in render units from the block's left edge.</summary>
        public float X;

        /// <summary>Baseline, in render units downward from the block's top edge.</summary>
        public float Baseline;

        /// <summary>Advance width in render units.</summary>
        public float Width;

        /// <summary>Resolved bidi embedding level; odd means right-to-left.</summary>
        public byte Level;

        public bool IsRightToLeft => (Level & 1) != 0;
    }

    /// <summary>One laid-out line: a range of runs in visual (left-to-right) order.</summary>
    public struct TextLine
    {
        /// <summary>Range into <see cref="TextLayoutResult.Runs"/>, visually ordered.</summary>
        public int RunStart, RunCount;

        /// <summary>Source text range, in UTF-16 code units.</summary>
        public int TextStart, TextLength;

        /// <summary>Width excluding trailing whitespace, in render units.</summary>
        public float Width;

        /// <summary>Baseline, in render units downward from the block's top edge.</summary>
        public float Baseline;

        /// <summary>Line box metrics in render units (ascent above the baseline).</summary>
        public float Ascent, Descent, Height;

        /// <summary>Embedding level of the paragraph this line belongs to.</summary>
        public byte ParagraphLevel;

        /// <summary>True if this is the last line of its paragraph (justification skips it).</summary>
        public bool IsParagraphEnd;

        public bool IsRightToLeft => (ParagraphLevel & 1) != 0;
    }

    /// <summary>
    /// The output of <see cref="TextLayoutEngine"/>: positioned glyphs grouped
    /// into runs and lines. Frontends turn this into meshes; the core never
    /// touches a UI framework.
    /// </summary>
    public sealed class TextLayoutResult
    {
        /// <summary>Shaped glyphs, in run order. Metrics are in font design units.</summary>
        public readonly List<ShapedGlyph> Glyphs = new List<ShapedGlyph>();

        public readonly List<TextRun> Runs = new List<TextRun>();

        public readonly List<TextLine> Lines = new List<TextLine>();

        /// <summary>Width of the widest line, in render units.</summary>
        public float Width;

        /// <summary>Total height of all laid-out lines, in render units.</summary>
        public float Height;

        /// <summary>Em size this result was laid out at, in render units.</summary>
        public float FontSize;

        /// <summary>True if <see cref="TextOverflow"/> dropped any line.</summary>
        public bool Truncated;

        public void Clear()
        {
            Glyphs.Clear();
            Runs.Clear();
            Lines.Clear();
            Width = 0f;
            Height = 0f;
            FontSize = 0f;
            Truncated = false;
        }
    }
}
