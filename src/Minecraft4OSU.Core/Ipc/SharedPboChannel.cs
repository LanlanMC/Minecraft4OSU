using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Threading;

#pragma warning disable CA1416

namespace Minecraft4OSU.Core.Ipc;

/// <summary>
///     跨进程 PBO 共享内存通道（3 缓冲防撕裂）：
///     子进程写入 PixelData 并递增 FrameSeq，osu! 消费端按 FrameSeq 零拷贝获取视图指针上传纹理。
/// </summary>
public sealed unsafe class SharedPboChannel : IDisposable
{
    private const int SLOT_COUNT = 3;
    private const int HEADER_SIZE = 64;
    private const uint MAGIC = 0x4D435042; // "MCPB"
    private byte* _basePtr;
    private bool _isProducer;
    private long _lastConsumedSeq;

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _view;
    private int _writeSlot;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public string MmfName { get; private set; } = string.Empty;

    public bool IsFrameConsumed
    {
        get
        {
            if (_basePtr == null)
                return true;
            var header = (PboHeader*)_basePtr;
            return Volatile.Read(ref header->ReadySlot) == Volatile.Read(ref header->ReadSlot);
        }
    }

    public void Dispose()
    {
        if (_basePtr != null)
        {
            _view?.SafeMemoryMappedViewHandle.ReleasePointer();
            _basePtr = null;
        }

        _view?.Dispose();
        _view = null;
        _mmf?.Dispose();
        _mmf = null;
    }

    public static SharedPboChannel CreateProducer(string mmfName, int width, int height)
    {
        var slotSize = width * height * 4;
        var totalBytes = HEADER_SIZE + (long)slotSize * SLOT_COUNT;
        var mmf = MemoryMappedFile.CreateOrOpen(mmfName, totalBytes, MemoryMappedFileAccess.ReadWrite);
        var view = mmf.CreateViewAccessor(0, totalBytes, MemoryMappedFileAccess.ReadWrite);
        byte* ptr = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

        var header = (PboHeader*)ptr;
        header->Magic = MAGIC;
        header->Width = width;
        header->Height = height;
        header->SlotSize = slotSize;
        header->IsBottomUp = 0;
        header->ReadySlot = -1;
        header->ReadSlot = -1;
        header->FrameSeq = 0;

        return new SharedPboChannel
        {
            _mmf = mmf,
            _view = view,
            _basePtr = ptr,
            _isProducer = true,
            Width = width,
            Height = height,
            MmfName = mmfName
        };
    }

    public static SharedPboChannel OpenConsumer(string mmfName, int width, int height)
    {
        var slotSize = width * height * 4;
        var totalBytes = HEADER_SIZE + (long)slotSize * SLOT_COUNT;
        var mmf = MemoryMappedFile.OpenExisting(mmfName, MemoryMappedFileRights.ReadWrite);
        var view = mmf.CreateViewAccessor(0, totalBytes, MemoryMappedFileAccess.ReadWrite);
        byte* ptr = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

        return new SharedPboChannel
        {
            _mmf = mmf,
            _view = view,
            _basePtr = ptr,
            _isProducer = false,
            Width = width,
            Height = height,
            MmfName = mmfName
        };
    }

    public void PublishFrame(IntPtr pPixelData, int width, int height, bool isBottomUp)
    {
        if (!_isProducer || _basePtr == null || pPixelData == IntPtr.Zero)
            return;

        var header = (PboHeader*)_basePtr;
        if (header->Width != width || header->Height != height)
            return;

        var slotSize = header->SlotSize;
        var dst = _basePtr + HEADER_SIZE + (long)_writeSlot * slotSize;
        CopyOpaqueRgba((uint*)pPixelData, (uint*)dst, slotSize / 4);

        Volatile.Write(ref header->IsBottomUp, isBottomUp ? 1 : 0);
        var finished = _writeSlot;
        Volatile.Write(ref header->ReadySlot, finished);
        Interlocked.Increment(ref header->FrameSeq);

        var read = Volatile.Read(ref header->ReadSlot);
        var next = 0;
        while (next == read || next == finished)
            next = (next + 1) % SLOT_COUNT;
        _writeSlot = next;
    }

    public IntPtr TryAcquireLatestFrame(out int width, out int height, out bool isBottomUp)
    {
        width = Width;
        height = Height;
        isBottomUp = false;

        if (_basePtr == null)
            return IntPtr.Zero;

        var header = (PboHeader*)_basePtr;
        if (header->Magic != MAGIC)
            return IntPtr.Zero;

        var seq = Volatile.Read(ref header->FrameSeq);
        if (seq <= 0 || seq == _lastConsumedSeq)
            return IntPtr.Zero;

        var ready = Volatile.Read(ref header->ReadySlot);
        if (ready < 0 || ready >= SLOT_COUNT)
            return IntPtr.Zero;

        Volatile.Write(ref header->ReadSlot, ready);
        _lastConsumedSeq = seq;
        width = header->Width;
        height = header->Height;
        isBottomUp = Volatile.Read(ref header->IsBottomUp) != 0;
        return (IntPtr)(_basePtr + HEADER_SIZE + (long)ready * header->SlotSize);
    }

    private static void CopyOpaqueRgba(uint* src, uint* dst, int pixelCount)
    {
        var i = 0;

        if (Vector256.IsHardwareAccelerated && pixelCount >= Vector256<uint>.Count)
        {
            var alphaMask = Vector256.Create(0xFF000000u);
            var limit = pixelCount - Vector256<uint>.Count;
            for (; i <= limit; i += Vector256<uint>.Count)
            {
                var v = Vector256.Load(src + i) | alphaMask;
                v.Store(dst + i);
            }
        }
        else if (Vector128.IsHardwareAccelerated && pixelCount >= Vector128<uint>.Count)
        {
            var alphaMask = Vector128.Create(0xFF000000u);
            var limit = pixelCount - Vector128<uint>.Count;
            for (; i <= limit; i += Vector128<uint>.Count)
            {
                var v = Vector128.Load(src + i) | alphaMask;
                v.Store(dst + i);
            }
        }

        for (; i < pixelCount; i++) dst[i] = src[i] | 0xFF000000u;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PboHeader
    {
        public uint Magic;
        public int Width;
        public int Height;
        public int SlotSize;
        public int IsBottomUp;
        public int ReadySlot;
        public int ReadSlot;
        public long FrameSeq;
    }
}