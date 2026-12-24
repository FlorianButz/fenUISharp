namespace FenUISharp.States
{
    internal interface IUpdatableState
    {
        int UpdateSlot { get; set; }
        void UpdateState();
    }

    /// <summary>
    /// All states of a window which have to be reevaluated on every tick.
    /// Every UIObject owns more than 20 states. Keeping them in a multicast delegate made each
    /// subscription change linear in the total count, so creating and disposing views was quadratic
    /// </summary>
    internal sealed class StateUpdateList
    {
        private readonly List<IUpdatableState?> _states = new();
        private int _holes;
        private bool _isUpdating;

        public void Add(IUpdatableState state)
        {
            state.UpdateSlot = _states.Count;
            _states.Add(state);
        }

        public void Remove(IUpdatableState state)
        {
            int slot = state.UpdateSlot;
            if (slot < 0 || slot >= _states.Count || !ReferenceEquals(_states[slot], state)) return;

            _states[slot] = null;
            state.UpdateSlot = -1;
            _holes++;
        }

        public void UpdateAll()
        {
            if (_isUpdating) return;
            _isUpdating = true;

            try
            {
                // States added while updating are picked up on the next tick
                int count = _states.Count;
                for (int i = 0; i < count && i < _states.Count; i++)
                    _states[i]?.UpdateState();
            }
            finally { _isUpdating = false; }

            if (_holes > 64 && _holes > _states.Count / 4) Compact();
        }

        public void Clear()
        {
            _states.Clear();
            _holes = 0;
        }

        private void Compact()
        {
            int target = 0;
            for (int i = 0; i < _states.Count; i++)
            {
                var state = _states[i];
                if (state == null) continue;
                state.UpdateSlot = target;
                _states[target++] = state;
            }
            _states.RemoveRange(target, _states.Count - target);
            _states.TrimExcess();
            _holes = 0;
        }
    }
}
