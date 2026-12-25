using FenUISharp.Objects;
using FenUISharp.Themes;

namespace FenUISharp
{
    public static class FContext
    {
        public static float Time { get => (float)(GetCurrentWindow()?.Time.Time ?? 0); }
        public static float DeltaTime { get => (float)(GetCurrentWindow()?.Time.DeltaTime ?? 0); }
        public static bool IsDisposingWindow { get => isDisposingWindow; }

        [ThreadStatic]
        internal static bool isDisposingWindow;

        [ThreadStatic]
        private static WeakReference<FWindow> CurrentWindow;

        [ThreadStatic]
        internal static DateTime frameStartTime;

        [ThreadStatic]
        internal static int CurrentFrameCount = 0;

        public static double CurrentFrameTimeMillis { get => (DateTime.Now - frameStartTime).TotalMilliseconds; }

        public static FWindow GetCurrentWindow()
        {
            if (CurrentWindow != null && CurrentWindow.TryGetTarget(out var window))
            {
                return window;
            }
            return null!;
        }

        public static WindowRenderResources GetCurrentWindowResources() => GetCurrentWindow().RenderResources!;
        public static Dispatcher GetCurrentDispatcher() => GetCurrentWindow()?.LogicDispatcher ?? throw new Exception("GetCurrentDispatcher() cannot be called in an invalid FenUI context");
        public static ModelViewPane? GetRootViewPane()
            => GetCurrentWindow().Surface.RootViewPane;
        public static KeyboardInputManager GetKeyboardInputManager() => GetCurrentWindow()?.WindowKeyboardInput!;
        public static ThemeManager GetCurrentThemeManager() => GetCurrentWindow()?.WindowThemeManager!;

        internal static void WithWindow(FWindow window)
            => CurrentWindow = new(window);

        public static bool IsValidContext() => GetCurrentWindow() != null && (!GetCurrentWindow()?._disposingOrDisposed ?? true);
    }
}