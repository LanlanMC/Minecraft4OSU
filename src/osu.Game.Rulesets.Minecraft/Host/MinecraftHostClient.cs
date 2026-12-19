using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using Minecraft4OSU.Core.Input;
using Minecraft4OSU.Core.Ipc;
using Minecraft4OSU.Core.Launcher;

namespace osu.Game.Rulesets.Minecraft.Ipc;

public sealed class MinecraftHostClient
{
    private static readonly Lazy<MinecraftHostClient> _instance = new(() => new MinecraftHostClient());

    private readonly object _lock = new();
    private readonly object _pipeWriteLock = new();
    private Process? _hostProcess;
    private SharedInputRing? _inputRing;
    private volatile bool _isMinecraftCursorVisible = true;
    private volatile bool _isRunning;

    private Win32JobObject? _jobObject;
    private volatile bool _lastHostFocused = true;
    private NamedPipeServerStream? _pipe;
    private string? _runningInstanceName;

    private MinecraftHostClient()
    {
        MinecraftInputRouter.RemoteSink = SendInput;
    }

    public static MinecraftHostClient Instance => _instance.Value;

    public bool IsRunning => _isRunning && _hostProcess != null && !_hostProcess.HasExited;
    public bool IsMinecraftCursorVisible => _isMinecraftCursorVisible;
    public string? CurrentInstanceName => IsRunning ? _runningInstanceName : null;
    public string? CurrentSessionId { get; private set; }

    public SurfaceReadyPayload? LatestSurface { get; private set; }
    public int TargetWidth { get; private set; } = 1280;

    public int TargetHeight { get; private set; } = 720;

    public event Action<SurfaceReadyPayload>? SurfaceReady;
    public event Action<bool>? FullscreenRequested;
    public event Action<bool>? CursorVisibilityRequested;
    public event Action<float, float>? CursorPositionRequested;
    public event Action? OnMinecraftExited;

    public void UpdateTargetResolution(int width, int height)
    {
        if (width <= 0 || height <= 0)
            return;

        TargetWidth = width;
        TargetHeight = height;

        if (IsRunning)
            SendControl(ControlMessageType.Resize, w =>
            {
                w.Write(width);
                w.Write(height);
            });
    }

    public void SendFocusChanged(bool focused)
    {
        _lastHostFocused = focused;
        if (!IsRunning)
            return;

        SendControl(ControlMessageType.FocusChanged, w => w.Write(focused));
    }

    public void RequestPboFallback()
    {
        if (!IsRunning)
            return;

        SendControl(ControlMessageType.RequestPboFallback);
    }

    public void SendInput(InputPacket packet)
    {
        var ring = _inputRing;
        if (ring == null || !IsRunning)
            return;

        ring.TryWrite(packet);
    }

    public bool StartInstance(LaunchConfigPayload config)
    {
        lock (_lock)
        {
            if (IsRunning)
            {
                if (string.Equals(_runningInstanceName, config.VersionId, StringComparison.OrdinalIgnoreCase))
                {
                    MinecraftLaunchStatus.Update($"Minecraft ({_runningInstanceName}) 正在独立子进程中运行");
                    UpdateTargetResolution(config.InitWidth, config.InitHeight);
                    return true;
                }

                MinecraftLaunchStatus.Update($"正在切换实例 {_runningInstanceName} -> {config.VersionId}...");
                ShutdownLocked(3500);
            }

            CleanupSessionLocked();

            var hostExe = FindHostExecutable();
            if (string.IsNullOrEmpty(hostExe) || !File.Exists(hostExe))
            {
                MinecraftLaunchStatus.Update("错误: 未找到 Minecraft4OSU.Host.exe，请重新构建项目！", true);
                return false;
            }

            var sessionId = $"{Environment.ProcessId}_{Guid.NewGuid():N}";
            CurrentSessionId = sessionId;
            _runningInstanceName = config.VersionId;
            TargetWidth = config.InitWidth > 0 ? config.InitWidth : 1280;
            TargetHeight = config.InitHeight > 0 ? config.InitHeight : 720;
            _isMinecraftCursorVisible = true;
            LatestSurface = null;

            _jobObject ??= new Win32JobObject();
            _inputRing = SharedInputRing.CreateProducer(IpcProtocol.GetInputRingName(sessionId));
            _pipe = new NamedPipeServerStream(
                IpcProtocol.GetControlPipeName(sessionId),
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);

            var psi = new ProcessStartInfo
            {
                FileName = hostExe,
                Arguments = $"--session {sessionId}",
                WorkingDirectory = Path.GetDirectoryName(hostExe) ?? AppContext.BaseDirectory,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            var proc = Process.Start(psi);
            if (proc == null)
            {
                CleanupSessionLocked();
                MinecraftLaunchStatus.Update("错误: 无法启动 Minecraft4OSU.Host.exe 子进程！", true);
                return false;
            }

            _hostProcess = proc;
            _jobObject.AssignProcess(proc);

            try
            {
                var waitTask = _pipe.WaitForConnectionAsync();
                if (!waitTask.Wait(10000))
                {
                    ShutdownLocked(0);
                    MinecraftLaunchStatus.Update("错误: 等待 Minecraft4OSU.Host 子进程连接超时！", true);
                    return false;
                }

                IpcProtocol.WriteFrame(_pipe, ControlMessageType.LaunchConfig,
                    w => IpcProtocol.WriteLaunchConfig(w, config));
                _isRunning = true;
                StartControlReader(proc, _pipe, sessionId);
                return true;
            }
            catch (Exception ex)
            {
                ShutdownLocked(0);
                MinecraftLaunchStatus.Update($"错误: 启动子进程通信失败: {ex.Message}", true);
                return false;
            }
        }
    }

    public void Shutdown(int gracefulTimeoutMs = 3500)
    {
        lock (_lock)
        {
            ShutdownLocked(gracefulTimeoutMs);
        }
    }

    private void ShutdownLocked(int gracefulTimeoutMs)
    {
        var proc = _hostProcess;
        if (proc != null && !proc.HasExited)
        {
            if (gracefulTimeoutMs > 0)
            {
                SendControl(ControlMessageType.GracefulShutdown);
                try
                {
                    if (!proc.WaitForExit(gracefulTimeoutMs))
                        proc.Kill(true);
                }
                catch
                {
                }
            }
            else
            {
                try
                {
                    proc.Kill(true);
                }
                catch
                {
                }
            }

            try
            {
                proc.WaitForExit(1000);
            }
            catch
            {
            }
        }

        CleanupSessionLocked();
    }

    private void CleanupSessionLocked()
    {
        _isRunning = false;
        _isMinecraftCursorVisible = true;
        _runningInstanceName = null;
        LatestSurface = null;

        try
        {
            _pipe?.Dispose();
        }
        catch
        {
        }

        _pipe = null;

        try
        {
            _inputRing?.Dispose();
        }
        catch
        {
        }

        _inputRing = null;

        try
        {
            _hostProcess?.Dispose();
        }
        catch
        {
        }

        _hostProcess = null;
    }

    private void StartControlReader(Process proc, NamedPipeServerStream pipe, string sessionId)
    {
        var t = new Thread(() =>
        {
            try
            {
                while (pipe.IsConnected && CurrentSessionId == sessionId)
                {
                    if (!IpcProtocol.TryReadFrame(pipe, out var type, out var payload))
                        break;

                    using var ms = new MemoryStream(payload);
                    using var br = new BinaryReader(ms);

                    switch (type)
                    {
                        case ControlMessageType.StatusChanged:
                            var msg = br.ReadString();
                            var isErr = br.ReadBoolean();
                            MinecraftLaunchStatus.Update(msg, isErr);
                            break;

                        case ControlMessageType.SurfaceReady:
                            var surface = IpcProtocol.ReadSurfaceReady(br);
                            var firstSurface = LatestSurface == null;
                            LatestSurface = surface;
                            if (firstSurface)
                                SendControl(ControlMessageType.FocusChanged, w => w.Write(_lastHostFocused));
                            SurfaceReady?.Invoke(surface);
                            break;

                        case ControlMessageType.FullscreenRequested:
                            var fs = payload.Length > 0 ? br.ReadBoolean() : true;
                            FullscreenRequested?.Invoke(fs);
                            break;

                        case ControlMessageType.CursorVisibility:
                            var visible = br.ReadBoolean();
                            _isMinecraftCursorVisible = visible;
                            CursorVisibilityRequested?.Invoke(visible);
                            break;

                        case ControlMessageType.CursorPosition:
                            var x = br.ReadSingle();
                            var y = br.ReadSingle();
                            CursorPositionRequested?.Invoke(x, y);
                            break;

                        case ControlMessageType.MinecraftExited:
                            var code = br.ReadInt32();
                            var exitMsg = br.ReadString();
                            if (!string.IsNullOrEmpty(exitMsg))
                                MinecraftLaunchStatus.Update(exitMsg, code != 0);
                            break;
                    }
                }
            }
            catch
            {
            }
            finally
            {
                if (CurrentSessionId == sessionId)
                {
                    lock (_lock)
                    {
                        if (CurrentSessionId == sessionId)
                        {
                            try
                            {
                                proc.WaitForExit(500);
                            }
                            catch
                            {
                            }

                            CleanupSessionLocked();
                        }
                    }

                    OnMinecraftExited?.Invoke();
                }
            }
        })
        {
            Name = "HostClient-ControlReader",
            IsBackground = true
        };
        t.Start();
    }

    private void SendControl(ControlMessageType type, Action<BinaryWriter>? writePayload = null)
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

    private static string? FindHostExecutable()
    {
        var asmDir = Path.GetDirectoryName(typeof(MinecraftHostClient).Assembly.Location);
        var baseDir = AppContext.BaseDirectory;

        string[] candidates =
        {
            asmDir != null ? Path.Combine(asmDir, "Minecraft4OSU.Host.exe") : string.Empty,
            Path.Combine(baseDir, "Minecraft4OSU.Host.exe"),
            Path.Combine(baseDir, "rulesets", "Minecraft4OSU.Host.exe"),
            @"d:\Coding\CS\osu\Minecraft4OSU\src\Minecraft4OSU.Host\bin\Release\net10.0\Minecraft4OSU.Host.exe",
            @"d:\Coding\CS\osu\Minecraft4OSU\src\Minecraft4OSU.Host\bin\Debug\net10.0\Minecraft4OSU.Host.exe",
            @"d:\Coding\CS\osu\Minecraft4OSU\publish\Minecraft4OSU.Host.exe"
        };

        foreach (var path in candidates)
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return path;

        return null;
    }
}