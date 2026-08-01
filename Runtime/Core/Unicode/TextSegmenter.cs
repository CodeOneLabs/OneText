using System.Collections.Generic;

namespace HappyText.Unicode
{
    /// <summary>
    /// UAX #29 text segmentation: extended grapheme cluster boundaries (GB1-GB999,
    /// including the Indic conjunct rule GB9c) and word boundaries (WB1-WB999).
    /// Grapheme clusters are what "one character" means for caret movement,
    /// selection and backspace; word boundaries drive double-click selection and
    /// word-granularity operations.
    /// Validated against the complete GraphemeBreakTest.txt / WordBreakTest.txt.
    /// </summary>
    public static class TextSegmenter
    {
        [System.ThreadStatic] private static List<int> t_cps;
        [System.ThreadStatic] private static List<int> t_offsets;

        /// <summary>
        /// Fills <paramref name="boundaries"/> with every UTF-16 offset at which
        /// an extended grapheme cluster starts, plus <c>text.Length</c>.
        /// </summary>
        public static void GraphemeBoundaries(string text, List<int> boundaries)
        {
            boundaries.Clear();
            int n = text?.Length ?? 0;
            boundaries.Add(0);                 // GB1
            if (n == 0) return;

            Decode(text, out var cps, out var offsets);
            int m = cps.Count;
            for (int k = 1; k < m; k++)
                if (GraphemeBreaks(cps, k)) boundaries.Add(offsets[k]);
            boundaries.Add(n);                 // GB2
        }

        /// <summary>
        /// Fills <paramref name="boundaries"/> with every UTF-16 offset at which
        /// a word boundary falls, including 0 and <c>text.Length</c>.
        /// </summary>
        public static void WordBoundaries(string text, List<int> boundaries)
        {
            boundaries.Clear();
            int n = text?.Length ?? 0;
            boundaries.Add(0);                 // WB1
            if (n == 0) return;

            Decode(text, out var cps, out var offsets);
            int m = cps.Count;
            for (int k = 1; k < m; k++)
                if (WordBreaks(cps, k)) boundaries.Add(offsets[k]);
            boundaries.Add(n);                 // WB2
        }

        /// <summary>Number of extended grapheme clusters in the text.</summary>
        public static int CountGraphemes(string text)
        {
            var list = new List<int>();
            GraphemeBoundaries(text, list);
            return System.Math.Max(0, list.Count - 1);
        }

        private static void Decode(string text, out List<int> cps, out List<int> offsets)
        {
            cps = t_cps ??= new List<int>();
            offsets = t_offsets ??= new List<int>();
            cps.Clear();
            offsets.Clear();
            for (int i = 0; i < text.Length;)
            {
                cps.Add(char.ConvertToUtf32(text, i));
                offsets.Add(i);
                i += char.IsHighSurrogate(text[i]) ? 2 : 1;
            }
        }

        // ---------------------------------------------------------------- graphemes

        private static bool GraphemeBreaks(List<int> cps, int k)
        {
            var b = BreakData.GetGraphemeClass(cps[k - 1]);
            var a = BreakData.GetGraphemeClass(cps[k]);

            // GB3, GB4, GB5
            if (b == GraphemeBreakClass.CR && a == GraphemeBreakClass.LF) return false;
            if (b == GraphemeBreakClass.Control || b == GraphemeBreakClass.CR ||
                b == GraphemeBreakClass.LF) return true;
            if (a == GraphemeBreakClass.Control || a == GraphemeBreakClass.CR ||
                a == GraphemeBreakClass.LF) return true;

            // GB6, GB7, GB8: Hangul syllables
            if (b == GraphemeBreakClass.L &&
                (a == GraphemeBreakClass.L || a == GraphemeBreakClass.V ||
                 a == GraphemeBreakClass.LV || a == GraphemeBreakClass.LVT)) return false;
            if ((b == GraphemeBreakClass.LV || b == GraphemeBreakClass.V) &&
                (a == GraphemeBreakClass.V || a == GraphemeBreakClass.T)) return false;
            if ((b == GraphemeBreakClass.LVT || b == GraphemeBreakClass.T) &&
                a == GraphemeBreakClass.T) return false;

            // GB9, GB9a, GB9b
            if (a == GraphemeBreakClass.Extend || a == GraphemeBreakClass.ZWJ) return false;
            if (a == GraphemeBreakClass.SpacingMark) return false;
            if (b == GraphemeBreakClass.Prepend) return false;

            // GB9c: Consonant [Extend Linker]* Linker [Extend Linker]* × Consonant
            if (BreakData.GetIncb(cps[k]) == IncbClass.Consonant && HasIncbLinkerRun(cps, k))
                return false;

            // GB11: pictographic Extend* ZWJ × pictographic
            if (b == GraphemeBreakClass.ZWJ && IsPictographic(cps[k]))
            {
                int j = k - 2;
                while (j >= 0 && BreakData.GetGraphemeClass(cps[j]) == GraphemeBreakClass.Extend) j--;
                if (j >= 0 && IsPictographic(cps[j])) return false;
            }

            // GB12, GB13: regional indicator pairs
            if (b == GraphemeBreakClass.RegionalIndicator && a == GraphemeBreakClass.RegionalIndicator)
            {
                int count = 0;
                for (int j = k - 1;
                     j >= 0 && BreakData.GetGraphemeClass(cps[j]) == GraphemeBreakClass.RegionalIndicator;
                     j--) count++;
                if ((count & 1) != 0) return false;
            }

            return true; // GB999
        }

        /// <summary>
        /// GB9c left context: a Consonant followed only by InCB Extend/Linker
        /// characters, at least one of which is a Linker.
        /// </summary>
        private static bool HasIncbLinkerRun(List<int> cps, int k)
        {
            bool sawLinker = false;
            for (int j = k - 1; j >= 0; j--)
            {
                var incb = BreakData.GetIncb(cps[j]);
                if (incb == IncbClass.Linker) { sawLinker = true; continue; }
                if (incb == IncbClass.Extend) continue;
                return incb == IncbClass.Consonant && sawLinker;
            }
            return false;
        }

        private static bool IsPictographic(int cp) =>
            (BreakData.GetFlags(cp) & CharFlags.Pictographic) != 0;

        // -------------------------------------------------------------------- words

        private static bool WordBreaks(List<int> cps, int k)
        {
            var rawBefore = BreakData.GetWordClass(cps[k - 1]);
            var rawAfter = BreakData.GetWordClass(cps[k]);

            // WB3, WB3a, WB3b
            if (rawBefore == WordBreakClass.CR && rawAfter == WordBreakClass.LF) return false;
            if (IsNewline(rawBefore) || IsNewline(rawAfter)) return true;

            // WB3c
            if (rawBefore == WordBreakClass.ZWJ && IsPictographic(cps[k])) return false;

            // WB3d
            if (rawBefore == WordBreakClass.WSegSpace && rawAfter == WordBreakClass.WSegSpace)
                return false;

            // WB4: Format/Extend/ZWJ are invisible to the remaining rules, and
            // never break from what precedes them.
            if (IsIgnorable(rawAfter)) return false;

            // Positions of the significant characters around the boundary.
            int b1 = PreviousSignificant(cps, k - 1);
            if (b1 < 0) return true;                       // only ignorables before: sot
            var b = BreakData.GetWordClass(cps[b1]);
            var a = rawAfter;
            int b2 = PreviousSignificant(cps, b1 - 1);
            var bb = b2 >= 0 ? BreakData.GetWordClass(cps[b2]) : WordBreakClass.Other;
            int a1 = NextSignificant(cps, k + 1);
            var aa = a1 >= 0 ? BreakData.GetWordClass(cps[a1]) : WordBreakClass.Other;

            // WB5
            if (IsLetter(b) && IsLetter(a)) return false;

            // WB6, WB7
            if (IsLetter(b) && (a == WordBreakClass.MidLetter || IsMidNumLetQ(a)) && IsLetter(aa))
                return false;
            if (IsLetter(a) && (b == WordBreakClass.MidLetter || IsMidNumLetQ(b)) && IsLetter(bb))
                return false;

            // WB7a, WB7b, WB7c
            if (b == WordBreakClass.HebrewLetter && a == WordBreakClass.SingleQuote) return false;
            if (b == WordBreakClass.HebrewLetter && a == WordBreakClass.DoubleQuote &&
                aa == WordBreakClass.HebrewLetter) return false;
            if (bb == WordBreakClass.HebrewLetter && b == WordBreakClass.DoubleQuote &&
                a == WordBreakClass.HebrewLetter) return false;

            // WB8, WB9, WB10
            if (b == WordBreakClass.Numeric && a == WordBreakClass.Numeric) return false;
            if (IsLetter(b) && a == WordBreakClass.Numeric) return false;
            if (b == WordBreakClass.Numeric && IsLetter(a)) return false;

            // WB11, WB12
            if (a == WordBreakClass.Numeric && (b == WordBreakClass.MidNum || IsMidNumLetQ(b)) &&
                bb == WordBreakClass.Numeric) return false;
            if (b == WordBreakClass.Numeric && (a == WordBreakClass.MidNum || IsMidNumLetQ(a)) &&
                aa == WordBreakClass.Numeric) return false;

            // WB13, WB13a, WB13b
            if (b == WordBreakClass.Katakana && a == WordBreakClass.Katakana) return false;
            if ((IsLetter(b) || b == WordBreakClass.Numeric || b == WordBreakClass.Katakana ||
                 b == WordBreakClass.ExtendNumLet) && a == WordBreakClass.ExtendNumLet) return false;
            if (b == WordBreakClass.ExtendNumLet &&
                (IsLetter(a) || a == WordBreakClass.Numeric || a == WordBreakClass.Katakana))
                return false;

            // WB15, WB16: regional indicator pairs, counting only significant chars
            if (b == WordBreakClass.RegionalIndicator && a == WordBreakClass.RegionalIndicator)
            {
                int count = 0;
                for (int j = b1; j >= 0; j = PreviousSignificant(cps, j - 1))
                {
                    if (BreakData.GetWordClass(cps[j]) != WordBreakClass.RegionalIndicator) break;
                    count++;
                }
                if ((count & 1) != 0) return false;
            }

            return true; // WB999
        }

        /// <summary>WB4: characters the word rules look through.</summary>
        private static bool IsIgnorable(WordBreakClass c) =>
            c == WordBreakClass.Extend || c == WordBreakClass.Format || c == WordBreakClass.ZWJ;

        private static bool IsNewline(WordBreakClass c) =>
            c == WordBreakClass.Newline || c == WordBreakClass.CR || c == WordBreakClass.LF;

        /// <summary>The AHLetter macro (ALetter | Hebrew_Letter).</summary>
        private static bool IsLetter(WordBreakClass c) =>
            c == WordBreakClass.ALetter || c == WordBreakClass.HebrewLetter;

        /// <summary>The MidNumLetQ macro (MidNumLet | Single_Quote).</summary>
        private static bool IsMidNumLetQ(WordBreakClass c) =>
            c == WordBreakClass.MidNumLet || c == WordBreakClass.SingleQuote;

        /// <summary>
        /// Index of the last codepoint at or before <paramref name="from"/> that
        /// WB4 does not skip; -1 if there is none. Newlines stop the skip, since
        /// WB4 does not apply after sot, CR, LF or Newline.
        /// </summary>
        private static int PreviousSignificant(List<int> cps, int from)
        {
            for (int j = from; j >= 0; j--)
            {
                var c = BreakData.GetWordClass(cps[j]);
                if (!IsIgnorable(c)) return j;
                if (j == 0) return 0;
                var previous = BreakData.GetWordClass(cps[j - 1]);
                if (IsNewline(previous)) return j;   // the ignorable starts a new word
            }
            return -1;
        }

        private static int NextSignificant(List<int> cps, int from)
        {
            for (int j = from; j < cps.Count; j++)
                if (!IsIgnorable(BreakData.GetWordClass(cps[j]))) return j;
            return -1;
        }
    }
}
