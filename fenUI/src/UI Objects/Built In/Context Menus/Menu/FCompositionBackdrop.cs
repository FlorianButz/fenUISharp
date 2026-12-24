using System.Numerics;
using System.Runtime.InteropServices;
using Windows.UI.Composition;
using WinCompositor = Windows.UI.Composition.Compositor;
using Windows.UI.Composition.Desktop;

namespace FenUISharp.Objects.Menus
{
    internal sealed class FCompositionBackdrop : IDisposable
    {
        [ThreadStatic]
        private static IntPtr _dispatcherQueueController;

        private WinCompositor? _compositor;
        private DesktopWindowTarget? _target;
        private ContainerVisual? _root;
        private SpriteVisual? _backdropVisual;
        private CompositionRoundedRectangleGeometry? _clipGeometry;
        private CompositionBrush? _brush;

        public static bool IsSupported => Environment.OSVersion.Version.Build >= 18362;

        private FCompositionBackdrop() { }

        /// <summary>
        /// Creates the backdrop for a window. Must be called on the window's thread
        /// </summary>
        public static FCompositionBackdrop? TryCreate(IntPtr hwnd, out string? error)
        {
            error = null;
            if (!IsSupported)
            {
                error = "Requires Windows 10 1903 or newer";
                return null;
            }

            var backdrop = new FCompositionBackdrop();
            try
            {
                EnsureDispatcherQueue();

                backdrop._compositor = new WinCompositor();
                backdrop._target = CreateDesktopWindowTarget(backdrop._compositor, hwnd, isTopmost: false);

                backdrop._root = backdrop._compositor.CreateContainerVisual();
                backdrop._root.RelativeSizeAdjustment = Vector2.One;
                backdrop._target.Root = backdrop._root;

                backdrop._brush = backdrop._compositor.CreateHostBackdropBrush();

                backdrop._backdropVisual = backdrop._compositor.CreateSpriteVisual();
                backdrop._backdropVisual.Brush = backdrop._brush;

                backdrop._clipGeometry = backdrop._compositor.CreateRoundedRectangleGeometry();
                backdrop._backdropVisual.Clip = backdrop._compositor.CreateGeometricClip(backdrop._clipGeometry);

                backdrop._root.Children.InsertAtTop(backdrop._backdropVisual);
                return backdrop;
            }
            catch (Exception e)
            {
                error = e.Message;
                backdrop.Dispose();
                return null;
            }
        }

        /// <summary>
        /// Sets the blurred area in physical window pixels
        /// </summary>
        public void SetShape(float x, float y, float width, float height, float cornerRadius)
        {
            if (_backdropVisual == null || _clipGeometry == null) return;

            _backdropVisual.Offset = new Vector3(x, y, 0);
            _backdropVisual.Size = new Vector2(width, height);
            _clipGeometry.Size = new Vector2(width, height);
            _clipGeometry.CornerRadius = new Vector2(cornerRadius, cornerRadius);
        }

        public void SetOpacity(float opacity)
        {
            if (_backdropVisual != null) _backdropVisual.Opacity = Math.Clamp(opacity, 0f, 1f);
        }

        public void Dispose()
        {
            try
            {
                _backdropVisual?.Dispose();
                _clipGeometry?.Dispose();
                _brush?.Dispose();
                _root?.Dispose();
                _target?.Dispose();
                _compositor?.Dispose();
            }
            catch { /* Window is already gone, nothing left to release */ }

            _backdropVisual = null;
            _clipGeometry = null;
            _brush = null;
            _root = null;
            _target = null;
            _compositor = null;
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
