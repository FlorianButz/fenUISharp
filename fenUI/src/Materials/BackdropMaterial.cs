using FenUISharp.Mathematics;
using FenUISharp.Objects;
using SkiaSharp;

namespace FenUISharp.Materials
{
    /// <summary>
    /// A translucent tint with hairline borders and a soft shadow, made to be used on top of a blurred backdrop.
    /// The shadow is only drawn outside of the shape, it would darken the backdrop otherwise
    /// </summary>
    public class BackdropMaterial : Material
    {
        private static Themes.Theme Theme => FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme;

        public Func<SKColor> Tint
        {
            get => GetProp<Func<SKColor>>("Tint", () => Theme.Surface.WithAlpha(150));
            set => SetProp("Tint", value);
        }

        public Func<SKColor> BorderColor
        {
            get => GetProp<Func<SKColor>>("BorderColor", () => SKColors.White.WithAlpha(45));
            set => SetProp("BorderColor", value);
        }

        public Func<SKColor> OuterBorderColor
        {
            get => GetProp<Func<SKColor>>("OuterBorderColor", () => SKColors.Black.WithAlpha(70));
            set => SetProp("OuterBorderColor", value);
        }

        public Func<SKColor> ShadowColor
        {
            get => GetProp<Func<SKColor>>("ShadowColor", () => SKColors.Black.WithAlpha(90));
            set => SetProp("ShadowColor", value);
        }

        /// <summary>
        /// The shadow is cut off if this is much bigger than half of the object's padding
        /// </summary>
        public Func<float> ShadowRadius
        {
            get => GetProp<Func<float>>("ShadowRadius", () => 8);
            set => SetProp("ShadowRadius", value);
        }

        protected override void Draw(SKCanvas targetCanvas, SKPath path, UIObject caller, SKPaint paint)
        {
            int save = targetCanvas.Save();
            targetCanvas.ClipPath(path, SKClipOperation.Difference, true);

            float radius = ShadowRadius();
            if (radius > 0)
            {
                using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, radius);
                using var shadow = new SKPaint { IsAntialias = true, Color = ShadowColor(), MaskFilter = blur };
                targetCanvas.Translate(0, radius / 3);
                targetCanvas.DrawPath(path, shadow);
                targetCanvas.Translate(0, -radius / 3);
            }

            // Centered on the edge, but only the outer half is visible due to the clip. Same for the inner one below
            using var border = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 2, Color = OuterBorderColor() };
            targetCanvas.DrawPath(path, border);
            targetCanvas.RestoreToCount(save);

            save = targetCanvas.Save();
            paint.Color = paint.Color.MultiplyMix(Tint());
            targetCanvas.DrawPath(path, paint);

            targetCanvas.ClipPath(path, SKClipOperation.Intersect, true);
            border.Color = BorderColor();
            targetCanvas.DrawPath(path, border);
            targetCanvas.RestoreToCount(save);
        }
    }
}
