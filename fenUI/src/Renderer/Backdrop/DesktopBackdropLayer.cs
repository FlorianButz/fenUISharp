using System.Numerics;
using System.Runtime.InteropServices;
using FenUISharp.Logging;
using FenUISharp.Native;
using SkiaSharp;
using Windows.UI.Composition;
using WinCompositor = Windows.UI.Composition.Compositor;
using Windows.UI.Composition.Desktop;

namespace FenUISharp.Backdrop
{
    /// <summary>
    /// A composition tree below the content of a window. It shows the blurred desktop (including all other windows)
    /// in any number of freely shaped regions. The blur is done by the DWM, so it's always live and doesn't
    /// require the window to render. Has to be used on the window's thread only
    /// </summary>
    internal sealed class DesktopBackdropLayer : IDisposable
    {
        [ThreadStatic]
        private static IntPtr _dispatcherQueueController;

        private WinCompositor? _compositor;
        private DesktopWindowTarget? _target;
        private ContainerVisual? _root;

        private readonly List<Region> _regions = new();
        private float _opacity = 1;

        // One factory for each combination of color settings, the blur radius is a property of the brushes
        private readonly Dictionary<(float saturation, float brightness), CompositionEffectFactory> _factories = new();

        /// <summary>
        /// DWMWA_USE_HOSTBACKDROPBRUSH was added with Windows 11, the brush is just black without it
        /// </summary>
        public static bool IsSupported => Environment.OSVersion.Version.Build >= 22000;

        private static Windows.UI.ViewManagement.UISettings? _uiSettings;
        private static volatile bool _transparencyEnabled = true;
        private static readonly object _settingsLock = new();

        /// <summary>
        /// False if the system doesn't support it or the user disabled transparency effects
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                if (!IsSupported) return false;
                if (_uiSettings == null) InitializeSettings();
                return _transparencyEnabled;
            }
        }

        private static void InitializeSettings()
        {
            lock (_settingsLock)
            {
                if (_uiSettings != null) return;

                var settings = new Windows.UI.ViewManagement.UISettings();
                _transparencyEnabled = settings.AdvancedEffectsEnabled;
                settings.AdvancedEffectsEnabledChanged += (s, _) =>
                {
                    _transparencyEnabled = s.AdvancedEffectsEnabled;
                    foreach (var window in FenUI.GetActiveInstancesSnapshot())
                        window.LogicDispatcher.Invoke(window.FullRedraw);
                };
                _uiSettings = settings;
            }
        }

        private DesktopBackdropLayer() { }

        /// <summary>
        /// Creates the layer for a window. Must be called on the window's thread
        /// </summary>
        public static DesktopBackdropLayer? TryCreate(IntPtr hwnd, out string? error)
        {
            error = null;
            if (!IsAvailable)
            {
                error = IsSupported ? "Transparency effects are disabled" : "Requires Windows 11";
                return null;
            }

            var layer = new DesktopBackdropLayer();
            try
            {
                EnsureDispatcherQueue();

                int enabled = 1;
                Marshal.ThrowExceptionForHR(Win32APIs.DwmSetWindowAttribute(hwnd, 17 /* DWMWA_USE_HOSTBACKDROPBRUSH */, ref enabled, sizeof(int)));

                layer._compositor = new WinCompositor();
                layer._target = CreateDesktopWindowTarget(layer._compositor, hwnd, isTopmost: false);

                layer._root = layer._compositor.CreateContainerVisual();
                layer._root.RelativeSizeAdjustment = Vector2.One;
                layer._target.Root = layer._root;
                return layer;
            }
            catch (Exception e)
            {
                error = e.Message;
                layer.Dispose();
                return null;
            }
        }

        public Region? CreateRegion()
        {
            if (_compositor == null || _root == null) return null;
            var region = new Region(this, _compositor, _root);
            _regions.Add(region);
            return region;
        }

        /// <summary>
        /// Opacity of the whole layer, multiplied with the one of each region
        /// </summary>
        public void SetOpacity(float opacity)
        {
            _opacity = opacity;
            foreach (var region in _regions) region.UpdateOpacity();
        }

        /// <summary>
        /// Scales the whole layer around a point in physical window pixels
        /// </summary>
        public void SetTransformScale(Mathematics.Vector2 scale, Mathematics.Vector2 center)
        {
            if (_root == null) return;
            _root.CenterPoint = new Vector3(center.x, center.y, 0);
            _root.Scale = new Vector3(scale.x, scale.y, 1);
        }

        private CompositionEffectBrush CreateBrush(float blurRadius, float saturation, float brightness)
        {
            if (!_factories.TryGetValue((saturation, brightness), out var factory))
            {
                var blur = CompositionInterop.CreateBlur("Blur", blurRadius, new CompositionEffectSourceParameter("Backdrop"));
                var graph = CompositionInterop.CreateColorMatrix("Color", GetColorMatrix(saturation, brightness, true), blur);

                factory = _compositor!.CreateEffectFactory(graph, new[] { "Blur.BlurAmount" });

                // Only needed for animated colors, don't let it grow forever
                if (_factories.Count >= 8)
                {
                    foreach (var old in _factories.Values) old.Dispose();
                    _factories.Clear();
                }
                _factories[(saturation, brightness)] = factory;
            }

            var brush = factory.CreateBrush();
            brush.SetSourceParameter("Backdrop", _compositor!.CreateHostBackdropBrush());
            brush.Properties.InsertScalar("Blur.BlurAmount", blurRadius);
            return brush;
        }

        /// <summary>
        /// Used for both the desktop and the window blur, so they look the same
        /// </summary>
        /// <param name="d2dLayout">Skia uses one row per output channel (4x5), D2D one row per input channel (5x4)</param>
        internal static float[] GetColorMatrix(float saturation, float brightness, bool d2dLayout)
        {
            float r = 0.2126f * (1 - saturation), g = 0.7152f * (1 - saturation), b = 0.0722f * (1 - saturation);
            float s = saturation, l = brightness;

            return d2dLayout
                ? [
                    (r + s) * l, r * l, r * l, 0,
                    g * l, (g + s) * l, g * l, 0,
                    b * l, b * l, (b + s) * l, 0,
                    0, 0, 0, 1,
                    0, 0, 0, 0]
                : [
                    (r + s) * l, g * l, b * l, 0, 0,
                    r * l, (g + s) * l, b * l, 0, 0,
                    r * l, g * l, (b + s) * l, 0, 0,
                    0, 0, 0, 1, 0];
        }

        public void Dispose()
        {
            try
            {
                foreach (var factory in _factories.Values) factory.Dispose();
                _factories.Clear();
                _root?.Dispose();
                _target?.Dispose();
                _compositor?.Dispose();
            }
            catch { /* Window is already gone, nothing left to release */ }

            _root = null;
            _target = null;
            _compositor = null;
        }

        /// <summary>
        /// A single blurred area. Everything is in physical window pixels
        /// </summary>
        internal sealed class Region : IDisposable
        {
            private readonly DesktopBackdropLayer _layer;
            private readonly WinCompositor _compositor;
            private readonly ContainerVisual _root;

            private readonly ContainerVisual _clipVisual;
            private readonly SpriteVisual _visual;
            private CompositionEffectBrush? _brush;

            private float _saturation, _brightness, _blurRadius;
            private SKPoint[]? _shapePoints;
            private SKRect? _clip;
            private float _opacity = 1;
            private bool _isDisposed;

            internal Region(DesktopBackdropLayer layer, WinCompositor compositor, ContainerVisual root)
            {
                _layer = layer;
                _compositor = compositor;
                _root = root;

                _clipVisual = compositor.CreateContainerVisual();
                _clipVisual.RelativeSizeAdjustment = Vector2.One;
                _visual = compositor.CreateSpriteVisual();
                _clipVisual.Children.InsertAtTop(_visual);
                _root.Children.InsertAtTop(_clipVisual);
                UpdateOpacity();
            }

            public void SetEffect(float blurRadius, float saturation, float brightness)
            {
                blurRadius = Math.Clamp(blurRadius, 0, 250); // Limits of the D2D effect

                if (_brush == null || saturation != _saturation || brightness != _brightness)
                {
                    var brush = _layer.CreateBrush(blurRadius, saturation, brightness);
                    _visual.Brush = brush;
                    _brush?.Dispose();
                    _brush = brush;
                }
                else if (blurRadius != _blurRadius)
                    _brush.Properties.InsertScalar("Blur.BlurAmount", blurRadius);

                _blurRadius = blurRadius;
                _saturation = saturation;
                _brightness = brightness;
            }

            /// <param name="path">The shape of the region</param>
            /// <param name="clip">Additional clip, e.g. a scroll area the region is in</param>
            public void SetShape(SKPath path, SKRect? clip = null)
            {
                // The path itself is only replaced if the shape changes, moving it is a lot cheaper
                var bounds = path.TightBounds;
                _visual.Offset = new Vector3(bounds.Left, bounds.Top, 0);

                using var relative = new SKPath(path);
                relative.Transform(SKMatrix.CreateTranslation(-bounds.Left, -bounds.Top));

                var points = relative.Points;
                if (!IsSameShape(points))
                {
                    _shapePoints = points;
                    _visual.Size = new Vector2(bounds.Width, bounds.Height);

                    var compositionPath = new CompositionPath(CompositionInterop.CreateGeometry(relative));
                    var oldClip = _visual.Clip;
                    _visual.Clip = _compositor.CreateGeometricClip(_compositor.CreatePathGeometry(compositionPath));
                    oldClip?.Dispose();
                }

                if (clip != _clip)
                {
                    _clip = clip;
                    var oldClip = _clipVisual.Clip;
                    if (clip is SKRect rect)
                    {
                        var geometry = _compositor.CreateRectangleGeometry();
                        geometry.Offset = new Vector2(rect.Left, rect.Top);
                        geometry.Size = new Vector2(rect.Width, rect.Height);
                        _clipVisual.Clip = _compositor.CreateGeometricClip(geometry);
                    }
                    else _clipVisual.Clip = null;
                    oldClip?.Dispose();
                }
            }

            private bool IsSameShape(SKPoint[] points)
            {
                if (_shapePoints == null || _shapePoints.Length != points.Length) return false;
                for (int i = 0; i < points.Length; i++)
                    if (MathF.Abs(points[i].X - _shapePoints[i].X) > 0.01f || MathF.Abs(points[i].Y - _shapePoints[i].Y) > 0.01f) return false;
                return true;
            }

            public void SetOpacity(float opacity)
            {
                _opacity = Math.Clamp(opacity, 0f, 1f);
                UpdateOpacity();
            }

            internal void UpdateOpacity()
            {
                float opacity = _opacity * _layer._opacity;
                if (_visual.Opacity != opacity) _visual.Opacity = opacity;
                if (_visual.IsVisible != opacity > 0) _visual.IsVisible = opacity > 0; // The DWM skips hidden visuals completely
            }

            public void Dispose()
            {
                if (_isDisposed) return;
                _isDisposed = true;
                _layer._regions.Remove(this);
                try
                {
                    _root.Children.Remove(_clipVisual);
                    _visual.Dispose();
                    _clipVisual.Dispose();
                    _brush?.Dispose();
                }
                catch { /* The layer was disposed first */ }
            }
        }

        #region Interop

        [StructLayout(LayoutKind.Sequential)]
        private struct DispatcherQueueOptions
        {
            public int dwSize;
            public int threadType;     // DQTYPE_THREAD_CURRENT = 2
            public int apartmentType;  // DQTAT_COM_STA = 2
        }

        [DllImport("CoreMessaging.dll")]
        private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr dispatcherQueueController);

        private static void EnsureDispatcherQueue()
        {
            if (_dispatcherQueueController != IntPtr.Zero) return;
            if (Windows.System.DispatcherQueue.GetForCurrentThread() != null) return;

            var options = new DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
                threadType = 2,
                apartmentType = 2
            };

            int hr = CreateDispatcherQueueController(options, out _dispatcherQueueController);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }

        private static readonly Guid IID_ICompositorDesktopInterop = new("29E691FA-4567-4DCA-B319-D0F207EB6807");

        private static unsafe DesktopWindowTarget CreateDesktopWindowTarget(WinCompositor compositor, IntPtr hwnd, bool isTopmost)
        {
            // ICompositorDesktopInterop is a classic COM interface, call it through its vtable:
            // IUnknown (3 slots), CreateDesktopWindowTarget (slot 3), EnsureOnThread (slot 4)
            IntPtr unknown = ((WinRT.IWinRTObject)compositor).NativeObject.ThisPtr;

            Guid iid = IID_ICompositorDesktopInterop;
            int hr = Marshal.QueryInterface(unknown, in iid, out IntPtr interop);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);

            try
            {
                var vtable = *(IntPtr**)interop;
                var createTarget = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int, IntPtr*, int>)vtable[3];

                IntPtr targetPtr;
                hr = createTarget(interop, hwnd, isTopmost ? 1 : 0, &targetPtr);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);

                try { return DesktopWindowTarget.FromAbi(targetPtr); }
                finally { Marshal.Release(targetPtr); }
            }
            finally
            {
                Marshal.Release(interop);
            }
        }

        #endregion
    }
}
