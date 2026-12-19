using System;
using System.Runtime.InteropServices;
using System.Threading;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

/// <summary>
///     Enables zero-copy GPU-to-GPU frame sharing between Minecraft's OpenGL context and osu!'s OpenGL context
///     via wglShareLists + glCopyTexSubImage2D, eliminating glReadPixels/CPU copies/glTexSubImage2D.
/// </summary>
public static unsafe class OpenGlContextSharing
{
    private const uint GL_TEXTURE_2D = 0x0DE1;
    private const uint GL_TEXTURE_BINDING_2D = 0x8069;
    private const uint GL_READ_FRAMEBUFFER = 0x8CA8;
    private const uint GL_READ_FRAMEBUFFER_BINDING = 0x8CAA;
    private const uint GL_READ_BUFFER = 0x0C02;
    private const uint GL_BACK = 0x0405;
    private const int TEXTURE_COUNT = 3;

    private static delegate* unmanaged[Stdcall]<uint, uint, void> _glBindFramebuffer;
    private static bool _glResolved;

    private static IntPtr _osuHglrc;
    private static IntPtr _mcHglrc;
    private static volatile bool _isShared;
    private static volatile bool _loggedFirstCopy;

    private static readonly int[] _sharedTexIds = new int[TEXTURE_COUNT];
    private static volatile int _texWidth;
    private static volatile int _texHeight;
    private static volatile bool _texturesReady;

    private static volatile int _requestedWidth;
    private static volatile int _requestedHeight;

    private static int _writeIndex;
    private static int _readyIndex = -1;
    private static int _readIndex = -1;
    private static volatile bool _frameConsumed = true;

    public static bool IsShared => _isShared;
    public static bool HasOsuContext => _osuHglrc != IntPtr.Zero;
    public static int RequestedWidth => _requestedWidth;
    public static int RequestedHeight => _requestedHeight;

    [DllImport("opengl32.dll", SetLastError = true)]
    public static extern IntPtr wglGetCurrentContext();

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern bool wglShareLists(IntPtr hglrc1, IntPtr hglrc2);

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
    private static extern IntPtr wglGetProcAddress(string lpszProc);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    public static void SetOsuContext(IntPtr hglrc)
    {
        if (hglrc != IntPtr.Zero && _osuHglrc != hglrc)
        {
            _osuHglrc = hglrc;
            JvmHost.AppendLog($"[OpenGlContextSharing] Captured osu! HGLRC=0x{hglrc:X}");
        }
    }

    public static bool TryShareWithOsu(IntPtr mcHglrc)
    {
        if (mcHglrc == IntPtr.Zero)
            return false;

        _mcHglrc = mcHglrc;

        if (_osuHglrc == IntPtr.Zero)
        {
            JvmHost.AppendLog("[OpenGlContextSharing] osu! HGLRC not captured yet; cannot share OpenGL contexts.");
            return false;
        }

        if (_osuHglrc == mcHglrc)
        {
            _isShared = true;
            return true;
        }

        var ok = wglShareLists(_osuHglrc, mcHglrc);
        if (ok)
        {
            _isShared = true;
            JvmHost.AppendLog(
                $"[OpenGlContextSharing] wglShareLists succeeded (osu=0x{_osuHglrc:X}, mc=0x{mcHglrc:X})! Zero-copy GPU sharing enabled.");
        }
        else
        {
            var err = Marshal.GetLastWin32Error();
            _isShared = false;
            JvmHost.AppendLog(
                $"[OpenGlContextSharing] wglShareLists failed (err={err}); falling back to PBO readback.");
        }

        return ok;
    }

    public static void RegisterSharedTextures(int[] texIds, int width, int height)
    {
        if (texIds == null || texIds.Length < TEXTURE_COUNT || width <= 0 || height <= 0)
            return;

        _texturesReady = false;
        for (var i = 0; i < TEXTURE_COUNT; i++)
            _sharedTexIds[i] = texIds[i];

        _texWidth = width;
        _texHeight = height;
        _writeIndex = 0;
        Volatile.Write(ref _readyIndex, -1);
        Volatile.Write(ref _readIndex, -1);
        _frameConsumed = true;
        _texturesReady = true;

        JvmHost.AppendLog(
            $"[OpenGlContextSharing] Registered {TEXTURE_COUNT} shared GL textures ({texIds[0]}, {texIds[1]}, {texIds[2]}) at {width}x{height}");
    }

    public static void ClearSharedTextures()
    {
        _texturesReady = false;
        Array.Clear(_sharedTexIds, 0, _sharedTexIds.Length);
        Volatile.Write(ref _readyIndex, -1);
        Volatile.Write(ref _readIndex, -1);
    }

    private static void EnsureGlProc()
    {
        if (_glResolved)
            return;
        _glResolved = true;

        var ptr = wglGetProcAddress("glBindFramebuffer");
        var val = ptr.ToInt64();
        if (val == 0 || val == 1 || val == 2 || val == 3 || val == -1)
        {
            var glMod = GetModuleHandle("opengl32.dll");
            ptr = glMod != IntPtr.Zero ? GetProcAddress(glMod, "glBindFramebuffer") : IntPtr.Zero;
        }

        _glBindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)ptr;
    }

    /// <summary>
    ///     Called on Minecraft's OpenGL thread right before SDL_GL_SwapWindow.
    ///     Returns true if zero-copy GPU texture sharing handled this frame.
    /// </summary>
    public static bool CaptureToSharedTexture(int width, int height)
    {
        if (!_isShared)
            return false;

        if (_requestedWidth != width || _requestedHeight != height)
        {
            _requestedWidth = width;
            _requestedHeight = height;
        }

        if (!_texturesReady || _texWidth != width || _texHeight != height)
            return true; // Shared mode is active; wait for osu! to allocate textures of the new size

        // Only copy when osu! has consumed the previous frame so 900fps MC doesn't spam glFlush
        if (!_frameConsumed && Volatile.Read(ref _readyIndex) >= 0)
            return true;

        EnsureGlProc();

        var prevTex2D = 0;
        var prevReadFbo = 0;
        var prevReadBuffer = (int)GL_BACK;

        NativeHooks.glGetIntegerv(GL_TEXTURE_BINDING_2D, &prevTex2D);
        NativeHooks.glGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &prevReadFbo);
        NativeHooks.glGetIntegerv(GL_READ_BUFFER, &prevReadBuffer);

        try
        {
            if (prevReadFbo != 0 && _glBindFramebuffer != null)
                _glBindFramebuffer(GL_READ_FRAMEBUFFER, 0);

            if (prevReadBuffer != (int)GL_BACK)
                glReadBuffer(GL_BACK);

            var writeIdx = _writeIndex;
            var texId = (uint)_sharedTexIds[writeIdx];
            if (texId == 0)
                return true;

            glBindTexture(GL_TEXTURE_2D, texId);
            glCopyTexSubImage2D(GL_TEXTURE_2D, 0, 0, 0, 0, 0, width, height);
            glFlush();

            _frameConsumed = false;
            Volatile.Write(ref _readyIndex, writeIdx);

            var readIdx = Volatile.Read(ref _readIndex);
            var nextWrite = 0;
            while (nextWrite == readIdx || nextWrite == writeIdx)
                nextWrite = (nextWrite + 1) % TEXTURE_COUNT;
            _writeIndex = nextWrite;

            if (!_loggedFirstCopy)
            {
                _loggedFirstCopy = true;
                JvmHost.AppendLog(
                    $"[OpenGlContextSharing] First zero-copy GPU texture frame copied ({width}x{height})!");
            }

            return true;
        }
        finally
        {
            glBindTexture(GL_TEXTURE_2D, (uint)prevTex2D);

            if (prevReadBuffer != (int)GL_BACK)
                glReadBuffer((uint)prevReadBuffer);

            if (prevReadFbo != 0 && _glBindFramebuffer != null)
                _glBindFramebuffer(GL_READ_FRAMEBUFFER, (uint)prevReadFbo);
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
        _mcHglrc = IntPtr.Zero;
        _isShared = false;
        _loggedFirstCopy = false;
        _glResolved = false;
        _glBindFramebuffer = null;
        _requestedWidth = 0;
        _requestedHeight = 0;
        ClearSharedTextures();
    }
}