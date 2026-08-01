using System.Collections.Generic;
using System.Text;

namespace HappyText
{
    /// <summary>A clickable range of the displayed text.</summary>
    public readonly struct TextLink
    {
        /// <summary>The id from <c>&lt;link=id&gt;</c>, passed to click handlers.</summary>
        public readonly string Id;

        /// <summary>Range in the <em>displayed</em> text, in UTF-16 code units.</summary>
        public readonly int Start, Length;

        public TextLink(string id, int start, int length)
        {
            Id = id;
            Start = start;
            Length = length;
        }

        public int End => Start + Length;

        public bool Contains(int index) => index >= Start && index < End;

        public override string ToString() => $"link={Id} [{Start}..{End})";
    }

    /// <summary>
    /// Strips <c>&lt;link=id&gt;…&lt;/link&gt;</c> tags out of a string and
    /// reports the ranges they covered.
    ///
    /// This is deliberately the only markup the label understands: the general
    /// style/markup system is M6. Anything that is not a well-formed link tag
    /// is left in the text verbatim, so a stray '&lt;' never disappears.
    /// </summary>
    public static class LinkMarkup
    {
        private const string OpenPrefix = "<link=";
        private const string CloseTag = "</link>";

        /// <summary>True if the text contains something worth parsing.</summary>
        public static bool HasTags(string text) =>
            !string.IsNullOrEmpty(text) && text.IndexOf(OpenPrefix, System.StringComparison.Ordinal) >= 0;

        /// <summary>
        /// Returns the text with link tags removed, filling
        /// <paramref name="links"/> with ranges into that returned string.
        /// </summary>
        public static string Parse(string text, List<TextLink> links)
        {
            links.Clear();
            if (!HasTags(text)) return text;

            var output = new StringBuilder(text.Length);
            var openIds = new List<string>();
            var openStarts = new List<int>();

            for (int i = 0; i < text.Length;)
            {
                if (text[i] == '<' && Match(text, i, OpenPrefix, out int idStart))
                {
                    int close = text.IndexOf('>', idStart);
                    if (close > 0)
                    {
                        openIds.Add(Unquote(text.Substring(idStart, close - idStart)));
                        openStarts.Add(output.Length);
                        i = close + 1;
                        continue;
                    }
                }
                else if (text[i] == '<' && Match(text, i, CloseTag, out int afterClose))
                {
                    if (openIds.Count > 0)
                    {
                        int last = openIds.Count - 1;
                        links.Add(new TextLink(openIds[last], openStarts[last], output.Length - openStarts[last]));
                        openIds.RemoveAt(last);
                        openStarts.RemoveAt(last);
                        i = afterClose;
                        continue;
                    }
                }

                output.Append(text[i]);
                i++;
            }

            // Unclosed tags still link to the end of the text.
            for (int i = 0; i < openIds.Count; i++)
                links.Add(new TextLink(openIds[i], openStarts[i], output.Length - openStarts[i]));

            links.Sort((a, b) => a.Start.CompareTo(b.Start));
            return output.ToString();
        }

        private static bool Match(string text, int index, string token, out int after)
        {
            after = index + token.Length;
            return after <= text.Length && string.CompareOrdinal(text, index, token, 0, token.Length) == 0;
        }

        private static string Unquote(string id)
        {
            if (id.Length >= 2 && (id[0] == '"' || id[0] == '\'') && id[id.Length - 1] == id[0])
                return id.Substring(1, id.Length - 2);
            return id;
        }
    }
}
