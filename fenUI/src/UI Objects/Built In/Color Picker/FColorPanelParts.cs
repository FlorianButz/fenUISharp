using FenUISharp.Mathematics;
using FenUISharp.Objects.Buttons;
using FenUISharp.Objects.Text;
using FenUISharp.Objects.Text.Model;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Small button with a stroked vector icon (24 x 24 view box)
    /// </summary>
    internal class FColorPanelButton : Button
    {
        public const string Copy = "M9 9 H20 V20 H9 Z M15 9 V4 H4 V15 H9";
        public const string Paste = "M8 5 H5 V21 H19 V5 H16 M8 3 H16 V7 H8 Z";
        public const string PopOut = "M13 4 H20 V11 M20 4 L11 13 M10 5 H4 V20 H19 V14";
        public const string Close = "M6 6 L18 18 M18 6 L6 18";
        public const string Minimize = "M6 12 H18";
        public const string Eyedropper = "M4 20 L5 16 L13 8 L16 11 L8 19 Z M11.5 6.5 L17.5 12.5 M14.5 9.5 L18 6";

        private readonly SKPath _icon;
        private bool _isActive;

        public bool IsActive { get => _isActive; set { _isActive = value; Invalidate(Invalidation.SurfaceDirty); } }

        public FColorPanelButton(string icon, Action onClick) : base(onClick)
        {
            _icon = SKPath.ParseSvgPathData(icon);
            CornerRadius.SetStaticState(8);
            RenderMaterial.Value = () => FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme.TransparentInteractableMaterial();
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);

            var theme = FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme;
            var bounds = Shape.LocalBounds;
            float size = MathF.Min(16, MathF.Min(bounds.Width, bounds.Height));

            canvas.Save();
            canvas.Translate(bounds.MidX - size / 2, bounds.MidY - size / 2);
            canvas.Scale(size / 24);
            using var paint = GetRenderPaint();
            paint.IsStroke = true;
            paint.StrokeWidth = 2;
            paint.StrokeCap = SKStrokeCap.Round;
            paint.StrokeJoin = SKStrokeJoin.Round;
            paint.Color = _isActive ? theme.Primary : theme.OnSurface;
            canvas.DrawPath(_icon, paint);
            canvas.Restore();
        }

        protected override void OnDispose()
        {
            base.OnDispose();
            _icon.Dispose();
        }
    }

    /// <summary>
    /// Text field for a single value of the color. Changes are applied while typing
    /// </summary>
    internal class FColorField : FTextInputField
    {
        /// <summary>
        /// Invoked while typing
        /// </summary>
        public Action<string>? OnInput { get; set; }

        /// <summary>
        /// Invoked with enter or when leaving the field, the text has to be brought back into its proper format
        /// </summary>
        public Action? OnCommit { get; set; }
        public Action<int>? OnStep { get; set; }

        public bool IsEditing { get; private set; }

        public FColorField(int maxCharacters) : base(new FText(TextModelFactory.CreateBasic("")))
        {
            PlaceholderText = "";
            MaxCharacters.SetStaticState(maxCharacters);
            CornerRadius.SetStaticState(8);
            TextPadding = (new(7, 5), new(2, 2));

            OnTextChanged += x => { IsEditing = true; OnInput?.Invoke(x); };
            OnEnter += _ => Commit();
            selectableComponent.OnSelectionLost += Commit;

            InteractiveSurface.EnableMouseScrolling.SetResponsiveState(() => OnStep != null);
            InteractiveSurface.OnMouseScroll += x => { if (x != 0) OnStep?.Invoke(MathF.Sign(x)); };
        }

        private float _lastWidth;

        protected override void Update()
        {
            base.Update();

            // The text is positioned relative to the size, which isn't known when the first value is set
            if (_lastWidth == Shape.LocalBounds.Width) return;
            _lastWidth = Shape.LocalBounds.Width;
            if (!IsEditing) Text = Text;
        }

        private void Commit()
        {
            if (!IsEditing || IsDisposed) return;
            IsEditing = false;
            OnCommit?.Invoke();
        }

        /// <summary>
        /// Shows a value, without interrupting the user while typing in this field
        /// </summary>
        public void Display(string text)
        {
            if (!IsEditing && Text != text) Text = text;
        }
    }

    /// <summary>
    /// Original color on the left, current one on the right. A click reverts to the original
    /// </summary>
    internal class FColorComparison : FPanel
    {
        private SKColor _original, _current;
        public SKColor Original { get => _original; set { _original = value; Invalidate(Invalidation.SurfaceDirty); } }
        public SKColor Current { get => _current; set { if (_current == value) return; _current = value; Invalidate(Invalidation.SurfaceDirty); } }

        public Action? OnRevert { get; set; }

        public FColorComparison() : base(cornerRadius: 8)
        {
            _drawBasePanel = false;
            Padding.SetStaticState(2);
            InteractiveSurface.EnableMouseActions.SetStaticState(true);
            InteractiveSurface.OnMouseAction += code =>
            {
                if (code.button == MouseInputButton.Left && code.state == MouseInputState.Up) OnRevert?.Invoke();
            };
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);
            var bounds = Shape.LocalBounds;
            using var shape = GetPanelPath();

            canvas.Save();
            canvas.ClipPath(shape, antialias: true);
            using (var left = new SKPath()) { left.AddRect(new(0, 0, bounds.MidX, bounds.Bottom)); ColorDrawing.DrawColor(canvas, left, _original); }
            using (var right = new SKPath()) { right.AddRect(new(bounds.MidX, 0, bounds.Right, bounds.Bottom)); ColorDrawing.DrawColor(canvas, right, _current); }
            canvas.Restore();
            ColorDrawing.DrawOutline(canvas, shape);
        }
    }

    /// <summary>
    /// The saved colors and a button to add the current one. Right click removes a color
    /// </summary>
    internal class FColorSwatches : UIObject
    {
        public const int Columns = 9;
        private const float Gap = 6;

        public Action<SKColor>? OnSelected { get; set; }
        public Action? OnAdd { get; set; }

        private readonly Dispatcher _dispatcher = FContext.GetCurrentDispatcher();
        private int _hovered = -1;

        public FColorSwatches()
        {
            Padding.SetStaticState(4);
            InteractiveSurface.EnableMouseActions.SetStaticState(true);
            InteractiveSurface.ExtendInteractionRadius.SetStaticState(0);
            InteractiveSurface.OnMouseMove += p => SetHovered(InteractiveSurface.IsMouseHovering ? GetIndex(Transform.GlobalToDrawLocal(p)) : -1);
            InteractiveSurface.OnMouseExit += () => SetHovered(-1);
            InteractiveSurface.OnMouseAction += code =>
            {
                if (code.state == MouseInputState.Up) Click(GetIndex(Transform.GlobalToDrawLocal(FContext.GetCurrentWindow().ClientMousePosition)), code.button);
            };
            FSavedColors.Changed += OnColorsChanged;
        }

        internal void Click(int index, MouseInputButton button)
        {
            var colors = FSavedColors.Colors;
            if (index < 0 || index > colors.Count) return;

            if (button == MouseInputButton.Left)
            {
                if (index == colors.Count) OnAdd?.Invoke();
                else OnSelected?.Invoke(colors[index]);
            }
            else if (button == MouseInputButton.Right && index < colors.Count) FSavedColors.Remove(colors[index]);
        }

        private void OnColorsChanged() => _dispatcher.Invoke(() => { if (!IsDisposed) Invalidate(Invalidation.SurfaceDirty); });

        private void SetHovered(int index)
        {
            if (_hovered == index) return;
            _hovered = index;
            Invalidate(Invalidation.SurfaceDirty);
        }

        private float CellSize => (Shape.LocalBounds.Width - Gap * (Columns - 1)) / Columns;

        private int GetIndex(Vector2 local)
        {
            float cell = CellSize + Gap;
            int column = (int)MathF.Floor((local.x + Gap / 2) / cell), row = (int)MathF.Floor((local.y + Gap / 2) / cell);
            return column < 0 || column >= Columns || row < 0 ? -1 : row * Columns + column;
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);
            var theme = FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme;
            var colors = FSavedColors.Colors;
            float size = CellSize;

            for (int i = 0; i <= colors.Count; i++)
            {
                var rect = SKRect.Create(i % Columns * (size + Gap), i / Columns * (size + Gap), size, size);
                if (i == _hovered) rect.Inflate(1.5f, 1.5f);
                using var path = SKSquircle.CreateSquircle(rect, 6);

                if (i < colors.Count)
                {
                    ColorDrawing.DrawColor(canvas, path, colors[i]);
                    ColorDrawing.DrawOutline(canvas, path);
                    continue;
                }

                using var paint = GetRenderPaint();
                paint.Color = theme.OnSurface.WithAlpha(25);
                canvas.DrawPath(path, paint);
                paint.Color = theme.OnSurface;
                paint.IsStroke = true;
                paint.StrokeWidth = 1.5f;
                paint.StrokeCap = SKStrokeCap.Round;
                canvas.DrawLine(rect.MidX - 4, rect.MidY, rect.MidX + 4, rect.MidY, paint);
                canvas.DrawLine(rect.MidX, rect.MidY - 4, rect.MidX, rect.MidY + 4, paint);
            }
        }

        protected override void OnDispose()
        {
            base.OnDispose();
            FSavedColors.Changed -= OnColorsChanged;
        }
    }
}
