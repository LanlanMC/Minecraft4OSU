using System;
using System.Runtime.InteropServices;
using System.Threading;
using Minecraft4OSU.Core.Ipc;

namespace Minecraft4OSU.Core.Graphics;

public unsafe class PboSharedMemoryBridge : IMinecraftFrameBridge
{
    private const int BUFFER_COUNT = 3;
    private static readonly Lazy<PboSharedMemoryBridge> _instance = new(() => new PboSharedMemoryBridge());
    private readonly object _genLock = new();

    private string? _crossProcessSessionId;

    private BufferGeneration? _currentGen;
    private volatile bool _frameConsumed = true;
    private bool _ipcAnnouncedCurrentGen;
    private SharedPboChannel? _ipcChannel;
    private int _ipcGen;
    private volatile bool _isBottomUp;
    private Action<SurfaceReadyPayload>? _onSurfaceReady;
    private int _readIndex = -1;
    private int _readyIndex = -1;
    private int _writeIndex;
    public static PboSharedMemoryBridge Instance => _instance.Value;
    public bool IsBottomUp => _isBottomUp;
    public bool IsFrameConsumed => _ipcChannel != null ? _ipcChannel.IsFrameConsumed : _frameConsumed;

    public event Action<MinecraftFrameEventArgs>? FrameArrived;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public bool IsReady => _currentGen != null && _currentGen.Buffers[0] != IntPtr.Zero && Width > 0 && Height > 0;

    public void NotifyFrameReady(IntPtr pPixelData, int width, int height, IntPtr sharedTextureHandle = default)
    {
        NotifyFrameReady(pPixelData, width, height, sharedTextureHandle, false);
    }

    public void Dispose()
    {
        lock (_genLock)
        {
            _currentGen?.Retire();
            _currentGen = null;
        }
    }

    public void EnableCrossProcessProducer(string sessionId, Action<SurfaceReadyPayload> onSurfaceReady)
    {
        _crossProcessSessionId = sessionId;
        _onSurfaceReady = onSurfaceReady;
    }

    public void ReannounceCrossProcessSurface()
    {
        lock (_genLock)
        {
            if (_ipcChannel != null)
                _ipcAnnouncedCurrentGen = false;
        }
    }

    public void Initialize(int width, int height)
    {
        lock (_genLock)
        {
            if (Width == width && Height == height && IsReady)
                return;

            _currentGen?.Retire();

            Width = width;
            Height = height;
            var bufferSize = width * height * 4;
            _currentGen = new BufferGeneration(bufferSize);

            _writeIndex = 0;
            Volatile.Write(ref _readyIndex, -1);
            Volatile.Write(ref _readIndex, -1);
            _frameConsumed = true;

            if (!string.IsNullOrEmpty(_crossProcessSessionId))
            {
                _ipcChannel?.Dispose();
                _ipcGen++;
                var mmfName = IpcProtocol.GetPboMmfName(_crossProcessSessionId, _ipcGen);
                _ipcChannel = SharedPboChannel.CreateProducer(mmfName, width, height);
                _ipcAnnouncedCurrentGen = false;
            }
        }
    }

    public void NotifyFrameReady(IntPtr pPixelData, int width, int height, IntPtr sharedTextureHandle, bool isBottomUp)
    {
        if (_ipcChannel != null && pPixelData != IntPtr.Zero)
        {
            _ipcChannel.PublishFrame(pPixelData, width, height, isBottomUp);
            if (!_ipcAnnouncedCurrentGen)
            {
                _ipcAnnouncedCurrentGen = true;
                _onSurfaceReady?.Invoke(new SurfaceReadyPayload(
                    SurfaceBridgeMode.PboSharedMemory,
                    _ipcGen,
                    width,
                    height,
                    isBottomUp,
                    _ipcChannel.MmfName,
                    string.Empty,
                    string.Empty));
            }

            return;
        }

        BufferGeneration? gen;
        lock (_genLock)
        {
            if (!IsReady || Width != width || Height != height)
                Initialize(width, height);

            gen = _currentGen;
            if (gen == null)
                return;

            gen.AddRef();
        }

        IntPtr readyPtr;
        try
        {
            var writeBuffer = gen.Buffers[_writeIndex];
            if (writeBuffer == IntPtr.Zero)
                return;

            if (pPixelData != IntPtr.Zero)
            {
                Buffer.MemoryCopy((void*)pPixelData, (void*)writeBuffer, gen.BufferSize, gen.BufferSize);
                _isBottomUp = isBottomUp;
                _frameConsumed = false;
            }

            var finishedIndex = _writeIndex;
            Volatile.Write(ref _readyIndex, finishedIndex);

            var readIndex = Volatile.Read(ref _readIndex);
            var nextWrite = 0;
            while (nextWrite == readIndex || nextWrite == finishedIndex) nextWrite = (nextWrite + 1) % BUFFER_COUNT;
            _writeIndex = nextWrite;
            readyPtr = gen.Buffers[finishedIndex];
        }
        finally
        {
            gen.Release();
        }

        if (_ipcChannel != null && pPixelData != IntPtr.Zero)
        {
            _ipcChannel.PublishFrame(pPixelData, width, height, isBottomUp);
            if (!_ipcAnnouncedCurrentGen)
            {
                _ipcAnnouncedCurrentGen = true;
                _onSurfaceReady?.Invoke(new SurfaceReadyPayload(
                    SurfaceBridgeMode.PboSharedMemory,
                    _ipcGen,
                    width,
                    height,
                    isBottomUp,
                    _ipcChannel.MmfName,
                    string.Empty,
                    string.Empty));
            }
        }

        FrameArrived?.Invoke(new MinecraftFrameEventArgs(readyPtr, width, height, sharedTextureHandle));
    }

    public IntPtr AcquireLatestFrame(out int width, out int height)
    {
        return AcquireLatestFrame(out width, out height, out _, out _);
    }

    public IntPtr AcquireLatestFrame(out int width, out int height, out bool isBottomUp)
    {
        return AcquireLatestFrame(out width, out height, out isBottomUp, out _);
    }

    public IntPtr AcquireLatestFrame(out int width, out int height, out bool isBottomUp,
        out BufferGeneration? generation)
    {
        lock (_genLock)
        {
            width = Width;
            height = Height;
            isBottomUp = _isBottomUp;
            generation = _currentGen;

            if (generation == null)
                return IntPtr.Zero;

            var ready = Volatile.Read(ref _readyIndex);
            if (ready >= 0)
                Volatile.Write(ref _readIndex, ready);

            _frameConsumed = true;
            var currentRead = Volatile.Read(ref _readIndex);
            if (currentRead < 0)
                return IntPtr.Zero;

            var ptr = generation.Buffers[currentRead];
            if (ptr != IntPtr.Zero)
                generation.AddRef();
            else
                generation = null;

            return ptr;
        }
    }

    public void ResetFrameState()
    {
        lock (_genLock)
        {
            var gen = _currentGen;
            if (gen != null)
                for (var i = 0; i < BUFFER_COUNT; i++)
                    if (gen.Buffers[i] != IntPtr.Zero)
                    {
                        var ptr = (byte*)gen.Buffers[i];
                        for (var p = 0; p < gen.BufferSize; p += 4)
                        {
                            ptr[p] = 32;
                            ptr[p + 1] = 32;
                            ptr[p + 2] = 32;
                            ptr[p + 3] = 255;
                        }
                    }

            _writeIndex = 0;
            Volatile.Write(ref _readyIndex, -1);
            Volatile.Write(ref _readIndex, -1);
            _isBottomUp = false;
            _frameConsumed = true;
        }
    }

    public sealed class BufferGeneration
    {
        public readonly int BufferSize;
        public readonly IntPtr[] Buffers = new IntPtr[BUFFER_COUNT];
        private int _refCount;
        private volatile bool _retired;

        public BufferGeneration(int bufferSize)
        {
            BufferSize = bufferSize;
            for (var i = 0; i < BUFFER_COUNT; i++)
            {
                Buffers[i] = Marshal.AllocHGlobal(bufferSize);
                var ptr = (byte*)Buffers[i];
                for (var p = 0; p < bufferSize; p += 4)
                {
                    ptr[p] = 32;
                    ptr[p + 1] = 32;
                    ptr[p + 2] = 32;
                    ptr[p + 3] = 255;
                }
            }
        }

        public void AddRef()
        {
            Interlocked.Increment(ref _refCount);
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref _refCount) == 0 && _retired)
                Free();
        }

        public void Retire()
        {
            _retired = true;
            if (Volatile.Read(ref _refCount) == 0)
                Free();
        }

        private void Free()
        {
            for (var i = 0; i < BUFFER_COUNT; i++)
            {
                var ptr = Interlocked.Exchange(ref Buffers[i], IntPtr.Zero);
                if (ptr != IntPtr.Zero)
                    Marshal.FreeHGlobal(ptr);
            }
        }
    }
}