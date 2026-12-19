using System;
using System.Runtime.InteropServices;

namespace Minecraft4OSU.Core.Graphics;

/// <summary>
///     Shared x64 jump-thunk resolution and patching helpers for SDL3 and Vulkan DLL exports.
/// </summary>
internal static unsafe class NativeThunkHelper
{
    private const uint PAGE_EXECUTE_READWRITE = 0x40;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(IntPtr lpAddress, nuint dwSize, uint flNewProtect,
        out uint lpflOldProtect);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FlushInstructionCache(IntPtr hProcess, IntPtr lpBaseAddress, nuint dwSize);

    /// <summary>
    ///     Resolves the real target address from an x64 DLL export thunk (<c>48 FF 25 disp32</c>,
    ///     <c>FF 25 disp32</c>, or <c>E9 rel32</c>). Returns <see cref="IntPtr.Zero" /> if unrecognized
    ///     or already patched with our <c>mov rax, imm64; jmp rax</c> hook.
    /// </summary>
    public static IntPtr ResolveJumpThunk(IntPtr pFunc)
    {
        if (pFunc == IntPtr.Zero)
            return IntPtr.Zero;

        var b = (byte*)pFunc;
        if (b[0] == 0x48 && b[1] == 0xFF && b[2] == 0x25)
        {
            var disp = *(int*)(b + 3);
            var slot = (IntPtr)(b + 7 + disp);
            return *(IntPtr*)slot;
        }

        if (b[0] == 0xFF && b[1] == 0x25)
        {
            var disp = *(int*)(b + 2);
            var slot = (IntPtr)(b + 6 + disp);
            return *(IntPtr*)slot;
        }

        if (b[0] == 0xE9)
        {
            var rel = *(int*)(b + 1);
            return (IntPtr)(b + 5 + rel);
        }

        return IntPtr.Zero;
    }

    public static bool PatchJumpThunk(IntPtr pTarget, IntPtr pHook)
    {
        if (pTarget == IntPtr.Zero || pHook == IntPtr.Zero)
            return false;

        if (!VirtualProtect(pTarget, 16, PAGE_EXECUTE_READWRITE, out var oldProtect))
            return false;

        var code = (byte*)pTarget;
        code[0] = 0x48;
        code[1] = 0xB8;
        *(long*)(code + 2) = pHook.ToInt64();
        code[10] = 0xFF;
        code[11] = 0xE0;

        VirtualProtect(pTarget, 16, oldProtect, out _);
        FlushInstructionCache(GetCurrentProcess(), pTarget, 16);
        return true;
    }
}