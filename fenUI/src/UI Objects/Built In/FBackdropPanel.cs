using FenUISharp.Behavior;
using FenUISharp.Materials;
using FenUISharp.Mathematics;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// A translucent panel with a live blurred backdrop, similar to the vibrancy views on macOS.
    /// Behaves like any other panel: it can be moved, scaled, faded, be put anywhere in the tree and contain any children
    /// </summary>
    public class FBackdropPanel : FPanel
    {
        /// <summary>
        /// Blur settings
        /// </summary>
        public BackdropComponent Backdrop { get; }

        /// <param name="tint">Color on top of the blur, should be translucent. Uses the surface color of the theme by default</param>
        public FBackdropPanel(Func<Vector2>? position = null, Func<Vector2>? size = null, float? cornerRadius = null,
            Func<SKColor>? tint = null, BackdropSource source = BackdropSource.Everything) : base(position, size, cornerRadius)
        {
            Backdrop = new(this, source);

            var material = new BackdropMaterial();
            if (tint != null) material.Tint = tint;
            RenderMaterial.Value = () => material;
        }
    }
}
