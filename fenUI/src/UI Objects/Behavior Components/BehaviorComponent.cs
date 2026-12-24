using FenUISharp.Objects;

namespace FenUISharp.Behavior
{
    public class BehaviorComponent : IDisposable
    {
        private WeakReference<UIObject>? WeakOwner;
        public UIObject? Owner
        {
            get
            {
                if (WeakOwner?.TryGetTarget(out var target) ?? false) return target;
                return null; // Usually shouldn't happen but some edge cases may lead to it
            }
        }

        public bool Enabled { get; set; } = true;

        public BehaviorComponent(UIObject owner)
        {
            this.WeakOwner = new(owner);
            Owner?.AddBehaviorComponent(this);
        }

        public virtual void HandleEvent(BehaviorEventType type, out object outData, object? data = null) { outData = data; }
        public virtual void ComponentDestroy() { }

        /// <summary>
        /// How far (in local units) a change of a child can affect pixels outside of the child's own bounds,
        /// e.g. because this component blurs a layer containing all children
        /// </summary>
        internal virtual float LayerSpread => 0;

        public void Dispose()
        {
            ComponentDestroy();
            
            Owner?.RemoveBehaviorComponent(this);
        }
    }

    public enum BehaviorEventType
    {
        BeforeBegin, AfterBegin,
        BeforeLateBegin, AfterLateBegin,
        BeforeSurfaceDraw, AfterSurfaceDraw,
        BeforeRender, AfterRender,
        BeforeDrawChildren, AfterDrawChildren,
        BeforeDrawChild, AfterDrawChild,
        BeforeEarlyUpdate, AfterEarlyUpdate,
        BeforeUpdate, AfterUpdate,
        BeforeLateUpdate, AfterLateUpdate,
        BeforeTransform, AfterTransform,
        BeforeLayout, AfterLayout
    }
}