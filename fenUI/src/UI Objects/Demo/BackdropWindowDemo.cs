using FenUISharp.Mathematics;
using FenUISharp.Objects.Buttons;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Layout;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Demo of a window without any system border or background. The panel of the <see cref="FPanelWindow"/> is the window
    /// </summary>
    internal static class BackdropWindowDemo
    {
        private static readonly Vector2 PanelSize = new(412, 312);

        /// <summary>
        /// Opens the window in the middle of another one
        /// </summary>
        public static void Open(FWindow opener)
        {
            var position = opener.Shape.Position + (opener.Shape.Size - PanelSize * opener.Shape.WindowDPIScale) / 2;

            FPanelWindow.Open(() =>
            {
                FPanelWindow window = new("Panel Window", "fenUIBackdropWindowDemo", PanelSize, position) { CornerRadius = 40, CloseOnEscape = true };
                window.WithView(new BackdropWindowView());
                return window;
            }).Show();
        }

        internal class BackdropWindowView : View
        {
            public override List<UIObject> Create()
            {
                var window = (FPanelWindow)FContext.GetCurrentWindow();
                var backdrop = window.Panel!;

                // The window comes with the panel, the title bar and dragging. Everything in here is placed below the title bar
                List<UIObject> items = new();
                AddText(items, "This panel is the window", 20, -105, bold: true);
                AddText(items, "No system border, no Mica. Drag it anywhere.", 14, -76);

                AddSlider(items, "Blur", -30, 0, 80, backdrop.Backdrop.BlurRadius.CachedValue, x => backdrop.Backdrop.BlurRadius.SetStaticState(x));
                AddSlider(items, "Saturation", 10, 0, 3, backdrop.Backdrop.Saturation.CachedValue, x => backdrop.Backdrop.Saturation.SetStaticState(x));
                AddSlider(items, "Corners", 50, 0, 100, backdrop.CornerRadius.CachedValue, x => backdrop.CornerRadius.SetStaticState(x));

                items.Add(new FSimpleButton(new FText(TextModelFactory.CreateBasic("Close")), window.Close, position: () => new(0, 100), minWidth: 80));
                return items;
            }

            private static FText AddText(List<UIObject> items, string content, float textSize, float y, bool bold = false)
            {
                var align = new TextAlign() { HorizontalAlign = TextAlign.AlignType.Middle, VerticalAlign = TextAlign.AlignType.Middle };
                FText text = new(TextModelFactory.CreateBasic(content, textSize, bold: bold, align: align), () => new(0, y), () => new(380, 30));
                items.Add(text);
                return text;
            }

            private static void AddSlider(List<UIObject> items, string label, float y, float min, float max, float value, Action<float> onChanged)
            {
                var align = new TextAlign() { HorizontalAlign = TextAlign.AlignType.Start, VerticalAlign = TextAlign.AlignType.Middle };
                FText text = new(TextModelFactory.CreateBasic(label, 14, align: align), () => new(-110, y), () => new(100, 30));
                items.Add(text);

                FSlider slider = new(() => new(60, y), width: 200);
                slider.MinValue.SetStaticState(min);
                slider.MaxValue.SetStaticState(max);
                slider.SilentSetValue(value);
                slider.OnUserValueChanged += onChanged;
                items.Add(slider);
            }
        }
    }
}
