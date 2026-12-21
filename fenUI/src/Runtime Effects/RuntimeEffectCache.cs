using System.Collections.Concurrent;
using FenUISharp.Logging;
using SkiaSharp;

namespace FenUISharp.RuntimeEffects
{
    public static class RuntimeEffectCache
    {
        private static readonly ConcurrentDictionary<string, SKRuntimeEffect?> _shaders = new();

        public static SKRuntimeEffect? GetShader(string sksl)
        {
            return _shaders.GetOrAdd(sksl, src =>
            {
                var effect = SKRuntimeEffect.CreateShader(src, out var err);
                if (effect == null)
                    FLogger.Error($"Shader compilation failed: {err}");
                return effect;
            });
        }
    }
}
