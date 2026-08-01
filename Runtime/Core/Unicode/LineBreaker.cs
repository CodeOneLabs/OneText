using System.Collections.Generic;

namespace HappyText.Unicode
{
    /// <summary>
    /// Full UAX #14 line breaking: computes where a line is allowed to break
    /// and where it must break. Rules LB1-LB31 of Unicode 17.0, including the
    /// combining-mark folding of LB9/LB10, the number expressions of LB25 and
    /// the Brahmic orthographic syllables of LB28a.
    /// Validated against the complete LineBreakTest.txt.
    /// </summary>
    public static class LineBreaker
    {
        /// <summary>What the algorithm permits at a given position.</summary>
        public enum Opportunity : byte
        {
            /// <summary>No line break allowed here.</summary>
            None = 0,

            /// <summary>A line may break here if the text does not fit.</summary>
            Allowed = 1,

            /// <summary>A line break is required here (LB4/LB5: newlines).</summary>
            Mandatory = 2,
        }

        private struct Item
        {
            public int Offset;              // UTF-16 offset of the base codepoint
            public LineBreakClass Class;    // after LB1/LB9/LB10
            public CharFlags Flags;
            public bool DottedCircle;       // U+25CC, referenced explicitly by LB28a
            public bool ZwjBefore;          // LB8a: the preceding code point is ZWJ
        }

        [System.ThreadStatic] private static List<Item> t_items;

        /// <summary>
        /// Fills <paramref name="opportunities"/> with the break opportunity
        /// <em>before</em> each UTF-16 index of <paramref name="text"/>. The
        /// array must hold at least <c>text.Length + 1</c> entries; index 0 is
        /// always <see cref="Opportunity.None"/> (LB2) and index
        /// <c>text.Length</c> is always <see cref="Opportunity.Mandatory"/> (LB3).
        /// </summary>
        public static void Analyze(string text, Opportunity[] opportunities)
        {
            int n = text?.Length ?? 0;
            System.Array.Clear(opportunities, 0, n + 1);
            opportunities[n] = Opportunity.Mandatory; // LB3
            if (n == 0) return;

            var items = t_items ??= new List<Item>();
            items.Clear();

            // LB1 (in the tables) + LB9 folding + LB10.
            var previousRaw = (LineBreakClass)255;
            for (int i = 0; i < n;)
            {
                int cp = char.ConvertToUtf32(text, i);
                int width = char.IsHighSurrogate(text[i]) ? 2 : 1;
                var raw = BreakData.GetLineClass(cp);

                bool combining = raw == LineBreakClass.CM || raw == LineBreakClass.ZWJ;
                // LB9: a mark on a base takes that base's class and drops out
                // of the rule stream entirely.
                bool attaches = combining && i > 0 && !IsBreakBase(previousRaw);
                if (!attaches)
                {
                    var cls = raw;
                    var flags = BreakData.GetFlags(cp);
                    bool dottedCircle = cp == 0x25CC;
                    if (combining)
                    {
                        // LB10: a leftover mark behaves exactly like U+0041 A.
                        cls = LineBreakClass.AL;
                        flags = CharFlags.None;
                        dottedCircle = false;
                    }
                    items.Add(new Item
                    {
                        Offset = i,
                        Class = cls,
                        Flags = flags,
                        DottedCircle = dottedCircle,
                        ZwjBefore = previousRaw == LineBreakClass.ZWJ,
                    });
                }

                previousRaw = raw;
                i += width;
            }

            for (int k = 1; k < items.Count; k++)
                opportunities[items[k].Offset] = Decide(items, k);
        }

        /// <summary>Convenience overload allocating the result array.</summary>
        public static Opportunity[] Analyze(string text)
        {
            var result = new Opportunity[(text?.Length ?? 0) + 1];
            Analyze(text, result);
            return result;
        }

        private static Opportunity Decide(List<Item> items, int k)
        {
            int m = items.Count;
            var b = items[k - 1].Class;
            var a = items[k].Class;

            // LB4, LB5, LB6
            if (b == LineBreakClass.BK) return Opportunity.Mandatory;
            if (b == LineBreakClass.CR && a == LineBreakClass.LF) return Opportunity.None;
            if (b == LineBreakClass.CR || b == LineBreakClass.LF || b == LineBreakClass.NL)
                return Opportunity.Mandatory;
            if (a == LineBreakClass.BK || a == LineBreakClass.CR ||
                a == LineBreakClass.LF || a == LineBreakClass.NL)
                return Opportunity.None;

            // LB7
            if (a == LineBreakClass.SP || a == LineBreakClass.ZW) return Opportunity.None;

            // LB8: ZW SP* ÷
            int s = SkipSpacesBack(items, k - 1);
            if (s >= 0 && items[s].Class == LineBreakClass.ZW) return Opportunity.Allowed;

            // LB8a
            if (items[k].ZwjBefore) return Opportunity.None;

            // LB11, LB12, LB12a
            if (a == LineBreakClass.WJ || b == LineBreakClass.WJ) return Opportunity.None;
            if (b == LineBreakClass.GL) return Opportunity.None;
            if (a == LineBreakClass.GL && b != LineBreakClass.SP && b != LineBreakClass.BA &&
                b != LineBreakClass.HY && b != LineBreakClass.HH)
                return Opportunity.None;

            // LB13
            if (a == LineBreakClass.CL || a == LineBreakClass.CP ||
                a == LineBreakClass.EX || a == LineBreakClass.SY)
                return Opportunity.None;

            // LB14: OP SP* ×
            if (s >= 0 && items[s].Class == LineBreakClass.OP) return Opportunity.None;

            // LB15a: (sot | BK | CR | LF | NL | OP | QU | GL | SP | ZW) [Pi&QU] SP* ×
            if (s >= 0 && items[s].Class == LineBreakClass.QU && Has(items[s], CharFlags.InitialPunctuation))
            {
                if (s == 0) return Opportunity.None;
                var before = items[s - 1].Class;
                if (before == LineBreakClass.BK || before == LineBreakClass.CR ||
                    before == LineBreakClass.LF || before == LineBreakClass.NL ||
                    before == LineBreakClass.OP || before == LineBreakClass.QU ||
                    before == LineBreakClass.GL || before == LineBreakClass.SP ||
                    before == LineBreakClass.ZW)
                    return Opportunity.None;
            }

            // LB15b: × [Pf&QU] (SP | GL | WJ | CL | QU | CP | EX | IS | SY | BK | CR | LF | NL | ZW | eot)
            if (a == LineBreakClass.QU && Has(items[k], CharFlags.FinalPunctuation))
            {
                if (k + 1 >= m) return Opportunity.None;
                var next = items[k + 1].Class;
                if (next == LineBreakClass.SP || next == LineBreakClass.GL ||
                    next == LineBreakClass.WJ || next == LineBreakClass.CL ||
                    next == LineBreakClass.QU || next == LineBreakClass.CP ||
                    next == LineBreakClass.EX || next == LineBreakClass.IS ||
                    next == LineBreakClass.SY || next == LineBreakClass.BK ||
                    next == LineBreakClass.CR || next == LineBreakClass.LF ||
                    next == LineBreakClass.NL || next == LineBreakClass.ZW)
                    return Opportunity.None;
            }

            // LB15c, LB15d
            if (b == LineBreakClass.SP && a == LineBreakClass.IS &&
                k + 1 < m && items[k + 1].Class == LineBreakClass.NU)
                return Opportunity.Allowed;
            if (a == LineBreakClass.IS) return Opportunity.None;

            // LB16: (CL | CP) SP* × NS
            if (a == LineBreakClass.NS && s >= 0 &&
                (items[s].Class == LineBreakClass.CL || items[s].Class == LineBreakClass.CP))
                return Opportunity.None;

            // LB17: B2 SP* × B2
            if (a == LineBreakClass.B2 && s >= 0 && items[s].Class == LineBreakClass.B2)
                return Opportunity.None;

            // LB18
            if (b == LineBreakClass.SP) return Opportunity.Allowed;

            // LB19
            if (a == LineBreakClass.QU && !Has(items[k], CharFlags.InitialPunctuation))
                return Opportunity.None;
            if (b == LineBreakClass.QU && !Has(items[k - 1], CharFlags.FinalPunctuation))
                return Opportunity.None;

            // LB19a: quotation marks break only when East Asian text surrounds them
            if (a == LineBreakClass.QU)
            {
                if (!Has(items[k - 1], CharFlags.EastAsianWide)) return Opportunity.None;
                if (k + 1 >= m || !Has(items[k + 1], CharFlags.EastAsianWide)) return Opportunity.None;
            }
            if (b == LineBreakClass.QU)
            {
                if (!Has(items[k], CharFlags.EastAsianWide)) return Opportunity.None;
                if (k - 2 < 0 || !Has(items[k - 2], CharFlags.EastAsianWide)) return Opportunity.None;
            }

            // LB20
            if (a == LineBreakClass.CB || b == LineBreakClass.CB) return Opportunity.Allowed;

            // LB20a: (sot | BK | CR | LF | NL | SP | ZW | CB | GL) (HY | HH) × (AL | HL)
            if ((b == LineBreakClass.HY || b == LineBreakClass.HH) && IsAlphabetic(a))
            {
                if (k - 2 < 0) return Opportunity.None;
                var before = items[k - 2].Class;
                if (before == LineBreakClass.BK || before == LineBreakClass.CR ||
                    before == LineBreakClass.LF || before == LineBreakClass.NL ||
                    before == LineBreakClass.SP || before == LineBreakClass.ZW ||
                    before == LineBreakClass.CB || before == LineBreakClass.GL)
                    return Opportunity.None;
            }

            // LB21, LB21a, LB21b
            if (a == LineBreakClass.BA || a == LineBreakClass.HH ||
                a == LineBreakClass.HY || a == LineBreakClass.NS || b == LineBreakClass.BB)
                return Opportunity.None;
            if (k >= 2 && items[k - 2].Class == LineBreakClass.HL &&
                (b == LineBreakClass.HY || b == LineBreakClass.HH) && a != LineBreakClass.HL)
                return Opportunity.None;
            if (b == LineBreakClass.SY && a == LineBreakClass.HL) return Opportunity.None;

            // LB22
            if (a == LineBreakClass.IN) return Opportunity.None;

            // LB23, LB23a, LB24
            if (IsAlphabetic(b) && a == LineBreakClass.NU) return Opportunity.None;
            if (b == LineBreakClass.NU && IsAlphabetic(a)) return Opportunity.None;
            if (b == LineBreakClass.PR && IsIdeographic(a)) return Opportunity.None;
            if (IsIdeographic(b) && a == LineBreakClass.PO) return Opportunity.None;
            if (IsAffix(b) && IsAlphabetic(a)) return Opportunity.None;
            if (IsAlphabetic(b) && IsAffix(a)) return Opportunity.None;

            // LB25: numbers, including the surrounding prefixes and postfixes
            if (IsAffix(a))
            {
                if ((b == LineBreakClass.CL || b == LineBreakClass.CP) && EndsNumber(items, k - 2))
                    return Opportunity.None;
                if (EndsNumber(items, k - 1)) return Opportunity.None;
            }
            if (IsAffix(b))
            {
                if (a == LineBreakClass.NU) return Opportunity.None;
                if (a == LineBreakClass.OP)
                {
                    if (k + 1 < m && items[k + 1].Class == LineBreakClass.NU) return Opportunity.None;
                    if (k + 2 < m && items[k + 1].Class == LineBreakClass.IS &&
                        items[k + 2].Class == LineBreakClass.NU)
                        return Opportunity.None;
                }
            }
            if ((b == LineBreakClass.HY || b == LineBreakClass.IS) && a == LineBreakClass.NU)
                return Opportunity.None;
            if (a == LineBreakClass.NU && EndsNumber(items, k - 1)) return Opportunity.None;

            // LB26, LB27: Korean syllable blocks
            if (b == LineBreakClass.JL &&
                (a == LineBreakClass.JL || a == LineBreakClass.JV ||
                 a == LineBreakClass.H2 || a == LineBreakClass.H3))
                return Opportunity.None;
            if ((b == LineBreakClass.JV || b == LineBreakClass.H2) &&
                (a == LineBreakClass.JV || a == LineBreakClass.JT))
                return Opportunity.None;
            if ((b == LineBreakClass.JT || b == LineBreakClass.H3) && a == LineBreakClass.JT)
                return Opportunity.None;
            if (IsHangul(b) && a == LineBreakClass.PO) return Opportunity.None;
            if (b == LineBreakClass.PR && IsHangul(a)) return Opportunity.None;

            // LB28
            if (IsAlphabetic(b) && IsAlphabetic(a)) return Opportunity.None;

            // LB28a: Brahmic orthographic syllables
            if (b == LineBreakClass.AP && IsAksara(items[k])) return Opportunity.None;
            if (IsAksara(items[k - 1]) && (a == LineBreakClass.VF || a == LineBreakClass.VI))
                return Opportunity.None;
            if (k >= 2 && IsAksara(items[k - 2]) && b == LineBreakClass.VI &&
                (a == LineBreakClass.AK || items[k].DottedCircle))
                return Opportunity.None;
            if (IsAksara(items[k - 1]) && IsAksara(items[k]) &&
                k + 1 < m && items[k + 1].Class == LineBreakClass.VF)
                return Opportunity.None;

            // LB29
            if (b == LineBreakClass.IS && IsAlphabetic(a)) return Opportunity.None;

            // LB30: parentheses that are not East Asian
            if ((IsAlphabetic(b) || b == LineBreakClass.NU) && a == LineBreakClass.OP &&
                !Has(items[k], CharFlags.EastAsianWide))
                return Opportunity.None;
            if (b == LineBreakClass.CP && !Has(items[k - 1], CharFlags.EastAsianWide) &&
                (IsAlphabetic(a) || a == LineBreakClass.NU))
                return Opportunity.None;

            // LB30a: regional indicators pair up into flags
            if (b == LineBreakClass.RI && a == LineBreakClass.RI)
            {
                int count = 0;
                for (int j = k - 1; j >= 0 && items[j].Class == LineBreakClass.RI; j--) count++;
                if ((count & 1) != 0) return Opportunity.None;
            }

            // LB30b
            if (b == LineBreakClass.EB && a == LineBreakClass.EM) return Opportunity.None;
            if (a == LineBreakClass.EM &&
                Has(items[k - 1], CharFlags.Pictographic) && Has(items[k - 1], CharFlags.Unassigned))
                return Opportunity.None;

            // LB31
            return Opportunity.Allowed;
        }

        /// <summary>Index of the last item at or before <paramref name="from"/> that is not SP.</summary>
        private static int SkipSpacesBack(List<Item> items, int from)
        {
            int j = from;
            while (j >= 0 && items[j].Class == LineBreakClass.SP) j--;
            return j;
        }

        /// <summary>True if items[0..end] ends with the LB25 sequence NU (SY | IS)*.</summary>
        private static bool EndsNumber(List<Item> items, int end)
        {
            int j = end;
            while (j >= 0 && (items[j].Class == LineBreakClass.SY || items[j].Class == LineBreakClass.IS))
                j--;
            return j >= 0 && items[j].Class == LineBreakClass.NU;
        }

        private static bool Has(Item item, CharFlags flag) => (item.Flags & flag) != 0;

        /// <summary>The (AK | ◌ | AS) set of LB28a.</summary>
        private static bool IsAksara(Item item) =>
            item.Class == LineBreakClass.AK || item.Class == LineBreakClass.AS || item.DottedCircle;

        private static bool IsAlphabetic(LineBreakClass c) =>
            c == LineBreakClass.AL || c == LineBreakClass.HL;

        private static bool IsAffix(LineBreakClass c) =>
            c == LineBreakClass.PR || c == LineBreakClass.PO;

        private static bool IsIdeographic(LineBreakClass c) =>
            c == LineBreakClass.ID || c == LineBreakClass.EB || c == LineBreakClass.EM;

        private static bool IsHangul(LineBreakClass c) =>
            c == LineBreakClass.JL || c == LineBreakClass.JV || c == LineBreakClass.JT ||
            c == LineBreakClass.H2 || c == LineBreakClass.H3;

        /// <summary>Classes that a combining mark cannot attach to (LB9).</summary>
        private static bool IsBreakBase(LineBreakClass c) =>
            c == LineBreakClass.BK || c == LineBreakClass.CR || c == LineBreakClass.LF ||
            c == LineBreakClass.NL || c == LineBreakClass.SP || c == LineBreakClass.ZW;
    }
}
