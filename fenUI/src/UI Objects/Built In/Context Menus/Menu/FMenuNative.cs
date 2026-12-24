using System.Runtime.InteropServices;
using FenUISharp.Native;
using Microsoft.Win32;
using SkiaSharp;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// Native helpers used by the context menu implementation
    /// </summary>
    internal static class FMenuNative
    {
        internal const int WS_POPUP = unchecked((int)0x80000000);
        internal const int WS_CAPTION = 0x00C00000;
        internal const int WS_EX_TOPMOST = 0x00000008;
        internal const int WS_EX_TOOLWINDOW = 0x00000080;
        internal const int WS_EX_NOACTIVATE = 0x08000000;
        internal const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;

        internal const int SW_HIDE = 0;
        internal const int SW_SHOW = 5;
        internal const int SW_SHOWNOACTIVATE = 4;

        internal const uint WM_CLOSE = 0x0010;
        internal const uint WM_NCACTIVATE = 0x0086;

        internal const int VK_LBUTTON = 0x01;
        internal const int VK_RBUTTON = 0x02;
        internal const int VK_MBUTTON = 0x04;

        internal const int VK_BACK = 0x08;
        internal const int VK_TAB = 0x09;
        internal const int VK_RETURN = 0x0D;
        internal const int VK_ESCAPE = 0x1B;
        internal const int VK_SPACE = 0x20;
        internal const int VK_END = 0x23;
        internal const int VK_HOME = 0x24;
        internal const int VK_LEFT = 0x25;
        internal const int VK_UP = 0x26;
        internal const int VK_RIGHT = 0x27;
        internal const int VK_DOWN = 0x28;
        internal const int VK_APPS = 0x5D;

        internal static readonly IntPtr HWND_TOPMOST = new(-1);
        internal const uint SWP_NOSIZE = 0x0001;
        internal const uint SWP_NOMOVE = 0x0002;
        internal const uint SWP_NOACTIVATE = 0x0010;
        internal const uint SWP_SHOWWINDOW = 0x0040;
        internal const uint SWP_NOZORDER = 0x0004;
        internal const uint SWP_FRAMECHANGED = 0x0020;

        internal const uint WM_NCCALCSIZE = 0x0083;
        internal const uint WM_NCDESTROY = 0x0082;

        // DWM
        internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        internal const int DWMWA_BORDER_COLOR = 34;
        internal const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

        internal const int DWMWCP_DONOTROUND = 1;
        internal const int DWMWCP_ROUND = 2;
        internal const int DWMWCP_ROUNDSMALL = 3;

        internal const int DWMSBT_NONE = 1;
        internal const int DWMSBT_MAINWINDOW = 2;      // Mica
        internal const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic
        internal const int DWMSBT_TABBEDWINDOW = 4;    // Mica Alt

        internal const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

        [StructLayout(LayoutKind.Sequential)]
        internal struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        internal static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        /// <summary>
        /// Never blocks, safe to call for windows of other threads
        /// </summary>
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr hWnd);

        internal delegate IntPtr SUBCLASSPROC(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr idSubclass, UIntPtr refData);

        [DllImport("comctl32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC proc, UIntPtr idSubclass, UIntPtr refData);

        [DllImport("comctl32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RemoveWindowSubclass(IntPtr hWnd, SUBCLASSPROC proc, UIntPtr idSubclass);

        [DllImport("comctl32.dll")]
        internal static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        internal static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out POINT point);

        [DllImport("user32.dll")]
        internal static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO info);

        [DllImport("shcore.dll")]
        internal static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS margins);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmGetColorizationColor(out uint color, [MarshalAs(UnmanagedType.Bool)] out bool opaque);

        internal static POINT CursorPos()
        {
            GetCursorPos(out var p);
            return p;
        }

        internal static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        internal static bool Contains(this RECT r, POINT p) => p.x >= r.left && p.x < r.right && p.y >= r.top && p.y < r.bottom;

        internal static RECT Inflate(this RECT r, int amount)
            => new() { left = r.left - amount, top = r.top - amount, right = r.right + amount, bottom = r.bottom + amount };

        /// <summary>
        /// Returns the DPI scale (1 = 96 DPI) and the work area of the monitor containing the point
        /// </summary>
        internal static (float scale, RECT workArea) GetMonitorMetrics(POINT p)
        {
            var monitor = MonitorFromPoint(p, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfoW(monitor, ref info);

            float scale = 1f;
            try
            {
                if (GetDpiForMonitor(monitor, 0 /* MDT_EFFECTIVE_DPI */, out uint dpiX, out _) == 0 && dpiX > 0)
                    scale = dpiX / 96f;
            }
            catch { /* Pre Windows 8.1, ignore */ }

            return (scale, info.rcWork);
        }

        internal static bool IsWindows11OrGreater => Environment.OSVersion.Version.Build >= 22000;

        internal static bool SystemUsesDarkTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return true; }
        }

        internal static SKColor GetAccentColor()
        {
            try
            {
                var settings = new Windows.UI.ViewManagement.UISettings();
                var c = settings.GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
                return new SKColor(c.R, c.G, c.B, 255);
            }
            catch { }

            try
            {
                if (DwmGetColorizationColor(out uint argb, out _) == 0)
                    return new SKColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, 255);
            }
            catch { }

            return new SKColor(0, 103, 192);
        }
    }
}
