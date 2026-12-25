using FenUISharp.Behavior;
using FenUISharp.Mathematics;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public class ModelViewPane : UIObject
    {
        internal List<UIObject>? _modelItems;

        private View? _model;
        public View? ViewModel { get => _model; set { SetViewAnimated(value); } }

        public bool AnimateViewModelSwap { get; set; } = true;
        public Action<float>? OnAnimationValueUpdated { get; set; }

        private AnimatorComponent _viewTransitionComponent;

        public float AnimOutDuration { get; set; } = 0.4f;
        public float AnimInDuration { get; set; } = 0.1f;

        public AnimatorComponent Animator => _viewTransitionComponent;
        public Action? OnAnimationComplete { get; set; }

        public ModelViewPane(View? model, Func<Vector2>? position = null, Func<Vector2>? size = null) : base(position, size)
        {
            if(model != null)
                SilentSetView(model);

            _viewTransitionComponent = new(this, Easing.EaseInCubic, Easing.EaseOutCubic);
            _viewTransitionComponent.OnValueUpdate += (x) => OnAnimationValueUpdated?.Invoke(x);
            _viewTransitionComponent.Duration = 0.25f;

            OnAnimationValueUpdated += (x) =>
            {
                // Transform.LocalPosition.SetStaticState(new(0, x * (_viewTransitionComponent.Inverse ? -10 : 10)));
                Transform.Scale.SetStaticState(Vector2.One * RMath.Remap(x, 0, 1, 1, 0.99f));
                ImageEffects.Opacity.SetStaticState(1 - x);
                ImageEffects.BlurRadius.SetStaticState(x * 3);
            };
        }

        protected override void Update()
        {
            base.Update();
            _model?.Update();
        }

        private void SetViewAnimated(View? view)
        {
            if (view == null) return;

            var onComplete = () =>
            {
                SilentSetView(view);
                RecursiveInvalidate(Invalidation.All);

                _viewTransitionComponent.OnComplete = () =>
                {
                    _viewTransitionComponent.OnComplete = null;
                    OnAnimationComplete?.Invoke();
                    RecursiveInvalidate(Invalidation.All);
                };

                _viewTransitionComponent.Duration = AnimateViewModelSwap ? AnimOutDuration : 0f;
                _viewTransitionComponent.Inverse = true;
                _viewTransitionComponent.Restart();
            };

            if (_model == null)
                onComplete.Invoke();
            else
            {
                _viewTransitionComponent.Duration = AnimateViewModelSwap ? AnimInDuration : 0f;
                _viewTransitionComponent.Inverse = false;
                _viewTransitionComponent.OnComplete = onComplete;
                _viewTransitionComponent.Start(); // Continues where it is if another transition is still running
            }
        }

        protected void UpdateView()
        {
            if (_model == null) return;
            _model.PaneRoot = this;

            _modelItems = _model.Create();

            // Objects that were already put into another object of this view have to stay there. A view may return them
            // as well, moving them here would lose the layout and clipping of their actual parent
            var items = new HashSet<UIObject>(_modelItems);
            foreach (var item in _modelItems)
                if (!IsInsideAny(item, items)) item.SetParent(this);

            _model.OnViewShown();

            Layout.RecursivelyUpdateLayout();
        }

        private static bool IsInsideAny(UIObject item, HashSet<UIObject> items)
        {
            for (var parent = item.Parent; parent != null; parent = parent.Parent)
                if (items.Contains(parent)) return true;
            return false;
        }

        public void SilentSetView(View view)
        {
            DisposeItems();
            _model = view;
            UpdateView();
        }

        protected void DisposeItems()
        {
            if (_model == null) return;

            _model.OnViewDestroyed();
            _modelItems?.ForEach(x => { if (!x.IsDisposed) x.Dispose(); });
            _modelItems?.Clear();
            _modelItems = null;

            if (FContext.IsValidContext())
                FContext.GetCurrentWindow().RenderResources?.RequestTrim();
        }

        protected override void OnDispose()
        {
            base.OnDispose();
            DisposeItems();

            OnAnimationValueUpdated = null;
            OnAnimationComplete = null;
            _model = null;
        }
    }
}