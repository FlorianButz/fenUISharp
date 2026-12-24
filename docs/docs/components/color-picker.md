# Color Picker

## FColorPatch

A button that shows a color and opens the color panel to change it. The left half of the patch shows the color without alpha, the right half with it.

```csharp
FColorPatch patch = new(SKColors.DodgerBlue);
patch.OnUserColorUpdated += color => { /* SKColor, only changes made by the user */ };
patch.SetParent(panel);
```

| Property / method | Description |
|----------|-------------|
| `PickedColor` | The color. Setting it also updates an open panel |
| `HsvColor` | The same as `FHsvColor`, in full precision |
| `OnColorUpdated` | Invoked on every change, also from code |
| `OnUserColorUpdated` | Only invoked if the user changed the color |
| `SupportsAlpha` | If false, the color is always opaque and the panel has no alpha controls |
| `OpenPicker()` / `ClosePicker()` | Opens the panel as a popover / closes it |
| `DetachPicker()` | Moves the panel into its own window |
| `IsPickerOpen` / `IsPickerDetached` | State of the panel |

The button in the top right corner of the panel detaches it. The detached window stays connected to the patch in both directions. It closes by itself if the patch gets disposed, disabled, hidden or not interactable, and together with the window of the patch. If the window is too small for the popover, the panel is detached right away.

## FColorPanel

The content of the popover, can be put anywhere. It has no background and always the size `FColorPanel.GetSize()`.

- Saturation / value area, hue and alpha slider
- Eyedropper for the whole screen. Click picks a color, right click and escape cancel
- Hex (`RGB`, `RGBA`, `RRGGBB`, `RRGGBBAA`) and RGB / HSB / HSL input. The mouse wheel changes the numbers
- Original and current color, a click goes back to the original
- Saved colors. `+` saves the current one, right click removes one
- Copy and paste as hex

```csharp
FColorPanel panel = new(FHsvColor.FromColor(SKColors.Red));
panel.OnUserColorUpdated += color => { /* FHsvColor */ };
```

## FSavedColors

The saved colors are shared by all panels of the app. FenUI doesn't write them to disk, do that yourself to keep them:

```csharp
FSavedColors.Set(LoadColors());
FSavedColors.Changed += () => SaveColors(FSavedColors.Colors); // Can be invoked on the thread of any window
```

## FColorPicker

Only the visual part: area, hue slider and alpha slider. Stretches to any size.

```csharp
FColorPicker picker = new(SKColors.Red, size: () => new(200, 180));
picker.OnColorUpdated += color => { /* SKColor */ };
```

## FHueSlider / FAlphaSlider / FColorArea

The individual controls. The value of both sliders goes from 0 to 1, `FHueSlider.Hue` is the same in degrees.

```csharp
FHueSlider hueSlider = new();
hueSlider.OnUserValueChanged += _ => { /* hueSlider.Hue */ };
```
