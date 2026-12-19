using System;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;

#pragma warning disable CA1416

namespace Minecraft4OSU.Core.Ipc;

public enum InputPacketType
{
    KeyDown = 1,
    KeyUp = 2,
    Char = 3,
    MouseMove = 4,
    MouseDown = 5,
    MouseUp = 6,
    MouseWheel = 7,
    RelativeMouseMove = 8,
    WindowActivated = 9,
    WindowDeactivated = 10
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
public struct InputPacket
{
    public InputPacketType Type;
    public int Arg1;
    public int Arg2;
    public float Float1;
    public float Float2;
    public int Reserved;
}

/// <summary>
///     基于命名共享内存的无锁 SPSC 环形队列，用于高频键鼠与相对鼠标位移事件跨进程传输。
/// </summary>
public sealed unsafe class SharedInputRing : IDisposable
{
    private const int CAPACITY = 1024;
    private const int HEADER_SIZE = 64;
    private byte* _basePtr;
    private bool _isProducer;

    private MemoryMappedFile? _mmf;
    private MemoryMappedViewAccessor? _view;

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

    public static SharedInputRing CreateProducer(string name)
    {
        var totalBytes = HEADER_SIZE + CAPACITY * sizeof(InputPacket);
        var mmf = MemoryMappedFile.CreateOrOpen(name, totalBytes, MemoryMappedFileAccess.ReadWrite);
        var view = mmf.CreateViewAccessor(0, totalBytes, MemoryMappedFileAccess.ReadWrite);
        byte* ptr = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

        var header = (RingHeader*)ptr;
        header->WriteIndex = 0;
        header->ReadIndex = 0;
        header->Capacity = CAPACITY;

        return new SharedInputRing
        {
            _mmf = mmf,
            _view = view,
            _basePtr = ptr,
            _isProducer = true
        };
    }

    public static SharedInputRing OpenConsumer(string name)
    {
        var totalBytes = HEADER_SIZE + CAPACITY * sizeof(InputPacket);
        var mmf = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
        var view = mmf.CreateViewAccessor(0, totalBytes, MemoryMappedFileAccess.ReadWrite);
        byte* ptr = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);

        return new SharedInputRing
        {
            _mmf = mmf,
            _view = view,
            _basePtr = ptr,
            _isProducer = false
        };
    }

    public bool TryWrite(in InputPacket packet)
    {
        if (!_isProducer || _basePtr == null)
            return false;

        var header = (RingHeader*)_basePtr;
        var write = Volatile.Read(ref header->WriteIndex);
        var read = Volatile.Read(ref header->ReadIndex);
        var next = (write + 1) % CAPACITY;
        if (next == read)
            return false; // Queue full

        var slots = (InputPacket*)(_basePtr + HEADER_SIZE);
        slots[write] = packet;
        Thread.MemoryBarrier();
        Volatile.Write(ref header->WriteIndex, next);
        return true;
    }

    public bool TryRead(out InputPacket packet)
    {
        packet = default;
        if (_isProducer || _basePtr == null)
            return false;

        var header = (RingHeader*)_basePtr;
        var read = Volatile.Read(ref header->ReadIndex);
        var write = Volatile.Read(ref header->WriteIndex);
        if (read == write)
            return false;

        var slots = (InputPacket*)(_basePtr + HEADER_SIZE);
        packet = slots[read];
        Thread.MemoryBarrier();
        Volatile.Write(ref header->ReadIndex, (read + 1) % CAPACITY);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RingHeader
    {
        public int WriteIndex;
        public int ReadIndex;
        public int Capacity;
    }
}