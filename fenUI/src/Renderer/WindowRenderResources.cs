using System.Runtime.InteropServices;
using FenUISharp.Logging;
using FenUISharp.Mathematics;
using FenUISharp.Objects;
using SkiaSharp;
using Vortice.Direct3D12;
using Vortice.DirectComposition;
using Vortice.DXGI;

namespace FenUISharp
{
    public class WindowRenderResources : IDisposable
    {
        public FWindow Window { get; }
        public Action<SKCanvas>? DrawAction { get; set; }

        public IDCompositionTarget? DCompTarget { get; private set; }
        public IDCompositionVisual? RootVisual { get; private set; }
        public IDXGISwapChain3? SwapChain { get; private set; }
        public IDXGISwapChain? TempSwap { get; private set; }

        // The device all of the resources below were created with. Null if it was lost and there is no new one yet
        private DirectCompositionContext? _dxcc;
        private int _failedRecoveries;
        private long _nextRecovery;
        private long _nextDeviceCheck;

        private bool HasDevice => _dxcc != null && _dxcc.IsDeviceValid();

        private IDCompositionDevice _dcompDevice = null!;
        private IDCompositionEffectGroup? _opacityEffect;
        private IDCompositionScaleTransform? _scaleTransform;
        private float? _opacity;
        private (Vector2 scale, Vector2 center)? _transform;
        private ID3D12CommandQueue? _commandQueue;
        private ID3D12CommandAllocator? _commandAllocator;
        private ID3D12GraphicsCommandList? _commandList;

        public GRContext? grContext { get; private set; }
        private GRD3DBackendContext? _backendContext;

        private ID3D12Fence? _fence;
        private AutoResetEvent? _fenceEvent;
        private ulong _fenceValue;

        private ID3D12Resource? _renderTarget;
        private GRD3DTextureResourceInfo? _resourceInfo;
        private GRBackendTexture? _backendTexture;
        private SKSurface? _surface;

        // Fetching them creates new COM wrappers, so keep them until the swap chain gets resized
        private readonly ID3D12Resource?[] _backBuffers = new ID3D12Resource?[2];

        public SKSurface? Surface => _surface;

        private int _width;
        private int _height;
        private bool _resourcesNeedRecreation = true;
        private readonly object _resourceLock = new();

        private int _resizeOverflowPadding = 350;
        private bool _wasResizing;
        private Vector2 _currentBufferSizeIncludingPad;

        internal enum ResizingMethod { Stretch, PerFrame, SmartSmoothing }
        internal ResizingMethod Method { get; set; } = ResizingMethod.SmartSmoothing;

        public Action? OnRebuildAdditionals { get; set; }
        public Action? OnDisposeAdditionals { get; set; }
        public Action<SKSurface>? OnFrameDone { get; set; }

        private List<FAdditionalSurface> _additionalSurfaces = new();

        /// <summary>
        /// Maximum bytes Skia may keep in its GPU resource caches. This budget is shared by all windows of the process
        /// </summary>
        public static long ResourceCacheLimitBytes { get; set; } = 96L * 1024 * 1024;

        /// <summary>
        /// Resources that have not been used for this long are purged from Skia's cache
        /// </summary>
        public static TimeSpan UnusedResourceLifetime { get; set; } = TimeSpan.FromSeconds(5);

        private long _frameCounter;
        private const int PurgeIntervalFrames = 120;
        private bool _trimRequested;

        public WindowRenderResources(FWindow window, Action<SKCanvas> drawAction)
        {
            Window = window;
            DrawAction = drawAction;
            Interlocked.Increment(ref FResourceCounter.winResourcesCount);

            // ClientSize is in logical (DPI scaled) units, the swap chain needs physical pixels like every later resize
            var clientSize = window.Shape.ClientSize;
            float pixelScale = window.WindowScale * window.Shape.WindowDPIScale;
            _width = Math.Max(1, (int)MathF.Round(clientSize.x * pixelScale));
            _height = Math.Max(1, (int)MathF.Round(clientSize.y * pixelScale));

            FLogger.Log<WindowRenderResources>($"Creating WindowRenderResources for window {window.hWnd}...");

            _dxcc = DirectCompositionContext.TryAcquire();
            if (_dxcc != null)
            {
                try { CreateDeviceResources(); }
                catch (Exception ex) when (!HasDevice)
                {
                    // The window catches up on it once there is a new device
                    FLogger.Error($"The graphics device was lost while creating a window: {ex.Message}");
                    ReleaseDevice();
                }
            }

            Window.Callbacks.OnWindowResize += OnWindowResize;
            Window.Callbacks.OnWindowEndResize += OnWindowEndResize;
            Window.Callbacks.DPIChanged += WindowDPIChanged;

            FLogger.Log<WindowRenderResources>("Done creating WindowRenderResources!");
        }

        private void CreateDeviceResources()
        {
            CreateCommandQueue();
            _backendContext = CreateBackendContext();
            grContext = SkiaDirectCompositionContext.CreateGrContext(_backendContext);

            _currentCacheLimit = 0;
            UpdateCacheLimit();
            CreateSwapChainAndDComp();
            CreateCommandObjects();
            InitFence();

            _resourcesNeedRecreation = true;
        }

        /// <summary>
        /// The device is lost if the graphics driver crashes, gets reset or updated. Everything created with it is useless then,
        /// so all of it is replaced as soon as a new device is available
        /// </summary>
        /// <returns>False if there is no usable device at the moment</returns>
        private bool EnsureDevice()
        {
            if (HasDevice) return true;

            if (_dxcc != null)
            {
                FLogger.Error($"The graphics device of window {Window.hWnd} was lost: {_dxcc.Device?.DeviceRemovedReason}");
                ReleaseDevice();
            }
            if (Environment.TickCount64 < _nextRecovery) return false;

            try
            {
                _dxcc = DirectCompositionContext.TryAcquire();
                if (_dxcc == null) return DelayRecovery();

                CreateDeviceResources();
                if (_opacity is float opacity) SetOpacity(opacity);
                if (_transform is var (scale, center)) SetTransformScale(scale, center);
            }
            catch (Exception ex)
            {
                FLogger.Error($"Failed to restore the graphics resources of window {Window.hWnd}: {ex.Message}");
                ReleaseDevice();
                return DelayRecovery();
            }

            _failedRecoveries = 0;
            _nextRecovery = Environment.TickCount64 + 500; // Don't restart all the time if it keeps getting lost
            FLogger.Log<WindowRenderResources>($"Restored the graphics resources of window {Window.hWnd}");
            Window.FullRedraw();
            return true;
        }

        private void ReleaseDevice()
        {
            ReleaseDeviceResources();
            _dxcc?.Release();
            _dxcc = null;
        }

        private bool DelayRecovery()
        {
            _nextRecovery = Environment.TickCount64 + Math.Min(2000, 100 << Math.Min(_failedRecoveries++, 5));
            return false;
        }

        /// <summary>
        /// A window that doesn't change isn't drawn either, so it wouldn't notice that its content is gone
        /// </summary>
        internal void CheckDevice()
        {
            if (_isDisposed || Environment.TickCount64 < _nextDeviceCheck || !Monitor.TryEnter(_resourceLock, 0)) return;
            try
            {
                _nextDeviceCheck = Environment.TickCount64 + 100;
                EnsureDevice();
            }
            finally { Monitor.Exit(_resourceLock); }
        }

        private void CreateCommandQueue()
        {
            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");
            var commandQueueDesc = new CommandQueueDescription(CommandListType.Direct);
            _commandQueue = dxcc.Device.CreateCommandQueue(commandQueueDesc);
        }

        private GRD3DBackendContext CreateBackendContext()
        {
            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");
            var adapter = dxcc.Adapter ?? throw new InvalidOperationException("Adapter is null");

            return new GRD3DBackendContext()
            {
                Device = dxcc.Device.NativePointer,
                Adapter = adapter.NativePointer,
                ProtectedContext = false,
                Queue = _commandQueue?.NativePointer
                    ?? throw new NullReferenceException("Native Pointer of Command Queue is null.")
            };
        }

        private void CreateSwapChainAndDComp()
        {
            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");
            var hWnd = Window.hWnd;

            FLogger.Log<WindowRenderResources>("Creating per-window DirectComposition device...");
            _dcompDevice = dxcc.CreateDCompDevice();

            FLogger.Log<WindowRenderResources>("Creating DComposition target for window...");
            var hr = _dcompDevice.CreateTargetForHwnd(hWnd, true, out IDCompositionTarget target);
            if (hr.Failure || target == null)
                throw new InvalidOperationException($"Failed to create DirectComposition target. HRESULT: {hr}");
            DCompTarget = target;

            FLogger.Log<WindowRenderResources>("Creating DComposition visual...");
            hr = _dcompDevice.CreateVisual(out IDCompositionVisual visual);
            if (hr.Failure || visual == null)
                throw new InvalidOperationException($"Failed to create DirectComposition visual. HRESULT: {hr}");
            RootVisual = visual;

            DCompTarget.SetRoot(RootVisual);

            FLogger.Log<WindowRenderResources>($"Creating swap chain with size {_width}x{_height}...");
            SwapChainDescription1 swapChainDesc = new()
            {
                Width = (uint)_width,
                Height = (uint)_height,
                Format = dxcc.ColorFormat,
                BufferCount = 2,
                BufferUsage = Usage.RenderTargetOutput,
                SampleDescription = new SampleDescription(1, 0),
                Scaling = Scaling.Stretch,
                SwapEffect = SwapEffect.FlipDiscard,
                AlphaMode = AlphaMode.Premultiplied
            };

            TempSwap = dxcc.Factory.CreateSwapChainForComposition(_commandQueue, swapChainDesc);
            SwapChain = TempSwap.QueryInterface<IDXGISwapChain3>();

            RootVisual?.SetContent(SwapChain);
            _dcompDevice.Commit();
        }

        /// <summary>
        /// Fades the finished content of the window. Done by the DWM, so nothing has to be rendered again
        /// </summary>
        internal void SetOpacity(float opacity)
        {
            _opacity = opacity;
            if (_isDisposed || RootVisual == null || !HasDevice) return;

            if (_opacityEffect == null)
            {
                _opacityEffect = _dcompDevice.CreateEffectGroup();
                RootVisual.SetEffect(_opacityEffect);
            }
            _opacityEffect.SetOpacity(opacity);
            _dcompDevice.Commit();
        }

        /// <summary>
        /// Scales the finished content of the window. Done by the DWM as well
        /// </summary>
        /// <param name="center">In physical pixels</param>
        internal void SetTransformScale(Vector2 scale, Vector2 center)
        {
            _transform = (scale, center);
            if (_isDisposed || RootVisual == null || !HasDevice) return;

            if (_scaleTransform == null)
            {
                _scaleTransform = _dcompDevice.CreateScaleTransform();
                RootVisual.SetTransform(_scaleTransform);
                RootVisual.SetBitmapInterpolationMode(BitmapInterpolationMode.Linear);
            }
            _scaleTransform.SetCenterX(center.x);
            _scaleTransform.SetCenterY(center.y);
            _scaleTransform.SetScaleX(scale.x);
            _scaleTransform.SetScaleY(scale.y);
            _dcompDevice.Commit();
        }

        private void CreateCommandObjects()
        {
            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");
            _commandAllocator = dxcc.Device.CreateCommandAllocator(CommandListType.Direct);
            _commandList = dxcc.Device.CreateCommandList<ID3D12GraphicsCommandList>(
                0, CommandListType.Direct, _commandAllocator, null
            );
            _commandList.Close();
        }

        private void InitFence()
        {
            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");
            _fence = dxcc.Device.CreateFence(0, FenceFlags.None);
            _fenceValue = 1;
            _fenceEvent = new AutoResetEvent(false);
        }

        private void WindowDPIChanged()
        {
            FLogger.Log<WindowRenderResources>($"New window DPI: {Window.Shape.WindowDPIScale}");
            PerformBufferResize(Window.Shape.Size);
            Window.Redraw();
        }

        private void OnWindowResize(Vector2 size)
        {
            if (!_wasResizing) OnResizeStart(size);
            _wasResizing = true;

            lock (_resourceLock)
            {
                if (Method == ResizingMethod.PerFrame)
                {
                    PerformBufferResize(size);
                }
                else if (Method == ResizingMethod.Stretch)
                {
                    ResizeWithStretch(size);
                    return;
                }
                else if (Method == ResizingMethod.SmartSmoothing)
                {
                    if (
                        size.x >= (_currentBufferSizeIncludingPad.x - 25) ||
                        size.y >= (_currentBufferSizeIncludingPad.y - 25)
                        )
                    {
                        _currentBufferSizeIncludingPad = size + new Vector2(_resizeOverflowPadding, _resizeOverflowPadding);
                        PerformBufferResize(_currentBufferSizeIncludingPad);
                        FLogger.Log<WindowRenderResources>("Resize including padding");
                    }
                }
            }
        }

        private void OnResizeStart(Vector2 size)
        {
            if (Method == ResizingMethod.SmartSmoothing)
                _currentBufferSizeIncludingPad = size;
        }

        private void OnWindowEndResize(Vector2 size)
        {
            _wasResizing = false;
            FLogger.Log<WindowRenderResources>("Resize using correct dimensions");
            PerformBufferResize(size);
        }

        private void ResizeWithStretch(Vector2 size)
        {
            if (_dcompDevice == null || RootVisual == null || !HasDevice || !Window.Procedure._isSizeMoving) return;

            int newWidth = (int)size.x;
            int newHeight = (int)size.y;

            float scaleX = (float)newWidth / (float)_width;
            float scaleY = (float)newHeight / (float)_height;

            using var transform = _dcompDevice.CreateScaleTransform();
            transform?.SetScaleX(scaleX);
            transform?.SetScaleY(scaleY);
            RootVisual?.SetTransform(transform);

            _dcompDevice.Commit();
        }

        private void PerformBufferResize(Vector2 size)
        {
            lock (_resourceLock)
            {
                int newW = (int)size.x;
                int newH = (int)size.y;
                if (_width == newW && _height == newH) return;
                FLogger.Log<WindowRenderResources>($"Resizing: {size}");

                _width = newW;
                _height = newH;

                // The new size is used once the device is back
                if (!HasDevice) return;

                try { ResizeBuffers(); }
                catch (Exception ex) when (!HasDevice)
                {
                    FLogger.Error($"The graphics device was lost while resizing: {ex.Message}");
                }
            }
        }

        private void ResizeBuffers()
        {
            lock (_resourceLock)
            {
                WaitForGpu();

                FLogger.Log<WindowRenderResources>($"Resizing DX resources: {_width}, {_height}");

                var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");

                ReleaseBackBuffers();
                DisposeRenderTarget();

                WaitForGpu();

                var hr = SwapChain?.ResizeBuffers(
                    2,
                    (uint)_width,
                    (uint)_height,
                    dxcc.ColorFormat,
                    SwapChainFlags.None
                );

                _resourcesNeedRecreation = true;
                EnsureResourcesCreated();

                // The additional surfaces don't depend on the window size and the GRContext stays the same, so they remain
                // valid. Rebuilding all of them made every object of the window render again on each resize step
                OnRebuildAdditionals?.Invoke();

                RootVisual?.SetContent(SwapChain);
                _dcompDevice.Commit();

                FLogger.Log<WindowRenderResources>($"Resize completed");
            }
        }

        private void EnsureResourcesCreated()
        {
            lock (_resourceLock)
            {
                if (!_resourcesNeedRecreation && _surface != null && HasDevice)
                    return;

                _resourcesNeedRecreation = false;
                CreateTextureAndSurface();
            }
        }

        private void CreateTextureAndSurface()
        {
            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");

            FLogger.Log<WindowRenderResources>("Recreating skia surface...");

            try
            {
                if (!HasDevice)
                    return;

                WaitForGpu();

                _surface?.Dispose();
                _surface = null;
                _backendTexture?.Dispose();
                _backendTexture = null;
                _resourceInfo?.Dispose();
                _resourceInfo = null;
                _renderTarget?.Dispose();
                _renderTarget = null;

                var resourceDescription = ResourceDescription.Texture2D(
                    Format.B8G8R8A8_UNorm,
                    (uint)_width,
                    (uint)_height,
                    1, 1, 1, 0,
                    ResourceFlags.AllowRenderTarget,
                    TextureLayout.Unknown
                );

                var clearValue = new ClearValue
                {
                    Format = Format.B8G8R8A8_UNorm,
                    Color = new Vortice.Mathematics.Color4(0, 0, 0, 0)
                };

                _renderTarget = dxcc.Device.CreateCommittedResource(
                    new HeapProperties(HeapType.Default),
                    HeapFlags.None,
                    resourceDescription,
                    ResourceStates.RenderTarget,
                    clearValue
                );

                if (_renderTarget == null)
                    throw new Exception("Failed to create persistent render target");

                _resourceInfo = new GRD3DTextureResourceInfo
                {
                    Resource = _renderTarget.NativePointer,
                    ResourceState = (int)ResourceStates.RenderTarget,
                    Format = (uint)Format.B8G8R8A8_UNorm,
                    SampleCount = 1,
                    LevelCount = 1,
                    SampleQualityPattern = 0,
                    Protected = false
                };

                _backendTexture = new GRBackendTexture(_width, _height, _resourceInfo);

                _surface = SKSurface.Create(grContext, _backendTexture, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888);

                if (_surface == null)
                    throw new Exception("Failed to create Skia surface");

                _surface.Canvas.Clear(SKColors.Transparent);
                _surface.Canvas.Flush();

                Window.Redraw();
            }
            catch (Exception ex)
            {
                FLogger.Error($"Failed to create texture and surface: {ex.Message}");
                DisposeRenderTarget();
                _resourcesNeedRecreation = true;
                throw;
            }
        }

        public void Draw()
        {
            if (_isDisposed) return;

            if (!Monitor.TryEnter(_resourceLock, 0))
                return;

            try
            {
                if (!EnsureDevice()) return;

                if (_resourcesNeedRecreation)
                {
                    EnsureResourcesCreated();
                    if (_resourcesNeedRecreation)
                        return;
                }

                // If the GPU hangs, Windows is about to reset it. The window stays dirty, so it's tried again
                if (!WaitForGpu() || _surface?.Canvas == null)
                    return;

                var canvas = _surface.Canvas;
                canvas.Save();

                try
                {
                    DrawAction?.Invoke(canvas);
                    OnFrameDone?.Invoke(_surface);
                }
                finally
                {
                    ClearBackdropLayers(); // Only if drawing was interrupted
                    canvas.Restore();
                }

                // Skia can't handle a lost device, it would crash the process
                if (!HasDevice)
                {
                    Window.Redraw();
                    return;
                }

                canvas.Flush();
                _surface.Flush();
                grContext?.Submit(false);

                if (SwapChain == null) throw new NullReferenceException("SwapChain null");
                uint bufferIndex = SwapChain.CurrentBackBufferIndex;
                var backBuffer = _backBuffers[bufferIndex] ??= SwapChain.GetBuffer<ID3D12Resource>(bufferIndex);

                _commandAllocator?.Reset();
                _commandList?.Reset(_commandAllocator, null);

                var barriers = new ResourceBarrier[]
                {
                    ResourceBarrier.BarrierTransition(
                        _renderTarget,
                        ResourceStates.RenderTarget,
                        ResourceStates.CopySource),
                    ResourceBarrier.BarrierTransition(
                        backBuffer,
                        ResourceStates.Present,
                        ResourceStates.CopyDest)
                };

                _commandList?.ResourceBarrier(barriers);
                _commandList?.CopyResource(backBuffer, _renderTarget);

                var backBarriers = new ResourceBarrier[]
                {
                    ResourceBarrier.BarrierTransition(
                        _renderTarget,
                        ResourceStates.CopySource,
                        ResourceStates.RenderTarget)
                };

                _commandList?.ResourceBarrier(backBarriers);
                _commandList?.Close();
                _commandQueue?.ExecuteCommandLists(new ID3D12CommandList[] { _commandList });

                _commandQueue?.Signal(_fence, ++_fenceValue);

                SwapChain.Present(1, PresentFlags.None);
                _dcompDevice.Commit();

                PurgeCachedResources();
            }
            catch (Exception ex)
            {
                FLogger.Error($"Exception in WindowRenderResources.Draw: {ex.Message}");

                // Without a device anything can fail, no matter what is being drawn
                if (HasDevice)
                    Window.LogicDispatcher.Invoke(() => Window.ExceptionHandler?.Invoke(ex));
                Window.Redraw(); // The frame is incomplete, try again
            }
            finally
            {
                Monitor.Exit(_resourceLock);
            }
        }

        /// <summary>
        /// Requests that all unlocked GPU resources (scratch textures, staging buffers, filter results)
        /// are released after the next frame. Call after large scene changes, e.g. swapping views.
        /// </summary>
        public void RequestTrim() => _trimRequested = true;

        /// <summary>
        /// Called once the window hasn't changed for some time. Releases everything that is only needed while drawing
        /// </summary>
        internal void TrimIdle()
        {
            if (_isDisposed || grContext == null || !Monitor.TryEnter(_resourceLock, 0)) return;
            try
            {
                WaitForGpu();
                grContext.PurgeUnlockedResources(false);
            }
            catch (Exception ex) { FLogger.Error($"Failed to trim GPU resources: {ex.Message}"); }
            finally { Monitor.Exit(_resourceLock); }
        }

        private long _currentCacheLimit;

        // A GRContext can't be shared between threads, so every window has its own cache. Split the budget between them,
        // but always leave enough for a few layers with the size of the window. Otherwise they'd be recreated every frame
        private void UpdateCacheLimit()
        {
            long limit = Math.Max(
                ResourceCacheLimitBytes / Math.Max(1, FResourceCounter.winResourcesCount),
                Math.Min(ResourceCacheLimitBytes, (long)_width * _height * 4 * 4));

            if (limit == _currentCacheLimit) return;
            _currentCacheLimit = limit;
            grContext?.SetResourceCacheLimit(limit);
        }

        private void ReleaseBackBuffers()
        {
            for (int i = 0; i < _backBuffers.Length; i++)
            {
                _backBuffers[i]?.Dispose();
                _backBuffers[i] = null;
            }
        }

        private void PurgeCachedResources()
        {
            if (grContext == null) return;
            UpdateCacheLimit();

            try
            {
                if (_trimRequested)
                {
                    _trimRequested = false;
                    grContext.Submit(false);
                    grContext.PurgeUnlockedResources(false);
                    return;
                }

                if (++_frameCounter % PurgeIntervalFrames == 0)
                    grContext.PurgeUnusedResources((long)UnusedResourceLifetime.TotalMilliseconds);
            }
            catch (Exception ex)
            {
                FLogger.Error($"Failed to purge GPU resources: {ex.Message}");
            }
        }

        /// <returns>False if the GPU didn't finish in time</returns>
        public bool WaitForGpu()
        {
            if (_commandQueue == null || _fence == null || _fenceEvent == null) return true;
            _commandQueue.Signal(_fence, ++_fenceValue);

            long timeout = Environment.TickCount64 + 1000;
            while (_fence.CompletedValue < _fenceValue)
            {
                _fence.SetEventOnCompletion(_fenceValue, _fenceEvent);

                // The event might still be set by an earlier wait that timed out
                if (!_fenceEvent.WaitOne((int)Math.Max(0, timeout - Environment.TickCount64)))
                {
                    FLogger.Error($"GPU TIMEOUT! DeviceRemovedReason: {_dxcc?.Device?.DeviceRemovedReason}");
                    return false;
                }
            }
            return true;
        }

        #region Backdrop layers

        private sealed record BackdropLayer(SKSurface Surface, SKRectI Region, SKPointI Origin, SKCanvas Parent, SKPaint Paint, SKRect? Bounds);
        private readonly List<BackdropLayer> _backdropLayers = new();

        /// <summary>
        /// The canvas everything has to be drawn to while a backdrop layer is open
        /// </summary>
        internal SKCanvas? BackdropLayerCanvas => _backdropLayers.Count > 0 ? _backdropLayers[^1].Surface.Canvas : null;
        internal int BackdropLayerCount => _backdropLayers.Count;

        /// <summary>
        /// Replaces SKCanvas.SaveLayer for objects containing glass or blur. The content of a normal layer can't be read before it
        /// is finished, so those would only see what is behind the whole layer. This one is a surface, which can be read at any time
        /// </summary>
        /// <param name="bounds">In the coordinates of the canvas. Only what's inside is visible</param>
        /// <param name="spread">How far the paint smears the content, in the coordinates of the canvas</param>
        /// <returns>False if a normal layer has to be used</returns>
        internal bool BeginBackdropLayer(UIObject owner, SKCanvas canvas, SKPaint paint, SKRect? bounds = null, float spread = 0)
        {
            if (grContext == null || !HasDevice || !owner.HasBackdropDescendants()) return false;

            int reach = (int)MathF.Ceiling(spread * canvas.TotalMatrix.MapRadius(1));
            var region = canvas.DeviceClipBounds;
            region.Inflate(reach, reach);

            var parentOrigin = _backdropLayers.Count > 0 ? _backdropLayers[^1].Origin : new SKPointI();
            region = SKRectI.Intersect(region, SKRectI.Create(-parentOrigin.X, -parentOrigin.Y, _width, _height));
            if (region.Width <= 0 || region.Height <= 0) return false;

            var surface = SKSurface.Create(grContext, true, new SKImageInfo(region.Width, region.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
            if (surface == null) return false;

            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.SetMatrix(SKMatrix.Concat(SKMatrix.CreateTranslation(-region.Left, -region.Top), canvas.TotalMatrix));

            _backdropLayers.Add(new(surface, region, new(parentOrigin.X + region.Left, parentOrigin.Y + region.Top), canvas, paint.Clone(), bounds));
            return true;
        }

        internal void EndBackdropLayer()
        {
            if (_backdropLayers.Count == 0) return;
            var layer = _backdropLayers[^1];
            _backdropLayers.RemoveAt(_backdropLayers.Count - 1);

            using var surface = layer.Surface;
            using var paint = layer.Paint;
            using var image = surface.Snapshot();

            // The effects of the paint use the matrix at the time the layer is created
            int save = layer.Bounds is SKRect bounds ? layer.Parent.SaveLayer(bounds, paint) : layer.Parent.SaveLayer(paint);
            layer.Parent.SetMatrix(SKMatrix.Identity);
            layer.Parent.DrawImage(image, layer.Region.Left, layer.Region.Top);
            layer.Parent.RestoreToCount(save);
        }

        private void ClearBackdropLayers()
        {
            foreach (var layer in _backdropLayers)
            {
                layer.Paint.Dispose();
                layer.Surface.Dispose();
            }
            _backdropLayers.Clear();
        }

        /// <summary>
        /// Returns what has been drawn below an object so far, including the content of parents which are translucent, blurred or fading.
        /// Stays on the GPU and only copies the requested area. Use it together with <see cref="UIObject.SetBackdropDependency"/>
        /// while drawing, there is no usable content at any other time
        /// </summary>
        /// <param name="region">In pixels of the canvas the object is drawn to. Is reduced to the part that is inside of the window</param>
        public SKImage? CaptureBackdrop(ref SKRectI region)
        {
            lock (_resourceLock)
            {
                if (_surface == null || grContext == null || !HasDevice) return null;

                var origin = _backdropLayers.Count > 0 ? _backdropLayers[^1].Origin : new SKPointI();
                region = SKRectI.Intersect(region, SKRectI.Create(-origin.X, -origin.Y, _width, _height));
                if (region.Width <= 0 || region.Height <= 0) return null;

                var area = region;
                area.Offset(origin);
                if (_backdropLayers.Count == 0) return _surface.Snapshot(area);

                using var target = SKSurface.Create(grContext, true, new SKImageInfo(area.Width, area.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                if (target == null) return null;

                target.Canvas.Clear(SKColors.Transparent);
                using (var window = _surface.Snapshot(area)) target.Canvas.DrawImage(window, 0, 0);
                DrawBackdropLayers(target.Canvas, area);
                return target.Snapshot();
            }
        }

        // The canvas has to be in pixels, starting at the top left corner of the area
        private void DrawBackdropLayers(SKCanvas canvas, SKRectI area)
        {
            foreach (var layer in _backdropLayers)
            {
                var part = SKRectI.Intersect(area, SKRectI.Create(layer.Origin.X, layer.Origin.Y, layer.Region.Width, layer.Region.Height));
                if (part.Width <= 0 || part.Height <= 0) continue;

                using var image = layer.Surface.Snapshot(SKRectI.Create(part.Left - layer.Origin.X, part.Top - layer.Origin.Y, part.Width, part.Height));
                canvas.DrawImage(image, part.Left - area.Left, part.Top - area.Top);
            }
        }

        #endregion

        public SKImage? CaptureWindowRegion(SKRect region, float quality)
        {
            lock (_resourceLock)
            {
                if (_surface == null || grContext == null || !HasDevice)
                    return null;

                try
                {
                    var src = SKRectI.Intersect(
                        new SKRectI((int)region.Left, (int)region.Top, (int)region.Right, (int)region.Bottom),
                        new SKRectI(0, 0, _width, _height));
                    if (src.Width <= 0 || src.Height <= 0)
                        return null;

                    quality = RMath.Clamp(quality, 0.01f, 1f);
                    int w = Math.Max(1, (int)(src.Width * quality));
                    int h = Math.Max(1, (int)(src.Height * quality));

                    // Stay on the GPU. Previously this drew a GPU snapshot into a raster surface, which forced a
                    // GPU->CPU readback (readback heap) and a CPU->GPU upload (upload heap) of a brand-new image
                    // every frame. Both live in CPU-visible memory and pile up in Skia's resource cache.
                    // Budgeted Skia surfaces are recycled as scratch textures instead.
                    using var snapshot = _surface.Snapshot();
                    using var target = SKSurface.Create(grContext, true, new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
                    if (snapshot == null || target == null)
                        return null;

                    target.Canvas.Clear(SKColors.Transparent);
                    target.Canvas.DrawImage(snapshot, SKRect.Create(src.Left, src.Top, src.Width, src.Height), SKRect.Create(0, 0, w, h),
                        SkiaDirectCompositionContext.SamplingOptions, null);

                    if (_backdropLayers.Count > 0)
                    {
                        target.Canvas.Scale((float)w / src.Width, (float)h / src.Height);
                        DrawBackdropLayers(target.Canvas, src);
                    }

                    return target.Snapshot();
                }
                catch (Exception ex)
                {
                    FLogger.Error($"Error capturing window region: {ex.Message}");
                    return null;
                }
            }
        }

        public FAdditionalSurface CreateAdditional(SKImageInfo info)
        {
            var parts = CreateAdditionalParts(info);
            var additionalSurface = new FAdditionalSurface(parts.Item1, parts.Item2, parts.Item3, parts.Item4, info) { Owner = this };
            _additionalSurfaces.Add(additionalSurface);
            return additionalSurface;
        }

        internal (SKSurface, ID3D12Resource, GRD3DTextureResourceInfo, GRBackendTexture, SKImageInfo) CreateAdditionalParts(SKImageInfo info)
        {
            if (_isDisposed)
                throw new InvalidOperationException("CreateAdditional was called but devices were already disposed.");

            if (grContext == null || !HasDevice)
                throw new InvalidOperationException("GRContext is not initialized or device is invalid.");

            var dxcc = _dxcc ?? throw new InvalidOperationException("The graphics device was lost.");
            var device = dxcc.Device;
            if (device == null)
                throw new InvalidOperationException("D3D12 Device is null");

            var texDesc = new ResourceDescription
            {
                Dimension = ResourceDimension.Texture2D,
                Alignment = 0,
                Width = (ulong)info.Width,
                Height = (uint)info.Height,
                DepthOrArraySize = 1,
                MipLevels = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Layout = TextureLayout.Unknown,
                Flags = ResourceFlags.AllowRenderTarget
            };

            var clearValue = new ClearValue
            {
                Format = Format.B8G8R8A8_UNorm,
                Color = new Vortice.Mathematics.Color4(0, 0, 0, 0)
            };

            var texture = device.CreateCommittedResource(
                new HeapProperties(HeapType.Default),
                HeapFlags.None,
                texDesc,
                ResourceStates.RenderTarget,
                clearValue
            );

            var resourceInfo = new GRD3DTextureResourceInfo
            {
                Resource = texture?.NativePointer ?? throw new NullReferenceException("Texture is null"),
                ResourceState = (int)ResourceStates.RenderTarget,
                Format = (int)Format.B8G8R8A8_UNorm,
                SampleCount = 1,
                LevelCount = 1,
                SampleQualityPattern = 0,
                Protected = false
            };

            var backendTex = new GRBackendTexture(info.Width, info.Height, resourceInfo);

            var surface = SKSurface.Create(grContext, backendTex, GRSurfaceOrigin.TopLeft, info.ColorType);

            return (surface, texture, resourceInfo, backendTex, info);
        }

        private void DisposeRenderTarget()
        {
            FLogger.Log<WindowRenderResources>("Disposing render target...");

            if (HasDevice)
            {
                _surface?.Canvas?.Flush();
                _surface?.Flush();
                grContext?.Flush();
                grContext?.Submit(true);
            }

            _surface?.Dispose();
            _surface = null;
            _backendTexture?.Dispose();
            _backendTexture = null;
            _resourceInfo?.Dispose();
            _resourceInfo = null;
            _renderTarget?.Dispose();
            _renderTarget = null;

            _resourcesNeedRecreation = true;
        }

        public void DisposeSurface(FAdditionalSurface surface)
        {
            if (!surface._disposed)
                surface.Dispose();
            _additionalSurfaces?.Remove(surface);
        }

        /// <summary>
        /// Releases everything that belongs to the device. Works with a lost or only partially used device too
        /// </summary>
        private void ReleaseDeviceResources()
        {
            // There's nothing left that Skia could use to clean up, so it must not even try
            bool isLost = !HasDevice;
            if (isLost) grContext?.AbandonContext(false);

            // Notify all FAdditionalSurface objects to clean up their resources
            OnDisposeAdditionals?.Invoke();
            _additionalSurfaces.ToList().ForEach(x => x.Dispose());
            _additionalSurfaces.Clear();

            if (!isLost)
            {
                try { WaitForGpu(); } catch { }
            }

            try { DisposeRenderTarget(); }
            catch { FLogger.Error("DisposeRenderTarget failed, continuing cleanup..."); }

            try { ReleaseBackBuffers(); } catch { }

            if (grContext != null)
            {
                try
                {
                    if (HasDevice)
                    {
                        grContext.Submit(true);
                        grContext.PurgeUnlockedResources(false);
                        grContext.AbandonContext(true);
                    }
                    else if (!isLost) grContext.AbandonContext(false);
                }
                catch (Exception ex) { FLogger.Error($"Failed to release GRContext resources: {ex.Message}"); }

                try { grContext.Dispose(); }
                catch { SkiaDirectCompositionContext.DisposeGrContextSafely(grContext, _backendContext); }
                grContext = null;
            }

            try { _commandAllocator?.Dispose(); } catch { }
            _commandAllocator = null;
            try { _commandList?.Dispose(); } catch { }
            _commandList = null;

            try { _fenceEvent?.Set(); } catch { }
            try { _fenceEvent?.Dispose(); } catch { }
            _fenceEvent = null;
            try { _fence?.Dispose(); } catch { }
            _fence = null;

            // Clear DComp references before disposal so the composition tree
            // properly releases its references to child objects
            try
            {
                if (DCompTarget != null)
                    DCompTarget.SetRoot(null);
                if (RootVisual != null)
                    RootVisual.SetContent(null);
                if (_dcompDevice != null)
                    _dcompDevice.Commit();
            }
            catch { }

            try { SwapChain?.Dispose(); } catch { }
            SwapChain = null;

            try { TempSwap?.Dispose(); } catch { }
            TempSwap = null;

            try { _opacityEffect?.Dispose(); } catch { }
            _opacityEffect = null;
            try { _scaleTransform?.Dispose(); } catch { }
            _scaleTransform = null;
            try { RootVisual?.Dispose(); } catch { }
            RootVisual = null;
            try { DCompTarget?.Dispose(); } catch { }
            DCompTarget = null;

            try { _dcompDevice?.Dispose(); } catch { }
            _dcompDevice = null!;

            try { _commandQueue?.Dispose(); } catch { }
            _commandQueue = null;

            try { _backendContext?.Dispose(); } catch { }
            _backendContext = null;
        }

        private bool _isDisposed;

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            Interlocked.Decrement(ref FResourceCounter.winResourcesCount);

            FLogger.Log<WindowRenderResources>($"Disposing WindowRenderResources for {Window.hWnd}...");

            // Use a timeout to avoid deadlock if the logic thread is still rendering
            if (!Monitor.TryEnter(_resourceLock, TimeSpan.FromSeconds(2)))
            {
                FLogger.Error("Timeout waiting for resource lock during WindowRenderResources.Dispose");
            }

            try
            {

                var wr = Window.RenderResources;
                if (ReferenceEquals(wr, this)) Window.RenderResources = null!;

                ReleaseDevice();
                OnDisposeAdditionals = null;
                OnRebuildAdditionals = null;

                DrawAction = null;

                // Unsubscribe from window callbacks to prevent lingering references
                try
                {
                    Window.Callbacks.OnWindowResize -= OnWindowResize;
                    Window.Callbacks.OnWindowEndResize -= OnWindowEndResize;
                    Window.Callbacks.DPIChanged -= WindowDPIChanged;
                }
                catch { }

                FLogger.Log<WindowRenderResources>($"Done disposing WindowRenderResources for {Window.hWnd}!");
            }
            catch (Exception e)
            {
                FLogger.Error($"WindowRenderResources.Dispose partial failure: {e}");
            }
            finally
            {
                if (Monitor.IsEntered(_resourceLock))
                    Monitor.Exit(_resourceLock);
            }
        }
    }
}
