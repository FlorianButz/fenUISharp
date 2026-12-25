using System.Collections.Concurrent;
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

                if (glyph.IsMoving && glyph.RestPosition is { } rest)
                    canvas.Translate(0, GetSnappingOffset(canvas.TotalMatrix, rest));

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

                if (!glyph.IsMoving || !DrawOutline(canvas, glyph, font, fontPaint))
                    canvas.DrawText(glyph.Character.ToString(), glyph.Position, SKTextAlign.Center, font, fontPaint);

                if (glyph.Style.Underlined)
                    DrawUnderline(canvas, glyph, fontPaint);

                canvas.RestoreToCount(save);
            }

            foreach (var font in fonts.Values) font.Dispose();
        }

        /// <summary>
        /// Draws the shape of the glyph instead of text, so neither its position nor its size is fitted to the pixels.
        /// Returns false if it has none, for example because it's an emoji
        /// </summary>
        private static bool DrawOutline(SKCanvas canvas, Glyph glyph, SKFont font, SKPaint paint)
        {
            if (char.IsWhiteSpace(glyph.Character)) return true;

            // The width of the font that is used at rest, otherwise the glyph would be shifted slightly
            string text = glyph.Character.ToString();
            float left = glyph.Position.X - font.MeasureText(text) / 2;

            var hinting = font.Hinting;
            font.Hinting = SKFontHinting.None;
            using var outline = font.GetTextPath(text, new SKPoint(left, glyph.Position.Y));
            font.Hinting = hinting;

            if (outline == null || outline.IsEmpty) return false;

            // The curve is for the coverage only, so the opacity has to be applied after it
            using var curve = SKImageFilter.CreateColorFilter(GetTextCurve(paint.Color));
            using var filter = paint.ImageFilter == null ? null : SKImageFilter.CreateCompose(paint.ImageFilter, curve);
            using var layer = new SKPaint { ImageFilter = filter ?? curve, Color = SKColors.White.WithAlpha(paint.Color.Alpha) };
            using var solid = paint.Clone();
            solid.ImageFilter = null;
            solid.Color = paint.Color.WithAlpha(255);

            var bounds = outline.Bounds;
            bounds.Inflate(2, 2);
            canvas.SaveLayer(bounds, layer);
            canvas.DrawPath(outline, solid);
            canvas.Restore();
            return true;
        }

        private static readonly ConcurrentDictionary<int, SKColorFilter> _textCurves = new();

        /// <summary>
        /// Skia adjusts the edges of text, but not of shapes, to the brightness of its color. Without the same curve,
        /// glyphs would change their weight whenever they start or stop moving
        /// </summary>
        private static SKColorFilter GetTextCurve(SKColor color)
        {
            const double Gamma = 2.2, Contrast = 0.5;
            const int MaxStep = 7; // Three bits, like Skia

            double luminance = Math.Pow(0.2126 * ToLinear(color.Red / 255.0) + 0.7152 * ToLinear(color.Green / 255.0) + 0.0722 * ToLinear(color.Blue / 255.0), 1 / Gamma);
            return _textCurves.GetOrAdd((int)(luminance * 255 + 0.5) >> 5, step =>
            {
                // The background is assumed to be the opposite of the text
                double text = step / (double)MaxStep, background = 1 - text;
                double contrast = Contrast * ToLinear(background);

                var table = new byte[256];
                var unchanged = Enumerable.Range(0, 256).Select(x => (byte)x).ToArray();
                for (int i = 0; i < table.Length; i++)
                {
                    double coverage = i / 255.0;
                    coverage += (1 - coverage) * contrast * coverage;
                    double mixed = Math.Pow(ToLinear(text) * coverage + ToLinear(background) * (1 - coverage), 1 / Gamma);
                    table[i] = (byte)Math.Round(Math.Clamp((mixed - background) / (text - background), 0, 1) * 255);
                }
                return SKColorFilter.CreateTable(table, unchanged, unchanged, unchanged);
            });

            static double ToLinear(double value) => Math.Pow(value, Gamma);
        }

        /// <summary>
        /// How far the baseline of resting text is moved to be on a whole pixel
        /// </summary>
        private static float GetSnappingOffset(SKMatrix matrix, SKPoint position)
        {
            if (matrix.SkewX != 0 || matrix.SkewY != 0 || matrix.ScaleY == 0) return 0;
            float y = matrix.MapPoint(position).Y;
            return (MathF.Floor(y + 0.5f) - y) / matrix.ScaleY;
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