using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using Minecraft4OSU.Core.Ipc;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

/// <summary>
///     Zero-copy GPU-to-GPU bridge between Minecraft (OpenGL) and osu! (Veldrid Direct3D 11)
///     using WGL_NV_DX_interop / WGL_NV_DX_interop2. Eliminates glReadPixels, CPU copies, and D3D11 uploads.
/// </summary>
public static unsafe class WglDxInteropBridge
{
    private const uint GL_TEXTURE_2D = 0x0DE1;
    private const uint GL_TEXTURE_BINDING_2D = 0x8069;
    private const uint GL_READ_FRAMEBUFFER = 0x8CA8;
    private const uint GL_READ_FRAMEBUFFER_BINDING = 0x8CAA;
    private const uint GL_READ_BUFFER = 0x0C02;
    private const uint GL_BACK = 0x0405;

    private const uint WGL_ACCESS_READ_WRITE_NV = 0x0001;
    private const uint WGL_ACCESS_WRITE_DISCARD_NV = 0x0002;

    private const int TEXTURE_COUNT = 3;

    private static WglDXOpenDeviceDelegate? _wglDXOpenDeviceNV;
    private static WglDXCloseDeviceDelegate? _wglDXCloseDeviceNV;
    private static WglDXRegisterObjectDelegate? _wglDXRegisterObjectNV;
    private static WglDXUnregisterObjectDelegate? _wglDXUnregisterObjectNV;
    private static WglDXLockObjectsDelegate? _wglDXLockObjectsNV;
    private static WglDXUnlockObjectsDelegate? _wglDXUnlockObjectsNV;
    private static delegate* unmanaged[Stdcall]<uint, uint, void> _glBindFramebuffer;

    private static readonly object _sync = new();

    private static IntPtr _d3d11Device;
    private static IntPtr _d3d11Context;
    private static IntPtr _hInteropDevice;
    private static bool _resolved;
    private static bool _supported;
    private static volatile bool _isActive;
    private static bool _loggedFirstCopy;

    private static readonly IntPtr[] _pendingD3dTexPtrs = new IntPtr[TEXTURE_COUNT];
    private static int _pendingWidth;
    private static int _pendingHeight;
    private static int _pendingGeneration;
    private static int _registeredGeneration;

    private static readonly uint[] _glTexIds = new uint[TEXTURE_COUNT];
    private static readonly IntPtr[] _interopHandles = new IntPtr[TEXTURE_COUNT];
    private static int _registeredWidth;
    private static int _registeredHeight;

    private static volatile int _requestedWidth;
    private static volatile int _requestedHeight;

    private static int _writeIndex;
    private static int _readyIndex = -1;
    private static int _readIndex = -1;
    private static volatile bool _frameConsumed = true;

    private static readonly ConcurrentQueue<RetiredRegistration> _retiredQueue = new();

    private static string? _crossProcessSessionId;
    private static Action<SurfaceReadyPayload>? _onCrossProcessSurfaceReady;
    private static int _crossProcessGen;
    private static readonly IntPtr[] _crossProcessLocalTextures = new IntPtr[TEXTURE_COUNT];
    private static readonly IntPtr[] _crossProcessTextures = new IntPtr[TEXTURE_COUNT];
    private static readonly IntPtr[] _crossProcessSharedHandles = new IntPtr[TEXTURE_COUNT];
    private static readonly IntPtr[] _crossProcessMutexes = new IntPtr[TEXTURE_COUNT];
    private static SharedDxgiStateChannel? _dxgiStateChannel;
    private static SurfaceReadyPayload? _pendingCrossProcessSurface;
    private static int _crossProcessTexWidth;
    private static int _crossProcessTexHeight;

    public static bool HasD3D11Device => _d3d11Device != IntPtr.Zero;
    public static bool IsActive => _isActive;
    public static int RequestedWidth => _requestedWidth;
    public static int RequestedHeight => _requestedHeight;

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern IntPtr wglGetProcAddress(string lpszProc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glGenTextures(int n, uint* textures);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glDeleteTextures(int n, uint* textures);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glBindTexture(uint target, uint texture);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glCopyTexSubImage2D(uint target, int level, int xoffset, int yoffset, int x, int y,
        int width, int height);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glFlush();

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glReadBuffer(uint mode);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern uint glGetError();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    public static void EnableCrossProcessProducer(string sessionId, Action<SurfaceReadyPayload> onSurfaceReady)
    {
        _crossProcessSessionId = sessionId;
        _onCrossProcessSurfaceReady = onSurfaceReady;
    }

    public static void SetD3D11Device(IntPtr d3d11Device)
    {
        if (d3d11Device != IntPtr.Zero && _d3d11Device != d3d11Device)
        {
            _d3d11Device = d3d11Device;
            JvmHost.AppendLog($"[WglDxInterop] Captured osu! ID3D11Device=0x{d3d11Device:X}");
        }
    }

    public static void RegisterD3D11Textures(IntPtr[] d3d11TexPtrs, int width, int height)
    {
        if (d3d11TexPtrs == null || d3d11TexPtrs.Length < TEXTURE_COUNT || width <= 0 || height <= 0)
            return;

        lock (_sync)
        {
            for (var i = 0; i < TEXTURE_COUNT; i++)
                _pendingD3dTexPtrs[i] = d3d11TexPtrs[i];

            _pendingWidth = width;
            _pendingHeight = height;
            _pendingGeneration++;
            _writeIndex = 0;
            Volatile.Write(ref _readyIndex, -1);
            Volatile.Write(ref _readIndex, -1);
            _frameConsumed = true;
        }

        JvmHost.AppendLog(
            $"[WglDxInterop] Queued {TEXTURE_COUNT} D3D11 textures for WGL_NV_DX_interop2 ({width}x{height})");
    }

    public static void RetireCurrentTextures(Action? onUnregistered)
    {
        lock (_sync)
        {
            _pendingWidth = 0;
            _pendingHeight = 0;
            Array.Clear(_pendingD3dTexPtrs, 0, _pendingD3dTexPtrs.Length);
            _pendingGeneration++;

            Volatile.Write(ref _readyIndex, -1);
            Volatile.Write(ref _readIndex, -1);

            if (_interopHandles[0] != IntPtr.Zero || _glTexIds[0] != 0)
            {
                var handlesCopy = (IntPtr[])_interopHandles.Clone();
                var texIdsCopy = (uint[])_glTexIds.Clone();
                Array.Clear(_interopHandles, 0, _interopHandles.Length);
                Array.Clear(_glTexIds, 0, _glTexIds.Length);
                _registeredWidth = 0;
                _registeredHeight = 0;
                _retiredQueue.Enqueue(new RetiredRegistration(handlesCopy, texIdsCopy, onUnregistered));
                return;
            }
        }

        onUnregistered?.Invoke();
    }

    private static bool EnsureProcs()
    {
        if (_resolved)
            return _supported;

        _resolved = true;

        try
        {
            var pOpen = wglGetProcAddress("wglDXOpenDeviceNV");
            var pClose = wglGetProcAddress("wglDXCloseDeviceNV");
            var pReg = wglGetProcAddress("wglDXRegisterObjectNV");
            var pUnreg = wglGetProcAddress("wglDXUnregisterObjectNV");
            var pLock = wglGetProcAddress("wglDXLockObjectsNV");
            var pUnlock = wglGetProcAddress("wglDXUnlockObjectsNV");

            if (pOpen == IntPtr.Zero || pClose == IntPtr.Zero || pReg == IntPtr.Zero ||
                pUnreg == IntPtr.Zero || pLock == IntPtr.Zero || pUnlock == IntPtr.Zero)
            {
                JvmHost.AppendLog("[WglDxInterop] WGL_NV_DX_interop2 extension not available; using PBO fallback.");
                _supported = false;
                return false;
            }

            _wglDXOpenDeviceNV = Marshal.GetDelegateForFunctionPointer<WglDXOpenDeviceDelegate>(pOpen);
            _wglDXCloseDeviceNV = Marshal.GetDelegateForFunctionPointer<WglDXCloseDeviceDelegate>(pClose);
            _wglDXRegisterObjectNV = Marshal.GetDelegateForFunctionPointer<WglDXRegisterObjectDelegate>(pReg);
            _wglDXUnregisterObjectNV = Marshal.GetDelegateForFunctionPointer<WglDXUnregisterObjectDelegate>(pUnreg);
            _wglDXLockObjectsNV = Marshal.GetDelegateForFunctionPointer<WglDXLockObjectsDelegate>(pLock);
            _wglDXUnlockObjectsNV = Marshal.GetDelegateForFunctionPointer<WglDXUnlockObjectsDelegate>(pUnlock);

            var pBindFbo = wglGetProcAddress("glBindFramebuffer");
            var val = pBindFbo.ToInt64();
            if (val == 0 || val == 1 || val == 2 || val == 3 || val == -1)
            {
                var glMod = GetModuleHandle("opengl32.dll");
                pBindFbo = glMod != IntPtr.Zero ? GetProcAddress(glMod, "glBindFramebuffer") : IntPtr.Zero;
            }

            _glBindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)pBindFbo;

            _supported = true;
            JvmHost.AppendLog("[WglDxInterop] Resolved WGL_NV_DX_interop2 entry points.");
            return true;
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[WglDxInterop] EnsureProcs exception: {ex.Message}");
            _supported = false;
            return false;
        }
    }

    private static void DrainRetiredOnGlThread()
    {
        while (_retiredQueue.TryDequeue(out var retired))
        {
            if (_hInteropDevice != IntPtr.Zero && _wglDXUnregisterObjectNV != null)
                for (var i = 0; i < retired.InteropHandles.Length; i++)
                    if (retired.InteropHandles[i] != IntPtr.Zero)
                        _wglDXUnregisterObjectNV(_hInteropDevice, retired.InteropHandles[i]);

            fixed (uint* pIds = retired.GlTexIds)
            {
                for (var i = 0; i < retired.GlTexIds.Length; i++)
                    if (retired.GlTexIds[i] != 0)
                    {
                        glDeleteTextures(retired.GlTexIds.Length, pIds);
                        break;
                    }
            }

            retired.OnUnregistered?.Invoke();
        }
    }

    /// <summary>
    ///     Called on Minecraft's OpenGL render thread right before SDL_GL_SwapWindow.
    ///     Returns true if WGL_NV_DX_interop2 handled (or owns) capture for this frame.
    /// </summary>
    public static bool CaptureFrame(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return false;

        if (!EnsureProcs())
            return false;

        if (string.IsNullOrEmpty(_crossProcessSessionId) && _d3d11Device == IntPtr.Zero)
            return false;

        if (!string.IsNullOrEmpty(_crossProcessSessionId) && _d3d11Device == IntPtr.Zero)
            if (!CrossProcessDxgiNative.CreateStandaloneD3D11DeviceAndContext(out _d3d11Device, out _d3d11Context))
                return false;

        if (_requestedWidth != width || _requestedHeight != height)
        {
            _requestedWidth = width;
            _requestedHeight = height;
        }

        if (!string.IsNullOrEmpty(_crossProcessSessionId) &&
            (_crossProcessTexWidth != width || _crossProcessTexHeight != height ||
             _crossProcessTextures[0] == IntPtr.Zero))
        {
            lock (_sync)
            {
                if (_hInteropDevice != IntPtr.Zero)
                {
                    for (var i = 0; i < TEXTURE_COUNT; i++)
                        if (_interopHandles[i] != IntPtr.Zero)
                        {
                            _wglDXUnregisterObjectNV!(_hInteropDevice, _interopHandles[i]);
                            _interopHandles[i] = IntPtr.Zero;
                        }

                    fixed (uint* pOld = _glTexIds)
                    {
                        if (_glTexIds[0] != 0)
                            glDeleteTextures(TEXTURE_COUNT, pOld);
                    }

                    Array.Clear(_glTexIds, 0, _glTexIds.Length);
                    _registeredWidth = 0;
                    _registeredHeight = 0;
                    _registeredGeneration = _pendingGeneration;
                }
            }

            if (!EnsureCrossProcessSharedTextures(width, height))
                return false;
        }

        DrainRetiredOnGlThread();

        lock (_sync)
        {
            if (_hInteropDevice == IntPtr.Zero)
            {
                _hInteropDevice = _wglDXOpenDeviceNV!(_d3d11Device);
                if (_hInteropDevice == IntPtr.Zero)
                {
                    var err = Marshal.GetLastWin32Error();
                    JvmHost.AppendLog($"[WglDxInterop] wglDXOpenDeviceNV failed (err={err}); falling back to PBO.");
                    _supported = false;
                    return false;
                }

                JvmHost.AppendLog($"[WglDxInterop] wglDXOpenDeviceNV succeeded (handle=0x{_hInteropDevice:X})!");
            }

            if (_pendingGeneration != _registeredGeneration)
            {
                // Clean any currently registered handles first
                for (var i = 0; i < TEXTURE_COUNT; i++)
                    if (_interopHandles[i] != IntPtr.Zero)
                    {
                        _wglDXUnregisterObjectNV!(_hInteropDevice, _interopHandles[i]);
                        _interopHandles[i] = IntPtr.Zero;
                    }

                fixed (uint* pOld = _glTexIds)
                {
                    if (_glTexIds[0] != 0)
                        glDeleteTextures(TEXTURE_COUNT, pOld);
                }

                Array.Clear(_glTexIds, 0, _glTexIds.Length);
                _registeredWidth = 0;
                _registeredHeight = 0;

                if (_pendingWidth > 0 && _pendingHeight > 0 && _pendingD3dTexPtrs[0] != IntPtr.Zero)
                {
                    fixed (uint* pNew = _glTexIds)
                    {
                        glGenTextures(TEXTURE_COUNT, pNew);
                    }

                    var allOk = true;
                    for (var i = 0; i < TEXTURE_COUNT; i++)
                    {
                        while (glGetError() != 0)
                        {
                        }

                        var h = _wglDXRegisterObjectNV!(_hInteropDevice, _pendingD3dTexPtrs[i], _glTexIds[i],
                            GL_TEXTURE_2D, WGL_ACCESS_WRITE_DISCARD_NV);
                        if (h == IntPtr.Zero)
                            h = _wglDXRegisterObjectNV(_hInteropDevice, _pendingD3dTexPtrs[i], _glTexIds[i],
                                GL_TEXTURE_2D, WGL_ACCESS_READ_WRITE_NV);

                        if (h == IntPtr.Zero)
                        {
                            var err = Marshal.GetLastWin32Error();
                            var glErr = glGetError();
                            JvmHost.AppendLog(
                                $"[WglDxInterop] wglDXRegisterObjectNV[{i}] failed (win32Err=0x{err:X}, glErr=0x{glErr:X}, dxPtr=0x{_pendingD3dTexPtrs[i]:X}, glTex={_glTexIds[i]})!");
                            allOk = false;
                            break;
                        }

                        _interopHandles[i] = h;
                    }

                    if (!allOk)
                    {
                        for (var i = 0; i < TEXTURE_COUNT; i++)
                            if (_interopHandles[i] != IntPtr.Zero)
                            {
                                _wglDXUnregisterObjectNV!(_hInteropDevice, _interopHandles[i]);
                                _interopHandles[i] = IntPtr.Zero;
                            }

                        fixed (uint* pClean = _glTexIds)
                        {
                            glDeleteTextures(TEXTURE_COUNT, pClean);
                        }

                        Array.Clear(_glTexIds, 0, _glTexIds.Length);
                        _isActive = false;
                        _supported = false;
                        _pendingCrossProcessSurface = null;
                        ReleaseCrossProcessSharedTextures();
                        return false;
                    }

                    _registeredWidth = _pendingWidth;
                    _registeredHeight = _pendingHeight;
                    _isActive = true;
                    _loggedFirstCopy = false;
                    JvmHost.AppendLog(
                        $"[WglDxInterop] Registered {TEXTURE_COUNT} zero-copy D3D11<->OpenGL textures ({_registeredWidth}x{_registeredHeight})!");

                    if (_pendingCrossProcessSurface is SurfaceReadyPayload readySurface)
                    {
                        _pendingCrossProcessSurface = null;
                        _onCrossProcessSurfaceReady?.Invoke(readySurface);
                    }
                }

                _registeredGeneration = _pendingGeneration;
            }

            if (_interopHandles[0] == IntPtr.Zero || _registeredWidth != width || _registeredHeight != height)
                return _isActive; // Wait for osu! to allocate matching D3D11 textures

            // Only copy when osu! has consumed the previous frame so 1000fps MC doesn't block on D3D11
            if (_dxgiStateChannel != null)
            {
                if (!_dxgiStateChannel.IsFrameConsumed)
                    return true;
            }
            else if (!_frameConsumed && Volatile.Read(ref _readyIndex) >= 0)
            {
                return true;
            }

            var writeIdx = _writeIndex;
            var hObj = _interopHandles[writeIdx];
            if (hObj == IntPtr.Zero)
                return true;

            var prevTex2D = 0;
            var prevReadFbo = 0;
            var prevReadBuffer = (int)GL_BACK;

            NativeHooks.glGetIntegerv(GL_TEXTURE_BINDING_2D, &prevTex2D);
            NativeHooks.glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &prevReadFbo);
            NativeHooks.glGetIntegerv(GL_READ_BUFFER, &prevReadBuffer);

            var mutex = _crossProcessMutexes[writeIdx];
            var useDeferredCopy = _crossProcessLocalTextures[writeIdx] != IntPtr.Zero &&
                                  _crossProcessTextures[writeIdx] != IntPtr.Zero && _d3d11Context != IntPtr.Zero;
            if (!useDeferredCopy && mutex != IntPtr.Zero && !CrossProcessDxgiNative.AcquireKeyedMutex(mutex, 0))
                return true;

            try
            {
                if (_wglDXLockObjectsNV!(_hInteropDevice, 1, &hObj) == 0)
                {
                    var err = Marshal.GetLastWin32Error();
                    JvmHost.AppendLog(
                        $"[WglDxInterop] wglDXLockObjectsNV failed (err=0x{err:X}, gen={_registeredGeneration}).");
                    return true;
                }

                try
                {
                    if (prevReadFbo != 0 && _glBindFramebuffer != null)
                        _glBindFramebuffer(GL_READ_FRAMEBUFFER, 0);

                    if (prevReadBuffer != (int)GL_BACK)
                        glReadBuffer(GL_BACK);

                    glBindTexture(GL_TEXTURE_2D, _glTexIds[writeIdx]);
                    glCopyTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 0, 0, width, height);
                }
                finally
                {
                    if (_wglDXUnlockObjectsNV!(_hInteropDevice, 1, &hObj) == 0)
                    {
                        var err = Marshal.GetLastWin32Error();
                        JvmHost.AppendLog(
                            $"[WglDxInterop] wglDXUnlockObjectsNV failed (err=0x{err:X}, gen={_registeredGeneration}).");
                    }
                }

                if (useDeferredCopy)
                {
                    if (mutex != IntPtr.Zero && !CrossProcessDxgiNative.AcquireKeyedMutex(mutex, 0))
                        return true;

                    CrossProcessDxgiNative.CopyResource(_d3d11Context, _crossProcessTextures[writeIdx],
                        _crossProcessLocalTextures[writeIdx]);
                }

                if (mutex != IntPtr.Zero)
                {
                    CrossProcessDxgiNative.ReleaseKeyedMutex(mutex, 1);
                    mutex = IntPtr.Zero;
                }

                _frameConsumed = _dxgiStateChannel != null ? true : false;
                Volatile.Write(ref _readyIndex, writeIdx);
                _dxgiStateChannel?.PublishReadySlot(writeIdx);

                var readIdx = Volatile.Read(ref _readIndex);
                var nextWrite = 0;
                while (nextWrite == readIdx || nextWrite == writeIdx)
                    nextWrite = (nextWrite + 1) % TEXTURE_COUNT;
                _writeIndex = nextWrite;

                if (!_loggedFirstCopy)
                {
                    _loggedFirstCopy = true;
                    JvmHost.AppendLog(
                        $"[WglDxInterop] First zero-copy D3D11<->OpenGL frame copied ({width}x{height})!");
                }

                return true;
            }
            finally
            {
                if (mutex != IntPtr.Zero)
                    CrossProcessDxgiNative.ReleaseKeyedMutex(mutex, 0);

                glBindTexture(GL_TEXTURE_2D, (uint)prevTex2D);

                if (prevReadBuffer != (int)GL_BACK)
                    glReadBuffer((uint)prevReadBuffer);

                if (prevReadFbo != 0 && _glBindFramebuffer != null)
                    _glBindFramebuffer(GL_READ_FRAMEBUFFER, (uint)prevReadFbo);
            }
        }
    }

    public static int AcquireReadyTextureIndex()
    {
        var ready = Volatile.Read(ref _readyIndex);
        if (ready >= 0)
            Volatile.Write(ref _readIndex, ready);

        _frameConsumed = true;
        return Volatile.Read(ref _readIndex);
    }

    public static void Reset()
    {
        lock (_sync)
        {
            _isActive = false;
            _loggedFirstCopy = false;
            _resolved = false;
            _supported = false;
            _hInteropDevice = IntPtr.Zero;
            _requestedWidth = 0;
            _requestedHeight = 0;
            _pendingWidth = 0;
            _pendingHeight = 0;
            _registeredWidth = 0;
            _registeredHeight = 0;
            _pendingGeneration = 0;
            _registeredGeneration = 0;
            Array.Clear(_pendingD3dTexPtrs, 0, _pendingD3dTexPtrs.Length);
            Array.Clear(_interopHandles, 0, _interopHandles.Length);
            Array.Clear(_glTexIds, 0, _glTexIds.Length);
            Volatile.Write(ref _readyIndex, -1);
            Volatile.Write(ref _readIndex, -1);
            _frameConsumed = true;
        }

        while (_retiredQueue.TryDequeue(out var retired))
            retired.OnUnregistered?.Invoke();
    }

    private static bool EnsureCrossProcessSharedTextures(int width, int height)
    {
        if (string.IsNullOrEmpty(_crossProcessSessionId) || _d3d11Device == IntPtr.Zero)
            return false;

        ReleaseCrossProcessSharedTextures();

        var gen = ++_crossProcessGen;
        var names = new string[TEXTURE_COUNT];
        var ptrs = new IntPtr[TEXTURE_COUNT];

        for (var i = 0; i < TEXTURE_COUNT; i++)
        {
            names[i] = IpcProtocol.GetDxgiSharedName(_crossProcessSessionId, gen, i);
            if (!CrossProcessDxgiNative.CreateLocalTexture(_d3d11Device, width, height,
                    out _crossProcessLocalTextures[i]) ||
                !CrossProcessDxgiNative.CreateSharedTexture(
                    _d3d11Device,
                    width,
                    height,
                    names[i],
                    out _crossProcessTextures[i],
                    out _crossProcessSharedHandles[i],
                    out _crossProcessMutexes[i]))
            {
                ReleaseCrossProcessSharedTextures();
                _supported = false;
                return false;
            }

            ptrs[i] = _crossProcessLocalTextures[i];
        }

        _dxgiStateChannel = SharedDxgiStateChannel.CreateProducer(_crossProcessSessionId, gen);
        _crossProcessTexWidth = width;
        _crossProcessTexHeight = height;

        RegisterD3D11Textures(ptrs, width, height);
        _pendingCrossProcessSurface = new SurfaceReadyPayload(
            SurfaceBridgeMode.DxgiSharedTexture,
            gen,
            width,
            height,
            true,
            names[0],
            names[1],
            names[2]);

        return true;
    }

    private static void ReleaseCrossProcessSharedTextures()
    {
        _dxgiStateChannel?.Dispose();
        _dxgiStateChannel = null;
        _crossProcessTexWidth = 0;
        _crossProcessTexHeight = 0;

        for (var i = 0; i < TEXTURE_COUNT; i++)
        {
            if (_crossProcessLocalTextures[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_crossProcessLocalTextures[i]);
                _crossProcessLocalTextures[i] = IntPtr.Zero;
            }

            if (_crossProcessMutexes[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_crossProcessMutexes[i]);
                _crossProcessMutexes[i] = IntPtr.Zero;
            }

            if (_crossProcessSharedHandles[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.CloseHandle(_crossProcessSharedHandles[i]);
                _crossProcessSharedHandles[i] = IntPtr.Zero;
            }

            if (_crossProcessTextures[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_crossProcessTextures[i]);
                _crossProcessTextures[i] = IntPtr.Zero;
            }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    private delegate IntPtr WglDXOpenDeviceDelegate(IntPtr dxDevice);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    private delegate byte WglDXCloseDeviceDelegate(IntPtr hDevice);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    private delegate IntPtr WglDXRegisterObjectDelegate(IntPtr hDevice, IntPtr dxObject, uint name, uint type,
        uint access);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    private delegate byte WglDXUnregisterObjectDelegate(IntPtr hDevice, IntPtr hObject);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    private delegate byte WglDXLockObjectsDelegate(IntPtr hDevice, int count, IntPtr* hObjects);

    [UnmanagedFunctionPointer(CallingConvention.StdCall, SetLastError = true)]
    private delegate byte WglDXUnlockObjectsDelegate(IntPtr hDevice, int count, IntPtr* hObjects);

    private sealed class RetiredRegistration
    {
        public readonly uint[] GlTexIds;
        public readonly IntPtr[] InteropHandles;
        public readonly Action? OnUnregistered;

        public RetiredRegistration(IntPtr[] handles, uint[] glTexIds, Action? onUnregistered)
        {
            InteropHandles = handles;
            GlTexIds = glTexIds;
            OnUnregistered = onUnregistered;
        }
    }
}