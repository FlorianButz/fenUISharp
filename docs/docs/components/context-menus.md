# Context Menus

## FContextMenu

`FContextMenu` shows real top-level context menus: every menu level is its own native window, so menus can leave the bounds of your window and work from tray icons. Describe the menu with `FMenu`, FenUI does the rest (windows, threads, layout, input).

```csharp
var menu = new FMenu()
    .Header("Edit")
    .Item("Copy", FMenuIcon.FromImage("fenui-builtin-copy"), shortcut: "Ctrl+C", onClick: () => Copy())
    .Item("Paste", shortcut: "Ctrl+V", onClick: () => Paste(), enabled: canPaste)
    .Separator()
    .Toggle("Show Grid", gridVisible, isOn => gridVisible = isOn)
    .Submenu("Share", sub => sub
        .Item("Mail", FMenuIcon.FromFAV("mail-icon"))
        .Item("Messages"))
    .Separator()
    .Item("Delete", destructive: true, onClick: () => Delete());

// At the cursor. Callbacks run on the logic thread of the window that opened the menu
FContextMenu.Show(menu, result => Console.WriteLine(result));

// Or await the result
FMenuResult result = await FContextMenu.ShowAsync(menu);
if (!result.WasDismissed) Console.WriteLine(result.Id ?? result.Text);
```

Open it on **right mouse down** to get the macOS press, drag and release selection:

```csharp
panel.InteractiveSurface.EnableMouseActions.SetStaticState(true);
panel.InteractiveSurface.OnMouseAction += code =>
{
    if (code.button == MouseInputButton.Right && code.state == MouseInputState.Down)
        FContextMenu.Show(menu);
};
```

### Entries

| Builder method | Description |
|----------------|-------------|
| `Item(text, icon, shortcut, onClick, enabled, destructive, id)` | Clickable item. `shortcut` is only a visual hint |
| `Toggle(text, isChecked, onToggled, ...)` | Checkable item, the check state flips on selection |
| `Submenu(text, build / menu, icon)` | Item opening a nested menu |
| `Header(text)` | Small, non-interactive section title |
| `Separator()` | Thin line. Leading, trailing and doubled separators are removed automatically |

### Icons

| Factory | Description |
|---------|-------------|
| `FMenuIcon.FromImage(SKImage / resourceId)` | Image icon |
| `FMenuIcon.FromFAV(AnimatedVector / resourceId, hoverAnimation: "action", openAnimation: "in")` | Animated vector. Plays `in` when the menu opens and `action` when the item gets highlighted |
| `FMenuIcon.FromDrawing((canvas, rect, color) => ...)` | Draw the icon yourself |

Icons are templates by default (`IsTemplate = true`): they are recolored with the label color (white when highlighted, grey when disabled), like SF Symbols. Turn it off for colorful icons.

### Behaviour

Modeled after macOS:
- Opens below right of the cursor, flips left / up near screen edges. Submenus align their first item with the parent item and keep opening in the same direction.
- Hover highlights, submenus open after a short delay (`SubmenuOpenDelay`) or instantly on click.
- Menu aim: moving diagonally towards an open submenu doesn't close it when crossing other items.
- Press, drag and release selects. The selected item blinks before the menu closes (`BlinkOnSelect`), which then fades out (`FadeOutDuration`, 0 to close instantly). `OnClick` doesn't wait for the fade.
- Keyboard: arrows, Home / End, Right / Left for submenus, Enter / Space, Escape, type-ahead.
- Menus taller than the screen scroll (mouse wheel or hovering the scroll arrows).
- Clicking outside, switching apps or opening another menu dismisses it.

### Styling

```csharp
FContextMenu.DefaultStyle.Backdrop = FMenuBackdrop.Blur; // Blur (default) or Solid
FContextMenu.DefaultStyle.Appearance = FMenuAppearance.System; // System, Light, Dark
FContextMenu.DefaultStyle.AccentColor = null; // null = Windows accent color

// Or per menu
FContextMenu.Show(menu, style: new FContextMenuStyle { RowHeight = 28, FontSize = 14 });
```

`FContextMenuStyle` exposes all metrics (row height, paddings, corner radii, widths, font, colors).

## FPopupPanel and FContextMenuFactory (in-window)

Floating popup panels for menus and tooltips, rendered inside the current window.

### FPopupPanel

A floating popup with an optional tail arrow pointing to a target, auto-positioning, and close-on-outside-click.

```csharp
FPopupPanel popup = new(
    size: () => new Vector2(200, 300),
    hasTail: true
);
popup.Show(() => targetPosition);
```

#### Properties

| Property | Description |
|----------|-------------|
| `HasTail` | If the popup should have a tail or not |
| `TailHeight` / `TailWidth` | Tail dimensions |
| `TailCornerRadius` | The radius of the edges of the tail |
| `ScaleAnimationFromZero` | Whether the popup should animate from zero scale or from a higher one |
| `DistanceToTarget` | The distance the popup keeps to the target position |
| `DisposeOnClose` | Whether the popup should be destroyed once closed or not |
| `AllowEscapeClosing` | Whether the popup should be able to be closed by pressing escape |
| `AutoClose` | Whether the popup should close automatically when clicking somewhere else |
| `CloseOnOtherOpen` | Whether the popup should close automatically when another one opens |

#### Methods

| Method | Description |
|--------|-------------|
| `Show(Vector2 position)` | Show the popup at a position |
| `Close()` | Close the popup |

### FContextMenuFactory

Creates a standard context menu with `FContextMenuButton` items in a popup.

```csharp
// Trigger from a button
FSimpleButton btn = new("Open Menu", () => {
    FContextMenuFactory.CreateContextMenu();
});
```

### Creating a Custom Popup

```csharp
FPopupPanel popup = new(
    size: () => new(200, 200),
    hasTail: false
) {
    DisposeOnClose = true
};

FPanel content = new();
content.Layout.StretchHorizontal.SetStaticState(true);
content.SetParent(popup);

FText label = new(TextModelFactory.CreateBasic("Popup content"));
label.SetParent(content);

// Later in mouse click callback

// Make sure to capture the mouse position so the popup doesn't follow the mouse
var mousePosCapture = new Vector2(FContext.GetCurrentWindow().ClientMousePosition.x, FContext.GetCurrentWindow().ClientMousePosition.y);
popup.Show(() => mousePosCapture);
```
