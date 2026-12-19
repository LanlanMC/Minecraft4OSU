using System;
using System.IO;
using System.Text;

namespace Minecraft4OSU.Core.Ipc;

public enum ControlMessageType : byte
{
    // Client (osu!) -> Host
    LaunchConfig = 1,
    Resize = 2,
    FocusChanged = 3,
    GracefulShutdown = 4,
    RequestPboFallback = 5,

    // Host -> Client (osu!)
    StatusChanged = 101,
    SurfaceReady = 102,
    FullscreenRequested = 103,
    MinecraftExited = 104,
    CursorVisibility = 105,
    CursorPosition = 106
}

public enum SurfaceBridgeMode
{
    PboSharedMemory = 0,
    DxgiSharedTexture = 1
}

public readonly record struct LaunchConfigPayload(
    string DotMinecraftPath,
    string VersionId,
    string PlayerName,
    int MaxMemoryMb,
    string JvmDllPath,
    int InitWidth,
    int InitHeight);

public readonly record struct SurfaceReadyPayload(
    SurfaceBridgeMode Mode,
    int Generation,
    int Width,
    int Height,
    bool IsBottomUp,
    string Name0,
    string Name1,
    string Name2,
    bool IsBgra = false);

public static class IpcProtocol
{
    public static string GetControlPipeName(string sessionId)
    {
        return $"Minecraft4OSU_Ctrl_{sessionId}";
    }

    public static string GetInputRingName(string sessionId)
    {
        return $"Minecraft4OSU_Input_{sessionId}";
    }

    public static string GetPboMmfName(string sessionId, int generation)
    {
        return $"Minecraft4OSU_Pbo_{sessionId}_{generation}";
    }

    public static string GetDxgiSharedName(string sessionId, int generation, int slot)
    {
        return $@"Local\Minecraft4OSU_Tex_{sessionId}_{generation}_{slot}";
    }

    public static void WriteFrame(Stream stream, ControlMessageType type, Action<BinaryWriter>? writePayload = null)
    {
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            writePayload?.Invoke(bw);
        }

        var payload = ms.ToArray();
        Span<byte> header = stackalloc byte[5];
        header[0] = (byte)type;
        BitConverter.TryWriteBytes(header[1..5], payload.Length);
        stream.Write(header);
        if (payload.Length > 0)
            stream.Write(payload, 0, payload.Length);
        stream.Flush();
    }

    public static bool TryReadFrame(Stream stream, out ControlMessageType type, out byte[] payload)
    {
        type = default;
        payload = Array.Empty<byte>();

        Span<byte> header = stackalloc byte[5];
        var read = ReadExact(stream, header);
        if (read < 5)
            return false;

        type = (ControlMessageType)header[0];
        var len = BitConverter.ToInt32(header[1..5]);
        if (len < 0 || len > 16 * 1024 * 1024)
            return false;

        if (len == 0)
            return true;

        payload = new byte[len];
        return ReadExact(stream, payload) == len;
    }

    private static int ReadExact(Stream stream, Span<byte> buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = stream.Read(buffer[total..]);
            if (n <= 0)
                return total;
            total += n;
        }

        return total;
    }

    public static void WriteLaunchConfig(BinaryWriter w, in LaunchConfigPayload cfg)
    {
        w.Write(cfg.DotMinecraftPath ?? string.Empty);
        w.Write(cfg.VersionId ?? string.Empty);
        w.Write(cfg.PlayerName ?? string.Empty);
        w.Write(cfg.MaxMemoryMb);
        w.Write(cfg.JvmDllPath ?? string.Empty);
        w.Write(cfg.InitWidth);
        w.Write(cfg.InitHeight);
    }

    public static LaunchConfigPayload ReadLaunchConfig(BinaryReader r)
    {
        return new LaunchConfigPayload(
            r.ReadString(),
            r.ReadString(),
            r.ReadString(),
            r.ReadInt32(),
            r.ReadString(),
            r.ReadInt32(),
            r.ReadInt32());
    }

    public static void WriteSurfaceReady(BinaryWriter w, in SurfaceReadyPayload s)
    {
        w.Write((int)s.Mode);
        w.Write(s.Generation);
        w.Write(s.Width);
        w.Write(s.Height);
        w.Write(s.IsBottomUp);
        w.Write(s.Name0 ?? string.Empty);
        w.Write(s.Name1 ?? string.Empty);
        w.Write(s.Name2 ?? string.Empty);
        w.Write(s.IsBgra);
    }

    public static SurfaceReadyPayload ReadSurfaceReady(BinaryReader r)
    {
        return new SurfaceReadyPayload(
            (SurfaceBridgeMode)r.ReadInt32(),
            r.ReadInt32(),
            r.ReadInt32(),
            r.ReadInt32(),
            r.ReadBoolean(),
            r.ReadString(),
            r.ReadString(),
            r.ReadString(),
            r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean());
    }
}