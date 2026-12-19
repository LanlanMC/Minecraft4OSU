using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Minecraft4OSU.Core.Input;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

/// <summary>
///     Isolates SDL3 events between osu! and Minecraft when both share the same SDL3.dll instance in-process,
///     and provides direct SDL3 event injection into Minecraft's event queue.
/// </summary>
public static unsafe class SdlEventRouter
{
    private const int SDL_EVENT_SIZE = 128;
    private const int SDL_GETEVENT = 2;

    public const uint SDL_EVENT_QUIT = 0x100;
    public const uint SDL_EVENT_WINDOW_HIDDEN = 0x203;
    public const uint SDL_EVENT_WINDOW_MINIMIZED = 0x209;
    public const uint SDL_EVENT_WINDOW_FOCUS_GAINED = 0x20E;
    public const uint SDL_EVENT_WINDOW_FOCUS_LOST = 0x20F;
    public const uint SDL_EVENT_WINDOW_CLOSE_REQUESTED = 0x210;
    public const uint SDL_EVENT_WINDOW_OCCLUDED = 0x216;
    public const uint SDL_EVENT_KEY_DOWN = 0x300;
    public const uint SDL_EVENT_KEY_UP = 0x301;
    public const uint SDL_EVENT_TEXT_INPUT = 0x303;
    public const uint SDL_EVENT_MOUSE_MOTION = 0x400;
    public const uint SDL_EVENT_MOUSE_BUTTON_DOWN = 0x401;
    public const uint SDL_EVENT_MOUSE_BUTTON_UP = 0x402;
    public const uint SDL_EVENT_MOUSE_WHEEL = 0x403;

    private const ulong SDL_WINDOW_FULLSCREEN = 0x1UL;
    private const ulong SDL_WINDOW_OCCLUDED = 0x4UL;
    private const ulong SDL_WINDOW_HIDDEN = 0x8UL;
    private const ulong SDL_WINDOW_MINIMIZED = 0x40UL;
    private const ulong SDL_WINDOW_INPUT_FOCUS = 0x200UL;
    private const ulong SDL_WINDOW_MOUSE_FOCUS = 0x400UL;

    private const ushort SDL_KMOD_LSHIFT = 0x0001;
    private const ushort SDL_KMOD_RSHIFT = 0x0002;
    private const ushort SDL_KMOD_LCTRL = 0x0040;
    private const ushort SDL_KMOD_RCTRL = 0x0080;
    private const ushort SDL_KMOD_LALT = 0x0100;
    private const ushort SDL_KMOD_RALT = 0x0200;
    private const ushort SDL_KMOD_CAPS = 0x2000;
    private const int SDL_SCANCODE_COUNT = 512;

    // Ring buffer for unmanaged UTF-8 text buffers used by SDL_EVENT_TEXT_INPUT
    private const int TEXT_RING_SIZE = 64;

    private static readonly ConcurrentQueue<SdlEvent> _mcQueue = new();
    private static readonly ConcurrentQueue<SdlEvent> _osuQueue = new();
    private static readonly HashSet<uint> _osuWindowIds = new();
    private static readonly object _installLock = new();
    private static readonly IntPtr[] _textRing = new IntPtr[TEXT_RING_SIZE];
    private static int _textRingIndex;

    private static volatile bool _installed;
    private static volatile bool _loggedMissingSdl;
    private static volatile uint _minecraftThreadId;
    private static volatile uint _mcWindowId;
    private static volatile IntPtr _mcWindowPtr;
    private static IntPtr _sdlModule;
    private static readonly byte[] _injectedKeyStates = new byte[SDL_SCANCODE_COUNT];
    private static readonly IntPtr _mergedKeyStatesPtr = Marshal.AllocHGlobal(SDL_SCANCODE_COUNT);
    private static volatile uint _injectedModState;

    private static delegate* unmanaged[Cdecl]<IntPtr, int, int, uint, uint, int> _realPeepEvents;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte> _realPollEvent;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte> _realWaitEvent;
    private static delegate* unmanaged[Cdecl]<IntPtr, int, byte> _realWaitEventTimeout;
    private static delegate* unmanaged[Cdecl]<void> _realQuit;
    private static delegate* unmanaged[Cdecl]<uint, void> _realQuitSubSystem;
    private static delegate* unmanaged[Cdecl]<IntPtr, void> _realDestroyWindow;
    private static delegate* unmanaged[Cdecl]<IntPtr, ulong> _realGetWindowFlags;
    private static delegate* unmanaged[Cdecl]<IntPtr> _realGetKeyboardFocus;
    private static delegate* unmanaged[Cdecl]<int*, byte*> _realGetKeyboardState;
    private static delegate* unmanaged[Cdecl]<uint> _realGetModState;
    private static delegate* unmanaged[Cdecl]<IntPtr, uint> _sdlGetWindowId;
    private static delegate* unmanaged[Cdecl]<ulong> _sdlGetTicksNs;
    private static delegate* unmanaged[Cdecl]<uint, ushort, byte, uint> _sdlGetKeyFromScancode;
    private static delegate* unmanaged[Cdecl]<byte> _realShowCursor;
    private static delegate* unmanaged[Cdecl]<byte> _realHideCursor;
    private static delegate* unmanaged[Cdecl]<byte> _realCursorVisible;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte, byte> _realSetWindowRelativeMouseMode;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte> _realGetWindowRelativeMouseMode;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte, byte> _realSetWindowMouseGrab;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte, byte> _realSetWindowFullscreen;
    private static delegate* unmanaged[Cdecl]<IntPtr, float, float, void> _realWarpMouseInWindow;
    private static delegate* unmanaged[Cdecl]<IntPtr, byte> _realGLSwapWindow;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _realGLCreateContext;
    private static delegate* unmanaged[Cdecl]<IntPtr> _realVulkanGetVkGetInstanceProcAddr;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, ulong*, byte> _realVulkanCreateSurface;
    private static delegate* unmanaged[Cdecl]<IntPtr, int*, int*, byte> _sdlGetWindowSizeInPixels;
    private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _sdlGetWindowTitle;

    private static bool _loggedFirstMcEvent;
    private static bool _loggedFirstInjected;
    private static volatile bool _mcCursorVisible = true;
    private static volatile bool _mcRelativeMouseMode;
    private static volatile bool _lastReportedCursorVisible = true;
    private static volatile bool _mcFullscreen;

    /// <summary>
    ///     When true and Minecraft's cursor is hidden, raw relative mouse deltas from osu!'s MouseHandler are forwarded
    ///     directly to Minecraft.
    /// </summary>
    public static volatile bool ForwardRelativeMouseToMinecraft;

    /// <summary>
    ///     Window DPI scale factor reported by osu!'s host window, used to normalize relative mouse deltas back to SDL pixels.
    /// </summary>
    public static volatile float HostWindowScale = 1f;

    public static bool IsInstalled => _installed;

    /// <summary>
    ///     Reflects whether Minecraft currently wants the cursor to be visible (not hidden and not in relative mouse mode).
    /// </summary>
    public static bool IsMinecraftCursorVisible => _mcCursorVisible && !_mcRelativeMouseMode;

    /// <summary>
    ///     Fired when Minecraft requests showing (<c>true</c>) or hiding (<c>false</c>) the cursor via SDL3.
    /// </summary>
    public static event Action<bool>? CursorVisibilityRequested;

    /// <summary>
    ///     Fired when Minecraft requests warping the cursor to (x, y) in Minecraft window coordinates via SDL3.
    /// </summary>
    public static event Action<float, float>? CursorPositionRequested;

    /// <summary>
    ///     Fired when Minecraft requests toggling fullscreen (<c>true</c>) or windowed (<c>false</c>) via SDL3.
    /// </summary>
    public static event Action<bool>? FullscreenRequested;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    public static void SetMinecraftThreadId(uint threadId)
    {
        _minecraftThreadId = threadId;
    }

    public static void ResetMinecraftState()
    {
        _mcWindowId = 0;
        _mcWindowPtr = IntPtr.Zero;
        _minecraftThreadId = 0;
        _loggedFirstMcEvent = false;
        _loggedFirstInjected = false;
        _mcCursorVisible = true;
        _mcRelativeMouseMode = false;
        _lastReportedCursorVisible = true;
        _mcFullscreen = false;
        ForwardRelativeMouseToMinecraft = false;
        Array.Clear(_injectedKeyStates);
        _injectedModState = 0;
        while (_mcQueue.TryDequeue(out _))
        {
        }

        OpenGlPboCapture.Reset();
        OpenGlContextSharing.Reset();
        WglDxInteropBridge.Reset();
        VulkanHooks.Reset();
    }

    public static void Install(bool logWhenMissing = true)
    {
        lock (_installLock)
        {
            if (_installed)
                return;

            try
            {
                var sdlModule = GetModuleHandle("SDL3.dll");
                if (sdlModule == IntPtr.Zero)
                    sdlModule = GetModuleHandle("SDL3");

                if (sdlModule == IntPtr.Zero)
                {
                    if (logWhenMissing && !_loggedMissingSdl)
                    {
                        _loggedMissingSdl = true;
                        JvmHost.AppendLog("[SdlEventRouter] SDL3.dll not loaded yet; skipping event router.");
                    }

                    return;
                }

                _sdlModule = sdlModule;
                SnapshotOsuWindows(sdlModule);

                var pTicks = GetProcAddress(sdlModule, "SDL_GetTicksNS");
                if (pTicks != IntPtr.Zero)
                    _sdlGetTicksNs = (delegate* unmanaged[Cdecl]<ulong>)pTicks;

                var pKeyFromScancode = GetProcAddress(sdlModule, "SDL_GetKeyFromScancode");
                if (pKeyFromScancode != IntPtr.Zero)
                    _sdlGetKeyFromScancode = (delegate* unmanaged[Cdecl]<uint, ushort, byte, uint>)pKeyFromScancode;

                var pPeep = GetProcAddress(sdlModule, "SDL_PeepEvents");
                var pPoll = GetProcAddress(sdlModule, "SDL_PollEvent");
                var pWait = GetProcAddress(sdlModule, "SDL_WaitEvent");
                var pWaitTimeout = GetProcAddress(sdlModule, "SDL_WaitEventTimeout");

                var realPeep = ResolveJumpThunk(pPeep);
                var realPoll = ResolveJumpThunk(pPoll);
                var realWait = ResolveJumpThunk(pWait);
                var realWaitTimeout = ResolveJumpThunk(pWaitTimeout);

                if (realPeep == IntPtr.Zero || realPoll == IntPtr.Zero)
                {
                    JvmHost.AppendLog("[SdlEventRouter] Could not resolve SDL3 jump thunks; skipping event router.");
                    return;
                }

                _realPeepEvents = (delegate* unmanaged[Cdecl]<IntPtr, int, int, uint, uint, int>)realPeep;
                _realPollEvent = (delegate* unmanaged[Cdecl]<IntPtr, byte>)realPoll;
                _realWaitEvent = (delegate* unmanaged[Cdecl]<IntPtr, byte>)realWait;
                _realWaitEventTimeout = (delegate* unmanaged[Cdecl]<IntPtr, int, byte>)realWaitTimeout;

                PatchJumpThunk(pPeep,
                    (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, int, uint, uint, int>)&Hooked_SDL_PeepEvents);
                PatchJumpThunk(pPoll, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte>)&Hooked_SDL_PollEvent);

                if (realWait != IntPtr.Zero)
                    PatchJumpThunk(pWait, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte>)&Hooked_SDL_WaitEvent);

                if (realWaitTimeout != IntPtr.Zero)
                    PatchJumpThunk(pWaitTimeout,
                        (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, int, byte>)&Hooked_SDL_WaitEventTimeout);

                var pGetWinId = GetProcAddress(sdlModule, "SDL_GetWindowID");
                if (pGetWinId != IntPtr.Zero)
                    _sdlGetWindowId = (delegate* unmanaged[Cdecl]<IntPtr, uint>)pGetWinId;

                var pQuit = GetProcAddress(sdlModule, "SDL_Quit");
                var pQuitSub = GetProcAddress(sdlModule, "SDL_QuitSubSystem");
                var pDestroyWin = GetProcAddress(sdlModule, "SDL_DestroyWindow");

                var realQuit = ResolveJumpThunk(pQuit);
                var realQuitSub = ResolveJumpThunk(pQuitSub);
                var realDestroyWin = ResolveJumpThunk(pDestroyWin);

                if (realQuit != IntPtr.Zero)
                {
                    _realQuit = (delegate* unmanaged[Cdecl]<void>)realQuit;
                    PatchJumpThunk(pQuit, (IntPtr)(delegate* unmanaged[Cdecl]<void>)&Hooked_SDL_Quit);
                }

                if (realQuitSub != IntPtr.Zero)
                {
                    _realQuitSubSystem = (delegate* unmanaged[Cdecl]<uint, void>)realQuitSub;
                    PatchJumpThunk(pQuitSub, (IntPtr)(delegate* unmanaged[Cdecl]<uint, void>)&Hooked_SDL_QuitSubSystem);
                }

                if (realDestroyWin != IntPtr.Zero)
                {
                    _realDestroyWindow = (delegate* unmanaged[Cdecl]<IntPtr, void>)realDestroyWin;
                    PatchJumpThunk(pDestroyWin,
                        (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, void>)&Hooked_SDL_DestroyWindow);
                }

                InstallCursorHooks(sdlModule);
                InstallFocusAndKeyboardHooks(sdlModule);
                InstallRenderHooks(sdlModule);

                _installed = true;
                JvmHost.AppendLog($"[SdlEventRouter] Installed SDL3 event router (osuWindows={_osuWindowIds.Count}).");
            }
            catch (Exception ex)
            {
                JvmHost.AppendLog($"[SdlEventRouter] Failed to install: {ex.Message}");
            }
        }
    }

    public static uint EnsureMinecraftWindowId()
    {
        if (_mcWindowId != 0)
            return _mcWindowId;

        if (_sdlModule == IntPtr.Zero)
            return 0;

        try
        {
            var pGetWindows = GetProcAddress(_sdlModule, "SDL_GetWindows");
            var pGetWindowId = GetProcAddress(_sdlModule, "SDL_GetWindowID");
            var pGetWindowTitle = GetProcAddress(_sdlModule, "SDL_GetWindowTitle");
            if (pGetWindows == IntPtr.Zero || pGetWindowId == IntPtr.Zero)
                return 0;

            var getWindows = (delegate* unmanaged[Cdecl]<int*, IntPtr*>)pGetWindows;
            var getWindowId = (delegate* unmanaged[Cdecl]<IntPtr, uint>)pGetWindowId;
            var getWindowTitle = pGetWindowTitle != IntPtr.Zero
                ? (delegate* unmanaged[Cdecl]<IntPtr, byte*>)pGetWindowTitle
                : null;

            var count = 0;
            var windows = getWindows(&count);

            if (windows != null && count > 0)
            {
                var fallbackWinPtr = IntPtr.Zero;
                uint fallbackWinId = 0;
                var fallbackTitle = string.Empty;

                for (var i = 0; i < count; i++)
                {
                    var id = getWindowId(windows[i]);
                    if (id == 0 || _osuWindowIds.Contains(id))
                        continue;

                    var title = string.Empty;
                    if (getWindowTitle != null)
                    {
                        var pTitle = getWindowTitle(windows[i]);
                        if (pTitle != null)
                            title = Marshal.PtrToStringUTF8((IntPtr)pTitle) ?? string.Empty;
                    }

                    if (string.IsNullOrEmpty(title) || NativeHooks.IsUtilityWindowTitle(title))
                        continue;

                    if (title.Contains("Minecraft", StringComparison.OrdinalIgnoreCase))
                    {
                        _mcWindowId = id;
                        _mcWindowPtr = windows[i];
                        JvmHost.AppendLog(
                            $"[SdlEventRouter] Resolved REAL Minecraft SDL_WindowID={id} (Title='{title}')");
                        if (NativeHooks.IsHostFocused)
                            PushWindowFocus(true);
                        return id;
                    }

                    if (fallbackWinId == 0)
                    {
                        fallbackWinId = id;
                        fallbackWinPtr = windows[i];
                        fallbackTitle = title;
                    }
                }

                if (_osuWindowIds.Count == 0 && fallbackWinId != 0)
                {
                    _mcWindowId = fallbackWinId;
                    _mcWindowPtr = fallbackWinPtr;
                    JvmHost.AppendLog(
                        $"[SdlEventRouter] Resolved fallback Minecraft SDL_WindowID={fallbackWinId} (Title='{fallbackTitle}')");
                    if (NativeHooks.IsHostFocused)
                        PushWindowFocus(true);
                    return fallbackWinId;
                }
            }
        }
        catch
        {
        }

        return 0;
    }

    private static ulong GetTimestampNs()
    {
        if (_sdlGetTicksNs != null)
            return _sdlGetTicksNs();
        return (ulong)Environment.TickCount64 * 1_000_000UL;
    }

    public static bool PushMouseMotion(float x, float y, float xrel, float yrel, uint buttonStateMask)
    {
        var winId = EnsureMinecraftWindowId();
        if (winId == 0) return false;

        SdlEvent ev = default;
        var p = ev.Data;
        *(uint*)(p + 0) = SDL_EVENT_MOUSE_MOTION;
        *(ulong*)(p + 8) = GetTimestampNs();
        *(uint*)(p + 16) = winId;
        *(uint*)(p + 20) = 1; // which
        *(uint*)(p + 24) = buttonStateMask;
        *(float*)(p + 28) = x;
        *(float*)(p + 32) = y;
        *(float*)(p + 36) = xrel;
        *(float*)(p + 40) = yrel;

        EnqueueInjected(in ev, "MOUSE_MOTION");
        return true;
    }

    public static bool PushMouseButton(byte button, bool down, float x, float y)
    {
        var winId = EnsureMinecraftWindowId();
        if (winId == 0) return false;

        SdlEvent ev = default;
        var p = ev.Data;
        *(uint*)(p + 0) = down ? SDL_EVENT_MOUSE_BUTTON_DOWN : SDL_EVENT_MOUSE_BUTTON_UP;
        *(ulong*)(p + 8) = GetTimestampNs();
        *(uint*)(p + 16) = winId;
        *(uint*)(p + 20) = 1; // which
        p[24] = button; // 1=Left, 2=Middle, 3=Right
        p[25] = down ? (byte)1 : (byte)0;
        p[26] = 1; // clicks
        p[27] = 0;
        *(float*)(p + 28) = x;
        *(float*)(p + 32) = y;

        EnqueueInjected(in ev, down ? "MOUSE_DOWN" : "MOUSE_UP");
        return true;
    }

    public static bool PushMouseWheel(float wheelY, float mouseX, float mouseY)
    {
        var winId = EnsureMinecraftWindowId();
        if (winId == 0) return false;

        SdlEvent ev = default;
        var p = ev.Data;
        *(uint*)(p + 0) = SDL_EVENT_MOUSE_WHEEL;
        *(ulong*)(p + 8) = GetTimestampNs();
        *(uint*)(p + 16) = winId;
        *(uint*)(p + 20) = 1; // which
        *(float*)(p + 24) = 0f;
        *(float*)(p + 28) = wheelY;
        *(uint*)(p + 32) = 0; // SDL_MOUSEWHEEL_NORMAL
        *(float*)(p + 36) = mouseX;
        *(float*)(p + 40) = mouseY;
        *(int*)(p + 44) = 0;
        *(int*)(p + 48) = (int)MathF.Round(wheelY);

        EnqueueInjected(in ev, "MOUSE_WHEEL");
        return true;
    }

    public static bool PushKey(int virtualKey, bool down, ushort sdlMod = 0)
    {
        var winId = EnsureMinecraftWindowId();
        if (winId == 0) return false;

        var scancode = VirtualKeyToSdlScancode(virtualKey);
        if (scancode == 0) return false;

        if (scancode < SDL_SCANCODE_COUNT)
            _injectedKeyStates[scancode] = down ? (byte)1 : (byte)0;

        UpdateInjectedModState(virtualKey, down);
        var effectiveMod = (ushort)(sdlMod | _injectedModState);

        var keycode = _sdlGetKeyFromScancode != null
            ? _sdlGetKeyFromScancode(scancode, effectiveMod, 1)
            : scancode;

        SdlEvent ev = default;
        var p = ev.Data;
        *(uint*)(p + 0) = down ? SDL_EVENT_KEY_DOWN : SDL_EVENT_KEY_UP;
        *(ulong*)(p + 8) = GetTimestampNs();
        *(uint*)(p + 16) = winId;
        *(uint*)(p + 20) = 1; // which
        *(uint*)(p + 24) = scancode;
        *(uint*)(p + 28) = keycode;
        *(ushort*)(p + 32) = effectiveMod;
        *(ushort*)(p + 34) = (ushort)virtualKey;
        p[36] = down ? (byte)1 : (byte)0;
        p[37] = 0; // repeat

        EnqueueInjected(in ev, down ? "KEY_DOWN" : "KEY_UP");
        return true;
    }

    private static void UpdateInjectedModState(int virtualKey, bool down)
    {
        uint bit = virtualKey switch
        {
            0x10 or 0xA0 => SDL_KMOD_LSHIFT,
            0xA1 => SDL_KMOD_RSHIFT,
            0x11 or 0xA2 => SDL_KMOD_LCTRL,
            0xA3 => SDL_KMOD_RCTRL,
            0x12 or 0xA4 => SDL_KMOD_LALT,
            0xA5 => SDL_KMOD_RALT,
            _ => 0
        };

        if (bit != 0)
        {
            if (down)
                _injectedModState |= bit;
            else
                _injectedModState &= ~bit;
        }
        else if (virtualKey == 0x14 && down)
        {
            _injectedModState ^= SDL_KMOD_CAPS;
        }
    }

    public static bool PushTextInput(char c)
    {
        var winId = EnsureMinecraftWindowId();
        if (winId == 0) return false;

        var utf8 = Encoding.UTF8.GetBytes(new[] { c });
        var idx = Interlocked.Increment(ref _textRingIndex) & (TEXT_RING_SIZE - 1);
        if (_textRing[idx] == IntPtr.Zero)
            _textRing[idx] = Marshal.AllocHGlobal(16);

        var buf = _textRing[idx];
        var len = Math.Min(utf8.Length, 15);
        Marshal.Copy(utf8, 0, buf, len);
        ((byte*)buf)[len] = 0;

        SdlEvent ev = default;
        var p = ev.Data;
        *(uint*)(p + 0) = SDL_EVENT_TEXT_INPUT;
        *(ulong*)(p + 8) = GetTimestampNs();
        *(uint*)(p + 16) = winId;
        *(IntPtr*)(p + 24) = buf;

        EnqueueInjected(in ev, "TEXT_INPUT");
        return true;
    }

    public static bool PushWindowFocus(bool gained)
    {
        if (!gained)
        {
            Array.Clear(_injectedKeyStates);
            _injectedModState = 0;
        }

        var winId = EnsureMinecraftWindowId();
        if (winId == 0) return false;

        SdlEvent ev = default;
        var p = ev.Data;
        *(uint*)(p + 0) = gained ? SDL_EVENT_WINDOW_FOCUS_GAINED : SDL_EVENT_WINDOW_FOCUS_LOST;
        *(ulong*)(p + 8) = GetTimestampNs();
        *(uint*)(p + 16) = winId;

        _mcQueue.Enqueue(ev);
        return true;
    }

    private static void EnqueueInjected(in SdlEvent ev, string label)
    {
        _mcQueue.Enqueue(ev);
        if (!_loggedFirstInjected)
        {
            _loggedFirstInjected = true;
            JvmHost.AppendLog($"[SdlEventRouter] Injected first SDL event ({label}) for windowID={_mcWindowId}");
        }
    }

    public static uint VirtualKeyToSdlScancode(int vk)
    {
        if (vk >= 0x41 && vk <= 0x5A) // A-Z -> SDL_SCANCODE_A(4)..Z(29)
            return (uint)(4 + (vk - 0x41));
        if (vk >= 0x31 && vk <= 0x39) // 1-9 -> SDL_SCANCODE_1(30)..9(38)
            return (uint)(30 + (vk - 0x31));
        if (vk == 0x30) // 0 -> SDL_SCANCODE_0(39)
            return 39;
        if (vk >= 0x61 && vk <= 0x69) // KP_1..KP_9 -> 89..97
            return (uint)(89 + (vk - 0x61));
        if (vk == 0x60) // KP_0 -> 98
            return 98;
        if (vk >= 0x70 && vk <= 0x7B) // F1-F12 -> SDL_SCANCODE_F1(58)..F12(69)
            return (uint)(58 + (vk - 0x70));

        return vk switch
        {
            0x0D => 40, // Return
            0x1B => 41, // Escape
            0x08 => 42, // Backspace
            0x09 => 43, // Tab
            0x20 => 44, // Space
            0xBD => 45, // Minus
            0xBB => 46, // Equals
            0xDB => 47, // LeftBracket
            0xDD => 48, // RightBracket
            0xDC => 49, // Backslash
            0xBA => 51, // Semicolon
            0xDE => 52, // Apostrophe
            0xC0 => 53, // Grave
            0xBC => 54, // Comma
            0xBE => 55, // Period
            0xBF => 56, // Slash
            0x14 => 57, // CapsLock
            0x2D => 73, // Insert
            0x24 => 74, // Home
            0x21 => 75, // PageUp
            0x2E => 76, // Delete
            0x23 => 77, // End
            0x22 => 78, // PageDown
            0x27 => 79, // Right
            0x25 => 80, // Left
            0x28 => 81, // Down
            0x26 => 82, // Up
            0x11 or 0xA2 => 224, // LCtrl
            0xA3 => 228, // RCtrl
            0x10 or 0xA0 => 225, // LShift
            0xA1 => 229, // RShift
            0x12 or 0xA4 => 226, // LAlt
            0xA5 => 230, // RAlt
            _ => 0
        };
    }

    private static void SnapshotOsuWindows(IntPtr sdlModule)
    {
        var pGetWindows = GetProcAddress(sdlModule, "SDL_GetWindows");
        var pGetWindowId = GetProcAddress(sdlModule, "SDL_GetWindowID");
        if (pGetWindows == IntPtr.Zero || pGetWindowId == IntPtr.Zero)
            return;

        var getWindows = (delegate* unmanaged[Cdecl]<int*, IntPtr*>)pGetWindows;
        var getWindowId = (delegate* unmanaged[Cdecl]<IntPtr, uint>)pGetWindowId;

        var count = 0;
        var windows = getWindows(&count);
        if (windows != null && count > 0)
            for (var i = 0; i < count; i++)
            {
                var id = getWindowId(windows[i]);
                if (id != 0)
                    _osuWindowIds.Add(id);
            }
    }

    private static IntPtr ResolveJumpThunk(IntPtr pFunc)
    {
        return NativeThunkHelper.ResolveJumpThunk(pFunc);
    }

    private static void PatchJumpThunk(IntPtr pTarget, IntPtr pHook)
    {
        NativeThunkHelper.PatchJumpThunk(pTarget, pHook);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint GetEventWindowId(byte* ev)
    {
        var type = *(uint*)ev;
        if (type >= 0x200 && type < 0x500)
            return *(uint*)(ev + 16);
        return 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NormalizeOsuCloseEvent(byte* ev)
    {
        // When Minecraft's SDL window is alive, SDL3 has >=2 windows and no longer
        // automatically converts osu!'s SDL_EVENT_WINDOW_CLOSE_REQUESTED into SDL_EVENT_QUIT.
        // osu-framework's SDL3Window ignores SDL_EVENT_WINDOW_CLOSE_REQUESTED and only handles SDL_EVENT_QUIT.
        if (*(uint*)ev == SDL_EVENT_WINDOW_CLOSE_REQUESTED)
        {
            var winId = GetEventWindowId(ev);
            if (winId != 0 && _osuWindowIds.Contains(winId))
                *(uint*)ev = SDL_EVENT_QUIT;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsMinecraftWindowEvent(byte* ev)
    {
        var winId = GetEventWindowId(ev);
        return winId != 0 && !_osuWindowIds.Contains(winId);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ShouldSuppressMinecraftBackgroundEvent(byte* ev)
    {
        if (!NativeHooks.IsHostFocused)
            return false;

        var type = *(uint*)ev;
        if (type != SDL_EVENT_WINDOW_FOCUS_LOST &&
            type != SDL_EVENT_WINDOW_MINIMIZED &&
            type != SDL_EVENT_WINDOW_HIDDEN &&
            type != SDL_EVENT_WINDOW_OCCLUDED)
            return false;

        return _osuWindowIds.Count == 0 || IsMinecraftWindowEvent(ev);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsOsuWindowEvent(byte* ev)
    {
        var type = *(uint*)ev;
        if (type == SDL_EVENT_QUIT)
            return true;

        var winId = GetEventWindowId(ev);
        return winId != 0 && _osuWindowIds.Contains(winId);
    }

    private static void CopyOut(in SdlEvent src, IntPtr dst)
    {
        if (dst == IntPtr.Zero)
            return;
        fixed (byte* pSrc = src.Data)
        {
            Buffer.MemoryCopy(pSrc, (void*)dst, SDL_EVENT_SIZE, SDL_EVENT_SIZE);
        }
    }

    private static SdlEvent CopyIn(byte* src)
    {
        SdlEvent ev = default;
        Buffer.MemoryCopy(src, ev.Data, SDL_EVENT_SIZE, SDL_EVENT_SIZE);
        return ev;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static int Hooked_SDL_PeepEvents(IntPtr eventsPtr, int numevents, int action, uint minType, uint maxType)
    {
        if (action != SDL_GETEVENT || eventsPtr == IntPtr.Zero || numevents <= 0)
            return _realPeepEvents(eventsPtr, numevents, action, minType, maxType);

        var tid = GetCurrentThreadId();
        var isMcThread = _osuWindowIds.Count == 0 || (_minecraftThreadId != 0 && tid == _minecraftThreadId);

        var written = 0;
        var targetQueue = isMcThread ? _mcQueue : _osuQueue;

        while (written < numevents && targetQueue.TryDequeue(out var queued))
        {
            CopyOut(in queued, eventsPtr + written * SDL_EVENT_SIZE);
            written++;
        }

        if (written < numevents)
        {
            var tailPtr = eventsPtr + written * SDL_EVENT_SIZE;
            var pulled = _realPeepEvents(tailPtr, numevents - written, action, minType, maxType);

            for (var i = 0; i < pulled; i++)
            {
                var ev = (byte*)(tailPtr + i * SDL_EVENT_SIZE);
                NormalizeOsuCloseEvent(ev);
                if (ShouldSuppressMinecraftBackgroundEvent(ev))
                    continue;

                var isMc = IsMinecraftWindowEvent(ev);

                if (isMcThread)
                {
                    if (isMc)
                    {
                        if (!_loggedFirstMcEvent)
                        {
                            _loggedFirstMcEvent = true;
                            JvmHost.AppendLog(
                                $"[SdlEventRouter] Routed first SDL event (type=0x{*(uint*)ev:X}) to Minecraft thread.");
                        }

                        if (written != (int)((tailPtr + i * SDL_EVENT_SIZE - eventsPtr) / SDL_EVENT_SIZE))
                            Buffer.MemoryCopy(ev, (byte*)(eventsPtr + written * SDL_EVENT_SIZE), SDL_EVENT_SIZE,
                                SDL_EVENT_SIZE);
                        written++;
                    }
                    else if (IsOsuWindowEvent(ev))
                    {
                        _osuQueue.Enqueue(CopyIn(ev));
                    }
                    else
                    {
                        if (written != (int)((tailPtr + i * SDL_EVENT_SIZE - eventsPtr) / SDL_EVENT_SIZE))
                            Buffer.MemoryCopy(ev, (byte*)(eventsPtr + written * SDL_EVENT_SIZE), SDL_EVENT_SIZE,
                                SDL_EVENT_SIZE);
                        written++;
                    }
                }
                else
                {
                    if (isMc)
                    {
                        _mcQueue.Enqueue(CopyIn(ev));
                    }
                    else
                    {
                        if (written != (int)((tailPtr + i * SDL_EVENT_SIZE - eventsPtr) / SDL_EVENT_SIZE))
                            Buffer.MemoryCopy(ev, (byte*)(eventsPtr + written * SDL_EVENT_SIZE), SDL_EVENT_SIZE,
                                SDL_EVENT_SIZE);
                        written++;
                    }
                }
            }
        }

        return written;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_PollEvent(IntPtr eventPtr)
    {
        var tid = GetCurrentThreadId();
        var isMcThread = _osuWindowIds.Count == 0 || (_minecraftThreadId != 0 && tid == _minecraftThreadId);
        var targetQueue = isMcThread ? _mcQueue : _osuQueue;

        if (targetQueue.TryDequeue(out var queued))
        {
            CopyOut(in queued, eventPtr);
            return 1;
        }

        var scratch = stackalloc byte[SDL_EVENT_SIZE];
        var dst = eventPtr != IntPtr.Zero ? eventPtr : (IntPtr)scratch;

        for (var attempt = 0; attempt < 64; attempt++)
        {
            var res = _realPollEvent(dst);
            if (res == 0)
                return 0;

            var ev = (byte*)dst;
            NormalizeOsuCloseEvent(ev);
            if (ShouldSuppressMinecraftBackgroundEvent(ev))
                continue;

            if (isMcThread)
            {
                if (IsOsuWindowEvent(ev))
                {
                    _osuQueue.Enqueue(CopyIn(ev));
                    continue;
                }

                if (!_loggedFirstMcEvent && IsMinecraftWindowEvent(ev))
                {
                    _loggedFirstMcEvent = true;
                    JvmHost.AppendLog(
                        $"[SdlEventRouter] Routed first SDL_PollEvent (type=0x{*(uint*)ev:X}) to Minecraft thread.");
                }

                return 1;
            }

            if (IsMinecraftWindowEvent(ev))
            {
                _mcQueue.Enqueue(CopyIn(ev));
                continue;
            }

            return 1;
        }

        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_WaitEvent(IntPtr eventPtr)
    {
        var tid = GetCurrentThreadId();
        var isMcThread = _osuWindowIds.Count == 0 || (_minecraftThreadId != 0 && tid == _minecraftThreadId);
        var targetQueue = isMcThread ? _mcQueue : _osuQueue;

        if (targetQueue.TryDequeue(out var queued))
        {
            CopyOut(in queued, eventPtr);
            return 1;
        }

        return _realWaitEvent(eventPtr);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_WaitEventTimeout(IntPtr eventPtr, int timeoutMs)
    {
        var tid = GetCurrentThreadId();
        var isMcThread = _osuWindowIds.Count == 0 || (_minecraftThreadId != 0 && tid == _minecraftThreadId);
        var targetQueue = isMcThread ? _mcQueue : _osuQueue;

        if (targetQueue.TryDequeue(out var queued))
        {
            CopyOut(in queued, eventPtr);
            return 1;
        }

        return _realWaitEventTimeout(eventPtr, timeoutMs);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Hooked_SDL_Quit()
    {
        if (!JvmHost.IsHostExiting)
        {
            JvmHost.AppendLog(
                $"[SdlEventRouter] Intercepted SDL_Quit() from TID={GetCurrentThreadId()} to protect osu! window.");
            return;
        }

        _realQuit();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Hooked_SDL_QuitSubSystem(uint flags)
    {
        if (!JvmHost.IsHostExiting)
        {
            JvmHost.AppendLog(
                $"[SdlEventRouter] Intercepted SDL_QuitSubSystem(0x{flags:X}) from TID={GetCurrentThreadId()} to protect osu! window.");
            return;
        }

        _realQuitSubSystem(flags);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Hooked_SDL_DestroyWindow(IntPtr window)
    {
        if (!JvmHost.IsHostExiting && window != IntPtr.Zero && _sdlGetWindowId != null)
        {
            var id = _sdlGetWindowId(window);
            if (id != 0 && _osuWindowIds.Contains(id))
            {
                JvmHost.AppendLog(
                    $"[SdlEventRouter] Intercepted SDL_DestroyWindow(windowID={id}) to protect osu! window.");
                return;
            }
        }

        _realDestroyWindow(window);
    }

    private static void InstallCursorHooks(IntPtr sdlModule)
    {
        var pShowCursor = GetProcAddress(sdlModule, "SDL_ShowCursor");
        var realShowCursor = ResolveJumpThunk(pShowCursor);
        if (realShowCursor != IntPtr.Zero)
        {
            _realShowCursor = (delegate* unmanaged[Cdecl]<byte>)realShowCursor;
            PatchJumpThunk(pShowCursor, (IntPtr)(delegate* unmanaged[Cdecl]<byte>)&Hooked_SDL_ShowCursor);
        }

        var pHideCursor = GetProcAddress(sdlModule, "SDL_HideCursor");
        var realHideCursor = ResolveJumpThunk(pHideCursor);
        if (realHideCursor != IntPtr.Zero)
        {
            _realHideCursor = (delegate* unmanaged[Cdecl]<byte>)realHideCursor;
            PatchJumpThunk(pHideCursor, (IntPtr)(delegate* unmanaged[Cdecl]<byte>)&Hooked_SDL_HideCursor);
        }

        var pCursorVisible = GetProcAddress(sdlModule, "SDL_CursorVisible");
        var realCursorVisible = ResolveJumpThunk(pCursorVisible);
        if (realCursorVisible != IntPtr.Zero)
        {
            _realCursorVisible = (delegate* unmanaged[Cdecl]<byte>)realCursorVisible;
            PatchJumpThunk(pCursorVisible, (IntPtr)(delegate* unmanaged[Cdecl]<byte>)&Hooked_SDL_CursorVisible);
        }

        var pSetRel = GetProcAddress(sdlModule, "SDL_SetWindowRelativeMouseMode");
        var realSetRel = ResolveJumpThunk(pSetRel);
        if (realSetRel != IntPtr.Zero)
        {
            _realSetWindowRelativeMouseMode = (delegate* unmanaged[Cdecl]<IntPtr, byte, byte>)realSetRel;
            PatchJumpThunk(pSetRel,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte, byte>)&Hooked_SDL_SetWindowRelativeMouseMode);
        }

        var pGetRel = GetProcAddress(sdlModule, "SDL_GetWindowRelativeMouseMode");
        var realGetRel = ResolveJumpThunk(pGetRel);
        if (realGetRel != IntPtr.Zero)
        {
            _realGetWindowRelativeMouseMode = (delegate* unmanaged[Cdecl]<IntPtr, byte>)realGetRel;
            PatchJumpThunk(pGetRel,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte>)&Hooked_SDL_GetWindowRelativeMouseMode);
        }

        var pSetGrab = GetProcAddress(sdlModule, "SDL_SetWindowMouseGrab");
        var realSetGrab = ResolveJumpThunk(pSetGrab);
        if (realSetGrab != IntPtr.Zero)
        {
            _realSetWindowMouseGrab = (delegate* unmanaged[Cdecl]<IntPtr, byte, byte>)realSetGrab;
            PatchJumpThunk(pSetGrab,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte, byte>)&Hooked_SDL_SetWindowMouseGrab);
        }

        var pWarp = GetProcAddress(sdlModule, "SDL_WarpMouseInWindow");
        var realWarp = ResolveJumpThunk(pWarp);
        if (realWarp != IntPtr.Zero)
        {
            _realWarpMouseInWindow = (delegate* unmanaged[Cdecl]<IntPtr, float, float, void>)realWarp;
            PatchJumpThunk(pWarp,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, float, float, void>)&Hooked_SDL_WarpMouseInWindow);
        }
    }

    private static void InstallRenderHooks(IntPtr sdlModule)
    {
        var pGetSizeInPixels = GetProcAddress(sdlModule, "SDL_GetWindowSizeInPixels");
        if (pGetSizeInPixels != IntPtr.Zero)
            _sdlGetWindowSizeInPixels = (delegate* unmanaged[Cdecl]<IntPtr, int*, int*, byte>)pGetSizeInPixels;

        var pGetTitle = GetProcAddress(sdlModule, "SDL_GetWindowTitle");
        if (pGetTitle != IntPtr.Zero)
            _sdlGetWindowTitle = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)pGetTitle;

        var pCreateCtx = GetProcAddress(sdlModule, "SDL_GL_CreateContext");
        var realCreateCtx = ResolveJumpThunk(pCreateCtx);
        if (realCreateCtx != IntPtr.Zero)
        {
            _realGLCreateContext = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)realCreateCtx;
            PatchJumpThunk(pCreateCtx,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&Hooked_SDL_GL_CreateContext);
            JvmHost.AppendLog("[SdlEventRouter] Hooked SDL_GL_CreateContext for OpenGL context sharing.");
        }

        var pSwap = GetProcAddress(sdlModule, "SDL_GL_SwapWindow");
        var realSwap = ResolveJumpThunk(pSwap);
        if (realSwap != IntPtr.Zero)
        {
            _realGLSwapWindow = (delegate* unmanaged[Cdecl]<IntPtr, byte>)realSwap;
            PatchJumpThunk(pSwap, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte>)&Hooked_SDL_GL_SwapWindow);
            JvmHost.AppendLog("[SdlEventRouter] Hooked SDL_GL_SwapWindow for zero-stall OpenGL PBO capture.");
        }
        else
        {
            JvmHost.AppendLog(
                "[SdlEventRouter] Could not resolve SDL_GL_SwapWindow jump thunk; PrintWindow fallback will be used.");
        }

        var pVkGetInst = GetProcAddress(sdlModule, "SDL_Vulkan_GetVkGetInstanceProcAddr");
        var realVkGetInst = ResolveJumpThunk(pVkGetInst);
        if (realVkGetInst != IntPtr.Zero)
        {
            _realVulkanGetVkGetInstanceProcAddr = (delegate* unmanaged[Cdecl]<IntPtr>)realVkGetInst;
            PatchJumpThunk(pVkGetInst,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr>)&Hooked_SDL_Vulkan_GetVkGetInstanceProcAddr);
            JvmHost.AppendLog("[SdlEventRouter] Hooked SDL_Vulkan_GetVkGetInstanceProcAddr.");
        }

        var pVkCreateSurface = GetProcAddress(sdlModule, "SDL_Vulkan_CreateSurface");
        var realVkCreateSurface = ResolveJumpThunk(pVkCreateSurface);
        if (realVkCreateSurface != IntPtr.Zero)
        {
            _realVulkanCreateSurface =
                (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, ulong*, byte>)realVkCreateSurface;
            PatchJumpThunk(pVkCreateSurface,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, ulong*, byte>)
                &Hooked_SDL_Vulkan_CreateSurface);
            JvmHost.AppendLog("[SdlEventRouter] Hooked SDL_Vulkan_CreateSurface for Vulkan surface tracking.");
        }
    }

    private static void InstallFocusAndKeyboardHooks(IntPtr sdlModule)
    {
        var pFlags = GetProcAddress(sdlModule, "SDL_GetWindowFlags");
        var realFlags = ResolveJumpThunk(pFlags);
        if (realFlags != IntPtr.Zero)
        {
            _realGetWindowFlags = (delegate* unmanaged[Cdecl]<IntPtr, ulong>)realFlags;
            PatchJumpThunk(pFlags, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, ulong>)&Hooked_SDL_GetWindowFlags);
        }

        var pFocus = GetProcAddress(sdlModule, "SDL_GetKeyboardFocus");
        var realFocus = ResolveJumpThunk(pFocus);
        if (realFocus != IntPtr.Zero)
        {
            _realGetKeyboardFocus = (delegate* unmanaged[Cdecl]<IntPtr>)realFocus;
            PatchJumpThunk(pFocus, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr>)&Hooked_SDL_GetKeyboardFocus);
        }

        var pKeyState = GetProcAddress(sdlModule, "SDL_GetKeyboardState");
        var realKeyState = ResolveJumpThunk(pKeyState);
        if (realKeyState != IntPtr.Zero)
        {
            _realGetKeyboardState = (delegate* unmanaged[Cdecl]<int*, byte*>)realKeyState;
            PatchJumpThunk(pKeyState, (IntPtr)(delegate* unmanaged[Cdecl]<int*, byte*>)&Hooked_SDL_GetKeyboardState);
        }

        var pModState = GetProcAddress(sdlModule, "SDL_GetModState");
        var realModState = ResolveJumpThunk(pModState);
        if (realModState != IntPtr.Zero)
        {
            _realGetModState = (delegate* unmanaged[Cdecl]<uint>)realModState;
            PatchJumpThunk(pModState, (IntPtr)(delegate* unmanaged[Cdecl]<uint>)&Hooked_SDL_GetModState);
        }

        var pSetFullscreen = GetProcAddress(sdlModule, "SDL_SetWindowFullscreen");
        var realSetFullscreen = ResolveJumpThunk(pSetFullscreen);
        if (realSetFullscreen != IntPtr.Zero)
        {
            _realSetWindowFullscreen = (delegate* unmanaged[Cdecl]<IntPtr, byte, byte>)realSetFullscreen;
            PatchJumpThunk(pSetFullscreen,
                (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, byte, byte>)&Hooked_SDL_SetWindowFullscreen);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static ulong Hooked_SDL_GetWindowFlags(IntPtr window)
    {
        var flags = _realGetWindowFlags(window);
        if (IsMinecraftWindowHandle(window))
        {
            if (NativeHooks.IsHostFocused)
            {
                flags |= SDL_WINDOW_INPUT_FOCUS | SDL_WINDOW_MOUSE_FOCUS;
                flags &= ~(SDL_WINDOW_HIDDEN | SDL_WINDOW_MINIMIZED | SDL_WINDOW_OCCLUDED);
            }

            if (_mcFullscreen)
                flags |= SDL_WINDOW_FULLSCREEN;
            else
                flags &= ~SDL_WINDOW_FULLSCREEN;
        }

        return flags;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_SetWindowFullscreen(IntPtr window, byte fullscreen)
    {
        if (IsMinecraftWindowHandle(window))
        {
            var fs = fullscreen != 0;
            _mcFullscreen = fs;
            JvmHost.AppendLog($"[SdlEventRouter] Minecraft requested fullscreen -> {fs}");
            FullscreenRequested?.Invoke(fs);
            return 1;
        }

        return _realSetWindowFullscreen(window, fullscreen);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr Hooked_SDL_GetKeyboardFocus()
    {
        var focus = _realGetKeyboardFocus();
        if (focus == IntPtr.Zero && NativeHooks.IsHostFocused)
        {
            EnsureMinecraftWindowId();
            if (_mcWindowPtr != IntPtr.Zero)
                return _mcWindowPtr;
        }

        return focus;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte* Hooked_SDL_GetKeyboardState(int* numkeys)
    {
        var count = 0;
        var realState = _realGetKeyboardState(&count);
        if (numkeys != null)
            *numkeys = count;

        if (!NativeHooks.IsHostFocused || (_osuWindowIds.Count > 0 && !IsMinecraftThread()))
            return realState;

        var merged = (byte*)_mergedKeyStatesPtr;
        var copyLen = Math.Min(Math.Max(count, 0), SDL_SCANCODE_COUNT);
        for (var i = 0; i < copyLen; i++)
        {
            var realBit = realState != null ? realState[i] : (byte)0;
            merged[i] = (byte)(realBit | _injectedKeyStates[i]);
        }

        return merged;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static uint Hooked_SDL_GetModState()
    {
        var realMod = _realGetModState();
        if (!NativeHooks.IsHostFocused || (_osuWindowIds.Count > 0 && !IsMinecraftThread()))
            return realMod;

        return realMod | _injectedModState;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsMinecraftThread()
    {
        return _osuWindowIds.Count == 0 || (_minecraftThreadId != 0 && GetCurrentThreadId() == _minecraftThreadId);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsMinecraftWindowHandle(IntPtr window)
    {
        if (window != IntPtr.Zero && _sdlGetWindowId != null)
        {
            var id = _sdlGetWindowId(window);
            if (id != 0)
                return !_osuWindowIds.Contains(id);
        }

        return IsMinecraftThread();
    }

    private static void NotifyCursorVisibilityChanged()
    {
        var visible = _mcCursorVisible && !_mcRelativeMouseMode;
        if (visible != _lastReportedCursorVisible)
        {
            _lastReportedCursorVisible = visible;
            JvmHost.AppendLog(
                $"[SdlEventRouter] Minecraft cursor visibility -> {visible} (cursorVisible={_mcCursorVisible}, relativeMode={_mcRelativeMouseMode})");
            CursorVisibilityRequested?.Invoke(visible);
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_ShowCursor()
    {
        if (IsMinecraftThread())
        {
            _mcCursorVisible = true;
            NotifyCursorVisibilityChanged();
            return 1;
        }

        return _realShowCursor();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_HideCursor()
    {
        if (IsMinecraftThread())
        {
            _mcCursorVisible = false;
            NotifyCursorVisibilityChanged();
            return 1;
        }

        return _realHideCursor();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_CursorVisible()
    {
        if (IsMinecraftThread())
            return (byte)(_mcCursorVisible ? 1 : 0);

        return _realCursorVisible();
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_SetWindowRelativeMouseMode(IntPtr window, byte enabled)
    {
        if (IsMinecraftWindowHandle(window))
        {
            _mcRelativeMouseMode = enabled != 0;
            NotifyCursorVisibilityChanged();
            return 1;
        }

        return _realSetWindowRelativeMouseMode(window, enabled);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_GetWindowRelativeMouseMode(IntPtr window)
    {
        if (IsMinecraftWindowHandle(window))
            return (byte)(_mcRelativeMouseMode ? 1 : 0);

        return _realGetWindowRelativeMouseMode(window);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_SetWindowMouseGrab(IntPtr window, byte grabbed)
    {
        if (IsMinecraftWindowHandle(window))
            return 1;

        return _realSetWindowMouseGrab(window, grabbed);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void Hooked_SDL_WarpMouseInWindow(IntPtr window, float x, float y)
    {
        if (IsMinecraftWindowHandle(window))
        {
            MinecraftInputRouter.SyncMousePosition((int)MathF.Round(x), (int)MathF.Round(y));
            CursorPositionRequested?.Invoke(x, y);
            return;
        }

        _realWarpMouseInWindow(window, x, y);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_GL_SwapWindow(IntPtr window)
    {
        if (window != IntPtr.Zero && IsMinecraftWindowHandle(window))
        {
            var mcWinId = EnsureMinecraftWindowId();
            var winId = _sdlGetWindowId != null ? _sdlGetWindowId(window) : 0;

            var isMainMcWindow = mcWinId != 0
                ? winId == mcWinId
                : !IsUtilitySdlWindow(window);

            if (isMainMcWindow)
            {
                int w = 0, h = 0;
                if (_sdlGetWindowSizeInPixels != null)
                    _sdlGetWindowSizeInPixels(window, &w, &h);

                if (w <= 0 || h <= 0)
                {
                    var viewport = stackalloc int[4];
                    NativeHooks.glGetIntegerv(NativeHooks.GL_VIEWPORT, viewport);
                    w = viewport[2];
                    h = viewport[3];
                }

                if (w >= 200 && h >= 200)
                    if (!WglDxInteropBridge.CaptureFrame(w, h) &&
                        !OpenGlContextSharing.CaptureToSharedTexture(w, h))
                        OpenGlPboCapture.CaptureFrame(w, h);
            }
        }

        return _realGLSwapWindow(window);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr Hooked_SDL_GL_CreateContext(IntPtr window)
    {
        var ctx = _realGLCreateContext(window);
        var isMc = window != IntPtr.Zero && IsMinecraftWindowHandle(window);
        var isUtil = window != IntPtr.Zero && IsUtilitySdlWindow(window);
        JvmHost.AppendLog(
            $"[SdlEventRouter] SDL_GL_CreateContext(window=0x{window:X}, ctx=0x{ctx:X}, isMc={isMc}, isUtil={isUtil})");
        if (ctx != IntPtr.Zero && isMc) OpenGlContextSharing.TryShareWithOsu(ctx);
        return ctx;
    }

    private static bool IsUtilitySdlWindow(IntPtr window)
    {
        if (_sdlGetWindowTitle == null)
            return false;

        var pTitle = _sdlGetWindowTitle(window);
        if (pTitle == IntPtr.Zero)
            return false;

        var title = Marshal.PtrToStringUTF8(pTitle) ?? string.Empty;
        return NativeHooks.IsUtilityWindowTitle(title);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static IntPtr Hooked_SDL_Vulkan_GetVkGetInstanceProcAddr()
    {
        if (!VulkanHooks.IsInstalled)
            VulkanHooks.Install(false);

        // Return SDL's real pointer (the patched vulkan-1.dll export thunk) so LWJGL's
        // VK.getFunctionProvider().getFunctionAddress("vkGetInstanceProcAddr") == SDL_Vulkan_GetVkGetInstanceProcAddr()
        // check in RenderPearl VulkanBackend.loadLibrary() passes.
        return _realVulkanGetVkGetInstanceProcAddr != null ? _realVulkanGetVkGetInstanceProcAddr() : IntPtr.Zero;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static byte Hooked_SDL_Vulkan_CreateSurface(IntPtr window, IntPtr instance, IntPtr allocator,
        ulong* surface)
    {
        if (!VulkanHooks.IsInstalled)
            VulkanHooks.Install(false);

        if (_realVulkanCreateSurface == null)
            return 0;

        var ok = _realVulkanCreateSurface(window, instance, allocator, surface);
        if (ok != 0 && surface != null && *surface != 0 &&
            window != IntPtr.Zero && IsMinecraftWindowHandle(window) && !IsUtilitySdlWindow(window))
            VulkanHooks.RegisterMinecraftSurface(*surface);
        return ok;
    }

    [StructLayout(LayoutKind.Sequential, Size = SDL_EVENT_SIZE)]
    public struct SdlEvent
    {
        public fixed byte Data[SDL_EVENT_SIZE];
    }
}