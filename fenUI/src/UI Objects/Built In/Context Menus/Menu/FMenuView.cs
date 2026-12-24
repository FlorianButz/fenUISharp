using System.Diagnostics;
using FenUISharp.AnimatedVectors;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using SkiaSharp;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// The content and interaction logic of one menu level. Runs on the level's window thread.
    /// </summary>
    /// <remarks>
    /// Input is polled (cursor position and button state) instead of relying on window messages. This makes the
    /// behaviour independent of which window currently has the mouse capture, which is what enables the
    /// macOS press-drag-release selection and reliable outside-click dismissal across all menu windows.
    /// </remarks>
    internal sealed class FMenuView : View
    {
        private const int NoDefer = int.MinValue;
        private const float ScrollArrowHeight = 18f;

        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private static double Now => _clock.Elapsed.TotalSeconds;

        public FMenuWindow Window { get; }
        public FMenuLevel Level => Window.Level;
        public FMenuSession Session => Window.Session;
        public FContextMenuStyle Style => Session.Style;
        public FMenuPalette Palette => Session.Palette;
        public FMenuLayout MenuLayout => Level.Layout;

        public bool IsReady { get; private set; }

        /// <summary>
        /// Index into MenuLayout.Rows of the highlighted row, or -1
        /// </summary>
        public int Highlight { get; private set; } = -1;

        public float Scroll { get; private set; }
        public float MaxScroll { get; private set; }
        public bool IsScrollable => MaxScroll > 0.5f;
        public bool ShowUpArrow => IsScrollable && Scroll > 0.5f;
        public bool ShowDownArrow => IsScrollable && Scroll < MaxScroll - 0.5f;

        private readonly List<FMenuRowVisual> _rows = new();

        private int _submenuRow = -1;
        private int _pendingSubmenuRow = -1;
        private double _pendingSubmenuAt;

        private bool _blinking;
        private double _blinkStart;
        private int _blinkRow = -1;

        private bool _lDown, _rDown, _mDown;

        // Clicks reported by window messages. Polling alone misses clicks that go down and up within a single frame
        private volatile bool _messagePressed, _messageReleased;
        private bool _wasForeground;

        private POINT _lastCursor;
        private POINT _aimOrigin;
        private double _aimOriginTime;
        private double _aimDeferUntil;
        private double _lastMoveTime;
        private int _deferredHover = NoDefer;
        private bool _firstFrame = true;

        private double _lastFrameTime;

        private string _typeAhead = "";
        private double _typeAheadTime;

        public FMenuView(FMenuWindow window)
        {
            Window = window;
        }

        public override List<UIObject> Create()
        {
            float inset = Level.PanelInset / Level.Scale;
            MaxScroll = MathF.Max(0, MenuLayout.ContentHeight - Level.VisibleHeight);

            var container = new FMenuContainer(this, new Vector2(inset, inset), new Vector2(MenuLayout.Width, Level.VisibleHeight));

            foreach (var row in MenuLayout.Rows)
            {
                var visual = new FMenuRowVisual(this, row);
                visual.SetParent(container);
                _rows.Add(visual);
            }

            var result = new List<UIObject> { container };

            if (IsScrollable)
            {
                var up = new FMenuScrollArrow(this, isUp: true, new Vector2(inset, inset));
                var down = new FMenuScrollArrow(this, isUp: false, new Vector2(inset, inset + Level.VisibleHeight - ScrollArrowHeight));
                result.Add(up);
                result.Add(down);
            }

            return result;
        }

        public override void OnViewShown()
        {
            base.OnViewShown();

            // Snapshot the button state so a button that's still held from opening the menu is not seen as a new press
            _lDown = FMenuNative.IsKeyDown(FMenuNative.VK_LBUTTON);
            _rDown = FMenuNative.IsKeyDown(FMenuNative.VK_RBUTTON);
            _mDown = FMenuNative.IsKeyDown(FMenuNative.VK_MBUTTON);
            _lastCursor = FMenuNative.CursorPos();
            _aimOrigin = _lastCursor;
            _lastFrameTime = Now;

            Window.Callbacks.ClientMouseAction += code =>
            {
                if (code.state == MouseInputState.Down) _messagePressed = true;
                else if (code.button != MouseInputButton.Middle) _messageReleased = true;
            };

            if (Level.SelectFirst)
                SetHighlight(FindSelectable(-1, +1, wrap: false));

            FContext.GetCurrentDispatcher().InvokeLater(() =>
            {
                foreach (var row in _rows) row.PlayOpenAnimation();
            }, 1L);

            IsReady = true;
        }

        #region Per frame logic

        public override void Update()
        {
            if (!IsReady || Session.IsFinished || Level.IsClosed) return;

            double now = Now;
            float dt = (float)Math.Min(0.1, now - _lastFrameTime);
            _lastFrameTime = now;

            var cursor = FMenuNative.CursorPos();

            bool l = FMenuNative.IsKeyDown(FMenuNative.VK_LBUTTON);
            bool r = FMenuNative.IsKeyDown(FMenuNative.VK_RBUTTON);
            bool m = FMenuNative.IsKeyDown(FMenuNative.VK_MBUTTON);
            bool pressed = (l && !_lDown) || (r && !_rDown) || (m && !_mDown) || _messagePressed;
            bool released = (!l && _lDown) || (!r && _rDown) || _messageReleased;
            _lDown = l; _rDown = r; _mDown = m;
            _messagePressed = _messageReleased = false;

            // The root level watches the session as a whole
            if (Level.Depth == 0)
            {
                var fg = FMenuNative.GetForegroundWindow();
                if (fg == Window.hWnd)
                {
                    _wasForeground = true;
                    Session.MarkForeground();
                }
                else if (_wasForeground && !Session.IsSessionWindow(fg))
                {
                    // Another app or window got activated (Alt+Tab, click into the taskbar...)
                    Session.Dismiss();
                    return;
                }

                if (pressed && Session.LevelAt(cursor) < 0)
                {
                    Session.Dismiss();
                    return;
                }
            }

            if (_blinking)
            {
                UpdateBlink(now);
                return;
            }
            if (Session.IsCommitting) return;

            // Forget a submenu that has been closed from somewhere else (keyboard, parent level...)
            if (_submenuRow >= 0 && Session.GetLevel(Level.Depth + 1) == null)
                _submenuRow = -1;

            bool moved = cursor.x != _lastCursor.x || cursor.y != _lastCursor.y;
            if (_firstFrame)
            {
                // A menu that opens right under the cursor reacts immediately. Otherwise the first frame must not
                // clear a highlight made by the keyboard (submenus opened with the right arrow key)
                moved |= Level.PanelRect.Contains(cursor);
                _firstFrame = false;
            }
            if (moved)
            {
                _lastMoveTime = now;
                float threshold = 4 * Level.Scale;
                if (Math.Abs(cursor.x - Session.OpenPoint.x) > threshold || Math.Abs(cursor.y - Session.OpenPoint.y) > threshold)
                    Session.CursorMovedSinceOpen = true;
            }

            int hit = HitTest(cursor, out bool inside, out int scrollZone);

            if (scrollZone != 0)
                ScrollBy(scrollZone * Style.RowHeight * 14f * dt);

            if (moved && inside) Session.KeyboardDepth = Level.Depth;
            if (moved || _deferredHover != NoDefer)
                ProcessHover(hit, inside, cursor, now, moved);

            if (_pendingSubmenuRow >= 0 && now >= _pendingSubmenuAt)
            {
                int row = _pendingSubmenuRow;
                _pendingSubmenuRow = -1;
                if (Highlight == row) OpenSubmenu(row, selectFirst: false);
            }

            if (inside && hit >= 0)
            {
                var item = MenuLayout.Rows[hit].Item!;
                if (pressed && item.HasSubmenu)
                {
                    OpenSubmenu(hit, selectFirst: false);
                }
                else if (released && !Session.ShouldIgnoreRelease())
                {
                    if (item.HasSubmenu) OpenSubmenu(hit, selectFirst: false);
                    else BeginCommit(hit);
                }
            }

            // Keep an origin that lags a little behind the cursor, for the submenu aim triangle
            if (now - _aimOriginTime > 0.05)
            {
                _aimOrigin = _lastCursor;
                _aimOriginTime = now;
            }
            _lastCursor = cursor;
        }

        /// <summary>
        /// Returns the selectable row under the cursor (or -1)
        /// </summary>
        private int HitTest(POINT cursor, out bool inside, out int scrollZone)
        {
            scrollZone = 0;
            var panel = Level.PanelRect;
            inside = panel.Contains(cursor);
            if (!inside) return -1;

            float y = (cursor.y - panel.top) / Level.Scale;

            if (ShowUpArrow && y < ScrollArrowHeight) { scrollZone = -1; return -1; }
            if (ShowDownArrow && y > Level.VisibleHeight - ScrollArrowHeight) { scrollZone = 1; return -1; }

            float contentY = y + Scroll;
            foreach (var row in MenuLayout.Rows)
            {
                if (contentY >= row.Y && contentY < row.Y + row.Height)
                    return row.IsSelectable ? MenuLayout.Rows.IndexOf(row) : -1;
            }
            return -1;
        }

        private void ProcessHover(int target, bool inside, POINT cursor, double now, bool moved)
        {
            bool childOpen = _submenuRow >= 0;

            if (!inside)
            {
                _deferredHover = NoDefer;

                // With an open submenu its item stays highlighted, wherever the cursor goes
                if (childOpen)
                {
                    if (Highlight != _submenuRow) SetHighlight(_submenuRow);
                    return;
                }

                SetHighlight(-1);
                _pendingSubmenuRow = -1;
                return;
            }

            if (target == Highlight)
            {
                _deferredHover = NoDefer;
                return;
            }

            // Menu aim: while the cursor travels diagonally towards the open submenu, crossing other rows doesn't close it
            if (childOpen && target != _submenuRow)
            {
                if (moved)
                {
                    if (IsAimingAtSubmenu(cursor))
                    {
                        if (_deferredHover == NoDefer) _aimDeferUntil = now + 0.4;
                        _deferredHover = target;
                        if (now < _aimDeferUntil) return;
                    }
                }
                else if (_deferredHover != NoDefer)
                {
                    // Still waiting: switch once the cursor rests or the grace period is over
                    if (now - _lastMoveTime < 0.12 && now < _aimDeferUntil) return;
                }
            }

            _deferredHover = NoDefer;

            SetHighlight(target);

            if (childOpen && target != _submenuRow) CloseSubmenu();

            _pendingSubmenuRow = -1;
            if (target >= 0 && MenuLayout.Rows[target].Item!.HasSubmenu && target != _submenuRow)
            {
                _pendingSubmenuRow = target;
                _pendingSubmenuAt = now + Style.SubmenuOpenDelay;
            }
        }

        private bool IsAimingAtSubmenu(POINT cursor)
        {
            var child = Session.GetLevel(Level.Depth + 1);
            if (child == null || !child.IsPlaced) return false;

            var rect = child.PanelRect;
            float tolerance = 10 * Level.Scale;
            float nearX = child.OpensLeft ? rect.right : rect.left;

            var a = new SKPoint(_aimOrigin.x, _aimOrigin.y);
            var b = new SKPoint(nearX, rect.top - tolerance);
            var c = new SKPoint(nearX, rect.bottom + tolerance);
            var p = new SKPoint(cursor.x, cursor.y);

            static float Sign(SKPoint p1, SKPoint p2, SKPoint p3)
                => (p1.X - p3.X) * (p2.Y - p3.Y) - (p2.X - p3.X) * (p1.Y - p3.Y);

            float d1 = Sign(p, a, b), d2 = Sign(p, b, c), d3 = Sign(p, c, a);
            bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
            bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(hasNeg && hasPos);
        }

        #endregion

        #region Highlight, submenus and commit

        private void SetHighlight(int index)
        {
            if (index == Highlight) return;

            if (Highlight >= 0 && Highlight < _rows.Count) _rows[Highlight].SetHighlighted(false);
            Highlight = index;
            if (Highlight >= 0 && Highlight < _rows.Count)
            {
                _rows[Highlight].SetHighlighted(true);
                EnsureVisible(Highlight);
            }
        }

        private void OpenSubmenu(int rowIndex, bool selectFirst)
        {
            var info = MenuLayout.Rows[rowIndex];
            var item = info.Item;
            if (item == null || !item.IsEnabled || !item.HasSubmenu) return;

            _pendingSubmenuRow = -1;
            SetHighlight(rowIndex);

            var existing = Session.GetLevel(Level.Depth + 1);
            if (_submenuRow == rowIndex && existing != null && !existing.IsClosed)
            {
                if (selectFirst)
                {
                    Session.KeyboardDepth = Level.Depth + 1;
                    existing.Post(w => w.View?.SelectFirstIfNone());
                }
                return;
            }

            var placement = new FMenuPlacement
            {
                IsSubmenu = true,
                AnchorRow = RowScreenRect(info),
                ParentPanel = Level.PanelRect,
                PreferLeft = Level.OpensLeft
            };

            _submenuRow = rowIndex;
            Session.OpenLevel(item.Submenu!, Level.Depth + 1, placement, selectFirst);

            if (selectFirst) Session.KeyboardDepth = Level.Depth + 1;
        }

        private void CloseSubmenu()
        {
            if (Session.GetLevel(Level.Depth + 1) != null)
                Session.CloseLevelsFrom(Level.Depth + 1);
            _submenuRow = -1;
        }

        private RECT RowScreenRect(FMenuRowInfo row)
        {
            var panel = Level.PanelRect;
            int top = panel.top + (int)MathF.Round((row.Y - Scroll) * Level.Scale);
            int bottom = top + (int)MathF.Round(row.Height * Level.Scale);
            return new RECT { left = panel.left, top = top, right = panel.right, bottom = bottom };
        }

        private void BeginCommit(int rowIndex)
        {
            var item = MenuLayout.Rows[rowIndex].Item;
            if (item == null || !item.IsEnabled || item.HasSubmenu) return;

            Session.IsCommitting = true;
            SetHighlight(rowIndex);

            if (!Style.BlinkOnSelect)
            {
                Session.Commit(item);
                return;
            }

            _blinking = true;
            _blinkRow = rowIndex;
            _blinkStart = Now;
        }

        private void UpdateBlink(double now)
        {
            double t = now - _blinkStart;

            // macOS: the item briefly turns off, comes back on, then the menu goes away
            _rows[_blinkRow].SetBlinkOff(t < 0.07);

            if (t >= 0.15)
            {
                _blinking = false;
                Session.Commit(MenuLayout.Rows[_blinkRow].Item!);
            }
        }

        #endregion

        #region Keyboard and wheel

        public void HandleKey(int vk)
        {
            if (!IsReady || Session.IsCommitting) return;

            switch (vk)
            {
                case FMenuNative.VK_DOWN:
                    KeyboardMove(Highlight < 0 ? FindSelectable(-1, +1, wrap: false) : FindSelectable(Highlight, +1, wrap: true));
                    break;
                case FMenuNative.VK_UP:
                    KeyboardMove(Highlight < 0 ? FindSelectable(MenuLayout.Rows.Count, -1, wrap: false) : FindSelectable(Highlight, -1, wrap: true));
                    break;
                case FMenuNative.VK_HOME:
                    KeyboardMove(FindSelectable(-1, +1, wrap: false));
                    break;
                case FMenuNative.VK_END:
                    KeyboardMove(FindSelectable(MenuLayout.Rows.Count, -1, wrap: false));
                    break;
                case FMenuNative.VK_RIGHT:
                    if (Highlight >= 0 && MenuLayout.Rows[Highlight].Item!.HasSubmenu) OpenSubmenu(Highlight, selectFirst: true);
                    break;
                case FMenuNative.VK_LEFT:
                    if (Level.Depth > 0)
                    {
                        Session.CloseLevelsFrom(Level.Depth);
                        Session.KeyboardDepth = Level.Depth - 1;
                    }
                    break;
                case FMenuNative.VK_RETURN:
                case FMenuNative.VK_SPACE:
                    if (Highlight >= 0)
                    {
                        if (MenuLayout.Rows[Highlight].Item!.HasSubmenu) OpenSubmenu(Highlight, selectFirst: true);
                        else BeginCommit(Highlight);
                    }
                    break;
            }
        }

        public void HandleTypeAhead(char c)
        {
            if (!IsReady || Session.IsCommitting || c == ' ') return;

            double now = Now;
            if (now - _typeAheadTime > 1.0) _typeAhead = "";
            _typeAheadTime = now;
            _typeAhead += char.ToLowerInvariant(c);

            // Repeating one letter cycles through the items starting with it
            bool cycle = _typeAhead.Distinct().Count() == 1;
            string needle = cycle ? _typeAhead[..1] : _typeAhead;
            int start = cycle ? Highlight : Highlight - 1;

            int count = MenuLayout.Rows.Count;
            for (int i = 1; i <= count; i++)
            {
                int idx = ((start + i) % count + count) % count;
                var row = MenuLayout.Rows[idx];
                if (row.IsSelectable && row.Item!.Text.StartsWith(needle, StringComparison.CurrentCultureIgnoreCase))
                {
                    KeyboardMove(idx);
                    return;
                }
            }
        }

        public void HandleWheel(float delta)
        {
            if (!IsScrollable) return;
            ScrollBy(-delta / 120f * Style.RowHeight * 3f);
        }

        public void SelectFirstIfNone()
        {
            if (Highlight < 0) KeyboardMove(FindSelectable(-1, +1, wrap: false));
        }

        private void KeyboardMove(int index)
        {
            if (index < 0) return;
            Session.KeyboardDepth = Level.Depth;
            _deferredHover = NoDefer;
            _pendingSubmenuRow = -1;

            if (_submenuRow >= 0 && _submenuRow != index) CloseSubmenu();
            SetHighlight(index);
        }

        private int FindSelectable(int from, int direction, bool wrap)
        {
            int count = MenuLayout.Rows.Count;
            for (int i = 1; i <= count; i++)
            {
                int idx = from + i * direction;
                if (wrap) idx = ((idx % count) + count) % count;
                else if (idx < 0 || idx >= count) return -1;

                if (MenuLayout.Rows[idx].IsSelectable) return idx;
            }
            return -1;
        }

        #endregion

        #region Scrolling

        private void ScrollBy(float delta)
        {
            float next = Math.Clamp(Scroll + delta, 0, MaxScroll);
            if (MathF.Abs(next - Scroll) < 0.01f) return;
            Scroll = next;

            // The rows already followed the scroll position, an open submenu would now point at the wrong row
            if (_submenuRow >= 0) CloseSubmenu();
        }

        private void EnsureVisible(int rowIndex)
        {
            if (!IsScrollable) return;

            var row = MenuLayout.Rows[rowIndex];
            float top = row.Y - ScrollArrowHeight;
            float bottom = row.Y + row.Height + ScrollArrowHeight - Level.VisibleHeight;

            if (row.Y - Scroll < ScrollArrowHeight) Scroll = Math.Clamp(top, 0, MaxScroll);
            else if (row.Y + row.Height - Scroll > Level.VisibleHeight - ScrollArrowHeight) Scroll = Math.Clamp(bottom, 0, MaxScroll);
        }

        /// <summary>
        /// The area rows may draw in (container local coordinates)
        /// </summary>
        public SKRect ContentClip => SKRect.Create(
            0,
            ShowUpArrow ? ScrollArrowHeight : 0,
            MenuLayout.Width,
            Level.VisibleHeight - (ShowUpArrow ? ScrollArrowHeight : 0) - (ShowDownArrow ? ScrollArrowHeight : 0));

        #endregion
    }

    /// <summary>
    /// Holds the rows, clips them while scrolling
    /// </summary>
    internal sealed class FMenuContainer : UIObject
    {
        private readonly FMenuView _view;

        public FMenuContainer(FMenuView view, Vector2 position, Vector2 size) : base(() => position, () => size)
        {
            _view = view;
            Layout.Alignment.SetStaticState(Vector2.Zero);
            Layout.AlignmentAnchor.SetStaticState(Vector2.Zero);
            Padding.SetStaticState(0);
            DisableWhenOutOfParentBounds = false;
        }

        public override void DrawChildren(SKCanvas? canvas)
        {
            if (canvas == null) { base.DrawChildren(canvas); return; }

            int save = canvas.Save();
            if (_view.IsScrollable) canvas.ClipRect(_view.ContentClip);
            base.DrawChildren(canvas);
            canvas.RestoreToCount(save);
        }
    }

    /// <summary>
    /// One row: item, separator or header
    /// </summary>
    internal sealed class FMenuRowVisual : UIObject
    {
        private readonly FMenuView _view;
        private readonly FMenuRowInfo _info;

        private bool _highlighted;
        private bool _blinkOff;

        private FDisplayableType? _icon;
        private FMenuIcon? _iconDescription;

        public FMenuRowVisual(FMenuView view, FMenuRowInfo info)
            : base(() => new Vector2(0, info.Y - view.Scroll), () => new Vector2(view.MenuLayout.Width, info.Height))
        {
            _view = view;
            _info = info;

            Layout.Alignment.SetStaticState(Vector2.Zero);
            Layout.AlignmentAnchor.SetStaticState(Vector2.Zero);
            Transform.SnapPositionToPixelGrid.SetStaticState(true);
            Padding.SetStaticState(2);

            if (info.Item?.Icon is FMenuIcon icon && icon.Kind != FMenuIcon.IconKind.Custom)
                CreateIcon(icon);
        }

        private bool IsLit => _highlighted && !_blinkOff;

        /// <summary>
        /// The current text / icon color of this row
        /// </summary>
        public SKColor Foreground
        {
            get
            {
                var item = _info.Item;
                var palette = _view.Palette;
                if (item == null) return palette.Text;
                if (!item.IsEnabled) return palette.DisabledText;
                if (IsLit) return palette.HighlightText;
                return item.IsDestructive ? palette.Destructive : palette.Text;
            }
        }

        private float IconX
        {
            get
            {
                var style = _view.Style;
                return style.HighlightInset + style.ContentPadding + (_view.MenuLayout.HasCheckColumn ? style.CheckColumnWidth : 0);
            }
        }

        private void CreateIcon(FMenuIcon icon)
        {
            _iconDescription = icon;
            float size = _view.Style.IconSize;

            try
            {
                if (icon.Kind == FMenuIcon.IconKind.Image && icon.ImageProvider != null)
                {
                    var image = new FImage(icon.ImageProvider, size: () => new Vector2(size, size));
                    image.ScaleMode.SetStaticState(FImage.ImageScaleMode.Contain);
                    image.CornerRadius.SetStaticState(0, 100);
                    _icon = image;
                }
                else if (icon.Kind == FMenuIcon.IconKind.FAV && icon.FAVProvider != null)
                {
                    _icon = new FAVDisplay(icon.FAVProvider, size: () => new Vector2(size, size));
                }
            }
            catch (Exception e)
            {
                Logging.FLogger.Warn($"Could not create context menu icon for '{_info.DisplayText}': {e.Message}");
                _icon = null;
            }

            if (_icon == null) return;

            _icon.SetParent(this);
            _icon.Layout.Alignment.SetStaticState(new Vector2(0, 0.5f));
            _icon.Layout.AlignmentAnchor.SetStaticState(new Vector2(0, 0.5f));
            _icon.Transform.LocalPosition.SetStaticState(new Vector2(IconX, 0));

            if (icon.IsTemplate)
            {
                // Recolor the icon with the label color (white when highlighted, grey when disabled...)
                _icon.TintBlendMode.SetStaticState(SKBlendMode.SrcIn);
                _icon.TintColor.SetResponsiveState(() => Foreground);
            }
            else if (_info.Item is { IsEnabled: false })
            {
                _icon.ImageEffects.Opacity.SetStaticState(0.35f);
            }
        }

        public void SetHighlighted(bool highlighted)
        {
            if (_highlighted == highlighted) return;
            _highlighted = highlighted;
            _blinkOff = false;
            Invalidate(Invalidation.SurfaceDirty);

            if (highlighted && _icon is FAVDisplay fav && _iconDescription?.HoverAnimation is string anim)
                fav.PlayAnimation(anim);
        }

        public void SetBlinkOff(bool off)
        {
            if (_blinkOff == off) return;
            _blinkOff = off;
            Invalidate(Invalidation.SurfaceDirty);
        }

        public void PlayOpenAnimation()
        {
            if (_icon is FAVDisplay fav && _iconDescription?.OpenAnimation is string anim && !IsDisposed)
                fav.PlayAnimation(anim);
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);

            var style = _view.Style;
            var palette = _view.Palette;
            var layout = _view.MenuLayout;
            var bounds = Shape.LocalBounds;
            float w = bounds.Width;
            float mid = bounds.Height / 2f;
            float scale = _view.Level.Scale;

            switch (_info.Kind)
            {
                case FMenuRowKind.Separator:
                    {
                        // Exactly one physical pixel thick
                        float thickness = MathF.Max(1f, MathF.Round(scale)) / scale;
                        float x0 = style.HighlightInset + style.ContentPadding * 0.55f;
                        using var paint = new SKPaint { Color = palette.Separator, IsAntialias = false };
                        float y = MathF.Round(mid * scale) / scale;
                        canvas.DrawRect(SKRect.Create(x0, y - thickness / 2f, w - x0 * 2, thickness), paint);
                        break;
                    }

                case FMenuRowKind.Header:
                    FMenuText.Draw(canvas, _info.DisplayText, layout.LabelX, mid + 1f, style, style.HeaderFontSize, palette.HeaderText, SKFontStyleWeight.Bold);
                    break;

                case FMenuRowKind.Item:
                    RenderItem(canvas, w, mid);
                    break;
            }
        }

        private void RenderItem(SKCanvas canvas, float w, float mid)
        {
            var item = _info.Item!;
            var style = _view.Style;
            var palette = _view.Palette;
            var layout = _view.MenuLayout;

            if (IsLit)
            {
                using var highlight = new SKPaint { IsAntialias = true, Color = item.IsDestructive ? palette.Destructive : palette.Accent };
                using var rr = new SKRoundRect(new SKRect(style.HighlightInset, 0, w - style.HighlightInset, Shape.LocalBounds.Height), style.HighlightCornerRadius);
                canvas.DrawRoundRect(rr, highlight);
            }

            var fg = Foreground;
            float x = style.HighlightInset + style.ContentPadding;

            if (layout.HasCheckColumn)
            {
                if (item.IsChecked) DrawCheckmark(canvas, x, mid, fg);
                x += style.CheckColumnWidth;
            }

            if (layout.HasIconColumn)
            {
                if (item.Icon is { Kind: FMenuIcon.IconKind.Custom, CustomDraw: not null } custom)
                {
                    var iconRect = SKRect.Create(x, mid - style.IconSize / 2f, style.IconSize, style.IconSize);
                    int save = canvas.Save();
                    custom.CustomDraw(canvas, iconRect, fg);
                    canvas.RestoreToCount(save);
                }
                x += style.IconColumnWidth;
            }

            FMenuText.Draw(canvas, _info.DisplayText, layout.LabelX, mid, style, style.FontSize, fg);

            float right = w - style.HighlightInset - style.ContentPadding;

            if (item.HasSubmenu)
            {
                DrawChevron(canvas, right, mid, fg);
                right -= FMenuLayout.ChevronWidth + style.ShortcutGap * 0.6f;
            }

            if (!string.IsNullOrEmpty(item.Shortcut))
            {
                var color = !item.IsEnabled ? palette.DisabledText : (IsLit ? palette.HighlightSecondaryText : palette.SecondaryText);
                float sw = FMenuText.Measure(item.Shortcut, style, style.FontSize);
                FMenuText.Draw(canvas, item.Shortcut, right - sw, mid, style, style.FontSize, color);
            }
        }

        private static void DrawCheckmark(SKCanvas canvas, float x, float mid, SKColor color)
        {
            using var path = new SKPath();
            path.MoveTo(x + 1.0f, mid + 0.3f);
            path.LineTo(x + 4.4f, mid + 3.7f);
            path.LineTo(x + 10.8f, mid - 3.9f);

            using var paint = new SKPaint
            {
                IsAntialias = true,
                IsStroke = true,
                StrokeWidth = 1.75f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                Color = color
            };
            canvas.DrawPath(path, paint);
        }

        private static void DrawChevron(SKCanvas canvas, float right, float mid, SKColor color)
        {
            using var path = new SKPath();
            path.MoveTo(right - 4.6f, mid - 4.6f);
            path.LineTo(right - 0.5f, mid);
            path.LineTo(right - 4.6f, mid + 4.6f);

            using var paint = new SKPaint
            {
                IsAntialias = true,
                IsStroke = true,
                StrokeWidth = 1.6f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                Color = color
            };
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>
    /// The scroll indicators of menus that are taller than the screen. Hovering them scrolls
    /// </summary>
    internal sealed class FMenuScrollArrow : UIObject
    {
        private const float Height = 18f;
        private readonly FMenuView _view;
        private readonly bool _isUp;

        public FMenuScrollArrow(FMenuView view, bool isUp, Vector2 position) : base(() => position, () => new Vector2(view.MenuLayout.Width, Height))
        {
            _view = view;
            _isUp = isUp;

            Layout.Alignment.SetStaticState(Vector2.Zero);
            Layout.AlignmentAnchor.SetStaticState(Vector2.Zero);
            Composition.LocalZIndex.SetStaticState(10);
            Visible.SetResponsiveState(() => isUp ? view.ShowUpArrow : view.ShowDownArrow);
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);

            var b = Shape.LocalBounds;
            float cx = b.MidX, cy = b.MidY;
            float d = _isUp ? -1 : 1;

            using var path = new SKPath();
            path.MoveTo(cx - 4.5f, cy - 2.2f * d);
            path.LineTo(cx, cy + 2.2f * d);
            path.LineTo(cx + 4.5f, cy - 2.2f * d);

            using var paint = new SKPaint
            {
                IsAntialias = true,
                IsStroke = true,
                StrokeWidth = 1.6f,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                Color = _view.Palette.SecondaryText
            };
            canvas.DrawPath(path, paint);
        }
    }
}
