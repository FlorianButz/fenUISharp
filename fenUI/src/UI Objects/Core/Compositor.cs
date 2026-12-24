using FenUISharp.Mathematics;
using FenUISharp.Objects;
using FenUISharp.States;
using SkiaSharp;

namespace FenUISharp.Objects
{
    public class Compositor : IDisposable, IStateListener
    {
        public WeakReference<UIObject> Owner { get; init; }

        public State<int> LocalZIndex { get; init; }
        public int CreationIndex { get; init; }

        [ThreadStatic]
        private static int GlobalCreationIndex = 0;

        // Static stuff
        [ThreadStatic]
        private static int activeInstances = 0;

        [ThreadStatic]
        private static List<UIObject> _cachedOrderedList = new();

        [ThreadStatic]
        private static List<UIObject> _cachedEnabledList = new();

        [ThreadStatic]
        private static List<UIObject>? _spareEnabledList;

        // The structure the ordered list was created from
        [ThreadStatic]
        private static UIObject? _cachedOrderedRoot;
        [ThreadStatic]
        private static int _cachedOrderedGen;

        // Generation counter — incremented whenever the UI tree structure changes
        [ThreadStatic]
        private static int _childrenCacheGeneration = 0;
        internal static void InvalidateChildrenCaches() => _childrenCacheGeneration++;

        // Per-instance child list cache + generation tracking
        private List<UIObject>? _cachedChildrenList;
        private int _cachedChildGen = -1;

        public static bool EnableDump { get; set; } = false;

        public Compositor(UIObject owner)
        {
            this.Owner = new(owner);

            CreationIndex = GlobalCreationIndex;
            GlobalCreationIndex++;

            LocalZIndex = new(() => 0, owner, this);

            if (activeInstances == 0 && FContext.IsValidContext())
                FContext.GetCurrentWindow().Callbacks.OnPreUpdate += CacheZOrderedListOfEverything;

            activeInstances++;
        }

        private static void CacheZOrderedListOfEverything()
        {
            if (FContext.GetRootViewPane() == null) return;

            EnsureOrderedList();
            CacheEnabledList();
        }

        private static bool IsOrderedListValid()
            => _cachedOrderedList != null
            && _cachedOrderedGen == _childrenCacheGeneration
            && _cachedOrderedRoot == FContext.GetRootViewPane();

        // Only has to be rebuilt if the structure or z-order of the tree changed
        private static void EnsureOrderedList()
        {
            if (IsOrderedListValid()) return;

            var root = FContext.GetRootViewPane();
            var result = new List<UIObject>(); // Always a new one, the old one might be iterated right now
            if (root != null) TraverseAndCollect(root, result);

            _cachedOrderedList = result;
            _cachedOrderedRoot = root;
            _cachedOrderedGen = _childrenCacheGeneration;
        }

        // Visibility can change at any time, so this is done on every tick. The two lists are swapped to avoid allocations
        private static void CacheEnabledList()
        {
            var result = _spareEnabledList ?? new();
            result.Clear();

            foreach (var obj in _cachedOrderedList)
                if (!obj.IsDisposed && obj.GlobalEnabled && obj.GlobalVisible)
                    result.Add(obj);

            _spareEnabledList = _cachedEnabledList;
            _cachedEnabledList = result;
        }

        public List<UIObject> GetZOrderedListOfChildren(UIObject root)
        {
            if (_cachedChildrenList == null || _cachedChildGen != _childrenCacheGeneration)
            {
                _cachedChildrenList = root.Children
                    .OrderBy(child => child.Composition.LocalZIndex.CachedValue)
                    .ThenBy(child => child.Composition.CreationIndex)
                    .ToList();
                _cachedChildGen = _childrenCacheGeneration;
            }
            return _cachedChildrenList;
        }

        public static List<UIObject> GetZOrderedListOfEnabled()
        {
            if (!IsOrderedListValid() || _cachedEnabledList == null)
            {
                EnsureOrderedList();
                CacheEnabledList();
            }
            return _cachedEnabledList!;
        }

        public List<UIObject> GetZOrderedListOfEverything()
        {
            EnsureOrderedList();
            return _cachedOrderedList;
        }

        static void TraverseAndCollect(UIObject current, List<UIObject> list)
        {
            list.Add(current);
            if (current.IsDisposed || current.Composition == null || current.Children == null) return;

            foreach (var child in current.Composition.GetZOrderedListOfChildren(current))
                TraverseAndCollect(child, list);
        }

        public bool TestIfTopMost()
        {
            // Check if the last element matches the current one
            var last = GetZOrderedListOfEnabled().LastOrDefault(x => x != null);


            // If it's a match, this object is the topmost
            if (Owner.TryGetTarget(out var owner))
                return last != null && last == owner;
            return false;
        }

        public SKImage? GrabBehindPlusBuffer(SKRect globalBounds, float quality)
        {
            if (globalBounds.Height < 1 || globalBounds.Width < 1) return null;

            SKImage? behind = FContext.GetCurrentWindow().RenderResources?.CaptureWindowRegion(globalBounds, quality);

            return behind;

            // Not needed anymore since the switch to not using a child cached combined surface
            // SKImage? buffer = Owner.Parent?._childSurface.CaptureSurfaceRegion(Owner.Parent.Transform.GlobalToDrawLocal(globalBounds), quality);

            // Compositor.Dump(behind, "buffer_grab_behind");
            // Compositor.Dump(buffer, "buffer_grab_child");

            // if (behind == null || !RMath.IsImageValid(behind)) return buffer;
            // else if (buffer == null || !RMath.IsImageValid(buffer)) return behind;

            // SKImage? combined = RMath.Combine(behind, buffer, new(filter: SKFilterMode.Linear, mipmap: SKMipmapMode.Linear)) ?? null;

            // Compositor.Dump(buffer, "buffer_grab_combined");

            // behind.Dispose();
            // buffer.Dispose();

            // return combined;
        }

        public static void Dump(SKImage? image, string name)
        {
            if (!EnableDump) return;
            if (image == null) return;

            string dir = Path.Combine(AppContext.BaseDirectory, "Dumps");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            using (var data = image.Encode(SKEncodedImageFormat.Png, 80))
            using (var stream = File.OpenWrite(Path.Combine(dir, $"{name}_dump{DateTime.Now.Ticks}.png")))
            {
                // save the data to a stream
                data.SaveTo(stream);
            }
        }

        public void Dispose()
        {
            activeInstances--;
            if (activeInstances <= 0 && FContext.IsValidContext())
                FContext.GetCurrentWindow().Callbacks.OnPreUpdate -= CacheZOrderedListOfEverything;
        }

        public void OnInternalStateChanged<T>(T value)
        {
            // The z-index changed, cached lists are sorted by it
            InvalidateChildrenCaches();

            if (Owner.TryGetTarget(out var owner))
                owner.Invalidate(UIObject.Invalidation.TransformDirty);
        }
    }
}