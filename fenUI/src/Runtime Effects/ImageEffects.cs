using FenUISharp.Mathematics;
using FenUISharp.Objects;
using FenUISharp.States;
using SkiaSharp;

namespace FenUISharp.Behavior.RuntimeEffects
{
    public struct DropShadowInfo : IEquatable<DropShadowInfo>
    {
        public float radius;
        public Vector2 offset;
        public SKColor color;
        public int overdraw;

        public readonly bool Equals(DropShadowInfo other)
            => radius == other.radius && offset == other.offset && color == other.color && overdraw == other.overdraw;
        public override readonly bool Equals(object? obj) => obj is DropShadowInfo other && Equals(other);
        public override readonly int GetHashCode() => HashCode.Combine(radius, offset, color, overdraw);
    }

    public class ImageEffects : BehaviorComponent, IStateListener
    {
        /// <summary>
        /// A special type of property which only affects the opacity of the element it's on.
        /// </summary>
        public State<float> SelfOpacity { get; init; }

        /// <summary>
        /// Changes the opacity of the element including its children
        /// </summary>
        public State<float> Opacity { get; init; }

        /// <summary>
        /// Changes the blur radius for the element including its children
        /// </summary>
        public State<float> BlurRadius { get; init; }

        /// <summary>
        /// Changes the saturation of the element including its children
        /// </summary>
        public State<float> Saturation { get; init; }

        /// <summary>
        /// Changes the brightness of the element including its children
        /// </summary>
        public State<float> Brightness { get; init; }

        /// <summary>
        /// Sets a drop shadow
        /// </summary>
        public State<DropShadowInfo> DropShadow { get; init; }

        public ImageEffects(UIObject owner) : base(owner)
        {
            SelfOpacity = new(() => 1f, Owner, this);
            SelfOpacity.SetResolver(StateResolverTemplates.SmallestFloatResolver);
            SelfOpacity.SetProcessor((x) => RMath.Clamp(x, 0, 1));

            Opacity = new(() => 1f, Owner, this);
            Opacity.SetResolver(StateResolverTemplates.SmallestFloatResolver);
            Opacity.SetProcessor((x) => RMath.Clamp(x, 0, 1));

            Saturation = new(() => 1f, Owner, this);
            Saturation.SetProcessor((x) => RMath.Clamp(x, 0, 4));

            Brightness = new(() => 1f, Owner, this);
            Brightness.SetProcessor((x) => RMath.Clamp(x, 0, 2));

            BlurRadius = new(() => 0f, Owner, this);
            BlurRadius.SetResolver(StateResolverTemplates.BiggestFloatResolver);
            BlurRadius.SetProcessor((x) => Math.Abs(x));

            DropShadow = new(() => new(), Owner, this);

            Owner.Padding.SetResponsiveState(GetPadding, 10);
        }

        private bool _valuesChanged = true;
        private bool _usedLayer;
        private int? _savedLayer;
        private bool _backdropLayerOpen;
        private int? _savedLayerSelf;
        private SKPaint? _filterPaint;
        private SKPaint? _filterPaintSelf;

        public override void HandleEvent(BehaviorEventType type, out object outData, object? data = null)
        {
            base.HandleEvent(type, out outData, data);

            var capturedOwner = Owner;
            if (capturedOwner == null)
                return;

            capturedOwner._imageEffectIsFullyTransparent = Opacity.CachedValue == 0;

            if (_valuesChanged)
            {
                _filterPaint?.Dispose();
                _filterPaintSelf?.Dispose();

                _valuesChanged = false;
                _filterPaint = null;
                _filterPaintSelf = null;
            }

            _filterPaint ??= CreateLayerPaint();
            _filterPaintSelf ??= new SKPaint() { Color = SKColors.White.WithAlpha((byte)(SelfOpacity.CachedValue * 256)) };

            // Tries to pick the best performing path
            switch (type)
            {
                case BehaviorEventType.AfterUpdate:
                {
                    // Without visible children the effects are baked into the object's surface, otherwise they are applied
                    // to a layer containing the children. Switching between the two requires a new surface
                    bool usesLayer = capturedOwner.HasVisibleChildren();
                    if (_usedLayer != usesLayer && AreEffectsApplied())
                    {
                        capturedOwner.RedrawSubtree = true;
                        capturedOwner.Invalidate(UIObject.Invalidation.SurfaceDirty);
                    }
                    _usedLayer = usesLayer;
                    break;
                }
                case BehaviorEventType.BeforeSurfaceDraw:
                {
                    if (data == null || !AreEffectsApplied() || !capturedOwner.HasVisibleChildren()) return;
                    SKCanvas beforeDraw = (SKCanvas)data;
                    _backdropLayerOpen = FContext.GetCurrentWindow().RenderResources?
                        .BeginBackdropLayer(capturedOwner, beforeDraw, _filterPaint!, spread: LayerSpread) ?? false;
                    if (!_backdropLayerOpen) _savedLayer = beforeDraw.SaveLayer(_filterPaint);
                    break;
                }
                case BehaviorEventType.AfterSurfaceDraw:
                {
                    if (data == null || !AreEffectsApplied() || !capturedOwner.HasVisibleChildren()) return;
                    SKCanvas afterDraw = (SKCanvas)data;
                    if (_backdropLayerOpen)
                        FContext.GetCurrentWindow().RenderResources?.EndBackdropLayer();
                    _backdropLayerOpen = false;
                    if (_savedLayer != null)
                        afterDraw.RestoreToCount(_savedLayer.Value);
                    _savedLayer = null;
                    break;
                }
                case BehaviorEventType.BeforeRender:
                {
                    if (data == null) return;
                    SKCanvas beforeDraw = (SKCanvas)data;

                    if (SelfOpacity.CachedValue != 1f)
                        _savedLayerSelf = beforeDraw.SaveLayer(_filterPaintSelf);

                    if (!AreEffectsApplied() || capturedOwner.HasVisibleChildren()) return;
                    _savedLayer = beforeDraw.SaveLayer(_filterPaint);
                    break;
                }
                case BehaviorEventType.AfterRender:
                {
                    if (data == null || !AreEffectsApplied(true)) return;
                    SKCanvas afterDraw = (SKCanvas)data;
                    if (_savedLayerSelf != null)
                        afterDraw.RestoreToCount(_savedLayerSelf.Value);
                    _savedLayerSelf = null;
                    if (_savedLayer != null)
                        afterDraw.RestoreToCount(_savedLayer.Value);
                    _savedLayer = null;
                    break;
                }
            }
        }
        public SKPaint? CreateLayerPaint()
        {
            if (!AreEffectsApplied()) return null;
            var paint = new SKPaint();

            float blurRadius = BlurRadius.CachedValue;
            float saturation = Saturation.CachedValue;
            float brightness = Brightness.CachedValue;
            float opacity = Opacity.CachedValue;
            var dropShadow = DropShadow.CachedValue;

            if (blurRadius != 0 && opacity != 0 && !FenUI.Flags.Contains("disable_blureffects"))
            {
                var blurQuality = RMath.Clamp(1f - ((blurRadius - 5f) / 20f), 0.25f, 1f);

                var scaleMatrix = SKMatrix.CreateScale(blurQuality, blurQuality);
                using var scaleFilter = SKImageFilter.CreateMatrix(scaleMatrix);
                using var blurFilter = SKImageFilter.CreateBlur(blurRadius, blurRadius, scaleFilter);
                var inverseScaleMatrix = SKMatrix.CreateScale(1f / blurQuality, 1f / blurQuality);
                using var inverseScaleFilter = SKImageFilter.CreateMatrix(inverseScaleMatrix, SKSamplingOptions.Default, blurFilter);

                paint.ImageFilter = inverseScaleFilter;
            }

            if (saturation != 1 && opacity != 0)
            {
                float invSat = 1 - saturation;
                float R = 0.2126f * invSat;
                float G = 0.7152f * invSat;
                float B = 0.0722f * invSat;

                float[] colorMatrix = new float[]
                {
                    R + saturation, G, B, 0, 0,
                    R, G + saturation, B, 0, 0,
                    R, G, B + saturation, 0, 0,
                    0, 0, 0, 1, 0
                };

                using var colorFilter = SKColorFilter.CreateColorMatrix(colorMatrix);
                using var colorImageFilter = SKImageFilter.CreateColorFilter(colorFilter);

                if (paint.ImageFilter == null) paint.ImageFilter = colorImageFilter;
                else
                {
                    using var compose = SKImageFilter.CreateCompose(paint.ImageFilter, colorImageFilter);
                    paint.ImageFilter = compose;
                }
            }

            if (brightness != 1 && opacity != 0)
            {
                float[] colorMatrix = new float[]
                {
                    1 * brightness, 0, 0, 0, 0,
                    0, 1 * brightness, 0, 0, 0,
                    0, 0, 1 * brightness, 0, 0,
                    0, 0, 0, 1, 0
                };

                using var colorFilter = SKColorFilter.CreateColorMatrix(colorMatrix);
                using var colorImageFilter = SKImageFilter.CreateColorFilter(colorFilter);

                if (paint.ImageFilter == null) paint.ImageFilter = colorImageFilter;
                else
                {
                    using var compose = SKImageFilter.CreateCompose(paint.ImageFilter, colorImageFilter);
                    paint.ImageFilter = compose;
                }
            }

            if (dropShadow.radius != 0 && dropShadow.color.Alpha != 0)
            {
                using var dropShadowFilter = SKImageFilter.CreateDropShadow(dropShadow.offset.x, dropShadow.offset.y, dropShadow.radius, dropShadow.radius, dropShadow.color);

                if (paint.ImageFilter == null) paint.ImageFilter = dropShadowFilter;
                else
                {
                    using var compose = SKImageFilter.CreateCompose(paint.ImageFilter, dropShadowFilter);
                    paint.ImageFilter = compose;
                }

                for (int o = 0; o < dropShadow.overdraw; o++)
                {
                    using var compose = SKImageFilter.CreateCompose(paint.ImageFilter, dropShadowFilter);
                    paint.ImageFilter = compose;
                }
            }

            paint.Color = SKColors.White.WithAlpha((byte)(opacity * 255));
            return paint;
        }

        public bool AreEffectsApplied(bool selfAffecting = false)
        {
            float blurRadius = BlurRadius.CachedValue;
            float saturation = Saturation.CachedValue;
            float brightness = Brightness.CachedValue;
            float opacity = Opacity.CachedValue;
            float selfopacity = SelfOpacity.CachedValue;

            return
                opacity != 1f ||
                blurRadius != 0f ||
                saturation != 1f ||
                brightness != 1f ||
                (DropShadow.CachedValue.color.Alpha != 0 && DropShadow.CachedValue.radius != 0) ||
                (selfAffecting && selfopacity != 1f);
        }

        internal override float LayerSpread
        {
            get
            {
                float spread = BlurRadius.CachedValue * 3;
                var shadow = DropShadow.CachedValue;
                if (shadow.radius != 0 && shadow.color.Alpha != 0)
                    spread += shadow.radius * 3 + MathF.Max(MathF.Abs(shadow.offset.x), MathF.Abs(shadow.offset.y));
                return spread;
            }
        }

        public int GetPadding()
        {
            return (int)MathF.Max(BlurRadius.CachedValue, 0);
        }

        public void OnInternalStateChanged<T>(T value)
        {
            _valuesChanged = true;
            if (Owner != null) Owner.RedrawSubtree = true; // The effects apply to all children too
            Owner?.Invalidate(UIObject.Invalidation.SurfaceDirty);
        }
    }
}