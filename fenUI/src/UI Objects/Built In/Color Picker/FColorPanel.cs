using System.Globalization;
using FenUISharp.Mathematics;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Complete color panel: picker, eyedropper, hex and RGB / HSB / HSL input, saved colors, copy and paste.
    /// Has no background, put it in any panel, popup or window. Always has the size returned by <see cref="GetSize"/>
    /// </summary>
    public class FColorPanel : UIObject
    {
        private enum Mode { RGB, HSB, HSL }

        // Shared by all windows, so it stays the same when the panel gets detached
        private static volatile Mode _lastMode;

        private const float Width = 228, Row = 26;

        /// <summary>
        /// Invoked on every change
        /// </summary>
        public Action<FHsvColor>? OnColorUpdated { get; set; }

        /// <summary>
        /// Only invoked if the user changed the color
        /// </summary>
        public Action<FHsvColor>? OnUserColorUpdated { get; set; }

        /// <summary>
        /// Invoked when the eyedropper starts (true) and ends (false). The panel should stay open meanwhile
        /// </summary>
        public Action<bool>? OnSamplingChanged { get; set; }

        /// <summary>
        /// Setting it doesn't invoke <see cref="OnUserColorUpdated"/>
        /// </summary>
        public FHsvColor Color
        {
            get => Picker.HsvColor;
            set
            {
                Picker.HsvColor = value;
                OnColorUpdated?.Invoke(Color);
                Refresh();
            }
        }

        public bool IsSampling => _sampler != null;

        internal FColorPicker Picker { get; }
        internal FColorField HexField { get; }
        internal FColorField[] Channels { get; }
        internal FColorSwatches Swatches { get; }
        internal FColorPanelButton? HeaderButton { get; }

        private readonly bool _supportsAlpha;
        private readonly FColorComparison _comparison;
        private readonly FText[] _labels;
        private readonly FColorPanelButton _eyedropper;
        private readonly Dispatcher _dispatcher = FContext.GetCurrentDispatcher();

        private Mode _mode = _lastMode;
        private FColorSampler? _sampler;
        private FHsvColor _colorBeforeSampling;

        public static Vector2 GetSize(bool supportsAlpha = true) => new(Width, supportsAlpha ? 372 : 350);

        /// <param name="initialColor">The color shown at first</param>
        /// <param name="supportsAlpha">Hides everything related to alpha if false, the color is always opaque then</param>
        /// <param name="originalColor">The color the user can go back to, the initial one by default</param>
        public FColorPanel(FHsvColor initialColor, bool supportsAlpha = true, SKColor? originalColor = null)
            : this(initialColor, supportsAlpha, originalColor, null, null) { }

        internal FColorPanel(FHsvColor initialColor, bool supportsAlpha, SKColor? originalColor, string? headerIcon, Action? onHeaderButton)
            : base(size: () => GetSize(supportsAlpha))
        {
            _supportsAlpha = supportsAlpha;
            if (!supportsAlpha) initialColor = initialColor with { Alpha = 1 };

            // Header

            _comparison = new() { Original = originalColor ?? initialColor.ToColor() };
            _comparison.OnRevert += () => ChangeByUser(Color.With(_comparison.Original));
            Place(_comparison, 0, 0, 46, Row);

            HexField = new(9);
            HexField.OnInput += ParseHex;
            HexField.OnCommit += () => Refresh();
            Place(HexField, 52, 0, 84, Row);

            Place(new FColorPanelButton(FColorPanelButton.Copy, () => FTextInputField.TrySetClipboardText(Color.ToHex())), 142, 1, 24, 24);
            Place(new FColorPanelButton(FColorPanelButton.Paste, () => { if (FTextInputField.TryGetClipboardText(out var text)) ParseHex(text); }), 170, 1, 24, 24);
            if (headerIcon != null && onHeaderButton != null)
                Place(HeaderButton = new FColorPanelButton(headerIcon, onHeaderButton), 204, 1, 24, 24);

            // Picker

            float y = Row + 12, height = supportsAlpha ? 184 : 162;
            Picker = new(initialColor.ToColor()) { ShowAlpha = supportsAlpha, SliderInset = 36 };
            Picker.HsvColor = initialColor;
            Picker.OnUserColorUpdated += _ => { OnColorUpdated?.Invoke(Color); OnUserColorUpdated?.Invoke(Color); Refresh(); };
            Place(Picker, 0, y, Width, height);

            float slidersHeight = supportsAlpha ? 34 : 12;
            _eyedropper = new(FColorPanelButton.Eyedropper, ToggleSampling);
            Place(_eyedropper, 0, y + height - slidersHeight / 2 - 14, 28, 28);

            // Values

            y += height + 12;
            float modesY = y;
            y += 40;
            int count = supportsAlpha ? 4 : 3;
            float fieldWidth = (Width - (count - 1) * 6) / count;
            Channels = new FColorField[count];
            _labels = new FText[count];
            for (int i = 0; i < count; i++)
            {
                int channel = i;
                var field = Channels[i] = new(5);
                field.OnInput += text => ParseChannel(channel, text);
                field.OnCommit += () => Refresh();
                field.OnStep += step => { if (!field.IsEditing) SetChannel(channel, GetChannel(channel) + step); };
                Place(field, i * (fieldWidth + 6), y, fieldWidth, Row);
                Place(_labels[i] = new FText(TextModelFactory.CreateBasic("")), i * (fieldWidth + 6), y + Row, fieldWidth, 16);
            }

            // Saved colors

            y += Row + 24;
            Swatches = new();
            Swatches.OnSelected += x => ChangeByUser(Color.With(supportsAlpha ? x : x.WithAlpha(255)));
            Swatches.OnAdd += () => FSavedColors.Add(Color.ToColor());
            Place(Swatches, 0, y, Width, 47);

            // Invokes the callback for the initial selection right away, so everything else has to exist already
            var modes = new FSegmentedControl(new(Enum.GetNames<Mode>().ToDictionary(x => TextModelFactory.CreateBasic(x, 12), x => (Action<int>)(i => SetMode((Mode)i)))), (int)_mode);
            modes.CornerRadius.SetStaticState(8);
            Place(modes, 0, modesY, null, null);
        }

        private void Place(UIObject item, float x, float y, float? width, float? height)
        {
            item.Layout.Alignment.SetStaticState(new(0, 0));
            item.Layout.AlignmentAnchor.SetStaticState(new(0, 0));
            item.Transform.LocalPosition.SetStaticState(new(x, y));
            if (width != null && height != null) item.Transform.Size.SetStaticState(new(width.Value, height.Value));
            item.SetParent(this);
        }

        private void ChangeByUser(FHsvColor color)
        {
            Color = color;
            OnUserColorUpdated?.Invoke(Color);
        }

        private void Refresh()
        {
            _comparison.Current = Color.ToColor();
            HexField.Display(Color.ToHex(false));
            for (int i = 0; i < Channels.Length; i++)
                Channels[i].Display(MathF.Round(GetChannel(i)).ToString(CultureInfo.InvariantCulture));
        }

        #region Values

        private void SetMode(Mode mode)
        {
            _mode = _lastMode = mode;
            UpdateLabels();
            Refresh();
        }

        private void UpdateLabels()
        {
            string[] names = _mode switch
            {
                Mode.RGB => ["R", "G", "B", "A %"],
                Mode.HSB => ["H °", "S %", "B %", "A %"],
                _ => ["H °", "S %", "L %", "A %"]
            };
            for (int i = 0; i < _labels.Length; i++)
                _labels[i].Model = TextModelFactory.CreateBasic(names[i], 11, textColor: () => FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme.OnSurface.WithAlpha(150));
        }

        private float GetChannel(int index)
        {
            if (index == 3) return Color.Alpha * 100;

            var c = Color;
            if (_mode == Mode.RGB)
            {
                var rgb = c.ToColor();
                return index == 0 ? rgb.Red : index == 1 ? rgb.Green : rgb.Blue;
            }
            if (index == 0) return c.Hue;

            var hsl = c.ToHsl();
            return 100 * (_mode == Mode.HSB ? (index == 1 ? c.Saturation : c.Value) : (index == 1 ? hsl.Saturation : hsl.Lightness));
        }

        private void SetChannel(int index, float value)
        {
            var c = Color;
            float max = index == 3 ? 100 : _mode == Mode.RGB ? 255 : index == 0 ? 360 : 100;
            value = Math.Clamp(value, 0, max);

            if (index == 3) c = c with { Alpha = value / 100 };
            else if (_mode == Mode.RGB)
            {
                var rgb = c.ToColor();
                byte b = (byte)MathF.Round(value);
                // Keep the exact alpha, it can be set in finer steps than SKColor has
                c = c.With(index == 0 ? rgb.WithRed(b) : index == 1 ? rgb.WithGreen(b) : rgb.WithBlue(b)) with { Alpha = c.Alpha };
            }
            else if (index == 0) c = c with { Hue = value };
            else if (_mode == Mode.HSB) c = index == 1 ? c with { Saturation = value / 100 } : c with { Value = value / 100 };
            else
            {
                var (h, s, l) = c.ToHsl();
                var hsl = index == 1 ? FHsvColor.FromHsl(h, value / 100, l, c.Alpha) : FHsvColor.FromHsl(h, s, value / 100, c.Alpha);
                c = hsl.Value == 0 ? hsl with { Saturation = c.Saturation } : hsl;
            }
            ChangeByUser(c);
        }

        private void ParseChannel(int index, string text)
        {
            text = text.Trim().TrimEnd('%', '°').Replace(',', '.');
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) && float.IsFinite(value))
                SetChannel(index, value);
        }

        private void ParseHex(string text)
        {
            if (!FHsvColor.TryParseHex(text, out var color, out bool hasAlpha)) return;

            var parsed = Color.With(hasAlpha && _supportsAlpha ? color : color.WithAlpha(Color.ToColor().Alpha));
            ChangeByUser(hasAlpha ? parsed : parsed with { Alpha = Color.Alpha });
        }

        #endregion

        #region Eyedropper

        private void ToggleSampling()
        {
            if (_sampler != null) { _sampler.Cancel(); return; }

            _colorBeforeSampling = Color;
            _eyedropper.IsActive = true;
            OnSamplingChanged?.Invoke(true);
            _sampler = new(
                color => _dispatcher.Invoke(() => { if (!IsDisposed && IsSampling) ChangeByUser(Color.With(color) with { Alpha = _colorBeforeSampling.Alpha }); }),
                picked => _dispatcher.Invoke(() => EndSampling(picked)));
        }

        private void EndSampling(bool picked)
        {
            if (IsDisposed || _sampler == null) return;
            _sampler = null;
            _eyedropper.IsActive = false;
            if (!picked) ChangeByUser(_colorBeforeSampling);
            OnSamplingChanged?.Invoke(false);
        }

        #endregion

        protected override void OnDispose()
        {
            base.OnDispose();
            _sampler?.Cancel();
            _sampler = null;
        }
    }
}
