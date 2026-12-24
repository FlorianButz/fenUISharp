using FenUISharp.Mathematics;
using FenUISharp.Objects;

namespace FenUISharp.States
{
    /// <summary>
    /// A State is a generic priority aware responsive value type
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public class State<T> : IDisposable, IUpdatableState
    {
        public WeakReference<UIObject> Owner { get; init; }
        public bool ManualResolve { get; set; } = false;

        public Func<T> Value { private get => GetValue(); set => SetResponsiveState(value); }
        public T CachedValue { get => _lastValue; }

        private List<StateEntry<T>> values = new();
        // Null means: use the default behavior (highest priority wins / value stays unmodified)
        private Func<List<StateEntry<T>>, StateEntry<T>>? _resolver;
        private Func<T, T>? _processor;

        // True once a static winning entry has been evaluated. It can't change until the entries, resolver or processor do
        private bool _isSettled;
        int IUpdatableState.UpdateSlot { get; set; } = -1;

        private T _lastValue;

        private List<IStateListener> _listener = new();
        private List<Action<T>> _action = new();

        /// <summary>
        /// Will ignore the default value if the set is not empty. Useful to avoid interference with custom resolvers
        /// </summary>
        public bool IgnoreFirstValueIfSetNotEmpty { get; set; } = true;
        private bool _isDisposed;
        private FWindowCallbacks? _windowCallbacks;

        public State(Func<T> defaultValue, UIObject owner, Action<T>? action = null, bool manualResolve = false)
        {
            Owner = new(owner);
            if (action != null) Subscribe(action);

            // Add initial value
            values.Add(new() { Value = defaultValue, Priority = 0 });
            this._lastValue = defaultValue();

            this.ManualResolve = manualResolve;

            var window = FContext.GetCurrentWindow();
            if (window == null)
                throw new Exception("States can only be declared in a valid FenUISharp window context");
            _windowCallbacks = window.Callbacks;
            _windowCallbacks.StateUpdates.Add(this);

            owner.OnObjectDisposed += Dispose;
        }

        public State(Func<T> defaultValue, UIObject owner, IStateListener? listener = null, bool manualResolve = false)
        {
            Owner = new(owner);
            if (listener != null) Subscribe(listener);

            // Add initial value
            values.Add(new() { Value = defaultValue, Priority = 0 });
            this._lastValue = defaultValue();

            this.ManualResolve = manualResolve;

            var window = FContext.GetCurrentWindow();
            if (window == null)
                throw new Exception("States can only be declared in a valid FenUISharp window context");
            _windowCallbacks = window.Callbacks;
            _windowCallbacks.StateUpdates.Add(this);

            owner.OnObjectDisposed += Dispose;
        }

        private Func<T> GetValue()
        {
            if (_isDisposed) return default!;
            if (values.Count == 0) throw new InvalidOperationException("No values available");
            return Resolve(values).Value;
        }

        private StateEntry<T> Resolve(List<StateEntry<T>> entries)
        {
            if (_resolver != null) return _resolver(entries);

            // Runs for every state on every tick, so no sorting. The last entry wins if priorities are equal
            int winner = 0;
            for (int i = 1; i < entries.Count; i++)
                if (entries[i].Priority >= entries[winner].Priority) winner = i;
            return entries[winner];
        }

        /// <summary>
        /// A resolver can modify the order in which entries are prioritized. By default, the highest priority is the active value
        /// </summary>
        /// <param name="resolver"></param>
        public void SetResolver(Func<List<StateEntry<T>>, StateEntry<T>>? resolver)
        {
            if (_isDisposed) return;
            _resolver = resolver;
            UpdateList();
        }

        /// <summary>
        /// A processor can modify the returned value. This can be used for clamping
        /// </summary>
        /// <param name="processor"></param>
        public void SetProcessor(Func<T, T> processor)
        {
            if (_isDisposed) return;
            _processor = processor;
            _isSettled = false;
        }

        public void SetStaticState(T value, uint priority = 0)
        {
            if (_isDisposed) return;

            // Always add 1 to priority, so the default value does not get overriden
            if (priority != uint.MaxValue)
                priority++;

            // Replace if priority already exists
            if (values.Any(x => x.Priority == priority)) values.RemoveAll(x => x.Priority == priority);
            values.Add(new() { Value = () => value, Priority = priority, IsStatic = true });

            UpdateList();
        }

        public void SetResponsiveState(Func<T> value, uint priority = 0)
        {
            if (_isDisposed) return;

            if (priority != uint.MaxValue)
                priority++;

            // Replace if priority already exists
            if (values.Any(x => x.Priority == priority)) values.RemoveAll(x => x.Priority == priority);
            values.Add(new() { Value = value, Priority = priority });

            UpdateList();
        }

        public void DissolvePriority(uint priority)
        {
            if (_isDisposed) return;
            values.RemoveAll(x => x.Priority == priority);
            _isSettled = false;
        }

        public void UpdateList()
        {
            if (values.Count == 0 || _isDisposed) return;
            _isSettled = false;

            var valuesMod = values;
            if (IgnoreFirstValueIfSetNotEmpty && values.Count > 1)
                valuesMod = values.GetRange(1, values.Count - 1);

            var winningEntry = Resolve(valuesMod);

            var last = _lastValue;
            var value = winningEntry.Value();

            _lastValue = _processor != null ? _processor(value) : value;

            if (!EqualityComparer<T>.Default.Equals(last, _lastValue))
                FContext.GetCurrentDispatcher().Invoke(() => Notify(_lastValue));
        }

        void IUpdatableState.UpdateState()
        {
            if (_isDisposed) return;
            if (!ManualResolve)
                ReevaluateValue();
        }

        public void ReevaluateValue(bool forceReevaluation = false)
        {
            if (_isDisposed) return;
            if (_isSettled && !forceReevaluation) return;
            if (values.Count == 0) throw new InvalidOperationException("No values available");

            var entry = Resolve(values);
            if (entry.Value == null) return;

            var value = entry.Value();
            if (_processor != null) value = _processor(value);
            _isSettled = entry.IsStatic && _resolver == null && _processor == null;

            var lastVal = _lastValue;
            _lastValue = value;
            if (!EqualityComparer<T>.Default.Equals(lastVal, value) || forceReevaluation) Notify(value);
        }

        private void Notify(T value)
        {
            if (_isDisposed) return;
            _listener.ToList().ForEach(x => x.OnInternalStateChanged<T>(value));
            _action.ToList().ForEach(x => x?.Invoke(value));
        }

        public void Subscribe(IStateListener listener) => _listener.Add(listener);
        public void Unsubscribe(IStateListener listener) => _listener.Remove(listener);

        public void Subscribe(Action<T> action) => _action.Add(action);
        public void Unsubscribe(Action<T> action) => _action.Remove(action);

        public void Dispose()
        {
            if (_isDisposed)
                return;

            if (_windowCallbacks != null)
                _windowCallbacks.StateUpdates.Remove(this);
            _windowCallbacks = null;

            if (Owner.TryGetTarget(out var target))
                target.OnObjectDisposed -= Dispose;

            values = null!;
            _resolver = null;
            _listener = null!;
            _action = null!;
            _processor = null;

            _isDisposed = true;
        }
    }

    /// <summary>
    /// Adds often used resolvers for the State class
    /// </summary>
    public static class StateResolverTemplates
    {
        public static Func<List<StateEntry<float>>, StateEntry<float>> BiggestFloatResolver =>
            entries => Pick(entries, static (candidate, best) => candidate >= best);

        public static Func<List<StateEntry<int>>, StateEntry<int>> BiggestIntResolver =>
            entries => Pick(entries, static (candidate, best) => candidate >= best);

        public static Func<List<StateEntry<float>>, StateEntry<float>> SmallestFloatResolver =>
            entries => Pick(entries, static (candidate, best) => candidate <= best);

        public static Func<List<StateEntry<int>>, StateEntry<int>> SmallestIntResolver =>
            entries => Pick(entries, static (candidate, best) => candidate <= best);

        private static StateEntry<T> Pick<T>(List<StateEntry<T>> entries, Func<T, T, bool> replaces)
        {
            var winner = entries[0];
            var best = winner.Value();
            for (int i = 1; i < entries.Count; i++)
            {
                var value = entries[i].Value();
                if (!replaces(value, best)) continue;
                best = value;
                winner = entries[i];
            }
            return winner;
        }

        public static Func<List<StateEntry<float>>, StateEntry<float>> MultiplyFloatResolver
        {
            get
            {
                return entries =>
                {
                    if (entries.Count == 1) return entries[0]; // By far the most common case, evaluated on every tick

                    float result = 1f;
                    foreach (var entry in entries) result *= entry.Value();
                    return new StateEntry<float>() { Value = () => result, IsStatic = true, Priority = 999 };
                };
            }
        }

        public static Func<List<StateEntry<Vector2>>, StateEntry<Vector2>> MultiplyVectorResolver
        {
            get
            {
                return entries =>
                {
                    Vector2 result = Vector2.One;
                    entries.ForEach(x => result *= x.Value());
                    return new StateEntry<Vector2>() { Value = () => result, IsStatic = true, Priority = 999 };
                };
            }
        }
    }

    public struct StateEntry<T>
    {
        public bool IsStatic;
        public Func<T> Value;
        public uint Priority;
    }
}