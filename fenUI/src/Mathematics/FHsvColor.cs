using SkiaSharp;

namespace FenUISharp.Mathematics
{
    /// <summary>
    /// A color as hue (0 - 360), saturation, value and alpha (0 - 1). Unlike <see cref="SKColor"/> it isn't limited to
    /// 8 bits, and it keeps the hue of grays and the saturation of black. Converting any SKColor to it and back is lossless
    /// </summary>
    public readonly record struct FHsvColor(float Hue, float Saturation, float Value, float Alpha = 1f)
    {
        public static FHsvColor FromColor(SKColor color)
        {
            float r = color.Red / 255f, g = color.Green / 255f, b = color.Blue / 255f;
            float max = MathF.Max(r, MathF.Max(g, b)), delta = max - MathF.Min(r, MathF.Min(g, b));

            float hue = 0;
            if (delta > 0)
            {
                if (max == r) hue = (g - b) / delta;
                else if (max == g) hue = (b - r) / delta + 2;
                else hue = (r - g) / delta + 4;
                hue *= 60;
                if (hue < 0) hue += 360;
            }
            return new(hue, max > 0 ? delta / max : 0, max, color.Alpha / 255f);
        }

        /// <summary>
        /// Takes over a color, but keeps the components that aren't defined by it (e.g. the hue if the color is a gray)
        /// </summary>
        public FHsvColor With(SKColor color)
        {
            if (ToColor() == color) return this; // Don't lose precision

            var hsv = FromColor(color);
            if (hsv.Value == 0) return hsv with { Hue = Hue, Saturation = Saturation };
            if (hsv.Saturation == 0) return hsv with { Hue = Hue };
            return hsv;
        }

        public SKColor ToColor()
        {
            float h = Hue % 360 / 60;
            if (h < 0) h += 6;

            float chroma = Value * Saturation, min = Value - chroma;
            float x = chroma * (1 - MathF.Abs(h % 2 - 1));

            var (r, g, b) = (int)h switch
            {
                0 => (chroma, x, 0f),
                1 => (x, chroma, 0f),
                2 => (0f, chroma, x),
                3 => (0f, x, chroma),
                4 => (x, 0f, chroma),
                _ => (chroma, 0f, x)
            };
            return new(ToByte(r + min), ToByte(g + min), ToByte(b + min), ToByte(Alpha));
        }

        public static FHsvColor FromHsl(float hue, float saturation, float lightness, float alpha = 1f)
        {
            float value = lightness + saturation * MathF.Min(lightness, 1 - lightness);
            return new(hue, value > 0 ? 2 * (1 - lightness / value) : 0, value, alpha);
        }

        public (float Hue, float Saturation, float Lightness) ToHsl()
        {
            float lightness = Value * (1 - Saturation / 2);
            float range = MathF.Min(lightness, 1 - lightness);
            return (Hue, range > 0.00001f ? (Value - lightness) / range : 0, lightness);
        }

        /// <summary>
        /// #RRGGBB, or #RRGGBBAA if it isn't opaque (the same order as CSS and most design tools)
        /// </summary>
        public string ToHex(bool includeAlpha = true)
        {
            var c = ToColor();
            return $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}" + (includeAlpha && c.Alpha != 255 ? $"{c.Alpha:X2}" : "");
        }

        /// <summary>
        /// Reads RGB, RGBA, RRGGBB and RRGGBBAA, with or without #. <paramref name="hasAlpha"/> is true if the text contained an alpha value
        /// </summary>
        public static bool TryParseHex(string? text, out SKColor color, out bool hasAlpha)
        {
            color = default;
            hasAlpha = false;

            text = text?.Trim().TrimStart('#') ?? "";
            if (text.Length is 3 or 4) text = string.Concat(text.Select(c => $"{c}{c}"));
            if (text.Length is not (6 or 8) || !text.All(char.IsAsciiHexDigit)) return false;

            hasAlpha = text.Length == 8;
            uint value = Convert.ToUInt32(hasAlpha ? text : text + "FF", 16);
            color = new((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
            return true;
        }

        private static byte ToByte(float value) => (byte)Math.Clamp(MathF.Round(value * 255), 0, 255);
    }
}
