using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Selects the opacity of a color, from 0 to 1
    /// </summary>
    public class FAlphaSlider : FColorSliderBase
    {
        private SKColor _color = SKColors.White;

        /// <summary>
        /// The color shown in the track. Its alpha is ignored
        /// </summary>
        public SKColor Color
        {
            get => _color;
            set
            {
                if (_color == value) return;
                _color = value;
                Invalidate(Invalidation.SurfaceDirty);
            }
        }

        protected override void DrawTrack(SKCanvas canvas, SKPath path, SKRect rect)
        {
            ColorDrawing.DrawCheckerboard(canvas, path);

            using var shader = SKShader.CreateLinearGradient(new(rect.Left, 0), new(rect.Right, 0),
                [_color.WithAlpha(0), _color.WithAlpha(255)], SKShaderTileMode.Clamp);
            using var paint = new SKPaint { IsAntialias = true, Shader = shader };
            canvas.DrawPath(path, paint);
        }

        protected override SKColor GetKnobColor() => _color;
    }
}
