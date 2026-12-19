using System;
using System.Runtime.InteropServices;
using Minecraft4OSU.Core.Graphics;
using Minecraft4OSU.Core.Ipc;

namespace Minecraft4OSU.Core.Input;

public enum MinecraftMouseButton : byte
{
    Left = 1,
    Middle = 2,
    Right = 3,
    X1 = 4,
    X2 = 5
}

public static class MinecraftInputRouter
{
    public const uint WM_ACTIVATE = 0x0006;
    public const uint WM_SETFOCUS = 0x0007;
    public const uint WM_KILLFOCUS = 0x0008;
    public const uint WM_KEYDOWN = 0x0100;
    public const uint WM_KEYUP = 0x0101;
    public const uint WM_CHAR = 0x0102;
    public const uint WM_MOUSEMOVE = 0x0200;
    public const uint WM_LBUTTONDOWN = 0x0201;
    public const uint WM_LBUTTONUP = 0x0202;
    public const uint WM_RBUTTONDOWN = 0x0204;
    public const uint WM_RBUTTONUP = 0x0205;
    public const uint WM_MBUTTONDOWN = 0x0207;
    public const uint WM_MBUTTONUP = 0x0208;
    public const uint WM_MOUSEWHEEL = 0x020A;
    public const uint WM_XBUTTONDOWN = 0x020B;
    public const uint WM_XBUTTONUP = 0x020C;

    public const int WA_INACTIVE = 0;
    public const int WA_ACTIVE = 1;
    public const int MK_LBUTTON = 0x0001;
    public const int MK_RBUTTON = 0x0002;
    public const int MK_SHIFT = 0x0004;
    public const int MK_CONTROL = 0x0008;
    public const int MK_MBUTTON = 0x0010;
    public const int MK_XBUTTON1 = 0x0020;
    public const int MK_XBUTTON2 = 0x0040;

    private static int _lastMouseX;
    private static int _lastMouseY;
    private static float _virtualX;
    private static float _virtualY;
    private static bool _hasMousePos;
    private static uint _mouseButtonsMask;
    public static Action<InputPacket>? RemoteSink { get; set; }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);

    private static IntPtr EnsureHwnd()
    {
        var hwnd = NativeHooks.MinecraftHwnd;
        if (hwnd == IntPtr.Zero) NativeHooks.StartWindowWatcher();
        return hwnd;
    }

    public static void EnsureActive()
    {
        SendWindowActivated();
    }

    public static void SyncMousePosition(int x, int y)
    {
        _lastMouseX = x;
        _lastMouseY = y;
        _virtualX = x;
        _virtualY = y;
        _hasMousePos = true;
    }

    public static void SendWindowActivated()
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.WindowActivated });
            return;
        }

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushWindowFocus(true))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd != IntPtr.Zero)
        {
            PostMessage(hwnd, WM_ACTIVATE, WA_ACTIVE, IntPtr.Zero);
            PostMessage(hwnd, WM_SETFOCUS, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public static void SendWindowDeactivated()
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.WindowDeactivated });
            return;
        }

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushWindowFocus(false))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd != IntPtr.Zero)
        {
            PostMessage(hwnd, WM_ACTIVATE, WA_INACTIVE, IntPtr.Zero);
            PostMessage(hwnd, WM_KILLFOCUS, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public static void SendKeyDown(int virtualKey)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.KeyDown, Arg1 = virtualKey });
            return;
        }

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushKey(virtualKey, true))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        EnsureActive();
        var scanCode = MapVirtualKey((uint)virtualKey, 0);
        var lParam = (IntPtr)(1 | (scanCode << 16));
        PostMessage(hwnd, WM_KEYDOWN, virtualKey, lParam);
    }

    public static void SendKeyUp(int virtualKey)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.KeyUp, Arg1 = virtualKey });
            return;
        }

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushKey(virtualKey, false))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        var scanCode = MapVirtualKey((uint)virtualKey, 0);
        var lParam = (IntPtr)(1 | (scanCode << 16) | (1 << 30) | (1 << 31));
        PostMessage(hwnd, WM_KEYUP, virtualKey, lParam);
    }

    public static void SendChar(char c)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.Char, Arg1 = c });
            return;
        }

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushTextInput(c))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        PostMessage(hwnd, WM_CHAR, c, IntPtr.Zero);
    }

    public static void SendMouseMove(int x, int y)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.MouseMove, Arg1 = x, Arg2 = y });
            return;
        }

        var dx = _hasMousePos ? x - _lastMouseX : 0f;
        var dy = _hasMousePos ? y - _lastMouseY : 0f;
        _lastMouseX = x;
        _lastMouseY = y;
        _virtualX = x;
        _virtualY = y;
        _hasMousePos = true;

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushMouseMotion(x, y, dx, dy, _mouseButtonsMask))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        var lParam = (IntPtr)(uint)((y << 16) | (x & 0xFFFF));
        PostMessage(hwnd, WM_MOUSEMOVE, IntPtr.Zero, lParam);
    }

    public static void SendRelativeMouseMove(float dx, float dy)
    {
        if (dx == 0f && dy == 0f)
            return;

        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.RelativeMouseMove, Float1 = dx, Float2 = dy });
            return;
        }

        _virtualX += dx;
        _virtualY += dy;

        if (SdlEventRouter.IsInstalled) SdlEventRouter.PushMouseMotion(_virtualX, _virtualY, dx, dy, _mouseButtonsMask);
    }

    public static void SendMouseDown(MinecraftMouseButton button, int x, int y)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket
                { Type = InputPacketType.MouseDown, Arg1 = (int)button, Float1 = x, Float2 = y });
            return;
        }

        _lastMouseX = x;
        _lastMouseY = y;
        _hasMousePos = true;
        _mouseButtonsMask |= 1u << ((byte)button - 1);

        var sdlButton = (byte)button;
        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushMouseButton(sdlButton, true, x, y))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        EnsureActive();
        var (msg, wParamVal) = button switch
        {
            MinecraftMouseButton.Left => (WM_LBUTTONDOWN, MK_LBUTTON),
            MinecraftMouseButton.Middle => (WM_MBUTTONDOWN, MK_MBUTTON),
            MinecraftMouseButton.Right => (WM_RBUTTONDOWN, MK_RBUTTON),
            MinecraftMouseButton.X1 => (WM_XBUTTONDOWN, (1 << 16) | MK_XBUTTON1),
            MinecraftMouseButton.X2 => (WM_XBUTTONDOWN, (2 << 16) | MK_XBUTTON2),
            _ => (0u, 0)
        };
        if (msg == 0) return;

        var lParam = (IntPtr)(uint)((y << 16) | (x & 0xFFFF));
        PostMessage(hwnd, msg, wParamVal, lParam);
    }

    public static void SendMouseUp(MinecraftMouseButton button, int x, int y)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.MouseUp, Arg1 = (int)button, Float1 = x, Float2 = y });
            return;
        }

        _lastMouseX = x;
        _lastMouseY = y;
        _mouseButtonsMask &= ~(1u << ((byte)button - 1));

        var sdlButton = (byte)button;
        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushMouseButton(sdlButton, false, x, y))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        var (msg, wParamVal) = button switch
        {
            MinecraftMouseButton.Left => (WM_LBUTTONUP, 0),
            MinecraftMouseButton.Middle => (WM_MBUTTONUP, 0),
            MinecraftMouseButton.Right => (WM_RBUTTONUP, 0),
            MinecraftMouseButton.X1 => (WM_XBUTTONUP, 1 << 16),
            MinecraftMouseButton.X2 => (WM_XBUTTONUP, 2 << 16),
            _ => (0u, 0)
        };
        if (msg == 0) return;

        var lParam = (IntPtr)(uint)((y << 16) | (x & 0xFFFF));
        PostMessage(hwnd, msg, wParamVal, lParam);
    }

    public static void SendMouseWheel(int delta, int x, int y)
    {
        if (RemoteSink != null)
        {
            RemoteSink(new InputPacket { Type = InputPacketType.MouseWheel, Arg1 = delta, Float1 = x, Float2 = y });
            return;
        }

        if (SdlEventRouter.IsInstalled && SdlEventRouter.PushMouseWheel(delta / 120f, x, y))
            return;

        var hwnd = EnsureHwnd();
        if (hwnd == IntPtr.Zero) return;

        var pt = new NativeHooks.POINT { X = x, Y = y };
        NativeHooks.ClientToScreen(hwnd, ref pt);

        var wParam = (IntPtr)((delta << 16) & 0xFFFF0000);
        var lParam = (IntPtr)(uint)((pt.Y << 16) | (pt.X & 0xFFFF));
        PostMessage(hwnd, WM_MOUSEWHEEL, wParam, lParam);
    }
}