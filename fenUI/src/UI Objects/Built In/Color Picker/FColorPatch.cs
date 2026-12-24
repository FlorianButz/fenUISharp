using FenUISharp.Behavior;
using FenUISharp.Mathematics;
using FenUISharp.Objects.Buttons;
using FenUISharp.States;
using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// Shows a color and opens a <see cref="FColorPanel"/> to change it, either as a popover or detached in its own window
    /// </summary>
    public class FColorPatch : Button, IStateListener
    {
        private const float PanelPadding = 16;

        private FHsvColor _color;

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
                if (_popoverPanel != null) _popoverPanel.Color = _color;
                _shared?.Set(_color);
                _popout?.Invoke(_shared!.UpdatePanel);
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
        /// If false, the color is always opaque and the panel has no alpha controls. Has to be set before the panel is opened
        /// </summary>
        public bool SupportsAlpha
        {
            get => _supportsAlpha;
            set
            {
                _supportsAlpha = value;
                if (!value && _color.Alpha != 1) HsvColor = _color;
            }
        }
        private bool _supportsAlpha = true;

        /// <summary>
        /// Title of the detached panel, not visible but used by the system (e.g. screen readers)
        /// </summary>
        public string PanelTitle { get; set; } = "Color";

        public bool IsPickerOpen => _popover?.IsShowing == true || IsPickerDetached;
        public bool IsPickerDetached => _popout?.IsOpen == true;

        private FPopupPanel? _popover;
        private FColorPanel? _popoverPanel;

        private FPopoutWindow? _popout;
        private SharedColor? _shared;

        public FColorPatch(SKColor? initialColor = null, Func<Vector2>? position = null, Func<Vector2>? size = null) : base(position: position, size: size ?? (() => new(50, 25)))
        {
            _color = FHsvColor.FromColor(initialColor ?? new(255, 255, 255, 0));
            Padding.SetStaticState(10);

            _callbacks = FContext.GetCurrentWindow().Callbacks;
            _callbacks.OnPreUpdate += CloseIfUnusable;
        }

        private readonly FWindowCallbacks _callbacks;

        private void Apply(FHsvColor color)
        {
            _color = SupportsAlpha ? color : color with { Alpha = 1 };
            Invalidate(Invalidation.SurfaceDirty);
        }

        private void ChangeByUser(FHsvColor color)
        {
            if (IsDisposed) return;
            Apply(color);
            OnColorUpdated?.Invoke(PickedColor);
            OnUserColorUpdated?.Invoke(PickedColor);
        }

        protected override void OnInteract()
        {
            base.OnInteract();
            if (_popover?.IsShowing == true) ClosePicker();
            else OpenPicker();
        }

        /// <summary>
        /// Opens the panel as a popover. It's detached right away if the window is too small for it
        /// </summary>
        public void OpenPicker()
        {
            if (!FPopoutWindow.IsUsable(this)) return;
            if (IsPickerDetached) { _popout!.Focus(); return; }
            if (_popover != null) return;

            var size = FColorPanel.GetSize(SupportsAlpha) + 2 * PanelPadding;
            var available = FContext.GetCurrentWindow().Shape.ClientSize - 30; // The popup keeps a distance to the edges
            if (available.x < size.x || available.y < size.y) { DetachPicker(); return; }

            // Always a new one, so there's nothing hidden that has to be kept up to date
            var popover = _popover = new FPopupPanel(() => size, addLayout: false) { DisposeOnClose = true };
            popover.CornerRadius.SetStaticState(30);
            popover.UseBackdrop();
            popover.OnObjectDisposed += () =>
            {
                if (_popover != popover) return;
                _popover = null;
                _popoverPanel = null;
            };

            var panel = _popoverPanel = new FColorPanel(_color, SupportsAlpha, null, FColorPanelButton.PopOut, DetachPicker);
            panel.OnUserColorUpdated += ChangeByUser;
            panel.OnSamplingChanged += sampling => SetEscapeClosing(FContext.GetCurrentDispatcher(), sampling, x => { if (!popover.IsDisposed) popover.AllowEscapeClosing = x; });
            panel.SetParent(popover);

            // If nothing was selected, the first text field would be now and receive all keys
            SelectableComponent.SetSelected(selectableComponent);

            popover.Show(() => Transform == null ? new(0, 0) : Transform.DrawLocalToGlobal(new Vector2(Shape.LocalBounds.MidX, Shape.LocalBounds.MidY)));
        }

        /// <summary>
        /// Opens the panel in its own window, or moves it there if it's open already
        /// </summary>
        public void DetachPicker()
        {
            if (!FPopoutWindow.IsUsable(this)) return;
            if (IsPickerDetached) { _popout!.Focus(); return; }

            // Appear in the same place as the popover, or below the patch
            var window = FContext.GetCurrentWindow();
            var source = _popover?.IsShowing == true
                ? _popover.Transform.DrawLocalToGlobal(new Vector2(0, 0))
                : Transform.DrawLocalToGlobal(new Vector2(0, Shape.LocalBounds.Height + 10));
            var position = window.Shape.ClientToScreen(source);
            _popover?.Close();

            // Runs on another thread, so only copies are used in there
            var shared = _shared = new SharedColor(_color);
            bool supportsAlpha = SupportsAlpha;
            _popout = FPopoutWindow.Open(this, FColorPanel.GetSize(supportsAlpha), position, popout =>
            {
                var dispatcher = FContext.GetCurrentDispatcher();
                var panel = new FColorPanel(shared.Get(), supportsAlpha, null, FColorPanelButton.Close, popout.Close);
                shared.Panel = panel;
                panel.OnUserColorUpdated += color =>
                {
                    shared.Set(color);
                    popout.InvokeOnOwner(() => ChangeByUser(color));
                };
                panel.OnSamplingChanged += sampling => SetEscapeClosing(dispatcher, sampling, x => popout.AllowEscapeClosing = x);
                return panel;
            }, PanelTitle, PanelPadding);
        }

        public void ClosePicker()
        {
            _popover?.Close();
            _popout?.Close();
        }

        // Escape cancels the eyedropper, the same key press must not close the panel too
        private static void SetEscapeClosing(Dispatcher dispatcher, bool sampling, Action<bool> setter)
        {
            if (sampling) setter(false);
            else dispatcher.InvokeLater(() => setter(true), 0.3f);
        }

        // The window checks this on its own. Not in Update, that isn't called for disabled objects
        private void CloseIfUnusable()
        {
            if (_popover?.IsShowing == true && !FPopoutWindow.IsUsable(this)) _popover.Close();
        }

        protected override void OnDispose()
        {
            base.OnDispose();
            _callbacks.OnPreUpdate -= CloseIfUnusable;

            _popout?.Close();
            if (_popover is { IsDisposed: false }) _popover.Dispose();
        }

        public override void Render(SKCanvas canvas)
        {
            base.Render(canvas);

            // Left half without alpha, right half with it
            using var path = GetSwatchPath();
            var color = PickedColor;
            ColorDrawing.DrawColor(canvas, path, color.WithAlpha(255));
            if (color.Alpha == 255) return;

            var right = Shape.LocalBounds;
            right.Left = right.MidX;
            canvas.Save();
            canvas.ClipRect(right);
            ColorDrawing.DrawColor(canvas, path, color);
            canvas.Restore();
        }

        public override void AfterRender(SKCanvas canvas)
        {
            // The hover effect must not change the color
            using var path = GetSwatchPath();
            canvas.Save();
            canvas.ClipPath(path, SKClipOperation.Difference, true);
            base.AfterRender(canvas);
            canvas.Restore();
        }

        private SKPath GetSwatchPath()
        {
            var rect = Shape.LocalBounds;
            rect.Inflate(-5, -5);
            return SKSquircle.CreateSquircle(rect, CornerRadius.CachedValue / 2);
        }

        /// <summary>
        /// The color of a detached panel, accessed by both threads
        /// </summary>
        private sealed class SharedColor(FHsvColor color)
        {
            private FHsvColor _value = color;

            /// <summary>
            /// Only to be used on the panel's thread
            /// </summary>
            public FColorPanel? Panel { get; set; }

            public FHsvColor Get() { lock (this) return _value; }
            public void Set(FHsvColor value) { lock (this) _value = value; }
            public void UpdatePanel() { if (Panel is { IsDisposed: false }) Panel.Color = Get(); }
        }
    }
}
