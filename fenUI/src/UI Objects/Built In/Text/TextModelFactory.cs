using FenUISharp.Objects.Text.Layout;
using FenUISharp.Themes;
using SkiaSharp;

namespace FenUISharp.Objects.Text.Model
{
    public class TextModelFactory
    {
        public static TextModel CreateBasic(string text, SKFontStyleWeight weight, float textSize = 14, bool italic = false, bool underlined = false,
            Func<SKColor>? textColor = null, Func<SKColor>? backgroundColor = null, TextAlign? align = null, FTypeface typeface = null)
        {
            TextStyle style = new()
            {
                FontSize = textSize,
                Color = textColor ?? (() => FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme.OnBackground),
                Weight = weight,
                Slant = italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright,
                Underlined = underlined,
                BackgroundColor = backgroundColor ?? (() => SKColors.Transparent)
            };
            TextAlign algn = align ?? new() { HorizontalAlign = TextAlign.AlignType.Middle, VerticalAlign = TextAlign.AlignType.Middle };

            return new(new List<TextSpan>() { new TextSpan(text, style) }, algn, typeface ?? FTypeface.Default);
        }

        public static TextModel CreateBasic(string text, float textSize = 14, bool bold = false, bool italic = false, bool underlined = false,
            Func<SKColor>? textColor = null, Func<SKColor>? backgroundColor = null, TextAlign? align = null, FTypeface typeface = null)
        {
            return CreateBasic(text, bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, textSize, italic, underlined, textColor, backgroundColor, align, typeface);
        }

        /// <summary>
        /// Creates a text from basic Markdown: **bold**, *italic* or _italic_, ***both***, and # headings (up to ######).
        /// Line breaks are kept, and empty lines become a small gap. A backslash shows the next marker as it is
        /// </summary>
        /// <param name="textSize">Size of normal text, headings are larger relative to it</param>
        public static TextModel CreateMarkdown(string markdown, float textSize = 14, Func<SKColor>? textColor = null, TextAlign? align = null, FTypeface? typeface = null)
        {
            var spans = new MarkdownParser(textSize, textColor ?? (() => FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme.OnBackground)).Parse(markdown);
            TextAlign algn = align ?? new() { HorizontalAlign = TextAlign.AlignType.Middle, VerticalAlign = TextAlign.AlignType.Middle };

            return new(spans, algn, typeface ?? FTypeface.Default);
        }

        public static TextModel CopyBasic(TextModel old, float? textSize = null, bool? bold = null, bool? italic = null, bool? underlined = null,
            Func<SKColor>? textColor = null, Func<SKColor>? backgroundColor = null, TextAlign? align = null, FTypeface typeface = null)
        {
            List<TextSpan> spans = new();

            foreach (var oldSpan in old.TextParts)
            {
                // The old model keeps its style
                TextSpan span = new(oldSpan.Content, new(oldSpan.Style)) { CharacterSpacing = oldSpan.CharacterSpacing };

                span.Style.Color = textColor ?? span.Style.Color;
                span.Style.Weight = (bold != null) ? (bold.Value ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal) : span.Style.Weight;
                span.Style.Slant = (italic != null) ? (italic.Value ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright) : span.Style.Slant;
                span.Style.FontSize = textSize ?? span.Style.FontSize;
                span.Style.Underlined = underlined ?? span.Style.Underlined;
                span.Style.BackgroundColor = backgroundColor ?? span.Style.BackgroundColor;
                spans.Add(span);
            }

            return new(spans, align ?? old.Align, typeface ?? old.Typeface);
        }

        public static TextModel CopyBasicNew(string newText, TextModel old)
        {
            List<TextSpan> spans = new();

            TextSpan span = new(newText, new(old.TextParts[0].Style)) { CharacterSpacing = old.TextParts[0].CharacterSpacing };
            spans.Add(span);

            return new(spans, old.Align, old.Typeface);
        }

        public static TextModel CreateTest(string text)
        {
            TextAlign align = new() { HorizontalAlign = TextAlign.AlignType.Middle, VerticalAlign = TextAlign.AlignType.Middle };

            List<TextSpan> spans = new();
            var splitText = text.Split(' ');

            foreach (var part in splitText)
            {
                TextStyle style = new();
                var captured = new SKColor(
                    (byte)(Random.Shared.NextSingle() * 255),
                    (byte)(Random.Shared.NextSingle() * 255),
                    (byte)(Random.Shared.NextSingle() * 255),
                    255);
                style.Color = (() => captured);

                if (Random.Shared.NextSingle() > 0.5f)
                    style.Weight = SKFontStyleWeight.Bold;

                if (Random.Shared.NextSingle() > 0.5f)
                    style.Slant = SKFontStyleSlant.Italic;

                if (Random.Shared.NextSingle() > 0.5f)
                    style.Underlined = true;

                spans.Add(new TextSpan(part + " ", style));
            }

            return new(spans, align, FTypeface.Default);
        }
    }
}