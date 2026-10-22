using System.Runtime.InteropServices;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;

namespace FenUISharp
{
    public class FWindowProcedure : IDisposable
    {
        private WeakReference<FWindow> window { get; set; }
        public FWindow Window { get => window.TryGetTarget(out var target) ? target : throw new Exception("Window not set."); }

        public Func<bool>? _isRunning { get; set; }

        public FWindowProcedure(FWindow window)
        {
            this.window = new WeakReference<FWindow>(window);
        }

        public IntPtr WindowsProcedure(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            // Do not update window queue here. Messages are not sent consistently
            switch (msg)
            {
                // When mouse scrolls
                case (int)WindowMessages.WM_MOUSEWHEEL:
                    long wparamLong = wParam.ToInt64();
                    int delta = (short)((wparamLong >> 16) & 0xFFFF); // GET_WHEEL_DELTA_WPARAM

                    Window.Callbacks.OnMouseScroll?.Invoke(delta);
                    return IntPtr.Zero;

                // When a char is typed and the window is focused
                case (int)WindowMessages.WM_CHAR: // Keyboard input
                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.OnKeyboardInputTextReceived?.Invoke((char)wParam));
                    return IntPtr.Zero;

                // When a device is changed. I don't know what this does
                case (int)WindowMessages.WM_DEVICECHANGE:
                    FLogger.Log<FWindowProcedure>($"WM_DEVICECHANGE: Device change for window {Window.hWnd}");
                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.OnDevicesChanged?.Invoke());
                    return IntPtr.Zero;

                // When the window is resized and needs min/max size info
                case (int)WindowMessages.WM_GETMINMAXINFO:
                    MINMAXINFO minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);

                    // DPI value for making the size limits DPI-Aware
                    float dpi = Window.Shape.WindowDPIScale;

                    // Put minimum and maximum window size into MINMAXINFO struct
                    minMaxInfo.ptMinTrackSize = new POINT() { x = (int)(Window.Shape.MinSize.x * dpi), y = (int)(Window.Shape.MinSize.y * dpi) };
                    minMaxInfo.ptMaxTrackSize = new POINT() { x = (int)(Window.Shape.MaxSize.x * dpi), y = (int)(Window.Shape.MaxSize.y * dpi) };

                    // Put structure into lParam as pointer
                    Marshal.StructureToPtr(minMaxInfo, lParam, true);
                    return IntPtr.Zero;

                // Mouse callbacks when tray icon was clicked
                case (int)WindowMessages.WM_USER + 1:
                    // FLogger.Log<FWindowProcedure>($"WM_USER + 1: Executed action {lParam}"); // Too many outputs, makes log cramped

                    // Notify on right mb
                    if ((int)lParam == (int)WindowMessages.WM_RBUTTONUP)
                        Window.LogicDispatcher.Invoke(() => Window.Callbacks.TrayMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Right, MouseInputState.Up)));

                    // Notify on left mb
                    if ((int)lParam == (int)WindowMessages.WM_LBUTTONUP)
                        Window.LogicDispatcher.Invoke(() => Window.Callbacks.TrayMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Left, MouseInputState.Up)));
                    return IntPtr.Zero;

                // Update system darkmode if neeed
                case (int)WindowMessages.WM_INITMENUPOPUP:
                case (int)WindowMessages.WM_SETTINGCHANGE:
                    FLogger.Log<FWindowProcedure>($"WM_INITMENUPOPUP/WM_SETTINGCHANGE: Window {Window.hWnd}");
                    Window.Properties.UpdateSysDarkmode();
                    return IntPtr.Zero;

                // Event for when the DPI level changed
                case (int)WindowMessages.WM_DPICHANGED:
                    Window.Callbacks.DPIChanged?.Invoke();
                    return IntPtr.Zero;

                // When the window is in a resize action
                case (int)WindowMessages.WM_SIZING:
                case (int)WindowMessages.WM_SIZE:
                    _isSizing = true;

                    // if (!_isSizeMoving)
                    //     FLogger.Log<FWindowProcedure>($"Started resizing");

                    WindowRzd(Window.Shape.Size);
                    return IntPtr.Zero;

                // When the window is currently being moved
                case (int)WindowMessages.WM_MOVING:
                case (int)WindowMessages.WM_MOVE:
                    // Console.WriteLine("WM_MOVE");
                    Window.LogicDispatcher.Invoke(() =>
                        Window.Callbacks.OnWindowMove?.Invoke(Window.Shape.Position));
                    return IntPtr.Zero;

                case (int)WindowMessages.WM_ENTERSIZEMOVE:
                    FLogger.Log<FWindowProcedure>($"");
                    FLogger.Log<FWindowProcedure>($"WM_ENTERSIZEMOVE: Window {Window.hWnd}");
                    _isSizeMoving = true;
                    return IntPtr.Zero;

                // When the window exits a resize or move action
                case (int)WindowMessages.WM_EXITSIZEMOVE:
                    FLogger.Log<FWindowProcedure>($"");
                    FLogger.Log<FWindowProcedure>($"WM_EXITSIZEMOVE: Window {Window.hWnd}");

                    // If _isResizing was true, there was a resize action
                    if (_isSizing)
                    {
                        Vector2 size = Window.Shape.Size;

                        FLogger.Log<FWindowProcedure>($"Stopped resizing: {size}");
                        Window.LogicDispatcher.Invoke(() => Window.Callbacks.OnWindowEndResize?.Invoke(size));

                        Window.FullRedraw();
                    }
                    else
                    {
                        // Otherwise, there was a move action
                        FLogger.Log<FWindowProcedure>($"Stopped moving: {Window.Shape.Position}");
                        Window.LogicDispatcher.Invoke(() => Window.Callbacks.OnWindowEndMove?.Invoke(Window.Shape.Position));
                    }

                    // Redraw all
                    Window.FullRedraw();

                    _isSizeMoving = false;
                    _isSizing = false;
                    return IntPtr.Zero;

                // When the focus of the window is killed
                case (int)WindowMessages.WM_KILLFOCUS:
                    Window._isDirty = true;

                    // Delay by one frame
                    Window.Properties._isFocused = false;

                    // Notify that focus was lost
                    Window.LogicDispatcher?.Invoke(() => Window.Callbacks.OnFocusLost?.Invoke());
                    return IntPtr.Zero;

                // When the window gains focus
                case (int)WindowMessages.WM_SETFOCUS:
                    Window._isDirty = true;
                    Window.Properties._isFocused = true;
                    // Keep Dynamic Island always on top - reassert when gaining focus
                    if (Window.Properties.AlwaysOnTop) Window.Properties.ReassertTopmost();

                    // Notify that focus was gained
                    Window.LogicDispatcher?.Invoke(() => Window.Callbacks.OnFocusGained?.Invoke());
                    return IntPtr.Zero;

                // Fix: keep island visible on top - was going behind other windows on mouse hover
                case 0x0046: // WM_WINDOWPOSCHANGING - prevent being pushed behind
                    if (Window.Properties.AlwaysOnTop) Window.Properties.ReassertTopmost();
                    break;
                case 0x0200: // WM_MOUSEMOVE
                case 0x02A0: // WM_NCMOUSEMOVE
                case 0x0006: // WM_ACTIVATE
                    if (Window.Properties.AlwaysOnTop) Window.Properties.ReassertTopmost();
                    break;

                // Client area & focused keyboard and mouse callbacks
                case (int)WindowMessages.WM_KEYDOWN:
                    Window.Callbacks.OnKeyPressed?.Invoke((int)wParam);
                    return IntPtr.Zero;
                    
                case (int)WindowMessages.WM_KEYUP:
                    Window.Callbacks.OnKeyReleased?.Invoke((int)wParam);
                    return IntPtr.Zero;

                case (int)WindowMessages.WM_LBUTTONDOWN:
                    // Capture the cursor events
                    Win32APIs.SetCapture(Window.hWnd);

                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Left, MouseInputState.Down)));
                    return IntPtr.Zero;
                case (int)WindowMessages.WM_RBUTTONDOWN:
                    // Capture the cursor events
                    Win32APIs.SetCapture(Window.hWnd);

                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Right, MouseInputState.Down)));
                    return IntPtr.Zero;
                case (int)WindowMessages.WM_MBUTTONDOWN:
                    // Capture the cursor events
                    Win32APIs.SetCapture(Window.hWnd);

                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Middle, MouseInputState.Down)));
                    return IntPtr.Zero;
                case (int)WindowMessages.WM_LBUTTONUP:
                    // Release the captured cursor
                    Win32APIs.ReleaseCapture(Window.hWnd);

                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Left, MouseInputState.Up)));
                    return IntPtr.Zero;
                case (int)WindowMessages.WM_RBUTTONUP:
                    // Release the captured cursor
                    Win32APIs.ReleaseCapture(Window.hWnd);
                
                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Right, MouseInputState.Up)));
                    return IntPtr.Zero;
                case (int)WindowMessages.WM_MBUTTONUP:
                    // Release the captured cursor
                    Win32APIs.ReleaseCapture(Window.hWnd);
                
                    Window.LogicDispatcher.Invoke(() => Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Middle, MouseInputState.Up)));
                    return IntPtr.Zero;

                // Always release everything once the capture is lost
                // case (int)WindowMessages.WM_CAPTURECHANGED:
                //     Window.LogicDispatcher.Invoke(() => {
                //         Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Left, MouseInputState.Up));
                //         Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Right, MouseInputState.Up));
                //         Window.Callbacks.ClientMouseAction?.Invoke(new MouseInputCode(MouseInputButton.Middle, MouseInputState.Up));
                //     });
                //     return IntPtr.Zero;

                case (int)WindowMessages.WM_MOUSELEAVE:
                    Window.Callbacks.OnMouseLeft?.Invoke();
                    return IntPtr.Zero;

                // Set cursor message, returns the wanted cursor
                case (int)WindowMessages.WM_SETCURSOR:

                    // Hit test
                    int hitTest = lParam.ToInt32() & 0xFFFF;

                    // Check if the mouse is inside the client area. If not (titlebar), return default WindowProc
                    if (hitTest == HitTest.HTLEFT || hitTest == HitTest.HTRIGHT ||
                        hitTest == HitTest.HTTOP || hitTest == HitTest.HTTOPLEFT ||
                        hitTest == HitTest.HTTOPRIGHT || hitTest == HitTest.HTBOTTOM ||
                        hitTest == HitTest.HTBOTTOMLEFT || hitTest == HitTest.HTBOTTOMRIGHT)
                        return Win32APIs.DefWindowProcW(hWnd, msg, wParam, lParam);
                    else
                        // Otherwise, set the cursor to the wanted value
                        Win32APIs.SetCursor(Win32APIs.LoadCursor(IntPtr.Zero, (int)Window.ActiveCursor.Value));

                    return IntPtr.Zero;

                // After WM_CLOSE or DestroyWindow
                case (int)WindowMessages.WM_NCDESTROY:
                    FLogger.Log<FWindowProcedure>($"WM_NCDESTROY: {Window.hWnd}");

                    FLogger.Log<FWindow>($"Cleaning up GCHandle...");

                    FLogger.Log<FWindow>($"Resetting userdata (-21) for window {hWnd}...");
                    Win32APIs.SetWindowLongPtrA(hWnd, -21, IntPtr.Zero);

                    // Set running flag to false
                    FLogger.Log<FWindow>($"Disabling running flag");
                    Window._isRunning = false;

                    // Cleaning up all resources
                    FLogger.Log<FWindowProcedure>($"Cleaning up all resources...");
                    Window.CleanUp();

                    FLogger.Log<FWindowProcedure>($"Fully destroyed window {hWnd}. Bye!");
                    FLogger.Log<FWindowProcedure>($"");
                    break;

                // When the window close button is pressed (X)
                case (int)WindowMessages.WM_CLOSE:
                    FLogger.Log<FWindowProcedure>($"WM_CLOSE: Window with handle {Window.hWnd} closed");

                    Window.Callbacks.OnWindowClose?.Invoke();

                    // Check if HideWindowOnClose is false
                    if (!Window.Properties.HideWindowOnClose)
                    {
                        // Initiate window destruction and disposal
                        FLogger.Log<FWindowProcedure>($"Disposing window {Window.hWnd}...");
                        Window.Dispose();

                        // Pass to DefWindowProc so it calls DestroyWindow
                        return Win32APIs.DefWindowProcW(hWnd, msg, wParam, lParam);
                    } 
                    else
                    {
                        Window.Properties.IsWindowVisible = false;
                        return IntPtr.Zero;
                    }

                // When the window is destroyed
                case (int)WindowMessages.WM_DESTROY:

                    // Only post quit when this is the last remaining window
                    // PostQuitMessage posts WM_QUIT to this thread's queue. While PeekMessage
                    // handles it without exiting, it can interfere with nested message pumps
                    // and other windows sharing the same thread.
                    if (FenUI.activeInstances.Count <= 1)
                    {
                        FLogger.Log<FWindowProcedure>("WM_DESTROY: Posting quit message 0 (last window)");
                        Win32APIs.PostQuitMessage(0);
                    }

                    return IntPtr.Zero;
            }

            // If no special handling is needed, fallback to the default window procedure
            return Win32APIs.DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        private Vector2 oldSize;
        internal volatile bool _isSizing = false;
        internal volatile bool _isSizeMoving = false;
        internal volatile bool _isNotInitialResize = false;

        protected virtual void WindowRzd(Vector2 size)
        {
            if (oldSize != size)
                Window.LogicDispatcher.Invoke(() => Window.Callbacks.OnWindowResize?.Invoke(size));
            // Window.SkiaDirectCompositionContext.OnResize(Window.Shape.ClientSize);

            // Update old resize
            oldSize = size;

            // Set window to dirty
            Window._isDirty = true;

            // Don't do a full redraw. Just updating layout works

            // Calling a full redraw
            Window.LogicDispatcher.Invoke(() => Window.Redraw()); // Make sure it gets executed a tick later
            Window.LogicDispatcher.Invoke(() => Window.Surface.RootViewPane?.RecursiveInvalidate(Objects.UIObject.Invalidation.LayoutDirty)); // Make sure it gets executed a tick later
        }

        public void Dispose()
        {

        }
    }
}