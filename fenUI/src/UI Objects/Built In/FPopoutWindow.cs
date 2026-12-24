using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using FenUISharp.Objects.Menus;
using FenUISharp.States;
using FenUISharp.WinFeatures;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// A floating window for the controls of another object, e.g. a popup that can be detached. It has no system border,
    /// a <see cref="FBackdropPanel"/> is the window and can be dragged anywhere. It stays above the window of its owner and closes
    /// by itself as soon as the owner can't be used anymore: disposed, disabled, hidden, not interactable, or its window closed
    /// </summary>
    /// <remarks>
    /// The content lives on the thread of the new window, never access objects of the owner's window from there or the other way
    /// around. Use <see cref="Invoke"/> and <see cref="InvokeOnOwner"/> to exchange values
    /// </remarks>
    public sealed class FPopoutWindow
    {
        // Space for the shadow, clicks go through it
        private const float ShadowMargin = 24;

        /// <summary>
        /// Invoked once on the thread of the owner after the window closed for any reason. Not invoked if the owner's window is gone
        /// </summary>
        public event Action? OnClosed;

        public bool IsOpen { get { lock (_lock) return !_isClosing; } }

        /// <summary>
        /// If escape closes the window
        /// </summary>
        public volatile bool AllowEscapeClosing = true;

        private readonly object _lock = new();
        private readonly UIObject _owner;
        private readonly FWindow _ownerWindow;
        private readonly Dispatcher _ownerDispatcher;
        private readonly List<Action> _pending = new();

        private FWindow? _window;
        private bool _isReady;
        private bool _isClosing;

        private FPopoutWindow(UIObject owner)
        {
            _owner = owner;
            _ownerWindow = FContext.GetCurrentWindow();
            _ownerDispatcher = _ownerWindow.LogicDispatcher;
        }

        /// <summary>
        /// Opens the window. Has to be called on the thread of the owner
        /// </summary>
        /// <param name="owner">The object this window belongs to</param>
        /// <param name="contentSize">Size of the content in logical pixels</param>
        /// <param name="screenPosition">Top left corner of the panel in physical pixels. Moved if it doesn't fit on the screen</param>
        /// <param name="createContent">Creates the content. Runs on the thread of the new window</param>
        /// <param name="padding">Space between the edge of the panel and the content</param>
        public static FPopoutWindow Open(UIObject owner, Vector2 contentSize, Vector2 screenPosition, Func<FPopoutWindow, UIObject> createContent,
            string title = "", float padding = 16, float cornerRadius = 30)
        {
            var popout = new FPopoutWindow(owner);
            if (!IsUsable(owner))
            {
                popout._isClosing = true;
                return popout;
            }

            var ownerWindow = popout._ownerWindow;
            var (dpi, area) = FMenuNative.GetMonitorMetrics(new POINT { x = (int)screenPosition.x, y = (int)screenPosition.y });
            float scale = dpi * ownerWindow.WindowScale;

            var panelSize = contentSize + 2 * padding;
            float x = RMath.Clamp(screenPosition.x, area.left, MathF.Max(area.left, area.right - panelSize.x * scale));
            float y = RMath.Clamp(screenPosition.y, area.top, MathF.Max(area.top, area.bottom - panelSize.y * scale));

            var position = new Vector2(x, y) - ShadowMargin * scale;
            var size = (panelSize + 2 * ShadowMargin) * scale;

            var theme = ownerWindow.WindowThemeManager.CurrentTheme;
            bool dark = ownerWindow.Properties.UseSystemDarkMode, topmost = ownerWindow.Properties.AlwaysOnTop;
            float windowScale = ownerWindow.WindowScale;
            var ownerHandle = ownerWindow.hWnd;

            owner.OnObjectDisposed += popout.Close;
            ownerWindow.Callbacks.OnPreUpdate += popout.CheckOwner;
            ownerWindow.WindowThemeManager.ThemeChanged += popout.UpdateTheme;

            var thread = new Thread(() => popout.Run(() =>
            {
                var window = new FTransparentWindow(title, "fenUIPopoutWindow", position, size) { WindowScale = windowScale };
                window.WindowThemeManager.SetTheme(theme);
                window.Properties.UseSystemDarkMode = dark;

                // Owned windows are always above their owner, are minimized together with it and have no taskbar icon
                Win32APIs.SetWindowLongPtr(window.hWnd, -8 /* GWLP_HWNDPARENT */, ownerHandle);
                if (topmost) window.Properties.AlwaysOnTop = true;

                window.WithView(new ContentView(popout, createContent, padding, cornerRadius));
                return window;
            }))
            { IsBackground = true, Name = "fenUI Popout Window" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return popout;
        }

        private void Run(Func<FWindow> create)
        {
            try
            {
                var window = create();
                lock (_lock)
                {
                    _window = window;
                    if (_isClosing) RequestClose(window); // Closed while it was being created
                }
                window.BeginWindowLoop();
            }
            catch (Exception e) { FLogger.Error($"Popout window crashed: {e}"); }
            finally
            {
                lock (_lock)
                {
                    _isClosing = true;
                    _window = null;
                    _pending.Clear();
                }
                _ownerDispatcher.Invoke(Detach);
            }
        }

        // Runs on the owner's thread
        private void Detach()
        {
            if (!_owner.IsDisposed) _owner.OnObjectDisposed -= Close;
            if (_ownerWindow.Callbacks != null) _ownerWindow.Callbacks.OnPreUpdate -= CheckOwner;
            _ownerWindow.WindowThemeManager.ThemeChanged -= UpdateTheme;
            OnClosed?.Invoke();
        }

        /// <summary>
        /// If the user is able to interact with an object, ignoring whether it's scrolled out of view at the moment
        /// </summary>
        public static bool IsUsable(UIObject obj)
        {
            if (obj.IsDisposed || !obj.GlobalEnabled || obj.InteractiveSurface.IgnoreInteractions.CachedValue) return false;

            for (var current = obj; current != null; current = current.Parent)
            {
                if (!current.Visible.CachedValue) return false;
                if (current != obj && current.InteractiveSurface.IgnoreChildInteractions.CachedValue) return false;
            }
            return true;
        }

        private void CheckOwner()
        {
            if (!IsOpen) return;
            if (!IsUsable(_owner) || !_ownerWindow.Properties.IsWindowVisible) Close();
        }

        private void UpdateTheme()
        {
            var theme = _ownerWindow.WindowThemeManager.CurrentTheme;
            bool dark = _ownerWindow.Properties.UseSystemDarkMode;
            Invoke(() =>
            {
                var window = FContext.GetCurrentWindow();
                window.WindowThemeManager.SetTheme(theme);
                window.Properties.UseSystemDarkMode = dark;
            });
        }

        /// <summary>
        /// Runs an action on the thread of this window, as soon as the content exists. Can be called from any thread
        /// </summary>
        public void Invoke(Action action)
        {
            lock (_lock)
            {
                if (_isClosing) return;
                if (_isReady) _window!.LogicDispatcher.Invoke(action);
                else _pending.Add(action);
            }
        }

        /// <summary>
        /// Runs an action on the owner's thread if the owner still exists. Can be called from any thread
        /// </summary>
        public void InvokeOnOwner(Action action) => _ownerDispatcher.Invoke(() => { if (!_owner.IsDisposed) action(); });

        /// <summary>
        /// Brings the window to the front
        /// </summary>
        public void Focus()
        {
            lock (_lock) if (!_isClosing) _window?.RequestFocus();
        }

        /// <summary>
        /// Can be called from any thread
        /// </summary>
        public void Close()
        {
            lock (_lock)
            {
                if (_isClosing) return;
                _isClosing = true;
                if (_window != null) RequestClose(_window);
            }
        }

        private static void RequestClose(FWindow window)
        {
            // The owner might be destroyed right after this. Windows would destroy this window as well then, but from the wrong thread
            Win32APIs.SetWindowLongPtr(window.hWnd, -8, IntPtr.Zero);
            FMenuNative.ShowWindowAsync(window.hWnd, FMenuNative.SW_HIDE);
            FMenuNative.PostMessage(window.hWnd, FMenuNative.WM_CLOSE, 0, 0);
        }

        private void OnContentReady()
        {
            lock (_lock)
            {
                if (_isClosing || _window == null) return;
                _isReady = true;
                foreach (var action in _pending) _window.LogicDispatcher.Invoke(action);
                _pending.Clear();

                // Not before there's something to see, otherwise it would flash up empty
                var window = _window;
                window.LogicDispatcher.InvokeLater(() => { if (IsOpen) window.Properties.IsWindowVisible = true; }, 3L);
            }
        }

        private class ContentView(FPopoutWindow popout, Func<FPopoutWindow, UIObject> createContent, float padding, float cornerRadius) : View
        {
            public override List<UIObject> Create()
            {
                var window = FContext.GetCurrentWindow();

                FBackdropPanel panel = new(cornerRadius: cornerRadius);
                panel.Layout.StretchHorizontal.SetStaticState(true);
                panel.Layout.StretchVertical.SetStaticState(true);
                panel.Layout.MarginHorizontal.SetStaticState(ShadowMargin);
                panel.Layout.MarginVertical.SetStaticState(ShadowMargin);

                Vector2 cursorStart = new(0, 0), windowStart = new(0, 0);
                panel.InteractiveSurface.EnableMouseActions.SetStaticState(true);
                panel.InteractiveSurface.OnDragStart += () =>
                {
                    cursorStart = Win32APIs.GetCursorPosition();
                    windowStart = window.Shape.Position;
                };
                panel.InteractiveSurface.OnDrag += _ => window.Shape.Position = windowStart + (Win32APIs.GetCursorPosition() - cursorStart);

                FContext.GetKeyboardInputManager()?.RegisterKeybind(new() { VKCode = 0x1B, OnKeybindExecuted = () => { if (popout.AllowEscapeClosing) popout.Close(); } });

                var content = createContent(popout);
                content.Layout.Alignment.SetStaticState(new(0, 0));
                content.Layout.AlignmentAnchor.SetStaticState(new(0, 0));
                content.Transform.LocalPosition.SetStaticState(new(padding, padding));
                content.SetParent(panel);

                // The first control is selected automatically, it would receive all keys
                Behavior.SelectableComponent.SetSelected(null);
                return new() { panel };
            }

            public override void OnViewShown()
            {
                base.OnViewShown();
                popout.OnContentReady();
            }
        }
    }
}
