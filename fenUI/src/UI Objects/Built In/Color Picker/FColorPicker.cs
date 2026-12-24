using FenUISharp.Mathematics;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// visual part of the color picker: saturation / value area, hue and alpha slider.
    /// Use <see cref="FColorPanel"/> for the full panel with text input, saved colors and eyedropper
    /// </summary>
    public class FColorPicker : UIObject
    {
        private const float SliderHeight = 12, SliderGap = 10;

        private FHsvColor _color;
        private bool _showAlpha = true;
        private float _sliderInset;

        private readonly FColorArea _area;
        private readonly FHueSlider _hue;
        private readonly FAlphaSlider _alpha;

        public SKColor PickedColor { get => _color.ToColor(); set => HsvColor = _color.With(value); }

        /// <summary>
        /// The picked color in full precision. Setting it doesn't invoke <see cref="OnUserColorUpdated"/>
        /// </summary>
        public FHsvColor HsvColor
        {
            get => _color;
            set
            {
                Apply(value);
                OnColorUpdated?.Invoke(PickedColor);
            }
        }

        /// <summary>
        /// Invoked on every change
        /// </summary>
        public Action<SKColor>? OnColorUpdated { get; set; }

        /// <summary>
        /// Only invoked if the user changed the color
        /// </summary>
        public Action<SKColor>? OnUserColorUpdated { get; set; }

        /// <summary>
        /// Without alpha the picked color is always opaque
        /// </summary>
        public bool ShowAlpha
        {
            get => _showAlpha;
            set
            {
                _showAlpha = value;
                _alpha.Enabled.SetStaticState(value);
                UpdateLayout();
                Apply(_color);
            }
        }

        /// <summary>
        /// Free space on the left side of the sliders
        /// </summary>
        public float SliderInset { get => _sliderInset; set { _sliderInset = value; UpdateLayout(); } }

        internal FColorArea Area => _area;
        internal FHueSlider HueSlider => _hue;
        internal FAlphaSlider AlphaSlider => _alpha;

        public FColorPicker(SKColor? initialColor = null, Func<Vector2>? position = null, Func<Vector2>? size = null)
            : base(position, size ?? (() => new(150, 150)))
        {
            _area = new();
            _area.Layout.StretchHorizontal.SetStaticState(true);
            _area.Layout.StretchVertical.SetStaticState(true);
            _area.Layout.Alignment.SetStaticState(new(0.5f, 0));
            _area.Layout.AlignmentAnchor.SetStaticState(new(0.5f, 0));
            _area.OnUserColorChanged += x => ChangeByUser(_color with { Saturation = x.Saturation, Value = x.Value });
            _area.SetParent(this);

            _hue = new();
            _hue.OnUserValueChanged += _ => ChangeByUser(_color with { Hue = _hue.Hue });
            _alpha = new();
            _alpha.OnUserValueChanged += x => ChangeByUser(_color with { Alpha = x });

            foreach (var slider in new FSlider[] { _hue, _alpha })
            {
                slider.Layout.StretchHorizontal.SetStaticState(true);
                slider.Layout.Alignment.SetStaticState(new(0, 1));
                slider.Layout.AlignmentAnchor.SetStaticState(new(0, 1));
                slider.SetParent(this);
            }

            UpdateLayout();
            Apply(FHsvColor.FromColor(initialColor ?? SKColors.White));
        }

        private void UpdateLayout()
        {
            int sliders = _showAlpha ? 2 : 1;
            _area.Layout.AbsoluteMarginVertical.SetStaticState(new(0, sliders * (SliderHeight + SliderGap)));

            _alpha.Transform.LocalPosition.SetStaticState(new(0, 0));
            _hue.Transform.LocalPosition.SetStaticState(new(0, _showAlpha ? -(SliderHeight + SliderGap) : 0));
            _hue.Layout.AbsoluteMarginHorizontal.SetStaticState(new(_sliderInset, 0));
            _alpha.Layout.AbsoluteMarginHorizontal.SetStaticState(new(_sliderInset, 0));
        }

        private void ChangeByUser(FHsvColor color)
        {
            Apply(color);
            OnColorUpdated?.Invoke(PickedColor);
            OnUserColorUpdated?.Invoke(PickedColor);
        }

        // This is the only place the color is stored, the controls just display it
        private void Apply(FHsvColor color)
        {
            _color = _showAlpha ? color : color with { Alpha = 1 };
            _area.Color = _color;
            _hue.Hue = _color.Hue;
            _alpha.Value = _color.Alpha;
            _alpha.Color = PickedColor;
        }
    }
}
