using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SkiaSharp;
using Windows.Graphics;
using Windows.Graphics.Effects;

namespace FenUISharp.Backdrop
{
    /// <summary>
    /// Windows.UI.Composition only accepts effects and paths as native COM objects, which usually come from Win2D.
    /// These are the few objects fenUI needs, implemented by hand to avoid the additional (native) dependency
    /// </summary>
    internal static unsafe class CompositionInterop
    {
        private const int S_OK = 0;
        private const int E_NOTIMPL = unchecked((int)0x80004001);
        private const int E_NOINTERFACE = unchecked((int)0x80004002);
        private const int E_INVALIDARG = unchecked((int)0x80070057);

        private static readonly Guid IID_IUnknown = new("00000000-0000-0000-C000-000000000046");
        private static readonly Guid IID_IInspectable = new("AF86E2E0-B12D-4C6A-9C5A-D7AA65101E90");
        private static readonly Guid IID_IAgileObject = new("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90");
        private static readonly Guid IID_IGraphicsEffectSource = new("2D8F9DDC-4339-4EB9-9216-F9DEB75658A2");
        private static readonly Guid IID_IGraphicsEffect = new("CB51C0CE-8FE6-4636-B202-861FAA07D8F3");
        private static readonly Guid IID_IGraphicsEffectD2D1Interop = new("2FC57384-A068-44D7-A331-30982FCF7177");
        private static readonly Guid IID_IGeometrySource2D = new("CAFF7902-670C-4181-A624-DA977203B845");
        private static readonly Guid IID_IGeometrySource2DInterop = new("0657AF73-53FD-47CF-84FF-C8492D2A80A3");
        private static readonly Guid IID_IPropertyValueStatics = new("629BDBC8-D932-4FF4-96B9-8D96C5C1E858");
        private static readonly Guid IID_IPropertyValue = new("4BD682DD-7554-40E9-9A9B-82654EDE7E62");
        private static readonly Guid IID_ID2D1Factory = new("06152247-6F50-465A-9245-118BFD3B6007");

        private static readonly Guid CLSID_GaussianBlur = new("1FEB6D69-2FE6-4AC9-8C58-1D7F93E7A6A5");
        private static readonly Guid CLSID_ColorMatrix = new("921F03D6-641C-47DF-852D-B4BB6153AE11");

        #region Public surface

        /// <summary>
        /// A gaussian blur. The blur amount can be changed on the resulting brush using "{name}.BlurAmount"
        /// </summary>
        public static IGraphicsEffect CreateBlur(string name, float amount, IGraphicsEffectSource source)
            => ToEffect(new EffectObject(name, CLSID_GaussianBlur, source, "BlurAmount",
                amount, 1u /* Balanced */, 1u /* Hard border */));

        /// <param name="matrix">5x4 matrix in the D2D layout (one row per input channel)</param>
        public static IGraphicsEffect CreateColorMatrix(string name, float[] matrix, IGraphicsEffectSource source)
            => ToEffect(new EffectObject(name, CLSID_ColorMatrix, source, null,
                matrix, 1u /* Premultiplied */, true /* Clamp */));

        public static IGeometrySource2D CreateGeometry(SKPath path)
        {
            IntPtr ptr = Allocate(new GeometryObject(CreatePathGeometry(path)), _geometryVtable, _geometryInteropVtable);
            try { return WinRT.MarshalInterface<IGeometrySource2D>.FromAbi(ptr); }
            finally { Release(ptr); }
        }

        private static IGraphicsEffect ToEffect(EffectObject effect)
        {
            IntPtr ptr = Allocate(effect, _effectVtable, _effectInteropVtable);
            try { return WinRT.MarshalInterface<IGraphicsEffect>.FromAbi(ptr); }
            finally { Release(ptr); }
        }

        #endregion

        #region COM object layout

        // Both interfaces of an object are pointers to one of the two vtable fields
        [StructLayout(LayoutKind.Sequential)]
        private struct ComObject
        {
            public IntPtr* Vtable;
            public IntPtr* InteropVtable;
            public IntPtr Target; // GCHandle of the managed implementation
            public int RefCount;
        }

        private abstract class ComTarget
        {
            public abstract bool IsMain(in Guid iid);
            public abstract bool IsInterop(in Guid iid);
            public virtual void Destroy() { }
        }

        private sealed class EffectObject(string name, Guid id, IGraphicsEffectSource source, string? namedProperty, params object[] properties) : ComTarget
        {
            public string Name = name;
            public readonly Guid Id = id;
            public readonly IGraphicsEffectSource Source = source;
            public readonly string? NamedProperty = namedProperty; // Always the property at index 0
            public readonly object[] Properties = properties;

            public override bool IsMain(in Guid iid) => iid == IID_IGraphicsEffect || iid == IID_IGraphicsEffectSource;
            public override bool IsInterop(in Guid iid) => iid == IID_IGraphicsEffectD2D1Interop;
        }

        private sealed class GeometryObject(IntPtr geometry) : ComTarget
        {
            public readonly IntPtr Geometry = geometry;

            public override bool IsMain(in Guid iid) => iid == IID_IGeometrySource2D;
            public override bool IsInterop(in Guid iid) => iid == IID_IGeometrySource2DInterop;
            public override void Destroy() => Marshal.Release(Geometry);
        }

        private static readonly IntPtr* _effectVtable = CreateVtable(
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&QueryInterface,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&AddRef,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&ReleaseMain,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr*, int>)&GetIids,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&GetRuntimeClassName,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, int*, int>)&GetTrustLevel,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&GetName,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)&PutName);

        // Shares the first 6 slots, IGeometrySource2D doesn't have any methods
        private static readonly IntPtr* _geometryVtable = _effectVtable;

        private static readonly IntPtr* _effectInteropVtable = CreateVtable(
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&QueryInterfaceInterop,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&AddRefInterop,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&ReleaseInterop,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, int>)&GetEffectId,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, char*, uint*, int*, int>)&GetNamedPropertyMapping,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)&GetPropertyCount,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)&GetProperty,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)&GetSource,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)&GetSourceCount);

        private static readonly IntPtr* _geometryInteropVtable = CreateVtable(
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&QueryInterfaceInterop,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&AddRefInterop,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint>)&ReleaseInterop,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&GetGeometry,
            (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)&TryGetGeometryUsingFactory);

        private static IntPtr* CreateVtable(params IntPtr[] functions)
        {
            var table = (IntPtr*)NativeMemory.Alloc((nuint)functions.Length, (nuint)sizeof(IntPtr)); // Lives as long as the process
            for (int i = 0; i < functions.Length; i++) table[i] = functions[i];
            return table;
        }

        private static IntPtr Allocate(ComTarget target, IntPtr* vtable, IntPtr* interopVtable)
        {
            var obj = (ComObject*)NativeMemory.Alloc((nuint)sizeof(ComObject));
            obj->Vtable = vtable;
            obj->InteropVtable = interopVtable;
            obj->Target = GCHandle.ToIntPtr(GCHandle.Alloc(target));
            obj->RefCount = 1;
            return (IntPtr)obj;
        }

        private static IntPtr FromInterop(IntPtr self) => self - sizeof(IntPtr);
        private static T Target<T>(IntPtr obj) where T : ComTarget => (T)GCHandle.FromIntPtr(((ComObject*)obj)->Target).Target!;

        private static int Query(IntPtr obj, Guid* iid, IntPtr* result)
        {
            var target = Target<ComTarget>(obj);

            if (*iid == IID_IUnknown || *iid == IID_IInspectable || *iid == IID_IAgileObject || target.IsMain(*iid)) *result = obj;
            else if (target.IsInterop(*iid)) *result = obj + sizeof(IntPtr);
            else
            {
                *result = IntPtr.Zero;
                return E_NOINTERFACE;
            }

            Interlocked.Increment(ref ((ComObject*)obj)->RefCount);
            return S_OK;
        }

        private static uint Release(IntPtr ptr)
        {
            var obj = (ComObject*)ptr;
            int count = Interlocked.Decrement(ref obj->RefCount);
            if (count == 0)
            {
                var handle = GCHandle.FromIntPtr(obj->Target);
                (handle.Target as ComTarget)?.Destroy();
                handle.Free();
                NativeMemory.Free(obj);
            }
            return (uint)count;
        }

        #endregion

        #region IUnknown & IInspectable

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterface(IntPtr self, Guid* iid, IntPtr* result) => Query(self, iid, result);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRef(IntPtr self) => (uint)Interlocked.Increment(ref ((ComObject*)self)->RefCount);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ReleaseMain(IntPtr self) => Release(self);

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int QueryInterfaceInterop(IntPtr self, Guid* iid, IntPtr* result) => Query(FromInterop(self), iid, result);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint AddRefInterop(IntPtr self) => (uint)Interlocked.Increment(ref ((ComObject*)FromInterop(self))->RefCount);
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint ReleaseInterop(IntPtr self) => Release(FromInterop(self));

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetIids(IntPtr self, uint* count, IntPtr* iids) { *count = 0; *iids = IntPtr.Zero; return S_OK; }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetRuntimeClassName(IntPtr self, IntPtr* name) { *name = IntPtr.Zero; return S_OK; }
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetTrustLevel(IntPtr self, int* level) { *level = 0; return S_OK; }

        #endregion

        #region IGraphicsEffect & IGraphicsEffectD2D1Interop

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetName(IntPtr self, IntPtr* name)
        {
            string value = Target<EffectObject>(self).Name;
            return WindowsCreateString(value, value.Length, out *name);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int PutName(IntPtr self, IntPtr name)
        {
            char* buffer = WindowsGetStringRawBuffer(name, out uint length);
            Target<EffectObject>(self).Name = new string(buffer, 0, (int)length);
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetEffectId(IntPtr self, Guid* id) { *id = Target<EffectObject>(FromInterop(self)).Id; return S_OK; }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetNamedPropertyMapping(IntPtr self, char* name, uint* index, int* mapping)
        {
            var effect = Target<EffectObject>(FromInterop(self));
            if (effect.NamedProperty == null || new string(name) != effect.NamedProperty) return E_INVALIDARG;

            *index = 0;
            *mapping = 1; // GRAPHICS_EFFECT_PROPERTY_MAPPING_DIRECT
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetPropertyCount(IntPtr self, uint* count) { *count = (uint)Target<EffectObject>(FromInterop(self)).Properties.Length; return S_OK; }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetProperty(IntPtr self, uint index, IntPtr* value)
        {
            *value = IntPtr.Zero;
            try
            {
                var properties = Target<EffectObject>(FromInterop(self)).Properties;
                if (index >= properties.Length) return E_INVALIDARG;
                *value = CreatePropertyValue(properties[index]);
                return S_OK;
            }
            catch (Exception e) { return e.HResult; }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetSource(IntPtr self, uint index, IntPtr* source)
        {
            *source = IntPtr.Zero;
            if (index != 0) return E_INVALIDARG;
            try
            {
                *source = WinRT.MarshalInterface<IGraphicsEffectSource>.FromManaged(Target<EffectObject>(FromInterop(self)).Source);
                return S_OK;
            }
            catch (Exception e) { return e.HResult; }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetSourceCount(IntPtr self, uint* count) { *count = 1; return S_OK; }

        #endregion

        #region IGeometrySource2DInterop

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int GetGeometry(IntPtr self, IntPtr* geometry)
        {
            *geometry = Target<GeometryObject>(FromInterop(self)).Geometry;
            Marshal.AddRef(*geometry);
            return S_OK;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int TryGetGeometryUsingFactory(IntPtr self, IntPtr factory, IntPtr* geometry) { *geometry = IntPtr.Zero; return E_NOTIMPL; }

        #endregion

        #region Property values

        private static IntPtr CreatePropertyValue(object value)
        {
            const string className = "Windows.Foundation.PropertyValue";

            Marshal.ThrowExceptionForHR(WindowsCreateString(className, className.Length, out IntPtr hstring));
            IntPtr factory;
            try { Marshal.ThrowExceptionForHR(RoGetActivationFactory(hstring, IID_IPropertyValueStatics, out factory)); }
            finally { WindowsDeleteString(hstring); }

            try
            {
                var vtable = *(IntPtr**)factory;
                IntPtr inspectable;
                int hr;

                switch (value)
                {
                    case uint v:
                        hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)vtable[11])(factory, v, &inspectable);
                        break;
                    case float v:
                        hr = ((delegate* unmanaged[Stdcall]<IntPtr, float, IntPtr*, int>)vtable[14])(factory, v, &inspectable);
                        break;
                    case bool v:
                        hr = ((delegate* unmanaged[Stdcall]<IntPtr, byte, IntPtr*, int>)vtable[17])(factory, v ? (byte)1 : (byte)0, &inspectable);
                        break;
                    case float[] v:
                        fixed (float* data = v)
                            hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, float*, IntPtr*, int>)vtable[33])(factory, (uint)v.Length, data, &inspectable);
                        break;
                    default:
                        throw new NotSupportedException($"Property type {value.GetType()} is not supported");
                }
                Marshal.ThrowExceptionForHR(hr);

                try
                {
                    Marshal.ThrowExceptionForHR(Marshal.QueryInterface(inspectable, in IID_IPropertyValue, out IntPtr result));
                    return result;
                }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(factory); }
        }

        #endregion

        #region Direct2D geometry

        private static readonly Lazy<IntPtr> _d2dFactory = new(() =>
        {
            Marshal.ThrowExceptionForHR(D2D1CreateFactory(1 /* Multi threaded */, IID_ID2D1Factory, IntPtr.Zero, out IntPtr factory));
            return factory;
        });

        private static IntPtr CreatePathGeometry(SKPath path)
        {
            IntPtr factory = _d2dFactory.Value;

            IntPtr geometry;
            Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(IntPtr**)factory)[10])(factory, &geometry));

            try
            {
                IntPtr openedSink;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)(*(IntPtr**)geometry)[17])(geometry, &openedSink));
                IntPtr sink = openedSink;
                try
                {
                    var vtable = *(IntPtr**)sink;
                    var setFillMode = (delegate* unmanaged[Stdcall]<IntPtr, int, void>)vtable[3];
                    var beginFigure = (delegate* unmanaged[Stdcall]<IntPtr, SKPoint, int, void>)vtable[5];
                    var addLines = (delegate* unmanaged[Stdcall]<IntPtr, SKPoint*, uint, void>)vtable[6];
                    var addBeziers = (delegate* unmanaged[Stdcall]<IntPtr, SKPoint*, uint, void>)vtable[7];
                    var endFigure = (delegate* unmanaged[Stdcall]<IntPtr, int, void>)vtable[8];
                    var close = (delegate* unmanaged[Stdcall]<IntPtr, int>)vtable[9];

                    setFillMode(sink, path.FillType == SKPathFillType.EvenOdd ? 0 : 1);

                    bool isOpen = false;
                    var bezier = stackalloc SKPoint[3];
                    var points = new SKPoint[4];

                    void AddQuad(SKPoint from, SKPoint control, SKPoint to)
                    {
                        bezier[0] = new(from.X + (control.X - from.X) * 2 / 3, from.Y + (control.Y - from.Y) * 2 / 3);
                        bezier[1] = new(to.X + (control.X - to.X) * 2 / 3, to.Y + (control.Y - to.Y) * 2 / 3);
                        bezier[2] = to;
                        addBeziers(sink, bezier, 1);
                    }

                    using var iterator = path.CreateRawIterator();
                    SKPathVerb verb;
                    while ((verb = iterator.Next(points)) != SKPathVerb.Done)
                    {
                        switch (verb)
                        {
                            case SKPathVerb.Move:
                                if (isOpen) endFigure(sink, 1);
                                beginFigure(sink, points[0], 0 /* Filled */);
                                isOpen = true;
                                break;
                            case SKPathVerb.Line:
                                var to = points[1];
                                addLines(sink, &to, 1);
                                break;
                            case SKPathVerb.Quad:
                                AddQuad(points[0], points[1], points[2]);
                                break;
                            case SKPathVerb.Conic:
                                var quads = SKPath.ConvertConicToQuads(points[0], points[1], points[2], iterator.ConicWeight(), 1);
                                for (int i = 0; i + 2 < quads.Length; i += 2) AddQuad(quads[i], quads[i + 1], quads[i + 2]);
                                break;
                            case SKPathVerb.Cubic:
                                bezier[0] = points[1]; bezier[1] = points[2]; bezier[2] = points[3];
                                addBeziers(sink, bezier, 1);
                                break;
                            case SKPathVerb.Close:
                                if (isOpen) endFigure(sink, 1);
                                isOpen = false;
                                break;
                        }
                    }
                    if (isOpen) endFigure(sink, 1);

                    Marshal.ThrowExceptionForHR(close(sink));
                }
                finally { Marshal.Release(sink); }

                return geometry;
            }
            catch
            {
                Marshal.Release(geometry);
                throw;
            }
        }

        #endregion

        [DllImport("d2d1.dll")]
        private static extern int D2D1CreateFactory(int type, in Guid iid, IntPtr options, out IntPtr factory);
        [DllImport("combase.dll")]
        private static extern int RoGetActivationFactory(IntPtr className, in Guid iid, out IntPtr factory);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);
        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);
        [DllImport("combase.dll")]
        private static extern char* WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
    }
}
