namespace FenUISharp.Logging
{
    public abstract class AuditedDisposable : IDisposable
    {
        private int _disposed;

        protected AuditedDisposable()
        {
            if (FenUI.debugEnabled)
                FResourceCounter.IncrementAudited(GetType());
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                OnDispose();
            }
            finally
            {
            }
        }

        ~AuditedDisposable()
        {
            if (!FenUI.debugEnabled) return;

            try
            {
                FResourceCounter.DecrementAudited(GetType());
            }
            catch
            {
            }
        }

        /// <summary>
        /// Actual dispose callback for cleanup. 
        /// Do not call this, call Dispose() instead.
        /// </summary>
        protected abstract void OnDispose();
    }
}
