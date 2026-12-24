using System.Text.RegularExpressions;
using FenUISharp.Mathematics;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects.Text.Rendering
{
    public class TextRenderer
    {
        protected FText Parent { get; init; }

        public TextRenderer(FText parent)
        {
            Parent = parent;
        }

        public virtual void DrawText(SKCanvas canvas, TextModel model, List<Glyph> glyphs, SKRect localBounds, SKPaint paint)
        {
            var fonts = new Dictionary<(IntPtr typeface, float size), SKFont>();

            for (int i = 0; i < glyphs.Count; i++)
            {
                if (!RMath.IsRectPartiallyInside(localBounds, glyphs[i].Bounds)) continue;
                int save = canvas.Save();
                // canvas.Translate(Parent.Padding.CachedValue, Parent.Padding.CachedValue); Edit: Not needed anymore

                using var fontPaint = paint.Clone();
                using var backgroundPaint = paint.Clone();

                var glyph = glyphs[i];

                // Set glyph color and background color
                backgroundPaint.Color = glyph.Style.BackgroundColor();
                fontPaint.Color = glyph.Style.Color();
                ApplyWeight(fontPaint, canvas.TotalMatrix.ScaleX);

                float pivotX = glyph.Position.X + glyph.Bounds.Width * glyph.Anchor.X / 2;
                float pivotY = glyph.Position.Y + -glyph.Bounds.Height * glyph.Anchor.Y / 2;
                canvas.Scale(glyph.Scale.Width, glyph.Scale.Height, pivotX, pivotY);
                if (glyph.Rotation != 0) canvas.RotateDegrees(glyph.Rotation, pivotX, pivotY);

                // Batching together backgrounds with same color
                // Test if should draw text background
                SKColor backgroundColor = backgroundPaint.Color;
                if (backgroundColor.Alpha != 0)
                {
                    // Make sure to not draw if already drawn
                    if (i == 0 || glyphs[i - 1].Style.BackgroundColor() != backgroundColor)
                    {
                        // Start with the first bounds
                        var startingGlyphBounds = glyph.Bounds;
                        startingGlyphBounds.Offset(0, startingGlyphBounds.Height / 2);

                        SKRect drawRect = startingGlyphBounds;

                        int addition = 0;
                        var currentGlyph = glyph;
                        do
                        {
                            var currentGlyphBounds = currentGlyph.Bounds;
                            currentGlyphBounds.Offset(0, currentGlyphBounds.Height / 2);

                            // Combine them
                            drawRect = new(
                                MathF.Min(drawRect.Left, currentGlyph.Bounds.Left),
                                MathF.Min(drawRect.Top, currentGlyph.Bounds.Top),
                                MathF.Max(drawRect.Right, currentGlyph.Bounds.Right),
                                MathF.Max(drawRect.Bottom, currentGlyph.Bounds.Bottom)
                            );

                            addition++;
                            if ((i + addition) >= glyphs.Count) break;
                            currentGlyph = glyphs[i + addition];
                        } while (currentGlyph.Style.BackgroundColor() == backgroundColor);

                        // Create a rounded rect out of the bounds
                        using var roundRect = new SKRoundRect(drawRect, 5);
                        canvas.DrawRoundRect(roundRect, backgroundPaint);
                    }
                }

                var fontKey = (model.Typeface.CreateSKTypeface(glyph.Character, glyph.Style.Weight, glyph.Style.Slant).Handle, glyph.Style.FontSize);
                if (!fonts.TryGetValue(fontKey, out var font))
                    fonts[fontKey] = font = CreateFont(glyph.Character, model.Typeface, glyph.Style);

                float opacity = RMath.Clamp(glyph.Style.Opacity, 0, 1);
                if (opacity < 1) fontPaint.Color = fontPaint.Color.WithAlpha((byte)MathF.Round(fontPaint.Color.Alpha * opacity));

                using var blur = glyph.Style.BlurRadius > 0 && !FenUI.Flags.Contains("disable_blureffects")
                    ? SKImageFilter.CreateBlur(glyph.Style.BlurRadius, glyph.Style.BlurRadius) : null;
                if (blur != null) fontPaint.ImageFilter = blur;

                canvas.DrawText(glyph.Character.ToString(), glyph.Position, SKTextAlign.Center, font, fontPaint);

                if (glyph.Style.Underlined)
                    DrawUnderline(canvas, glyph, fontPaint);

                canvas.RestoreToCount(save);
            }

            foreach (var font in fonts.Values) font.Dispose();
        }

        public virtual void DrawUnderline(SKCanvas canvas, Glyph glyph, SKPaint paint)
        {
            if (char.IsWhiteSpace(glyph.Character)) return;

            int yOffset = 2;
            canvas.DrawLine(new(glyph.Bounds.Left, glyph.Bounds.Bottom + yOffset), new(glyph.Bounds.Right, glyph.Bounds.Bottom + yOffset), paint);
        }

        public static SKFont CreateFont(char? character, FTypeface typeface, TextStyle style)
        {
            SKFont font = new SKFont(
                typeface.CreateSKTypeface(character ?? ' ', style.Weight, style.Slant), style.FontSize);
            font.Subpixel = true;
            font.Hinting = SKFontHinting.Slight;
            font.Edging = SKFontEdging.Antialias; // Colored fringes are impossible on transparent surfaces, and wrong as soon as something moves

            return font;
        }

        /// <summary>
        /// Dark text looks thinner than light text of the same weight. This is added to the thickness of black
        /// text, in pixels on screen. Lighter colors get less, 0 turns it off
        /// </summary>
        public static float DarkTextWeight { get; set; } = 0.2f;

        /// <summary>
        /// Applies <see cref="DarkTextWeight"/> to a paint which already has the color of the text
        /// </summary>
        public static void ApplyWeight(SKPaint paint, float scale)
        {
            var color = paint.Color;
            float luminance = (0.2126f * color.Red + 0.7152f * color.Green + 0.0722f * color.Blue) / 255f;
            float weight = DarkTextWeight * RMath.Clamp(1 - luminance * 2, 0, 1);
            if (weight < 0.02f || scale <= 0) return;

            paint.Style = SKPaintStyle.StrokeAndFill;
            paint.StrokeWidth = weight / scale;
        }
    }
}