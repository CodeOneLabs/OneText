using System.Collections.Generic;

namespace HappyText.Unicode
{
    /// <summary>
    /// Bridges the BiDi algorithm to the shaping pipeline: turns a UTF-16
    /// string into directional runs listed in visual (left-to-right) order,
    /// each shapeable as one HarfBuzz buffer with a forced direction.
    /// </summary>
    public static class BidiRuns
    {
        public struct Run
        {
            /// <summary>UTF-16 offset of the run's first code unit.</summary>
            public int Start;

            /// <summary>Run length in UTF-16 code units.</summary>
            public int Length;

            /// <summary>Resolved embedding level; odd = right-to-left.</summary>
            public byte Level;

            public bool IsRightToLeft => (Level & 1) != 0;
        }

        [System.ThreadStatic] private static List<int> t_cps;
        [System.ThreadStatic] private static List<int> t_cpStarts;
        [System.ThreadStatic] private static List<int> t_visual;

        /// <summary>
        /// Computes visual-order runs for one paragraph of text.
        /// </summary>
        /// <param name="text">Paragraph text (no embedded paragraph separators expected).</param>
        /// <param name="paragraphDirection">0 = LTR, 1 = RTL, BidiAlgorithm.AutoDirection = auto.</param>
        /// <param name="output">Cleared and filled with runs in visual order.</param>
        /// <returns>The resolved paragraph level (0 = LTR base, 1 = RTL base).</returns>
        public static byte GetVisualRuns(string text, byte paragraphDirection, List<Run> output)
        {
            output.Clear();
            if (string.IsNullOrEmpty(text)) return 0;

            var cps = t_cps ??= new List<int>();
            var cpStarts = t_cpStarts ??= new List<int>();
            cps.Clear();
            cpStarts.Clear();
            for (int i = 0; i < text.Length;)
            {
                int cp = char.ConvertToUtf32(text, i);
                cps.Add(cp);
                cpStarts.Add(i);
                i += char.IsHighSurrogate(text[i]) ? 2 : 1;
            }
            cpStarts.Add(text.Length); // sentinel: end offset of last codepoint

            var levels = new byte[cps.Count];
            var removed = new bool[cps.Count];
            var visual = t_visual ??= new List<int>();
            byte para = BidiAlgorithm.Resolve(cps, paragraphDirection, levels, removed, visual);

            // Group visually-consecutive codepoints that are also logically
            // consecutive at the same level: +1 steps for LTR runs, -1 for RTL.
            int k = 0;
            while (k < visual.Count)
            {
                int startCp = visual[k];
                byte level = levels[startCp];
                int step = (level & 1) == 0 ? 1 : -1;
                int j = k;
                while (j + 1 < visual.Count &&
                       levels[visual[j + 1]] == level &&
                       visual[j + 1] == visual[j] + step)
                {
                    j++;
                }

                int firstCp = step > 0 ? visual[k] : visual[j];
                int lastCp = step > 0 ? visual[j] : visual[k];
                output.Add(new Run
                {
                    Start = cpStarts[firstCp],
                    Length = cpStarts[lastCp + 1] - cpStarts[firstCp],
                    Level = level,
                });
                k = j + 1;
            }

            return para;
        }
    }
}
