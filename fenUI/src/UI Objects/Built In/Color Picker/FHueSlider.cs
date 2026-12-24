using FenUISharp.Mathematics;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Selects a hue. The value goes from 0 to 1, <see cref="Hue"/> is the same in degrees
    /// </summary>
    public class FHueSlider : FColorSliderBase
    {
        private static readonly SKColor[] _hues =
            [SKColors.Red, SKColors.Yellow, SKColors.Lime, SKColors.Cyan, SKColors.Blue, SKColors.Magenta, SKColors.Red];

        public float Hue { get => Value * 360; set => Value = value / 360; }

        protected override void DrawTrack(SKCanvas canvas, SKPath path, SKRect rect)
        {
            // The hue is linear between those colors
            using var shader = SKShader.CreateLinearGradient(new(rect.Left, 0), new(rect.Right, 0), _hues, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { IsAntialias = true, Shader = shader };
            canvas.DrawPath(path, paint);
        }

        protected override SKColor GetKnobColor() => new FHsvColor(Hue, 1, 1).ToColor();
    }
}
