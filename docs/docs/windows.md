# Windows

FenUI provides four window types, each built on DirectComposition for hardware-accelerated rendering.

## FNativeWindow

Standard Win32 overlapped window with a title bar, resize, minimize, and maximize.

```csharp
FNativeWindow window = new();
window.Properties.Title = "My App";
window.Properties.Width = 800;
window.Properties.Height = 600;
window.Show();
```

## FTransparentWindow

Popup-style transparent window with hit-test control. Useful for tooltips, dropdowns, and overlays.

```csharp
FTransparentWindow window = new();
window.Properties.HitTestMode = FTransparentWindow.HitTestModes.Passthrough;

// Shows the window
window.Properties.IsWindowVisible = true;

// Blocking call, will continue after the window closes
window.BeginWindowLoop();
```

Hit test modes:
- `Passthrough` - Mouse passes through entirely.
- `Partial` - Some areas are clickable. (Interactable UIObjects)
- `Always` - Window always receives input. (Blocking)

## FPanelWindow

A window without a system border: a rounded panel with the blurred desktop behind it. Useful for independent windows of a fixed size, like settings. It comes with a title, a close and a minimize button, and can be dragged everywhere except for its controls.

```csharp
FPanelWindow settings = FPanelWindow.Open(() =>
{
    // Runs on the thread of the new window
    var window = new FPanelWindow("Settings", "myAppSettings", panelSize: new(420, 520));
    window.Properties.HideWindowOnClose = true; // Keep it, so it can be shown again
    window.WithView(new SettingsView());
    return window;
});

settings.Show();
```

The view is a normal `View` and has the same layout as in an `FNativeWindow`: it fills the whole area below the title bar, without any inset, and is clipped to the rounded corners. So the same view works in both. Everything it returns from `Create()` ends up inside of the panel. Set `ContentPadding` if you want an inset.

| Member | Description |
|----------|-------------|
| `Open(create)` | Runs the window on its own background thread. Not needed if you call `BeginWindowLoop()` yourself |
| `Show()` / `Hide()` / `Minimize()` / `Close()` | Can be called from any thread. `Show()` also restores a minimized window |
| `IsAlive` / `IsMinimized` | A window that isn't alive anymore can't be shown again |
| `PanelSize` | Size of the panel in logical pixels, can be changed at any time |
| `Panel` | The `FBackdropPanel`, e.g. to change the tint or blur. Available as soon as the view is created |
| `CornerRadius`, `TitleBarHeight`, `ContentPadding` | Layout, set them when creating the window |
| `ShowTitle`, `ShowCloseButton`, `ShowMinimizeButton` | Parts of the title bar, set them when creating the window |
| `CloseOnEscape` | Off by default |

- The window has its own thread. Use `mainWindow.LogicDispatcher.Invoke(...)` to change something in another window.
- It can't be resized by the user, maximized or snapped. Use an `FNativeWindow` for that.
- Without desktop blur (Windows 10, or transparency effects turned off) the panel has a solid color.
- For a panel that belongs to a single control, and closes with it, use [FPopoutWindow](docs/components/panels.md).

## FOverlayWindow

Full-screen overlay that spans a monitor, excluded from the taskbar and Aero Peek. Useful for system-wide overlays.

```csharp
FOverlayWindow overlay = new();
overlay.Show();
```

## Window Properties

`FWindowProperties` controls window behavior:

| Property | Description |
|----------|-------------|
| `Title` | Window title |
| `Width` / `Height` | Window dimensions |
| `Resize` | Allow resizing |
| `Minimize` / `Maximize` | Allow minimize/maximize |
| `UseSystemDarkMode` | Follow system dark mode |
| `MicaBackdropType` | Mica backdrop (Normal, TransientWindow) |
| `IsVisible` | Window visibility |
| `Opacity` | Opacity of the whole window (0 to 1), including its blurred desktop backdrop. Doesn't affect the system border and Mica |
| `TransformScale` | Scales the finished window around its center, for animations. The window keeps its size, so everything above 1 is cut off at its edges, and input isn't scaled |

### Fading and scaling a window

`Opacity` and `TransformScale` are applied by the DWM, so animating them doesn't render the window again. Have to be set on the thread of the window:

```csharp
// Inside of a view of the window, panel is any of its objects
var window = FContext.GetCurrentWindow();
var fade = new AnimatorComponent(panel, BezierEasing.EaseInOut) { Duration = 0.2f };
fade.OnValueUpdate += t =>
{
    window.Properties.Opacity = 1 - t;
    window.Properties.TransformScale = Vector2.One * (1 - 0.1f * t);
};
fade.OnComplete += () => window.Properties.IsWindowVisible = false; // Set both back to 1 before showing it again
fade.Start();
```

## Window Callbacks

`FWindowCallbacks` provides events for input and lifecycle:

```csharp
window.Callbacks.OnPreUpdate += () => { /* before each frame */ };
window.Callbacks.OnResize += (size) => { /* window resized */ };
```

A list of all available window callbacks from the `FWindowCallbacks` class:

```csharp
public Action<FDropData?>? OnDragEnter { get; set; } // When the drag operation enters the window
public Action<FDropData?>? OnDragOver { get; set; } // When the drag operation is over the window
public Action<FDropData?>? OnDragDrop { get; set; } // When the drag operation is dropped on the window
public Action? OnDragLeave { get; set; } // When the drag operation leaves the window

public Action<MouseInputCode>? ClientMouseAction { get; set; } // Mouse actions in the client area
public Action<MouseInputCode>? TrayMouseAction { get; set; } // Mouse actions in the tray icon

public Action<float>? OnMouseScroll { get; set; } // When the mouse or trackpad is scrolled
public Action<Vector2>? OnMouseMove { get; set; } // Gives back the mouse position in the Vector2

public Action? OnMouseLeft { get; set; } // When the mouse leaves the client area

public Action? OnBeginRender { get; set; } // Before the render call
public Action? OnEndRender { get; set; } // After the render call

public Action<SKSurface>? OnWindowBeforeDraw { get; set; } // Before the window draw call
public Action<SKSurface>? OnWindowAfterDraw { get; set; } // After the window draw call

public Action? OnPostUpdate { get; set; } // After the logic update
public Action? OnPreUpdate { get; set; } // Before the logic update

public Action? OnDevicesChanged { get; set; }

public Action? OnFocusLost { get; set; } // When the window loses focus
public Action? OnFocusGained { get; set; } // When the window gains focus

public Action<Vector2>? OnWindowResize { get; set; } // When resizing
public Action<Vector2>? OnWindowEndResize { get; set; } // Once the resizing is done
public Action<Vector2>? OnWindowMove { get; set; } // When moving the window
public Action<Vector2>? OnWindowEndMove { get; set; } // After moving the window
public Action? DPIChanged { get; set; }

public Action? OnWindowClose { get; set; } // When the window is closed
public Action? OnWindowDestroy { get; set; } // When the window is destroyed

internal Action<char>? OnKeyboardInputTextReceived { get; set; } // When a character is typed in the window
// internal Action<char>? OnKeyTyped { get; set; } // After a key has been typed
internal Action<int>? OnKeyPressed { get; set; } // When a key is pressed
internal Action<int>? OnKeyReleased { get; set; } // When a key is released
```

## Theme Manager

Each window has its own `ThemeManager`. Changing the theme on one window does not affect others. See [Theming](docs/themes/themes-introduction.md).
