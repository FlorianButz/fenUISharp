using FenUISharp.Mathematics;
using FenUISharp.Native;
using FenUISharp.Objects.Buttons;
using FenUISharp.Objects.Menus;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Layout;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Demo of a window without any system border or background. A single <see cref="FBackdropPanel"/> is the window
    /// </summary>
    internal static class BackdropWindowDemo
    {
        private static readonly Vector2 WindowSize = new(460, 360);

        /// <summary>
        /// Opens the window in the middle of another one
        /// </summary>
        public static void Open(FWindow opener)
        {
            float scale = opener.Shape.WindowDPIScale;
            var size = WindowSize * scale;
            var position = opener.Shape.Position + (opener.Shape.Size - size) / 2;

            // Every window runs on its own thread
            Thread thread = new(() =>
            {
                FTransparentWindow window = new("Backdrop Window", "fenUIBackdropWindowDemo", position, size);
                window.WithView(new BackdropWindowView());
                window.Properties.IsWindowVisible = true;
                window.BeginWindowLoop();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }

        internal class BackdropWindowView : View
        {
            // Space for the shadow, clicks go through it
            private const float ShadowMargin = 24;

            public override List<UIObject> Create()
            {
                var window = FContext.GetCurrentWindow();

                FBackdropPanel panel = new(cornerRadius: 40);
                panel.Layout.StretchHorizontal.SetStaticState(true);
                panel.Layout.StretchVertical.SetStaticState(true);
                panel.Layout.MarginHorizontal.SetStaticState(ShadowMargin);
                panel.Layout.MarginVertical.SetStaticState(ShadowMargin);

                // There is no title bar, so the panel itself moves the window
                Vector2 cursorStart = new(0, 0), windowStart = new(0, 0);
                panel.InteractiveSurface.EnableMouseActions.SetStaticState(true);
                panel.InteractiveSurface.OnDragStart += () =>
                {
                    cursorStart = Win32APIs.GetCursorPosition();
                    windowStart = window.Shape.Position;
                };
                panel.InteractiveSurface.OnDrag += _ => window.Shape.Position = windowStart + (Win32APIs.GetCursorPosition() - cursorStart);

                AddText(panel, "This panel is the window", 20, -115, bold: true);
                AddText(panel, "No system border, no Mica. Drag it anywhere.", 14, -85);

                AddSlider(panel, "Blur", -35, 0, 80, panel.Backdrop.BlurRadius.CachedValue, x => panel.Backdrop.BlurRadius.SetStaticState(x));
                AddSlider(panel, "Saturation", 5, 0, 3, panel.Backdrop.Saturation.CachedValue, x => panel.Backdrop.Saturation.SetStaticState(x));
                AddSlider(panel, "Corners", 45, 0, 100, panel.CornerRadius.CachedValue, x => panel.CornerRadius.SetStaticState(x));

                FSimpleButton close = new(new FText(TextModelFactory.CreateBasic("Close")), () => FMenuNative.PostMessage(window.hWnd, FMenuNative.WM_CLOSE, 0, 0), position: () => new(0, 110), minWidth: 80);
                close.SetParent(panel);

                return new() { panel };
            }

            private static FText AddText(UIObject parent, string content, float textSize, float y, bool bold = false)
            {
                var align = new TextAlign() { HorizontalAlign = TextAlign.AlignType.Middle, VerticalAlign = TextAlign.AlignType.Middle };
                FText text = new(TextModelFactory.CreateBasic(content, textSize, bold: bold, align: align), () => new(0, y), () => new(380, 30));
                text.SetParent(parent);
                return text;
            }

            private static void AddSlider(UIObject parent, string label, float y, float min, float max, float value, Action<float> onChanged)
            {
                var align = new TextAlign() { HorizontalAlign = TextAlign.AlignType.Start, VerticalAlign = TextAlign.AlignType.Middle };
                FText text = new(TextModelFactory.CreateBasic(label, 14, align: align), () => new(-110, y), () => new(100, 30));
                text.SetParent(parent);

                FSlider slider = new(() => new(60, y), width: 200);
                slider.MinValue.SetStaticState(min);
                slider.MaxValue.SetStaticState(max);
                slider.SilentSetValue(value);
                slider.OnUserValueChanged += onChanged;
                slider.SetParent(parent);
            }
        }
    }
}
