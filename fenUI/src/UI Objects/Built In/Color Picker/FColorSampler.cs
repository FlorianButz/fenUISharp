using System.Runtime.InteropServices;
using FenUISharp.Native;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Eyedropper for the whole screen. Reports the color below the cursor until the user clicks. The click only picks the color,
    /// it isn't passed on to whatever is below. Right click and escape cancel. Runs on its own threads, so neither the
    /// mouse nor any window is slowed down
    /// </summary>
    internal sealed class FColorSampler
    {
        private const int WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205;

        private readonly Action<SKColor> _onSample;
        private readonly Action<bool> _onFinished;

        private volatile int _state; // 0: sampling, 1: picked, 2: canceled
        private volatile bool _released;
        private POINT _pickedPoint;

        /// <param name="onSample">Invoked for every new color, on another thread</param>
        /// <param name="onFinished">Invoked once at the end, on another thread. False if it was canceled</param>
        public FColorSampler(Action<SKColor> onSample, Action<bool> onFinished)
        {
            _onSample = onSample;
            _onFinished = onFinished;
            new Thread(RunHook) { IsBackground = true, Name = "fenUI Color Sampler Input" }.Start();
            new Thread(RunSampling) { IsBackground = true, Name = "fenUI Color Sampler" }.Start();
        }

        public void Cancel()
        {
            Interlocked.CompareExchange(ref _state, 2, 0);
            _released = true;
        }

        private void RunSampling()
        {
            SKColor? last = null;
            void Sample(POINT p)
            {
                if (ReadPixel(p.x, p.y) is not SKColor color || color == last) return;
                last = color;
                _onSample(color);
            }

            try
            {
                while (_state == 0)
                {
                    if ((GetAsyncKeyState(0x1B /* VK_ESCAPE */) & 0x8000) != 0) { Cancel(); break; }
                    if (GetCursorPos(out var p)) Sample(p);
                    Thread.Sleep(15);
                }
                if (_state == 1) Sample(_pickedPoint);
            }
            finally { _onFinished(_state == 1); }
        }

        private void RunHook()
        {
            HookProc proc = OnMouse;
            IntPtr hook = SetWindowsHookExW(14 /* WH_MOUSE_LL */, proc, GetModuleHandleW(null), 0);
            if (hook == IntPtr.Zero) { Cancel(); return; }

            // The hook is only called while messages are processed. It stays until the button is released, that isn't passed on either
            while (_state == 0 || !_released)
            {
                MsgWaitForMultipleObjectsEx(0, IntPtr.Zero, 50, 0x04FF, 0x0004);
                while (PeekMessageW(out _, IntPtr.Zero, 0, 0, 1)) { }
            }

            UnhookWindowsHookEx(hook);
            GC.KeepAlive(proc);
        }

        private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
                switch ((int)wParam)
                {
                    case WM_LBUTTONDOWN when _state == 0:
                        _pickedPoint = Marshal.PtrToStructure<POINT>(lParam);
                        _state = 1;
                        return 1;
                    case WM_RBUTTONDOWN when _state == 0:
                        _state = 2;
                        return 1;
                    case WM_LBUTTONUP when _state == 1:
                    case WM_RBUTTONUP when _state == 2 && !_released:
                        _released = true;
                        return 1;
                }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        /// <summary>
        /// Color of a pixel on the screen, null outside of all monitors
        /// </summary>
        internal static SKColor? ReadPixel(int x, int y)
        {
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                uint color = GetPixel(dc, x, y);
                return color == 0xFFFFFFFF ? null : new SKColor((byte)color, (byte)(color >> 8), (byte)(color >> 16));
            }
            finally { ReleaseDC(IntPtr.Zero, dc); }
        }

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
        [DllImport("user32.dll")] private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr handles, uint timeout, uint mask, uint flags);
        [DllImport("user32.dll")] private static extern bool PeekMessageW(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT point);
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);
    }
}
