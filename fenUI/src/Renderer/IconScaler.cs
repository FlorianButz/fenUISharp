using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using FenUISharp.Mathematics;
using SkiaSharp;

namespace FenUISharp
{
    /// <summary>
    /// Scales images down to the exact amount of pixels they cover. Sampling a large image with mipmaps
    /// mixes two sizes that both don't fit, which is visible on small icons
    /// </summary>
    internal static class IconScaler
    {
        public const int MaxSize = 128;
        private const int MaxCachedSizes = 6;

        private static readonly ConditionalWeakTable<SKImage, ConcurrentDictionary<(int, int), SKImage>> _cache = new();

        /// <summary>
        /// Null if the image doesn't have to be scaled down, or can't be
        /// </summary>
        public static SKImage? Get(SKImage image, int width, int height)
        {
            if (width <= 0 || height <= 0 || width > MaxSize || height > MaxSize) return null;
            if (image.Width < width || image.Height < height || (image.Width == width && image.Height == height)) return null;
            if (image.IsTextureBacked) return null;

            var sizes = _cache.GetValue(image, _ => new());
            if (sizes.TryGetValue((width, height), out var cached)) return cached;

            var scaled = Scale(image, width, height);
            if (scaled == null) return null;

            if (sizes.Count >= MaxCachedSizes) sizes.Clear(); // Might still be in use, so leave disposing to the GC
            sizes[(width, height)] = scaled;
            return scaled;
        }

        private static SKImage? Scale(SKImage image, int width, int height)
        {
            var source = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
            try
            {
                if (!image.ReadPixels(source.Info, source.GetPixels(), source.RowBytes, 0, 0)) return null;

                // Halving is exact and fast, so get close to the target first
                while (source.Width % 2 == 0 && source.Height % 2 == 0 && source.Width >= width * 4 && source.Height >= height * 4)
                {
                    var half = new SKBitmap(new SKImageInfo(source.Width / 2, source.Height / 2, SKColorType.Rgba8888, SKAlphaType.Premul));
                    source.ScalePixels(half, new SKSamplingOptions(SKFilterMode.Linear));
                    source.Dispose();
                    source = half;
                }

                using var target = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
                Resample(source, target);
                return SKImage.FromBitmap(target);
            }
            finally { source.Dispose(); }
        }

        private static void Resample(SKBitmap source, SKBitmap target)
        {
            int sw = source.Width, sh = source.Height, tw = target.Width, th = target.Height;
            var columns = CreateWeights(sw, tw);
            var rows = CreateWeights(sh, th);
            var pixels = source.GetPixelSpan();
            var temp = new float[tw * sh * 4];

            for (int y = 0; y < sh; y++)
                for (int x = 0; x < tw; x++)
                {
                    var (start, weights) = columns[x];
                    for (int c = 0; c < 4; c++)
                    {
                        float sum = 0;
                        for (int i = 0; i < weights.Length; i++) sum += pixels[y * source.RowBytes + (start + i) * 4 + c] * weights[i];
                        temp[(y * tw + x) * 4 + c] = sum;
                    }
                }

            var result = new byte[target.RowBytes * th];
            for (int y = 0; y < th; y++)
            {
                var (start, weights) = rows[y];
                for (int x = 0; x < tw; x++)
                {
                    float alpha = 255;
                    for (int c = 3; c >= 0; c--)
                    {
                        float sum = 0;
                        for (int i = 0; i < weights.Length; i++) sum += temp[((start + i) * tw + x) * 4 + c] * weights[i];

                        // Premultiplied colors can't be brighter than their alpha
                        sum = RMath.Clamp(MathF.Round(sum), 0, alpha);
                        if (c == 3) alpha = sum;
                        result[y * target.RowBytes + x * 4 + c] = (byte)sum;
                    }
                }
            }
            System.Runtime.InteropServices.Marshal.Copy(result, 0, target.GetPixels(), result.Length);
        }

        // Lanczos with two lobes
        private static (int start, float[] weights)[] CreateWeights(int source, int target)
        {
            float ratio = source / (float)target, radius = 2 * ratio;
            var result = new (int, float[])[target];

            for (int i = 0; i < target; i++)
            {
                float center = (i + 0.5f) * ratio;
                int start = Math.Max(0, (int)MathF.Floor(center - radius)), end = Math.Min(source, (int)MathF.Ceiling(center + radius));
                var weights = new float[end - start];
                float sum = 0;
                for (int k = 0; k < weights.Length; k++)
                {
                    float x = MathF.Abs(start + k + 0.5f - center) / ratio;
                    weights[k] = x < 1e-4f ? 1 : x >= 2 ? 0 : Sinc(x) * Sinc(x / 2);
                    sum += weights[k];
                }
                for (int k = 0; k < weights.Length; k++) weights[k] /= sum;
                result[i] = (start, weights);
            }
            return result;
        }

        private static float Sinc(float x) => MathF.Sin(MathF.PI * x) / (MathF.PI * x);
    }
}
