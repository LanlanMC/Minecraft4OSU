using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using Minecraft4OSU.Core.Graphics;
using Minecraft4OSU.Core.Input;
using Minecraft4OSU.Core.Ipc;
using Minecraft4OSU.Core.Jni;
using Minecraft4OSU.Core.Launcher;

namespace Minecraft4OSU.Host;

internal static class Program
{
    private const uint WM_CLOSE = 0x0010;

    private static readonly object _pipeWriteLock = new();
    private static NamedPipeClientStream? _pipe;
    private static readonly ManualResetEventSlim _exitSignal = new();
    private static volatile bool _shuttingDown;
    private static int _sentInitialFocus;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [STAThread]
    private static int Main(string[] args)
    {
        string? sessionId = null;
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], "--session", StringComparison.OrdinalIgnoreCase))
            {
                sessionId = args[i + 1];
                break;
            }

        if (string.IsNullOrEmpty(sessionId))
            return 1;

        try
        {
            _pipe = new NamedPipeClientStream(".", IpcProtocol.GetControlPipeName(sessionId), PipeDirection.InOut,
                PipeOptions.Asynchronous);
            _pipe.Connect(10000);

            if (!IpcProtocol.TryReadFrame(_pipe, out var firstType, out var firstPayload) ||
                firstType != ControlMessageType.LaunchConfig)
                return 2;

            LaunchConfigPayload cfg;
            using (var ms = new MemoryStream(firstPayload))
            using (var br = new BinaryReader(ms))
            {
                cfg = IpcProtocol.ReadLaunchConfig(br);
            }

            JvmHost.SetupLogging(cfg.DotMinecraftPath, "minecraft4osu_host.log");
            JvmHost.AppendLog(
                $"[Host] Connected session={sessionId}, version={cfg.VersionId}, size={cfg.InitWidth}x{cfg.InitHeight}");

            MinecraftLaunchStatus.StatusChanged += OnStatusChanged;
            NativeHooks.FullscreenRequested +=
                fs => SendControl(ControlMessageType.FullscreenRequested, w => w.Write(fs));
            SdlEventRouter.FullscreenRequested +=
                fs => SendControl(ControlMessageType.FullscreenRequested, w => w.Write(fs));
            SdlEventRouter.CursorVisibilityRequested += visible =>
                SendControl(ControlMessageType.CursorVisibility, w => w.Write(visible));
            SdlEventRouter.CursorPositionRequested += (x, y) => SendControl(ControlMessageType.CursorPosition, w =>
            {
                w.Write(x);
                w.Write(y);
            });
            JvmHost.Instance.OnMinecraftExited += () =>
            {
                SendControl(ControlMessageType.MinecraftExited, w =>
                {
                    w.Write(0);
                    w.Write(string.Empty);
                });
                _exitSignal.Set();
            };

            WglDxInteropBridge.EnableCrossProcessProducer(sessionId, SendSurfaceReady);
            VulkanCaptureBridge.EnableCrossProcessProducer(sessionId, SendSurfaceReady);
            PboSharedMemoryBridge.Instance.EnableCrossProcessProducer(sessionId, SendSurfaceReady);

            using var inputRing = SharedInputRing.OpenConsumer(IpcProtocol.GetInputRingName(sessionId));
            StartInputPump(inputRing);
            StartControlReader();

            var jvmDll = cfg.JvmDllPath;
            if (string.IsNullOrEmpty(jvmDll) || !File.Exists(jvmDll))
                jvmDll = JvmHost.FindDefaultJvmDll() ?? string.Empty;

            if (string.IsNullOrEmpty(jvmDll) || !File.Exists(jvmDll))
            {
                var err = "未找到可用的 jvm.dll (请安装 64 位 JDK 17/21/25)！";
                MinecraftLaunchStatus.Update(err, true);
                SendControl(ControlMessageType.MinecraftExited, w =>
                {
                    w.Write(3);
                    w.Write(err);
                });
                return 3;
            }

            NativeHooks.UpdateTargetResolution(
                cfg.InitWidth > 0 ? cfg.InitWidth : 1280,
                cfg.InitHeight > 0 ? cfg.InitHeight : 720);

            var (jvmOptions, gameArgs, mainClass) = PclLaunchIntegration.BuildPclLaunchContext(
                cfg.DotMinecraftPath,
                cfg.VersionId,
                string.IsNullOrEmpty(cfg.PlayerName) ? "Steve" : cfg.PlayerName,
                cfg.MaxMemoryMb > 0 ? cfg.MaxMemoryMb : 4096);

            PreinstallGraphicsHooks(jvmOptions);

            JvmHost.Instance.Initialize(jvmDll, jvmOptions);
            NativeHooks.StartWindowWatcher();
            JvmHost.Instance.CurrentInstanceName = cfg.VersionId;
            JvmHost.Instance.StartMinecraft(mainClass, gameArgs.ToArray(), ex =>
            {
                var msg = $"Minecraft 退出或异常: {ex.Message}";
                MinecraftLaunchStatus.Update(msg, true);
                SendControl(ControlMessageType.MinecraftExited, w =>
                {
                    w.Write(1);
                    w.Write(msg);
                });
                _exitSignal.Set();
            });

            _exitSignal.Wait();
            Thread.Sleep(150);
            Environment.Exit(0);
            return 0;
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[Host] Fatal error: {ex}");
            try
            {
                SendControl(ControlMessageType.MinecraftExited, w =>
                {
                    w.Write(1);
                    w.Write(ex.Message);
                });
            }
            catch
            {
            }

            return 1;
        }
    }

    private static void OnStatusChanged(string message, bool isError)
    {
        SendControl(ControlMessageType.StatusChanged, w =>
        {
            w.Write(message ?? string.Empty);
            w.Write(isError);
        });
    }

    private static void SendSurfaceReady(SurfaceReadyPayload surface)
    {
        if (Interlocked.Exchange(ref _sentInitialFocus, 1) == 0 && NativeHooks.IsHostFocused)
            MinecraftInputRouter.SendWindowActivated();

        SendControl(ControlMessageType.SurfaceReady, w => IpcProtocol.WriteSurfaceReady(w, surface));
    }

    private static void SendControl(ControlMessageType type, Action<BinaryWriter>? writePayload = null)
    {
        var pipe = _pipe;
        if (pipe == null || !pipe.IsConnected)
            return;

        lock (_pipeWriteLock)
        {
            try
            {
                if (pipe.IsConnected)
                    IpcProtocol.WriteFrame(pipe, type, writePayload);
            }
            catch
            {
            }
        }
    }

    private static void StartControlReader()
    {
        var t = new Thread(() =>
        {
            try
            {
                var pipe = _pipe;
                while (pipe != null && pipe.IsConnected && !_shuttingDown)
                {
                    if (!IpcProtocol.TryReadFrame(pipe, out var type, out var payload))
                        break;

                    using var ms = new MemoryStream(payload);
                    using var br = new BinaryReader(ms);

                    switch (type)
                    {
                        case ControlMessageType.Resize:
                            var w = br.ReadInt32();
                            var h = br.ReadInt32();
                            NativeHooks.UpdateTargetResolution(w, h);
                            break;

                        case ControlMessageType.FocusChanged:
                            var focused = br.ReadBoolean();
                            NativeHooks.SetHostFocused(focused);
                            if (focused)
                                MinecraftInputRouter.SendWindowActivated();
                            else
                                MinecraftInputRouter.SendWindowDeactivated();
                            break;

                        case ControlMessageType.GracefulShutdown:
                            _shuttingDown = true;
                            var hwnd = NativeHooks.MinecraftHwnd;
                            if (hwnd != IntPtr.Zero)
                                PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            else
                                _exitSignal.Set();
                            return;

                        case ControlMessageType.RequestPboFallback:
                            VulkanCaptureBridge.ForcePboFallback();
                            break;
                    }
                }
            }
            catch
            {
            }
            finally
            {
                // 父进程断开管道时自动结束子进程
                _exitSignal.Set();
            }
        })
        {
            Name = "Host-ControlReader",
            IsBackground = true
        };
        t.Start();
    }

    private static void StartInputPump(SharedInputRing ring)
    {
        var t = new Thread(() =>
        {
            while (!_shuttingDown)
            {
                var processed = false;
                while (ring.TryRead(out var pkt))
                {
                    processed = true;
                    switch (pkt.Type)
                    {
                        case InputPacketType.KeyDown:
                            MinecraftInputRouter.SendKeyDown(pkt.Arg1);
                            break;
                        case InputPacketType.KeyUp:
                            MinecraftInputRouter.SendKeyUp(pkt.Arg1);
                            break;
                        case InputPacketType.Char:
                            MinecraftInputRouter.SendChar((char)pkt.Arg1);
                            break;
                        case InputPacketType.MouseMove:
                            MinecraftInputRouter.SendMouseMove(pkt.Arg1, pkt.Arg2);
                            break;
                        case InputPacketType.MouseDown:
                            MinecraftInputRouter.SendMouseDown((MinecraftMouseButton)pkt.Arg1, (int)pkt.Float1,
                                (int)pkt.Float2);
                            break;
                        case InputPacketType.MouseUp:
                            MinecraftInputRouter.SendMouseUp((MinecraftMouseButton)pkt.Arg1, (int)pkt.Float1,
                                (int)pkt.Float2);
                            break;
                        case InputPacketType.MouseWheel:
                            MinecraftInputRouter.SendMouseWheel(pkt.Arg1, (int)pkt.Float1, (int)pkt.Float2);
                            break;
                        case InputPacketType.RelativeMouseMove:
                            MinecraftInputRouter.SendRelativeMouseMove(pkt.Float1, pkt.Float2);
                            break;
                        case InputPacketType.WindowActivated:
                            NativeHooks.SetHostFocused(true);
                            MinecraftInputRouter.SendWindowActivated();
                            break;
                        case InputPacketType.WindowDeactivated:
                            NativeHooks.SetHostFocused(false);
                            MinecraftInputRouter.SendWindowDeactivated();
                            break;
                    }
                }

                if (!processed)
                    Thread.Sleep(1);
            }
        })
        {
            Name = "Host-InputPump",
            IsBackground = true
        };
        t.Start();
    }

    private static void PreinstallGraphicsHooks(List<string> jvmOptions)
    {
        try
        {
            const string sdlPrefix = "-Dorg.lwjgl.sdl.libname=";
            foreach (var opt in jvmOptions)
                if (opt.StartsWith(sdlPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var sdlPath = opt.Substring(sdlPrefix.Length);
                    if (!string.IsNullOrEmpty(sdlPath) && File.Exists(sdlPath))
                    {
                        NativeLibrary.TryLoad(sdlPath, out _);
                        SdlEventRouter.Install(false);
                    }

                    break;
                }

            NativeLibrary.TryLoad("vulkan-1.dll", out _);
            VulkanHooks.Install(false);
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[Host] PreinstallGraphicsHooks warning: {ex.Message}");
        }
    }
}