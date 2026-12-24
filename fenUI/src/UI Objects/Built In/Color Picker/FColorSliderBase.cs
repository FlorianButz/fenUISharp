using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// A slider with a colored track and a round handle
    /// </summary>
    public abstract class FColorSliderBase : FSlider
    {
        protected FColorSliderBase()
        {
            KnobPositionSpring.SetValues(5f, 2f);
            ClampKnob = true;
            DisplayFill = false;
            KnobSize = new(16, 16);
            BarHeight = 12;
            BarCornerRadius = 6;
            InteractiveSurface.ExtendInteractionRadius.SetStaticState(3);
        }

        protected abstract void DrawTrack(SKCanvas canvas, SKPath path, SKRect rect);
        protected abstract SKColor GetKnobColor();

        protected override void RenderBackground(SKCanvas canvas, SKRect rect)
        {
            using var path = new SKPath();
            path.AddRoundRect(rect, BarCornerRadius, BarCornerRadius);
            DrawTrack(canvas, path, rect);
            ColorDrawing.DrawOutline(canvas, path);
        }

        protected override void RenderKnob(SKCanvas canvas, SKRect knobRect)
            => ColorDrawing.DrawKnob(canvas, new(knobRect.MidX, knobRect.MidY), KnobSize.x / 2 - 1, GetKnobColor());
    }
}
