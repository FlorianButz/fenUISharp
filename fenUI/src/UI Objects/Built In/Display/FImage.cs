using FenUISharp.Mathematics;
using FenUISharp.States;
using FenUISharp.Themes;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public class FImage : FDisplayableType, IStateListener
    {
        public State<SKImage> Image { get; private init; }

        public enum ImageScaleMode { Stretch, Fit, Contain }
        public State<ImageScaleMode> ScaleMode { get; private init; }

        public State<float> ImageScale { get; private init; }

        public FImage(Func<SKImage> image, bool drawBackground = false, bool dynamicColor = false, Func<Vector2>? position = null, Func<Vector2>? size = null) : base(position, size)
        {
            _drawBasePanel = drawBackground;
            Image = new(image, this, this);
            ScaleMode = new(() => ImageScaleMode.Fit, this, this);
            ImageScale = new(() => 1f, this, this);
            CornerRadius.SetResponsiveState(() => Layout.ClampSize(Transform.Size.CachedValue).y / 1.5f);
            Padding.Value = () => 10;
        }

        private SKSizeI _lastPixelSize;

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);

            if (Image.CachedValue == null) return;

            using var paint = GetRenderPaint();

            var rect = Shape.LocalBounds;
            using var panelPath = GetPanelPath(rect);
            canvas.ClipPath(panelPath, antialias: true);

            SKRect bounds = rect;
            switch (ScaleMode.CachedValue)
            {
                case ImageScaleMode.Stretch:
                    bounds = Shape.LocalBounds;
                    break;
                case ImageScaleMode.Contain:
                    {
                        float scale = Math.Min(Shape.LocalBounds.Width / (float)Image.CachedValue.Width, Shape.LocalBounds.Height / (float)Image.CachedValue.Height);
                        float imageWidth = Image.CachedValue.Width * scale;
                        float imageHeight = Image.CachedValue.Height * scale;

                        float offsetX = Shape.LocalBounds.Left + (Shape.LocalBounds.Width - imageWidth) / 2;
                        float offsetY = Shape.LocalBounds.Top + (Shape.LocalBounds.Height - imageHeight) / 2;

                        bounds = SKRect.Create(
                            offsetX,
                            offsetY,
                            imageWidth,
                            imageHeight);
                        break;
                    }
                case ImageScaleMode.Fit:
                    {
                        float scaleFit = Math.Max(Shape.LocalBounds.Width / Image.CachedValue.Width, Shape.LocalBounds.Height / Image.CachedValue.Height);

                        float fitWidth = Image.CachedValue.Width * scaleFit;
                        float fitHeight = Image.CachedValue.Height * scaleFit;

                        float fitOffsetX = Shape.LocalBounds.Left + (Shape.LocalBounds.Width - fitWidth) / 2;
                        float fitOffsetY = Shape.LocalBounds.Top + (Shape.LocalBounds.Height - fitHeight) / 2;

                        bounds = new SKRect(fitOffsetX, fitOffsetY, fitOffsetX + fitWidth, fitOffsetY + fitHeight);
                        break;
                    }
            }

            using (var cFilter = SKColorFilter.CreateBlendMode(TintColor.CachedValue, TintBlendMode.CachedValue))
                paint.ColorFilter = cFilter;

            var imgScale = SKMatrix.CreateScale(ImageScale.CachedValue, ImageScale.CachedValue, bounds.MidX, bounds.MidY);
            bounds = imgScale.MapRect(bounds);

            // Small icons are scaled to exactly the pixels they cover
            var matrix = canvas.TotalMatrix;
            if (Transform.IsAxisAligned(matrix))
            {
                var pixels = matrix.MapRect(bounds);
                var size = new SKSizeI((int)MathF.Round(pixels.Width), (int)MathF.Round(pixels.Height));

                // Not worth it for every frame of an animation
                bool isAnimated = !_lastPixelSize.IsEmpty && _lastPixelSize != size;
                _lastPixelSize = size;

                if (!isAnimated && IconScaler.Get(Image.CachedValue, size.Width, size.Height) is { } icon)
                {
                    canvas.SetMatrix(SKMatrix.Identity);
                    canvas.DrawImage(icon, MathF.Round(pixels.Left), MathF.Round(pixels.Top), new SKSamplingOptions(SKFilterMode.Nearest), paint);
                    canvas.SetMatrix(matrix);
                    return;
                }
            }

            canvas.DrawImage(Image.CachedValue, bounds, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
    }
}