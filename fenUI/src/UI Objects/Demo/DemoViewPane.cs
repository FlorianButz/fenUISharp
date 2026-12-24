
using FenUISharp.Behavior;
using FenUISharp.Objects.Text.Layout;
using FenUISharp.Materials;
using FenUISharp.Mathematics;
using FenUISharp.Objects.Buttons;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Model;
using FenUISharp.States;
using FenUISharp.WinFeatures;
using SkiaSharp;
using FenUISharp.AnimatedVectors;
using FenUISharp.Logging;

namespace FenUISharp.Objects
{
    public class DemoViewPane : View
    {
        public override List<UIObject> Create()
        {
            FPanel panel = new();
            panel.RenderMaterial.SetStaticState(new EmptyDefaultMaterial() { BaseColor = () => SKColors.Transparent });
            panel.Layout.StretchHorizontal.SetStaticState(true);
            panel.Layout.StretchVertical.SetStaticState(true);
            panel.Layout.MarginVertical.SetStaticState(25);

            StackContentComponent layout = new(panel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.Scroll);
            layout.ContentFade = true;
            layout.ContentBlur = true;
            // layout.MaxBlur = 10;
            // layout.BlurLength = 100;

            FSimpleButton fga = new(new FText(TextModelFactory.CreateBasic("")), () => FenUI.Demo());
            fga.Transform.LocalPosition.SetStaticState(new(100, 45));
            FSimpleButton fg = new(new FText(TextModelFactory.CreateBasic("")), () => FContext.GetCurrentWindow().WithView(new DemoViewPane()));
            FSimpleButton fg2 = new(new FText(TextModelFactory.CreateBasic("")), () => new FPopupPanel(() => new(150, 400), hasTail: false, scaleAnimationFromZero: false).Show(() => new(0, 0)), position: () => new(200, 0));

            FPanel glass = new();
            glass.RenderMaterial.SetStaticState(new GlassMaterial(() => glass.Composition.GrabBehindPlusBuffer(glass.Shape.GlobalBounds, 1f)));
            glass.CornerRadius.SetStaticState(200);
            glass.UseSquircle.SetStaticState(false);
            glass.Transform.Size.SetStaticState(new(250, 250));


            ContextMenuDemo.AddSection(panel);

            {
                FText title = new(TextModelFactory.CreateBasic("Backdrop", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                // Everything drawn by the window is cut out behind this panel, so only the desktop is visible
                FBackdropPanel backdropPanel = new(size: () => new(500, 150), source: BackdropSource.Desktop);
                backdropPanel.SetParent(panel);

                FText text = new(TextModelFactory.CreateBasic("Live blur of the desktop, cut to the shape of the panel"), size: () => new(400, 50));
                text.SetParent(backdropPanel);

                FSimpleButton openWindow = new(new FText(TextModelFactory.CreateBasic("Open Borderless Window")), () => BackdropWindowDemo.Open(FContext.GetCurrentWindow()));
                openWindow.SetParent(panel);
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Images", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Horizontal, StackContentComponent.ContentStackBehavior.SizeToFitAll);

                FImage img1 = new(() => Resources.GetImage("test-img"), size: () => new(75, 75));
                img1.ScaleMode.SetStaticState(FImage.ImageScaleMode.Stretch);
                img1.SetParent(subpanel);

                FImage img3 = new(() => Resources.GetImage("test-img"), size: () => new(133, 75));
                img1.ScaleMode.SetStaticState(FImage.ImageScaleMode.Contain);
                img3.SetParent(subpanel);

                FImage img2 = new(() => Resources.GetImage("test-img"), size: () => new(75, 75));
                img1.ScaleMode.SetStaticState(FImage.ImageScaleMode.Fit);
                img2.SetParent(subpanel);

                sublayout.FullUpdateLayout();
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Text", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.Transform.Size.SetStaticState(new(500, 0));
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
                sublayout.Gap.SetStaticState(25);
                sublayout.Pad.SetStaticState(30);

                FText text1 = new(TextModelFactory.CreateBasic("Lorem ipsum dolor sit amet, consetetur sadipscing elitr, sed diam nonumy eirmod tempor invidunt ut labore et dolore magna aliquyam erat, sed diam voluptua. At vero eos et accusam et justo duo dolores et ea rebum. Stet clita kasd gubergren, no sea takimata sanctus est"), size: () => new(0, 100));
                text1.Layout.StretchHorizontal.SetStaticState(true);
                text1.Layout.MarginHorizontal.SetStaticState(65);
                text1.Transform.Size.SetStaticState(new(0, text1.LayoutModel.GetBoundingRect(text1.Model, SKRect.Create(subpanel.Transform.Size.CachedValue.x, 250)).Height));
                text1.SetParent(subpanel);
                
                FText text2 = new(TextModelFactory.CreateTest("Multiple text styles in one!"), size: () => new(0, 100));
                text2.Layout.StretchHorizontal.SetStaticState(true);
                text2.Layout.MarginHorizontal.SetStaticState(65);
                text2.Transform.Size.SetStaticState(new(0, text2.LayoutModel.GetBoundingRect(text2.Model, SKRect.Create(subpanel.Transform.Size.CachedValue.x, 250)).Height));
                text2.SetParent(subpanel);
                
                FText text3 = new(TextModelFactory.CreateBasic("Dynamic text processors"), size: () => new(0, 100));
                text3.Layout.StretchHorizontal.SetStaticState(true);
                text3.LayoutModel = new WiggleCharsLayoutProcessor(text3, new WrapLayout(text3));
                text3.Layout.MarginHorizontal.SetStaticState(65);
                text3.Transform.Size.SetStaticState(new(0, text3.LayoutModel.GetBoundingRect(text3.Model, SKRect.Create(subpanel.Transform.Size.CachedValue.x, 250)).Height));
                text3.SetParent(subpanel);
                
                FText text4 = new(TextModelFactory.CreateBasic("Text change animation (Text 1)"), size: () => new(0, 100));
                text4.Layout.StretchHorizontal.SetStaticState(true);
                text4.LayoutModel = new NumericTextLayoutProcessor(text4, new WrapLayout(text4));
                text4.Layout.MarginHorizontal.SetStaticState(65);
                text4.Transform.Size.SetStaticState(new(0, text4.LayoutModel.GetBoundingRect(text4.Model, SKRect.Create(subpanel.Transform.Size.CachedValue.x, 250)).Height));
                text4.SetParent(subpanel);

                // Doesn't fit, so it slides through
                FText scrollingText = new(TextModelFactory.CreateBasic("This text is too long for its place. Instead of ending with an ellipsis, it slides through and starts over again"), size: () => new(0, 30)) { Overflow = TextOverflow.Scroll };
                scrollingText.Layout.StretchHorizontal.SetStaticState(true);
                scrollingText.Layout.MarginHorizontal.SetStaticState(65);
                scrollingText.SetParent(subpanel);

                // Numeric text transition (SwiftUI .numericText()): a counter that steps up and down
                FText counter = new(TextModelFactory.CreateBasic("1,250", 32, bold: true), size: () => new(0, 60));
                counter.Layout.StretchHorizontal.SetStaticState(true);
                counter.Layout.MarginHorizontal.SetStaticState(65);
                counter.LayoutModel = new NumericTextLayoutProcessor(counter, new WrapLayout(counter));
                counter.SetParent(subpanel);

                int counterValue = 1250;
                double nextCounterStep = 0;
                FContext.GetCurrentWindow().Callbacks.OnPreUpdate += () =>
                {
                    if (FContext.Time < nextCounterStep) return;
                    nextCounterStep = FContext.Time + 1.2;

                    // Mostly small steps, sometimes a jump that changes the width
                    int delta = Random.Shared.Next(4) == 0 ? Random.Shared.Next(-900, 9000) : Random.Shared.Next(-9, 25);
                    counterValue = Math.Max(0, counterValue + delta);
                    counter.Model = TextModelFactory.CreateBasic(counterValue.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), 32, bold: true);
                };

                float val = 0;
                int lastText = 0;
                FContext.GetCurrentWindow().Callbacks.OnPreUpdate += () =>
                {
                    val = ((float)Math.Sin(FContext.Time) + 1) / 2 + 1.5f;

                    int text = (int)val;
                    if (lastText != text)
                        text4.Model = TextModelFactory.CreateBasic($"{Math.Round(Random.Shared.NextSingle() * 10) / 10} <- Random number\n Text change animation (Text {text})");
                    lastText = text;
                };

                sublayout.FullUpdateLayout();
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Sliders / Scrollers", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.Transform.Size.SetStaticState(new(500, 0));
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
                sublayout.Pad.SetStaticState(25);
                sublayout.Gap.SetStaticState(30);

                FSlider slider1 = new(width: 150);
                slider1.SetParent(subpanel);

                FSlider slider2 = new(width: 150);
                slider2.SnappingInterval = 0.25f;
                slider2.KnobSize = new(slider2.KnobSize.x / 2.5f, slider2.KnobSize.y);
                slider2.SetParent(subpanel);

                FNumericScroller scroller1 = new(new FText(TextModelFactory.CreateBasic("")), () => "C");
                scroller1.MaxValue.SetStaticState(100);
                scroller1.Value = 10;
                scroller1.SetParent(subpanel);

                sublayout.FullUpdateLayout();
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Toggles", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.Transform.Size.SetStaticState(new(500, 0));
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
                sublayout.Pad.SetStaticState(25);
                sublayout.Gap.SetStaticState(30);

                FRoundToggle t1 = new();
                t1.SetParent(subpanel);

                FToggle t2 = new();
                t2.SetParent(subpanel);

                sublayout.FullUpdateLayout();
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Button Groups", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                {
                    FPanel subpanel = new();
                    subpanel.SetParent(panel);

                    StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Horizontal, StackContentComponent.ContentStackBehavior.SizeToFitAll);

                    FRoundToggle toggle1 = new();
                    toggle1.SetParent(subpanel);

                    FRoundToggle toggle2 = new();
                    toggle2.SetParent(subpanel);

                    FRoundToggle toggle3 = new();
                    toggle3.SetParent(subpanel);

                    FButtonGroup btnGroup = new();
                    btnGroup.Add(toggle1);
                    btnGroup.Add(toggle2);
                    btnGroup.Add(toggle3);

                    btnGroup.AllowMultiSelect = false;
                    btnGroup.AlwaysMustSelectOne = true;

                    sublayout.FullUpdateLayout();
                }

                {
                    FPanel subpanel = new();
                    subpanel.SetParent(panel);

                    StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Horizontal, StackContentComponent.ContentStackBehavior.SizeToFitAll);

                    FRoundToggle toggle1 = new();
                    toggle1.SetParent(subpanel);

                    FRoundToggle toggle2 = new();
                    toggle2.SetParent(subpanel);

                    FRoundToggle toggle3 = new();
                    toggle3.SetParent(subpanel);

                    FButtonGroup btnGroup = new();
                    btnGroup.Add(toggle1);
                    btnGroup.Add(toggle2);
                    btnGroup.Add(toggle3);

                    btnGroup.AllowMultiSelect = true;
                    btnGroup.AlwaysMustSelectOne = true;

                    sublayout.FullUpdateLayout();
                }

                {
                    FPanel subpanel = new();
                    subpanel.SetParent(panel);

                    StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Horizontal, StackContentComponent.ContentStackBehavior.SizeToFitAll);

                    FRoundToggle toggle1 = new();
                    toggle1.SetParent(subpanel);

                    FRoundToggle toggle2 = new();
                    toggle2.SetParent(subpanel);

                    FRoundToggle toggle3 = new();
                    toggle3.SetParent(subpanel);

                    FButtonGroup btnGroup = new();
                    btnGroup.Add(toggle1);
                    btnGroup.Add(toggle2);
                    btnGroup.Add(toggle3);

                    btnGroup.AllowMultiSelect = false;
                    btnGroup.AlwaysMustSelectOne = false;

                    sublayout.FullUpdateLayout();
                }
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Segmented Controls", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.Transform.Size.SetStaticState(new(500, 0));
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
                sublayout.Pad.SetStaticState(10);
                sublayout.Gap.SetStaticState(5);

                FSegmentedControl segmentedControl1 = new(new(new()
                {
                    [TextModelFactory.CreateBasic("B", bold: true)] = (x) => { },
                    [TextModelFactory.CreateBasic("U", underlined: true)] = (x) => { },
                    [TextModelFactory.CreateBasic("I", italic: true)] = (x) => { }
                }), 2);
                segmentedControl1.SetParent(subpanel);

                FSegmentedControl segmentedControl2 = new FSegmentedControl(new(new()
                {
                    [TextModelFactory.CreateBasic("Text 1")] = (x) => { },
                    [TextModelFactory.CreateBasic("Text 2")] = (x) => { },
                    [TextModelFactory.CreateBasic("Text 2")] = (x) => { }
                }), 2);
                segmentedControl2.SetParent(subpanel);

                sublayout.FullUpdateLayout();
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Other Controls", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.Transform.Size.SetStaticState(new(500, 0));
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
                sublayout.Pad.SetStaticState(25);
                sublayout.Gap.SetStaticState(30);

                FColorPatch colorPatch = new(SKColors.Red);
                colorPatch.SetParent(subpanel);

                FColorPatch opaqueColorPatch = new(SKColors.DodgerBlue) { SupportsAlpha = false };
                opaqueColorPatch.SetParent(subpanel);

                FTextInputField textInputField = new(new FText(TextModelFactory.CreateBasic("")));
                textInputField.SetParent(subpanel);
                FTextInputField textInputFieldPassword = new(new FText(TextModelFactory.CreateBasic("")))
                {
                    PlaceholderText = "Type in password...",
                    TextInputMode = FTextInputField.TextInputFieldMode.Password
                };
                textInputFieldPassword.SetParent(subpanel);

                sublayout.FullUpdateLayout();
            }

            {
                FText title = new(TextModelFactory.CreateBasic("Theme", 20, bold: true), size: () => new Vector2(200, 75));
                title.SetParent(panel);

                FPanel subpanel = new();
                subpanel.Transform.Size.SetStaticState(new(500, 0));
                subpanel.SetParent(panel);

                StackContentComponent sublayout = new(subpanel, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.SizeToFit);
                sublayout.Pad.SetStaticState(10);
                sublayout.Gap.SetStaticState(5);

                FSegmentedControl segmentedControl1 = new(new(new()
                {
                    [TextModelFactory.CreateBasic("Light")] =
                        (x) => {    FContext.GetCurrentWindow().WindowThemeManager.SetTheme(Resources.GetTheme("default-light"));
                                        FContext.GetCurrentWindow().Properties.UseSystemDarkMode = false; },
                    [TextModelFactory.CreateBasic("Dark")] =
                        (x) => {    FContext.GetCurrentWindow().WindowThemeManager.SetTheme(Resources.GetTheme("default-dark"));
                                        FContext.GetCurrentWindow().Properties.UseSystemDarkMode = true; }
                }), 1);
                segmentedControl1.SetParent(subpanel);

                sublayout.FullUpdateLayout();
            }

            // TODO: Fix layout update order
            // FContext.GetCurrentDispatcher().InvokeLater(() => layout.FullUpdateLayout(), 5L);
            return new List<UIObject>() { panel, fg, fg2, fga };
        }
    }
}