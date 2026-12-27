using System.Diagnostics;
using FenUISharp.Behavior.Layout;
using FenUISharp.Mathematics;
using FenUISharp.Objects;
using FenUISharp.RuntimeEffects;
using FenUISharp.States;
using SkiaSharp;

namespace FenUISharp.Behavior
{
    public class StackContentComponent : LayoutComponent, IStateListener
    {
        public enum ContentStackType { Horizontal, Vertical }
        public enum ContentStackBehavior { Overflow, SizeToFit, SizeToFitAll, Scroll }

        public Vector2 StartAlignment { get; set; }
        public Vector2 AlignInside { get; set; }
        public State<float> Gap { get; set; }
        public State<float> Pad { get; set; }

        public bool AllowScrollOverflow { get; set; } = true;
        public bool ContentFade { get; set; } = false;
        public bool ContentClip { get; set; } = true;
        public float FadeLength { get; set; } = 20;

        public float BlurLength { get; set; } = 45;
        public float BlurSigma { get; set; } = 10f;
        public float BlurQuality { get; set; } = 0.6f;
        public bool ContentBlur { get; set; } = false;

        public ContentStackType StackType { get; set; }
        public ContentStackBehavior StackBehavior { get; set; }

        public ContentClipBehaviorProvider? ContentClipBehaviorProvider { get; set; }

        public Func<float, float>? SnappingProvider { get; set; } = null;
        public bool ApplySnapSeparately { get; set; } = true;

        public float ScrollSpeed { get; set; } = 0.45f;
        private float _scrollPosition = 0f;
        private float _snappedScrollPosition = 0f;
        private float _scrollDisplayPosition = 0f;
        private float _lastScrollDisplayPosition = 0f;

        private float _scrollMin = 0;
        private float _scrollMax = 0;

        public float _pageSize { get; protected set; } = 0;
        public float _contentSize { get; protected set; } = 0;

        public Spring? ScrollSpring { get; set; }
        private FScrollBar scrollBar;

        public List<Vector2> ChildLocalPosition { get; private set; } = new();

        private bool _positionDirty = false;

        /// <summary>
        /// Applies a layout to the owner's children that were added before this behavior was added
        /// </summary>
        public StackContentComponent(UIObject owner, ContentStackType type, ContentStackBehavior behavior, Vector2? startAlign = null, Vector2? alignInside = null) : base(owner)
        {
            StackType = type;
            StackBehavior = behavior;

            owner.InteractiveSurface.EnableMouseActions.Value = () => true;
            owner.InteractiveSurface.EnableMouseScrolling.SetResponsiveState(() => StackBehavior == ContentStackBehavior.Scroll && (_pageSize < _contentSize));
            owner.InteractiveSurface.OnDragDelta += OnDrag;
            owner.InteractiveSurface.OnMouseScroll += OnScroll;

            Gap = new(() => 10, Owner, this);
            Pad = new(() => 15, Owner, this);

            ScrollSpring = new Spring(2f, 1f / 0.85f);

            if (startAlign == null)
            {
                if (type == ContentStackType.Horizontal) StartAlignment = new Vector2(0f, 0.5f);
                else if (type == ContentStackType.Vertical) StartAlignment = new Vector2(0.5f, 0f);
            }
            else
            {
                StartAlignment = startAlign.Value;
            }

            if (alignInside == null)
            {
                AlignInside = new Vector2(0.5f, 0.5f);
            }
            else
            {
                AlignInside = alignInside.Value;
            }

            UpdateChildDeps();
        }

        public override void ComponentDestroy()
        {
            base.ComponentDestroy();
            GetAffectedChildren().ForEach(x => x.Layout.ProcessLayoutPositioning = null);

            if (Owner == null) return;

            Owner.InteractiveSurface.OnDrag -= OnDrag;
            Owner.InteractiveSurface.OnMouseScroll -= OnScroll;
        }

        public Vector2 ProcessChildLayout(Vector2 i)
        {
            return i + ChildrenOffset;
        }

        public override void HandleEvent(BehaviorEventType type, out object outData, object? data = null)
        {
            base.HandleEvent(type, out outData, data);

            switch (type)
            {
                case BehaviorEventType.BeforeDrawChildren:
                    if (data == null) return;
                    var canvas = ((SKCanvas TargetCanvas, bool RenderChildren))data;
                    OnBeforeRenderChildren(canvas.TargetCanvas);
                    break;
                case BehaviorEventType.AfterDrawChildren:
                    if (data == null) return;
                    var canvas2 = (SKCanvas)data;
                    OnAfterRenderChildren(canvas2);
                    break;
                case BehaviorEventType.BeforeBegin:
                    ComponentSetup();
                    break;
                case BehaviorEventType.BeforeUpdate:
                    UpdateChildDeps();
                    Update();
                    break;
                case BehaviorEventType.AfterUpdate:
                    if (_positionDirty) UpdatePosition();
                    _positionDirty = false;
                    break;
            }
        }

        List<UIObject> GetAffectedChildren()
        {
            List<UIObject> affected = new();

            Owner?.Composition.GetZOrderedListOfChildren(Owner).ForEach(x =>
            {
                if (!x.BehaviorComponents.Any(x => x is LayoutObject && ((LayoutObject)x).IgnoreParentLayout.CachedValue)
                    && x.Layout != null && !x.IsDisposed) // Make sure element is initialized and not disposed
                    affected.Add(x);
            });

            return affected;
        }

        void UpdateChildDeps()
        {
            GetAffectedChildren().ForEach(x => x.Layout.ProcessLayoutPositioning = ProcessChildLayout);
        }

        void InvalidateChildren()
        {
            GetAffectedChildren().ForEach(x => x.Invalidate(UIObject.Invalidation.TransformDirty));
        }

        private int? _fadeLayerSaveCount = null;
        private bool _backdropLayerOpen;

        internal override float LayerSpread =>
            ContentBlur && StackBehavior == ContentStackBehavior.Scroll && _contentSize > _pageSize ? BlurSigma * 3 : 0;

        public void OnBeforeRenderChildren(SKCanvas? canvas)
        {
            if (canvas == null) return;

            if (ContentClip)
                canvas.ClipRect(Owner.Shape.LocalBounds);

            if (StackBehavior != ContentStackBehavior.Scroll)
                return;

            if ((!ContentFade && !ContentBlur) || _contentSize <= _pageSize)
                return;

            var bounds = Owner.Shape.LocalBounds;
            bool isHorizontal = StackType == ContentStackType.Horizontal;

            float dimension = isHorizontal ? bounds.Width : bounds.Height;
            if (dimension <= 0f)
                return;

            SKPoint start = isHorizontal
                ? new SKPoint(bounds.Left, bounds.MidY)
                : new SKPoint(bounds.MidX, bounds.Top);

            SKPoint end = isHorizontal
                ? new SKPoint(bounds.Right, bounds.MidY)
                : new SKPoint(bounds.MidX, bounds.Bottom);

            float fadeT = Math.Clamp(FadeLength / dimension, 0.0001f, 0.5f);
            float blurT = Math.Clamp(BlurLength / dimension, 0.0001f, 0.5f);

            SKImageFilter? finalFilter = null;

            if (ContentBlur && !FenUI.Flags.Contains("disable_blureffects"))
            {
                // Progressive blur at edges, sharp content in center, edges remain opaque.
                var blurredContent = BuildProgressiveBlurFilter(start, end, blurT);

                if (ContentFade)
                {
                    var faded = ApplyFadeMask(blurredContent, start, end, fadeT);
                    blurredContent.Dispose();
                    finalFilter = faded;
                }
                else
                    finalFilter = blurredContent;
            }
            else if (ContentFade)
                finalFilter = ApplyFadeMask(null, start, end, fadeT);

            if (finalFilter != null)
            {
                using var masterPaint = new SKPaint { ImageFilter = finalFilter };
                _backdropLayerOpen = FContext.GetCurrentWindow().RenderResources?
                    .BeginBackdropLayer(Owner, canvas, masterPaint, bounds, LayerSpread) ?? false;
                if (!_backdropLayerOpen) _fadeLayerSaveCount = canvas.SaveLayer(bounds, masterPaint);
                finalFilter.Dispose();
            }
        }

        private SKImageFilter BuildProgressiveBlurFilter(SKPoint start, SKPoint end, float blurT)
        {
            const int Steps = 3;
            SKImageFilter? progressiveBlur = null;

            for (int i = Steps; i >= 1; i--)
            {
                float sigma = BlurSigma * (Steps - i + 1) / (float)Steps;
                float t = blurT * i / (float)Steps;

                // Symmetric edge mask opaque at both edges, transparent in center
                var edgeShader = SKShader.CreateLinearGradient(
                    start, end,
                    new[] { SKColors.Black, SKColors.Transparent, SKColors.Transparent, SKColors.Black },
                    new[] { 0f, t, 1f - t, 1f },
                    SKShaderTileMode.Clamp
                );
                var edgeMaskFilter = SKImageFilter.CreateShader(edgeShader);
                edgeShader.Dispose();

                var scaleMatrix = SKMatrix.CreateScale(BlurQuality, BlurQuality);
                using var scaleFilter = SKImageFilter.CreateMatrix(scaleMatrix);

                var blurFilter = SKImageFilter.CreateBlur(sigma, sigma, scaleFilter);

                var inverseScaleMatrix = SKMatrix.CreateScale(1f / BlurQuality, 1f / BlurQuality);
                using var inverseScaleFilter = SKImageFilter.CreateMatrix(inverseScaleMatrix, SKSamplingOptions.Default, blurFilter);

                var maskedBlur = SKImageFilter.CreateBlendMode(SKBlendMode.DstIn, inverseScaleFilter, edgeMaskFilter);
                blurFilter.Dispose();
                edgeMaskFilter.Dispose();

                if (progressiveBlur == null)
                {
                    progressiveBlur = maskedBlur;
                }
                else
                {
                    var next = SKImageFilter.CreateBlendMode(SKBlendMode.SrcOver, progressiveBlur, maskedBlur);
                    progressiveBlur.Dispose();
                    maskedBlur.Dispose();
                    progressiveBlur = next;
                }
            }

            var centerShader = SKShader.CreateLinearGradient(
                start, end,
                new[] { SKColors.Transparent, SKColors.Black, SKColors.Black, SKColors.Transparent },
                new[] { 0f, blurT, 1f - blurT, 1f },
                SKShaderTileMode.Clamp
            );
            var centerMaskFilter = SKImageFilter.CreateShader(centerShader);
            centerShader.Dispose();

            var sharpCenter = SKImageFilter.CreateBlendMode(SKBlendMode.DstIn, null, centerMaskFilter);
            centerMaskFilter.Dispose();

            if (progressiveBlur == null)
                return sharpCenter;

            var result = SKImageFilter.CreateBlendMode(SKBlendMode.SrcOver, progressiveBlur, sharpCenter);
            progressiveBlur.Dispose();
            sharpCenter.Dispose();
            return result;
        }

        private static SKImageFilter ApplyFadeMask(
            SKImageFilter? source, SKPoint start, SKPoint end, float fadeT)
        {
            // Symmetric fade transparent at both edges, opaque in center.
            var fadeShader = SKShader.CreateLinearGradient(
                start, end,
                new[] { SKColors.Transparent, SKColors.Black, SKColors.Black, SKColors.Transparent },
                new[] { 0f, fadeT, 1f - fadeT, 1f },
                SKShaderTileMode.Clamp
            );
            var fadeMaskFilter = SKImageFilter.CreateShader(fadeShader);
            fadeShader.Dispose();

            var result = SKImageFilter.CreateBlendMode(SKBlendMode.DstIn, source, fadeMaskFilter);
            fadeMaskFilter.Dispose();
            return result;
        }

        public void OnAfterRenderChildren(SKCanvas? canvas)
        {
            if (_backdropLayerOpen)
            {
                _backdropLayerOpen = false;
                FContext.GetCurrentWindow().RenderResources?.EndBackdropLayer();
                return;
            }

            if (canvas == null) return;

            if (StackBehavior != ContentStackBehavior.Scroll)
                return;

            if ((!ContentFade && !ContentBlur) || _contentSize <= _pageSize || _fadeLayerSaveCount == null)
                return;

            canvas.RestoreToCount(_fadeLayerSaveCount.Value);
            _fadeLayerSaveCount = null;
        }

        public void ComponentSetup()
        {
            scrollBar = new FScrollBar(() => new Vector2(0, 0), () => new Vector2(3f, 3f));
            scrollBar.Layout.MarginHorizontal.SetStaticState(8);
            scrollBar.Layout.MarginVertical.SetStaticState(8);

            // Exclude scrollbar from being affected by layout
            new LayoutObject(scrollBar).IgnoreParentLayout.SetStaticState(true);

            scrollBar.HorizontalOrientation.SetResponsiveState(() => StackType == ContentStackType.Horizontal);
            scrollBar.Enabled.SetResponsiveState(() => StackBehavior == ContentStackBehavior.Scroll && (_pageSize < _contentSize));
            scrollBar.onPositionChanged += OnScrollbarUpdate;
            scrollBar.SetParent(Owner);

            ChangeScrollbar();
        }

        private void OnScroll(float delta)
        {
            if (StackBehavior == ContentStackBehavior.Scroll)
                _scrollPosition += delta * ScrollSpeed;
        }

        private void OnDrag(Vector2 vector)
        {
            if (StackBehavior == ContentStackBehavior.Scroll)
                _scrollPosition += StackType == ContentStackType.Horizontal ? vector.x : vector.y;
        }

        private void OnScrollbarUpdate(float value)
        {
            if (StackBehavior == ContentStackBehavior.Scroll)
                _scrollPosition = value;
        }

        public void ChangeScrollbar()
        {
            const float distance = 5;

            if (StackBehavior == ContentStackBehavior.Scroll)
            {
                if (StackType == ContentStackType.Vertical)
                {
                    scrollBar.Transform.LocalPosition.SetStaticState(new Vector2(-distance, 0));
                    scrollBar.Layout.Alignment.SetStaticState(new Vector2(1, 0.5f));
                    scrollBar.Layout.StretchHorizontal.SetStaticState(false);
                    scrollBar.Layout.StretchVertical.SetStaticState(true);
                    scrollBar.Layout.MarginHorizontal.SetStaticState(0f);
                    scrollBar.Layout.MarginVertical.SetStaticState(20f);
                }
                else if (StackType == ContentStackType.Horizontal)
                {
                    scrollBar.Transform.LocalPosition.SetStaticState(new Vector2(0, -distance));
                    scrollBar.Layout.Alignment.SetStaticState(new Vector2(0.5f, 1));
                    scrollBar.Layout.StretchHorizontal.SetStaticState(true);
                    scrollBar.Layout.StretchVertical.SetStaticState(false);
                    scrollBar.Layout.MarginHorizontal.SetStaticState(20f);
                    scrollBar.Layout.MarginVertical.SetStaticState(0f);
                }
            }
        }

        public Vector2 ChildrenOffset { get; private set; } = new(0, 0);

        public void Update()
        {
            if (!AllowScrollOverflow || ScrollSpring == null)
                _scrollPosition = RMath.Clamp(_scrollPosition, -_scrollMax, _scrollMin);

            if (SnappingProvider != null && ApplySnapSeparately)
                _snappedScrollPosition = SnappingProvider.Invoke(_scrollPosition);
            else
                _snappedScrollPosition = _scrollPosition;

            if (ScrollSpring != null && _contentSize > _pageSize)
                _scrollDisplayPosition = ScrollSpring.Update((float)FContext.DeltaTime, new Vector2(_snappedScrollPosition, 0)).x;
            else if (ScrollSpring == null)
                _scrollDisplayPosition = _snappedScrollPosition;
            else
                _scrollDisplayPosition = _pageSize / 2 - _contentSize / 2;

            if (AllowScrollOverflow && ScrollSpring != null)
                _scrollPosition = RMath.Clamp(_scrollPosition, -_scrollMax, _scrollMin);

            if (SnappingProvider != null && !ApplySnapSeparately)
                _scrollPosition = SnappingProvider.Invoke(_scrollPosition);

            if (StackBehavior == ContentStackBehavior.Scroll)
            {
                if (StackType == ContentStackType.Horizontal)
                    ChildrenOffset = new Vector2(_scrollDisplayPosition, 0);
                else if (StackType == ContentStackType.Vertical)
                    ChildrenOffset = new Vector2(0, _scrollDisplayPosition);

                if (_contentSize < _pageSize)
                    ChildrenOffset += new Vector2(
                        RMath.Lerp(-_pageSize / 2 + _contentSize / 2, _pageSize / 2 - _contentSize / 2, AlignInside.x),
                        RMath.Lerp(-_pageSize / 2 + _contentSize / 2, _pageSize / 2 - _contentSize / 2, AlignInside.y));
            }

            if (Math.Round(_lastScrollDisplayPosition) != Math.Round(_scrollDisplayPosition))
            {
                scrollBar?.UpdateScrollbar();
                // Owner.Invalidate(UIObject.Invalidation.LayoutDirty); // Technically not needed and also breaks a few things
                InvalidateChildren();
            }

            ProcessLayout();
            UpdateScrollbar();
        }

        public void GetClipFactors(int childIndex, in float clipStart, in float clipLength, out float startFactor, out float endFactor)
        {
            float relativePos = StackType == ContentStackType.Horizontal
                ? ChildLocalPosition[childIndex].x + ChildrenOffset.x
                : ChildLocalPosition[childIndex].y + ChildrenOffset.y;

            var clipLengthCapped = Math.Clamp(clipLength, 0.01f, float.MaxValue);

            startFactor = Math.Clamp((clipLength + clipStart - relativePos) / clipLengthCapped, 0, 1);
            endFactor = Math.Clamp(1 - (_pageSize - clipStart - relativePos) / clipLengthCapped, 0, 1);
        }

        public void UpdatePosition()
        {
            var childList = GetAffectedChildren();
            ChildLocalPosition = new List<Vector2>();

            float currentPos = 0;
            float contentSize = 0;
            float contentSizePerpendicular = 0;

            for (int c = 0; c < childList.Count; c++)
            {
                var l = childList[c].BehaviorComponents.FirstOrDefault(x => x is LayoutObject);
                if (l != null && ((LayoutObject)l).IgnoreParentLayout.CachedValue) continue; // Make sure to ignore some transforms

                var lastItemSize = StackType == ContentStackType.Horizontal ? childList[c].Shape.LocalBounds.Width : childList[c].Shape.LocalBounds.Height;

                currentPos += lastItemSize / 2;
                contentSize += lastItemSize / 2;

                if (c == 0)
                {
                    currentPos += Pad.CachedValue;
                    contentSize += Pad.CachedValue;
                }
                else
                {
                    currentPos += Gap.CachedValue;
                    contentSize += Gap.CachedValue;
                }

                contentSizePerpendicular = Math.Max(StackType == ContentStackType.Horizontal ? childList[c].Shape.LocalBounds.Height : childList[c].Shape.LocalBounds.Width, contentSizePerpendicular);

                childList[c].Layout.Alignment.SetStaticState(StartAlignment);
                if (StackType == ContentStackType.Horizontal)
                    childList[c].Transform.LocalPosition.SetStaticState(new Vector2(currentPos, 0));
                else
                    childList[c].Transform.LocalPosition.SetStaticState(new Vector2(0, currentPos));

                ChildLocalPosition.Add(childList[c].Transform.LocalPosition.CachedValue); // Since the value is statically assigned it should already be updated in the cached value

                currentPos += lastItemSize / 2;
                contentSize += lastItemSize / 2;
            }

            contentSize = Math.Abs(contentSize + Pad.CachedValue);
            contentSizePerpendicular += Pad.CachedValue * 2;

            // Use shape so the _pageSize is not false when using stretching
            Vector2 calculatedOwnerSize = new(Owner.Shape.LocalBounds.Width, Owner.Shape.LocalBounds.Height);

            switch (StackBehavior)
            {
                case ContentStackBehavior.SizeToFitAll:
                    if (StackType == ContentStackType.Horizontal) calculatedOwnerSize = new Vector2(contentSize, contentSizePerpendicular);
                    if (StackType == ContentStackType.Vertical) calculatedOwnerSize = new Vector2(contentSizePerpendicular, contentSize);
                    break;
                case ContentStackBehavior.SizeToFit:
                    if (StackType == ContentStackType.Horizontal) calculatedOwnerSize = new Vector2(contentSize, Owner.Layout.ClampSize(Owner.Transform.Size.CachedValue).y);
                    if (StackType == ContentStackType.Vertical) calculatedOwnerSize = new Vector2(Owner.Layout.ClampSize(Owner.Transform.Size.CachedValue).x, contentSize);
                    break;
            }

            switch (StackBehavior)
            {
                case ContentStackBehavior.SizeToFitAll:
                case ContentStackBehavior.SizeToFit:
                    Owner.Transform.Size.Value = () => calculatedOwnerSize;
                    break;
            }

            var resolvedSize = new Vector2(Owner.Shape.LocalBounds.Width, Owner.Shape.LocalBounds.Height);
            _pageSize = StackType == ContentStackType.Horizontal ? resolvedSize.x : resolvedSize.y;
            _scrollMax = contentSize - _pageSize;
            _contentSize = contentSize;

            ProcessLayout();
        }

        void ProcessLayout()
        {
            if (ContentClipBehaviorProvider != null && StackBehavior == ContentStackBehavior.Scroll)
            {
                var childList = GetAffectedChildren();

                ContentClipBehaviorProvider.Update(this, childList);
                for (int i = 0; i < childList.Count; i++)
                {
                    if (i >= childList.Count || i >= ChildLocalPosition.Count) break;

                    var l = childList[i].BehaviorComponents.FirstOrDefault(x => x is LayoutObject);
                    if (l != null && ((LayoutObject)l).IgnoreParentLayout.CachedValue) continue; // Make sure to ignore some transforms

                    if (childList[i] == null || ChildLocalPosition[i] == null) continue;
                    childList[i].Transform.LocalPosition.SetStaticState(ChildLocalPosition[i]);

                    GetClipFactors(i, ContentClipBehaviorProvider.ClipStart, ContentClipBehaviorProvider.ClipLength, out float startFactor, out float endFactor);

                    if (ContentClipBehaviorProvider.Inverse)
                    {
                        startFactor = 1f - startFactor;
                        endFactor = 1f - endFactor;
                    }

                    float t = Math.Abs(Math.Max(startFactor, endFactor));
                    if (ContentClipBehaviorProvider.Inverse) t = Math.Abs(Math.Min(startFactor, endFactor));

                    ContentClipBehaviorProvider.ClipBehavior(ContentClipBehaviorProvider.ClipEase(t), this, childList[i], i, startFactor <= endFactor);
                }
            }

            _lastScrollDisplayPosition = _scrollDisplayPosition;
        }

        void UpdateScrollbar()
        {
            if (scrollBar == null) return;

            scrollBar.ScrollMin = -_scrollMax;
            scrollBar.ScrollMax = _scrollMin;

            scrollBar.PageSize = _pageSize;
            scrollBar.ContentSize = _contentSize;

            scrollBar.ScrollPosition = _scrollDisplayPosition;
        }

        public override void FullUpdateLayout()
        {
            _positionDirty = true;
            // Owner.Invalidate(UIObject.Invalidation.LayoutDirty);
        }

        public void OnInternalStateChanged<T>(T value)
        {
            Owner.Invalidate(UIObject.Invalidation.LayoutDirty);
        }
    }

    public abstract class ContentClipBehaviorProvider
    {
        public float ClipStart { get; set; } = 0;
        public float ClipLength { get; set; } = 35;
        public Func<float, float> ClipEase { get; set; } = Easing.EaseOutCubic;
        public bool Inverse { get; set; } = false;

        protected StackContentComponent Layout;

        public ContentClipBehaviorProvider(StackContentComponent layout)
        {
            Layout = layout;
        }

        public virtual void Update(StackContentComponent layout, List<UIObject> children) { }
        public abstract void ClipBehavior(float t, StackContentComponent layout, UIObject child, int childIndex, bool isBottom);
    }

    public class ScaleContentClipBehavior : ContentClipBehaviorProvider
    {
        public Vector2 DefaultScale { get; set; } = new Vector2(1, 1);
        public Vector2 ClipScale { get; set; } = new Vector2(0, 0);

        public ScaleContentClipBehavior(StackContentComponent layout) : base(layout)
        {
            Inverse = true;
        }

        public override void ClipBehavior(float t, StackContentComponent layout, UIObject child, int childIndex, bool isBottom)
        {
            child.Transform.Scale.SetStaticState(Vector2.Lerp(ClipScale, DefaultScale, t));
            // child.Invalidate(UIObject.Invalidation.TransformDirty);
        }
    }

    public class StackContentClipBehavior : ContentClipBehaviorProvider
    {
        public float DistanceFromEdge { get; set; } = 25f;

        public Vector2 Scale { get; set; } = new(0.85f, 0.85f);

        public float SeparationDistance { get; set; } = 25f;

        public float SlideStart { get; set; } = 65f;

        public StackContentClipBehavior(StackContentComponent layout) : base(layout)
        {
            layout.ContentFade = false;
        }

        public override void ClipBehavior(
            float t,
            StackContentComponent layout,
            UIObject child,
            int childIndex,
            bool isBottom)
        {
            if (childIndex < 0 || childIndex >= layout.ChildLocalPosition.Count)
                return;

            Vector2 locPos = layout.ChildLocalPosition[childIndex];

            // Main clip factor
            layout.GetClipFactors(
                childIndex,
                ClipStart - SlideStart,
                ClipLength * 3,
                out float startFactor,
                out float endFactor
            );

            // Signed direction:
            // negative = upper/left side
            // positive = lower/right side
            float signedFactor =
                Math.Abs(startFactor) > Math.Abs(endFactor)
                    ? -startFactor
                    : endFactor;

            float stackT = Math.Clamp(Math.Abs(signedFactor), 0f, 1f);

            // Scale factor
            layout.GetClipFactors(
                childIndex,
                ClipStart - 100,
                ClipLength * 3,
                out float scaleStart,
                out float scaleEnd
            );

            float scaleT = Math.Clamp(
                Math.Abs(Math.Max(scaleStart, scaleEnd)),
                0f,
                1f
            );

            bool upperSide = signedFactor < 0;

            bool vertical =
                layout.StackType ==
                StackContentComponent.ContentStackType.Vertical;

            float edgePos =
                vertical
                    ? (
                        upperSide
                            ? -layout.ChildrenOffset.y + DistanceFromEdge
                            : layout._pageSize - layout.ChildrenOffset.y - DistanceFromEdge
                    )
                    : (
                        upperSide
                            ? -layout.ChildrenOffset.x + DistanceFromEdge
                            : layout._pageSize - layout.ChildrenOffset.x - DistanceFromEdge
                    );

            float separation =
                upperSide
                    ? -SeparationDistance
                    : SeparationDistance;

            float target =
                edgePos + separation * stackT;

            if (vertical)
                locPos.y = RMath.Lerp(locPos.y, target, t);
            else
                locPos.x = RMath.Lerp(locPos.x, target, t);

            child.Transform.Scale.SetStaticState(
                new Vector2(
                    RMath.Lerp(1f, Scale.x, scaleT),
                    RMath.Lerp(1f, Scale.y, scaleT)
                )
            );

            child.Transform.LocalPosition.SetStaticState(locPos);
        }
    }

    public class RandomContentClipBehavior : ContentClipBehaviorProvider
    {
        public float Spread { get; set; } = 500;
        public float PerpendicularSpread { get; set; } = 100;

        private List<Vector2> offsets;

        public RandomContentClipBehavior(StackContentComponent layout) : base(layout)
        {
            layout.ContentFade = false;
            // layout.Parent.Transform.BoundsPadding.SetValue(this, Math.Max((int)Spread, (int)PerpendicularSpread), Math.Max((int)Spread, (int)PerpendicularSpread));

            offsets = new();
        }

        public override void Update(StackContentComponent layout, List<UIObject> children)
        {
            base.Update(layout, children);

            if (offsets == null || offsets.Count != children.Count)
            {
                offsets = new List<Vector2>();
                for (int i = 0; i < children.Count; i++)
                {
                    offsets.Add(new Vector2(Random.Shared.NextSingle() * Spread - Spread / 2, -(25 + Random.Shared.NextSingle() * PerpendicularSpread)));
                }
            }
        }

        public override void ClipBehavior(float t, StackContentComponent layout, UIObject child, int childIndex, bool isBottom)
        {
            var locPos = layout.ChildLocalPosition[childIndex];

            if (layout.StackType == StackContentComponent.ContentStackType.Vertical)
                locPos = Vector2.Lerp(locPos, isBottom ? (new Vector2(0, layout._pageSize) - layout.ChildrenOffset - offsets[childIndex]) : layout.ChildrenOffset * -1 + offsets[childIndex], t);
            else
                locPos = Vector2.Lerp(locPos, isBottom ? (new Vector2(layout._pageSize, 0) - layout.ChildrenOffset - offsets[childIndex].Swapped) : layout.ChildrenOffset * -1 + offsets[childIndex].Swapped, t);

            child.Transform.LocalPosition.SetStaticState(locPos);
        }
    }
}