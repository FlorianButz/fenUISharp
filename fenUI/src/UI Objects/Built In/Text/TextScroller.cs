using FenUISharp.Mathematics;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects.Text
{
    /// <summary>
    /// What happens with text that is wider than its <see cref="FText"/>
    /// </summary>
    public enum TextOverflow
    {
        /// <summary>
        /// The layout decides, e.g. with a line break or an ellipsis
        /// </summary>
        Layout,

        /// <summary>
        /// The text stays on one line and slides through, with faded edges. Text that fits is shown as usual
        /// </summary>
        Scroll
    }

    /// <summary>
    /// Moves text that doesn't fit: it rests, slides to the left until its repetition is at the place it started from, and rests again.
    /// Runs after the layout and only sees the finished glyphs, so it works with every layout, processor and renderer
    /// </summary>
    public sealed class TextScroller
    {
        /// <summary>
        /// In logical pixels per second
        /// </summary>
        public float Speed { get => _speed; set => _speed = MathF.Max(1, value); }
        private float _speed = 30;

        /// <summary>
        /// Distance between the end of the text and its repetition
        /// </summary>
        public float Gap { get => _gap; set { _gap = MathF.Max(0, value); _owner.Invalidate(UIObject.Invalidation.SurfaceDirty); } }
        private float _gap = 40;

        /// <summary>
        /// Seconds to rest before every pass
        /// </summary>
        public float Delay { get; set; } = 2;

        /// <summary>
        /// Width of the faded edges. The left one is only faded while text is leaving there
        /// </summary>
        public float FadeWidth { get => _fadeWidth; set { _fadeWidth = MathF.Max(0, value); _owner.Invalidate(UIObject.Invalidation.SurfaceDirty); } }
        private float _fadeWidth = 16;

        /// <summary>
        /// Stops at the current position while true
        /// </summary>
        public bool IsPaused { get; set; }

        /// <summary>
        /// If the text is too wide, so it actually scrolls
        /// </summary>
        public bool IsOverflowing { get; private set; }

        /// <summary>
        /// How far the text moved to the left
        /// </summary>
        public float Offset { get; private set; }

        // Seconds it takes to get to full speed, and to stop again
        private const float RampTime = 0.6f;

        private readonly FText _owner;

        private SKPicture? _picture;
        private float _pictureScale;
        private float _boundsWidth;
        private float _textWidth;
        private string? _text;

        private bool _isDirty = true;
        private bool _isScrollStep;
        private float _time;

        internal TextScroller(FText owner) => _owner = owner;

        /// <summary>
        /// Goes back to the start, and rests there first
        /// </summary>
        public void Restart()
        {
            _time = 0;
            if (Offset != 0) MoveTo(0);
        }

        // The text itself didn't change, so the recorded one can be used again
        private void MoveTo(float offset)
        {
            Offset = offset;
            _isScrollStep = true;
            _owner.Invalidate(UIObject.Invalidation.SurfaceDirty);
            _isScrollStep = false;
        }

        internal void OnInvalidate(UIObject.Invalidation invalidation)
        {
            if (!_isScrollStep && (invalidation & (UIObject.Invalidation.SurfaceDirty | UIObject.Invalidation.LayoutDirty)) != 0) _isDirty = true;
        }

        internal void Update(float deltaTime)
        {
            if (!IsOverflowing || IsPaused) return;

            // Don't jump after the window was blocked or hidden
            _time += MathF.Min(deltaTime, 0.1f);

            float time = _time - Delay;
            if (time <= 0) return;

            float distance = _textWidth + Gap;
            float ramp = MathF.Min(RampTime, distance / Speed);
            float duration = distance / Speed + ramp;

            if (time >= duration)
            {
                // The repetition is exactly where the text was, so this isn't visible
                _time = 0;
                MoveTo(0);
                return;
            }

            float offset;
            if (time < ramp) offset = Speed * time * time / (2 * ramp);
            else if (time < duration - ramp) offset = Speed * (time - ramp / 2);
            else offset = distance - Speed * (duration - time) * (duration - time) / (2 * ramp);

            MoveTo(offset);
        }

        /// <summary>
        /// Returns false if the text fits and should be drawn normally
        /// </summary>
        internal bool Draw(SKCanvas canvas, SKPaint paint)
        {
            var bounds = _owner.Shape.LocalBounds;
            float scale = canvas.TotalMatrix.ScaleX;
            if (scale <= 0) scale = 1;

            if (_isDirty || _boundsWidth != bounds.Width || (IsOverflowing && _pictureScale != scale))
            {
                // Before the layout runs. Processors that animate invalidate the text again from there
                _isDirty = false;
                _boundsWidth = bounds.Width;
                Rebuild(bounds, scale, paint);
            }
            if (!IsOverflowing || _picture == null) return false;

            float distance = _textWidth + Gap;
            float fade = MathF.Min(FadeWidth, bounds.Width / 3);

            // Letters can be slightly wider than their advance, so leave a bit of space at the start
            var area = new SKRect(bounds.Left - 2, _owner.Shape.SurfaceDrawRect.Top, bounds.Right, _owner.Shape.SurfaceDrawRect.Bottom);

            int save = canvas.Save();
            canvas.ClipRect(area);
            if (fade > 0) canvas.SaveLayer(area, null);

            DrawPicture(canvas, bounds.Left - Offset, scale);
            if (distance - Offset < bounds.Width) DrawPicture(canvas, bounds.Left + distance - Offset, scale);

            if (fade > 0)
            {
                // Appears with the first pixels that leave, and disappears before the repetition arrives
                float left = RMath.Clamp(MathF.Min(Offset, distance - Offset) / fade, 0, 1);
                float edge = fade / bounds.Width;

                using var shader = SKShader.CreateLinearGradient(new(bounds.Left, 0), new(bounds.Right, 0),
                    [SKColors.Black.WithAlpha((byte)MathF.Round((1 - left) * 255)), SKColors.Black, SKColors.Black, SKColors.Transparent],
                    [0, edge, 1 - edge, 1], SKShaderTileMode.Clamp);
                using var mask = new SKPaint { Shader = shader, BlendMode = SKBlendMode.DstIn };
                canvas.DrawPaint(mask);
            }

            canvas.RestoreToCount(save);
            return true;
        }

        private void Rebuild(SKRect bounds, float scale, SKPaint paint)
        {
            var model = _owner.Model;

            string text = model.Text;
            if (text != _text)
            {
                _text = text;
                _time = 0;
                Offset = 0;
            }

            _textWidth = _owner.LayoutModel.MeasureUnbounded(model).Width;
            IsOverflowing = bounds.Width > 0 && _textWidth > bounds.Width + 0.5f;

            _picture?.Dispose();
            _picture = null;
            if (!IsOverflowing)
            {
                _time = 0;
                Offset = 0;
                return;
            }

            // Exactly as much space as needed, so the alignment has no effect
            var glyphs = _owner.LayoutModel.ProcessModel(model, SKRect.Create(0, 0, _textWidth + 0.02f, bounds.Height));
            var area = new SKRect(-1000, -1000, _textWidth + 1000, bounds.Height + 1000);

            // Recorded in the final size, since the renderer adjusts the text to it
            _pictureScale = scale;
            using var recorder = new SKPictureRecorder();
            var canvas = recorder.BeginRecording(new SKRect(area.Left * scale, area.Top * scale, area.Right * scale, area.Bottom * scale));
            canvas.Scale(scale);
            _owner.Renderer.DrawText(canvas, model, glyphs, area, paint);
            _picture = recorder.EndRecording();
        }

        private void DrawPicture(SKCanvas canvas, float x, float scale)
        {
            int save = canvas.Save();
            canvas.Translate(x, 0);
            canvas.Scale(1 / scale);
            canvas.DrawPicture(_picture);
            canvas.RestoreToCount(save);
        }

        internal void Dispose()
        {
            _picture?.Dispose();
            _picture = null;
            IsOverflowing = false;
        }
    }
}
