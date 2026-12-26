using FenUISharp.Logging;
using SkiaSharp;
using Vortice.Direct3D12;

namespace FenUISharp
{
    public class FAdditionalSurface : AuditedDisposable
    {
        public SKSurface SkiaSurface { get; private set; }
        public ID3D12Resource Texture { get; private set; }
        public GRD3DTextureResourceInfo ResourceInfo { get; private set; }
        public GRBackendTexture BackendTexture { get; private set; }
        public SKImageInfo Info { get; private set; }
        public bool WasRebuilt { get; private set; }

        internal bool _disposed;

        /// <summary>
        /// Keeps the whole GRContext alive, so it's released together with the surface
        /// </summary>
        internal SKImage? Snapshot { get; set; }

        internal WindowRenderResources? Owner { get; init; }

        public FAdditionalSurface(
            SKSurface s,
            ID3D12Resource d,
            GRD3DTextureResourceInfo r,
            GRBackendTexture t,
            SKImageInfo info)
        {
            this.SkiaSurface = s;
            this.Texture = d;
            this.ResourceInfo = r;
            this.BackendTexture = t;

            this.Info = info;

            FResourceCounter.textureCount++;
            FResourceCounter.surfaceCount++;
        }

        internal void RebuildSurface()
        {
            if (_disposed)
            {
                FLogger.Error("Trying to rebuild disposed surface.");
                return;
            }

            ReleaseTextures();

            var resources = Owner ?? FContext.GetCurrentWindowResources();
            if (resources == null)
            {
                FLogger.Error("Trying to rebuild surface without window resources.");
                return;
            }

            var parts = resources.CreateAdditionalParts(Info);
            SkiaSurface = parts.Item1;
            Texture = parts.Item2;
            ResourceInfo = parts.Item3;
            BackendTexture = parts.Item4;

            WasRebuilt = true;
            FResourceCounter.textureCount++;
        }

        public bool RemoveRebuiltFlag()
            => WasRebuilt = false;

        public bool IsValid()
        {
            if (_disposed)
                return false;
            if (SkiaSurface == null || SkiaSurface.Context.IsAbandoned)
                return false;
            if (Info.Height == 0 || Info.Width == 0)
                return false;

            return true;
        }

        protected override void OnDispose()
        {
            if (_disposed) return;
            _disposed = true;

            ReleaseTextures();
            FResourceCounter.surfaceCount--;

            try { (Owner ?? FContext.GetCurrentWindowResources())?.DisposeSurface(this); }
            catch { }
        }

        private void ReleaseTextures()
        {
            if (SkiaSurface == null && Texture == null) return;

            Snapshot?.Dispose();
            Snapshot = null;

            SkiaSurface?.Dispose();
            SkiaSurface = null!;

            Texture?.Dispose();
            Texture = null!;

            ResourceInfo?.Dispose();
            ResourceInfo = null!;

            BackendTexture?.Dispose();
            BackendTexture = null!;
            FResourceCounter.textureCount--;
        }
    }
}
