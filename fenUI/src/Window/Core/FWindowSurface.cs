using FenUISharp.Mathematics;
using FenUISharp.Objects;
using SkiaSharp;

namespace FenUISharp
{
    public class FWindowSurface : IDisposable
    {
        private WeakReference<FWindow> window { get; set; }
        public FWindow Window { get => window.TryGetTarget(out var target) ? target : throw new Exception("Window not set."); }

        public Func<SKColor> ClearColor { get; set; }

        internal FenUISharp.Objects.ModelViewPane? RootViewPane { get; private set; }

        private readonly object _renderLock = new object();

        internal List<Behavior.BackdropComponent> Backdrops { get; } = new();
        private Backdrop.DesktopBackdropLayer? _desktopLayer;
        private bool _desktopLayerFailed;

        /// <summary>
        /// The layer below the window content which shows the blurred desktop. Only created if something uses it
        /// </summary>
        internal Backdrop.DesktopBackdropLayer? GetDesktopLayer()
        {
            if (_desktopLayer != null || _desktopLayerFailed) return _desktopLayer;

            _desktopLayer = Backdrop.DesktopBackdropLayer.TryCreate(Window.hWnd, out var error);
            if (_desktopLayer == null)
            {
                _desktopLayerFailed = true;
                Logging.FLogger.Warn($"Desktop backdrop unavailable, using a solid color instead: {error}");
            }
            else
            {
                _desktopLayer.SetOpacity(Window.Properties.Opacity);
                _desktopLayer.SetTransformScale(Window.Properties.TransformScale, GetTransformCenter());
            }
            return _desktopLayer;
        }

        public FWindowSurface(FWindow window)
        {
            this.window = new WeakReference<FWindow>(window);

            ClearColor = () => Window.Properties.UseSystemDarkMode ?
                (!Window.Properties._isFocused ? SKColor.Parse("#202020") : SKColor.Parse("#211f23")) :
                SKColor.Parse("#f3f3f3");
        }

        public virtual void SetupSurface()
        {
            // Create root view pane
            RootViewPane = new(null);
            RootViewPane.Layout.Alignment.Value = () => new(0.5f, 0.5f);
            RootViewPane.Layout.StretchHorizontal.Value = () => true;
            RootViewPane.Layout.StretchVertical.Value = () => true;

            // Window scale
            RootViewPane.Quality.SetResponsiveState(() =>  1f * (Window.WindowScale * Window.Shape.WindowDPIScale), int.MaxValue);
            RootViewPane.Transform.Scale.SetResponsiveState(() => 1f * (Window.WindowScale * Window.Shape.WindowDPIScale) * Vector2.One, int.MaxValue);
            RootViewPane.Transform.Anchor.SetStaticState(Vector2.Zero);

            RootViewPane.DisableWhenOutOfParentBounds = false;

            // Might have been set before the render resources existed
            if (Window.Properties.Opacity < 1) ApplyOpacity(Window.Properties.Opacity);
            if (Window.Properties.TransformScale != Vector2.One) ApplyTransformScale(Window.Properties.TransformScale);

            // Keep it centered
            Window.Callbacks.OnWindowResize += _ =>
            {
                if (Window.Properties.TransformScale != Vector2.One) ApplyTransformScale(Window.Properties.TransformScale);
            };
        }

        internal void ApplyTransformScale(Vector2 scale)
        {
            var center = GetTransformCenter();
            Window.RenderResources?.SetTransformScale(scale, center);
            _desktopLayer?.SetTransformScale(scale, center);
        }

        // In physical pixels
        private Vector2 GetTransformCenter()
            => Window.Shape.ClientSize * (Window.WindowScale * Window.Shape.WindowDPIScale) / 2;

        internal void ApplyOpacity(float opacity)
        {
            Window.RenderResources?.SetOpacity(opacity);
            _desktopLayer?.SetOpacity(opacity);
        }

        public void Dispose()
        {
            RootViewPane?.Dispose();
            RootViewPane = null!;

            _desktopLayer?.Dispose();
            _desktopLayer = null;
            _desktopLayerFailed = true;
        }

        public void Draw(SKCanvas canvas)
        {
            // if (Window.Procedure._isResizing) return;

            // Thread safety, lock render object
            lock (_renderLock)
            {
                // Saving the initial canvas state
                int notClipped = canvas.Save();

                // Calculate and get clip path
                // This also resets the redraw flags, so everything that gets invalidated while drawing is kept for the next frame
                using var clipPath = CalculateThisFramesDirtyClipPath(canvas);
                canvas.ClipPath(clipPath);

                // Clear surface and draw backdrop
                Window.ClearSurface(canvas);
                Window.DrawBackdrop(canvas);
                foreach (var backdrop in Backdrops) backdrop.PrepareFrame(canvas);

                // Trigger callback
                if (Window.RenderResources?.Surface != null)
                    Window.Callbacks.OnWindowBeforeDraw?.Invoke(Window.RenderResources.Surface);

                // Draw all ui objects
                RootViewPane?.DrawToSurface(canvas);

                // If bounds debug flag is set
                if (Window.DebugDisplayBounds)
                {
                    // Loop over all objects
                    foreach (var component in GetAllUIObjects())
                    {
                        // Check if component is being rendered this frame
                        if (component.RenderThisFrame())
                        {
                            using var debugPaint = new SKPaint() { IsStroke = true, StrokeWidth = 1f, Color = SKColors.Blue };

                            // Get global bounds
                            var bounds = component.Shape.GlobalBounds;
                            // Extend
                            bounds.Inflate(2, 2);
                            // Draw normal bounds blue
                            canvas.DrawRect(bounds, debugPaint);
                            // Draw anchor point with circle
                            canvas.DrawCircle(
                                component.Transform.LocalToGlobal(component.Transform.Anchor.CachedValue).x,
                                component.Transform.LocalToGlobal(component.Transform.Anchor.CachedValue).y,
                                2, debugPaint);

                            // Change color to yellow
                            debugPaint.Color = SKColors.Yellow;

                            // Get interactive bounds
                            var boundsInteractive = component.InteractiveSurface.GlobalSurface.CachedValue;
                            // Extend
                            boundsInteractive.Inflate(1, 1);
                            // Draw interactive bounds yellow
                            canvas.DrawRect(bounds, debugPaint);
                            // Draw alignment anchor as circle
                            canvas.DrawCircle(
                                component.Transform.LocalToGlobal(component.Layout.AlignmentAnchor.CachedValue).x,
                                component.Transform.LocalToGlobal(component.Layout.AlignmentAnchor.CachedValue).y,
                                1, debugPaint);
                        }
                    }
                }

                if (Window.DebugDisplayObjectIDs)
                {
                    // Loop over all objects
                    foreach (var component in GetAllUIObjects())
                    {
                        // Check if component is being rendered this frame
                        if (component.RenderThisFrame())
                        {
                            using var debugPaint = new SKPaint() { Color = SKColors.Magenta };

                            canvas.DrawText("ID: " + component.InstanceID,
                                new SKPoint(component.Shape.GlobalBounds.Left, component.Shape.GlobalBounds.Top),
                                SKTextAlign.Left, new SKFont(SKTypeface.Default, 10),
                                debugPaint);
                        }
                    }
                }

                // Restore canvas to initial no-clipping state
                canvas.RestoreToCount(notClipped);

                // Check for display area cache flag
                if (Window.DebugDisplayAreaCache)
                {
                    // Draw bounds area red
                    using var paint = new SKPaint() { Color = SKColors.Red.WithAlpha(1) };
                    canvas.DrawRect(SKRect.Create(0, 0, Window.Shape.Size.x, Window.Shape.Size.y), paint);
                }

                // Trigger callback
                if (Window.RenderResources?.Surface != null)
                    Window.Callbacks.OnWindowAfterDraw?.Invoke(Window.RenderResources.Surface);
            }
        }

        public bool IsNextFrameRendering()
        {
            // Don't render if resizing; Edit: Actually, better if utilizing immediate updates
            // if (Window.Procedure._isSizeMoving) return false;

            // If no root view pane exist, skip rendering
            if (RootViewPane == null) return false;

            // Check for flags, at last check if any elements require repaint
            return Window.DebugDisplayAreaCache || Window._isDirty || Window._fullRedraw || _removedAreas.Count > 0 || HasDirtyObjects(RootViewPane, true);
        }

        internal List<UIObject> GetAllUIObjects()
        {
            if (RootViewPane == null) return new List<UIObject>();

            return RootViewPane.Composition.GetZOrderedListOfEverything();
        }

        // private void RecursiveAddChildrenToList(UIObject parent, List<UIObject> list)
        // {
        //     if(!list.Contains(parent)) list.Add(parent);
        //     parent.Children.ToList().ForEach(x =>
        //     {
        //         if(!list.Contains(parent)) list.Add(x);
        //         RecursiveAddChildrenToList(x, list);
        //     });
        // }

        public SKPath GetCurrentDirtyClipPath()
        {
            // Return a copy to avoid external modifications
            return _cachedDirtyPath != null ? new SKPath(_cachedDirtyPath) : new SKPath();
        }

        private SKPath? _cachedDirtyPath;

        // Safety margin around every redrawn object, in physical pixels
        private const float DirtyPadding = 4;

        private readonly List<SKRect> _removedAreas = new();
        private readonly List<SKRect> _dirtyRects = new();
        private readonly List<UIObject> _backdropObjects = new();

        /// <summary>
        /// Makes sure that an area which isn't covered by an object anymore gets redrawn
        /// </summary>
        internal void AddDirtyArea(SKRect area) => _removedAreas.Add(area);

        private static bool IsShown(UIObject obj)
            => obj.Enabled.CachedValue
            && obj.Visible.CachedValue
            && !obj._imageEffectIsFullyTransparent
            && obj.IsInsideParent;

        private static bool HasDirtyObjects(UIObject obj, bool parentShown)
        {
            if (obj.IsDisposed) return false;

            bool shown = parentShown && IsShown(obj);

            // Either it wants to be redrawn, just appeared or just disappeared
            if (shown ? (obj.WindowRedrawThisObject || obj.DrawnBounds.IsEmpty) : !obj.DrawnBounds.IsEmpty)
                return true;

            foreach (var child in obj.Children)
                if (HasDirtyObjects(child, shown)) return true;

            return false;
        }

        private void CollectDirtyRects(UIObject obj, bool parentShown, bool forced, float spread)
        {
            if (obj.IsDisposed) return;

            bool shown = parentShown && IsShown(obj);
            forced |= obj.RedrawSubtree;
            obj.RedrawSubtree = false;

            // Layer effects like blur smear a change beyond the bounds of the object that changed
            foreach (var behavior in obj.BehaviorComponents)
            {
                float layerSpread = behavior.LayerSpread;
                if (layerSpread > 0) spread += layerSpread * obj.Transform.RecursiveDrawMatrix.MapRadius(1);
            }

            if (shown)
            {
                if (forced || obj.WindowRedrawThisObject || obj.DrawnBounds.IsEmpty)
                {
                    obj.WindowRedrawThisObject = false;

                    // Clear the area it was drawn to last time as well
                    if (!obj.DrawnBounds.IsEmpty) _dirtyRects.Add(obj.DrawnBounds);

                    var bounds = obj.Shape.GlobalBounds;
                    bounds.Inflate(DirtyPadding + spread, DirtyPadding + spread);
                    _dirtyRects.Add(bounds);
                    obj.DrawnBounds = bounds;
                }

                if (obj.DependsOnBackdrop) _backdropObjects.Add(obj);
            }
            else if (!obj.DrawnBounds.IsEmpty)
            {
                _dirtyRects.Add(obj.DrawnBounds);
                obj.DrawnBounds = SKRect.Empty;
            }

            foreach (var child in obj.Children)
                CollectDirtyRects(child, shown, forced, spread);
        }

        /// <summary>
        /// Objects showing the content behind them have to be redrawn if any of it changes. The content below
        /// has to be redrawn completely too, since the window still contains the finished last frame there
        /// </summary>
        private void AddBackdropObjects(bool everything)
        {
            bool foundAny = true;
            while (foundAny)
            {
                foundAny = false;
                for (int i = _backdropObjects.Count - 1; i >= 0; i--)
                {
                    var obj = _backdropObjects[i];
                    float reach = DirtyPadding + (obj.BackdropReach ?? 0) * obj.Transform.RecursiveDrawMatrix.MapRadius(1);

                    var area = obj.Shape.GlobalBounds;
                    area.Inflate(reach, reach);
                    if (!everything && !_dirtyRects.Any(x => x.IntersectsWith(area))) continue;

                    _backdropObjects.RemoveAt(i);
                    _dirtyRects.Add(area);
                    obj.InvalidateBackdropSurface();
                    foundAny = true; // This area might be behind another one
                }
            }
            _backdropObjects.Clear();
        }

        private SKPath CalculateThisFramesDirtyClipPath(SKCanvas canvas)
        {
            _cachedDirtyPath?.Dispose();

            bool everything = Window._isDirty || Window._fullRedraw || Window.DebugDisplayAreaCache;
            Window._isDirty = false;
            Window._fullRedraw = false;

            _dirtyRects.Clear();
            _dirtyRects.AddRange(_removedAreas);
            _removedAreas.Clear();

            if (RootViewPane != null) CollectDirtyRects(RootViewPane, true, everything, 0);
            AddBackdropObjects(everything);

            var clipPath = new SKPath();

            if (everything)
            {
                // The canvas can be bigger than the client area while resizing
                clipPath.AddRect(canvas.DeviceClipBounds);
            }
            else
            {
                float area = 0;
                var union = SKRect.Empty;
                foreach (var rect in _dirtyRects)
                {
                    area += rect.Width * rect.Height;
                    union = union.IsEmpty ? rect : SKRect.Union(union, rect);
                }

                // A single rect is a lot cheaper to clip on the GPU than a path, only use one if it saves enough
                if (_dirtyRects.Count > 16 || union.Width * union.Height <= area * 1.5f)
                    clipPath.AddRect(SKRect.Create(MathF.Floor(union.Left), MathF.Floor(union.Top), MathF.Ceiling(union.Width) + 1, MathF.Ceiling(union.Height) + 1));
                else
                    foreach (var rect in _dirtyRects) clipPath.AddRect(rect);
            }

            _cachedDirtyPath = new SKPath(clipPath);
            return clipPath;
        }

        internal bool MouseHitTest(Vector2 vector2)
        {
            var list = RootViewPane?.Composition?.GetZOrderedListOfChildren(RootViewPane);
            if (list == null) return false;
            foreach (var x in list)
            {
                if (x.IsDisposed) continue;
                if (x.InteractiveSurface.IgnoreInteractions.CachedValue) continue;
                if (x.Transform.DrawLocalToGlobal(x.Shape.LocalBounds).Contains(new SKPoint(vector2.x, vector2.y))) return true;
            }
            return false;
        }
    }
}