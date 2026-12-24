using FenUISharp.Mathematics;
using FenUISharp.RuntimeEffects;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Selects saturation (horizontal) and value (vertical) of a color
    /// </summary>
    public class FColorArea : FPanel
    {
        private FHsvColor _color = new(0, 0, 1);

        /// <summary>
        /// Setting it doesn't invoke <see cref="OnUserColorChanged"/>
        /// </summary>
        public FHsvColor Color
        {
            get => _color;
            set
            {
                if (_color == value) return;
                _color = value;
                Invalidate(Invalidation.SurfaceDirty);
            }
        }

        public Action<FHsvColor>? OnUserColorChanged { get; set; }

        private readonly Spring _knobSpring = new(5f, 2f);
        private Vector2 _knob;

        public FColorArea(Func<Vector2>? position = null, Func<Vector2>? size = null) : base(position, size, cornerRadius: 14)
        {
            _drawBasePanel = false;
            Padding.SetStaticState(12);

            InteractiveSurface.EnableMouseActions.SetStaticState(true);
            InteractiveSurface.ExtendInteractionRadius.SetStaticState(0);
            InteractiveSurface.OnMouseAction += code =>
            {
                if (code.button == MouseInputButton.Left && code.state == MouseInputState.Down) Pick();
            };
            InteractiveSurface.OnDrag += _ => Pick();
        }

        private void Pick() => PickAt(Transform.GlobalToDrawLocal(FContext.GetCurrentWindow().ClientMousePosition));

        internal void PickAt(Vector2 local)
        {
            var bounds = Shape.LocalBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            Color = _color with
            {
                Saturation = Math.Clamp(local.x / bounds.Width, 0, 1),
                Value = 1 - Math.Clamp(local.y / bounds.Height, 0, 1)
            };
            OnUserColorChanged?.Invoke(_color);
        }

        protected override void Update()
        {
            base.Update();

            // The spring is only visual and relative to the size. The color never depends on it
            var knob = _knobSpring.Update(FContext.DeltaTime, new Vector2(_color.Saturation, 1 - _color.Value) * 100) / 100;
            if (MathF.Abs(knob.x - _knob.x) + MathF.Abs(knob.y - _knob.y) < 0.0005f) return;
            _knob = new(knob.x, knob.y);
            Invalidate(Invalidation.SurfaceDirty);
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);

            var bounds = Shape.LocalBounds;
            var effect = RuntimeEffectCache.GetShader(@"
                uniform float2 size;
                uniform float3 hue;

                half4 main(float2 p) {
                    float2 uv = clamp(p / size, 0.0, 1.0);
                    return half4(half3(mix(float3(1.0), hue, uv.x) * (1.0 - uv.y)), 1.0);
                }");
            if (effect == null) return;

            var hue = new FHsvColor(_color.Hue, 1, 1).ToColor();
            using var uniforms = new SKRuntimeEffectUniforms(effect);
            uniforms["size"] = new[] { bounds.Width, bounds.Height };
            uniforms["hue"] = new[] { hue.Red / 255f, hue.Green / 255f, hue.Blue / 255f };

            using var path = GetPanelPath();
            using var shader = effect.ToShader(uniforms);
            using var paint = GetRenderPaint();
            paint.Shader = shader;
            canvas.DrawPath(path, paint);
            ColorDrawing.DrawOutline(canvas, path);

            ColorDrawing.DrawKnob(canvas, new(_knob.x * bounds.Width, _knob.y * bounds.Height), 7, _color.ToColor());
        }
    }
}
