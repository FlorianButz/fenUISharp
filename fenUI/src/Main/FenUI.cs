using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Native;
using FenUISharp.Objects;
using FenUISharp.States;
using FenUISharp.WinFeatures;
using SkiaSharp;

namespace FenUISharp
{
    public class FenUI
    {
        public static string ResourceLibName => "fenUI";
        public static Version FenUIVersion => new(0, 0, 3, 0);

        internal static List<FWindow> activeInstances { get; private set; } = new();
        internal static readonly object activeInstancesLock = new();

        internal static List<FWindow> GetActiveInstancesSnapshot()
        {
            lock (activeInstancesLock) return activeInstances.ToList();
        }

        public static bool HasBeenInitialized { get; private set; } = false;
        public static string CrashHandlerPath { get; private set; } = "";

        [ThreadStatic]
        private static bool _isMainThread;
        public static bool IsMainThread { get => _isMainThread; }

        public static List<string> Flags { get; private set; } = new();

        /// <summary>
        /// Initializes FenUI with the given flags and sets up
        /// the required resources and graphics devices.
        /// </summary>
        /// <param name="flags"></param>
        /// <exception cref="InvalidOperationException"></exception>
        public static void Init(string[]? flags = null)
        {
            if (HasBeenInitialized) return;
            HasBeenInitialized = true;

            // Mark this thread as main
            _isMainThread = true;

            // Create array if null
            flags = flags ?? new string[0];
            Flags = flags.ToList();

            // Route console to capture
            ConsoleCapture.StartCapture();

            AllowDebugOutput(false);

            // Make sure that Windows handles this for us
            Win32APIs.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.PER_MONITOR_AWARE_V2);

            // Make sure that Windows isn't handling things it shouldn't handle EDIT: Not so useful actually
            // Win32APIs.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.PER_MONITOR_AWARE_V2);

            if (!flags.Contains("disable_crashhandler"))
            {
                // Extract crash handler
                FLogger.Log<FenUI>("Extracting crash handler...");

                CrashHandlerPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                    ?? throw new InvalidOperationException("Destination path null"), "fenUICrashHandler.exe");
                var crashHandlerDllPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                    ?? throw new InvalidOperationException("Destination path null"), "fenUICrashHandler.dll");
                var crashHandlerRuntimeConfigPath = Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
                    ?? throw new InvalidOperationException("Destination path null"), "fenUICrashHandler.runtimeconfig.json");

                // This will fail if the crash handler is still running. However never replacing it is not a solution, so just silently let it fail
                try
                {
                    // If the app comes with its own .NET, the crash handler has to use the same one. There may be no other
                    var ownRuntimeConfigPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetEntryAssembly()?.GetName().Name}.runtimeconfig.json");
                    if (File.Exists(ownRuntimeConfigPath) && File.ReadAllText(ownRuntimeConfigPath).Contains("\"includedFrameworks\""))
                        File.Copy(ownRuntimeConfigPath, crashHandlerRuntimeConfigPath, overwrite: true);
                    else ContentExtractor.ExtractToFile(
                        "fenUICrashHandler.runtimeconfig.json",
                        destinationPath: crashHandlerRuntimeConfigPath,
                        overwrite: true
                    );

                    ContentExtractor.ExtractToFile(
                        "fenUICrashHandler.dll",
                        destinationPath: crashHandlerDllPath,
                        overwrite: true
                    );

                    ContentExtractor.ExtractToFile(
                        "fenUICrashHandler.exe",
                        destinationPath: CrashHandlerPath,
                        overwrite: true
                    );
                }
                catch (Exception e) { FLogger.Error($"Error while extracting crash-handler: {e.Message}, {e.StackTrace}"); }
            }

            AppDomain.CurrentDomain.UnhandledException += UnhandledException;
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fenUICrashlogs");
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);

            // Initialize global DirectX context
            DirectCompositionContext.Initialize();

            Resources.LoadDefault();
            WindowFeatures.TryInitialize(flags.Contains("disable_winfeatures")); // Initialize all window features
        }

        /// <summary>
        /// Exits the application and closes all windows
        /// </summary>
        public static void Exit()
        {
            GetActiveInstancesSnapshot().ForEach(x => x.Dispose());
            Environment.Exit(0);
        }

        /// <summary>
        /// Adds a flag to the flag list
        /// </summary>
        /// <param name="flag">The target flag</param>
        /// <param name="isOn">If it should be added or removed</param>
        public static void ToggleFlag(string flag, bool isOn)
        {
            if (isOn && !Flags.Contains(flag))
                Flags.Add(flag);
            else if (!isOn && Flags.Contains(flag))
                Flags.Remove(flag);
        }

        /// <summary>
        /// Decides if the debug output capabilities should be activated.
        /// </summary>
        /// <param name="allow">Will enable the debug logging if set to true</param>
        public static void AllowDebugOutput(bool allow)
        {
            Type[] forbiddenTypes = new Type[] {
                typeof(FenUI),
                typeof(FWindow),
                typeof(FWindowCallbacks),
                typeof(FWindowLoop),
                typeof(FWindowProcedure),
                typeof(FWindowProperties),
                typeof(FWindowShape),
                typeof(FWindowSurface)
            };

            foreach (Type t in forbiddenTypes)
            {
                if (allow)
                    FLogger.ForbiddenTypes.Remove(t);
                else
                    FLogger.ForbiddenTypes.Add(t);
            }
        }

        private static void UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            // Release global hooks first
            WindowFeatures.Uninitialize();

            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fenUICrashlogs");
            var crashlogPath = Path.Combine(path, $"{appModelId}-{DateTime.Now.ToLongTimeString().Replace(':', '-')}-crash-log.txt");

            var ex = (Exception)e.ExceptionObject;

            Console.WriteLine();
            Console.WriteLine("======== UNHANDLED EXCEPTION ========");
            Console.WriteLine(ex.ToString());
            Console.WriteLine($"-> Inner: {ex.InnerException} -> Msg: {ex.Message} -> Src: {ex.Source}");
            
            ConsoleCapture.SaveErrorLogToFile(crashlogPath);

            // Running crash handler
            if (!string.IsNullOrEmpty(CrashHandlerPath))
            {
                var p = new Process();
                p.StartInfo.FileName = CrashHandlerPath;
                p.StartInfo.UseShellExecute = false;

                // Encoding to prevent newlines or other special chars messing up everything
                var traceB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(ex.ToString()));
                p.StartInfo.Arguments = $"\"{traceB64}\" \"{crashlogPath}\"";

                p.Start();
            }

            GetActiveInstancesSnapshot().ForEach(x => x.Dispose());
            Environment.Exit(-1);
        }

        public static void Shutdown()
        {
            if (!HasBeenInitialized) return;

            WindowFeatures.Uninitialize();

            if (DirectCompositionContext.IsInitialized)
                DirectCompositionContext.Instance.Dispose();
        }

        private static string appModelId = "";

        public static void SetupAppModel(string appModelId)
        {
            if (!HasBeenInitialized) throw new Exception("FenUI has to be initialized first.");
            FenUI.appModelId = appModelId;
            Win32APIs.SetCurrentProcessExplicitAppUserModelID(appModelId);
        }

        // TODO: Switch to using debug mode enabled with args
        internal static bool debugEnabled { get; private set; } = false;

        /// <summary>
        /// Enables several debug features like displaying object bounds with F7 and area cache with F8
        /// </summary>
        public static void EnableDebugFunctions()
        {
            if (!HasBeenInitialized) throw new Exception("FenUI has to be initialized first.");
            if (debugEnabled) return;
            debugEnabled = true;

            AllowDebugOutput(true);
        }

        /// <summary>
        /// Instances the demo window
        /// </summary>
        public static void Demo()
        {
            Thread t = new(() =>
            {
                FNativeWindow window = new("Demo", "demoClass");

                window.Properties.MicaBackdropType = MicaBackdropType.TransientWindow;
                window.Properties.UseSystemDarkMode = true;
                // window.WindowThemeManager.SetTheme(Resources.GetTheme("default-light"));

                window.Properties.AllowResize = true;
                window.Properties.AllowMinimize = true;
                window.Properties.AllowMaximize = true;
                window.Properties.UseMica = true;
                // window.DebugDisplayAreaCache = true;
                // window.DebugDisplayBounds = true;

                string iconPath = Resources.ExtractResourceToTempFile<FenUI>($"{FenUI.ResourceLibName}.icons.fenui.ico");
                window.Properties.SetWindowIcon(iconPath);

                window.WithView(new DemoViewPane());

                window.Properties.IsWindowVisible = true;
                window.BeginWindowLoop();
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }
}