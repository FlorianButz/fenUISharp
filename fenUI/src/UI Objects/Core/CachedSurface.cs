using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Objects;
using FenUISharp.RuntimeEffects;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public class CachedSurface(Action<SKCanvas?> DrawAction) : IDisposable
    {
        private FAdditionalSurface? _cachedSurface;
        private SKImageInfo? _cachedImageInfo;

        // Belongs to the surface, so it can't outlive it
        private SKImage? _cachedSnapshot
        {
            get => _cachedSurface?.Snapshot;
            set { if (_cachedSurface != null) _cachedSurface.Snapshot = value; }
        }

        // The surface is still usable, but its content is outdated
        private bool _contentDirty;
        private int _initialSaveCount;

        // Everything in pixels of the surface. The padding is a whole number, so the content starts exactly on a pixel
        private SKPoint quality = new(1, 1);
        private SKPointI pixelPadding;

        public bool LockInvalidation { get; set; } = false;

        /// <summary>
        /// Always draws a snapshot of the surface at its exact position, even if the object isn't moving. Otherwise that only happens during animations
        /// </summary>
        public bool UseSnapshotBlit { get; set; } = false;

        private readonly object _drawLock = new();

        public bool TryGetSurface(out SKSurface surface)
        {
            if (_cachedSurface == null || !_cachedSurface.IsValid()) { surface = null!; return false; }
            surface = _cachedSurface.SkiaSurface;
            return true;
        }

        private SKSurface? CreateSurface()
        {
            if (_cachedImageInfo == null)
            {
                FLogger.Error("InvalidateSurface has to be called before surface is created");
                return null;
            }
            
            if (!FContext.IsValidContext())
            {
                FLogger.Error("Invalid FenUISharp window context.");
                return null;
            }

            if (_cachedImageInfo.Value.Width == 0 || _cachedImageInfo.Value.Height == 0)
            {
                FLogger.Error("Invalid surface size.");
                return null;
            }

            _cachedSurface = FContext.GetCurrentWindow().RenderResources?.CreateAdditional(_cachedImageInfo.Value);

            if (_cachedSurface != null && _cachedSurface.SkiaSurface != null)
                FinalizeSurface(_cachedSurface.SkiaSurface);

            return _cachedSurface?.SkiaSurface;
        }

        private void FinalizeSurface(SKSurface surface)
        {
            // Everything the draw action changes on the canvas can be reverted to this state if the surface is used again
            _initialSaveCount = surface.Canvas.Save();
            surface.Canvas.Translate(pixelPadding.X, pixelPadding.Y);
            surface.Canvas.Scale(quality.X, quality.Y);
        }

        /// <summary>
        /// Draw the Draw Action to the surface / or returns cached surface. Applies post processing only if cached surface is invalidated
        /// </summary>
        /// <param name="effectChain"></param>
        /// <returns></returns>
        public SKSurface? Draw(PostProcessChain? effectChain = null)
        {
            lock (_drawLock)
            {
                if (_cachedSurface != null && _cachedSurface.IsValid() && !_cachedSurface.WasRebuilt && !_contentDirty)
                    return _cachedSurface.SkiaSurface;
                else
                {
                    if (_cachedImageInfo?.Width == 0 || _cachedImageInfo?.Height == 0)
                        return null;

                    SKSurface? surface = _cachedSurface?.SkiaSurface;
                    if (_cachedSurface == null || !_cachedSurface.IsValid())
                    {
                        _cachedSurface?.Dispose();

                        surface = CreateSurface();
                        if (surface == null)
                            return null;
                    }
                    else if (!_cachedSurface.WasRebuilt)
                    {
                        // Same size as before, so there's no need for a new texture. The snapshot has
                        // to be released first, otherwise Skia copies the texture to keep it intact
                        _cachedSnapshot?.Dispose();
                        _cachedSnapshot = null;

                        surface!.Canvas.RestoreToCount(_initialSaveCount);
                        surface.Canvas.Clear(SKColors.Transparent);
                        FinalizeSurface(surface);
                    }
                    else
                    {
                        // The surface has been rebuilt and is blank
                        FinalizeSurface(_cachedSurface.SkiaSurface);
                        _cachedSurface.RemoveRebuiltFlag();
                    }

                    _contentDirty = false;

                    var ppInfo = new PPInfo()
                    {
                        source = surface,
                        target = surface,
                        sourceInfo = _cachedImageInfo ?? new()
                    };

                    if (effectChain != null && surface != null) effectChain.OnBeforeRender(ppInfo);

                    DrawAction?.Invoke(surface?.Canvas);

                    if (effectChain != null && surface != null) effectChain.OnAfterRender(ppInfo);
                    if (effectChain != null && surface != null) effectChain.OnLateAfterRender(ppInfo);

                    _cachedSnapshot?.Dispose();
                    _cachedSnapshot = null;

                    return surface;
                }
            }
        }

        /// <summary>
        /// Draws the surface to the origin of the target's current matrix
        /// </summary>
        /// <param name="isMoving">Positions the surface at fractions of a pixel. If false, it is aligned to the pixels of the target if possible</param>
        public void DrawFullChainToTarget(SKCanvas target, SKRect targetRect, SKPaint paint, PostProcessChain? effectChain = null, bool isMoving = false)
        {
            // Rendering offscreen
            Draw(effectChain);

            if (_cachedSurface == null || !_cachedSurface.IsValid()) return;

            var info = _cachedSurface.Info;
            var matrix = target.TotalMatrix;
            float scaleX = matrix.ScaleX / quality.X, scaleY = matrix.ScaleY / quality.Y; // Pixels on screen per pixel of the surface
            bool alwaysExact = UseSnapshotBlit || FenUI.Flags.Contains("force_snapshotblit");

            // The surface can be up to a pixel off because its size was rounded
            bool isSameSize = Transform.IsAxisAligned(matrix)
                && MathF.Abs(scaleX - 1) * info.Width < 0.75f && MathF.Abs(scaleY - 1) * info.Height < 0.75f;

            float x = Transform.RoundToPixel(matrix.TransX), y = Transform.RoundToPixel(matrix.TransY);
            bool isOnPixel = MathF.Abs(x - matrix.TransX) < 0.02f && MathF.Abs(y - matrix.TransY) < 0.02f;

            if (isSameSize && (isOnPixel || (!isMoving && !alwaysExact)))
            {
                // Copies the pixels as they are
                int save = target.Save();
                target.SetMatrix(SKMatrix.Identity);
                target.DrawSurface(_cachedSurface.SkiaSurface, new SKPoint(x - pixelPadding.X, y - pixelPadding.Y), paint);
                target.RestoreToCount(save);

                if (!isMoving && !alwaysExact)
                {
                    _cachedSnapshot?.Dispose();
                    _cachedSnapshot = null;
                }
                return;
            }

            // The snapshot is a copy of the texture, so it's only created if it's actually needed
            _cachedSnapshot ??= _cachedSurface.SkiaSurface.Snapshot();

            // A cubic filter keeps most of the sharpness between two pixels, so moving text doesn't flicker between sharp and blurry
            float minScale = MathF.Min(MathF.Abs(scaleX), MathF.Abs(scaleY));
            var sampling = Transform.IsAxisAligned(matrix) && minScale < 0.7f
                ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
                : new SKSamplingOptions(SKCubicResampler.CatmullRom);

            target.DrawImage(_cachedSnapshot, SKRect.Create(
                -pixelPadding.X / quality.X, -pixelPadding.Y / quality.Y,
                info.Width / quality.X, info.Height / quality.Y), sampling, paint);
        }

        public static (SKPoint scale, SKPoint offset) GetTransformationsForTargetRect(
            SKRect sourceRect,
            SKRect targetRect,
            bool preserveAspect = true,
            bool center = true)
        {
            float scaleX = targetRect.Width / sourceRect.Width;
            float scaleY = targetRect.Height / sourceRect.Height;

            if (preserveAspect)
            {
                float uniformScale = Math.Min(scaleX, scaleY);
                scaleX = scaleY = uniformScale;
            }

            float offsetX = targetRect.Left;
            float offsetY = targetRect.Top;

            if (center)
            {
                offsetX += (targetRect.Width - sourceRect.Width * scaleX) / 2f;
                offsetY += (targetRect.Height - sourceRect.Height * scaleY) / 2f;
            }

            return (new SKPoint(scaleX, scaleY), new SKPoint(offsetX, offsetY));
        }

        public SKImage? CaptureSurfaceRegion(SKRect region, float quality = 0.5f)
        {
            if (_cachedSurface == null || !_cachedSurface.IsValid())
                return null;

            Compositor.Dump(_cachedSurface.SkiaSurface.Snapshot(), "buffer_surf_whole");

            var snapshot = _cachedSurface.SkiaSurface.Snapshot(new SKRectI((int)region.Left, (int)region.Top, (int)region.Right, (int)region.Bottom));
            var scaled = RMath.CreateLowResImage(snapshot, RMath.Clamp(quality, 0.01f, 1f), FenUISharp.SkiaDirectCompositionContext.SamplingOptions);
            snapshot?.Dispose();

            Compositor.Dump(scaled, "buffer_cropped_scaled");

            return scaled;
        }

        public void InvalidateSurface(SKRect dimensions, float quality, int padding)
            => InvalidateSurface(dimensions, new Vector2(quality, quality), padding, false);

        /// <param name="roundSize">Changes the scale slightly, so the content covers a whole number of pixels</param>
        internal void InvalidateSurface(SKRect dimensions, Vector2 scale, int padding, bool roundSize)
        {
            lock (_drawLock)
            {
                if (LockInvalidation) return;

                float w = Math.Max(0, dimensions.Width);
                float h = Math.Max(0, dimensions.Height);
                float qualityX = RMath.Clamp(scale.x, 0.01f, 8f), qualityY = RMath.Clamp(scale.y, 0.01f, 8f);

                if (roundSize)
                {
                    if (w * qualityX >= 1) qualityX = MathF.Round(w * qualityX) / w;
                    if (h * qualityY >= 1) qualityY = MathF.Round(h * qualityY) / h;
                }

                quality = new(qualityX, qualityY);
                pixelPadding = new((int)MathF.Ceiling(padding * qualityX - 0.01f), (int)MathF.Ceiling(padding * qualityY - 0.01f));

                int width = Math.Max(1, (int)MathF.Ceiling(w * qualityX - 0.01f) + pixelPadding.X * 2);
                int height = Math.Max(1, (int)MathF.Ceiling(h * qualityY - 0.01f) + pixelPadding.Y * 2);

                _cachedImageInfo = new SKImageInfo(width, height);
                _contentDirty = true;

                // Creating a texture is expensive. Animations render into the same size on every frame, so reuse it if possible
                if (_cachedSurface != null && (_cachedSurface.Info.Width != width || _cachedSurface.Info.Height != height))
                {
                    _cachedSnapshot?.Dispose();
                    _cachedSnapshot = null;
                    _cachedSurface.Dispose();
                    _cachedSurface = null;
                }
            }
        }

        public SKImage? GetImage()
        {
            return _cachedSnapshot;
        }

        public void Dispose()
        {
            LockInvalidation = false;
            
            _cachedSnapshot?.Dispose();
            _cachedSurface?.Dispose();

            _cachedSnapshot = null;
            _cachedSurface = null;
        }

        internal void DisposeSurface()
        {
            lock (_drawLock)
            {
                if (LockInvalidation) return;

                _cachedSnapshot?.Dispose();
                _cachedSurface?.Dispose();

                _cachedSnapshot = null;
                _cachedSurface = null;
            }
        }
    }
}