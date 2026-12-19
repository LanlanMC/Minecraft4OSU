using System;
using Minecraft4OSU.Core.Graphics;
using osu.Framework.Graphics.Primitives;
using osu.Framework.Graphics.Textures;
using SixLabors.ImageSharp.PixelFormats;

namespace osu.Game.Rulesets.Minecraft.UI;

public unsafe class MinecraftTextureUpload : ITextureUpload
{
    private readonly IntPtr _dataPointer;
    private readonly int _height;
    private readonly int _width;
    private PboSharedMemoryBridge.BufferGeneration? _generation;

    public MinecraftTextureUpload(IntPtr dataPointer, int width, int height,
        PboSharedMemoryBridge.BufferGeneration? generation = null)
    {
        _dataPointer = dataPointer;
        _width = width;
        _height = height;
        _generation = generation;
        Bounds = new RectangleI(0, 0, width, height);
    }

    public ReadOnlySpan<Rgba32> Data => _dataPointer != IntPtr.Zero
        ? new ReadOnlySpan<Rgba32>((void*)_dataPointer, _width * _height)
        : ReadOnlySpan<Rgba32>.Empty;

    public int Level => 0;

    public RectangleI Bounds { get; set; }

    public void Dispose()
    {
        _generation?.Release();
        _generation = null;
    }
}