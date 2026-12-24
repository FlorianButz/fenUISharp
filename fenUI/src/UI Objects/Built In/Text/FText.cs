using FenUISharp.Mathematics;
using FenUISharp.Objects.Text.Layout;
using FenUISharp.Objects.Text.Model;
using FenUISharp.Objects.Text.Rendering;
using SkiaSharp;

namespace FenUISharp.Objects.Text
{
    public class FText : UIObject
    {
        protected TextModel _model;
        public TextModel Model { get { return _model; } set { var lastModel = _model; _model = value; if(lastModel != _model) { OnModelChanged?.Invoke(); OnAnyChange?.Invoke(); Invalidate(Invalidation.All); } } }

        protected TextRenderer _renderer;
        public TextRenderer Renderer { get { return _renderer; } set { _renderer = value; OnRendererChanged?.Invoke(); OnAnyChange?.Invoke(); Invalidate(Invalidation.SurfaceDirty); } }

        protected TextLayout _layout;
        public TextLayout LayoutModel { get { return _layout; } set { _layout = value; OnLayoutChanged?.Invoke(); OnAnyChange?.Invoke(); Invalidate(Invalidation.All); } }

        private TextScroller? _scroller;
        private TextOverflow _overflow = TextOverflow.Layout;

        /// <summary>
        /// Whether text that is too wide is left to the layout (line breaks, ellipsis), or scrolls through on a single line
        /// </summary>
        public TextOverflow Overflow { get => _overflow; set { if (_overflow == value) return; _overflow = value; Scroller.Restart(); Invalidate(Invalidation.SurfaceDirty); } }

        /// <summary>
        /// Speed, distance and fade for <see cref="TextOverflow.Scroll"/>
        /// </summary>
        public TextScroller Scroller => _scroller ??= new(this);

        public Action? OnModelChanged { get; set; }
        public Action? OnRendererChanged { get; set; }
        public Action? OnLayoutChanged { get; set; }

        public Action? OnAnyChange { get; set; }

        public FText(TextModel model, Func<Vector2>? position = null, Func<Vector2>? size = null) : base(position, size)
        {
            _model = model;
            _renderer = new(this);
            _layout = new WrapLayout(this);

            Transform.SnapPositionToPixelGrid.SetStaticState(true, 256);

            Padding.SetStaticState(10);
        }

        // Stretching the letters would be more noticeable than an uneven size
        protected override bool SnapSizeToPixelGrid => false;

        public void SilentSetModel(TextModel model)
        {
            var lastModel = this._model;
            this._model = model;

            if (lastModel.TextParts != this._model.TextParts) Invalidate(Invalidation.All);
        }

        protected override void Update()
        {
            base.Update();
            if (_overflow == TextOverflow.Scroll && GlobalVisible) Scroller.Update(FContext.DeltaTime);
        }

        protected override void OnInvalidate(Invalidation invalidation)
        {
            base.OnInvalidate(invalidation);
            _scroller?.OnInvalidate(invalidation);
        }

        protected override void OnDispose()
        {
            base.OnDispose();
            _scroller?.Dispose();
        }

        public override void Render(SKCanvas canvas)
        {
            using var paint = GetRenderPaint();
            if (_overflow == TextOverflow.Scroll && Scroller.Draw(canvas, paint)) return;

            List<Glyph> glyphs = _layout.ProcessModel(_model, Shape.LocalBounds);
            _renderer.DrawText(canvas, _model, glyphs, Shape.SurfaceDrawRect, paint);
        }
    }
}