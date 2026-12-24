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

        private FCompositionBackdrop? _composition;
        private bool _compositionFailed;
        private bool _shown;
        private int _renderedFrames;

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
                _composition?.Dispose();
                _composition = null;
            };
        }

        protected override IntPtr CreateWindow(WNDCLASSEX wndClass, Vector2 position, Vector2 size)
        {
            var level = _creatingLevel ?? throw new InvalidOperationException("FMenuWindow has to be created with FMenuWindow.Create");

            int exStyle = FMenuNative.WS_EX_NOREDIRECTIONBITMAP | FMenuNative.WS_EX_TOOLWINDOW | FMenuNative.WS_EX_TOPMOST;

            // Only the root level takes the keyboard focus. Submenus never activate, so the root keeps receiving the keys
            if (level.Depth > 0) exStyle |= FMenuNative.WS_EX_NOACTIVATE;

            // DWM only draws Mica / Mica Alt on windows that have a caption, plain popups get the flat fallback color.
            // The caption is given, then its non client area is removed again in the subclass below
            bool needsCaption = NeedsCaption(level.Session.Backdrop);
            int style = FMenuNative.WS_POPUP | (needsCaption ? FMenuNative.WS_CAPTION : 0);

            var hwnd = Win32APIs.CreateWindowExA(
                dwExStyle: exStyle,
                lpClassName: ClassName,
                lpWindowName: null!,
                dwStyle: style,
                x: (int)position.x,
                y: (int)position.y,
                nWidth: (int)size.x,
                nHeight: (int)size.y,
                hWndParent: IntPtr.Zero,
                hMenu: IntPtr.Zero,
                hInstance: wndClass.hInstance,
                lpParam: IntPtr.Zero);

            if (needsCaption && hwnd != IntPtr.Zero)
            {
                FMenuNative.SetWindowSubclass(hwnd, _captionSubclass, UIntPtr.Zero, UIntPtr.Zero);
                // Re-run WM_NCCALCSIZE so the client area covers the whole window
                FMenuNative.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    FMenuNative.SWP_NOMOVE | FMenuNative.SWP_NOSIZE | FMenuNative.SWP_NOZORDER | FMenuNative.SWP_NOACTIVATE | FMenuNative.SWP_FRAMECHANGED);
            }

            return hwnd;
        }

        private static bool NeedsCaption(FMenuBackdrop backdrop) => backdrop is FMenuBackdrop.Mica or FMenuBackdrop.MicaAlt;

        // Kept in a static field so the delegate is never collected while a window uses it
        private static readonly FMenuNative.SUBCLASSPROC _captionSubclass = CaptionSubclassProc;

        private static IntPtr CaptionSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData)
        {
            switch (msg)
            {
                case FMenuNative.WM_NCCALCSIZE when wParam != IntPtr.Zero:
                    // No non client area: no title bar and no frame, the client area is the whole window
                    return IntPtr.Zero;

                case FMenuNative.WM_NCACTIVATE:
                    // Mica falls back to a flat color on inactive windows. Submenus never activate, and the root
                    // closes as soon as it loses activation anyway, so every menu window always reports itself active
                    return FMenuNative.DefSubclassProc(hWnd, msg, new IntPtr(1), lParam);

                case FMenuNative.WM_NCDESTROY:
                    FMenuNative.RemoveWindowSubclass(hWnd, _captionSubclass, id);
                    break;
            }

            return FMenuNative.DefSubclassProc(hWnd, msg, wParam, lParam);
        }

        private void ApplyDwmAttributes()
        {
            int dark = Session.Palette.IsDark ? 1 : 0;
            FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            int corner, backdrop;
            bool extendFrame;

            switch (Session.Backdrop)
            {
                case FMenuBackdrop.Acrylic:
                    corner = FMenuNative.DWMWCP_ROUND; backdrop = FMenuNative.DWMSBT_TRANSIENTWINDOW; extendFrame = true; break;
                case FMenuBackdrop.Mica:
                    corner = FMenuNative.DWMWCP_ROUND; backdrop = FMenuNative.DWMSBT_MAINWINDOW; extendFrame = true; break;
                case FMenuBackdrop.MicaAlt:
                    corner = FMenuNative.DWMWCP_ROUND; backdrop = FMenuNative.DWMSBT_TABBEDWINDOW; extendFrame = true; break;
                case FMenuBackdrop.Solid:
                    corner = FMenuNative.DWMWCP_ROUND; backdrop = FMenuNative.DWMSBT_NONE; extendFrame = true; break;
                default:
                    // Composition: the window is fully transparent, FenUI draws shape, border and shadow itself
                    corner = FMenuNative.DWMWCP_DONOTROUND; backdrop = FMenuNative.DWMSBT_NONE; extendFrame = false;
                    int noBorder = unchecked((int)FMenuNative.DWMWA_COLOR_NONE);
                    FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));
                    break;
            }

            FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

            if (extendFrame)
            {
                // Required for the system backdrop and the DWM shadow on a popup window
                var margins = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
                FMenuNative.DwmExtendFrameIntoClientArea(hWnd, ref margins);
            }

            FMenuNative.DwmSetWindowAttribute(hWnd, FMenuNative.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }

        protected override void SetupWindowLogicOnBegin()
        {
            base.SetupWindowLogicOnBegin();

            // Menus never get resized interactively; keep the swap chain at exactly the window size
            if (RenderResources != null)
                RenderResources.Method = WindowRenderResources.ResizingMethod.PerFrame;

            if (Session.Backdrop == FMenuBackdrop.Composition)
            {
                _composition = FCompositionBackdrop.TryCreate(hWnd, out var error);
                if (_composition == null)
                {
                    // Degrade gracefully: same shape and shadow, just without the blur
                    FLogger.Warn($"Context menu composition backdrop unavailable, falling back to an opaque background: {error}");
                    _compositionFailed = true;
                }
                else
                {
                    float radius = Session.Style.CornerRadius * Level.Scale;
                    _composition.SetShape(Level.PanelInset, Level.PanelInset, Level.PanelRect.Width, Level.PanelRect.Height, radius);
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

            switch (Session.Backdrop)
            {
                case FMenuBackdrop.Composition:
                    {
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

                        var fill = palette.Fill;
                        if (_compositionFailed)
                            fill = palette.IsDark ? new SKColor(43, 43, 45, 250) : new SKColor(246, 246, 246, 250);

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
                        break;
                    }

                default:
                    if (palette.Fill.Alpha > 0)
                    {
                        using var fillPaint = new SKPaint { Color = palette.Fill };
                        canvas.DrawRect(panel, fillPaint);
                    }
                    break;
            }
        }

        public override bool IsAreaClickable(Vector2 mousePosition)
        {
            if (Level.PanelInset == 0) return true;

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

            // A window that never got activated starts out with an inactive frame, which turns Mica into its fallback color
            if (NeedsCaption(Session.Backdrop))
                FMenuNative.SendMessage(hWnd, FMenuNative.WM_NCACTIVATE, new IntPtr(1), IntPtr.Zero);
        }
    }
}
