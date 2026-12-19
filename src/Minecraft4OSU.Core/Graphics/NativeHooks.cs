using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Threading;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

public static unsafe class NativeHooks
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, UIntPtr uIdSubclass,
        IntPtr dwRefData);

    public const int GLFW_VISIBLE = 0x00020004;
    public const int GLFW_FALSE = 0;
    public const int GLFW_TRUE = 1;

    public const uint GL_COLOR_BUFFER_BIT = 0x00004000;
    public const uint GL_RGBA = 0x1908;
    public const uint GL_BGRA = 0x80E1;
    public const uint GL_UNSIGNED_BYTE = 0x1401;

    public const int SW_HIDE = 0;
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const int WS_POPUP = unchecked((int)0x80000000);
    public const int WS_CAPTION = 0x00C00000;
    public const int WS_THICKFRAME = 0x00040000;
    public const int WS_MINIMIZEBOX = 0x00020000;
    public const int WS_MAXIMIZEBOX = 0x00010000;
    public const int WS_SYSMENU = 0x00080000;
    public const int WS_BORDER = 0x00800000;
    public const int WS_DLGFRAME = 0x00400000;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_APPWINDOW = 0x00040000;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_ASYNCWINDOWPOS = 0x4000;
    public const uint PW_RENDERFULLCONTENT = 0x00000002;

    public const uint WM_SIZE = 0x0005;
    public const uint WM_ACTIVATE = 0x0006;
    public const uint WM_SETFOCUS = 0x0007;
    public const uint WM_KILLFOCUS = 0x0008;
    public const uint WM_NCACTIVATE = 0x0086;
    public const uint WM_WINDOWPOSCHANGING = 0x0046;
    public const uint WM_GETMINMAXINFO = 0x0024;
    public const uint WM_DISPLAYCHANGE = 0x007E;
    public const uint WM_DPICHANGED = 0x02E0;
    public const uint WM_NCDESTROY = 0x0082;
    public const int WA_INACTIVE = 0;
    public const int WA_ACTIVE = 1;

    public const int DEFAULT_WIDTH = 1920;
    public const int DEFAULT_HEIGHT = 1080;

    public const uint GL_VIEWPORT = 0x0BA2;

    private static volatile int _targetWidth = DEFAULT_WIDTH;
    private static volatile int _targetHeight = DEFAULT_HEIGHT;

    private static volatile IntPtr _osuHwnd = IntPtr.Zero;
    private static volatile bool _isHostFocused = true;

    private static volatile IntPtr _minecraftHwnd = IntPtr.Zero;
    private static bool _watcherStarted;
    private static readonly object _lock = new();

    private static SubclassProc? _subclassProc;

    public static int TargetWidth => _targetWidth;
    public static int TargetHeight => _targetHeight;

    public static int TARGET_WIDTH => _targetWidth;
    public static int TARGET_HEIGHT => _targetHeight;

    public static IntPtr OsuHwnd => _osuHwnd;
    public static bool IsHostFocused => _isHostFocused;

    public static IntPtr MinecraftHwnd => _minecraftHwnd;

    public static void SetHostFocused(bool focused)
    {
        _isHostFocused = focused;
    }

    /// <summary>
    ///     当 Minecraft 内部尝试切换全屏/窗口化时触发，由外部 osu! 宿主窗口代为执行。
    /// </summary>
    public static event Action<bool>? FullscreenRequested;

    public static void SetOsuWindow(IntPtr osuHwnd)
    {
        _osuHwnd = osuHwnd;
        JvmHost.AppendLog($"[NativeHooks] Registered osu! host window handle: 0x{osuHwnd:X8}");
    }

    public static bool IsUtilityWindowTitle(string title)
    {
        if (string.IsNullOrEmpty(title)) return false;
        return title.Contains("Hidden", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Utility", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Dummy", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Worker", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("Helper", StringComparison.OrdinalIgnoreCase) ||
               title.Contains("RenderPearl", StringComparison.OrdinalIgnoreCase);
    }

    public static void UpdateTargetResolution(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        if (_targetWidth == width && _targetHeight == height) return;

        _targetWidth = width;
        _targetHeight = height;

        JvmHost.AppendLog($"[NativeHooks] Updating target resolution to {width}x{height}");

        if (_minecraftHwnd != IntPtr.Zero)
        {
            SetWindowPos(_minecraftHwnd, 1, -20000, -20000, width, height,
                SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_ASYNCWINDOWPOS);
            PostMessage(_minecraftHwnd, WM_SIZE, IntPtr.Zero, (height << 16) | (width & 0xFFFF));
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr CreateCompatibleBitmap(IntPtr hDC, int nWidth, int nHeight);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll", SetLastError = true)]
    public static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, void* lpvBits,
        BITMAPINFO* lpbi, uint uUsage);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass,
        IntPtr dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, UIntPtr uIdSubclass);

    [DllImport("comctl32.dll", SetLastError = true)]
    public static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    public static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    public static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    [DllImport("opengl32.dll", SetLastError = true)]
    public static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, void* pixels);

    [DllImport("opengl32.dll", SetLastError = true)]
    public static extern void glGetIntegerv(uint pname, int* data);

    public static void Reset()
    {
        lock (_lock)
        {
            _minecraftHwnd = IntPtr.Zero;
            _watcherStarted = false;
        }

        OpenGlPboCapture.Reset();
        VulkanHooks.Reset();
    }

    public static void StartWindowWatcher()
    {
        lock (_lock)
        {
            if (_watcherStarted) return;
            _watcherStarted = true;
        }

        var thread = new Thread(() =>
        {
            var currentPid = (uint)Environment.ProcessId;
            var iteration = 0;

            while (_minecraftHwnd == IntPtr.Zero)
            {
                if (!SdlEventRouter.IsInstalled)
                    SdlEventRouter.Install(false);
                if (!VulkanHooks.IsInstalled)
                    VulkanHooks.Install(false);

                try
                {
                    EnumWindows((hWnd, lParam) =>
                    {
                        GetWindowThreadProcessId(hWnd, out var pid);
                        if (pid == currentPid)
                        {
                            if (hWnd == _osuHwnd)
                                return true; // 精准排除 osu! 宿主主窗口

                            var sbTitle = new StringBuilder(256);
                            GetWindowText(hWnd, sbTitle, 256);
                            var title = sbTitle.ToString();

                            if (title.StartsWith("osu!", StringComparison.OrdinalIgnoreCase) ||
                                title.StartsWith("Minecraft4OSU", StringComparison.OrdinalIgnoreCase))
                                return true; // 忽略宿主自身窗口

                            var sbClass = new StringBuilder(256);
                            GetClassName(hWnd, sbClass, 256);
                            var className = sbClass.ToString();

                            // 严格排除任何辅助/离屏工具窗口 (如 RenderPearl Hidden Utility Window)
                            if (IsUtilityWindowTitle(title)) return true; // 忽略辅助窗口，继续寻找真正的游戏主窗口

                            // 检查窗口尺寸，过滤 0x0 或 1x1 等不可见/微型辅助窗口
                            GetWindowRect(hWnd, out var rc);
                            var w = rc.Right - rc.Left;
                            var h = rc.Bottom - rc.Top;
                            if (w > 0 && h > 0 && (w < 200 || h < 200)) return true; // 忽略过小的辅助窗口

                            // 真正主窗口判定：
                            // 1. 标题明确包含 "Minecraft" 且不是 utility
                            // 2. 或者类名为 GLFW / SDL，且标题包含游戏相关字样（或标题不为空且不是宿主）
                            var isMinecraftMain = false;

                            if (title.Contains("Minecraft", StringComparison.OrdinalIgnoreCase))
                                isMinecraftMain = true;
                            else if (!string.IsNullOrEmpty(title) &&
                                     (className.Contains("GLFW", StringComparison.OrdinalIgnoreCase) ||
                                      className.Contains("SDL", StringComparison.OrdinalIgnoreCase)))
                                isMinecraftMain = true;

                            if (isMinecraftMain)
                            {
                                _minecraftHwnd = hWnd;
                                JvmHost.AppendLog(
                                    $"[NativeHooks] Found REAL Minecraft main window: hWnd=0x{hWnd:X8}, Class='{className}', Title='{title}', Rect={w}x{h}");
                                SetupMinecraftWindow(hWnd);
                                StartFrameCapture(hWnd);
                                return false; // 找到真正主窗口后停止枚举
                            }
                        }

                        return true;
                    }, IntPtr.Zero);
                }
                catch (Exception ex)
                {
                    JvmHost.AppendLog($"[NativeHooks] EnumWindows error: {ex.Message}");
                }

                if (_minecraftHwnd == IntPtr.Zero)
                {
                    iteration++;
                    // 启动前 500 次（约 5 秒内）采用 10ms 极速轮询，在窗口刚创建第一瞬间立刻捕获并消除标题栏
                    Thread.Sleep(iteration < 500 ? 10 : 100);
                }
            }
        })
        {
            Name = "Minecraft-Window-Watcher",
            IsBackground = true
        };

        thread.Start();
    }

    private static IntPtr MinecraftSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam,
        UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        switch (uMsg)
        {
            case WM_WINDOWPOSCHANGING:
            {
                // 在 Win32 消息最源头彻底锁死离屏位置 (-20000, -20000) 和当前目标分辨率 (_targetWidth x _targetHeight)！
                // 彻底阻断任何居中弹窗、以及全屏/无边框/窗口化切换导致的 DPI 累加缩放放大！
                if (lParam != IntPtr.Zero)
                {
                    var pos = (WINDOWPOS*)lParam;

                    // 检测来自 Minecraft/GLFW 自身的全屏切换请求（如视频设置中的全屏开关）
                    if ((pos->x != -20000 || pos->y != -20000) && (pos->flags & SWP_NOZORDER) == 0)
                    {
                        if (pos->hwndInsertAfter == -1) // HWND_TOPMOST
                        {
                            pos->hwndInsertAfter = 1; // HWND_BOTTOM
                            FullscreenRequested?.Invoke(true);
                        }
                        else if (pos->hwndInsertAfter == -2) // HWND_NOTOPMOST
                        {
                            pos->hwndInsertAfter = 1; // HWND_BOTTOM
                            FullscreenRequested?.Invoke(false);
                        }
                    }

                    pos->x = -20000;
                    pos->y = -20000;
                    pos->cx = _targetWidth;
                    pos->cy = _targetHeight;
                    pos->flags &= ~SWP_NOMOVE; // 强制应用重写的位置
                    pos->flags &= ~SWP_NOSIZE; // 强制应用重写的尺寸
                }

                break;
            }

            case WM_GETMINMAXINFO:
            {
                // 锁死窗口最小与最大尺寸追踪为当前目标分辨率，防止任何系统缩放扰乱 Minecraft 视口
                if (lParam != IntPtr.Zero)
                {
                    var mmi = (MINMAXINFO*)lParam;
                    mmi->ptMaxSize.X = _targetWidth;
                    mmi->ptMaxSize.Y = _targetHeight;
                    mmi->ptMinTrackSize.X = _targetWidth;
                    mmi->ptMinTrackSize.Y = _targetHeight;
                    mmi->ptMaxTrackSize.X = _targetWidth;
                    mmi->ptMaxTrackSize.Y = _targetHeight;
                    return IntPtr.Zero;
                }

                break;
            }

            case WM_DISPLAYCHANGE:
            case WM_DPICHANGED:
            {
                // 彻底拦截显示分辨率与 DPI 变更通知，阻止 GLFW/SDL 动态重新计算视口比例与缩放！
                return IntPtr.Zero;
            }

            case WM_KILLFOCUS:
            {
                if (_isHostFocused)
                    return IntPtr.Zero;
                break;
            }

            case WM_ACTIVATE:
            {
                if (_isHostFocused && ((int)wParam & 0xFFFF) == WA_INACTIVE)
                    return IntPtr.Zero;
                break;
            }

            case WM_NCACTIVATE:
            {
                if (_isHostFocused && wParam == IntPtr.Zero)
                    return IntPtr.Zero;
                break;
            }

            case WM_NCDESTROY:
            {
                if (_subclassProc != null) RemoveWindowSubclass(hWnd, _subclassProc, uIdSubclass);
                break;
            }
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private static void SetupMinecraftWindow(IntPtr hWnd)
    {
        try
        {
            // 1. 彻底移除所有标题栏、边框、系统菜单等样式，设置为纯净无边框 WS_POPUP
            var style = GetWindowLong(hWnd, GWL_STYLE);
            style &= ~(WS_CAPTION | WS_THICKFRAME | WS_MINIMIZEBOX | WS_MAXIMIZEBOX | WS_SYSMENU | WS_BORDER |
                       WS_DLGFRAME);
            style |= WS_POPUP;
            SetWindowLong(hWnd, GWL_STYLE, style);

            // 2. 移除任务栏图标，设置为 ToolWindow
            var exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
            exStyle &= ~WS_EX_APPWINDOW;
            exStyle |= WS_EX_TOOLWINDOW;
            SetWindowLong(hWnd, GWL_EXSTYLE, exStyle);

            // 3. 挂载子类化过程，从源头锁死尺寸与消息拦截
            _subclassProc = MinecraftSubclassProc;
            SetWindowSubclass(hWnd, _subclassProc, 1001, IntPtr.Zero);

            // 4. 应用样式并立即强制移到深层离屏 (-20000, -20000)，尺寸设为当前目标物理分辨率
            SetWindowPos(hWnd, 1 /* HWND_BOTTOM */, -20000, -20000, _targetWidth, _targetHeight,
                SWP_NOACTIVATE | SWP_FRAMECHANGED);

            if (!SdlEventRouter.IsInstalled)
                SdlEventRouter.Install(false);

            if (_isHostFocused)
            {
                if (SdlEventRouter.IsInstalled)
                    SdlEventRouter.PushWindowFocus(true);

                PostMessage(hWnd, WM_ACTIVATE, WA_ACTIVE, IntPtr.Zero);
                PostMessage(hWnd, WM_SETFOCUS, IntPtr.Zero, IntPtr.Zero);
            }

            JvmHost.AppendLog(
                $"[NativeHooks] Subclassed and locked window 0x{hWnd:X8} to off-screen {_targetWidth}x{_targetHeight} without titlebar");
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[NativeHooks] SetupMinecraftWindow failed: {ex.Message}");
        }
    }

    private static void StartFrameCapture(IntPtr hWnd)
    {
        var captureThread = new Thread(() =>
        {
            var currentWidth = _targetWidth;
            var currentHeight = _targetHeight;
            var hdcSrc = GetDC(hWnd);
            var hdcMem = CreateCompatibleDC(hdcSrc);
            var hBitmap = CreateCompatibleBitmap(hdcSrc, currentWidth, currentHeight);
            var hOldBmp = SelectObject(hdcMem, hBitmap);

            var bmi = new BITMAPINFO();
            bmi.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
            bmi.bmiHeader.biWidth = currentWidth;
            bmi.bmiHeader.biHeight = -currentHeight; // 负值表示 Top-Down 正立位图
            bmi.bmiHeader.biPlanes = 1;
            bmi.bmiHeader.biBitCount = 32;
            bmi.bmiHeader.biCompression = 0; // BI_RGB

            var bufferSize = currentWidth * currentHeight * 4;
            var pixelBuffer = Marshal.AllocHGlobal(bufferSize);

            var firstFrameLogged = false;

            try
            {
                while (_minecraftHwnd != IntPtr.Zero)
                {
                    var reqWidth = _targetWidth;
                    var reqHeight = _targetHeight;

                    // 动态检测分辨率变更并自适应重建位图与传输缓冲区
                    if (reqWidth != currentWidth || reqHeight != currentHeight)
                    {
                        SelectObject(hdcMem, hOldBmp);
                        DeleteObject(hBitmap);
                        Marshal.FreeHGlobal(pixelBuffer);

                        currentWidth = reqWidth;
                        currentHeight = reqHeight;

                        hBitmap = CreateCompatibleBitmap(hdcSrc, currentWidth, currentHeight);
                        hOldBmp = SelectObject(hdcMem, hBitmap);

                        bmi.bmiHeader.biWidth = currentWidth;
                        bmi.bmiHeader.biHeight = -currentHeight;

                        bufferSize = currentWidth * currentHeight * 4;
                        pixelBuffer = Marshal.AllocHGlobal(bufferSize);

                        JvmHost.AppendLog(
                            $"[NativeHooks] Frame capture recreated for resolution {currentWidth}x{currentHeight}");
                    }

                    // 若检测到窗口意外偏离离屏或尺寸与目标不一致，拉回 (-20000, -20000) 并同步目标尺寸
                    var needsSync = GetWindowRect(hWnd, out var winRect) &&
                                    (winRect.Left > -10000 || winRect.Right - winRect.Left != currentWidth ||
                                     winRect.Bottom - winRect.Top != currentHeight);
                    if (!needsSync && GetClientRect(hWnd, out var clientRect))
                        needsSync = clientRect.Right - clientRect.Left != currentWidth ||
                                    clientRect.Bottom - clientRect.Top != currentHeight;

                    if (needsSync)
                    {
                        SetWindowPos(hWnd, 1, -20000, -20000, currentWidth, currentHeight,
                            SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_ASYNCWINDOWPOS);
                        PostMessage(hWnd, WM_SIZE, IntPtr.Zero, (currentHeight << 16) | (currentWidth & 0xFFFF));
                    }

                    // 一旦 WGL_NV_DX_interop2、OpenGL 共享纹理、PBO 或 Vulkan 采集就绪，立即退出低效的 PrintWindow + 60fps 轮询循环
                    if (WglDxInteropBridge.IsActive || OpenGlContextSharing.IsShared || OpenGlPboCapture.IsActive ||
                        VulkanCaptureBridge.IsActive)
                    {
                        JvmHost.AppendLog(
                            "[NativeHooks] High-speed graphics capture is active; retiring PrintWindow fallback thread.");
                        break;
                    }

                    var printed = PrintWindow(hWnd, hdcMem, PW_RENDERFULLCONTENT);
                    if (!printed) printed = PrintWindow(hWnd, hdcMem, 0);

                    if (printed)
                    {
                        GetDIBits(hdcMem, hBitmap, 0, (uint)currentHeight, (void*)pixelBuffer, &bmi, 0);

                        // 极速 SIMD 转换：将 GDI 的 BGRA 转换为标准的 RGBA 并置 Alpha=255，修复画面颜色发蓝发青
                        ConvertBgraToRgba((byte*)pixelBuffer, currentWidth * currentHeight);

                        PboSharedMemoryBridge.Instance.NotifyFrameReady(pixelBuffer, currentWidth, currentHeight,
                            IntPtr.Zero, false);

                        if (!firstFrameLogged)
                        {
                            firstFrameLogged = true;
                            JvmHost.AppendLog(
                                $"[NativeHooks] First frame successfully captured from hWnd=0x{hWnd:X8} ({currentWidth}x{currentHeight})");
                        }
                    }

                    Thread.Sleep(16); // Fallback ~60fps until OpenGL PBO capture takes over
                }
            }
            catch (Exception ex)
            {
                JvmHost.AppendLog($"[NativeHooks] Frame capture thread exception: {ex.Message}");
            }
            finally
            {
                SelectObject(hdcMem, hOldBmp);
                DeleteObject(hBitmap);
                DeleteDC(hdcMem);
                ReleaseDC(hWnd, hdcSrc);
                Marshal.FreeHGlobal(pixelBuffer);
            }
        })
        {
            Name = "Minecraft-Frame-Capture",
            IsBackground = true
        };

        captureThread.Start();
    }


    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.AggressiveInlining)]
    public static void ConvertBgraToRgba(byte* ptr, int pixelCount)
    {
        ConvertBgraToRgbaCopy(ptr, ptr, pixelCount);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization | MethodImplOptions.AggressiveInlining)]
    public static void ConvertBgraToRgbaCopy(byte* src, byte* dst, int pixelCount)
    {
        var i = 0;
        var byteCount = pixelCount * 4;

        // 硬件加速 SIMD 通道 (Vector128 Shuffle)
        if (Vector128.IsHardwareAccelerated && byteCount >= Vector128<byte>.Count)
        {
            var shuffleMask = Vector128.Create(
                2, 1, 0, 255,
                6, 5, 4, 255,
                10, 9, 8, 255,
                14, 13, 12, 255
            );
            var alphaMask = Vector128.Create(
                0, 0, 0, 255,
                0, 0, 0, 255,
                0, 0, 0, 255,
                0, 0, 0, 255
            );

            var simdBits = byteCount - Vector128<byte>.Count;
            while (i <= simdBits)
            {
                var vec = Vector128.Load(src + i);
                var shuffled = Vector128.Shuffle(vec, shuffleMask);
                var result = shuffled | alphaMask;
                result.Store(dst + i);
                i += Vector128<byte>.Count;
            }
        }

        // 标量快速通道 (每次 4 字节位运算交换 B-R 并置 Alpha=0xFF)
        var uSrc = (uint*)(src + i);
        var uDst = (uint*)(dst + i);
        var remainingPixels = (byteCount - i) / 4;
        for (var p = 0; p < remainingPixels; p++)
        {
            var val = uSrc[p];
            uDst[p] = (val & 0x0000FF00) | ((val & 0x00FF0000) >> 16) | ((val & 0x000000FF) << 16) | 0xFF000000;
        }
    }

    public static void SetMinecraftHwnd(IntPtr hwnd)
    {
        _minecraftHwnd = hwnd;
        if (hwnd != IntPtr.Zero)
        {
            SetupMinecraftWindow(hwnd);
            StartFrameCapture(hwnd);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }
}