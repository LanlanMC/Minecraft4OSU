using System;
using System.Runtime.InteropServices;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

/// <summary>
///     Captures Minecraft's OpenGL backbuffer asynchronously using a triple-buffered PBO ring
///     directly inside the SDL_GL_SwapWindow hook, eliminating the 60fps PrintWindow/Sleep bottleneck.
/// </summary>
public static unsafe class OpenGlPboCapture
{
    private const uint GL_PIXEL_PACK_BUFFER = 0x88EB;
    private const uint GL_PIXEL_PACK_BUFFER_BINDING = 0x88ED;
    private const uint GL_READ_FRAMEBUFFER = 0x8CA8;
    private const uint GL_READ_FRAMEBUFFER_BINDING = 0x8CAA;
    private const uint GL_PACK_ALIGNMENT = 0x0D05;
    private const uint GL_READ_BUFFER = 0x0C02;
    private const uint GL_STREAM_READ = 0x88E1;
    private const uint GL_MAP_READ_BIT = 0x0001;
    private const uint GL_RGBA = 0x1908;
    private const uint GL_UNSIGNED_BYTE = 0x1401;
    private const uint GL_BACK = 0x0405;

    private const int PBO_COUNT = 3;

    private static delegate* unmanaged[Stdcall]<int, uint*, void> _glGenBuffers;
    private static delegate* unmanaged[Stdcall]<int, uint*, void> _glDeleteBuffers;
    private static delegate* unmanaged[Stdcall]<uint, uint, void> _glBindBuffer;
    private static delegate* unmanaged[Stdcall]<uint, nint, IntPtr, uint, void> _glBufferData;
    private static delegate* unmanaged[Stdcall]<uint, nint, nint, uint, IntPtr> _glMapBufferRange;
    private static delegate* unmanaged[Stdcall]<uint, byte> _glUnmapBuffer;
    private static delegate* unmanaged[Stdcall]<uint, uint, void> _glBindFramebuffer;

    private static bool _glResolved;
    private static bool _glSupported;
    private static bool _loggedFirstCapture;
    private static volatile bool _isActive;

    private static readonly uint[] _pboIds = new uint[PBO_COUNT];
    private static int _pboWidth;
    private static int _pboHeight;
    private static int _pboWriteIndex;
    private static int _pboPrimedCount;

    public static bool IsActive => _isActive;

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern IntPtr wglGetProcAddress(string lpszProc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glReadBuffer(uint mode);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern void glPixelStorei(uint pname, int param);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    public static void Reset()
    {
        _isActive = false;
        _loggedFirstCapture = false;
        _glResolved = false;
        _glSupported = false;
        _pboWidth = 0;
        _pboHeight = 0;
        _pboWriteIndex = 0;
        _pboPrimedCount = 0;
        Array.Clear(_pboIds, 0, _pboIds.Length);
    }

    private static IntPtr ResolveGlProc(IntPtr glModule, string name)
    {
        var ptr = wglGetProcAddress(name);
        var val = ptr.ToInt64();
        if (val == 0 || val == 1 || val == 2 || val == 3 || val == -1)
            ptr = glModule != IntPtr.Zero ? GetProcAddress(glModule, name) : IntPtr.Zero;
        return ptr;
    }

    private static bool EnsureGlFunctions()
    {
        if (_glResolved)
            return _glSupported;

        _glResolved = true;

        try
        {
            var glModule = GetModuleHandle("opengl32.dll");
            var pGenBuffers = ResolveGlProc(glModule, "glGenBuffers");
            var pDeleteBuffers = ResolveGlProc(glModule, "glDeleteBuffers");
            var pBindBuffer = ResolveGlProc(glModule, "glBindBuffer");
            var pBufferData = ResolveGlProc(glModule, "glBufferData");
            var pMapBufferRange = ResolveGlProc(glModule, "glMapBufferRange");
            var pUnmapBuffer = ResolveGlProc(glModule, "glUnmapBuffer");
            var pBindFramebuffer = ResolveGlProc(glModule, "glBindFramebuffer");

            if (pGenBuffers == IntPtr.Zero ||
                pDeleteBuffers == IntPtr.Zero ||
                pBindBuffer == IntPtr.Zero ||
                pBufferData == IntPtr.Zero ||
                pMapBufferRange == IntPtr.Zero ||
                pUnmapBuffer == IntPtr.Zero)
            {
                JvmHost.AppendLog(
                    "[OpenGlPboCapture] Failed to resolve required OpenGL PBO functions; falling back to PrintWindow.");
                _glSupported = false;
                return false;
            }

            _glGenBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)pGenBuffers;
            _glDeleteBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)pDeleteBuffers;
            _glBindBuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)pBindBuffer;
            _glBufferData = (delegate* unmanaged[Stdcall]<uint, nint, IntPtr, uint, void>)pBufferData;
            _glMapBufferRange = (delegate* unmanaged[Stdcall]<uint, nint, nint, uint, IntPtr>)pMapBufferRange;
            _glUnmapBuffer = (delegate* unmanaged[Stdcall]<uint, byte>)pUnmapBuffer;
            _glBindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)pBindFramebuffer;

            _glSupported = true;
            JvmHost.AppendLog("[OpenGlPboCapture] Resolved OpenGL PBO functions successfully.");
            return true;
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[OpenGlPboCapture] ResolveGlProc exception: {ex.Message}");
            _glSupported = false;
            return false;
        }
    }

    private static void EnsurePboRing(int width, int height)
    {
        if (_pboWidth == width && _pboHeight == height && _pboIds[0] != 0)
            return;

        if (_pboIds[0] != 0)
        {
            fixed (uint* pIds = _pboIds)
            {
                _glDeleteBuffers(PBO_COUNT, pIds);
            }

            Array.Clear(_pboIds, 0, _pboIds.Length);
        }

        _pboWidth = width;
        _pboHeight = height;
        _pboWriteIndex = 0;
        _pboPrimedCount = 0;

        fixed (uint* pIds = _pboIds)
        {
            _glGenBuffers(PBO_COUNT, pIds);
        }

        var byteSize = (nint)width * height * 4;
        for (var i = 0; i < PBO_COUNT; i++)
        {
            _glBindBuffer(GL_PIXEL_PACK_BUFFER, _pboIds[i]);
            _glBufferData(GL_PIXEL_PACK_BUFFER, byteSize, IntPtr.Zero, GL_STREAM_READ);
        }

        JvmHost.AppendLog(
            $"[OpenGlPboCapture] Initialized {PBO_COUNT} PBOs for {width}x{height} ({byteSize / (1024 * 1024.0):F2} MB each)");
    }

    /// <summary>
    ///     Must be called on Minecraft's OpenGL render thread right before SDL_GL_SwapWindow.
    /// </summary>
    public static void CaptureFrame(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;

        if (!EnsureGlFunctions())
            return;

        // Only issue glReadPixels when osu! has consumed the previous frame (or while priming),
        // preventing 900fps MC from saturating the GPU copy queue when osu! runs slower.
        if (!PboSharedMemoryBridge.Instance.IsFrameConsumed && _pboPrimedCount >= PBO_COUNT - 1)
            return;

        var prevPackBuffer = 0;
        var prevReadFbo = 0;
        var prevPackAlignment = 4;
        var prevReadBuffer = (int)GL_BACK;

        NativeHooks.glGetIntegerv(GL_PIXEL_PACK_BUFFER_BINDING, &prevPackBuffer);
        NativeHooks.glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &prevReadFbo);
        NativeHooks.glGetIntegerv(GL_PACK_ALIGNMENT, &prevPackAlignment);
        NativeHooks.glGetIntegerv(GL_READ_BUFFER, &prevReadBuffer);

        try
        {
            EnsurePboRing(width, height);

            if (prevReadFbo != 0 && _glBindFramebuffer != null)
                _glBindFramebuffer(GL_READ_FRAMEBUFFER, 0);

            if (prevReadBuffer != (int)GL_BACK)
                glReadBuffer(GL_BACK);

            if (prevPackAlignment != 4 && prevPackAlignment != 1)
                glPixelStorei(GL_PACK_ALIGNMENT, 4);

            {
                var writePbo = _pboIds[_pboWriteIndex];
                _glBindBuffer(GL_PIXEL_PACK_BUFFER, writePbo);
                NativeHooks.glReadPixels(0, 0, width, height, GL_RGBA, GL_UNSIGNED_BYTE, null);

                if (_pboPrimedCount >= PBO_COUNT - 1)
                {
                    var readIndex = (_pboWriteIndex + 1) % PBO_COUNT;
                    var readPbo = _pboIds[readIndex];
                    _glBindBuffer(GL_PIXEL_PACK_BUFFER, readPbo);

                    var byteSize = (nint)width * height * 4;
                    var mapped = _glMapBufferRange(GL_PIXEL_PACK_BUFFER, 0, byteSize, GL_MAP_READ_BIT);
                    if (mapped != IntPtr.Zero)
                        try
                        {
                            PboSharedMemoryBridge.Instance.NotifyFrameReady(mapped, width, height, IntPtr.Zero, true);
                            _isActive = true;

                            if (!_loggedFirstCapture)
                            {
                                _loggedFirstCapture = true;
                                JvmHost.AppendLog(
                                    $"[OpenGlPboCapture] First zero-stall PBO frame captured ({width}x{height})!");
                            }
                        }
                        finally
                        {
                            _glUnmapBuffer(GL_PIXEL_PACK_BUFFER);
                        }
                }

                _pboWriteIndex = (_pboWriteIndex + 1) % PBO_COUNT;
                if (_pboPrimedCount < PBO_COUNT)
                    _pboPrimedCount++;
            }
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[OpenGlPboCapture] CaptureFrame error: {ex.Message}");
        }
        finally
        {
            _glBindBuffer(GL_PIXEL_PACK_BUFFER, (uint)prevPackBuffer);

            if (prevPackAlignment != 4 && prevPackAlignment != 1)
                glPixelStorei(GL_PACK_ALIGNMENT, prevPackAlignment);

            if (prevReadBuffer != (int)GL_BACK)
                glReadBuffer((uint)prevReadBuffer);

            if (prevReadFbo != 0 && _glBindFramebuffer != null)
                _glBindFramebuffer(GL_READ_FRAMEBUFFER, (uint)prevReadFbo);
        }
    }
}