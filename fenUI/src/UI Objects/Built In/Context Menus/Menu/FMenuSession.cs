using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// One open context menu: the chain of menu levels (root + open submenus), each running in its own window and thread.
    /// The session is the only place where the levels talk to each other. Everything in here is thread safe;
    /// level specific work is always forwarded to the level's own logic thread.
    /// </summary>
    internal sealed class FMenuSession
    {
        public FContextMenuStyle Style { get; }
        public FMenuPalette Palette { get; }
        public FMenuBackdrop Backdrop { get; }
        public FWindow? Owner { get; }

        public bool IsFinished { get; private set; }

        /// <summary>
        /// Set while the selected item blinks. All levels stop reacting to input
        /// </summary>
        public volatile bool IsCommitting;

        /// <summary>
        /// The level that receives keyboard input
        /// </summary>
        public volatile int KeyboardDepth;

        public DateTime OpenedAt { get; private set; }
        public POINT OpenPoint { get; private set; }

        /// <summary>
        /// Whether the cursor travelled away from where the menu was opened
        /// </summary>
        public volatile bool CursorMovedSinceOpen;

        /// <summary>
        /// A button release right after opening, without moving, belongs to the click that opened the menu
        /// (when it was opened on mouse down) and must not select anything
        /// </summary>
        public bool ShouldIgnoreRelease()
            => !CursorMovedSinceOpen && (DateTime.Now - OpenedAt).TotalSeconds < 0.6;

        public event Action? OnFinished;

        private readonly FMenu _rootMenu;
        private readonly Action<FMenuResult>? _onClosed;
        private readonly object _lock = new();
        private readonly List<FMenuLevel> _levels = new();
        private bool _anyLevelWasForeground;

        public FMenuSession(FMenu menu, FContextMenuStyle style, FWindow? owner, Action<FMenuResult>? onClosed)
        {
            _rootMenu = menu;
            Style = style;
            Owner = owner;
            _onClosed = onClosed;

            Backdrop = style.Backdrop;
            // The DWM backdrops need Windows 11, use the composition blur (Windows 10 1903+) or a solid background otherwise
            if (!FMenuNative.IsWindows11OrGreater && Backdrop is FMenuBackdrop.Acrylic or FMenuBackdrop.Mica or FMenuBackdrop.MicaAlt)
                Backdrop = FCompositionBackdrop.IsSupported ? FMenuBackdrop.Composition : FMenuBackdrop.Solid;
            if (Backdrop == FMenuBackdrop.Composition && !FCompositionBackdrop.IsSupported)
                Backdrop = FMenuNative.IsWindows11OrGreater ? FMenuBackdrop.Acrylic : FMenuBackdrop.Solid;

            Palette = FMenuPalette.Resolve(style, Backdrop);
        }

        public void Start(Vector2 screenPoint)
        {
            OpenedAt = DateTime.Now;
            OpenPoint = new POINT { x = (int)screenPoint.x, y = (int)screenPoint.y };

            if (_rootMenu.Entries.Count == 0)
            {
                Finish(null);
                return;
            }

            OpenLevel(_rootMenu, 0, FMenuPlacement.AtPoint(OpenPoint), selectFirst: false);
        }

        #region Levels

        public FMenuLevel? OpenLevel(FMenu menu, int depth, FMenuPlacement placement, bool selectFirst)
        {
            FMenuLevel level;
            lock (_lock)
            {
                if (IsFinished) return null;

                CloseLevelsFromLocked(depth);
                level = new FMenuLevel(this, menu, depth, placement, selectFirst);
                _levels.Add(level);
            }

            level.Start();
            return level;
        }

        public FMenuLevel? GetLevel(int depth)
        {
            lock (_lock) return depth >= 0 && depth < _levels.Count ? _levels[depth] : null;
        }

        public int LevelCount { get { lock (_lock) return _levels.Count; } }

        public void CloseLevelsFrom(int depth)
        {
            lock (_lock) CloseLevelsFromLocked(depth);
            if (KeyboardDepth >= depth) KeyboardDepth = Math.Max(0, depth - 1);
        }

        private void CloseLevelsFromLocked(int depth)
        {
            for (int i = _levels.Count - 1; i >= Math.Max(0, depth); i--)
            {
                _levels[i].Close();
                _levels.RemoveAt(i);
            }
        }

        /// <summary>
        /// The depth of the level whose panel contains the screen point, or -1
        /// </summary>
        public int LevelAt(POINT p)
        {
            lock (_lock)
            {
                // Deepest first, submenus may overlap their parent
                for (int i = _levels.Count - 1; i >= 0; i--)
                    if (_levels[i].IsPlaced && _levels[i].PanelRect.Contains(p)) return i;
            }
            return -1;
        }

        public bool IsSessionWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            lock (_lock) return _levels.Any(x => x.Hwnd == hwnd);
        }

        internal void MarkForeground() => _anyLevelWasForeground = true;

        #endregion

        #region Input routing

        public void RouteKey(int vk)
        {
            if (IsFinished || IsCommitting) return;

            if (vk == FMenuNative.VK_ESCAPE || vk == FMenuNative.VK_TAB || vk == FMenuNative.VK_APPS)
            {
                Dismiss();
                return;
            }

            var level = GetLevel(KeyboardDepth) ?? GetLevel(LevelCount - 1);
            level?.Post(w => w.View?.HandleKey(vk));
        }

        public void RouteChar(char c)
        {
            if (IsFinished || IsCommitting || char.IsControl(c)) return;
            var level = GetLevel(KeyboardDepth) ?? GetLevel(LevelCount - 1);
            level?.Post(w => w.View?.HandleTypeAhead(c));
        }

        public void RouteWheel(float delta)
        {
            if (IsFinished) return;

            int depth = LevelAt(FMenuNative.CursorPos());
            var level = GetLevel(depth >= 0 ? depth : KeyboardDepth);
            level?.Post(w => w.View?.HandleWheel(delta));
        }

        #endregion

        #region Closing

        public void Commit(FMenuItem item) => Finish(item);

        public void Dismiss() => Finish(null);

        private void Finish(FMenuItem? item)
        {
            lock (_lock)
            {
                if (IsFinished) return;
                IsFinished = true;
                CloseLevelsFromLocked(0);
            }

            // Give the focus back to the window that opened the menu
            if (_anyLevelWasForeground && Owner != null && !Owner._disposingOrDisposed)
            {
                var fg = FMenuNative.GetForegroundWindow();
                if (fg == IntPtr.Zero || !FMenuNative.IsWindow(fg) || IsMenuWindowClass(fg))
                    FMenuNative.SetForegroundWindow(Owner.hWnd);
            }

            if (item != null && item.IsCheckable)
                item.IsChecked = !item.IsChecked;

            var result = item == null ? FMenuResult.Dismissed : new FMenuResult(item);

            Action deliver = () =>
            {
                try
                {
                    if (item != null)
                    {
                        if (item.IsCheckable) item.OnToggled?.Invoke(item.IsChecked);
                        item.OnClick?.Invoke();
                    }
                    _onClosed?.Invoke(result);
                }
                catch (Exception e)
                {
                    FLogger.Error($"Exception in context menu callback: {e}");
                    throw;
                }
            };

            if (Owner != null && !Owner._disposingOrDisposed && Owner.LogicDispatcher != null)
                Owner.LogicDispatcher.Invoke(deliver);
            else
                ThreadPool.QueueUserWorkItem(_ => deliver());

            OnFinished?.Invoke();
        }

        private static bool IsMenuWindowClass(IntPtr hwnd)
        {
            var sb = new System.Text.StringBuilder(64);
            return GetClassName(hwnd, sb, sb.Capacity) > 0 && sb.ToString() == FMenuWindow.ClassName;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

        #endregion
    }

    /// <summary>
    /// Where a level should appear
    /// </summary>
    internal readonly struct FMenuPlacement
    {
        public bool IsSubmenu { get; init; }
        public POINT Point { get; init; }

        /// <summary>
        /// Submenus: screen rect of the parent row (physical pixels)
        /// </summary>
        public RECT AnchorRow { get; init; }
        /// <summary>
        /// Submenus: screen rect of the parent menu panel (physical pixels)
        /// </summary>
        public RECT ParentPanel { get; init; }
        public bool PreferLeft { get; init; }

        public static FMenuPlacement AtPoint(POINT p) => new() { IsSubmenu = false, Point = p };
    }

    /// <summary>
    /// One level of a menu session: its layout, its screen placement and (once created) its window
    /// </summary>
    internal sealed class FMenuLevel
    {
        public FMenuSession Session { get; }
        public FMenu Menu { get; }
        public int Depth { get; }
        public bool SelectFirst { get; }

        public FMenuLayout Layout { get; }

        /// <summary>
        /// DPI scale of the monitor the level is placed on
        /// </summary>
        public float Scale { get; private set; } = 1f;

        /// <summary>
        /// Screen rect of the visible menu panel (physical pixels)
        /// </summary>
        public RECT PanelRect { get; private set; }
        /// <summary>
        /// Screen rect of the window. Bigger than the panel when FenUI draws the shadow itself
        /// </summary>
        public RECT WindowRect { get; private set; }
        /// <summary>
        /// Panel offset inside the window (physical pixels)
        /// </summary>
        public int PanelInset { get; private set; }

        /// <summary>
        /// Visible panel height in logical pixels. Smaller than the layout content height when the menu scrolls
        /// </summary>
        public float VisibleHeight { get; private set; }

        public bool OpensLeft { get; private set; }
        public bool IsPlaced { get; private set; }

        private volatile FMenuWindow? _window;
        public FMenuWindow? Window => _window;
        public IntPtr Hwnd => _window?.hWnd ?? IntPtr.Zero;

        private volatile bool _closed;
        public bool IsClosed => _closed;

        private readonly object _lock = new();
        private readonly List<Action<FMenuWindow>> _pending = new();

        public FMenuLevel(FMenuSession session, FMenu menu, int depth, FMenuPlacement placement, bool selectFirst)
        {
            Session = session;
            Menu = menu;
            Depth = depth;
            SelectFirst = selectFirst;

            Layout = FMenuLayout.Measure(menu, session.Style);
            Place(placement);
        }

        private void Place(FMenuPlacement placement)
        {
            var style = Session.Style;

            POINT reference = placement.IsSubmenu
                ? new POINT { x = placement.PreferLeft ? placement.ParentPanel.left : placement.ParentPanel.right, y = placement.AnchorRow.top }
                : placement.Point;

            var (scale, work) = FMenuNative.GetMonitorMetrics(reference);
            Scale = scale;

            int edge = (int)MathF.Round(4 * scale);
            int w = (int)MathF.Ceiling(Layout.Width * scale);
            int h = (int)MathF.Ceiling(Layout.ContentHeight * scale);

            int maxH = (work.bottom - work.top) - edge * 2;
            if (h > maxH) h = maxH;
            VisibleHeight = h / scale;

            int x, y;
            if (!placement.IsSubmenu)
            {
                var p = placement.Point;

                // Below right of the cursor, flipped to the left / top if there's no room (like macOS)
                x = p.x + 1;
                if (x + w > work.right - edge) x = p.x - w - 1;

                y = p.y + 1;
                if (y + h > work.bottom - edge) y = p.y - h - 1;
                OpensLeft = false;
            }
            else
            {
                int overlap = (int)MathF.Round(2 * scale);
                int rightX = placement.ParentPanel.right - overlap;
                int leftX = placement.ParentPanel.left - w + overlap;

                bool fitsRight = rightX + w <= work.right - edge;
                bool fitsLeft = leftX >= work.left + edge;

                // Keep opening in the direction of the parent, as long as it fits
                OpensLeft = placement.PreferLeft ? (fitsLeft || !fitsRight) : (!fitsRight && fitsLeft);
                x = OpensLeft ? leftX : rightX;

                // First row of the submenu aligned with the parent row
                y = placement.AnchorRow.top - (int)MathF.Round(style.VerticalPadding * scale);
            }

            x = Math.Clamp(x, work.left + edge, Math.Max(work.left + edge, work.right - edge - w));
            y = Math.Clamp(y, work.top + edge, Math.Max(work.top + edge, work.bottom - edge - h));

            PanelRect = new RECT { left = x, top = y, right = x + w, bottom = y + h };

            PanelInset = Session.Backdrop == FMenuBackdrop.Composition ? (int)MathF.Ceiling(style.ShadowMargin * scale) : 0;
            WindowRect = PanelRect.Inflate(PanelInset);
            IsPlaced = true;
        }

        public void Start()
        {
            var thread = new Thread(() =>
            {
                FMenuWindow? window = null;
                try
                {
                    window = FMenuWindow.Create(this);

                    lock (_lock)
                    {
                        _window = window;
                        if (_closed)
                        {
                            // Closed while being created
                            FMenuNative.PostMessage(window.hWnd, FMenuNative.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        }
                        else
                        {
                            foreach (var p in _pending) { var action = p; window.LogicDispatcher.Invoke(() => action(window)); }
                        }
                        _pending.Clear();
                    }

                    window.BeginWindowLoop();
                }
                catch (Exception e)
                {
                    FLogger.Error($"Context menu level {Depth} crashed: {e}");
                    Session.Dismiss();
                }
            });

            thread.Name = $"fenUI Context Menu (level {Depth})";
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        /// <summary>
        /// Runs the action on the level's logic thread
        /// </summary>
        public void Post(Action<FMenuWindow> action)
        {
            lock (_lock)
            {
                if (_closed) return;
                var w = _window;
                if (w == null) { _pending.Add(action); return; }
                w.LogicDispatcher.Invoke(() => { if (!_closed) action(w); });
            }
        }

        public void Close()
        {
            lock (_lock)
            {
                if (_closed) return;
                _closed = true;
                _pending.Clear();

                var w = _window;
                if (w != null)
                {
                    // Hide right away so closing feels instant, the window thread cleans up on its own
                    FMenuNative.ShowWindowAsync(w.hWnd, FMenuNative.SW_HIDE);
                    FMenuNative.PostMessage(w.hWnd, FMenuNative.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
            }
        }
    }
}
