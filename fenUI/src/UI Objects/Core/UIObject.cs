using FenUISharp.Behavior;
using FenUISharp.Behavior.Layout;
using FenUISharp.Behavior.RuntimeEffects;
using FenUISharp.Logging;
using FenUISharp.Materials;
using FenUISharp.Mathematics;
using FenUISharp.RuntimeEffects;
using FenUISharp.States;
using FenUISharp.Themes;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public abstract class UIObject : IDisposable, IStateListener
    {
        public uint InstanceID { get; init; }
        
        // Globally static across all windows
        private static uint _lastInstanceID = 0;

        public Transform Transform { get; private set; }
        public Layout Layout { get; private set; }
        public Shape Shape { get; private set; }
        public Compositor Composition { get; private set; }
        public InteractiveSurface InteractiveSurface { get; private set; }
        public ImageEffects ImageEffects { get; private set; }
        public PostProcessChain PostProcessChain { get; private set; }

        public State<Material> RenderMaterial { get; private set; }

        internal List<BehaviorComponent> BehaviorComponents { get; private set; }

        internal List<BackdropComponent> Backdrops { get; } = new(0);

        /// <summary>
        /// If the content behind this object is part of what it looks like
        /// </summary>
        internal bool DependsOnBackdrop
        {
            get
            {
                if (BackdropReach != null) return true;
                foreach (var backdrop in Backdrops)
                    if (backdrop.ReadsWindow) return true;
                return false;
            }
        }

        internal bool HasBackdropDescendants()
        {
            foreach (var child in Children)
                if (child.DependsOnBackdrop || child.HasBackdropDescendants()) return true;
            return false;
        }

        /// <summary>
        /// If children are cut off at the bounds of this object
        /// </summary>
        internal virtual bool ClipsChildren
        {
            get
            {
                foreach (var behavior in BehaviorComponents)
                    if (behavior is StackContentComponent { ContentClip: true, Enabled: true }) return true;
                return false;
            }
        }

        public UIObject? Parent { get; private set; }
        public List<UIObject> Children { get; private set; }

        public State<bool> Enabled { get; init; }
        public State<bool> Visible { get; init; }
        public State<bool> LocalVisible { get; init; }

        public bool IsParentRoot { get => Parent == FContext.GetRootViewPane(); }

        /// <summary>
        /// This is highly recommended and disabling it can lead to very poor performance
        /// </summary>
        public bool DisableWhenOutOfParentBounds { get; set; } = true;

        public bool GlobalEnabled { get => Enabled.CachedValue && (Parent?.GlobalEnabled ?? true); }
        public bool GlobalVisible { get => 
            Visible.CachedValue 
            && (Parent?.GlobalVisible ?? true) 
            && (DisableWhenOutOfParentBounds ? _insideParent : true) 
            && !_imageEffectIsFullyTransparent; }

        internal bool _imageEffectIsFullyTransparent;

        private bool _wasBeginCalled = false;

        public bool IsDisposed { get; private set; }

        [Flags]
        public enum Invalidation
        {
            Clean = 0,
            ChildDirty = 1 << 0,
            TransformDirty = 1 << 1,
            SurfaceDirty = 1 << 2,
            LayoutDirty = 1 << 3,
            All = ChildDirty | TransformDirty | SurfaceDirty | LayoutDirty
        }

        public Invalidation InvalidationState { get; private set; } // TODO: Fix in the future that state will not represent a child update when it was added as parent after constructor
        public bool WindowRedrawThisObject { get; internal set; }
        public bool LayoutChangedThisFrame { get; internal set; }

        /// <summary>
        /// Set if all children have to be redrawn together with this object
        /// </summary>
        internal bool RedrawSubtree { get; set; }

        /// <summary>
        /// The window area this object covered when it was drawn the last time. Empty if it currently isn't on screen
        /// </summary>
        internal SKRect DrawnBounds { get; set; }

        /// <summary>
        /// Not null if this object shows the window content behind it (blur, glass). The value is the distance
        /// around the object (in local units) from which pixels are sampled
        /// </summary>
        internal float? BackdropReach { get; private set; }

        /// <summary>
        /// Marks this object as depending on the content behind it. It is redrawn whenever something
        /// behind it changes, and only then. Call this from a material instead of invalidating on every draw
        /// </summary>
        /// <param name="reach">Distance around the object from which pixels are sampled</param>
        public void SetBackdropDependency(float? reach) => BackdropReach = reach;
        public bool LockInvalidation { get; set; }
        public bool SurfaceBlitFallback { get; set; } = true;

        /// <summary>
        /// Will lock the invalidation of this object and all children
        /// </summary>
        public bool LockInvalidationAll { get; set; } = false;
        public bool GlobalLockInvalidation { get => LockInvalidationAll || (Parent?.GlobalLockInvalidation ?? false); }

        public bool GlobalSurfaceBlitFallback { get => SurfaceBlitFallback && (Parent?.GlobalSurfaceBlitFallback ?? true); }

        public State<float> Quality { get; init; }
        public State<int> Padding { get; init; }

        public float GlobalQuality { get => Quality.CachedValue * (Parent?.GlobalQuality ?? 1f); }

        public CachedSurface ObjectSurface { get; protected set; }

        public Action? OnObjectDisposed { get; set; }

        private ThemeManager _themeManager;

        public UIObject(Func<Vector2>? position = null, Func<Vector2>? size = null)
        {
            if (!FContext.IsValidContext()) throw new Exception("Invalid FenUISharp window context.");
            Interlocked.Increment(ref FResourceCounter.uiObjectCount);
            _themeManager = FContext.GetCurrentWindow().WindowThemeManager;
            _themeManager.ThemeChanged += OnThemeChanged;

            InstanceID = Interlocked.Increment(ref _lastInstanceID) - 1; // Windows run on their own threads

            RenderMaterial = new(FContext.GetCurrentWindow().WindowThemeManager.CurrentTheme.DefaultMaterial, this, this);

            Enabled = new(() => true, this, this);
            Visible = new(() => true, this, this);
            LocalVisible = new(() => true, this, this);

            Transform = new(this);
            Layout = new(this);
            Shape = new(this);
            Composition = new(this);
            InteractiveSurface = new(this, FContext.GetCurrentDispatcher(), () => Transform.DrawLocalToGlobal(Shape.LocalBounds));
            PostProcessChain = new(this);

            Quality = new(() => 1f, this, (x) => Invalidate(Invalidation.SurfaceDirty));
            Quality.SetResolver(StateResolverTemplates.MultiplyFloatResolver);

            Padding = new(() => 2, this, (x) => Invalidate(Invalidation.SurfaceDirty)); // Default to use 2 padding. Helps to reduce sharp edges on lower quality settings
            Padding.SetResolver(StateResolverTemplates.BiggestIntResolver);

            Transform.LocalPosition.Value = position ?? (() => Vector2.Zero);
            Transform.Size.Value = size ?? (() => new(100, 100));

            ObjectSurface = new(RenderToSurface);

            // Default to using window view pane as parent
            SetParent(FContext.GetRootViewPane());

            BehaviorComponents = new();
            Children = new();

            ImageEffects = new(this);

            // Make sure to initially invalidate
            Invalidate(Invalidation.All);
        }

        // The scale the surface is rendered with, additional to the quality
        private Vector2 _rasterScale = Vector2.One;

        /// <summary>
        /// Stretches the surface by less than a pixel if necessary, so the right and bottom edges of a panel are as sharp as the others
        /// </summary>
        protected virtual bool SnapSizeToPixelGrid => Transform.SnapPositionToPixelGrid.CachedValue;

        private void InvalidateObjectSurface()
            => ObjectSurface.InvalidateSurface(Shape.LocalBounds, GlobalQuality * _rasterScale, Padding.CachedValue, SnapSizeToPixelGrid);

        /// <summary>
        /// Objects that rest at a different scale (e.g. hovered buttons) are rendered again in that size, instead of showing
        /// a scaled image of the original. Animations keep the image, unless it gets a lot larger. Returns true if it changed
        /// </summary>
        private bool UpdateRasterScale()
        {
            if (Transform is { IsResting: false, IsMoving: false }) return false;

            var scale = Transform.GetContentScale();
            if (Transform.IsMoving)
            {
                if (scale.x < _rasterScale.x * 1.2f && scale.y < _rasterScale.y * 1.2f) return false;
                scale = new(MathF.Max(1, scale.x), MathF.Max(1, scale.y));
            }

            // Way larger than the window otherwise
            float maxScale = 4096 / MathF.Max(1, MathF.Max(Shape.LocalBounds.Width, Shape.LocalBounds.Height) * GlobalQuality);
            scale = new(RMath.Clamp(scale.x, 0.1f, MathF.Max(1, maxScale)), RMath.Clamp(scale.y, 0.1f, MathF.Max(1, maxScale)));

            if (MathF.Abs(scale.x - _rasterScale.x) < 0.0005f && MathF.Abs(scale.y - _rasterScale.y) < 0.0005f) return false;
            _rasterScale = scale;
            return true;
        }

        private bool _insideParent = true;
        internal bool IsInsideParent => !DisableWhenOutOfParentBounds || _insideParent;

        /// <summary>
        /// The rendered surface contains an outdated copy of the content behind this object
        /// </summary>
        internal void InvalidateBackdropSurface()
        {
            // Backdrop components draw directly to the window, only materials keep a copy
            if (BackdropReach != null)
                InvalidateObjectSurface();
        }

        public void CheckIfInsideParent()
        {
            if (IsDisposed) return;
            
            // Assume shapes have not been initialized anyway
            if (!_wasBeginCalled || !DisableWhenOutOfParentBounds)
                _insideParent = true;

            bool returnValue = RMath.IsRectPartiallyInside(Parent?.Shape.GlobalBounds ?? FContext.GetCurrentWindow().Shape.Bounds, Shape.GlobalBounds);
            _insideParent = returnValue;
        }

        public List<T> TryGetComponents<T>() where T : BehaviorComponent
            => BehaviorComponents.OfType<T>().ToList();

        protected virtual void OnThemeChanged()
        {
            if (IsDisposed) return;
            
            // On theme changed
            // RenderMaterial.ReevaluateValue(true);
            Invalidate(Invalidation.SurfaceDirty);
        }

        public void RecursiveInvalidate(Invalidation invalidation)
        {
            if (IsDisposed) return;
            
            Invalidate(invalidation);
            Children.ToList().ForEach(x => x.RecursiveInvalidate(invalidation));
        }

        public void Invalidate(Invalidation invalidation)
        {
            if (IsDisposed) return;
            if (LockInvalidation || LockInvalidationAll || GlobalLockInvalidation) return;
            
            if (invalidation == Invalidation.LayoutDirty)
            {
                // Shallow layout recalculation. Might have to change it to full recursive layout recalc in the future
                if (Parent != null)
                    Parent.InvalidationState |= Invalidation.LayoutDirty;
                Composition.GetZOrderedListOfChildren(this).ForEach(x => x.InvalidationState |= Invalidation.LayoutDirty);

                // Update layout components:
                List<LayoutComponent> layoutComponents = new List<LayoutComponent>();
                layoutComponents = SearchForLayoutComponentsRecursive(Parent ?? this);
                layoutComponents.Reverse();
                layoutComponents.ForEach(x => x.FullUpdateLayout());
            }

            InvalidationState |= invalidation;
            Parent?.Invalidate(Invalidation.ChildDirty);

            if (InvalidationState != Invalidation.Clean && InvalidationState != Invalidation.ChildDirty) WindowRedrawThisObject = true;

            OnInvalidate(invalidation);
        }

        private List<LayoutComponent> SearchForLayoutComponentsRecursive(UIObject obj)
        {
            List<LayoutComponent> returnList = new();

            obj.BehaviorComponents.ForEach((x) => { if (x is LayoutComponent) returnList.Add((LayoutComponent)x); });
            obj.Children.ForEach((x) => x.SearchForLayoutComponentsRecursive(x).ForEach((y) =>
            {
                if (!returnList.Contains((LayoutComponent)y)) returnList.Add((LayoutComponent)y);
            }));

            return returnList;
        }

        protected virtual void OnInvalidate(Invalidation invalidation)
        {
            // On invalidation
        }

        public void ClearInvalidation(Invalidation invalidation = Invalidation.All)
        {
            InvalidationState &= ~invalidation; // I hope this works, maybe I'm stupid who knows
        }

        public void SetParent(UIObject? parent)
        {
            if (IsDisposed) return;
            
            if (Parent != null)
            {
                Parent.Children.Remove(this);
                Parent.Invalidate(Invalidation.All);
                ReportRemovedArea();
            } 

            // Make sure to automatically parent to the root view pane if parent is cleared. A UIObject should NEVER not have a parent (except the root)
            if (parent == null)
            {
                FContext.GetRootViewPane()?.Children.Add(this);
                Parent = FContext.GetRootViewPane();
            }
            else
            {
                Parent = parent;
                parent.Children.Add(this);
            }

            // Invalidate z-order cache and per-Compositor children caches when structure changes
            Compositor.InvalidateChildrenCaches();
        }

        void RemoveFromParent()
        {
            if (Parent != null)
            {
                ReportRemovedArea();
                Parent.Invalidate(Invalidation.All);
                Parent.Children.Remove(this);
                Compositor.InvalidateChildrenCaches();
            }
            Parent = null;
        }

        // The object can overlap its parent's bounds, so redrawing the parent alone would leave parts of it behind
        private void ReportRemovedArea()
        {
            if (DrawnBounds.IsEmpty) return;
            if (FContext.IsValidContext())
                FContext.GetCurrentWindow().Surface?.AddDirtyArea(DrawnBounds);
            DrawnBounds = SKRect.Empty;
        }

        protected SKPaint GetRenderPaint()
        {
            return new()
            {
                IsAntialias = true,
                Color = SKColors.White
            };
        }

        protected SKPaint GetDrawPaint()
        {
            return new()
            {
                IsAntialias = true,
                Color = SKColors.White
            };
        }

        public virtual void Begin()
        {
            // Triggered once on the first frame update call of being instantiated
        }

        public virtual void LateBegin()
        {
            // Same as begin, however runs after first update
        }

        public void OnReverseUpdate()
        {
            if (IsDisposed) return;

            if (InvalidationState.HasFlag(Invalidation.TransformDirty) || InvalidationState.HasFlag(Invalidation.LayoutDirty) || InvalidationState.HasFlag(Invalidation.SurfaceDirty))
            {
                Shape.UpdateShape();
            }

            ReverseUpdate();
        }

        protected virtual void ReverseUpdate()
        {
            // Reverse update behavior
        }

        public void OnLateReverseUpdate()
        {
            if (IsDisposed) return;

            if (lateLayoutUpdate || lateTransformUpdate)
            {
                Shape.UpdateShape();
            }

            ReverseUpdate();
        }

        protected virtual void LateReverseUpdate()
        {
            // Late reverse update behavior
        }

        private bool lateLayoutUpdate = false;
        private bool lateTransformUpdate = false;

        public void OnUpdate()
        {
            if (IsDisposed) return;

            CheckIfInsideParent();
            CheckIfSurfaceCanBeDisposed();

            if (!Enabled.CachedValue && _wasBeginCalled) return;

            DispatchBehaviorEvent(BehaviorEventType.BeforeUpdate);

            if (!_wasBeginCalled)
            {
                DispatchBehaviorEvent(BehaviorEventType.BeforeBegin);
                Begin();
                DispatchBehaviorEvent(BehaviorEventType.AfterBegin);

                _wasBeginCalled = true;
            }

            // Try to run update before evaluating shape and layout. maybe that fixes some issues
            if (GlobalEnabled)
            {
                // Run own update behavior before children
                Update();
            }

            // Aligns the object to the pixels again after it moved
            bool wasMoving = Transform.IsMoving;
            if (Transform.UpdateRest() && (wasMoving || Transform.GetContentScale() != _rasterScale))
                Invalidate(Invalidation.TransformDirty);

            // Check for transform/layout/surface rebuild
            if (InvalidationState.HasFlag(Invalidation.TransformDirty) || InvalidationState.HasFlag(Invalidation.LayoutDirty) || InvalidationState.HasFlag(Invalidation.SurfaceDirty))
            {
                lateLayoutUpdate = true;

                // The invalidation might have happened after the last update but before the last frame, which already
                // used up the flag without showing the change
                WindowRedrawThisObject = true;

                // Make sure to only use the snapshot route if necessary
                ObjectSurface.UseSnapshotBlit = !GlobalSurfaceBlitFallback;

                // The shape uses a new size right away, so the position has to fit it in the same frame
                if (InvalidationState.HasFlag(Invalidation.TransformDirty) ||
                    InvalidationState.HasFlag(Invalidation.LayoutDirty) || Transform.HasNewSize())
                {
                    lateTransformUpdate = true;
                    ClearInvalidation(Invalidation.TransformDirty);
                    ClearInvalidation(Invalidation.LayoutDirty);
                    DispatchBehaviorEvent(BehaviorEventType.BeforeLayout);

                    DispatchBehaviorEvent(BehaviorEventType.BeforeTransform);
                    Transform.UpdateTransform();
                    Children.ForEach(x => x.Invalidate(Invalidation.TransformDirty));
                    DispatchBehaviorEvent(BehaviorEventType.AfterTransform);

                    DispatchBehaviorEvent(BehaviorEventType.AfterLayout);
                }

                Shape.UpdateShape();

                bool rasterScaleChanged = UpdateRasterScale();
                if (rasterScaleChanged || InvalidationState.HasFlag(Invalidation.SurfaceDirty))
                {
                    ClearInvalidation(Invalidation.SurfaceDirty);
                    InvalidateObjectSurface(); // Make sure to use LocalBounds since those don't include padding
                }
            }

            if (!GlobalEnabled) return;

            // Recursively update all objects
            Composition.GetZOrderedListOfChildren(this).ForEach(x => x.OnUpdate());

            // Check for child surface rebuild; Important: this should only execute after the recursive children update. Otherwise issues will occur for obvious reasons
            if (InvalidationState.HasFlag(Invalidation.ChildDirty))
            {
                ClearInvalidation(Invalidation.ChildDirty);
                // _childSurface.InvalidateSurface(Shape.LocalBounds, Quality.CachedValue, Padding.CachedValue); // Make sure to use LocalBounds since those don't include padding
            }

            DispatchBehaviorEvent(BehaviorEventType.AfterUpdate);
        }

        protected virtual void Update()
        {
            // Update behavior
        }

        public void OnLateUpdate()
        {
            if (IsDisposed) return;
            
            DispatchBehaviorEvent(BehaviorEventType.BeforeLateUpdate);

            if (!_wasBeginCalled)
            {
                DispatchBehaviorEvent(BehaviorEventType.BeforeLateBegin);
                LateBegin();
                DispatchBehaviorEvent(BehaviorEventType.AfterLateBegin);

                _wasBeginCalled = true;
            }

            // Check for transform/layout/surface rebuild
            if (lateTransformUpdate || lateLayoutUpdate)
            {
                lateLayoutUpdate = false;

                if (lateTransformUpdate || Transform.HasNewSize())
                {
                    lateTransformUpdate = false;
                    WindowRedrawThisObject = true;

                    ClearInvalidation(Invalidation.TransformDirty);
                    DispatchBehaviorEvent(BehaviorEventType.BeforeLayout);

                    DispatchBehaviorEvent(BehaviorEventType.BeforeTransform);
                    Transform.UpdateTransform();
                    Children.ForEach(x => x.Invalidate(Invalidation.TransformDirty));
                    DispatchBehaviorEvent(BehaviorEventType.AfterTransform);

                    DispatchBehaviorEvent(BehaviorEventType.AfterLayout);
                }
            }

            // Run own late update behavior before children
            LateUpdate();

            // Recursively late update all objects
            Composition.GetZOrderedListOfChildren(this).ForEach(x => x.OnLateUpdate());

            DispatchBehaviorEvent(BehaviorEventType.AfterLateUpdate);
        }

        protected virtual void LateUpdate()
        {
            // Late update behavior
        }

        public void OnEarlyUpdate()
        {
            if (IsDisposed) return;
            
            DispatchBehaviorEvent(BehaviorEventType.BeforeEarlyUpdate);

            // Run own early update behavior before children
            EarlyUpdate();

            // Recursively early update all objects
            Composition.GetZOrderedListOfChildren(this).ForEach(x => x.OnEarlyUpdate());

            DispatchBehaviorEvent(BehaviorEventType.AfterEarlyUpdate);
        }

        protected virtual void EarlyUpdate()
        {
            // Update behavior
        }

        public void RenderToSurface(SKCanvas? canvas)
        {
            if (IsDisposed) return;
            if (canvas == null) return;

            // Cap frame time
            if (FContext.GetCurrentWindow().Loop.CapFrameTime && FContext.CurrentFrameTimeMillis > FContext.GetCurrentWindow().Loop.MaxFrameTime)
            {
                FContext.GetCurrentDispatcher().Invoke(() => Invalidate(Invalidation.SurfaceDirty));
                return;
            }

            DispatchBehaviorEvent(BehaviorEventType.BeforeRender, canvas);

            Render(canvas);
            AfterRender(canvas);

            DispatchBehaviorEvent(BehaviorEventType.AfterRender, canvas);

            // Debug bounds
            if (FContext.GetCurrentWindow().DebugDisplayBounds)
            {
                using var debugPaint = new SKPaint() { IsStroke = true, StrokeWidth = 2, Color = SKColors.Green };
                canvas?.DrawRect(Shape.LocalBounds, debugPaint);
            }
        }

        public virtual void Render(SKCanvas canvas)
        {
            // The actual rendering is done here. It is cached, therefor does not get called every render tick
        }

        public virtual void AfterRender(SKCanvas canvas)
        {
            // Second render pass after the inital is done
        }

        public virtual void DrawChildren(SKCanvas? canvas)
        {
            if (IsDisposed || !HasVisibleChildren() || canvas == null) return;
            
            var resources = FContext.GetCurrentWindow().RenderResources;
            int layerCount = resources?.BackdropLayerCount ?? 0;

            object layoutInstruction = (TargetCanvas: canvas, RenderChildren: true);
            DispatchBehaviorEvent(BehaviorEventType.BeforeDrawChildren, out layoutInstruction, layoutInstruction);
            
            var choice = ((SKCanvas TargetCanvas, bool RenderChildren))layoutInstruction;

            // A behavior opened a layer for the children
            if (resources != null && resources.BackdropLayerCount > layerCount)
                choice.TargetCanvas = resources.BackdropLayerCanvas!;

            if (choice.RenderChildren)
            {
                Composition.GetZOrderedListOfChildren(this).ForEach(x =>
                {
                    object layoutInstructionIndividual = (TargetCanvas: canvas, child: x, RenderChild: true);
                    DispatchBehaviorEvent(BehaviorEventType.BeforeDrawChild, out layoutInstructionIndividual, layoutInstructionIndividual);

                    var choiceIndividual = ((SKCanvas TargetCanvas, UIObject Child, bool RenderChild))layoutInstructionIndividual;

                    if (choiceIndividual.RenderChild)
                        choiceIndividual.Child.DrawToSurface(choice.TargetCanvas);
                });
            }

            DispatchBehaviorEvent(BehaviorEventType.AfterDrawChildren, choice.TargetCanvas);
        }

        public SKRect GetBoundsWithChildren()
        {
            float left = 0f, top = 0f, right = 0f, bottom = 0f;            

            var addBounds = (SKRect bounds) => {
                if (left > bounds.Left)
                    left = bounds.Left;
                if (top > bounds.Top)
                    top = bounds.Top;
                if (right < bounds.Right)
                    right = bounds.Right;
                if (bottom < bounds.Bottom)
                    bottom = bounds.Bottom;
            };

            addBounds(Shape.SurfaceDrawRect);
            Children.Where(x => x.GlobalEnabled && x.GlobalVisible).ToList().ForEach(x => {
                addBounds(Shape.SurfaceDrawRect);
            });

            return new SKRect(left, top, right, bottom);
        }

        public bool HasVisibleChildren() 
        {
            foreach (var child in Children)
                if (child.GlobalVisible && child.GlobalEnabled) return true;
            return false;
        }

        public bool RenderThisFrame()
        {
            if (IsDisposed) return false;
            if (!GlobalEnabled) return false;
            if (!GlobalVisible) return false;
            if (!RMath.IsRectPartiallyInside(Parent?.Shape.GlobalBounds ?? FContext.GetCurrentWindow().Shape.Bounds, Shape.GlobalBounds) && DisableWhenOutOfParentBounds) return false;
            return true;
        }

        public virtual void DrawToSurface(SKCanvas? canvas)
        {
            if (IsDisposed) return;
            
            if (!RenderThisFrame()) return;
            if (canvas == null) return;

            // Has to run before the image effects open a layer, there is nothing behind the object inside of it
            if (LocalVisible.CachedValue)
                foreach (var backdrop in Backdrops) backdrop.Draw(canvas);

            int? save = canvas?.Save();
            var target = canvas;
            var resources = FContext.GetCurrentWindow().RenderResources;
            int layerCount = resources?.BackdropLayerCount ?? 0;

            DispatchBehaviorEvent(BehaviorEventType.BeforeSurfaceDraw, canvas);

            // The image effects opened a layer for this object
            if (resources != null && resources.BackdropLayerCount > layerCount)
                canvas = resources.BackdropLayerCanvas;

            canvas?.Concat(Transform.DrawMatrix);

            if (LocalVisible.CachedValue && canvas != null)
            {                
                using var paint = GetDrawPaint();
                ObjectSurface.DrawFullChainToTarget(canvas, Shape.SurfaceDrawRect, paint, PostProcessChain, Transform.IsMoving);
            }

            // Children draw pass
            DrawChildren(canvas);

            // Debug bounds
            if (FContext.GetCurrentWindow().DebugDisplayBounds)
            {
                using var debugPaint = new SKPaint() { IsStroke = true, StrokeWidth = 2, Color = SKColors.Red };
                canvas?.DrawRect(Shape.SurfaceDrawRect, debugPaint);
            }

            DispatchBehaviorEvent(BehaviorEventType.AfterSurfaceDraw, target);
            if (save != null) target?.RestoreToCount(save.Value);
        }

        private BehaviorComponent[]? _behaviorSnapshot;

        internal void AddBehaviorComponent(BehaviorComponent component)
        {
            BehaviorComponents.Add(component);
            _behaviorSnapshot = null;
        }

        internal void RemoveBehaviorComponent(BehaviorComponent component)
        {
            BehaviorComponents.Remove(component);
            _behaviorSnapshot = null;
        }

        internal void DispatchBehaviorEvent(BehaviorEventType type, object? data = null)
        {
            DispatchBehaviorEvent(type, out _, data);
        }

        internal void DispatchBehaviorEvent(BehaviorEventType type, out object outData, object? data = null)
        {
            outData = data;
            if (IsDisposed) return;
            
            // Events are dispatched many times per object and tick, so only copy the list if it changed
            foreach (var behavior in _behaviorSnapshot ??= BehaviorComponents.ToArray())
            {
                if (behavior.Enabled)
                {
                    behavior.HandleEvent(type, out data, data);
                }
            }
        }

        internal void OnEndFrame()
        {
            Children?.ForEach(x => x.OnEndFrame());
            LayoutChangedThisFrame = false;
            // WindowRedrawThisObject is reset by the window surface once the object's area is part of a frame
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                FLogger.Warn($"{GetType().FullName} has already been disposed.");
                return;
            }

            try
            {
                if (_themeManager != null)
                    _themeManager.ThemeChanged -= OnThemeChanged;
                _themeManager = null;

                SafeDispose("OnObjectDisposed", () => OnObjectDisposed?.Invoke());
                OnObjectDisposed = null;

                foreach (var child in Children.ToList())
                    SafeDispose($"child {child}", () => { if (!child.IsDisposed) child.Dispose(); });
                Children.Clear();

                foreach (var behavior in BehaviorComponents.ToList())
                    SafeDispose(behavior.GetType().Name, behavior.Dispose);
                BehaviorComponents.Clear();
                _behaviorSnapshot = null;

                SafeDispose(nameof(Transform), () => Transform?.Dispose());
                Transform = null;
                SafeDispose(nameof(Layout), () => Layout?.Dispose());
                Layout = null;
                SafeDispose(nameof(InteractiveSurface), () => InteractiveSurface?.Dispose());
                InteractiveSurface = null;
                SafeDispose(nameof(Composition), () => Composition?.Dispose());
                Composition = null;
                SafeDispose(nameof(ImageEffects), () => ImageEffects?.Dispose());
                ImageEffects = null;
                SafeDispose(nameof(PostProcessChain), () => PostProcessChain?.Dispose());
                PostProcessChain = null;
            }
            catch (Exception e)
            {
                FLogger.Error($"Exception while disposing {this}: {e}");
            }
            finally
            {
                RemoveFromParent();

                ObjectSurface?.Dispose();
                ObjectSurface = null;

                Interlocked.Decrement(ref FResourceCounter.uiObjectCount);
                IsDisposed = true;
                OnDispose();
            }

        }

        protected virtual void OnDispose() { }

        private void SafeDispose(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { FLogger.Error($"Failed to dispose {what} of {this}: {e.Message}"); }
        }

        void CheckIfSurfaceCanBeDisposed()
        {
            if (IsDisposed) return;

            bool isVisible = GlobalEnabled && GlobalVisible;

            if (!isVisible)
            {
                if (!_surfaceWasDisposed)
                {
                    _surfaceWasDisposed = true;
                    ObjectSurface.DisposeSurface();
                }
            }
            else if (_surfaceWasDisposed)
            {
                _surfaceWasDisposed = false;
                Invalidate(Invalidation.SurfaceDirty);
            }
        }

        private bool _surfaceWasDisposed = false;

        public virtual void OnInternalStateChanged<T>(T value)
        {
            if (IsDisposed) return;

            Invalidate(Invalidation.SurfaceDirty | Invalidation.LayoutDirty);
        }

        public override string ToString()
        {
            return $"[{InstanceID}] {GetType().FullName}";
        }
    }
}