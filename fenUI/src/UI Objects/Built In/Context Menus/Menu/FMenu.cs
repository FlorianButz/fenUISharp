using FenUISharp.AnimatedVectors;
using SkiaSharp;

namespace FenUISharp.Objects.Menus
{
    /// <summary>
    /// A pure data description of a (context) menu. It is not bound to any window or thread, so it can be built
    /// anywhere, cached and shown as often as needed using <see cref="FContextMenu"/>.
    /// </summary>
    /// <example>
    /// <code>
    /// var menu = new FMenu()
    ///     .Header("Edit")
    ///     .Item("Copy", FMenuIcon.FromImage("fenui-builtin-copy"), shortcut: "Ctrl+C", onClick: () => Copy())
    ///     .Item("Paste", shortcut: "Ctrl+V", onClick: () => Paste(), enabled: canPaste)
    ///     .Separator()
    ///     .Toggle("Show Grid", gridVisible, isOn => gridVisible = isOn)
    ///     .Submenu("Share", sub => sub
    ///         .Item("Mail")
    ///         .Item("Messages"))
    ///     .Separator()
    ///     .Item("Delete", destructive: true, onClick: () => Delete());
    ///
    /// FContextMenu.Show(menu);
    /// </code>
    /// </example>
    public class FMenu
    {
        public List<FMenuEntry> Entries { get; } = new();

        /// <summary>
        /// Optional minimum width (logical pixels) for this menu level. Overrides the style's minimum when bigger.
        /// </summary>
        public float MinWidth { get; set; } = 0;

        public FMenu() { }

        public FMenu(IEnumerable<FMenuEntry> entries) => Entries.AddRange(entries);

        /// <summary>
        /// Adds any entry and returns the menu for chaining
        /// </summary>
        public FMenu Add(FMenuEntry entry)
        {
            Entries.Add(entry);
            return this;
        }

        /// <summary>
        /// Adds a clickable item
        /// </summary>
        /// <param name="text">The label</param>
        /// <param name="icon">Optional icon (image, FAV or custom drawn)</param>
        /// <param name="shortcut">Optional shortcut hint shown right aligned, e.g. "Ctrl+C". Purely visual</param>
        /// <param name="onClick">Executed on the thread of the window that opened the menu (if there is one)</param>
        /// <param name="enabled">Disabled items are greyed out and not selectable</param>
        /// <param name="destructive">Renders the item in the destructive (red) style</param>
        /// <param name="id">Optional identifier, returned in the <see cref="FMenuResult"/></param>
        public FMenu Item(string text, FMenuIcon? icon = null, string? shortcut = null, Action? onClick = null, bool enabled = true, bool destructive = false, object? id = null)
            => Add(new FMenuItem(text)
            {
                Icon = icon,
                Shortcut = shortcut,
                OnClick = onClick,
                IsEnabled = enabled,
                IsDestructive = destructive,
                Id = id
            });

        /// <summary>
        /// Adds a checkable item. The check state is flipped automatically when selected and reported to <paramref name="onToggled"/>
        /// </summary>
        public FMenu Toggle(string text, bool isChecked, Action<bool>? onToggled = null, FMenuIcon? icon = null, string? shortcut = null, bool enabled = true, object? id = null)
        {
            var item = new FMenuItem(text)
            {
                Icon = icon,
                Shortcut = shortcut,
                IsEnabled = enabled,
                IsCheckable = true,
                IsChecked = isChecked,
                Id = id
            };
            item.OnToggled = onToggled;
            return Add(item);
        }

        /// <summary>
        /// Adds an item that opens a nested menu
        /// </summary>
        public FMenu Submenu(string text, Action<FMenu> build, FMenuIcon? icon = null, bool enabled = true, object? id = null)
        {
            var sub = new FMenu();
            build(sub);
            return Submenu(text, sub, icon, enabled, id);
        }

        /// <summary>
        /// Adds an item that opens an already built nested menu
        /// </summary>
        public FMenu Submenu(string text, FMenu submenu, FMenuIcon? icon = null, bool enabled = true, object? id = null)
            => Add(new FMenuItem(text) { Icon = icon, Submenu = submenu, IsEnabled = enabled, Id = id });

        /// <summary>
        /// Adds a thin separator line
        /// </summary>
        public FMenu Separator() => Add(new FMenuSeparator());

        /// <summary>
        /// Adds a small, non-interactive section header
        /// </summary>
        public FMenu Header(string text) => Add(new FMenuHeader(text));

        internal bool HasAnyIcon => Entries.OfType<FMenuItem>().Any(x => x.Icon != null);
        internal bool HasAnyCheckable => Entries.OfType<FMenuItem>().Any(x => x.IsCheckable || x.IsChecked);
    }

    /// <summary>
    /// Base type of everything that can be placed inside an <see cref="FMenu"/>
    /// </summary>
    public abstract class FMenuEntry
    {
        /// <summary>
        /// Whether the entry can be highlighted and selected
        /// </summary>
        internal virtual bool IsSelectable => false;
    }

    public class FMenuItem : FMenuEntry
    {
        public string Text { get; set; }
        public FMenuIcon? Icon { get; set; }
        public string? Shortcut { get; set; }

        public bool IsEnabled { get; set; } = true;
        public bool IsDestructive { get; set; } = false;

        /// <summary>
        /// If true, the check state flips each time the item is selected
        /// </summary>
        public bool IsCheckable { get; set; } = false;
        public bool IsChecked { get; set; } = false;

        /// <summary>
        /// A nested menu. Items with a submenu are not committed when clicked; they open the submenu instead
        /// </summary>
        public FMenu? Submenu { get; set; }

        /// <summary>
        /// Free to use identifier or payload. Returned with the <see cref="FMenuResult"/>
        /// </summary>
        public object? Id { get; set; }

        /// <summary>
        /// Executed after the menu closed, on the thread of the window that opened the menu (if there is one)
        /// </summary>
        public Action? OnClick { get; set; }

        /// <summary>
        /// Executed after the menu closed when the item is checkable. Receives the new check state
        /// </summary>
        public Action<bool>? OnToggled { get; set; }

        internal override bool IsSelectable => IsEnabled;
        internal bool HasSubmenu => Submenu != null && Submenu.Entries.Count > 0;

        public FMenuItem(string text) => Text = text;
    }

    public class FMenuSeparator : FMenuEntry { }

    public class FMenuHeader : FMenuEntry
    {
        public string Text { get; set; }
        public FMenuHeader(string text) => Text = text;
    }

    /// <summary>
    /// An icon for a menu item. Icons are created lazily inside the menu window, so they are safe to define on any thread.
    /// </summary>
    public class FMenuIcon
    {
        public enum IconKind { Image, FAV, Custom }
        public IconKind Kind { get; private init; }

        internal Func<SKImage>? ImageProvider { get; private init; }
        internal Func<AnimatedVector>? FAVProvider { get; private init; }
        internal Action<SKCanvas, SKRect, SKColor>? CustomDraw { get; private init; }

        /// <summary>
        /// If true (default), the icon is treated as a template and recolored with the label color
        /// (white when highlighted, grey when disabled), similar to SF Symbols in macOS menus.
        /// Turn off for colorful icons.
        /// </summary>
        public bool IsTemplate { get; set; } = true;

        /// <summary>
        /// FAV only: the animation played when the item gets highlighted. Null to disable
        /// </summary>
        public string? HoverAnimation { get; set; } = "action";

        /// <summary>
        /// FAV only: the animation played when the menu opens. Null to disable
        /// </summary>
        public string? OpenAnimation { get; set; } = "in";

        private FMenuIcon() { }

        public static FMenuIcon FromImage(SKImage image, bool isTemplate = true)
            => new() { Kind = IconKind.Image, ImageProvider = () => image, IsTemplate = isTemplate };

        /// <summary>
        /// Uses an image registered with <see cref="Resources.RegisterImage"/>
        /// </summary>
        public static FMenuIcon FromImage(string resourceId, bool isTemplate = true)
            => new() { Kind = IconKind.Image, ImageProvider = () => Resources.GetImage(resourceId), IsTemplate = isTemplate };

        public static FMenuIcon FromFAV(AnimatedVector fav, bool isTemplate = true, string? hoverAnimation = "action", string? openAnimation = "in")
            => new() { Kind = IconKind.FAV, FAVProvider = () => fav, IsTemplate = isTemplate, HoverAnimation = hoverAnimation, OpenAnimation = openAnimation };

        /// <summary>
        /// Uses a FAV registered with <see cref="Resources.RegisterFav"/>
        /// </summary>
        public static FMenuIcon FromFAV(string resourceId, bool isTemplate = true, string? hoverAnimation = "action", string? openAnimation = "in")
            => new() { Kind = IconKind.FAV, FAVProvider = () => Resources.GetFAV(resourceId), IsTemplate = isTemplate, HoverAnimation = hoverAnimation, OpenAnimation = openAnimation };

        /// <summary>
        /// Draws the icon yourself. Receives the canvas, the icon rect and the current label color
        /// </summary>
        public static FMenuIcon FromDrawing(Action<SKCanvas, SKRect, SKColor> draw)
            => new() { Kind = IconKind.Custom, CustomDraw = draw };
    }

    /// <summary>
    /// The outcome of showing a menu
    /// </summary>
    public sealed class FMenuResult
    {
        /// <summary>
        /// The selected item, or null if the menu was dismissed
        /// </summary>
        public FMenuItem? Item { get; }

        public bool WasDismissed => Item == null;
        public object? Id => Item?.Id;
        public string? Text => Item?.Text;

        internal FMenuResult(FMenuItem? item) => Item = item;

        public static readonly FMenuResult Dismissed = new(null);

        public override string ToString() => WasDismissed ? "FMenuResult(Dismissed)" : $"FMenuResult({Item!.Text})";
    }
}
