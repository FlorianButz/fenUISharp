using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace FenUISharp.Objects.Text.Model
{
    /// <summary>
    /// Turns basic Markdown (bold, italic, headings) into styled spans
    /// </summary>
    internal sealed class MarkdownParser(float textSize, Func<SKColor> color)
    {
        // Compared to the normal text, from # to ######
        private static readonly float[] HeadingScale = [1.8f, 1.5f, 1.25f, 1.1f, 1f, 1f];
        private const float ParagraphGap = 0.6f;

        private static readonly Regex HeadingPattern = new(@"^ {0,3}(#{1,6})[ \t]+(.+?)(?:[ \t]+#+)?[ \t]*$", RegexOptions.Compiled);

        private readonly List<TextSpan> _spans = new();
        private readonly StringBuilder _pending = new();
        private (float size, bool bold, bool italic) _pendingStyle;

        public List<TextSpan> Parse(string markdown)
        {
            bool isFirst = true, hasGap = false;

            foreach (var line in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    hasGap = !isFirst;
                    continue;
                }

                if (!isFirst) Append("\n", textSize, false, false);
                if (hasGap)
                {
                    // The layout ignores empty lines, so the gap is a line with a small space
                    Append(" ", textSize * ParagraphGap, false, false);
                    Append("\n", textSize, false, false);
                }
                isFirst = hasGap = false;

                var heading = HeadingPattern.Match(line);
                if (heading.Success) ParseInline(heading.Groups[2].Value, textSize * HeadingScale[heading.Groups[1].Length - 1], true, false);
                else ParseInline(line.Trim(), textSize, false, false);
            }

            Flush();
            if (_spans.Count == 0) _spans.Add(new("", CreateStyle(textSize, false, false)));
            return _spans;
        }

        private void ParseInline(string text, float size, bool bold, bool italic)
        {
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (IsEscape(text, i))
                {
                    Append(text[i + 1].ToString(), size, bold, italic);
                    i += 2;
                    continue;
                }

                if (c != '*' && c != '_')
                {
                    Append(c.ToString(), size, bold, italic);
                    i++;
                    continue;
                }

                int run = CountRun(text, i);
                if (CanOpen(text, i, run) && FindMatch(text, i, run, out int length, out int end))
                {
                    ParseInline(text[(i + length)..end], size, bold || length >= 2, italic || length != 2);
                    i = end + length;
                    continue;
                }

                // Nothing to close it, so it's just text
                Append(text.Substring(i, run), size, bold, italic);
                i += run;
            }
        }

        private static bool FindMatch(string text, int start, int run, out int length, out int end)
        {
            length = run;
            end = -1;
            if (run > 3) return false;

            end = FindClosing(text, start, run, run);
            if (end >= 0 || run != 3) return end >= 0;

            // Closed one after the other, like ***a** b*. The one that is closed last is the outer one
            int single = FindClosing(text, start, run, 1), pair = FindClosing(text, start, run, 2);
            length = single > pair ? 1 : 2;
            end = Math.Max(single, pair);
            return end >= 0;
        }

        private static int FindClosing(string text, int start, int openingRun, int length)
        {
            char marker = text[start];
            for (int i = start + openingRun; i < text.Length;)
            {
                if (IsEscape(text, i)) { i += 2; continue; }
                if (text[i] != marker) { i++; continue; }

                int run = CountRun(text, i);
                if ((run == length || run == 3) && CanClose(text, i, run)) return i + run - length;
                i += run;
            }
            return -1;
        }

        private static bool IsEscape(string text, int i) => text[i] == '\\' && i + 1 < text.Length && @"\*_#".Contains(text[i + 1]);

        private static int CountRun(string text, int start)
        {
            int end = start;
            while (end < text.Length && text[end] == text[start]) end++;
            return end - start;
        }

        // Underscores inside of words are part of the word, like in snake_case
        private static bool CanOpen(string text, int start, int run)
            => start + run < text.Length && !char.IsWhiteSpace(text[start + run])
            && (text[start] != '_' || start == 0 || !char.IsLetterOrDigit(text[start - 1]));

        private static bool CanClose(string text, int start, int run)
            => !char.IsWhiteSpace(text[start - 1])
            && (text[start] != '_' || start + run >= text.Length || !char.IsLetterOrDigit(text[start + run]));

        private void Append(string text, float size, bool bold, bool italic)
        {
            if (_pendingStyle != (size, bold, italic)) Flush();
            _pendingStyle = (size, bold, italic);
            _pending.Append(text);
        }

        private void Flush()
        {
            if (_pending.Length == 0) return;
            _spans.Add(new(_pending.ToString(), CreateStyle(_pendingStyle.size, _pendingStyle.bold, _pendingStyle.italic)));
            _pending.Clear();
        }

        private TextStyle CreateStyle(float size, bool bold, bool italic) => new()
        {
            FontSize = size,
            Color = color,
            Weight = bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            Slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright
        };
    }
}
