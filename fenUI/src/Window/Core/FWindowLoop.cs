using System.Diagnostics;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using FenUISharp.Objects;

namespace FenUISharp
{
    public class FWindowLoop : IDisposable
    {
        private WeakReference<FWindow> window { get; set; }
        public FWindow Window { get => window.TryGetTarget(out var target) ? target : throw new Exception("Window not set."); }

        public bool PauseUpdateLoopWhenLoseFocus { get; set; } = false;
        public bool PauseUpdateLoopWhenHidden { get; set; } = true;

        public bool ReduceRefreshrateWhenInactive { get; set; } = true;
        public int ReducedRefreshrateWhenInactive { get; set; } = 30;

        public bool CapFrameTime { get; set; } = false;
        public float MaxFrameTime { get; set; } = 32;

        private bool _delayedFocus = true;
        private bool _lastFrameClickable = true;
        private Vector2 _cursorPosLastFrame;

        internal Func<bool>? _logicIsRunning { get; set; }
        internal Func<bool>? _windowIsRunning { get; set; }

        private volatile bool _shutdownRequested;

        public FWindowLoop(FWindow window)
        {
            this.window = new WeakReference<FWindow>(window);
        }

        public void Begin(Action? setupLogic)
        {
            Thread.CurrentThread.Name = "Window & Logic Thread";
            Thread.CurrentThread.SetApartmentState(ApartmentState.STA);

            setupLogic?.Invoke();
            SetupLogic();

            Stopwatch stopwatch = Stopwatch.StartNew();
            double previousFrameTime = 0;
            double lastActivity = 0;
            bool isTrimmed = false;

            MSG msg;
            while (!(_shutdownRequested) && (_windowIsRunning?.Invoke() ?? false))
            {
                Window?.WindowDispatcher?.UpdateQueue();

                bool isActive = false;
                while (Win32APIs.PeekMessage(out msg, IntPtr.Zero, 0, 0, 1))
                {
                    isActive = true;
                    Win32APIs.TranslateMessage(ref msg);
                    Win32APIs.DispatchMessage(ref msg);
                }

                if (IsShuttingDown()) break;

                double currentTime = stopwatch.Elapsed.TotalMilliseconds;
                Window.Time.DeltaTime = (float)(currentTime - previousFrameTime) / 1000.0f;
                previousFrameTime = currentTime;

                FContext.CurrentFrameCount++;
                FContext.frameStartTime = DateTime.Now;

                try { WindowUpdate(); }
                catch (Exception e)
                {
                    if (IsShuttingDown() || !(Window.ExceptionHandler?.Invoke(e) ?? false)) throw;
                    Window.FullRedraw();
                }
                if (IsShuttingDown()) break;

                if (Window.Surface.IsNextFrameRendering())
                {
                    isActive = true;

                    Window.Callbacks.OnBeginRender?.Invoke();
                    Window.RenderResources?.Draw();
                    Window.Callbacks?.OnEndRender?.Invoke();
                    if (IsShuttingDown()) break;
                }

                Window.RenderResources?.CheckDevice();
                Window.Surface.RootViewPane?.OnEndFrame();

                if (isActive || Window.LogicDispatcher.PendingCallsCount > 0 || Window.WindowDispatcher.PendingCallsCount > 0)
                {
                    lastActivity = currentTime;
                    isTrimmed = false;
                }

                double idleTime = currentTime - lastActivity;
                if (idleTime < IdleDelay)
                {
                    Thread.Sleep(Window.Properties.IsWindowFocused ? 2 : 8);
                    continue;
                }

                if (!isTrimmed && idleTime > IdleTrimDelay)
                {
                    isTrimmed = true;
                    Window.RenderResources?.TrimIdle();
                }

                // Nothing is moving. The states still have to be polled, but not faster than necessary.
                // Any window message (mouse, keyboard...) ends the wait immediately
                Win32APIs.MsgWaitForMultipleObjectsEx(0, IntPtr.Zero,
                    Window.Properties.IsWindowVisible ? IdleInterval : HiddenInterval,
                    0x04FF /* QS_ALLINPUT */, 0x0004 /* MWMO_INPUTAVAILABLE */);
            }
        }

        // All in milliseconds
        private const double IdleDelay = 250;
        private const double IdleTrimDelay = 2000;
        private const uint IdleInterval = 16;
        private const uint HiddenInterval = 50;

        protected virtual void SetupLogic()
        {

        }

        private bool IsShuttingDown()
        {
            if (_shutdownRequested) return true;
            if (!window.TryGetTarget(out var target)) return true;
            if (target._disposingOrDisposed) return true;
            if (!(_windowIsRunning?.Invoke() ?? false)) return true;
            return false;
        }

        // Not used at the moment, Begin runs the logic as well
        protected virtual void LoopLogic()
        {
            // Creating stopwatch for frame timing
            Stopwatch stopwatch = Stopwatch.StartNew();

            double nextFrameTime = 0;
            double previousFrameTime = 0;

            while ((_logicIsRunning?.Invoke() ?? false) && !_shutdownRequested)
            {
                bool isFocused = Window.Properties.IsWindowFocused;
                bool isVisible = Window.Properties.IsWindowVisible;

                // Calculating frame interval based on target refresh rate
                double frameInterval = 1000.0 / 
                    (ReduceRefreshrateWhenInactive 
                        ? ((!isVisible || !isFocused) ? ReducedRefreshrateWhenInactive : Window.TargetRefreshRate) 
                        : Window.TargetRefreshRate);

                // Getting the current time and calculating the time until the next frame
                double currentTime = stopwatch.Elapsed.TotalMilliseconds;
                double timeUntilNextFrame = nextFrameTime - currentTime;

                if (!_delayedFocus && PauseUpdateLoopWhenLoseFocus || !isVisible && PauseUpdateLoopWhenHidden)
                {
                    _delayedFocus = isFocused;
                    previousFrameTime = currentTime;

                    WindowUpdate(true);

                    // Exit out of the loop if the flag got changed
                    if (!_logicIsRunning.Invoke()) return;

                    // Sleep longer if unfocused or minimized
                    try
                    {
                        Thread.Sleep(!Window.Properties.IsWindowVisible ? 1000 : 250); continue;
                    } catch (Exception e)
                    {
                        FLogger.Error(e.Message);
                    }
                }

                if (timeUntilNextFrame <= 0)
                {
                    FContext.CurrentFrameCount++;

                    // Calculate delta time and set the previous frame time
                    Window.Time.DeltaTime = (float)(currentTime - previousFrameTime) / 1000.0f;
                    previousFrameTime = currentTime;

                    FContext.frameStartTime = DateTime.Now;

                    WindowUpdate();

                    if (!_logicIsRunning.Invoke()) return;

                    if (Window.Surface.IsNextFrameRendering())
                    {
                        Window.Callbacks.OnBeginRender?.Invoke();
                        Window.RenderResources?.Draw();
                        Window.Callbacks.OnEndRender?.Invoke();

                        Window._isDirty = false;
                        Window._fullRedraw = false;
                    }

                    Window.Surface.RootViewPane?.OnEndFrame();
                    nextFrameTime = currentTime + frameInterval;
                    _delayedFocus = Window.Properties.IsWindowFocused;
                }
                else
                {
                    if (timeUntilNextFrame > 1.0)
                    {
                        int sleepTime = timeUntilNextFrame > 8.0 ? 1 : 0;
                        if (sleepTime > 0)
                            Thread.Sleep(sleepTime);
                    }
                    else if (timeUntilNextFrame > 0.1)
                    {
                        Thread.SpinWait(100);
                    }
                }
            }
        }

        protected virtual void WindowUpdate(bool isPaused = false)
        {
            // Window components (Shape, Surface, Callbacks...) get nulled during close,
            // so never update a window that is being or has been disposed
            if (IsShuttingDown()) return;

            Window.Time.Time += Window.Time.DeltaTime;

            Window.CallUpdate();
            Window.Shape.UpdateShape();

            // Clicks are part of the queued events. They have to use the current position and the object below it,
            // not the ones of the last update
            if (!isPaused)
            {
                Window.ClientMousePosition = Win32APIs.GetClientCursorPosition(Window.hWnd);
                if (_cursorPosLastFrame != Window.ClientMousePosition)
                    InteractiveSurface.CacheTopmost();
            }

            // Execute queued logic events
            Window.LogicDispatcher.UpdateQueue(); // This MUST be executed as first in update

            if (!(_logicIsRunning?.Invoke() ?? true)) return;

            if (!isPaused)
            {
                // Area hit test
                bool areaClickable = Window.IsAreaClickable(Window.ClientMousePosition);
                if (_lastFrameClickable != areaClickable)
                {
                    _lastFrameClickable = areaClickable;
                    Window.Properties.ToggleClickability(areaClickable);
                }

                // Mouse position update
                if (_cursorPosLastFrame != Window.ClientMousePosition)
                {
                    Window.Callbacks.OnMouseMove?.Invoke(Window.ClientMousePosition);
                    _cursorPosLastFrame = Window.ClientMousePosition;
                }

                Window.Callbacks.StateUpdates.UpdateAll();
                Window.Callbacks.OnPreUpdate?.Invoke();

                var tree = Window.Surface.RootViewPane?.Composition.GetZOrderedListOfEverything();
                if (tree != null)
                {
                    for (int i = tree.Count - 1; i >= 0; i--)
                        tree[i].OnReverseUpdate();
                }

                Window.Surface.RootViewPane?.OnEarlyUpdate();
                Window.Surface.RootViewPane?.OnUpdate(); // First update iteration

                Window.Callbacks.OnPostUpdate?.Invoke();

                if (tree != null)
                {
                    for (int i = tree.Count - 1; i >= 0; i--)
                        tree[i].OnLateReverseUpdate();
                }

                Window.Surface.RootViewPane?.OnLateUpdate(); // Second update iteration
            }
        }

        public void Dispose()
        {
            FLogger.Log<FWindowLoop>("Disposing window loop and logic thread");
        }
    }
}