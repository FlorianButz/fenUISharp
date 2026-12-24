# Panels

Panels are the basic building blocks for layout in FenUISharp.

## FPanel

A rounded-corner panel with optional squircle shape. Supports clipping children.

```csharp
FPanel panel = new();
panel.Layout.StretchHorizontal.SetStaticState(true);
panel.Layout.StretchVertical.SetStaticState(true);
panel.Layout.MarginVertical.SetStaticState(25);
panel.UseSquircle.SetStaticState(true); // iOS-style corners
```

### Properties

| Property | Description |
|----------|-------------|
| `UseSquircle` | Use superellipse (squircle) corners instead of round rect |
| `CornerRadius` | Corner radius for the panel shape |
| `ClipChildren` | Whether children are clipped to panel bounds |

### Materials

Panels use `DefaultPanelMaterial` by default, which renders a base fill, border, and drop shadow. You can swap the material:

```csharp
panel.RenderMaterial.SetStaticState(new DefaultPanelMaterial() {
    BaseColor = () => SKColors.DarkSlateGray,
    BorderSize = 1f
});
```

Or use an empty material for a transparent panel:

```csharp
panel.RenderMaterial.SetStaticState(new EmptyDefaultMaterial() {
    BaseColor = () => SKColors.Transparent
});
```

See [Materials](docs/materials/overview.md) for the full list.

## FBackdropPanel

A translucent panel with a live blurred backdrop, similar to macOS. It works like every other panel: move, scale, rotate or fade it, nest it and add children. The blur follows the exact panel shape, including squircle corners.

```csharp
FBackdropPanel panel = new(size: () => new(300, 200), tint: () => new SKColor(40, 40, 40, 140));
panel.Backdrop.BlurRadius.SetStaticState(40);
panel.Backdrop.Saturation.SetStaticState(1.8f);
```

What gets blurred is set by the `source` parameter (or `Backdrop.Source`):

| `BackdropSource` | Description |
|----------|-------------|
| `Everything` | Default. Elements of the window behind the panel, and the desktop wherever the window is transparent |
| `Desktop` | Only the desktop and other windows. Everything the window draws behind the panel is cut out, so use this in an `FNativeWindow` with an opaque background |
| `Window` | Only elements of the window |

Other objects can get a backdrop using `BackdropComponent`. They have to draw something translucent themselves, `BackdropMaterial` is made for that:

```csharp
FPopupPanel popup = new(() => new(260, 150));
new BackdropComponent(popup);

BackdropMaterial material = new();
popup.RenderMaterial.Value = () => material;
```

### Borderless windows

Put a stretched `FBackdropPanel` into an `FTransparentWindow` and the panel becomes the window. Leave a margin for its shadow and move the window yourself, there is no title bar. See `BackdropWindowDemo.cs` or "Open Borderless Window" in the demo.

### FPopoutWindow

Detaches controls of an object into such a window, like the color panel does. It closes by itself as soon as its owner can't be used anymore (disposed, disabled, hidden, not interactable, or its window closed).

```csharp
FPopoutWindow popout = FPopoutWindow.Open(owner, contentSize: new(200, 100), screenPosition: position, createContent: window =>
{
    // Runs on the thread of the new window
    FSlider slider = new(width: 180);
    slider.OnUserValueChanged += value => window.InvokeOnOwner(() => ownerValue = value);
    return slider;
});
```

The new window has its own thread. Only exchange values, using `Invoke` (to the window) and `InvokeOnOwner` (back). An `FPopupPanel` can use the same look with `popup.UseBackdrop()`.

Limitations:

- Recording the whole screen includes the blur. When capturing only a single window, Windows doesn't deliver anything behind it, so the desktop blur is missing and only the tint is visible.
- The desktop blur requires Windows 11 with transparency effects enabled. `Backdrop.FallbackColor` is used otherwise, check `BackdropComponent.IsDesktopBlurAvailable` if you want to handle that yourself.
- Inside of a parent that uses a layer (opacity, blur, or a scroll area with `ContentFade`/`ContentBlur`), elements outside of that parent aren't blurred, and the desktop blur doesn't fade out at the edges of the scroll area.

## FBlurPane

A panel that applies real-time Gaussian blur to content behind it. Useful for frosted glass-like effects.

```csharp
FBlurPane blurPane = new();
blurPane.RenderMaterial.SetStaticState(new BlurMaterial() { ... });
```

See [Materials](docs/materials/overview.md) for glass and blur materials.
