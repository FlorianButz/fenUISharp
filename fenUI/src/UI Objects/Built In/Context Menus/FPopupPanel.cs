using FenUISharp.Behavior;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.States;
using FenUISharp.WinFeatures;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public class FPopupPanel : FPanel, IStateListener
    {
        public bool IsShowing { get; private set; }

        
        /* Tail Specific */
        
        private SKPath? tailPath = null;
        private SKPath? tailClip = null;

        public bool HasTail { get; set; } = true;
        public float TailHeight { get; set; } = 10;
        public float TailWidth { get; set; } = 7.5f;
        public float TailCornerRadius { get; set; } = 3.5f;

        /* Popup Behavior */

        private bool ScaleAnimationFromZero { get; set; } = true;
        public int DistanceToTarget { get; set; } = 15;
        public bool DisposeOnClose { get; set; } = false;
        public bool AllowEscapeClosing { get; set; } = true;
        public bool AutoClose { get; set; } = true;
        public bool CloseOnOtherOpen { get; set; } = true;

        /* Shape and Positioning */

        public State<Vector2> GlobalTargetPoint { get; init; }
        public SKRect GlobalBounds { get; set; }

        private AnimatorComponent _inAnimation;
        private StackContentComponent? layout;

        private KeyBind closeKeybind;
        private Vector2 lastPos = new();

        [ThreadStatic]
        private static List<FPopupPanel> _activeInstances = new();

        public FPopupPanel(Func<Vector2> size, bool addLayout = true, bool hasTail = true, bool scaleAnimationFromZero = true) : base(() => new(0, 0), size)
        {
            GlobalTargetPoint = new(() => new(0, 0), this, this);

            HasTail = hasTail;
            ScaleAnimationFromZero = scaleAnimationFromZero;

            closeKeybind = new() { VKCode = 0x1B, OnKeybindExecuted = () => { if (AllowEscapeClosing) Close(); } };
            FContext.GetKeyboardInputManager()?.RegisterKeybind(closeKeybind);

            if (addLayout)
            {
                layout = new StackContentComponent(this, StackContentComponent.ContentStackType.Vertical, StackContentComponent.ContentStackBehavior.Scroll);
                layout.Pad.SetStaticState(5);
                layout.Gap.SetStaticState(15);

                layout.ContentFade = true;
                layout.FadeLength = 20;
            }

            _inAnimation = new(this, Easing.EaseOutLessElastic, Easing.EaseInCubic);
            _inAnimation.OnValueUpdate += (x) =>
                Transform.Scale.SetStaticState(Vector2.One * RMath.Remap(x, 0f, 1f, ScaleAnimationFromZero ? 0f : 0.6f, 1f));
            _inAnimation.OnComplete += () => OnCompleteAnim();

            Visible.SetStaticState(false);
            Enabled.SetStaticState(false);
            InteractiveSurface.IgnoreInteractions.SetStaticState(true);
            InteractiveSurface.IgnoreChildInteractions.SetStaticState(true);

            // Never click through to the objects below, even without a layout
            InteractiveSurface.EnableMouseActions.SetStaticState(true);

            LayoutObject layoutObject = new(this);
            layoutObject.IgnoreParentLayout.SetStaticState(true);
            CornerRadius.SetStaticState(10f);

            Composition.LocalZIndex.SetStaticState(99);
            dispatcher = FContext.GetCurrentDispatcher();

            FContext.GetCurrentWindow().Callbacks.ClientMouseAction += OnClientMouseAction;
            FContext.GetCurrentWindow().Callbacks.OnFocusLost += OnWindowFocusLost;

            Transform.LocalPosition.SetResponsiveState(() => GetPanelPosition(Transform.GlobalToLocal(GlobalTargetPoint.CachedValue), Transform.GlobalToLocal(GlobalBounds), DistanceToTarget));

            _activeInstances.Add(this);
        }

        private void OnWindowFocusLost()
        {
            if (!AutoClose) return;
            Close(); // Close this pop-up
        }

        private Dispatcher dispatcher;
        private void OnClientMouseAction(MouseInputCode code)
        {
            if (!AutoClose) return;
            dispatcher.Invoke(() =>
            {
                if (code.state != MouseInputState.Down) return;

                var mousePos = FContext.GetCurrentWindow().ClientMousePosition;
                var gb = Shape.GlobalBounds;
                bool contains = gb.Contains(new SKPoint(mousePos.x, mousePos.y));
                if (!contains)
                    Close(); // Close this pop-up
            });
        }

        /// <summary>
        /// Shows a live blur of everything behind the popup instead of the solid panel
        /// </summary>
        public Behavior.BackdropComponent UseBackdrop(Func<SKColor>? tint = null)
        {
            var material = new Materials.BackdropMaterial();
            if (tint != null) material.Tint = tint;
            RenderMaterial.Value = () => material;
            return new(this);
        }

        public void ToggleShow(Func<Vector2>? targetPoint = null)
        {
            if (IsShowing) Close();
            else Show(targetPoint);
        }

        public void Show(Func<Vector2>? targetPoint = null)
        {
            if (_inAnimation.IsRunning) return;
            if (IsShowing) return;

            // Close other running instances if the close on other open flag is true
            foreach (var instance in _activeInstances.Where(x => x.CloseOnOtherOpen))
            {
                if (instance == this || !instance.IsShowing) continue;
                instance.Close();
            }

            Enabled.SetStaticState(true);
            Visible.SetStaticState(false);

            Transform.Scale.SetStaticState(Vector2.One);

            // Recalculate the layout
            FContext.GetCurrentDispatcher().InvokeLater(() =>
            {
                if (IsDisposed) return;
                layout?.FullUpdateLayout();
                Children.ForEach(x => x.Invalidate(Invalidation.TransformDirty));

                _inAnimation.OnComplete = () =>
                {
                    // Remove the duplicate IsShowing = true
                    OnCompleteAnim();
                };
                _inAnimation.Duration = 0.75f;
                _inAnimation.Inverse = false;
                _inAnimation.Restart();
                OnStartAnim();
            }, 2L);

            // Make sure to enable the required components
            FContext.GetCurrentDispatcher().InvokeLater(() =>
            {
                if (IsDisposed) return;
                InteractiveSurface.IgnoreInteractions.SetStaticState(false);
                InteractiveSurface.IgnoreChildInteractions.SetStaticState(false);
                Visible.SetStaticState(true);
            }, 5L);
            if (targetPoint != null)
                GlobalTargetPoint.SetResponsiveState(targetPoint);

            IsShowing = true; // Set this only once, here
        }

        public void Close(Action? onComplete = null)
        {
            if (!IsShowing && !_inAnimation.IsRunning)
            {
                onComplete?.Invoke();
                return;
            }

            if (_inAnimation.IsRunning)
            {
                _inAnimation.OnComplete += () => Close(onComplete);
                _inAnimation.CompleteEarly();
                return;
            }

            IsShowing = false;
            _inAnimation.Inverse = true;
            _inAnimation.Duration = 0.175f;
            _inAnimation.OnComplete = () =>
            {
                InteractiveSurface.IgnoreInteractions.SetStaticState(true);
                InteractiveSurface.IgnoreChildInteractions.SetStaticState(true);
                FContext.GetCurrentDispatcher().InvokeLater(() =>
                {
                    Visible.SetStaticState(false);
                    Enabled.SetStaticState(false);
                }, 1L);
                onComplete?.Invoke();
                OnCompleteAnim();
                if (DisposeOnClose) FContext.GetCurrentDispatcher().Invoke(() => { if (!IsDisposed) Dispose(); });
            };
            _inAnimation.Start();
        }

        void OnCompleteAnim()
        {
            Children.ToList().ForEach(x => x.Invalidate(Invalidation.All));
        }

        void OnStartAnim()
        {
            FContext.GetCurrentDispatcher().InvokeLater(() => { if (!IsDisposed) Children.ToList().ForEach(x => x.Invalidate(Invalidation.All)); }, 1L);
            _inAnimation.OnComplete = OnCompleteAnim; // Reset

            layout?.FullUpdateLayout();
        }

        protected override void LateUpdate()
        {
            base.LateUpdate();

            // IMPORTANT: Reset (this instance of the) rect of the window to 0, 0 pos as it has to be in client coordinates
            var window = FContext.GetCurrentWindow();
            float scale = window.WindowScale * window.Shape.WindowDPIScale; // The client size is in logical units
            GlobalBounds = new SKRect(0, 0, window.Shape.ClientSize.x * scale, window.Shape.ClientSize.y * scale);

            // Calc
            GetTailSpecifics(out Vector2 basePoint, out float degrees);

            tailPath?.Dispose();
            tailPath = GetTailPath(new(basePoint.x, basePoint.y), degrees);
            tailClip?.Dispose();
            tailClip = GetTailClip(new(basePoint.x, basePoint.y), degrees);

            if (lastPos != Transform.LocalToGlobal(Transform.Position))
            {
                layout?.FullUpdateLayout();
                Children.ForEach(x => x.Invalidate(Invalidation.TransformDirty));
            }

            lastPos = Transform.LocalToGlobal(Transform.Position);
        }

        public Vector2 LocalToAnchor(Vector2 localPos)
        {
            float anchorX = (localPos.x - Shape.SurfaceDrawRect.Left) / Shape.SurfaceDrawRect.Width;
            float anchorY = (localPos.y - Shape.SurfaceDrawRect.Top) / Shape.SurfaceDrawRect.Height;
            return new Vector2(anchorX, anchorY);
        }

        void GetTailSpecifics(out Vector2 basePoint, out float degrees)
        {
            Vector2 point = Transform.GlobalToDrawLocal(GlobalTargetPoint.CachedValue);

            // Right area
            if (point.x > Shape.LocalBounds.Right)
            {
                basePoint = new(Shape.LocalBounds.Right, RMath.Clamp(point.y, Shape.LocalBounds.Top + CornerRadius.CachedValue + 5, Shape.LocalBounds.Bottom - CornerRadius.CachedValue - 5));
                degrees = -90;

                Transform.Anchor.SetStaticState(LocalToAnchor(new(basePoint.x + 50, basePoint.y)));
                return;
            }

            // Left area
            if (point.x < Shape.LocalBounds.Left)
            {
                basePoint = new(Shape.LocalBounds.Left, RMath.Clamp(point.y, Shape.LocalBounds.Top + CornerRadius.CachedValue + 5, Shape.LocalBounds.Bottom - CornerRadius.CachedValue - 5));
                degrees = 90;

                Transform.Anchor.SetStaticState(LocalToAnchor(new(basePoint.x - 50, basePoint.y)));
                return;
            }

            // Top area
            if (point.y < Shape.LocalBounds.Top)
            {
                basePoint = new(RMath.Clamp(point.x, Shape.LocalBounds.Left + CornerRadius.CachedValue + 5, Shape.LocalBounds.Right - CornerRadius.CachedValue - 5), Shape.LocalBounds.Top);
                degrees = 180;

                Transform.Anchor.SetStaticState(LocalToAnchor(new(basePoint.x, basePoint.y - 50)));
                return;
            }

            // Default and bottom
            basePoint = new(Shape.LocalBounds.MidX, Shape.LocalBounds.Bottom);
            degrees = 0;
            Transform.Anchor.SetStaticState(LocalToAnchor(new(basePoint.x, basePoint.y + 50)));
        }

        Vector2 GetPanelPosition(Vector2 point, SKRect bounds, int distanceToTarget, int pad = 15)
        {
            Vector2 ret = point;

            Vector2 offset = new(0, -Shape.SurfaceDrawRect.Height / 2 - distanceToTarget);

            // Calculate dynamic positioning to find best spot

            // Top edge
            if ((point.y - Shape.LocalBounds.Height / 2 - pad + offset.y) < bounds.Top)
            {
                offset.y = Shape.SurfaceDrawRect.Height / 2 + distanceToTarget;
            }
            // Bottom edge
            if ((point.y + Shape.LocalBounds.Height / 2 + pad) > bounds.Bottom)
            {
                offset.y = -Shape.SurfaceDrawRect.Height / 2 - distanceToTarget;
            }

            // Right edge
            if ((point.x + Shape.LocalBounds.Width / 2 + pad) > bounds.Right)
            {
                offset.x = -Shape.SurfaceDrawRect.Width / 2 - distanceToTarget;
                offset.y = 0;
            }
            // Left edge
            if ((point.x - Shape.LocalBounds.Width / 2 - pad) < bounds.Left)
            {
                offset.x = Shape.SurfaceDrawRect.Width / 2 + distanceToTarget;
                offset.y = 0;
            }

            // Apply offset of dynamic positioning
            ret += offset;

            // Make sure to clamp to safe area
            ret = Vector2.Clamp(ret,
                new(bounds.Left + pad + Shape.LocalBounds.Width / 2,
                    bounds.Top + pad + Shape.LocalBounds.Height / 2),
                new(
                    bounds.Right - pad - Shape.LocalBounds.Width / 2,
                    bounds.Bottom - pad - Shape.LocalBounds.Height / 2)
            );

            return ret;
        }

        public override void Render(SKCanvas canvas)
        {
            var paint = GetRenderPaint();

            if (HasTail && tailPath != null)
            {
                RenderMaterial.CachedValue.DrawWithMaterial(canvas, tailPath, this, paint);

                // Clip only tail area
                canvas.ClipPath(this.tailPath, SKClipOperation.Difference, true);
                canvas.ClipPath(tailClip, SKClipOperation.Difference, true);
            }

            // Draw base everywhere except tail
            base.Render(canvas);
        }

        protected internal override SKPath GetBackdropPath()
        {
            var panel = base.GetBackdropPath();
            if (!HasTail || tailPath == null) return panel;

            var combined = panel.Op(tailPath, SKPathOp.Union);
            if (combined == null) return panel;
            panel.Dispose();
            return combined;
        }

        public SKPath GetTailClip(SKPoint middlePoint, float rotationDegrees = 0f)
        {
            return GetTailPath(middlePoint, rotationDegrees, isClip: true);
        }

        public SKPath GetTailPath(SKPoint middlePoint, float rotationDegrees = 0f, bool isClip = false)
        {
            var path = new SKPath();

            // Define the three main points
            SKPoint p1 = new(middlePoint.X - TailWidth, middlePoint.Y);
            SKPoint p2 = new(middlePoint.X, middlePoint.Y + TailHeight);
            SKPoint p3 = new(middlePoint.X + TailWidth, middlePoint.Y);

            SKPoint before_p1 = new(p1.X - TailCornerRadius, p1.Y);
            SKPoint after_p1 = new(
                p1.X + TailCornerRadius * (p2.X - p1.X) / (float)Math.Sqrt(Math.Pow(p2.X - p1.X, 2) + Math.Pow(p2.Y - p1.Y, 2)),
                p1.Y + TailCornerRadius * (p2.Y - p1.Y) / (float)Math.Sqrt(Math.Pow(p2.X - p1.X, 2) + Math.Pow(p2.Y - p1.Y, 2))
            );

            float len1to2 = (float)Math.Sqrt(Math.Pow(p2.X - p1.X, 2) + Math.Pow(p2.Y - p1.Y, 2));
            float len2to3 = (float)Math.Sqrt(Math.Pow(p3.X - p2.X, 2) + Math.Pow(p3.Y - p2.Y, 2));

            SKPoint before_p2 = new(
                p2.X - TailCornerRadius * (p2.X - p1.X) / len1to2,
                p2.Y - TailCornerRadius * (p2.Y - p1.Y) / len1to2
            );
            SKPoint after_p2 = new(
                p2.X + TailCornerRadius * (p3.X - p2.X) / len2to3,
                p2.Y + TailCornerRadius * (p3.Y - p2.Y) / len2to3
            );

            SKPoint before_p3 = new(
                p3.X - TailCornerRadius * (p3.X - p2.X) / len2to3,
                p3.Y - TailCornerRadius * (p3.Y - p2.Y) / len2to3
            );
            SKPoint after_p3 = new(p3.X + TailCornerRadius, p3.Y); // going outward

            // Build the path with rounded corners using QuadTo
            path.MoveTo(before_p1);
            path.QuadTo(p1, after_p1);
            path.LineTo(before_p2);
            path.QuadTo(p2, after_p2);
            path.LineTo(before_p3);
            path.QuadTo(p3, after_p3);

            if (isClip)
            {
                path.Reset();
                path.AddRect(
                    new(Shape.SurfaceDrawRect.MidX - TailWidth - 0 - TailCornerRadius,
                    Shape.LocalBounds.Bottom,
                    Shape.SurfaceDrawRect.MidX + TailWidth + 0 + TailCornerRadius,
                    Shape.LocalBounds.Bottom + 1.5f)
                );
            }

            if (rotationDegrees != 0f)
            {
                var matrix = SKMatrix.CreateIdentity();

                matrix = SKMatrix.Concat(matrix, SKMatrix.CreateTranslation(middlePoint.X, middlePoint.Y));
                matrix = SKMatrix.Concat(matrix, SKMatrix.CreateRotationDegrees(rotationDegrees));
                matrix = SKMatrix.Concat(matrix, SKMatrix.CreateTranslation(-middlePoint.X, -middlePoint.Y));

                path.Transform(matrix);
            }

            return path;
        }

        protected override void OnDispose()
        {
            base.OnDispose();

            tailPath?.Dispose();
            tailClip?.Dispose();

            if (!FContext.IsDisposingWindow)
            {
                FContext.GetCurrentWindow().Callbacks.ClientMouseAction -= OnClientMouseAction;
                FContext.GetCurrentWindow().Callbacks.OnFocusLost -= OnWindowFocusLost;
                FContext.GetKeyboardInputManager()?.UnregisterKeybind(closeKeybind);
            }

            _activeInstances.Remove(this);
        }
    }
}