using FenUISharp.Backdrop;
using FenUISharp.Mathematics;
using FenUISharp.Objects;
using FenUISharp.States;
using SkiaSharp;

namespace FenUISharp.Behavior
{
    [Flags]
    public enum BackdropSource
    {
        /// <summary>
        /// Blurs the desktop and all windows behind this window. Everything the window itself draws behind
        /// the object is cut out, so this also works in windows with an opaque background
        /// </summary>
        Desktop = 1,

        /// <summary>
        /// Blurs the content of this window which is behind the object
        /// </summary>
        Window = 2,

        /// <summary>
        /// Blurs whatever is visible behind the object: other elements of this window, and the desktop wherever the
        /// window is transparent. In a window with an opaque background this is the same as <see cref="Window"/>
        /// </summary>
        Everything = Desktop | Window
    }

    /// <summary>
    /// Shows a live blurred version of whatever is behind an object. Can be added to every UIObject, the object
    /// itself just has to draw something translucent on top. Use <see cref="FBackdropPanel"/> for a ready to use panel
    /// </summary>
    /// <remarks>
    /// If a parent draws its children into a layer (opacity, blur, or a scroll area using ContentFade/ContentBlur),
    /// <see cref="BackdropSource.Window"/> only contains the content of that layer
    /// </remarks>
    public class BackdropComponent : BehaviorComponent, IStateListener
    {
        public State<BackdropSource> Source { get; init; }

        /// <summary>
        /// Blur radius (sigma) in logical pixels
        /// </summary>
        public State<float> BlurRadius { get; init; }

        /// <summary>
        /// Values over 1 let the colors behind the object shine through more
        /// </summary>
        public State<float> Saturation { get; init; }

        public State<float> Brightness { get; init; }

        /// <summary>
        /// Is used instead of the desktop if that isn't available (Windows 10, disabled transparency effects)
        /// </summary>
        public State<SKColor> FallbackColor { get; init; }

        /// <summary>
        /// The blurred shape in local coordinates of the object. Uses the shape of the panel, or the bounds
        /// if it isn't one, by default. The returned path gets disposed
        /// </summary>
        public Func<SKPath>? ShapeProvider { get; set; }

        /// <summary>
        /// Whether the desktop can be blurred on this system at the moment
        /// </summary>
        public static bool IsDesktopBlurAvailable => DesktopBackdropLayer.IsAvailable;

        private readonly FWindowSurface _windowSurface;
        private DesktopBackdropLayer.Region? _region;

        private SKImageFilter? _filter;
        private (float sigma, float saturation, float brightness, SKRect crop) _filterKey;

        public BackdropComponent(UIObject owner, BackdropSource source = BackdropSource.Everything) : base(owner)
        {
            Source = new(() => source, owner, this);
            BlurRadius = new(() => 30f, owner, this);
            BlurRadius.SetProcessor(x => RMath.Clamp(x, 0f, 250f));
            Saturation = new(() => 1.6f, owner, this);
            Saturation.SetProcessor(x => RMath.Clamp(x, 0f, 4f));
            Brightness = new(() => 1f, owner, this);
            Brightness.SetProcessor(x => RMath.Clamp(x, 0f, 2f));

            var window = FContext.GetCurrentWindow();
            FallbackColor = new(() => window.WindowThemeManager.CurrentTheme.Surface, owner, this);

            _windowSurface = window.Surface;
            _windowSurface.Backdrops.Add(this);
            owner.Backdrops.Add(this);
        }

        internal bool ReadsWindow => Enabled && Source.CachedValue.HasFlag(BackdropSource.Window);
        private bool ShowsDesktop => Enabled && Source.CachedValue.HasFlag(BackdropSource.Desktop);
        private bool IsCutOut => Source.CachedValue == BackdropSource.Desktop;
        private bool IsShown => Owner is { IsDisposed: false } owner && owner.LocalVisible.CachedValue && owner.RenderThisFrame();

        public void OnInternalStateChanged<T>(T value) => Owner?.Invalidate(UIObject.Invalidation.TransformDirty);

        private SKPath GetLocalPath(UIObject owner)
        {
            if (ShapeProvider != null) return ShapeProvider();
            if (owner is FPanel panel) return panel.GetBackdropPath();

            var path = new SKPath();
            path.AddRect(owner.Shape.LocalBounds);
            return path;
        }

        /// <summary>
        /// Updates the desktop blur and cuts out the window background. Runs before any object is drawn,
        /// since objects inside of a layer have no access to the background anymore
        /// </summary>
        internal void PrepareFrame(SKCanvas canvas)
        {
            var owner = Owner;
            if (owner == null || !ShowsDesktop || !IsShown)
            {
                _region?.SetOpacity(0);
                return;
            }

            float opacity = 1;
            SKRect? clip = null;
            for (var obj = owner; obj != null; obj = obj.Parent)
            {
                opacity *= obj.ImageEffects.Opacity.CachedValue;
                if (obj == owner || !obj.ClipsChildren) continue;

                var area = obj.Transform.RecursiveDrawMatrix.MapRect(obj.Shape.LocalBounds);
                clip = clip == null ? area : SKRect.Intersect(clip.Value, area);
            }

            using var path = GetLocalPath(owner);
            path.Transform(owner.Transform.RecursiveDrawMatrix);

            if (IsDesktopBlurAvailable) _region ??= _windowSurface.GetDesktopLayer()?.CreateRegion();
            bool hasDesktop = _region != null && IsDesktopBlurAvailable;

            if (hasDesktop)
            {
                float scale = owner.Transform.RecursiveDrawMatrix.MapRadius(1);
                _region!.SetShape(path, clip);
                _region.SetEffect(BlurRadius.CachedValue * scale, Saturation.CachedValue, Brightness.CachedValue);
                _region.SetOpacity(opacity);
            }
            else _region?.SetOpacity(0);

            if (!IsCutOut && hasDesktop) return;

            int save = canvas.Save();
            if (clip != null) canvas.ClipRect(clip.Value, antialias: true);

            if (hasDesktop) CutOut(canvas, path, opacity);
            else
            {
                // Fill the gap which the desktop would've been visible through
                var color = FallbackColor.CachedValue;
                using var paint = new SKPaint { IsAntialias = true, Color = color.WithAlpha((byte)(color.Alpha * opacity)) };
                canvas.DrawPath(path, paint);
            }
            canvas.RestoreToCount(save);
        }

        private static void CutOut(SKCanvas canvas, SKPath path, float opacity)
        {
            using var paint = new SKPaint { IsAntialias = true, BlendMode = SKBlendMode.DstOut, Color = SKColors.Black.WithAlpha((byte)MathF.Round(opacity * 255)) };
            canvas.DrawPath(path, paint);
        }

        /// <summary>
        /// Runs right before the object itself is drawn, everything behind it is on the canvas already
        /// </summary>
        internal void Draw(SKCanvas canvas)
        {
            var owner = Owner;
            if (owner == null || !Enabled) return;

            float opacity = owner.ImageEffects.Opacity.CachedValue;
            if (opacity <= 0) return;

            int save = canvas.Save();
            canvas.Concat(owner.Transform.DrawMatrix);

            using var path = GetLocalPath(owner);

            if (IsCutOut)
            {
                // Objects between the window background and this one. Without the desktop they are covered instead
                if (_region != null && IsDesktopBlurAvailable) CutOut(canvas, path, opacity);
                else
                {
                    var color = FallbackColor.CachedValue;
                    using var paint = new SKPaint { IsAntialias = true, Color = color.WithAlpha((byte)(color.Alpha * opacity)) };
                    canvas.DrawPath(path, paint);
                }
            }
            else if (!FenUI.Flags.Contains("disable_blureffects"))
            {
                var bounds = path.TightBounds;
                canvas.ClipPath(path, antialias: true);

                // Replaces the content instead of drawing over it: the sharp content would be visible through translucent areas
                using var blender = SKBlender.CreateArithmetic(0, opacity, 1 - opacity, 0, true);
                using var paint = new SKPaint { Blender = blender };

                canvas.SaveLayer(new SKCanvasSaveLayerRec { Bounds = bounds, Paint = paint, Backdrop = GetFilter(bounds) });
                canvas.Restore();
            }

            canvas.RestoreToCount(save);
        }

        private SKImageFilter GetFilter(SKRect crop)
        {
            var key = (BlurRadius.CachedValue, Saturation.CachedValue, Brightness.CachedValue, crop);
            if (_filter != null && _filterKey == key) return _filter;

            _filter?.Dispose();
            _filterKey = key;

            // Mirroring at the edges keeps bright objects right next to the panel from bleeding into it
            using var blur = SKImageFilter.CreateBlur(key.Item1, key.Item1, SKShaderTileMode.Mirror, null, crop);
            using var color = SKColorFilter.CreateColorMatrix(DesktopBackdropLayer.GetColorMatrix(key.Item2, key.Item3, false));
            return _filter = SKImageFilter.CreateColorFilter(color, blur);
        }

        public override void ComponentDestroy()
        {
            base.ComponentDestroy();

            _windowSurface.Backdrops.Remove(this);
            Owner?.Backdrops.Remove(this);

            _region?.Dispose();
            _region = null;
            _filter?.Dispose();
            _filter = null;
        }
    }
}
