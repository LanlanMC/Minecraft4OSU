using System;
using System.Runtime.InteropServices;
using Minecraft4OSU.Core.Ipc;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

/// <summary>
///     Captures Minecraft's Vulkan swapchain frames via either:
///     1. Zero-copy GPU-to-GPU D3D11 shared texture import (VK_KHR_external_memory_win32 + DXGI), or
///     2. Triple-buffered async Vulkan staging buffer readback (SharedPboChannel / PboSharedMemoryBridge).
/// </summary>
public static unsafe class VulkanCaptureBridge
{
    private const int SLOT_COUNT = 3;

    private const int VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT = 0x2;
    private const int VK_COMMAND_BUFFER_LEVEL_PRIMARY = 0;
    private const uint VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT = 0x1;
    private const uint VK_FENCE_CREATE_SIGNALED_BIT = 0x1;

    private const uint VK_IMAGE_ASPECT_COLOR_BIT = 0x1;
    private const int VK_IMAGE_LAYOUT_UNDEFINED = 0;
    private const int VK_IMAGE_LAYOUT_GENERAL = 1;
    private const int VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL = 6;
    private const int VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL = 7;
    private const int VK_IMAGE_LAYOUT_PRESENT_SRC_KHR = 1000001002;

    private const uint VK_ACCESS_TRANSFER_READ_BIT = 0x800;
    private const uint VK_ACCESS_TRANSFER_WRITE_BIT = 0x1000;
    private const uint VK_PIPELINE_STAGE_TRANSFER_BIT = 0x1000;
    private const uint VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT = 0x2000;

    private const uint VK_IMAGE_USAGE_TRANSFER_DST_BIT = 0x2;
    private const uint VK_BUFFER_USAGE_TRANSFER_DST_BIT = 0x2;

    private const uint VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT = 0x1;
    private const uint VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT = 0x2;
    private const uint VK_MEMORY_PROPERTY_HOST_COHERENT_BIT = 0x4;
    private const uint VK_MEMORY_PROPERTY_HOST_CACHED_BIT = 0x8;

    private const uint VK_EXTERNAL_MEMORY_HANDLE_TYPE_D3D11_TEXTURE_BIT = 0x8;
    private const int VK_FORMAT_R8G8B8A8_UNORM = 37;
    private const int VK_FORMAT_B8G8R8A8_UNORM = 44;
    private const uint DXGI_FORMAT_R8G8B8A8_UNORM = 28;
    private const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;

    private static readonly object _sync = new();
    private static string? _crossProcessSessionId;
    private static Action<SurfaceReadyPayload>? _onSurfaceReady;

    private static volatile bool _isActive;
    private static volatile bool _forcePboFallback;
    private static bool _loggedFirstFrame;

    private static IntPtr _activeDevice;
    private static uint _activeQueueFamily;
    private static int _activeWidth;
    private static int _activeHeight;
    private static bool _activeIsBgra;
    private static CaptureMode _mode = CaptureMode.None;

    // Shared Vulkan command & sync objects per slot
    private static ulong _commandPool;
    private static readonly IntPtr[] _cmdBuffers = new IntPtr[SLOT_COUNT];
    private static readonly ulong[] _semaphores = new ulong[SLOT_COUNT];
    private static readonly ulong[] _fences = new ulong[SLOT_COUNT];
    private static readonly bool[] _slotSubmitted = new bool[SLOT_COUNT];
    private static readonly long[] _slotSubmitSeq = new long[SLOT_COUNT];
    private static readonly bool[] _dstImageInitialized = new bool[SLOT_COUNT];
    private static long _nextSubmitSeq;
    private static int _latestCompletedSlot = -1;
    private static long _latestCompletedSeq;

    // Tier 1: Zero-copy D3D11 + VK_KHR_external_memory_win32
    private static IntPtr _d3d11Device;
    private static IntPtr _d3d11Context;
    private static int _dxgiGen;
    private static bool _activeUseKeyedMutex;
    private static SharedDxgiStateChannel? _dxgiStateChannel;
    private static readonly IntPtr[] _localD3dTextures = new IntPtr[SLOT_COUNT];
    private static readonly IntPtr[] _localD3dHandles = new IntPtr[SLOT_COUNT];
    private static readonly IntPtr[] _sharedD3dTextures = new IntPtr[SLOT_COUNT];
    private static readonly IntPtr[] _sharedD3dMutexes = new IntPtr[SLOT_COUNT];
    private static readonly ulong[] _vkImportedImages = new ulong[SLOT_COUNT];
    private static readonly ulong[] _vkImportedMemories = new ulong[SLOT_COUNT];

    // Tier 2: Triple-buffered async staging VkBuffer -> PBO/MMF
    private static readonly ulong[] _vkStagingBuffers = new ulong[SLOT_COUNT];
    private static readonly ulong[] _vkStagingMemories = new ulong[SLOT_COUNT];
    private static readonly IntPtr[] _stagingMappedPtrs = new IntPtr[SLOT_COUNT];
    private static IntPtr _scratchRgbaPtr;
    private static int _scratchRgbaBytes;

    private static int _writeIndex;
    private static int _primedCount;

    public static bool IsActive => _isActive;

    public static void EnableCrossProcessProducer(string sessionId, Action<SurfaceReadyPayload> onSurfaceReady)
    {
        _crossProcessSessionId = sessionId;
        _onSurfaceReady = onSurfaceReady;
    }

    public static void ForcePboFallback()
    {
        if (!_forcePboFallback)
        {
            _forcePboFallback = true;
            JvmHost.AppendLog("[VulkanCapture] Received request to switch from DXGI interop to PBO shared memory.");
        }
    }

    public static void OnDeviceDestroyed(IntPtr device)
    {
        lock (_sync)
        {
            if (_activeDevice == device)
            {
                DestroyResourcesLocked(null);
                _activeDevice = IntPtr.Zero;
                _isActive = false;
                _loggedFirstFrame = false;
                _latestCompletedSlot = -1;
                _latestCompletedSeq = 0;
                _nextSubmitSeq = 0;
                Array.Clear(_slotSubmitted);
                Array.Clear(_slotSubmitSeq);
            }
        }
    }

    public static void Reset()
    {
        lock (_sync)
        {
            DestroyResourcesLocked(null);
            _activeDevice = IntPtr.Zero;
            _isActive = false;
            _forcePboFallback = false;
            _loggedFirstFrame = false;
            _mode = CaptureMode.None;
            _latestCompletedSlot = -1;
            _latestCompletedSeq = 0;
            _nextSubmitSeq = 0;
            Array.Clear(_slotSubmitted);
            Array.Clear(_slotSubmitSeq);
        }
    }

    /// <summary>
    ///     Called right before vkQueuePresentKHR. Records & submits a GPU copy from the swapchain image
    ///     and returns <c>true</c> with a replacement <paramref name="captureDoneSemaphore" /> when captured.
    /// </summary>
    public static bool PrepareFrameCapture(
        VulkanDeviceState devState,
        VulkanSwapchainState swapState,
        uint imageIndex,
        IntPtr queue,
        uint queueFamily,
        VulkanPresentInfoKHR* pPresentInfo,
        out ulong captureDoneSemaphore,
        out int capturedSlot)
    {
        captureDoneSemaphore = 0;
        capturedSlot = -1;

        if (devState.RealCreateCommandPool == null || devState.RealQueueSubmit == null ||
            devState.RealCmdPipelineBarrier == null)
            return false;

        lock (_sync)
        {
            var needsRebuild = _activeDevice != devState.Device ||
                               _activeQueueFamily != queueFamily ||
                               _activeWidth != swapState.Width ||
                               _activeHeight != swapState.Height ||
                               _activeIsBgra != swapState.IsBgra ||
                               _mode == CaptureMode.None ||
                               (_forcePboFallback && _mode == CaptureMode.DxgiInterop);

            if (needsRebuild)
            {
                if (_activeDevice == devState.Device && devState.RealDeviceWaitIdle != null)
                    devState.RealDeviceWaitIdle(devState.Device);

                DestroyResourcesLocked(devState.Device == _activeDevice ? devState : null);

                if (!InitializeResourcesLocked(devState, queueFamily, swapState.Width, swapState.Height,
                        swapState.IsBgra))
                    return false;
            }

            if (_mode == CaptureMode.DxgiInterop)
            {
                if (!_activeUseKeyedMutex)
                    HarvestCompletedDxgiSlotsLocked(devState);

                if (_dxgiStateChannel != null && !_dxgiStateChannel.IsFrameConsumed)
                    return false;
            }
            else if (_mode == CaptureMode.StagingPbo)
            {
                // Non-blocking harvest of previously submitted staging slots
                if (_primedCount >= SLOT_COUNT - 1)
                {
                    var readIdx = (_writeIndex + 1) % SLOT_COUNT;
                    if (_slotSubmitted[readIdx])
                    {
                        var rf = _fences[readIdx];
                        if (devState.RealWaitForFences(devState.Device, 1, &rf, 1, 0) == 0)
                        {
                            _slotSubmitted[readIdx] = false;
                            if (PboSharedMemoryBridge.Instance.IsFrameConsumed)
                                PublishStagingSlotLocked(readIdx);
                        }
                    }
                }

                if (!PboSharedMemoryBridge.Instance.IsFrameConsumed && _primedCount >= SLOT_COUNT - 1)
                    return false;
            }
            else
            {
                return false;
            }

            var slot = _writeIndex;
            if (slot == _latestCompletedSlot)
                return false;

            var fence = _fences[slot];
            if (_slotSubmitted[slot])
            {
                if (devState.RealWaitForFences(devState.Device, 1, &fence, 1, 0) != 0)
                    return false;
                _slotSubmitted[slot] = false;
            }

            if (devState.RealResetFences(devState.Device, 1, &fence) != 0)
                return false;

            var cmd = _cmdBuffers[slot];
            if (devState.RealResetCommandBuffer(cmd, 0) != 0)
                return false;

            var beginInfo = new VulkanCommandBufferBeginInfo
            {
                sType = 42, // VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO
                flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT
            };
            if (devState.RealBeginCommandBuffer(cmd, &beginInfo) != 0)
                return false;

            var srcImage = swapState.Images[imageIndex];
            if (!RecordCopyCommands(devState, cmd, srcImage, slot, swapState.Width, swapState.Height))
                return false;

            if (devState.RealEndCommandBuffer(cmd) != 0)
                return false;

            var sigSem = _semaphores[slot];
            var waitCount = pPresentInfo != null ? pPresentInfo->waitSemaphoreCount : 0;
            var waitSems = pPresentInfo != null ? pPresentInfo->pWaitSemaphores : null;

            const int stackLimit = 16;
            var stackStages = stackalloc uint[stackLimit];
            var pWaitStages = waitCount == 0
                ? null
                : waitCount <= stackLimit
                    ? stackStages
                    : (uint*)Marshal.AllocHGlobal((int)(waitCount * sizeof(uint)));

            try
            {
                for (uint i = 0; i < waitCount; i++)
                    pWaitStages[i] = VK_PIPELINE_STAGE_TRANSFER_BIT;

                var submitInfo = new VulkanSubmitInfo
                {
                    sType = 4, // VK_STRUCTURE_TYPE_SUBMIT_INFO
                    waitSemaphoreCount = waitCount,
                    pWaitSemaphores = waitSems,
                    pWaitDstStageMask = pWaitStages,
                    commandBufferCount = 1,
                    pCommandBuffers = &cmd,
                    signalSemaphoreCount = 1,
                    pSignalSemaphores = &sigSem
                };

                int submitRes;
                if (_mode == CaptureMode.DxgiInterop && _activeUseKeyedMutex)
                {
                    var syncMem = _vkImportedMemories[slot];
                    ulong acquireKey = 0;
                    ulong releaseKey = 1;
                    uint acquireTimeoutMs = 0;
                    var kmInfo = new VulkanWin32KeyedMutexAcquireReleaseInfoKHR
                    {
                        sType = 1000075000, // VK_STRUCTURE_TYPE_WIN32_KEYED_MUTEX_ACQUIRE_RELEASE_INFO_KHR
                        acquireCount = 1,
                        pAcquireSyncs = &syncMem,
                        pAcquireKeys = &acquireKey,
                        pAcquireTimeouts = &acquireTimeoutMs,
                        releaseCount = 1,
                        pReleaseSyncs = &syncMem,
                        pReleaseKeys = &releaseKey
                    };
                    submitInfo.pNext = (IntPtr)(&kmInfo);
                    submitRes = devState.RealQueueSubmit(queue, 1, &submitInfo, fence);
                }
                else
                {
                    submitRes = devState.RealQueueSubmit(queue, 1, &submitInfo, fence);
                }

                if (submitRes != 0)
                {
                    if (submitRes != 2) // VK_TIMEOUT: consumer still holds keyed mutex; skip frame silently
                        JvmHost.AppendLog($"[VulkanCapture] vkQueueSubmit failed: {submitRes}");
                    return false;
                }
            }
            finally
            {
                if (waitCount > stackLimit && pWaitStages != null)
                    Marshal.FreeHGlobal((IntPtr)pWaitStages);
            }

            _slotSubmitted[slot] = true;
            _slotSubmitSeq[slot] = ++_nextSubmitSeq;
            _writeIndex = (slot + 1) % SLOT_COUNT;
            if (_primedCount < SLOT_COUNT)
                _primedCount++;

            if (_mode == CaptureMode.DxgiInterop && _activeUseKeyedMutex)
            {
                _dxgiStateChannel?.PublishReadySlot(slot);
                _isActive = true;
                if (!_loggedFirstFrame)
                {
                    _loggedFirstFrame = true;
                    JvmHost.AppendLog(
                        $"[VulkanCapture] First single-copy keyed-mutex Vulkan->DXGI frame submitted ({_activeWidth}x{_activeHeight}, isBgra={_activeIsBgra})!");
                }
            }

            captureDoneSemaphore = sigSem;
            capturedSlot = slot;
            return true;
        }
    }

    /// <summary>
    ///     Called immediately after vkQueuePresentKHR returns.
    ///     GPU copy completion and DXGI publishing are harvested asynchronously on subsequent presents
    ///     with non-blocking timeout-0 fence polls so the Minecraft render thread never stalls.
    /// </summary>
    public static void CompleteFrameCapture(VulkanDeviceState devState, int capturedSlot)
    {
        // Intentionally non-blocking: harvested asynchronously in PrepareFrameCapture.
    }

    private static void HarvestCompletedDxgiSlotsLocked(VulkanDeviceState devState)
    {
        for (var i = 0; i < SLOT_COUNT; i++)
        {
            if (!_slotSubmitted[i])
                continue;

            var rf = _fences[i];
            if (devState.RealWaitForFences(devState.Device, 1, &rf, 1, 0) == 0)
            {
                _slotSubmitted[i] = false;
                var seq = _slotSubmitSeq[i];
                if (seq > _latestCompletedSeq)
                {
                    _latestCompletedSlot = i;
                    _latestCompletedSeq = seq;
                }
            }
        }

        if (_latestCompletedSlot >= 0 && (_dxgiStateChannel == null || _dxgiStateChannel.IsFrameConsumed))
        {
            var slotToPublish = _latestCompletedSlot;
            _latestCompletedSlot = -1;
            PublishDxgiSlotLocked(slotToPublish);
        }
    }

    private static void PublishDxgiSlotLocked(int slot)
    {
        var mutex = _sharedD3dMutexes[slot];
        if (mutex != IntPtr.Zero && !CrossProcessDxgiNative.AcquireKeyedMutex(mutex, 0))
            return;

        try
        {
            CrossProcessDxgiNative.CopyResource(_d3d11Context, _sharedD3dTextures[slot], _localD3dTextures[slot]);
        }
        finally
        {
            if (mutex != IntPtr.Zero)
                CrossProcessDxgiNative.ReleaseKeyedMutex(mutex, 1);
        }

        _dxgiStateChannel?.PublishReadySlot(slot);
        _isActive = true;

        if (!_loggedFirstFrame)
        {
            _loggedFirstFrame = true;
            JvmHost.AppendLog(
                $"[VulkanCapture] First zero-copy Vulkan->DXGI frame captured ({_activeWidth}x{_activeHeight}, isBgra={_activeIsBgra})!");
        }
    }

    private static bool RecordCopyCommands(VulkanDeviceState devState, IntPtr cmd, ulong srcImage, int slot, int width,
        int height)
    {
        var range = new VulkanImageSubresourceRange
        {
            aspectMask = VK_IMAGE_ASPECT_COLOR_BIT,
            baseMipLevel = 0,
            levelCount = 1,
            baseArrayLayer = 0,
            layerCount = 1
        };

        if (_mode == CaptureMode.DxgiInterop)
        {
            var dstImage = _vkImportedImages[slot];
            if (dstImage == 0)
                return false;

            var barriers = stackalloc VulkanImageMemoryBarrier[2];
            barriers[0] = new VulkanImageMemoryBarrier
            {
                sType = 45,
                srcAccessMask = 0,
                dstAccessMask = VK_ACCESS_TRANSFER_READ_BIT,
                oldLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                newLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                srcQueueFamilyIndex = ~0u,
                dstQueueFamilyIndex = ~0u,
                image = srcImage,
                subresourceRange = range
            };
            barriers[1] = new VulkanImageMemoryBarrier
            {
                sType = 45,
                srcAccessMask = 0,
                dstAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT,
                oldLayout = _dstImageInitialized[slot] ? VK_IMAGE_LAYOUT_GENERAL : VK_IMAGE_LAYOUT_UNDEFINED,
                newLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                srcQueueFamilyIndex = ~0u,
                dstQueueFamilyIndex = ~0u,
                image = dstImage,
                subresourceRange = range
            };

            devState.RealCmdPipelineBarrier(cmd, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0,
                IntPtr.Zero, 0, IntPtr.Zero, 2, barriers);

            var copy = new VulkanImageCopy
            {
                srcSubresource = new VulkanImageSubresourceLayers
                    { aspectMask = VK_IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                dstSubresource = new VulkanImageSubresourceLayers
                    { aspectMask = VK_IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                extentWidth = (uint)width,
                extentHeight = (uint)height,
                extentDepth = 1
            };
            devState.RealCmdCopyImage(cmd, srcImage, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, dstImage,
                VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &copy);

            barriers[0].srcAccessMask = VK_ACCESS_TRANSFER_READ_BIT;
            barriers[0].dstAccessMask = 0;
            barriers[0].oldLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
            barriers[0].newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;

            barriers[1].srcAccessMask = VK_ACCESS_TRANSFER_WRITE_BIT;
            barriers[1].dstAccessMask = 0;
            barriers[1].oldLayout = VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL;
            barriers[1].newLayout = VK_IMAGE_LAYOUT_GENERAL;

            devState.RealCmdPipelineBarrier(cmd, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT,
                0, 0, IntPtr.Zero, 0, IntPtr.Zero, 2, barriers);
            _dstImageInitialized[slot] = true;
            return true;
        }

        if (_mode == CaptureMode.StagingPbo)
        {
            var dstBuf = _vkStagingBuffers[slot];
            if (dstBuf == 0 || devState.RealCmdCopyImageToBuffer == null)
                return false;

            var barrier = new VulkanImageMemoryBarrier
            {
                sType = 45,
                srcAccessMask = 0,
                dstAccessMask = VK_ACCESS_TRANSFER_READ_BIT,
                oldLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
                newLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
                srcQueueFamilyIndex = ~0u,
                dstQueueFamilyIndex = ~0u,
                image = srcImage,
                subresourceRange = range
            };
            devState.RealCmdPipelineBarrier(cmd, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, 0, 0,
                IntPtr.Zero, 0, IntPtr.Zero, 1, &barrier);

            var region = new VulkanBufferImageCopy
            {
                imageSubresource = new VulkanImageSubresourceLayers
                    { aspectMask = VK_IMAGE_ASPECT_COLOR_BIT, layerCount = 1 },
                imageExtentWidth = (uint)width,
                imageExtentHeight = (uint)height,
                imageExtentDepth = 1
            };
            devState.RealCmdCopyImageToBuffer(cmd, srcImage, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, dstBuf, 1, &region);

            barrier.srcAccessMask = VK_ACCESS_TRANSFER_READ_BIT;
            barrier.dstAccessMask = 0;
            barrier.oldLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
            barrier.newLayout = VK_IMAGE_LAYOUT_PRESENT_SRC_KHR;
            devState.RealCmdPipelineBarrier(cmd, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT,
                0, 0, IntPtr.Zero, 0, IntPtr.Zero, 1, &barrier);
            return true;
        }

        return false;
    }

    private static void PublishStagingSlotLocked(int slot)
    {
        var mapped = _stagingMappedPtrs[slot];
        if (mapped == IntPtr.Zero)
            return;

        var pixelCount = _activeWidth * _activeHeight;
        var publishPtr = mapped;

        if (_activeIsBgra && _scratchRgbaPtr != IntPtr.Zero)
        {
            NativeHooks.ConvertBgraToRgbaCopy((byte*)mapped, (byte*)_scratchRgbaPtr, pixelCount);
            publishPtr = _scratchRgbaPtr;
        }

        PboSharedMemoryBridge.Instance.NotifyFrameReady(publishPtr, _activeWidth, _activeHeight, IntPtr.Zero, false);
        _isActive = true;

        if (!_loggedFirstFrame)
        {
            _loggedFirstFrame = true;
            JvmHost.AppendLog(
                $"[VulkanCapture] First async Vulkan staging PBO frame captured ({_activeWidth}x{_activeHeight}, isBgra={_activeIsBgra})!");
        }
    }

    private static bool InitializeResourcesLocked(VulkanDeviceState devState, uint queueFamily, int width, int height,
        bool isBgra)
    {
        _activeDevice = devState.Device;
        _activeQueueFamily = queueFamily;
        _activeWidth = width;
        _activeHeight = height;
        _activeIsBgra = isBgra;
        _writeIndex = 0;
        _primedCount = 0;
        _loggedFirstFrame = false;
        _latestCompletedSlot = -1;
        _latestCompletedSeq = 0;
        _nextSubmitSeq = 0;
        Array.Clear(_slotSubmitted);
        Array.Clear(_slotSubmitSeq);
        Array.Clear(_dstImageInitialized);

        var poolInfo = new VulkanCommandPoolCreateInfo
        {
            sType = 39,
            flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT,
            queueFamilyIndex = queueFamily
        };
        ulong pool = 0;
        if (devState.RealCreateCommandPool(devState.Device, &poolInfo, IntPtr.Zero, &pool) != 0 || pool == 0)
        {
            JvmHost.AppendLog("[VulkanCapture] vkCreateCommandPool failed.");
            return false;
        }

        _commandPool = pool;

        var allocInfo = new VulkanCommandBufferAllocateInfo
        {
            sType = 40,
            commandPool = pool,
            level = VK_COMMAND_BUFFER_LEVEL_PRIMARY,
            commandBufferCount = SLOT_COUNT
        };
        fixed (IntPtr* pCmds = _cmdBuffers)
        {
            if (devState.RealAllocateCommandBuffers(devState.Device, &allocInfo, pCmds) != 0)
            {
                DestroyResourcesLocked(devState);
                return false;
            }
        }

        var semInfo = new VulkanSemaphoreCreateInfo { sType = 9 };
        var fenceInfo = new VulkanFenceCreateInfo { sType = 8, flags = 0 };
        for (var i = 0; i < SLOT_COUNT; i++)
        {
            ulong sem = 0, fen = 0;
            if (devState.RealCreateSemaphore(devState.Device, &semInfo, IntPtr.Zero, &sem) != 0 ||
                devState.RealCreateFence(devState.Device, &fenceInfo, IntPtr.Zero, &fen) != 0)
            {
                DestroyResourcesLocked(devState);
                return false;
            }

            _semaphores[i] = sem;
            _fences[i] = fen;
        }

        // Tier 1: Zero-copy D3D11 external memory interop (when cross-process session is active & supported)
        if (!_forcePboFallback && !string.IsNullOrEmpty(_crossProcessSessionId) &&
            devState.HasExternalMemoryWin32 && devState.RealGetMemoryWin32HandlePropertiesKHR != null)
        {
            if (TryInitDxgiInteropLocked(devState, width, height, isBgra))
            {
                _mode = CaptureMode.DxgiInterop;
                return true;
            }

            JvmHost.AppendLog(
                "[VulkanCapture] DXGI external memory interop unavailable; falling back to Vulkan staging PBO.");
        }

        // Tier 2: Triple-buffered async staging buffer -> SharedPboChannel / PboSharedMemoryBridge
        if (TryInitStagingPboLocked(devState, width, height, isBgra))
        {
            _mode = CaptureMode.StagingPbo;
            return true;
        }

        DestroyResourcesLocked(devState);
        return false;
    }

    private static bool TryInitDxgiInteropLocked(VulkanDeviceState devState, int width, int height, bool isBgra)
    {
        if (string.IsNullOrEmpty(_crossProcessSessionId))
            return false;

        if (_d3d11Device == IntPtr.Zero)
            if (!CrossProcessDxgiNative.CreateD3D11DeviceForLuid(devState.AdapterLuid, out _d3d11Device,
                    out _d3d11Context))
            {
                JvmHost.AppendLog($"[VulkanCapture] CreateD3D11DeviceForLuid(0x{devState.AdapterLuid:X}) failed.");
                return false;
            }

        var dxgiFmt = isBgra ? DXGI_FORMAT_B8G8R8A8_UNORM : DXGI_FORMAT_R8G8B8A8_UNORM;
        var vkFmt = isBgra ? VK_FORMAT_B8G8R8A8_UNORM : VK_FORMAT_R8G8B8A8_UNORM;

        var gen = ++_dxgiGen;
        var names = new string[SLOT_COUNT];
        var useKeyedMutex = devState.HasWin32KeyedMutex;
        _activeUseKeyedMutex = useKeyedMutex;

        for (var i = 0; i < SLOT_COUNT; i++)
        {
            names[i] = IpcProtocol.GetDxgiSharedName(_crossProcessSessionId, gen, i);
            if (useKeyedMutex)
            {
                if (!CrossProcessDxgiNative.CreateSharedTexture(_d3d11Device, width, height, names[i],
                        out _sharedD3dTextures[i], out var sharedH, out _sharedD3dMutexes[i], dxgiFmt) ||
                    sharedH == IntPtr.Zero)
                {
                    JvmHost.AppendLog(
                        $"[VulkanCapture] Failed creating D3D11 shared keyed-mutex texture slot={i} ({width}x{height}, dxgiFmt={dxgiFmt}).");
                    CleanupDxgiInteropLocked(devState);
                    return false;
                }

                _localD3dHandles[i] = sharedH;
            }
            else
            {
                if (!CrossProcessDxgiNative.CreateExportableLocalTexture(_d3d11Device, width, height, dxgiFmt,
                        out _localD3dTextures[i], out _localD3dHandles[i]) ||
                    !CrossProcessDxgiNative.CreateSharedTexture(_d3d11Device, width, height, names[i],
                        out _sharedD3dTextures[i], out var sharedH, out _sharedD3dMutexes[i], dxgiFmt))
                {
                    JvmHost.AppendLog(
                        $"[VulkanCapture] Failed creating D3D11 exportable/shared texture slot={i} ({width}x{height}, dxgiFmt={dxgiFmt}).");
                    CleanupDxgiInteropLocked(devState);
                    return false;
                }

                if (sharedH != IntPtr.Zero)
                    CrossProcessDxgiNative.CloseHandle(sharedH);
            }

            var extImgInfo = new VulkanExternalMemoryImageCreateInfo
            {
                sType = 1000072001, // VK_STRUCTURE_TYPE_EXTERNAL_MEMORY_IMAGE_CREATE_INFO
                handleTypes = VK_EXTERNAL_MEMORY_HANDLE_TYPE_D3D11_TEXTURE_BIT
            };
            var imgInfo = new VulkanImageCreateInfo
            {
                sType = 14,
                pNext = (IntPtr)(&extImgInfo),
                imageType = 1, // VK_IMAGE_TYPE_2D
                format = vkFmt,
                extentWidth = (uint)width,
                extentHeight = (uint)height,
                extentDepth = 1,
                mipLevels = 1,
                arrayLayers = 1,
                samples = 1,
                tiling = 0, // VK_IMAGE_TILING_OPTIMAL
                usage = VK_IMAGE_USAGE_TRANSFER_DST_BIT,
                sharingMode = 0, // VK_SHARING_MODE_EXCLUSIVE
                initialLayout = VK_IMAGE_LAYOUT_UNDEFINED
            };

            ulong vkImg = 0;
            var res = devState.RealCreateImage(devState.Device, &imgInfo, IntPtr.Zero, &vkImg);
            if (res != 0 || vkImg == 0)
            {
                JvmHost.AppendLog($"[VulkanCapture] vkCreateImage (external D3D11) failed: {res}");
                CleanupDxgiInteropLocked(devState);
                return false;
            }

            _vkImportedImages[i] = vkImg;

            VulkanMemoryRequirements memReqs = default;
            devState.RealGetImageMemoryRequirements(devState.Device, vkImg, &memReqs);

            var handleProps = new VulkanMemoryWin32HandlePropertiesKHR
            {
                sType = 1000073001 // VK_STRUCTURE_TYPE_MEMORY_WIN32_HANDLE_PROPERTIES_KHR
            };
            res = devState.RealGetMemoryWin32HandlePropertiesKHR(devState.Device,
                VK_EXTERNAL_MEMORY_HANDLE_TYPE_D3D11_TEXTURE_BIT, _localD3dHandles[i], &handleProps);
            if (res != 0)
            {
                JvmHost.AppendLog($"[VulkanCapture] vkGetMemoryWin32HandlePropertiesKHR failed: {res}");
                CleanupDxgiInteropLocked(devState);
                return false;
            }

            var combinedBits = memReqs.memoryTypeBits & handleProps.memoryTypeBits;
            var memTypeIdx = FindMemoryType(devState.MemoryProperties, combinedBits,
                VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT);
            if (memTypeIdx < 0)
                memTypeIdx = FindMemoryType(devState.MemoryProperties, combinedBits, 0);
            if (memTypeIdx < 0)
                memTypeIdx = FindMemoryType(devState.MemoryProperties, handleProps.memoryTypeBits, 0);
            if (memTypeIdx < 0)
            {
                JvmHost.AppendLog(
                    $"[VulkanCapture] No compatible memory type for D3D11 handle (req=0x{memReqs.memoryTypeBits:X}, handle=0x{handleProps.memoryTypeBits:X}).");
                CleanupDxgiInteropLocked(devState);
                return false;
            }

            var dedicatedInfo = new VulkanMemoryDedicatedAllocateInfo
            {
                sType = 1000127000, // VK_STRUCTURE_TYPE_MEMORY_DEDICATED_ALLOCATE_INFO
                image = vkImg
            };
            var importInfo = new VulkanImportMemoryWin32HandleInfoKHR
            {
                sType = 1000073000, // VK_STRUCTURE_TYPE_IMPORT_MEMORY_WIN32_HANDLE_INFO_KHR
                pNext = (IntPtr)(&dedicatedInfo),
                handleType = VK_EXTERNAL_MEMORY_HANDLE_TYPE_D3D11_TEXTURE_BIT,
                handle = _localD3dHandles[i]
            };
            var allocMemInfo = new VulkanMemoryAllocateInfo
            {
                sType = 5,
                pNext = (IntPtr)(&importInfo),
                allocationSize = memReqs.size,
                memoryTypeIndex = (uint)memTypeIdx
            };

            ulong vkMem = 0;
            res = devState.RealAllocateMemory(devState.Device, &allocMemInfo, IntPtr.Zero, &vkMem);
            if (res != 0 || vkMem == 0)
            {
                JvmHost.AppendLog($"[VulkanCapture] vkAllocateMemory (D3D11 import) failed: {res}");
                CleanupDxgiInteropLocked(devState);
                return false;
            }

            _vkImportedMemories[i] = vkMem;

            res = devState.RealBindImageMemory(devState.Device, vkImg, vkMem, 0);
            if (res != 0)
            {
                JvmHost.AppendLog($"[VulkanCapture] vkBindImageMemory (D3D11 import) failed: {res}");
                CleanupDxgiInteropLocked(devState);
                return false;
            }
        }

        _dxgiStateChannel = SharedDxgiStateChannel.CreateProducer(_crossProcessSessionId, gen);
        _onSurfaceReady?.Invoke(new SurfaceReadyPayload(
            SurfaceBridgeMode.DxgiSharedTexture,
            gen,
            width,
            height,
            false,
            names[0],
            names[1],
            names[2],
            isBgra));

        JvmHost.AppendLog(
            $"[VulkanCapture] Initialized {SLOT_COUNT} zero-copy Vulkan<->D3D11 shared textures ({width}x{height}, isBgra={isBgra}, keyedMutex={useKeyedMutex})!");
        return true;
    }

    private static bool TryInitStagingPboLocked(VulkanDeviceState devState, int width, int height, bool isBgra)
    {
        var byteSize = (ulong)width * (ulong)height * 4UL;

        for (var i = 0; i < SLOT_COUNT; i++)
        {
            var bufInfo = new VulkanBufferCreateInfo
            {
                sType = 12,
                size = byteSize,
                usage = VK_BUFFER_USAGE_TRANSFER_DST_BIT,
                sharingMode = 0
            };
            ulong buf = 0;
            if (devState.RealCreateBuffer(devState.Device, &bufInfo, IntPtr.Zero, &buf) != 0 || buf == 0)
            {
                CleanupStagingPboLocked(devState);
                return false;
            }

            _vkStagingBuffers[i] = buf;

            VulkanMemoryRequirements memReqs = default;
            devState.RealGetBufferMemoryRequirements(devState.Device, buf, &memReqs);

            var memTypeIdx = FindMemoryType(devState.MemoryProperties, memReqs.memoryTypeBits,
                VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT |
                VK_MEMORY_PROPERTY_HOST_CACHED_BIT);
            if (memTypeIdx < 0)
                memTypeIdx = FindMemoryType(devState.MemoryProperties, memReqs.memoryTypeBits,
                    VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT);
            if (memTypeIdx < 0)
            {
                JvmHost.AppendLog(
                    $"[VulkanCapture] No host-visible memory type for staging buffer (bits=0x{memReqs.memoryTypeBits:X}).");
                CleanupStagingPboLocked(devState);
                return false;
            }

            var allocInfo = new VulkanMemoryAllocateInfo
            {
                sType = 5,
                allocationSize = memReqs.size,
                memoryTypeIndex = (uint)memTypeIdx
            };
            ulong mem = 0;
            if (devState.RealAllocateMemory(devState.Device, &allocInfo, IntPtr.Zero, &mem) != 0 || mem == 0)
            {
                CleanupStagingPboLocked(devState);
                return false;
            }

            _vkStagingMemories[i] = mem;

            if (devState.RealBindBufferMemory(devState.Device, buf, mem, 0) != 0)
            {
                CleanupStagingPboLocked(devState);
                return false;
            }

            var mapped = IntPtr.Zero;
            if (devState.RealMapMemory(devState.Device, mem, 0, byteSize, 0, &mapped) != 0 || mapped == IntPtr.Zero)
            {
                CleanupStagingPboLocked(devState);
                return false;
            }

            _stagingMappedPtrs[i] = mapped;
        }

        if (isBgra)
        {
            var needed = (int)byteSize;
            if (_scratchRgbaPtr == IntPtr.Zero || _scratchRgbaBytes < needed)
            {
                if (_scratchRgbaPtr != IntPtr.Zero)
                    Marshal.FreeHGlobal(_scratchRgbaPtr);
                _scratchRgbaPtr = Marshal.AllocHGlobal(needed);
                _scratchRgbaBytes = needed;
            }
        }

        PboSharedMemoryBridge.Instance.Initialize(width, height);
        PboSharedMemoryBridge.Instance.ReannounceCrossProcessSurface();
        JvmHost.AppendLog(
            $"[VulkanCapture] Initialized {SLOT_COUNT} async Vulkan staging buffers ({width}x{height}, {byteSize / (1024.0 * 1024.0):F2} MB each).");
        return true;
    }

    private static int FindMemoryType(in VulkanPhysicalDeviceMemoryProperties memProps, uint typeFilter,
        uint requiredFlags)
    {
        var count = Math.Min(memProps.memoryTypeCount, 32u);
        for (var i = 0; i < count; i++)
            if ((typeFilter & (1u << i)) != 0 &&
                (memProps.GetMemoryType(i).propertyFlags & requiredFlags) == requiredFlags)
                return i;

        return -1;
    }

    private static void CleanupDxgiInteropLocked(VulkanDeviceState? devState)
    {
        _dxgiStateChannel?.Dispose();
        _dxgiStateChannel = null;

        for (var i = 0; i < SLOT_COUNT; i++)
        {
            if (devState != null && devState.Device != IntPtr.Zero)
            {
                if (_vkImportedImages[i] != 0 && devState.RealDestroyImage != null)
                    devState.RealDestroyImage(devState.Device, _vkImportedImages[i], IntPtr.Zero);
                if (_vkImportedMemories[i] != 0 && devState.RealFreeMemory != null)
                    devState.RealFreeMemory(devState.Device, _vkImportedMemories[i], IntPtr.Zero);
            }

            _vkImportedImages[i] = 0;
            _vkImportedMemories[i] = 0;

            if (_localD3dHandles[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.CloseHandle(_localD3dHandles[i]);
                _localD3dHandles[i] = IntPtr.Zero;
            }

            if (_sharedD3dMutexes[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_sharedD3dMutexes[i]);
                _sharedD3dMutexes[i] = IntPtr.Zero;
            }

            if (_sharedD3dTextures[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_sharedD3dTextures[i]);
                _sharedD3dTextures[i] = IntPtr.Zero;
            }

            if (_localD3dTextures[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_localD3dTextures[i]);
                _localD3dTextures[i] = IntPtr.Zero;
            }
        }
    }

    private static void CleanupStagingPboLocked(VulkanDeviceState? devState)
    {
        for (var i = 0; i < SLOT_COUNT; i++)
        {
            if (devState != null && devState.Device != IntPtr.Zero)
            {
                if (_stagingMappedPtrs[i] != IntPtr.Zero && _vkStagingMemories[i] != 0 &&
                    devState.RealUnmapMemory != null)
                    devState.RealUnmapMemory(devState.Device, _vkStagingMemories[i]);
                if (_vkStagingBuffers[i] != 0 && devState.RealDestroyBuffer != null)
                    devState.RealDestroyBuffer(devState.Device, _vkStagingBuffers[i], IntPtr.Zero);
                if (_vkStagingMemories[i] != 0 && devState.RealFreeMemory != null)
                    devState.RealFreeMemory(devState.Device, _vkStagingMemories[i], IntPtr.Zero);
            }

            _stagingMappedPtrs[i] = IntPtr.Zero;
            _vkStagingBuffers[i] = 0;
            _vkStagingMemories[i] = 0;
        }

        if (_scratchRgbaPtr != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_scratchRgbaPtr);
            _scratchRgbaPtr = IntPtr.Zero;
            _scratchRgbaBytes = 0;
        }
    }

    private static void DestroyResourcesLocked(VulkanDeviceState? devState)
    {
        CleanupDxgiInteropLocked(devState);
        CleanupStagingPboLocked(devState);

        if (devState != null && devState.Device != IntPtr.Zero)
        {
            for (var i = 0; i < SLOT_COUNT; i++)
            {
                if (_semaphores[i] != 0 && devState.RealDestroySemaphore != null)
                    devState.RealDestroySemaphore(devState.Device, _semaphores[i], IntPtr.Zero);
                if (_fences[i] != 0 && devState.RealDestroyFence != null)
                    devState.RealDestroyFence(devState.Device, _fences[i], IntPtr.Zero);
            }

            if (_commandPool != 0 && devState.RealDestroyCommandPool != null)
                devState.RealDestroyCommandPool(devState.Device, _commandPool, IntPtr.Zero);
        }

        Array.Clear(_semaphores);
        Array.Clear(_fences);
        Array.Clear(_cmdBuffers);
        Array.Clear(_slotSubmitted);
        Array.Clear(_dstImageInitialized);
        _commandPool = 0;
        _mode = CaptureMode.None;
    }

    private enum CaptureMode
    {
        None = 0,
        DxgiInterop = 1,
        StagingPbo = 2
    }
}