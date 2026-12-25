using FenUISharp.Backdrop;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using SkiaSharp;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// The native top level window of one menu level. Created and run on its own thread by <see cref="FMenuLevel"/>
    /// </summary>
    internal sealed class FMenuWindow : FWindow
    {
        public const string ClassName = "fenUIContextMenu";

        [ThreadStatic]
        private static FMenuLevel? _creatingLevel;

        public FMenuLevel Level { get; }
        public FMenuSession Session => Level.Session;
        internal FMenuView? View { get; private set; }

        private DesktopBackdropLayer.Region? _backdrop;
        private bool _blurFailed;
        private bool _shown;
        private int _renderedFrames;

        private bool _fadingOut;
        private float _fadeTime;

        public static FMenuWindow Create(FMenuLevel level)
        {
            // CreateWindow is called from the base constructor, before any field of this class is assigned
            _creatingLevel = level;
            try { return new FMenuWindow(level); }
            finally { _creatingLevel = null; }
        }

        private FMenuWindow(FMenuLevel level)
            : base("Context Menu", ClassName,
                  new Vector2(level.WindowRect.left, level.WindowRect.top),
                  new Vector2(level.WindowRect.Width, level.WindowRect.Height))
        {
            Level = level;

            Properties.UseSystemDarkMode = Session.Palette.IsDark;
            WindowThemeManager.SetTheme(Resources.GetTheme(Session.Palette.IsDark ? "default-dark" : "default-light"));

            ApplyDwmAttributes();

            Callbacks.OnKeyPressed += vk => Session.RouteKey(vk);
            Callbacks.OnKeyboardInputTextReceived += c => Session.RouteChar(c);
            Callbacks.OnMouseScroll += d => Session.RouteWheel(d);
            Callbacks.OnEndRender += OnFrameRendered;
            Callbacks.OnWindowDestroy += () =>
            {
                _backdrop?.Dispose();
                _backdrop = null;
            };
        }

        protected override IntPtr CreateWindow(WNDCLASSEX wndClass, Vector2 position, Vector2 size)
        {
            var level = _creatingLevel ?? throw new InvalidOperationException("FMenuWindow has to be created with FMenuWindow.Create");

            int exStyle = FMenuNative.WS_EX_NOREDIRECTIONBITMAP | FMenuNative.WS_EX_TOOLWINDOW | FMenuNative.WS_EX_TOPMOST;

            // Only the root level takes the keyboard focus. Submenus never activate, so the root keeps receiving the keys
            if (level.Depth > 0) exStyle |= FMenuNative.WS_EX_NOACTIVATE;

            return Win32APIs.CreateWindowExA(
                dwExStyle: exStyle,
                lpClassName: ClassName,
                lpWindowName: null!,
                dwStyle: FMenuNative.WS_POPUP,
                x: (int)position.x,
                y: (int)position.y,
                nWidth: (int)size.x,
                nHeight: (int)size.y,
                hWndParent: IntPtr.Zero,
                hMenu: IntPtr.Zero,
                hInstance: wndClass.hInstance,
                lpParam: IntPtr.Zero);
        }

        private void ApplyDwmAttributes()
        {
            int dark = Session.Palette.IsDark ? 1 : 0;
            FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            // The window itself is invisible, FenUI draws the shape, border and shadow
            int corner = FMenuNative.DWMWCP_DONOTROUND;
            FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            int noBorder = unchecked((int)FMenuNative.DWMWA_COLOR_NONE);
            FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));
        }

        protected override void SetupWindowLogicOnBegin()
        {
            base.SetupWindowLogicOnBegin();

            // Menus never get resized interactively; keep the swap chain at exactly the window size
            if (RenderResources != null)
                RenderResources.Method = WindowRenderResources.ResizingMethod.PerFrame;

            if (Session.Backdrop == FMenuBackdrop.Blur)
            {
                _backdrop = Surface.GetDesktopLayer()?.CreateRegion();
                if (_backdrop == null)
                {
                    // Degrade gracefully: same shape and shadow, just without the blur
                    _blurFailed = true;
                }
                else
                {
                    float radius = Session.Style.CornerRadius * Level.Scale;
                    using var shape = new SKPath();
                    shape.AddRoundRect(SKRect.Create(Level.PanelInset, Level.PanelInset, Level.PanelRect.Width, Level.PanelRect.Height), radius, radius);
                    _backdrop.SetShape(shape);
                    _backdrop.SetEffect(30f * Level.Scale, 1.6f, 1f);
                    _backdrop.SetOpacity(1);
                }
            }

            var pane = Surface.RootViewPane ?? throw new InvalidOperationException("Root view pane missing");
            pane.AnimateViewModelSwap = false;

            View = new FMenuView(this);
            pane.SilentSetView(View);

            FullRedraw();
        }

        internal override void ClearSurface(SKCanvas canvas)
            => canvas.Clear(SKColors.Transparent);

        /// <summary>
        /// Draws the menu background in physical pixels, below all UIObjects
        /// </summary>
        internal override void DrawBackdrop(SKCanvas canvas)
        {
            var palette = Session.Palette;
            float s = Level.Scale;
            var panel = SKRect.Create(Level.PanelInset, Level.PanelInset, Level.PanelRect.Width, Level.PanelRect.Height);

            float radius = Session.Style.CornerRadius * s;
            using var shape = new SKRoundRect(panel, radius);

            // Soft drop shadow, only outside of the panel so it doesn't darken the translucent fill
            int save = canvas.Save();
            canvas.ClipRoundRect(shape, SKClipOperation.Difference, true);
            using (var shadow = new SKPaint { IsAntialias = true, Color = palette.Shadow })
            {
                using var wide = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 11f * s);
                shadow.MaskFilter = wide;
                using var wideShape = new SKRoundRect(SKRect.Create(panel.Left, panel.Top + 7f * s, panel.Width, panel.Height), radius);
                canvas.DrawRoundRect(wideShape, shadow);

                using var tight = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 1.2f * s);
                shadow.MaskFilter = tight;
                shadow.Color = palette.Shadow.WithAlpha((byte)(palette.Shadow.Alpha * 0.6f));
                using var tightShape = new SKRoundRect(SKRect.Create(panel.Left, panel.Top + 0.5f * s, panel.Width, panel.Height), radius);
                canvas.DrawRoundRect(tightShape, shadow);
            }
            canvas.RestoreToCount(save);

            var fill = _blurFailed ? palette.SolidFill : palette.Fill;
            using (var fillPaint = new SKPaint { IsAntialias = true, Color = fill })
                canvas.DrawRoundRect(shape, fillPaint);

            // Hairline borders: dark outside, light inside (the macOS look)
            float px = MathF.Max(1f, MathF.Round(s));
            using var border = new SKPaint { IsAntialias = true, IsStroke = true, StrokeWidth = px };

            border.Color = palette.BorderOuter;
            var outer = panel; outer.Inflate(px * 0.5f, px * 0.5f);
            using (var outerShape = new SKRoundRect(outer, radius + px * 0.5f)) canvas.DrawRoundRect(outerShape, border);

            border.Color = palette.BorderInner;
            var inner = panel; inner.Inflate(-px * 0.5f, -px * 0.5f);
            using (var innerShape = new SKRoundRect(inner, MathF.Max(0, radius - px * 0.5f))) canvas.DrawRoundRect(innerShape, border);
        }

        /// <summary>
        /// Hides the window right away so closing feels instant, the window thread cleans up on its own. Can be called from any thread
        /// </summary>
        public void CloseNow()
        {
            FMenuNative.ShowWindowAsync(hWnd, FMenuNative.SW_HIDE);
            FMenuNative.PostMessage(hWnd, FMenuNative.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>
        /// Fades the window out and closes it afterwards. Has to be called on the thread of the window
        /// </summary>
        public void BeginFadeOut()
        {
            if (_shown) _fadingOut = true;
            else CloseNow();
        }

        protected override void Update()
        {
            base.Update();
            if (!_fadingOut) return;

            _fadeTime += Time.DeltaTime;
            float t = _fadeTime / Session.Style.FadeOutDuration;
            if (t >= 1)
            {
                _fadingOut = false;
                Properties.Opacity = 0;
                CloseNow();
                return;
            }

            Properties.Opacity = 1 - BezierEasing.EaseInOut(t);
        }

        public override bool IsAreaClickable(Vector2 mousePosition)
        {
            // Don't block what's below while fading out
            if (_fadingOut) return false;

            // The shadow margin is click-through
            var p = mousePosition;
            int inset = Level.PanelInset;
            return p.x >= inset && p.y >= inset && p.x < inset + Level.PanelRect.Width && p.y < inset + Level.PanelRect.Height;
        }

        private void OnFrameRendered()
        {
            if (_shown || View == null || !View.IsReady) return;

            // Let one complete frame reach the screen before showing, so the window never flashes empty
            if (++_renderedFrames < 2) return;
            _shown = true;

            if (Level.IsClosed || Session.IsFinished) return;

            if (Level.Depth == 0)
            {
                FMenuNative.ShowWindow(hWnd, FMenuNative.SW_SHOW);
                FMenuNative.SetForegroundWindow(hWnd);

                // Keep the title bar of the window that opened the menu looking active, like a native menu does
                if (Session.Owner != null && !Session.Owner._disposingOrDisposed)
                    FMenuNative.PostMessage(Session.Owner.hWnd, FMenuNative.WM_NCACTIVATE, new IntPtr(1), IntPtr.Zero);
            }
            else
            {
                FMenuNative.ShowWindow(hWnd, FMenuNative.SW_SHOWNOACTIVATE);
            }

            FMenuNative.SetWindowPos(hWnd, FMenuNative.HWND_TOPMOST, 0, 0, 0, 0,
                FMenuNative.SWP_NOMOVE | FMenuNative.SWP_NOSIZE | FMenuNative.SWP_NOACTIVATE);
        }
    }
}
