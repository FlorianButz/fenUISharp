using System.Runtime.ExceptionServices;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using FenUISharp.Objects;
using FenUISharp.Objects.Menus;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Layout;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp
{
    /// <summary>
    /// A window without a system border. A single <see cref="FBackdropPanel"/> with the blurred desktop behind it is the window.
    /// Can be dragged everywhere except for its controls. Views are shown inside of the panel, below the title bar.
    /// </summary>
    /// <remarks>
    /// For independent windows like settings. Use <see cref="FPopoutWindow"/> if the window belongs to a control of another one.
    /// The appearance has to be configured before the window loop begins
    /// </remarks>
    public class FPanelWindow : FTransparentWindow
    {
        // Space for the shadow, clicks go through it
        private const float ShadowMargin = 24;

        /// <summary>
        /// Size of the whole panel in logical pixels. The window follows this value, the DPI scale and the window scale
        /// </summary>
        public Vector2 PanelSize { get; set; }

        public float CornerRadius { get; init; } = 30;

        /// <summary>
        /// Height of the area for the title and the buttons. The view starts below it, unless it's 0
        /// </summary>
        public float TitleBarHeight { get; init; } = 44;

        /// <summary>
        /// Space between the view and the left, right and bottom edge of the panel. By default there is none, so a view has the same
        /// layout as in the client area of a <see cref="FNativeWindow"/>. It is clipped to the rounded corners
        /// </summary>
        public float ContentPadding { get; init; } = 0;

        public bool ShowTitle { get; init; } = true;
        public bool ShowCloseButton { get; init; } = true;
        public bool ShowMinimizeButton { get; init; } = true;

        public bool CloseOnEscape { get; set; } = false;

        /// <summary>
        /// The panel, to change the tint or the blur. Null until the window loop begins
        /// </summary>
        public FBackdropPanel? Panel { get; private set; }

        private readonly string _title;
        private ModelViewPane? _content;
        private Vector2 _appliedSize;

        private readonly object _showLock = new();
        private bool _isReady;
        private bool _showWhenReady;

        /// <param name="panelSize">Size of the panel in logical pixels</param>
        /// <param name="panelPosition">Top left corner of the panel in physical pixels. Centered on the screen with the cursor by default</param>
        public FPanelWindow(string title, string className, Vector2 panelSize, Vector2? panelPosition = null)
            : base(title, className, GetInitialPosition(panelSize, panelPosition), GetInitialSize(panelSize, panelPosition))
        {
            _title = title;
            PanelSize = panelSize;
            _appliedSize = Shape.Size;

            // Lets a click on the taskbar icon minimize the window
            Properties.HasSystemMenu = true;
            Properties.AllowMinimize = true;
        }

        private static (float scale, RECT area) GetMonitor(Vector2? position)
            => FMenuNative.GetMonitorMetrics(position is { } p ? new POINT { x = (int)p.x, y = (int)p.y } : FMenuNative.CursorPos());

        private static Vector2 GetInitialSize(Vector2 panelSize, Vector2? position)
            => ToWindowSize(panelSize, GetMonitor(position).scale);

        private static Vector2 GetInitialPosition(Vector2 panelSize, Vector2? position)
        {
            var (scale, area) = GetMonitor(position);
            if (position is { } p) return p - ShadowMargin * scale;

            var size = ToWindowSize(panelSize, scale);
            return new(MathF.Round((area.left + area.right - size.x) / 2), MathF.Round((area.top + area.bottom - size.y) / 2));
        }

        private static Vector2 ToWindowSize(Vector2 panelSize, float scale)
            => new(MathF.Ceiling((panelSize.x + 2 * ShadowMargin) * scale), MathF.Ceiling((panelSize.y + 2 * ShadowMargin) * scale));

        /// <summary>
        /// Creates and runs a window on its own thread, and waits until it's created. It isn't visible until <see cref="Show"/> is called.
        /// The window doesn't keep the process alive
        /// </summary>
        /// <param name="create">Runs on the new thread. Has to create the window and give it a view</param>
        public static FPanelWindow Open(Func<FPanelWindow> create)
        {
            var created = new TaskCompletionSource<FPanelWindow>();

            var thread = new Thread(() =>
            {
                FPanelWindow window;
                try { window = create(); }
                catch (Exception e)
                {
                    created.SetException(e);
                    return;
                }
                created.SetResult(window);

                try { window.BeginWindowLoop(); }
                catch (Exception e) { FLogger.Error($"Panel window crashed: {e}"); }
            })
            { IsBackground = true, Name = "fenUI Panel Window" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            try { return created.Task.GetAwaiter().GetResult(); }
            catch (Exception e)
            {
                ExceptionDispatchInfo.Capture(e).Throw();
                throw;
            }
        }

        /// <summary>
        /// Shows a hidden or minimized window and brings it to the front. Can be called from any thread
        /// </summary>
        public void Show()
        {
            if (_disposingOrDisposed) return;

            // Not before there's something to see, otherwise it would flash up empty
            lock (_showLock)
            {
                _showWhenReady = true;
                if (!_isReady) return;
            }

            FMenuNative.ShowWindowAsync(hWnd, IsMinimized ? (int)ShowWindowCommand.SW_RESTORE : (int)ShowWindowCommand.SW_SHOW);
            RequestFocus();
        }

        /// <summary>
        /// Hides the window, it keeps its state. Can be called from any thread
        /// </summary>
        public void Hide()
        {
            lock (_showLock) _showWhenReady = false;
            if (!_disposingOrDisposed) FMenuNative.ShowWindowAsync(hWnd, FMenuNative.SW_HIDE);
        }

        /// <summary>
        /// Can be called from any thread
        /// </summary>
        public void Minimize()
        {
            if (!_disposingOrDisposed) FMenuNative.ShowWindowAsync(hWnd, (int)ShowWindowCommand.SW_MINIMIZE);
        }

        /// <summary>
        /// Does the same as the close button: closes the window, or hides it if <see cref="FWindowProperties.HideWindowOnClose"/> is set.
        /// Can be called from any thread
        /// </summary>
        public void Close()
        {
            lock (_showLock) _showWhenReady = false;
            if (!_disposingOrDisposed) FMenuNative.PostMessage(hWnd, FMenuNative.WM_CLOSE, 0, 0);
        }

        /// <summary>
        /// False after the window was closed, it can't be shown again then
        /// </summary>
        public bool IsAlive => !_disposingOrDisposed;

        public bool IsMinimized => FMenuNative.IsIconic(hWnd);

        /// <summary>
        /// Shows a view inside of the panel
        /// </summary>
        public override void WithView(View model) => LogicDispatcher.Invoke(() =>
        {
            if (_content != null) _content.ViewModel = model;
        });

        protected override void SetupWindowLogicOnBegin()
        {
            base.SetupWindowLogicOnBegin();
            Surface.RootViewPane.ViewModel = new PanelView(this);

            // The view is set before this runs, since it has been requested earlier
            LogicDispatcher.InvokeLater(() =>
            {
                bool show;
                lock (_showLock)
                {
                    _isReady = true;
                    show = _showWhenReady;
                }
                if (show) Show();
            }, 3L);
        }

        protected override void Update()
        {
            base.Update();
            if (_disposingOrDisposed || IsMinimized) return;

            var size = ToWindowSize(PanelSize, Shape.WindowDPIScale * WindowScale);
            if (size == _appliedSize) return;

            _appliedSize = size;
            Shape.Size = size;
        }

        /// <summary>
        /// Behaves like the client area of a native window: nothing is visible outside of it
        /// </summary>
        private class ContentPane(FBackdropPanel panel) : ModelViewPane(null)
        {
            internal override bool ClipsChildren => true;

            public override void DrawChildren(SKCanvas? canvas)
            {
                if (canvas == null) return;

                int save = canvas.Save();
                canvas.ClipRect(Shape.LocalBounds, antialias: true);

                // The path is relative to the panel
                if (Transform.DrawMatrix.TryInvert(out var toLocal))
                {
                    using var path = panel.GetPanelPath();
                    path.Transform(toLocal);
                    canvas.ClipPath(path, antialias: true);
                }

                base.DrawChildren(canvas);
                canvas.RestoreToCount(save);
            }
        }

        private class PanelView(FPanelWindow window) : View
        {
            public override List<UIObject> Create()
            {
                FBackdropPanel panel = new(cornerRadius: window.CornerRadius);
                Stretch(panel, ShadowMargin, ShadowMargin);
                window.Panel = panel;

                // There is no title bar, so the panel itself moves the window
                Vector2 cursorStart = new(0, 0), windowStart = new(0, 0);
                panel.InteractiveSurface.EnableMouseActions.SetStaticState(true);
                panel.InteractiveSurface.OnDragStart += () =>
                {
                    cursorStart = Win32APIs.GetCursorPosition();
                    windowStart = window.Shape.Position;
                };
                panel.InteractiveSurface.OnDrag += _ => window.Shape.Position = windowStart + (Win32APIs.GetCursorPosition() - cursorStart);

                ContentPane content = new(panel);
                Stretch(content, window.ContentPadding, (window.TitleBarHeight + window.ContentPadding) / 2);
                content.Transform.LocalPosition.SetStaticState(new(0, (window.TitleBarHeight - window.ContentPadding) / 2));
                content.SetParent(panel);
                window._content = content;

                if (window.TitleBarHeight > 0) CreateTitleBar(panel);

                FContext.GetKeyboardInputManager()?.RegisterKeybind(new() { VKCode = 0x1B, OnKeybindExecuted = () => { if (window.CloseOnEscape) window.Close(); } });
                return new() { panel };
            }

            private static void Stretch(UIObject obj, float horizontal, float vertical)
            {
                obj.Layout.StretchHorizontal.SetStaticState(true);
                obj.Layout.StretchVertical.SetStaticState(true);
                obj.Layout.MarginHorizontal.SetStaticState(horizontal);
                obj.Layout.MarginVertical.SetStaticState(vertical);
            }

            private void CreateTitleBar(UIObject panel)
            {
                float height = window.TitleBarHeight;
                float size = MathF.Min(28, height);
                float right = (height - size) / 2 + 4;

                void AddButton(string icon, Action onClick)
                {
                    FColorPanelButton button = new(icon, onClick);
                    button.Transform.Size.SetStaticState(new(size, size));
                    Place(button, new(1, 0), new(-right, (height - size) / 2));
                    right += size + 4;
                }

                void Place(UIObject obj, Vector2 corner, Vector2 position)
                {
                    obj.Layout.Alignment.SetStaticState(corner);
                    obj.Layout.AlignmentAnchor.SetStaticState(corner);
                    obj.Transform.LocalPosition.SetStaticState(position);
                    obj.SetParent(panel);
                }

                if (window.ShowCloseButton) AddButton(FColorPanelButton.Close, window.Close);
                if (window.ShowMinimizeButton) AddButton(FColorPanelButton.Minimize, window.Minimize);
                if (!window.ShowTitle || window._title.Length == 0) return;

                // Centered in the window, so keep the same distance to both sides
                var align = new TextAlign() { HorizontalAlign = TextAlign.AlignType.Middle, VerticalAlign = TextAlign.AlignType.Middle };
                float reserved = right;
                FText title = new(TextModelFactory.CreateBasic(window._title, 14, bold: true, align: align),
                    size: () => new(MathF.Max(1, window.PanelSize.x - 2 * reserved), 24));
                Place(title, new(0.5f, 0), new(0, (height - 24) / 2));
            }
        }
    }
}
