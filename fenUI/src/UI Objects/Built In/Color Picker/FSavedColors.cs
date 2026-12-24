using SkiaSharp;

namespace FenUISharp.Objects
{
    /// <summary>
    /// The colors saved in the color panel, shared by all panels and windows of the app. FenUI doesn't write them to disk:
    /// call <see cref="Set"/> on startup and save <see cref="Colors"/> on <see cref="Changed"/> to keep them. Thread safe
    /// </summary>
    public static class FSavedColors
    {
        public const int MaxColors = 17;

        private static readonly object _lock = new();
        private static SKColor[] _colors =
        [
            new(255, 69, 58), new(255, 159, 10), new(255, 214, 10), new(48, 209, 88), new(100, 210, 255),
            new(10, 132, 255), new(191, 90, 242), new(255, 255, 255), new(0, 0, 0)
        ];

        public static IReadOnlyList<SKColor> Colors { get { lock (_lock) return _colors; } }

        /// <summary>
        /// Can be invoked from the thread of any window
        /// </summary>
        public static event Action? Changed;

        public static void Set(IEnumerable<SKColor> colors) => Update(_ => colors.Distinct().Take(MaxColors).ToArray());

        /// <summary>
        /// Adds a color to the end. The oldest one is removed if there's no space left
        /// </summary>
        public static void Add(SKColor color) => Update(x => x.Contains(color) ? x : x.Append(color).TakeLast(MaxColors).ToArray());

        public static void Remove(SKColor color) => Update(x => x.Where(c => c != color).ToArray());

        private static void Update(Func<SKColor[], SKColor[]> change)
        {
            lock (_lock)
            {
                var updated = change(_colors);
                if (ReferenceEquals(updated, _colors)) return;
                _colors = updated; // Never modified, only replaced. Readers can keep the old one
            }
            Changed?.Invoke();
        }
    }
}
