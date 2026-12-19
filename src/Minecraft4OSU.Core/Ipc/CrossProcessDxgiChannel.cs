using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using Minecraft4OSU.Core.Jni;

#pragma warning disable CA1416

namespace Minecraft4OSU.Core.Ipc;

/// <summary>
///     跨进程 DXGI 共享纹理状态同步（64 字节 MMF）与 D3D11 NT Shared Handle COM 封装。
/// </summary>
public sealed unsafe class SharedDxgiStateChannel : IDisposable
{
    private const int HEADER_SIZE = 64;
    private const uint MAGIC = 0x4D434458; // "MCDX"
    private byte* _basePtr;
    private long _lastSeq;

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _view;

    public bool IsFrameConsumed
    {
        get
        {
            if (_basePtr == null) return true;
            var header = (DxgiStateHeader*)_basePtr;
            var seq = Volatile.Read(ref header->FrameSeq);
            return seq == 0 || Volatile.Read(ref header->ConsumedSeq) >= seq;
        }
    }

    public void Dispose()
    {
        if (_basePtr != null)
        {
            _view?.SafeMemoryMappedViewHandle.ReleasePointer();
            _basePtr = null;
        }

        _view?.Dispose();
        _view = null;
        _mmf?.Dispose();
        _mmf = null;
    }

    public static string GetStateMmfName(string sessionId, int generation)
    {
        return $"Minecraft4OSU_DxgiState_{sessionId}_{generation}";
    }

    public static SharedDxgiStateChannel CreateProducer(string sessionId, int generation)
    {
        var name = GetStateMmfName(sessionId, generation);
        var mmf = MemoryMappedFile.CreateOrOpen(name, HEADER_SIZE, MemoryMappedFileAccess.ReadWrite);
        var view = mmf.CreateViewAccessor(0, HEADER_SIZE, MemoryMappedFileAccess.ReadWrite);
        byte* ptr = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

        var header = (DxgiStateHeader*)ptr;
        header->Magic = MAGIC;
        header->Generation = generation;
        header->ReadySlot = -1;
        header->FrameSeq = 0;

        return new SharedDxgiStateChannel { _mmf = mmf, _view = view, _basePtr = ptr };
    }

    public static SharedDxgiStateChannel OpenConsumer(string sessionId, int generation)
    {
        var name = GetStateMmfName(sessionId, generation);
        var mmf = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
        var view = mmf.CreateViewAccessor(0, HEADER_SIZE, MemoryMappedFileAccess.ReadWrite);
        byte* ptr = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

        return new SharedDxgiStateChannel { _mmf = mmf, _view = view, _basePtr = ptr };
    }

    public void PublishReadySlot(int slot)
    {
        if (_basePtr == null) return;
        var header = (DxgiStateHeader*)_basePtr;
        Volatile.Write(ref header->ReadySlot, slot);
        Interlocked.Increment(ref header->FrameSeq);
    }

    public int TryAcquireReadySlot()
    {
        if (_basePtr == null) return -1;
        var header = (DxgiStateHeader*)_basePtr;
        if (header->Magic != MAGIC) return -1;

        var seq = Volatile.Read(ref header->FrameSeq);
        if (seq <= 0 || seq == _lastSeq)
            return -1;

        _lastSeq = seq;
        Volatile.Write(ref header->ConsumedSeq, seq);
        return Volatile.Read(ref header->ReadySlot);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiStateHeader
    {
        public uint Magic;
        public int Generation;
        public int ReadySlot;
        public int Reserved;
        public long FrameSeq;
        public long ConsumedSeq;
    }
}

public static unsafe class CrossProcessDxgiNative
{
    private const uint D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_SDK_VERSION = 7;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
    private const uint D3D11_RESOURCE_MISC_SHARED = 0x2;
    private const uint D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX = 0x100;
    private const uint D3D11_RESOURCE_MISC_SHARED_NTHANDLE = 0x800;
    private const uint DXGI_SHARED_RESOURCE_READ = 0x80000000;
    private const uint DXGI_SHARED_RESOURCE_WRITE = 1;
    private const uint D3D_DRIVER_TYPE_UNKNOWN = 0;

    private static readonly Guid IID_ID3D11Texture2D = new("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
    private static readonly Guid IID_ID3D11Device1 = new("A04BFB29-08EF-43D6-A49C-A9BDBDCBE686");
    private static readonly Guid IID_IDXGIResource1 = new("30961379-4609-4A41-998E-54FE567EE0C1");
    private static readonly Guid IID_IDXGIKeyedMutex = new("9D8E1289-D7B3-465F-8126-250E349AF85D");

    private static readonly Guid IID_IDXGIFactory1 = new("770AAE78-F26F-4DBA-A829-253C83D1B387");

    [DllImport("d3d11.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        uint driverType,
        IntPtr software,
        uint flags,
        uint* pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        IntPtr* ppDevice,
        uint* pFeatureLevel,
        IntPtr* ppImmediateContext);

    [DllImport("dxgi.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int CreateDXGIFactory1(Guid* riid, IntPtr* ppFactory);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr hObject);

    public static IntPtr CreateStandaloneD3D11Device()
    {
        CreateStandaloneD3D11DeviceAndContext(out var device, out var ctx);
        if (ctx != IntPtr.Zero)
            ReleaseCom(ctx);
        return device;
    }

    public static bool CreateStandaloneD3D11DeviceAndContext(out IntPtr device, out IntPtr context)
    {
        device = IntPtr.Zero;
        context = IntPtr.Zero;
        uint fl = 0;
        var levels = stackalloc uint[2] { 0xb100 /* 11_1 */, 0xb000 /* 11_0 */ };

        var dev = IntPtr.Zero;
        var ctx = IntPtr.Zero;
        var hr = D3D11CreateDevice(
            IntPtr.Zero,
            D3D_DRIVER_TYPE_HARDWARE,
            IntPtr.Zero,
            D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            levels,
            2,
            D3D11_SDK_VERSION,
            &dev,
            &fl,
            &ctx);

        if (hr < 0)
        {
            JvmHost.AppendLog($"[CrossProcessDxgi] D3D11CreateDevice failed: 0x{hr:X8}");
            return false;
        }

        device = dev;
        context = ctx;
        return true;
    }

    public static bool CreateD3D11DeviceForLuid(long targetLuid, out IntPtr device, out IntPtr context)
    {
        device = IntPtr.Zero;
        context = IntPtr.Zero;

        if (targetLuid != 0)
        {
            var factory = IntPtr.Zero;
            try
            {
                var iidFactory = IID_IDXGIFactory1;
                if (CreateDXGIFactory1(&iidFactory, &factory) >= 0 && factory != IntPtr.Zero)
                {
                    var facVtbl = *(void***)factory;
                    // IDXGIFactory1::EnumAdapters1 at vtable index 12
                    var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)facVtbl[12];
                    var levels = stackalloc uint[2] { 0xb100, 0xb000 };
                    for (uint idx = 0;; idx++)
                    {
                        var adapter = IntPtr.Zero;
                        if (enumAdapters1(factory, idx, &adapter) < 0 || adapter == IntPtr.Zero)
                            break;

                        try
                        {
                            var adpVtbl = *(void***)adapter;
                            // IDXGIAdapter1::GetDesc1 at vtable index 10
                            var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_ADAPTER_DESC1*, int>)adpVtbl[10];
                            DXGI_ADAPTER_DESC1 desc = default;
                            if (getDesc1(adapter, &desc) >= 0 && desc.AdapterLuid == targetLuid)
                            {
                                uint fl = 0;
                                var dev = IntPtr.Zero;
                                var ctx = IntPtr.Zero;
                                var hr = D3D11CreateDevice(
                                    adapter,
                                    D3D_DRIVER_TYPE_UNKNOWN,
                                    IntPtr.Zero,
                                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                    levels,
                                    2,
                                    D3D11_SDK_VERSION,
                                    &dev,
                                    &fl,
                                    &ctx);
                                if (hr >= 0 && dev != IntPtr.Zero)
                                {
                                    device = dev;
                                    context = ctx;
                                    return true;
                                }
                            }
                        }
                        finally
                        {
                            ReleaseCom(adapter);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                JvmHost.AppendLog($"[CrossProcessDxgi] CreateD3D11DeviceForLuid failed: {ex.Message}");
            }
            finally
            {
                if (factory != IntPtr.Zero)
                    ReleaseCom(factory);
            }
        }

        return CreateStandaloneD3D11DeviceAndContext(out device, out context);
    }

    public static bool CreateLocalTexture(IntPtr d3d11Device, int width, int height, out IntPtr pTexture,
        uint dxgiFormat = 28)
    {
        pTexture = IntPtr.Zero;
        if (d3d11Device == IntPtr.Zero || width <= 0 || height <= 0)
            return false;

        try
        {
            var devVtbl = *(void***)d3d11Device;
            var createTex2D =
                (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)devVtbl[5];

            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = dxgiFormat,
                SampleCount = 1,
                SampleQuality = 0,
                Usage = 0, // D3D11_USAGE_DEFAULT
                BindFlags = 0x20 | 0x08, // D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE
                CPUAccessFlags = 0,
                MiscFlags = 0
            };

            var tex = IntPtr.Zero;
            var hr = createTex2D(d3d11Device, &desc, IntPtr.Zero, &tex);
            if (hr < 0 || tex == IntPtr.Zero)
            {
                JvmHost.AppendLog($"[CrossProcessDxgi] CreateLocalTexture failed: 0x{hr:X8}");
                return false;
            }

            pTexture = tex;
            return true;
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[CrossProcessDxgi] CreateLocalTexture exception: {ex.Message}");
            return false;
        }
    }

    public static bool CreateExportableLocalTexture(
        IntPtr d3d11Device,
        int width,
        int height,
        uint dxgiFormat,
        out IntPtr pTexture,
        out IntPtr sharedHandle)
    {
        pTexture = IntPtr.Zero;
        sharedHandle = IntPtr.Zero;
        if (d3d11Device == IntPtr.Zero || width <= 0 || height <= 0)
            return false;

        try
        {
            var devVtbl = *(void***)d3d11Device;
            var createTex2D =
                (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)devVtbl[5];

            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = dxgiFormat,
                SampleCount = 1,
                SampleQuality = 0,
                Usage = 0,
                BindFlags = 0x20 | 0x08,
                CPUAccessFlags = 0,
                MiscFlags = D3D11_RESOURCE_MISC_SHARED | D3D11_RESOURCE_MISC_SHARED_NTHANDLE
            };

            var tex = IntPtr.Zero;
            var hr = createTex2D(d3d11Device, &desc, IntPtr.Zero, &tex);
            if (hr < 0 || tex == IntPtr.Zero)
            {
                JvmHost.AppendLog($"[CrossProcessDxgi] CreateExportableLocalTexture CreateTexture2D failed: 0x{hr:X8}");
                return false;
            }

            var dxgiRes1 = QueryInterface(tex, IID_IDXGIResource1);
            if (dxgiRes1 == IntPtr.Zero)
            {
                ReleaseCom(tex);
                return false;
            }

            try
            {
                var resVtbl = *(void***)dxgiRes1;
                var createSharedHandle =
                    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, char*, IntPtr*, int>)resVtbl[13];
                var hShared = IntPtr.Zero;
                hr = createSharedHandle(dxgiRes1, IntPtr.Zero, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE,
                    null, &hShared);
                if (hr < 0 || hShared == IntPtr.Zero)
                {
                    JvmHost.AppendLog(
                        $"[CrossProcessDxgi] CreateExportableLocalTexture CreateSharedHandle failed: 0x{hr:X8}");
                    ReleaseCom(tex);
                    return false;
                }

                sharedHandle = hShared;
            }
            finally
            {
                ReleaseCom(dxgiRes1);
            }

            pTexture = tex;
            return true;
        }
        catch
        {
            if (sharedHandle != IntPtr.Zero) CloseHandle(sharedHandle);
            if (pTexture != IntPtr.Zero) ReleaseCom(pTexture);
            pTexture = IntPtr.Zero;
            sharedHandle = IntPtr.Zero;
            return false;
        }
    }

    public static IntPtr GetImmediateContext(IntPtr d3d11Device)
    {
        if (d3d11Device == IntPtr.Zero)
            return IntPtr.Zero;

        var devVtbl = *(void***)d3d11Device;
        var getCtx = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)devVtbl[40];
        var ctx = IntPtr.Zero;
        getCtx(d3d11Device, &ctx);
        return ctx;
    }

    public static void CopyResource(IntPtr d3d11Context, IntPtr dstResource, IntPtr srcResource)
    {
        if (d3d11Context == IntPtr.Zero || dstResource == IntPtr.Zero || srcResource == IntPtr.Zero)
            return;

        var ctxVtbl = *(void***)d3d11Context;
        var copyResource = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void>)ctxVtbl[47];
        copyResource(d3d11Context, dstResource, srcResource);
    }

    public static bool CreateSharedTexture(
        IntPtr d3d11Device,
        int width,
        int height,
        string sharedName,
        out IntPtr pTexture,
        out IntPtr sharedHandle,
        out IntPtr pKeyedMutex,
        uint dxgiFormat = 28)
    {
        pTexture = IntPtr.Zero;
        sharedHandle = IntPtr.Zero;
        pKeyedMutex = IntPtr.Zero;

        if (d3d11Device == IntPtr.Zero || width <= 0 || height <= 0)
            return false;

        try
        {
            var devVtbl = *(void***)d3d11Device;
            var createTex2D =
                (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)devVtbl[5];

            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)width,
                Height = (uint)height,
                MipLevels = 1,
                ArraySize = 1,
                Format = dxgiFormat,
                SampleCount = 1,
                SampleQuality = 0,
                Usage = 0, // D3D11_USAGE_DEFAULT
                BindFlags = 0x8 | 0x20, // SHADER_RESOURCE | RENDER_TARGET
                CPUAccessFlags = 0,
                MiscFlags = D3D11_RESOURCE_MISC_SHARED_NTHANDLE | D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX
            };

            var tex = IntPtr.Zero;
            var hr = createTex2D(d3d11Device, &desc, IntPtr.Zero, &tex);
            if (hr < 0 || tex == IntPtr.Zero)
                return false;

            var dxgiRes1 = QueryInterface(tex, IID_IDXGIResource1);
            if (dxgiRes1 == IntPtr.Zero)
            {
                ReleaseCom(tex);
                return false;
            }

            try
            {
                var resVtbl = *(void***)dxgiRes1;
                var createSharedHandle =
                    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, char*, IntPtr*, int>)resVtbl[13];
                var hShared = IntPtr.Zero;
                fixed (char* pName = sharedName)
                {
                    hr = createSharedHandle(dxgiRes1, IntPtr.Zero,
                        DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, pName, &hShared);
                }

                if (hr < 0 || hShared == IntPtr.Zero)
                {
                    ReleaseCom(tex);
                    return false;
                }

                sharedHandle = hShared;
            }
            finally
            {
                ReleaseCom(dxgiRes1);
            }

            pKeyedMutex = QueryInterface(tex, IID_IDXGIKeyedMutex);
            pTexture = tex;
            return true;
        }
        catch
        {
            if (sharedHandle != IntPtr.Zero) CloseHandle(sharedHandle);
            if (pKeyedMutex != IntPtr.Zero) ReleaseCom(pKeyedMutex);
            if (pTexture != IntPtr.Zero) ReleaseCom(pTexture);
            pTexture = IntPtr.Zero;
            sharedHandle = IntPtr.Zero;
            pKeyedMutex = IntPtr.Zero;
            return false;
        }
    }

    public static bool OpenSharedTextureByName(
        IntPtr d3d11Device,
        string sharedName,
        out IntPtr pTexture,
        out IntPtr pKeyedMutex)
    {
        pTexture = IntPtr.Zero;
        pKeyedMutex = IntPtr.Zero;

        if (d3d11Device == IntPtr.Zero || string.IsNullOrEmpty(sharedName))
            return false;

        var dev1 = QueryInterface(d3d11Device, IID_ID3D11Device1);
        if (dev1 == IntPtr.Zero)
            return false;

        try
        {
            var dev1Vtbl = *(void***)dev1;
            // ID3D11Device1::OpenSharedResourceByName at vtable index 49
            var openByName = (delegate* unmanaged[Stdcall]<IntPtr, char*, uint, Guid*, IntPtr*, int>)dev1Vtbl[49];

            var iidTex = IID_ID3D11Texture2D;
            var tex = IntPtr.Zero;
            int hr;
            fixed (char* pName = sharedName)
            {
                hr = openByName(dev1, pName, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, &iidTex, &tex);
            }

            if (hr < 0 || tex == IntPtr.Zero)
                return false;

            pKeyedMutex = QueryInterface(tex, IID_IDXGIKeyedMutex);
            pTexture = tex;
            return true;
        }
        finally
        {
            ReleaseCom(dev1);
        }
    }

    public static bool AcquireKeyedMutex(IntPtr pKeyedMutex, ulong key, uint timeoutMs = 0)
    {
        if (pKeyedMutex == IntPtr.Zero)
            return true;

        var vtbl = *(void***)pKeyedMutex;
        var acquire = (delegate* unmanaged[Stdcall]<IntPtr, ulong, uint, int>)vtbl[8];
        return acquire(pKeyedMutex, key, timeoutMs) == 0; // S_OK
    }

    public static void ReleaseKeyedMutex(IntPtr pKeyedMutex, ulong key)
    {
        if (pKeyedMutex == IntPtr.Zero)
            return;

        var vtbl = *(void***)pKeyedMutex;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, ulong, int>)vtbl[9];
        release(pKeyedMutex, key);
    }

    public static IntPtr QueryInterface(IntPtr comPtr, Guid iid)
    {
        if (comPtr == IntPtr.Zero) return IntPtr.Zero;
        var vtbl = *(void***)comPtr;
        var qi = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)vtbl[0];
        var result = IntPtr.Zero;
        return qi(comPtr, &iid, &result) >= 0 ? result : IntPtr.Zero;
    }

    public static void ReleaseCom(IntPtr comPtr)
    {
        if (comPtr == IntPtr.Zero) return;
        var vtbl = *(void***)comPtr;
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)vtbl[2];
        release(comPtr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width;
        public uint Height;
        public uint MipLevels;
        public uint ArraySize;
        public uint Format;
        public uint SampleCount;
        public uint SampleQuality;
        public uint Usage;
        public uint BindFlags;
        public uint CPUAccessFlags;
        public uint MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }
}