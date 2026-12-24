using FenUISharp.Mathematics;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// What is rendered behind the menu content
    /// </summary>
    public enum FMenuBackdrop
    {
        /// <summary>
        /// DWM transient window backdrop (Acrylic). Closest to the macOS menu vibrancy. Requires Windows 11
        /// </summary>
        Acrylic,
        /// <summary>
        /// DWM Mica backdrop. Requires Windows 11
        /// </summary>
        Mica,
        /// <summary>
        /// DWM Mica Alt (tabbed) backdrop. Requires Windows 11
        /// </summary>
        MicaAlt,
        /// <summary>
        /// No system backdrop, an opaque background drawn by FenUI
        /// </summary>
        Solid,
        /// <summary>
        /// EXPERIMENTAL: a fully transparent window with a live, DWM driven blur of whatever is behind it
        /// (Windows.UI.Composition host backdrop) placed underneath the FenUI content. Unlike the DWM backdrops,
        /// FenUI controls the shape, corner radius, border and shadow. Falls back to <see cref="Acrylic"/> if unavailable
        /// </summary>
        Composition
    }

    public enum FMenuAppearance { System, Light, Dark }

    /// <summary>
    /// Look and feel of a context menu. All metrics are logical pixels (they are scaled with the monitor DPI)
    /// </summary>
    public class FContextMenuStyle
    {
        public FMenuBackdrop Backdrop { get; set; } = FMenuBackdrop.Acrylic;
        public FMenuAppearance Appearance { get; set; } = FMenuAppearance.System;

        public FTypeface Typeface { get; set; } = FTypeface.Default;
        public float FontSize { get; set; } = 13.5f;
        public float HeaderFontSize { get; set; } = 11.5f;

        public float RowHeight { get; set; } = 24f;
        public float HeaderHeight { get; set; } = 24f;
        public float SeparatorHeight { get; set; } = 11f;

        /// <summary>
        /// Space between the menu edge and the first / last row
        /// </summary>
        public float VerticalPadding { get; set; } = 5f;
        /// <summary>
        /// Horizontal inset of the highlight from the menu edge
        /// </summary>
        public float HighlightInset { get; set; } = 5f;
        public float HighlightCornerRadius { get; set; } = 5f;
        /// <summary>
        /// Padding between the highlight edge and the content of a row
        /// </summary>
        public float ContentPadding { get; set; } = 9f;
        public float IconSize { get; set; } = 16f;
        public float CheckColumnWidth { get; set; } = 18f;
        public float IconColumnWidth { get; set; } = 24f;
        public float ShortcutGap { get; set; } = 28f;

        public float MinWidth { get; set; } = 180f;
        public float MaxWidth { get; set; } = 420f;

        /// <summary>
        /// Corner radius of the menu. Only used by the Solid and Composition backdrop, the DWM backdrops use the system corner radius
        /// </summary>
        public float CornerRadius { get; set; } = 10f;

        /// <summary>
        /// Composition backdrop only: space around the menu reserved for the drop shadow
        /// </summary>
        public float ShadowMargin { get; set; } = 26f;

        /// <summary>
        /// Delay before a submenu opens when hovering its item
        /// </summary>
        public float SubmenuOpenDelay { get; set; } = 0.12f;

        /// <summary>
        /// Flash the selected item before closing, like macOS does
        /// </summary>
        public bool BlinkOnSelect { get; set; } = true;

        /// <summary>
        /// Highlight color. Null uses the Windows accent color
        /// </summary>
        public SKColor? AccentColor { get; set; } = null;

        /// <summary>
        /// Optional color laid over the backdrop (any backdrop). Null uses a sensible default for the backdrop type
        /// </summary>
        public SKColor? BackgroundTint { get; set; } = null;

        public static FContextMenuStyle Default => new();

        public FContextMenuStyle Clone() => (FContextMenuStyle)MemberwiseClone();
    }

    /// <summary>
    /// Shows <see cref="FMenu"/>s as native, macOS-like context menus in their own top level windows (with Acrylic / Mica backdrop).
    /// </summary>
    /// <remarks>
    /// Every menu level lives in its own window on its own thread (like every FenUI window). You don't have to care about that:
    /// <see cref="FMenuItem.OnClick"/>, <see cref="FMenuItem.OnToggled"/> and the result callback are invoked on the logic thread of
    /// the window that opened the menu. If the menu is opened outside of a FenUI window context, they run on a thread pool thread.
    /// </remarks>
    public static class FContextMenu
    {
        /// <summary>
        /// The style used when none is passed explicitly
        /// </summary>
        public static FContextMenuStyle DefaultStyle { get; set; } = new();

        private static readonly object _sessionLock = new();
        private static FMenuSession? _activeSession;

        /// <summary>
        /// True while any context menu is open
        /// </summary>
        public static bool IsOpen { get { lock (_sessionLock) return _activeSession != null && !_activeSession.IsFinished; } }

        /// <summary>
        /// Shows the menu at the current cursor position
        /// </summary>
        /// <param name="menu">The menu description</param>
        /// <param name="onClosed">Invoked once the menu closed, with the selected item (or dismissed)</param>
        /// <param name="style">Optional style, <see cref="DefaultStyle"/> if null</param>
        public static void Show(FMenu menu, Action<FMenuResult>? onClosed = null, FContextMenuStyle? style = null)
            => ShowAt(menu, null, onClosed, style);

        /// <summary>
        /// Shows the menu with its top left corner at a screen position (physical pixels)
        /// </summary>
        public static void ShowAtScreen(FMenu menu, Vector2 screenPosition, Action<FMenuResult>? onClosed = null, FContextMenuStyle? style = null)
            => ShowAt(menu, screenPosition, onClosed, style);

        /// <summary>
        /// Shows the menu at a client position of the current FenUI window (logical, unscaled FenUI coordinates; what UIObjects use)
        /// </summary>
        public static void ShowAtClient(FMenu menu, Vector2 clientPosition, Action<FMenuResult>? onClosed = null, FContextMenuStyle? style = null)
        {
            var window = FContext.IsValidContext() ? FContext.GetCurrentWindow() : null;
            if (window == null) throw new InvalidOperationException("ShowAtClient requires a valid FenUI window context. Use ShowAtScreen instead.");

            float scale = window.WindowScale * window.Shape.WindowDPIScale;
            var screen = window.Shape.ClientToScreen(clientPosition * scale);
            ShowAt(menu, screen, onClosed, style);
        }

        /// <summary>
        /// Shows the menu and returns the result once it closed. The continuation usually runs on the thread of the
        /// window that opened the menu, as the result is completed there.
        /// </summary>
        public static Task<FMenuResult> ShowAsync(FMenu menu, Vector2? screenPosition = null, FContextMenuStyle? style = null)
        {
            var tcs = new TaskCompletionSource<FMenuResult>();
            ShowAt(menu, screenPosition, r => tcs.TrySetResult(r), style);
            return tcs.Task;
        }

        /// <summary>
        /// Closes the open menu (if any) as dismissed
        /// </summary>
        public static void CloseAll()
        {
            FMenuSession? session;
            lock (_sessionLock) session = _activeSession;
            session?.Dismiss();
        }

        private static void ShowAt(FMenu menu, Vector2? screenPosition, Action<FMenuResult>? onClosed, FContextMenuStyle? style)
        {
            if (!FenUI.HasBeenInitialized) throw new InvalidOperationException("FenUI has to be initialized before showing a context menu.");
            if (menu == null) throw new ArgumentNullException(nameof(menu));

            var owner = FContext.IsValidContext() ? FContext.GetCurrentWindow() : null;
            var point = screenPosition ?? Native.Win32APIs.GetCursorPosition();

            var session = new FMenuSession(menu, (style ?? DefaultStyle).Clone(), owner, onClosed);

            FMenuSession? previous;
            lock (_sessionLock)
            {
                previous = _activeSession;
                _activeSession = session;
            }

            // Only one context menu at a time, just like on every other platform
            previous?.Dismiss();

            session.OnFinished += () =>
            {
                lock (_sessionLock)
                    if (_activeSession == session) _activeSession = null;
            };

            session.Start(point);
        }
    }
}
