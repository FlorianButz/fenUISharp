using FenUISharp.RuntimeEffects;
using SkiaSharp;

namespace FenUISharp.Objects
{
    internal static class ColorDrawing
    {
        /// <summary>
        /// Fills the path with a checkerboard, visible behind translucent colors
        /// </summary>
        public static void DrawCheckerboard(SKCanvas canvas, SKPath path)
        {
            var effect = RuntimeEffectCache.GetShader(@"
                half4 main(float2 p) {
                    float checker = mod(floor(p.x / 5) + floor(p.y / 5), 2.0);
                    return half4(half3(mix(0.6, 0.9, checker)), 1);
                }");
            if (effect == null) return;

            using var uniforms = new SKRuntimeEffectUniforms(effect);
            using var shader = effect.ToShader(uniforms);
            using var paint = new SKPaint { IsAntialias = true, Shader = shader };
            canvas.DrawPath(path, paint);
        }

        /// <summary>
        /// Fills the path with a color, on top of a checkerboard if it's translucent
        /// </summary>
        public static void DrawColor(SKCanvas canvas, SKPath path, SKColor color)
        {
            if (color.Alpha != 255) DrawCheckerboard(canvas, path);
            using var paint = new SKPaint { IsAntialias = true, Color = color };
            canvas.DrawPath(path, paint);
        }

        /// <summary>
        /// Hairline that is visible on every color
        /// </summary>
        public static void DrawOutline(SKCanvas canvas, SKPath path)
        {
            using var paint = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = 1, Color = new SKColor(128, 128, 128, 110) };
            canvas.DrawPath(path, paint);
        }

        /// <summary>
        /// A ring with the picked color inside, used as handle
        /// </summary>
        public static void DrawKnob(SKCanvas canvas, SKPoint center, float radius, SKColor color)
        {
            using var paint = new SKPaint { IsAntialias = true, Color = color.WithAlpha(255) };
            using (var shadow = SKImageFilter.CreateDropShadow(0, 1, 2, 2, new SKColor(0, 0, 0, 120)))
            {
                paint.ImageFilter = shadow;
                canvas.DrawCircle(center, radius, paint);
                paint.ImageFilter = null;
            }

            paint.IsStroke = true;
            paint.StrokeWidth = 2;
            paint.Color = SKColors.White;
            canvas.DrawCircle(center, radius, paint);
        }
    }
}
