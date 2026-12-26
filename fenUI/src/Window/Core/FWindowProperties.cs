using System.Runtime.InteropServices;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using SkiaSharp;

namespace FenUISharp
{
    public class FWindowProperties : IDisposable
    {
        private WeakReference<FWindow> window { get; set; }
        public FWindow Window { get => window.TryGetTarget(out var target) ? target : throw new Exception("Window not set."); }

        public bool HideWindowOnClose { get; set; } = false; // Only hides the window when pressing the close button

        public bool IsWindowVisible { get => Win32APIs.IsWindowVisible(Window.hWnd); set => ShowWindow(value ? ShowWindowCommand.SW_SHOW : ShowWindowCommand.SW_HIDE); }
        public bool AllowResize { set => SetWindowStyle((int)WindowStyles.WS_THICKFRAME, value); }
        public bool HasSystemMenu { set => SetWindowStyle((int)WindowStyles.WS_SYSMENU, value); }
        public bool AllowMaximize { set => SetWindowStyle((int)WindowStyles.WS_MAXIMIZEBOX, value); }
        public bool AllowMinimize { set => SetWindowStyle((int)WindowStyles.WS_MINIMIZEBOX, value); }

        /// <summary>
        /// Opacity of the whole window from 0 to 1, including the blurred desktop of a <see cref="Objects.FBackdropPanel"/>.
        /// Cheap to animate, the window doesn't render again. Doesn't affect the system border and Mica, and the window still
        /// receives input at 0. Has to be set on the thread of the window
        /// </summary>
        public float Opacity
        {
            get => _opacity;
            set
            {
                value = Math.Clamp(value, 0f, 1f);
                if (_opacity == value) return;
                _opacity = value;
                Window.Surface.ApplyOpacity(value);
            }
        }
        private float _opacity = 1;

        /// <summary>
        /// Scales the finished window around its center, including the blurred desktop of a <see cref="Objects.FBackdropPanel"/>.
        /// Meant for animations: it's as cheap as <see cref="Opacity"/>, but only the picture is scaled. The window keeps its size, so
        /// everything above 1 is cut off at its edges, and input isn't scaled. Use <see cref="FWindow.WindowScale"/> to change the
        /// size of the UI. Doesn't affect the system border and Mica. Has to be set on the thread of the window
        /// </summary>
        public Vector2 TransformScale
        {
            get => _transformScale;
            set
            {
                value = new(MathF.Max(0, value.x), MathF.Max(0, value.y));
                if (_transformScale == value) return;
                _transformScale = value;
                Window.Surface.ApplyTransformScale(value);
            }
        }
        private Vector2 _transformScale = Vector2.One;

        public bool UseMica { set => UpdateMica(value, MicaBackdropType); get => _useMica; }
        private bool _useMica = false;
        public MicaBackdropType MicaBackdropType { get => _micaBackdropType; set => UpdateMica(_useMica, value); }
        private MicaBackdropType _micaBackdropType = MicaBackdropType.MainWindow;

        public bool AlwaysOnTop
        {
            set
            {
                _alwaysOnTop = value;
                Win32APIs.SetWindowPos(Window.hWnd, _alwaysOnTop ? -1 /* HWND_TOPMOST */ : -2 /* HWND_NOTOPMOST */, 0, 0, 0, 0, (uint)SetWindowPosFlags.SWP_NOMOVE | (uint)SetWindowPosFlags.SWP_NOSIZE);
            }
            get => _alwaysOnTop;
        }
        private bool _alwaysOnTop = false;

        public bool ExcludeFromAeroPeek { set { int val = value ? 1 : 0; Win32APIs.DwmSetWindowAttribute(Window.hWnd, 12 /* DWMWA_EXCLUDED_FROM_PEEK */, ref val, sizeof(int)); } }

        public bool TransparentIgnoreClientInteractions { set => UpdateTransparentIgnoreClientInteractions(value); }

        public bool VisibleInTaskbar { get => _taskbarIconVisible; set { HideTaskbarIcon(value); } }
        internal IntPtr _hiddenOwnerWindowHandle = IntPtr.Zero;
        private bool _taskbarIconVisible;

        public bool UseSystemDarkMode { set { _sysDarkMode = value; UpdateSysDarkmode(); } get => _sysDarkMode; }
        private bool _sysDarkMode = false;

        public bool ExcludeFromDesktopDuplication { set { UpdateExcludeFromDesktopDuplication(value); } }

        public bool IsWindowFocused { get => _isFocused; }
        internal bool _isFocused = false;

        private NOTIFYICONDATAA _trayIconData;
        private string? _trayIconPath;

        private string? _iconPath;
        private string? _smallIconPath;
        private IntPtr _bigIcon;
        private IntPtr _smallIcon;

        public FWindowProperties(FWindow window)
        {
            this.window = new WeakReference<FWindow>(window);
        }

        public void ShowWindow(ShowWindowCommand showWindowCommand)
        {
            FLogger.Log<FWindowProperties>($"Setting window visibility: {showWindowCommand.ToString()}");
            Win32APIs.ShowWindow(Window.hWnd, (int)showWindowCommand);
        }

        public void SetWindowStyle(int style, bool enabled)
        {
            int styl = Win32APIs.GetWindowLong(Window.hWnd, (int)WindowLongs.GWL_STYLE);

            if (enabled)
                styl |= style;
            else
                styl &= ~style;

            Win32APIs.SetWindowLong(Window.hWnd, (int)WindowLongs.GWL_STYLE, styl);
        }

        public void ToggleClickability(bool isClickable)
        {
            int style = Win32APIs.GetWindowLong(Window.hWnd, (int)WindowLongs.GWL_EXSTYLE);

            if (!isClickable)
                style |= (int)WindowStyles.WS_EX_LAYERED | (int)WindowStyles.WS_EX_TRANSPARENT;
            else
                style &= ~((int)WindowStyles.WS_EX_LAYERED | (int)WindowStyles.WS_EX_TRANSPARENT);

            Win32APIs.SetWindowLong(Window.hWnd, (int)WindowLongs.GWL_EXSTYLE, style);
        }

        public void OverrideWindowStyle(int style)
            => Win32APIs.SetWindowLong(Window.hWnd, (int)WindowLongs.GWL_STYLE, style);

        public void HideTaskbarIcon(bool isVisible)
        {
            const int GWL_HWNDPARENT = -8;
            _taskbarIconVisible = false;

            if (isVisible)
            {
                // Revert to using no parent
                Win32APIs.SetWindowLongPtr(Window.hWnd, GWL_HWNDPARENT, IntPtr.Zero /*No parent*/);

                if (_hiddenOwnerWindowHandle != IntPtr.Zero)
                {
                    // Destroy old invisible window
                    Win32APIs.DestroyWindow(_hiddenOwnerWindowHandle);
                    _hiddenOwnerWindowHandle = IntPtr.Zero;
                }
            }
            else
            {
                try
                {
                    // Create a dummy window (invisible) to act as the owner
                    _hiddenOwnerWindowHandle = Win32APIs.CreateWindowEx(
                        (int)WindowStyles.WS_EX_TOOLWINDOW,
                        "STATIC", "",
                        (int)WindowStyles.WS_OVERLAPPEDWINDOW,
                        0, 0,
                        0, 0,
                        IntPtr.Zero, IntPtr.Zero,
                        Win32APIs.GetModuleHandle(null), IntPtr.Zero);

                    // Hide window
                    Win32APIs.ShowWindow(_hiddenOwnerWindowHandle, 0); // Ensure it never appears

                    // Set the parent of the main window to the invisible tool window
                    if (Window.hWnd != IntPtr.Zero)
                        Win32APIs.SetWindowLongPtr(Window.hWnd, GWL_HWNDPARENT, _hiddenOwnerWindowHandle);
                }
                catch (Exception e)
                {
                    FLogger.Error($"Exception while creating invisible parent {e.Message}");
                }
            }
        }

        internal virtual void UpdateSysDarkmode()
        {
            Window._isDirty = true;

            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19; // Windows 10 1809+
            int useDarkMode = _sysDarkMode ? 1 : 0;

            if (Win32APIs.DwmSetWindowAttribute(Window.hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int)) != 0)
                // If it fails, try the older one
                Win32APIs.DwmSetWindowAttribute(Window.hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref useDarkMode, sizeof(int));

            if (Win32APIs.ShouldSystemUseDarkMode() == 1) // Check if the system is in dark mode
                Win32APIs.AllowDarkModeForWindow(Window.hWnd, true);
        }

        internal void UpdateExcludeFromDesktopDuplication(bool exclude)
            => Win32APIs.SetWindowDisplayAffinity(Window.hWnd, exclude ? /* WDA_EXCLUDEFROMCAPTURE */ 0x00000011 : 0x00000000);

        internal void UpdateMica(bool useMica, MicaBackdropType backdropType = MicaBackdropType.MainWindow)
        {
            _useMica = useMica;
            _micaBackdropType = backdropType;

            bool canUseMica =
                useMica &&
                IsWindows11OrGreater() &&
                IsCompositionEnabled();

            // First, apply the Mica system backdrop
            int micaEffect = canUseMica ? (int)backdropType : (int)MicaBackdropType.None;
            int hr = Win32APIs.DwmSetWindowAttribute(
                Window.hWnd,
                (uint)DWMWINDOWATTRIBUTE.DWMWA_SYSTEMBACKDROP_TYPE,
                ref micaEffect,
                Marshal.SizeOf<int>()
            );

            bool micaApplied = hr >= 0;
            _useMica = micaApplied;

            int frameExtension = useMica ? -1 : 0;
            // Extend the frame into the client area
            MARGINS margins = new MARGINS
            {
                cxLeftWidth     = frameExtension,
                cxRightWidth    = frameExtension,
                cyTopHeight     = frameExtension,
                cyBottomHeight  = frameExtension
            };

            Win32APIs.DwmExtendFrameIntoClientArea(Window.hWnd, ref margins);
        }

        bool IsWindows11OrGreater()
        {
            var version = Environment.OSVersion.Version;
            return version.Major >= 10 && version.Build >= 22000;
        }

        bool IsCompositionEnabled()
        {
            Win32APIs.DwmIsCompositionEnabled(out bool enabled);
            return enabled;
        }

        internal void UpdateTransparentIgnoreClientInteractions(bool isSet)
        {
            int styl = Win32APIs.GetWindowLong(Window.hWnd, (int)WindowLongs.GWL_EXSTYLE);

            if (isSet)
                styl |= (WindowStyles.WS_EX_LAYERED);
            else
                styl &= ~(WindowStyles.WS_EX_LAYERED);

            Win32APIs.SetWindowLong(Window.hWnd, (int)WindowLongs.GWL_EXSTYLE, styl);
            Window.Shape.Position = Window.Shape.Position;
        }

        public void CreateTrayIcon(string iconPath, string tooltip)
        {
            if (_trayIconData.hWnd == Window.hWnd) throw new InvalidOperationException($"Another tray icon has already been added for the window {Window.hWnd}!");

            FLogger.Log<FWindowProperties>($"Adding tray icon for window {Window.hWnd}");

            _trayIconData = new NOTIFYICONDATAA
            {
                cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATAA)),
                hWnd = Window.hWnd,
                uID = 1,
                uFlags = (int)NIF.NIF_MESSAGE | (int)NIF.NIF_ICON | (int)NIF.NIF_TIP,
                uCallbackMessage = (int)WindowMessages.WM_USER + 1,
                szTip = tooltip
            };

            _trayIconPath = iconPath;
            IntPtr hIcon = LoadIcon(iconPath, SM_CXSMICON, GetTaskbarDpi());
            _trayIconData.hIcon = hIcon;

            FLogger.Log<FWindowProperties>($"Setting Shell Notify Icon to image with pointer {hIcon}");
            Win32APIs.Shell_NotifyIconA((uint)NIF.NIM_ADD, ref _trayIconData);
        }

        /// <summary>
        /// Sets the icon for the taskbar and the title bar. The file should contain several sizes, so each of them stays sharp
        /// </summary>
        /// <param name="smallIconPath">A separate icon for the title bar. Uses <paramref name="iconPath"/> if null</param>
        public void SetWindowIcon(string? iconPath, string? smallIconPath = null)
        {
            _iconPath = iconPath;
            _smallIconPath = smallIconPath ?? iconPath;

            if (iconPath == null)
                FLogger.Log<FWindowProperties>($"Removing window icon for window {Window.hWnd}");

            if (!ApplyWindowIcon())
                throw new Exception("Failed to load icon.");
        }

        private bool ApplyWindowIcon()
        {
            uint dpi = Win32APIs.GetDpiForWindow(Window.hWnd);
            IntPtr big = _iconPath == null ? IntPtr.Zero : LoadIcon(_iconPath, SM_CXICON, dpi);
            IntPtr small = _smallIconPath == null ? IntPtr.Zero : LoadIcon(_smallIconPath, SM_CXSMICON, dpi);

            if ((_iconPath != null && big == IntPtr.Zero) || (_smallIconPath != null && small == IntPtr.Zero))
            {
                if (big != IntPtr.Zero) Win32APIs.DestroyIcon(big);
                if (small != IntPtr.Zero) Win32APIs.DestroyIcon(small);
                return false;
            }

            Win32APIs.SendMessage(Window.hWnd, 0x0080 /* WM_SETICON */, (IntPtr)1 /* ICON_BIG */, big);
            Win32APIs.SendMessage(Window.hWnd, 0x0080 /* WM_SETICON */, (IntPtr)0 /* ICON_SMALL */, small);

            DestroyWindowIcons();
            (_bigIcon, _smallIcon) = (big, small);
            return true;
        }

        /// <summary>
        /// Loads the icons again in the size for the current DPI. Keeps the old ones if the files don't exist anymore
        /// </summary>
        internal void UpdateIconSizes()
        {
            if (_iconPath != null)
                ApplyWindowIcon();

            if (_trayIconPath != null && LoadIcon(_trayIconPath, SM_CXSMICON, GetTaskbarDpi()) is var icon && icon != IntPtr.Zero)
            {
                IntPtr oldIcon = _trayIconData.hIcon;
                _trayIconData.hIcon = icon;
                Win32APIs.Shell_NotifyIconA((uint)NIF.NIM_MODIFY, ref _trayIconData);
                Win32APIs.DestroyIcon(oldIcon);
            }
        }

        private const int SM_CXICON = 11;
        private const int SM_CXSMICON = 49;

        private static IntPtr LoadIcon(string path, int sizeMetric, uint dpi)
        {
            // Without an explicit size, Windows takes the first image of the file, no matter how small it is
            int size = Win32APIs.GetSystemMetricsForDpi(sizeMetric, dpi);
            return Win32APIs.LoadImage(IntPtr.Zero, path, 1 /* IMAGE_ICON */, size, size, 0x00000010 /* LR_LOADFROMFILE */);
        }

        // The tray is on the primary monitor, which always contains the point (0, 0)
        private static uint GetTaskbarDpi() => (uint)MathF.Round(Objects.Menus.FMenuNative.GetMonitorMetrics(default).scale * 96f);

        private void DestroyWindowIcons()
        {
            if (_bigIcon != IntPtr.Zero) Win32APIs.DestroyIcon(_bigIcon);
            if (_smallIcon != IntPtr.Zero) Win32APIs.DestroyIcon(_smallIcon);
            _bigIcon = _smallIcon = IntPtr.Zero;
        }

        public void Dispose()
        {
            if (_trayIconData.hWnd != IntPtr.Zero)
            {
                Win32APIs.Shell_NotifyIconA((uint)NIF.NIM_DELETE, ref _trayIconData);
                Win32APIs.DestroyIcon(_trayIconData.hIcon);
            }

            DestroyWindowIcons();
        }

        public void DisposeParent()
        {
            // Revert to using no parent
            Win32APIs.SetWindowLongPtr(Window.hWnd, -8 /* GWL_HWNDPARENT */, IntPtr.Zero /*No parent*/);

            if (_hiddenOwnerWindowHandle != IntPtr.Zero)
                // Destroy the hidden owner window if it exists
                Win32APIs.DestroyWindow(_hiddenOwnerWindowHandle);

            _hiddenOwnerWindowHandle = IntPtr.Zero;
        }
    }
}