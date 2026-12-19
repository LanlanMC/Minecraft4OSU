using System;

namespace Minecraft4OSU.Core.Launcher;

public static class MinecraftLaunchStatus
{
    public static string Message { get; private set; } = "准备中...";
    public static bool IsError { get; private set; }

    public static event Action<string, bool>? StatusChanged;

    public static void Update(string message, bool isError = false)
    {
        Message = message;
        IsError = isError;
        StatusChanged?.Invoke(message, isError);
    }
}