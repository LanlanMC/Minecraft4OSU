using System;

namespace Minecraft4OSU.Core.Graphics;

public class MinecraftFrameEventArgs : EventArgs
{
    public MinecraftFrameEventArgs(IntPtr dataPointer, int width, int height, IntPtr sharedTextureHandle = default)
    {
        DataPointer = dataPointer;
        Width = width;
        Height = height;
        SharedTextureHandle = sharedTextureHandle;
    }

    public IntPtr DataPointer { get; }
    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public IntPtr SharedTextureHandle { get; }
}

public interface IMinecraftFrameBridge : IDisposable
{
    int Width { get; }
    int Height { get; }
    bool IsReady { get; }
    event Action<MinecraftFrameEventArgs>? FrameArrived;
    void NotifyFrameReady(IntPtr pPixelData, int width, int height, IntPtr sharedTextureHandle = default);
}