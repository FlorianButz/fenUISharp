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

        public bool GlobalEnabled { get => Enabled.CachedValue && (Parent?.Enabled.CachedValue ?? true); }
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
            FResourceCounter.uiObjectCount++;
            _themeManager = FContext.GetCurrentWindow().WindowThemeManager;
            _themeManager.ThemeChanged += OnThemeChanged;

            InstanceID = _lastInstanceID++;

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

        private bool _insideParent = true;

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
            Compositor._zOrderCacheValid = false;
            Compositor.InvalidateChildrenCaches();
        }

        void RemoveFromParent()
        {
            if (Parent != null)
            {
                Parent.Invalidate(Invalidation.All);
                Parent.Children.Remove(this);
                Compositor.InvalidateChildrenCaches();
            }
            Parent = null;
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

            // Check for transform/layout/surface rebuild
            if (InvalidationState.HasFlag(Invalidation.TransformDirty) || InvalidationState.HasFlag(Invalidation.LayoutDirty) || InvalidationState.HasFlag(Invalidation.SurfaceDirty))
            {
                lateLayoutUpdate = true;

                // Make sure to only use the snapshot route if necessary
                ObjectSurface.UseSnapshotBlit = !GlobalSurfaceBlitFallback || Transform.HasAnyRotationOrScale;

                if (InvalidationState.HasFlag(Invalidation.TransformDirty) ||
                    InvalidationState.HasFlag(Invalidation.LayoutDirty))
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

                if (InvalidationState.HasFlag(Invalidation.SurfaceDirty))
                {
                    ClearInvalidation(Invalidation.SurfaceDirty);
                    ObjectSurface.InvalidateSurface(Shape.LocalBounds, GlobalQuality, Padding.CachedValue); // Make sure to use LocalBounds since those don't include padding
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

                if (lateTransformUpdate)
                {
                    lateTransformUpdate = false;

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
            
            object layoutInstruction = (TargetCanvas: canvas, RenderChildren: true);
            DispatchBehaviorEvent(BehaviorEventType.BeforeDrawChildren, out layoutInstruction, layoutInstruction);
            
            var choice = ((SKCanvas TargetCanvas, bool RenderChildren))layoutInstruction;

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
            => Children.Count != 0 && Children.Count(x => x.GlobalVisible && x.GlobalEnabled) != 0;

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

            int? save = canvas?.Save();
            DispatchBehaviorEvent(BehaviorEventType.BeforeSurfaceDraw, canvas);

            canvas?.Concat(Transform.DrawMatrix);

            if (LocalVisible.CachedValue && canvas != null)
            {                
                using var paint = GetDrawPaint();
                ObjectSurface.DrawFullChainToTarget(canvas, Shape.SurfaceDrawRect, paint, PostProcessChain);
            }

            // Children draw pass
            DrawChildren(canvas);

            // Debug bounds
            if (FContext.GetCurrentWindow().DebugDisplayBounds)
            {
                using var debugPaint = new SKPaint() { IsStroke = true, StrokeWidth = 2, Color = SKColors.Red };
                canvas?.DrawRect(Shape.SurfaceDrawRect, debugPaint);
            }

            DispatchBehaviorEvent(BehaviorEventType.AfterSurfaceDraw, canvas);
            if (save != null) canvas?.RestoreToCount(save.Value);
        }

        internal void DispatchBehaviorEvent(BehaviorEventType type, object? data = null)
        {
            DispatchBehaviorEvent(type, out _, data);
        }

        internal void DispatchBehaviorEvent(BehaviorEventType type, out object outData, object? data = null)
        {
            outData = data;
            if (IsDisposed) return;
            
            foreach (var behavior in BehaviorComponents.ToList())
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
            WindowRedrawThisObject = false;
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
                // Invalidate z-order cache when objects are disposed
                Compositor._zOrderCacheValid = false;
            
                RemoveFromParent();

                ObjectSurface?.Dispose();
                ObjectSurface = null;

                FResourceCounter.uiObjectCount--;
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