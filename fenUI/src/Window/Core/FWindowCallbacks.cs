using FenUISharp.Mathematics;
using FenUISharp.Native;
using FenUISharp.Objects;
using FenUISharp.WinFeatures;
using SkiaSharp;

namespace FenUISharp
{
    public class FWindowCallbacks : IDisposable
    {
        private WeakReference<FWindow> window { get; set; }
        public FWindow Window { get => window.TryGetTarget(out var target) ? target : throw new Exception("Window not set."); }

        public Action<FDropData?>? OnDragEnter { get; set; } // When the drag operation enters the window
        public Action<FDropData?>? OnDragOver { get; set; } // When the drag operation is over the window
        public Action<FDropData?>? OnDragDrop { get; set; } // When the drag operation is dropped on the window
        public Action? OnDragLeave { get; set; } // When the drag operation leaves the window

        public Action<MouseInputCode>? ClientMouseAction { get; set; } // Mouse actions in the client area
        public Action<MouseInputCode>? TrayMouseAction { get; set; } // Mouse actions in the tray icon

        public Action<float>? OnMouseScroll { get; set; }
        public Action<Vector2>? OnMouseMove { get; set; } // Gives back the mouse position in the Vector2

        public Action? OnMouseLeft { get; set; } // When the mouse leaves the client area

        public Action? OnBeginRender { get; set; } // Before the render call
        public Action? OnEndRender { get; set; } // After the render call

        public Action<SKSurface>? OnWindowBeforeDraw { get; set; } // Before the window draw call
        public Action<SKSurface>? OnWindowAfterDraw { get; set; } // After the window draw call

        public Action? OnPostUpdate { get; set; } // After the logic update
        public Action? OnPreUpdate { get; set; } // Before the logic update

        public Action? OnDevicesChanged { get; set; } // Not sure what this does, it was needed once but not anymore

        public Action? OnFocusLost { get; set; } // When the window loses focus
        public Action? OnFocusGained { get; set; } // When the window gains focus

        public Action<Vector2>? OnWindowResize { get; set; } // When resizing
        public Action<Vector2>? OnWindowEndResize { get; set; } // Once the resizing is done
        public Action<Vector2>? OnWindowMove { get; set; } // When moving the window
        public Action<Vector2>? OnWindowEndMove { get; set; } // After moving the window
        public Action? DPIChanged { get; set; }

        public Action? OnWindowClose { get; set; } // When the window is closed
        public Action? OnWindowDestroy { get; set; } // When the window is destroyed

        // Reevaluated right before OnPreUpdate
        internal States.StateUpdateList StateUpdates { get; } = new();

        internal Action<char>? OnKeyboardInputTextReceived { get; set; } // When a character is typed in the window
        // internal Action<char>? OnKeyTyped { get; set; } // After a key has been typed
        internal Action<int>? OnKeyPressed { get; set; } // When a key is pressed
        internal Action<int>? OnKeyReleased { get; set; } // When a key is released

        public FWindowCallbacks(FWindow window)
        {
            this.window = new WeakReference<FWindow>(window);

            Window.LogicDispatcher.Invoke(() =>
            {
                // Drag Drop actions block the WM_MOUSEMOVE window message
                // This must be accounted for and fixed by manually invoking 
                // the callback and setting the client mouse poition to the correct one
                if (Window.DropTarget == null) throw new Exception("DropTarget does not exist");
                Window.DropTarget.dragOver += (x) =>
                {
                    Window.ClientMousePosition = Window.DropTarget.LastMouseDragPosition;
                    Window.Callbacks.OnMouseMove?.Invoke(Window.ClientMousePosition);
                };

                OnPreUpdate += InteractiveSurface.CacheTopmostMouseAction;
                OnPreUpdate += InteractiveSurface.CacheTopmostMouseScroll;
                // OnPreUpdate += Objects.Compositor.CacheZOrderedListOfEverything;
            });
        }

        public void Dispose()
        {
            OnDragEnter = null;
            OnDragOver = null;
            OnDragDrop = null;
            OnDragLeave = null;

            ClientMouseAction = null;
            TrayMouseAction = null;

            OnMouseScroll = null;
            OnMouseMove = null;
            OnMouseLeft = null;

            OnBeginRender = null;
            OnEndRender = null;

            OnWindowBeforeDraw = null;
            OnWindowAfterDraw = null;

            StateUpdates.Clear();
            OnPostUpdate = null;
            OnPreUpdate = null;

            OnDevicesChanged = null;

            OnFocusLost = null;
            OnFocusGained = null;

            OnWindowResize = null;
            OnWindowEndResize = null;
            OnWindowMove = null;
            OnWindowEndMove = null;
            DPIChanged = null;

            OnWindowClose = null;
            OnWindowDestroy = null;

            OnKeyboardInputTextReceived = null;
            OnKeyPressed = null;
            OnKeyReleased = null;
        }
    }
}