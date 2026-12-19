using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Graphics;

public sealed unsafe class VulkanDeviceState
{
    public delegate* unmanaged[Stdcall]<IntPtr, VulkanCommandBufferAllocateInfo*, IntPtr*, int>
        RealAllocateCommandBuffers;

    public delegate* unmanaged[Stdcall]<IntPtr, VulkanMemoryAllocateInfo*, IntPtr, ulong*, int> RealAllocateMemory;
    public delegate* unmanaged[Stdcall]<IntPtr, VulkanCommandBufferBeginInfo*, int> RealBeginCommandBuffer;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, ulong, int> RealBindBufferMemory;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, ulong, int> RealBindImageMemory;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, int, ulong, int, uint, VulkanImageCopy*, void> RealCmdCopyImage;

    public delegate* unmanaged[Stdcall]<IntPtr, ulong, int, ulong, uint, VulkanBufferImageCopy*, void>
        RealCmdCopyImageToBuffer;

    public delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint,
        VulkanImageMemoryBarrier*, void> RealCmdPipelineBarrier;

    public delegate* unmanaged[Stdcall]<IntPtr, VulkanBufferCreateInfo*, IntPtr, ulong*, int> RealCreateBuffer;

    public delegate* unmanaged[Stdcall]<IntPtr, VulkanCommandPoolCreateInfo*, IntPtr, ulong*, int>
        RealCreateCommandPool;

    public delegate* unmanaged[Stdcall]<IntPtr, VulkanFenceCreateInfo*, IntPtr, ulong*, int> RealCreateFence;
    public delegate* unmanaged[Stdcall]<IntPtr, VulkanImageCreateInfo*, IntPtr, ulong*, int> RealCreateImage;
    public delegate* unmanaged[Stdcall]<IntPtr, VulkanSemaphoreCreateInfo*, IntPtr, ulong*, int> RealCreateSemaphore;

    public delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int>
        RealCreateSwapchainKHR;

    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealDestroyBuffer;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealDestroyCommandPool;
    public delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void> RealDestroyDevice;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealDestroyFence;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealDestroyImage;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealDestroySemaphore;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealDestroySwapchainKHR;

    // Device functions used by VulkanCaptureBridge
    public delegate* unmanaged[Stdcall]<IntPtr, int> RealDeviceWaitIdle;
    public delegate* unmanaged[Stdcall]<IntPtr, int> RealEndCommandBuffer;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, uint, IntPtr*, void> RealFreeCommandBuffers;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> RealFreeMemory;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, VulkanMemoryRequirements*, void> RealGetBufferMemoryRequirements;

    public delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr> RealGetDeviceProcAddr;
    public delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void> RealGetDeviceQueue;
    public delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void> RealGetDeviceQueue2;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, VulkanMemoryRequirements*, void> RealGetImageMemoryRequirements;

    public delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, VulkanMemoryWin32HandlePropertiesKHR*, int>
        RealGetMemoryWin32HandlePropertiesKHR;

    public delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int> RealGetSwapchainImagesKHR;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, ulong, uint, IntPtr*, int> RealMapMemory;
    public delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int> RealQueuePresentKHR;
    public delegate* unmanaged[Stdcall]<IntPtr, uint, VulkanSubmitInfo*, ulong, int> RealQueueSubmit;
    public delegate* unmanaged[Stdcall]<IntPtr, uint, int> RealResetCommandBuffer;
    public delegate* unmanaged[Stdcall]<IntPtr, uint, ulong*, int> RealResetFences;
    public delegate* unmanaged[Stdcall]<IntPtr, ulong, void> RealUnmapMemory;
    public delegate* unmanaged[Stdcall]<IntPtr, uint, ulong*, int, ulong, int> RealWaitForFences;
    public IntPtr Device { get; init; }
    public IntPtr PhysicalDevice { get; init; }
    public IntPtr Instance { get; init; }
    public long AdapterLuid { get; init; }
    public uint DefaultQueueFamilyIndex { get; init; }
    public bool HasExternalMemoryWin32 { get; init; }
    public bool HasWin32KeyedMutex { get; init; }
    public VulkanPhysicalDeviceMemoryProperties MemoryProperties { get; init; }
}

public sealed class VulkanSwapchainState
{
    public ulong Swapchain { get; init; }
    public ulong Surface { get; init; }
    public IntPtr Device { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int Format { get; init; }
    public bool IsBgra { get; init; }
    public bool CanTransferSrc { get; init; }
    public bool IsMinecraftSwapchain { get; init; }
    public ulong[] Images { get; set; } = Array.Empty<ulong>();
}

#region Vulkan Interop Structs (x64 Windows)

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanDeviceQueueCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public uint queueFamilyIndex;
    public uint queueCount;
    public float* pQueuePriorities;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanDeviceCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public uint queueCreateInfoCount;
    public VulkanDeviceQueueCreateInfo* pQueueCreateInfos;
    public uint enabledLayerCount;
    public byte** ppEnabledLayerNames;
    public uint enabledExtensionCount;
    public byte** ppEnabledExtensionNames;
    public IntPtr pEnabledFeatures;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanExtensionProperties
{
    public fixed byte extensionName[256];
    public uint specVersion;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanQueueFamilyProperties
{
    public uint queueFlags;
    public uint queueCount;
    public uint timestampValidBits;
    public uint minImageTransferGranularityWidth;
    public uint minImageTransferGranularityHeight;
    public uint minImageTransferGranularityDepth;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanMemoryType
{
    public uint propertyFlags;
    public uint heapIndex;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanPhysicalDeviceMemoryProperties
{
    public uint memoryTypeCount;
    public fixed uint memoryTypesRaw[64]; // VulkanMemoryType[32] (256 bytes, 4-byte aligned at offset 4)
    public uint memoryHeapCount;
    public fixed ulong memoryHeapsRaw[32]; // VkMemoryHeap[16] (256 bytes, 8-byte aligned at offset 264)

    public VulkanMemoryType GetMemoryType(int index)
    {
        fixed (uint* p = memoryTypesRaw)
        {
            return ((VulkanMemoryType*)p)[index];
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanPhysicalDeviceIDProperties
{
    public int sType;
    public IntPtr pNext;
    public fixed byte deviceUUID[16];
    public fixed byte driverUUID[16];
    public long deviceLUID;
    public uint deviceNodeMask;
    public uint luidValid;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanSurfaceCapabilitiesKHR
{
    public uint minImageCount;
    public uint maxImageCount;
    public uint currentWidth;
    public uint currentHeight;
    public uint minWidth;
    public uint minHeight;
    public uint maxWidth;
    public uint maxHeight;
    public uint maxImageArrayLayers;
    public uint supportedTransforms;
    public uint currentTransform;
    public uint supportedCompositeAlpha;
    public uint supportedUsageFlags;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanSwapchainCreateInfoKHR
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public ulong surface;
    public uint minImageCount;
    public int imageFormat;
    public int imageColorSpace;
    public uint imageWidth;
    public uint imageHeight;
    public uint imageArrayLayers;
    public uint imageUsage;
    public int imageSharingMode;
    public uint queueFamilyIndexCount;
    public uint* pQueueFamilyIndices;
    public uint preTransform;
    public uint compositeAlpha;
    public int presentMode;
    public uint clipped;
    public ulong oldSwapchain;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanPresentInfoKHR
{
    public int sType;
    public IntPtr pNext;
    public uint waitSemaphoreCount;
    public ulong* pWaitSemaphores;
    public uint swapchainCount;
    public ulong* pSwapchains;
    public uint* pImageIndices;
    public int* pResults;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanWin32SurfaceCreateInfoKHR
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public IntPtr hinstance;
    public IntPtr hwnd;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanCommandPoolCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public uint queueFamilyIndex;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanCommandBufferAllocateInfo
{
    public int sType;
    public IntPtr pNext;
    public ulong commandPool;
    public int level;
    public uint commandBufferCount;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanCommandBufferBeginInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public IntPtr pInheritanceInfo;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanImageSubresourceRange
{
    public uint aspectMask;
    public uint baseMipLevel;
    public uint levelCount;
    public uint baseArrayLayer;
    public uint layerCount;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanImageMemoryBarrier
{
    public int sType;
    public IntPtr pNext;
    public uint srcAccessMask;
    public uint dstAccessMask;
    public int oldLayout;
    public int newLayout;
    public uint srcQueueFamilyIndex;
    public uint dstQueueFamilyIndex;
    public ulong image;
    public VulkanImageSubresourceRange subresourceRange;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanImageSubresourceLayers
{
    public uint aspectMask;
    public uint mipLevel;
    public uint baseArrayLayer;
    public uint layerCount;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanImageCopy
{
    public VulkanImageSubresourceLayers srcSubresource;
    public int srcOffsetX, srcOffsetY, srcOffsetZ;
    public VulkanImageSubresourceLayers dstSubresource;
    public int dstOffsetX, dstOffsetY, dstOffsetZ;
    public uint extentWidth, extentHeight, extentDepth;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanBufferImageCopy
{
    public ulong bufferOffset;
    public uint bufferRowLength;
    public uint bufferImageHeight;
    public VulkanImageSubresourceLayers imageSubresource;
    public int imageOffsetX, imageOffsetY, imageOffsetZ;
    public uint imageExtentWidth, imageExtentHeight, imageExtentDepth;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanSubmitInfo
{
    public int sType;
    public IntPtr pNext;
    public uint waitSemaphoreCount;
    public ulong* pWaitSemaphores;
    public uint* pWaitDstStageMask;
    public uint commandBufferCount;
    public IntPtr* pCommandBuffers;
    public uint signalSemaphoreCount;
    public ulong* pSignalSemaphores;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanWin32KeyedMutexAcquireReleaseInfoKHR
{
    public int sType; // VK_STRUCTURE_TYPE_WIN32_KEYED_MUTEX_ACQUIRE_RELEASE_INFO_KHR = 1000075000
    public IntPtr pNext;
    public uint acquireCount;
    public ulong* pAcquireSyncs;
    public ulong* pAcquireKeys;
    public uint* pAcquireTimeouts;
    public uint releaseCount;
    public ulong* pReleaseSyncs;
    public ulong* pReleaseKeys;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanSemaphoreCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanFenceCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanExternalMemoryImageCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint handleTypes;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanImageCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public int imageType;
    public int format;
    public uint extentWidth, extentHeight, extentDepth;
    public uint mipLevels;
    public uint arrayLayers;
    public int samples;
    public int tiling;
    public uint usage;
    public int sharingMode;
    public uint queueFamilyIndexCount;
    public uint* pQueueFamilyIndices;
    public int initialLayout;
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VulkanBufferCreateInfo
{
    public int sType;
    public IntPtr pNext;
    public uint flags;
    public ulong size;
    public uint usage;
    public int sharingMode;
    public uint queueFamilyIndexCount;
    public uint* pQueueFamilyIndices;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanMemoryRequirements
{
    public ulong size;
    public ulong alignment;
    public uint memoryTypeBits;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanMemoryAllocateInfo
{
    public int sType;
    public IntPtr pNext;
    public ulong allocationSize;
    public uint memoryTypeIndex;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanImportMemoryWin32HandleInfoKHR
{
    public int sType;
    public IntPtr pNext;
    public uint handleType;
    public IntPtr handle;
    public IntPtr name;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanMemoryDedicatedAllocateInfo
{
    public int sType;
    public IntPtr pNext;
    public ulong image;
    public ulong buffer;
}

[StructLayout(LayoutKind.Sequential)]
public struct VulkanMemoryWin32HandlePropertiesKHR
{
    public int sType;
    public IntPtr pNext;
    public uint memoryTypeBits;
}

#endregion

/// <summary>
///     Hooks vulkan-1.dll exports and vkGetInstanceProcAddr/vkGetDeviceProcAddr to intercept
///     Minecraft's Vulkan device, swapchain, and vkQueuePresentKHR calls for frame capture.
/// </summary>
public static unsafe class VulkanHooks
{
    private const string EXT_EXTERNAL_MEMORY_WIN32 = "VK_KHR_external_memory_win32";
    private const string EXT_WIN32_KEYED_MUTEX = "VK_KHR_win32_keyed_mutex";
    private const uint VK_IMAGE_USAGE_TRANSFER_SRC_BIT = 0x00000001;
    private const uint VK_QUEUE_GRAPHICS_BIT = 0x00000001;
    private const uint VK_QUEUE_TRANSFER_BIT = 0x00000004;

    private static readonly object _installLock = new();
    private static volatile bool _installed;
    private static volatile bool _loggedMissingVulkan;

    private static readonly ConcurrentDictionary<IntPtr, IntPtr> _physicalToInstance = new();
    private static readonly ConcurrentDictionary<IntPtr, VulkanDeviceState> _devices = new();
    private static readonly ConcurrentDictionary<IntPtr, VulkanDeviceState> _queueToDevice = new();
    private static readonly ConcurrentDictionary<IntPtr, uint> _queueToFamily = new();
    private static readonly ConcurrentDictionary<ulong, VulkanSwapchainState> _swapchains = new();
    private static readonly ConcurrentDictionary<ulong, byte> _minecraftSurfaces = new();
    private static readonly ConcurrentDictionary<IntPtr, IntPtr> _patchedStubToReal = new();
    private static readonly ConcurrentDictionary<IntPtr, byte> _hookPtrs = new();

    private static delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr> _realVkGetInstanceProcAddr;
    private static delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr> _realVkGetDeviceProcAddr;
    private static delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int> _realVkCreateInstance;

    private static delegate* unmanaged[Stdcall]<IntPtr, VulkanDeviceCreateInfo*, IntPtr, IntPtr*, int>
        _realVkCreateDevice;

    private static delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void> _realVkDestroyDevice;
    private static delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void> _realVkGetDeviceQueue;
    private static delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void> _realVkGetDeviceQueue2;

    private static delegate* unmanaged[Stdcall]<IntPtr, VulkanWin32SurfaceCreateInfoKHR*, IntPtr, ulong*, int>
        _realVkCreateWin32SurfaceKHR;

    private static delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> _realVkDestroySurfaceKHR;

    private static delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int>
        _realVkCreateSwapchainKHR;

    private static delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void> _realVkDestroySwapchainKHR;
    private static delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int> _realVkGetSwapchainImagesKHR;
    private static delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int> _realVkQueuePresentKHR;

    // Instance-level helpers resolved via vkGetInstanceProcAddr
    private static delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr*, int> _vkEnumeratePhysicalDevices;

    private static delegate* unmanaged[Stdcall]<IntPtr, byte*, uint*, VulkanExtensionProperties*, int>
        _vkEnumerateDeviceExtensionProperties;

    private static delegate* unmanaged[Stdcall]<IntPtr, uint*, VulkanQueueFamilyProperties*, void>
        _vkGetPhysicalDeviceQueueFamilyProperties;

    private static delegate* unmanaged[Stdcall]<IntPtr, VulkanPhysicalDeviceMemoryProperties*, void>
        _vkGetPhysicalDeviceMemoryProperties;

    private static delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void> _vkGetPhysicalDeviceProperties2;

    private static delegate* unmanaged[Stdcall]<IntPtr, ulong, VulkanSurfaceCapabilitiesKHR*, int>
        _vkGetPhysicalDeviceSurfaceCapabilitiesKHR;

    public static bool IsInstalled => _installed;

    public static IntPtr HookedGetInstanceProcAddrPtr
        => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)&Hooked_vkGetInstanceProcAddr;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, string procName);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    public static void RegisterMinecraftSurface(ulong surface)
    {
        if (surface != 0)
        {
            _minecraftSurfaces[surface] = 1;
            JvmHost.AppendLog($"[VulkanHooks] Registered Minecraft VkSurfaceKHR=0x{surface:X}");
        }
    }

    public static void Reset()
    {
        _physicalToInstance.Clear();
        _devices.Clear();
        _queueToDevice.Clear();
        _queueToFamily.Clear();
        _swapchains.Clear();
        _minecraftSurfaces.Clear();
        VulkanCaptureBridge.Reset();
    }

    public static void Install(bool logWhenMissing = true)
    {
        lock (_installLock)
        {
            if (_installed)
                return;

            try
            {
                var vkModule = GetModuleHandle("vulkan-1.dll");
                if (vkModule == IntPtr.Zero)
                    vkModule = GetModuleHandle("vulkan-1");

                if (vkModule == IntPtr.Zero)
                {
                    if (logWhenMissing && !_loggedMissingVulkan)
                    {
                        _loggedMissingVulkan = true;
                        JvmHost.AppendLog("[VulkanHooks] vulkan-1.dll not loaded yet; skipping Vulkan hooks.");
                    }

                    return;
                }

                var pGetInst = GetProcAddress(vkModule, "vkGetInstanceProcAddr");
                var realGetInst = NativeThunkHelper.ResolveJumpThunk(pGetInst);
                if (realGetInst == IntPtr.Zero)
                {
                    JvmHost.AppendLog(
                        "[VulkanHooks] Could not resolve vkGetInstanceProcAddr thunk; skipping Vulkan hooks.");
                    return;
                }

                _realVkGetInstanceProcAddr = (delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)realGetInst;
                _patchedStubToReal[pGetInst] = realGetInst;
                _hookPtrs[HookedGetInstanceProcAddrPtr] = 1;
                NativeThunkHelper.PatchJumpThunk(pGetInst, HookedGetInstanceProcAddrPtr);

                HookExport(vkModule, "vkGetDeviceProcAddr",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)&Hooked_vkGetDeviceProcAddr,
                    out var realGetDev);
                _realVkGetDeviceProcAddr = (delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)realGetDev;

                HookExport(vkModule, "vkCreateInstance",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)&Hooked_vkCreateInstance,
                    out var realCreateInst);
                _realVkCreateInstance = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)realCreateInst;

                HookExport(vkModule, "vkCreateDevice",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanDeviceCreateInfo*, IntPtr, IntPtr*, int>)
                    &Hooked_vkCreateDevice,
                    out var realCreateDev);
                _realVkCreateDevice =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanDeviceCreateInfo*, IntPtr, IntPtr*, int>)realCreateDev;

                HookExport(vkModule, "vkDestroyDevice",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)&Hooked_vkDestroyDevice,
                    out var realDestroyDev);
                _realVkDestroyDevice = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)realDestroyDev;

                HookExport(vkModule, "vkGetDeviceQueue",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)&Hooked_vkGetDeviceQueue,
                    out var realGetQueue);
                _realVkGetDeviceQueue = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)realGetQueue;

                HookExport(vkModule, "vkGetDeviceQueue2",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void>)&Hooked_vkGetDeviceQueue2,
                    out var realGetQueue2);
                _realVkGetDeviceQueue2 = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void>)realGetQueue2;

                HookExport(vkModule, "vkCreateWin32SurfaceKHR",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanWin32SurfaceCreateInfoKHR*, IntPtr, ulong*, int
                        >)&Hooked_vkCreateWin32SurfaceKHR,
                    out var realCreateWin32Surf);
                _realVkCreateWin32SurfaceKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanWin32SurfaceCreateInfoKHR*, IntPtr, ulong*, int>)
                    realCreateWin32Surf;

                HookExport(vkModule, "vkDestroySurfaceKHR",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)&Hooked_vkDestroySurfaceKHR,
                    out var realDestroySurf);
                _realVkDestroySurfaceKHR = (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)realDestroySurf;

                HookExport(vkModule, "vkCreateSwapchainKHR",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int>)
                    &Hooked_vkCreateSwapchainKHR,
                    out var realCreateSwap);
                _realVkCreateSwapchainKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int>)
                    realCreateSwap;

                HookExport(vkModule, "vkDestroySwapchainKHR",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)&Hooked_vkDestroySwapchainKHR,
                    out var realDestroySwap);
                _realVkDestroySwapchainKHR = (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)realDestroySwap;

                HookExport(vkModule, "vkGetSwapchainImagesKHR",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int>)
                    &Hooked_vkGetSwapchainImagesKHR,
                    out var realGetImages);
                _realVkGetSwapchainImagesKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int>)realGetImages;

                HookExport(vkModule, "vkQueuePresentKHR",
                    (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int>)&Hooked_vkQueuePresentKHR,
                    out var realPresent);
                _realVkQueuePresentKHR = (delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int>)realPresent;

                _installed = true;
                JvmHost.AppendLog("[VulkanHooks] Installed Vulkan hooks on vulkan-1.dll.");
            }
            catch (Exception ex)
            {
                JvmHost.AppendLog($"[VulkanHooks] Failed to install: {ex.Message}");
            }
        }
    }

    private static void HookExport(IntPtr module, string name, IntPtr hookPtr, out IntPtr realPtr)
    {
        realPtr = IntPtr.Zero;
        var pExport = GetProcAddress(module, name);
        if (pExport == IntPtr.Zero)
            return;

        var resolved = NativeThunkHelper.ResolveJumpThunk(pExport);
        if (resolved == IntPtr.Zero)
            return;

        realPtr = resolved;
        _patchedStubToReal[pExport] = resolved;
        _hookPtrs[hookPtr] = 1;
        NativeThunkHelper.PatchJumpThunk(pExport, hookPtr);
    }

    private static IntPtr UnwrapRealProc(IntPtr proc, IntPtr fallbackReal = default)
    {
        if (proc == IntPtr.Zero)
            return fallbackReal;
        if (_patchedStubToReal.TryGetValue(proc, out var real))
            return real;
        if (_hookPtrs.ContainsKey(proc))
            return fallbackReal;
        return proc;
    }

    private static IntPtr ResolveInstanceProc(IntPtr instance, string name)
    {
        if (_realVkGetInstanceProcAddr == null)
            return IntPtr.Zero;

        var pName = Marshal.StringToHGlobalAnsi(name);
        try
        {
            return UnwrapRealProc(_realVkGetInstanceProcAddr(instance, (byte*)pName));
        }
        finally
        {
            Marshal.FreeHGlobal(pName);
        }
    }

    private static IntPtr ResolveDeviceProc(delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr> getter, IntPtr device,
        string name)
    {
        if (getter == null || device == IntPtr.Zero)
            return IntPtr.Zero;

        var pName = Marshal.StringToHGlobalAnsi(name);
        try
        {
            return UnwrapRealProc(getter(device, (byte*)pName));
        }
        finally
        {
            Marshal.FreeHGlobal(pName);
        }
    }

    private static void EnsureInstanceProcs(IntPtr instance)
    {
        if (instance == IntPtr.Zero)
            return;

        if (_vkEnumeratePhysicalDevices == null)
            _vkEnumeratePhysicalDevices =
                (delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr*, int>)ResolveInstanceProc(instance,
                    "vkEnumeratePhysicalDevices");
        if (_vkEnumerateDeviceExtensionProperties == null)
            _vkEnumerateDeviceExtensionProperties =
                (delegate* unmanaged[Stdcall]<IntPtr, byte*, uint*, VulkanExtensionProperties*, int>)
                ResolveInstanceProc(instance, "vkEnumerateDeviceExtensionProperties");
        if (_vkGetPhysicalDeviceQueueFamilyProperties == null)
            _vkGetPhysicalDeviceQueueFamilyProperties =
                (delegate* unmanaged[Stdcall]<IntPtr, uint*, VulkanQueueFamilyProperties*, void>)ResolveInstanceProc(
                    instance, "vkGetPhysicalDeviceQueueFamilyProperties");
        if (_vkGetPhysicalDeviceMemoryProperties == null)
            _vkGetPhysicalDeviceMemoryProperties =
                (delegate* unmanaged[Stdcall]<IntPtr, VulkanPhysicalDeviceMemoryProperties*, void>)ResolveInstanceProc(
                    instance, "vkGetPhysicalDeviceMemoryProperties");
        if (_vkGetPhysicalDeviceProperties2 == null)
            _vkGetPhysicalDeviceProperties2 =
                (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)ResolveInstanceProc(instance,
                    "vkGetPhysicalDeviceProperties2");
        if (_vkGetPhysicalDeviceProperties2 == null)
            _vkGetPhysicalDeviceProperties2 =
                (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)ResolveInstanceProc(instance,
                    "vkGetPhysicalDeviceProperties2KHR");
        if (_vkGetPhysicalDeviceSurfaceCapabilitiesKHR == null)
            _vkGetPhysicalDeviceSurfaceCapabilitiesKHR =
                (delegate* unmanaged[Stdcall]<IntPtr, ulong, VulkanSurfaceCapabilitiesKHR*, int>)ResolveInstanceProc(
                    instance, "vkGetPhysicalDeviceSurfaceCapabilitiesKHR");

        if (_realVkGetDeviceProcAddr == null)
            _realVkGetDeviceProcAddr =
                (delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)ResolveInstanceProc(instance,
                    "vkGetDeviceProcAddr");
        if (_realVkCreateDevice == null)
            _realVkCreateDevice =
                (delegate* unmanaged[Stdcall]<IntPtr, VulkanDeviceCreateInfo*, IntPtr, IntPtr*, int>)
                ResolveInstanceProc(instance, "vkCreateDevice");
        if (_realVkCreateWin32SurfaceKHR == null)
            _realVkCreateWin32SurfaceKHR =
                (delegate* unmanaged[Stdcall]<IntPtr, VulkanWin32SurfaceCreateInfoKHR*, IntPtr, ulong*, int>)
                ResolveInstanceProc(instance, "vkCreateWin32SurfaceKHR");
        if (_realVkDestroySurfaceKHR == null)
            _realVkDestroySurfaceKHR =
                (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveInstanceProc(instance,
                    "vkDestroySurfaceKHR");

        if (_vkEnumeratePhysicalDevices != null)
        {
            uint count = 0;
            if (_vkEnumeratePhysicalDevices(instance, &count, null) >= 0 && count > 0)
            {
                var devs = stackalloc IntPtr[(int)Math.Min(count, 16u)];
                var fetch = Math.Min(count, 16u);
                if (_vkEnumeratePhysicalDevices(instance, &fetch, devs) >= 0)
                    for (uint i = 0; i < fetch; i++)
                        _physicalToInstance[devs[i]] = instance;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static IntPtr Hooked_vkGetInstanceProcAddr(IntPtr instance, byte* pName)
    {
        if (_realVkGetInstanceProcAddr == null)
            return IntPtr.Zero;

        var real = UnwrapRealProc(_realVkGetInstanceProcAddr(instance, pName));
        if (real == IntPtr.Zero || pName == null)
            return real;

        var name = Marshal.PtrToStringAnsi((IntPtr)pName);
        switch (name)
        {
            case "vkGetInstanceProcAddr":
                return HookedGetInstanceProcAddrPtr;
            case "vkGetDeviceProcAddr":
                if (_realVkGetDeviceProcAddr == null)
                    _realVkGetDeviceProcAddr = (delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)&Hooked_vkGetDeviceProcAddr;
            case "vkCreateInstance":
                if (_realVkCreateInstance == null)
                    _realVkCreateInstance = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)&Hooked_vkCreateInstance;
            case "vkCreateDevice":
                if (_realVkCreateDevice == null)
                    _realVkCreateDevice =
                        (delegate* unmanaged[Stdcall]<IntPtr, VulkanDeviceCreateInfo*, IntPtr, IntPtr*, int>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanDeviceCreateInfo*, IntPtr, IntPtr*, int>)
                    &Hooked_vkCreateDevice;
            case "vkDestroyDevice":
                if (_realVkDestroyDevice == null)
                    _realVkDestroyDevice = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)&Hooked_vkDestroyDevice;
            case "vkGetDeviceQueue":
                if (_realVkGetDeviceQueue == null)
                    _realVkGetDeviceQueue = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)
                    &Hooked_vkGetDeviceQueue;
            case "vkGetDeviceQueue2":
                if (_realVkGetDeviceQueue2 == null)
                    _realVkGetDeviceQueue2 = (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void>)&Hooked_vkGetDeviceQueue2;
            case "vkCreateWin32SurfaceKHR":
                if (_realVkCreateWin32SurfaceKHR == null)
                    _realVkCreateWin32SurfaceKHR =
                        (delegate* unmanaged[Stdcall]<IntPtr, VulkanWin32SurfaceCreateInfoKHR*, IntPtr, ulong*, int>)
                        real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanWin32SurfaceCreateInfoKHR*, IntPtr, ulong*,
                    int>)&Hooked_vkCreateWin32SurfaceKHR;
            case "vkDestroySurfaceKHR":
                if (_realVkDestroySurfaceKHR == null)
                    _realVkDestroySurfaceKHR = (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)&Hooked_vkDestroySurfaceKHR;
            case "vkCreateSwapchainKHR":
                if (_realVkCreateSwapchainKHR == null)
                    _realVkCreateSwapchainKHR =
                        (delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int
                    >)&Hooked_vkCreateSwapchainKHR;
            case "vkDestroySwapchainKHR":
                if (_realVkDestroySwapchainKHR == null)
                    _realVkDestroySwapchainKHR = (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)&Hooked_vkDestroySwapchainKHR;
            case "vkGetSwapchainImagesKHR":
                if (_realVkGetSwapchainImagesKHR == null)
                    _realVkGetSwapchainImagesKHR =
                        (delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int>)
                    &Hooked_vkGetSwapchainImagesKHR;
            case "vkQueuePresentKHR":
                if (_realVkQueuePresentKHR == null)
                    _realVkQueuePresentKHR = (delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int>)real;
                return (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int>)
                    &Hooked_vkQueuePresentKHR;
            default:
                return real;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static IntPtr Hooked_vkGetDeviceProcAddr(IntPtr device, byte* pName)
    {
        var getter = _devices.TryGetValue(device, out var devState) && devState.RealGetDeviceProcAddr != null
            ? devState.RealGetDeviceProcAddr
            : _realVkGetDeviceProcAddr;

        if (getter == null)
            return IntPtr.Zero;

        var real = UnwrapRealProc(getter(device, pName));
        if (real == IntPtr.Zero || pName == null)
            return real;

        var name = Marshal.PtrToStringAnsi((IntPtr)pName);
        return name switch
        {
            "vkGetDeviceProcAddr" =>
                (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)&Hooked_vkGetDeviceProcAddr,
            "vkDestroyDevice" => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)&Hooked_vkDestroyDevice,
            "vkGetDeviceQueue" => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)
                &Hooked_vkGetDeviceQueue,
            "vkGetDeviceQueue2" =>
                (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void>)&Hooked_vkGetDeviceQueue2,
            "vkCreateSwapchainKHR" => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*,
                IntPtr, ulong*, int>)&Hooked_vkCreateSwapchainKHR,
            "vkDestroySwapchainKHR" => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)
                &Hooked_vkDestroySwapchainKHR,
            "vkGetSwapchainImagesKHR" => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int>)
                &Hooked_vkGetSwapchainImagesKHR,
            "vkQueuePresentKHR" => (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int>)
                &Hooked_vkQueuePresentKHR,
            _ => real
        };
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int Hooked_vkCreateInstance(IntPtr pCreateInfo, IntPtr pAllocator, IntPtr* pInstance)
    {
        if (_realVkCreateInstance == null)
            return -3; // VK_ERROR_INITIALIZATION_FAILED

        var res = _realVkCreateInstance(pCreateInfo, pAllocator, pInstance);
        if (res >= 0 && pInstance != null && *pInstance != IntPtr.Zero)
        {
            EnsureInstanceProcs(*pInstance);
            JvmHost.AppendLog($"[VulkanHooks] vkCreateInstance succeeded (VkInstance=0x{*pInstance:X})");
        }

        return res;
    }

    private static bool IsDeviceExtensionSupported(IntPtr physicalDevice, string extensionName)
    {
        if (_vkEnumerateDeviceExtensionProperties == null || physicalDevice == IntPtr.Zero)
            return false;

        uint count = 0;
        if (_vkEnumerateDeviceExtensionProperties(physicalDevice, null, &count, null) < 0 || count == 0)
            return false;

        var props = new VulkanExtensionProperties[count];
        fixed (VulkanExtensionProperties* pProps = props)
        {
            if (_vkEnumerateDeviceExtensionProperties(physicalDevice, null, &count, pProps) < 0)
                return false;

            for (var i = 0; i < count; i++)
            {
                var name = Marshal.PtrToStringAnsi((IntPtr)pProps[i].extensionName) ?? string.Empty;
                if (string.Equals(name, extensionName, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    private static long QueryPhysicalDeviceLuid(IntPtr physicalDevice)
    {
        if (_vkGetPhysicalDeviceProperties2 == null || physicalDevice == IntPtr.Zero)
            return 0;

        var idProps = new VulkanPhysicalDeviceIDProperties
        {
            sType = 1000071004, // VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_ID_PROPERTIES
            pNext = IntPtr.Zero
        };

        // VkPhysicalDeviceProperties2 is 16 bytes header + 824 bytes VkPhysicalDeviceProperties = 840 bytes.
        // Allocate 1024 zeroed bytes so driver writes safely without overflow.
        var props2 = Marshal.AllocHGlobal(1024);
        try
        {
            Unsafe.InitBlockUnaligned((void*)props2, 0, 1024);
            *(int*)props2 = 1000059001; // VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2
            *(IntPtr*)((byte*)props2 + 8) = (IntPtr)(&idProps);
            _vkGetPhysicalDeviceProperties2(physicalDevice, props2);
            return idProps.luidValid != 0 ? idProps.deviceLUID : 0;
        }
        finally
        {
            Marshal.FreeHGlobal(props2);
        }
    }

    private static uint PickDefaultQueueFamily(IntPtr physicalDevice, VulkanDeviceCreateInfo* pCreateInfo)
    {
        if (pCreateInfo == null || pCreateInfo->queueCreateInfoCount == 0 || pCreateInfo->pQueueCreateInfos == null)
            return 0;

        var fallback = pCreateInfo->pQueueCreateInfos[0].queueFamilyIndex;
        if (_vkGetPhysicalDeviceQueueFamilyProperties == null || physicalDevice == IntPtr.Zero)
            return fallback;

        uint count = 0;
        _vkGetPhysicalDeviceQueueFamilyProperties(physicalDevice, &count, null);
        if (count == 0)
            return fallback;

        var qProps = new VulkanQueueFamilyProperties[count];
        fixed (VulkanQueueFamilyProperties* pQProps = qProps)
        {
            _vkGetPhysicalDeviceQueueFamilyProperties(physicalDevice, &count, pQProps);
        }

        for (uint i = 0; i < pCreateInfo->queueCreateInfoCount; i++)
        {
            var fam = pCreateInfo->pQueueCreateInfos[i].queueFamilyIndex;
            if (fam < count && (qProps[fam].queueFlags & (VK_QUEUE_GRAPHICS_BIT | VK_QUEUE_TRANSFER_BIT)) != 0)
                return fam;
        }

        return fallback;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int Hooked_vkCreateDevice(IntPtr physicalDevice, VulkanDeviceCreateInfo* pCreateInfo,
        IntPtr pAllocator, IntPtr* pDevice)
    {
        if (_realVkCreateDevice == null)
            return -3;

        var hasExtMemWin32 = false;
        var hasKeyedMutex = false;
        var injectedExtMem = false;
        var extStrPtr = IntPtr.Zero;
        var kmExtStrPtr = IntPtr.Zero;
        var newExtArrayPtr = IntPtr.Zero;

        var res = -1;
        if (pCreateInfo != null && IsDeviceExtensionSupported(physicalDevice, EXT_EXTERNAL_MEMORY_WIN32))
        {
            var alreadyEnabledExtMem = false;
            var alreadyEnabledKm = false;
            for (uint i = 0; i < pCreateInfo->enabledExtensionCount; i++)
            {
                var ext = Marshal.PtrToStringAnsi((IntPtr)pCreateInfo->ppEnabledExtensionNames[i]);
                if (string.Equals(ext, EXT_EXTERNAL_MEMORY_WIN32, StringComparison.Ordinal))
                    alreadyEnabledExtMem = true;
                else if (string.Equals(ext, EXT_WIN32_KEYED_MUTEX, StringComparison.Ordinal))
                    alreadyEnabledKm = true;
            }

            var wantKm = !alreadyEnabledKm && IsDeviceExtensionSupported(physicalDevice, EXT_WIN32_KEYED_MUTEX);
            var wantExtMem = !alreadyEnabledExtMem;

            if (!wantExtMem && !wantKm)
            {
                hasExtMemWin32 = true;
                hasKeyedMutex = alreadyEnabledKm;
                res = _realVkCreateDevice(physicalDevice, pCreateInfo, pAllocator, pDevice);
            }
            else
            {
                var oldCount = pCreateInfo->enabledExtensionCount;
                var extraCount = (wantExtMem ? 1u : 0u) + (wantKm ? 1u : 0u);
                var newCount = oldCount + extraCount;
                newExtArrayPtr = Marshal.AllocHGlobal((int)(newCount * (uint)sizeof(IntPtr)));
                var arr = (byte**)newExtArrayPtr;
                for (uint i = 0; i < oldCount; i++)
                    arr[i] = pCreateInfo->ppEnabledExtensionNames[i];

                var writePos = oldCount;
                if (wantExtMem)
                {
                    extStrPtr = Marshal.StringToHGlobalAnsi(EXT_EXTERNAL_MEMORY_WIN32);
                    arr[writePos++] = (byte*)extStrPtr;
                }

                if (wantKm)
                {
                    kmExtStrPtr = Marshal.StringToHGlobalAnsi(EXT_WIN32_KEYED_MUTEX);
                    arr[writePos++] = (byte*)kmExtStrPtr;
                }

                var modified = *pCreateInfo;
                modified.enabledExtensionCount = newCount;
                modified.ppEnabledExtensionNames = arr;

                res = _realVkCreateDevice(physicalDevice, &modified, pAllocator, pDevice);
                if (res >= 0)
                {
                    hasExtMemWin32 = true;
                    hasKeyedMutex = alreadyEnabledKm || wantKm;
                    injectedExtMem = true;
                }
                else if (wantKm && wantExtMem)
                {
                    JvmHost.AppendLog(
                        $"[VulkanHooks] vkCreateDevice with {EXT_WIN32_KEYED_MUTEX} returned {res}; retrying with {EXT_EXTERNAL_MEMORY_WIN32} only.");
                    modified.enabledExtensionCount = oldCount + 1;
                    res = _realVkCreateDevice(physicalDevice, &modified, pAllocator, pDevice);
                    if (res >= 0)
                    {
                        hasExtMemWin32 = true;
                        injectedExtMem = true;
                    }
                    else
                    {
                        res = _realVkCreateDevice(physicalDevice, pCreateInfo, pAllocator, pDevice);
                    }
                }
                else
                {
                    JvmHost.AppendLog(
                        $"[VulkanHooks] vkCreateDevice with {EXT_EXTERNAL_MEMORY_WIN32} returned {res}; retrying original CreateInfo.");
                    res = _realVkCreateDevice(physicalDevice, pCreateInfo, pAllocator, pDevice);
                }
            }
        }
        else
        {
            res = _realVkCreateDevice(physicalDevice, pCreateInfo, pAllocator, pDevice);
        }

        if (extStrPtr != IntPtr.Zero) Marshal.FreeHGlobal(extStrPtr);
        if (kmExtStrPtr != IntPtr.Zero) Marshal.FreeHGlobal(kmExtStrPtr);
        if (newExtArrayPtr != IntPtr.Zero) Marshal.FreeHGlobal(newExtArrayPtr);

        if (res >= 0 && pDevice != null && *pDevice != IntPtr.Zero)
        {
            var device = *pDevice;
            _physicalToInstance.TryGetValue(physicalDevice, out var instance);
            if (instance != IntPtr.Zero)
                EnsureInstanceProcs(instance);

            var memProps = default(VulkanPhysicalDeviceMemoryProperties);
            if (_vkGetPhysicalDeviceMemoryProperties != null)
                _vkGetPhysicalDeviceMemoryProperties(physicalDevice, &memProps);

            var luid = QueryPhysicalDeviceLuid(physicalDevice);
            var defaultFamily = PickDefaultQueueFamily(physicalDevice, pCreateInfo);

            var getDevProc = _realVkGetDeviceProcAddr;
            if (getDevProc == null && instance != IntPtr.Zero)
                getDevProc =
                    (delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr>)ResolveInstanceProc(instance,
                        "vkGetDeviceProcAddr");

            var state = new VulkanDeviceState
            {
                Device = device,
                PhysicalDevice = physicalDevice,
                Instance = instance,
                AdapterLuid = luid,
                DefaultQueueFamilyIndex = defaultFamily,
                HasExternalMemoryWin32 = hasExtMemWin32,
                HasWin32KeyedMutex = hasKeyedMutex,
                MemoryProperties = memProps,
                RealGetDeviceProcAddr = getDevProc,
                RealDestroyDevice =
                    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroyDevice"),
                RealGetDeviceQueue =
                    (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr*, void>)ResolveDeviceProc(getDevProc,
                        device, "vkGetDeviceQueue"),
                RealGetDeviceQueue2 =
                    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, void>)ResolveDeviceProc(getDevProc, device,
                        "vkGetDeviceQueue2"),
                RealCreateSwapchainKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanSwapchainCreateInfoKHR*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkCreateSwapchainKHR"),
                RealDestroySwapchainKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroySwapchainKHR"),
                RealGetSwapchainImagesKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, uint*, ulong*, int>)ResolveDeviceProc(getDevProc,
                        device, "vkGetSwapchainImagesKHR"),
                RealQueuePresentKHR =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanPresentInfoKHR*, int>)ResolveDeviceProc(getDevProc,
                        device, "vkQueuePresentKHR"),

                RealDeviceWaitIdle =
                    (delegate* unmanaged[Stdcall]<IntPtr, int>)ResolveDeviceProc(getDevProc, device,
                        "vkDeviceWaitIdle"),
                RealCreateCommandPool =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanCommandPoolCreateInfo*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkCreateCommandPool"),
                RealDestroyCommandPool =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroyCommandPool"),
                RealAllocateCommandBuffers =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanCommandBufferAllocateInfo*, IntPtr*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkAllocateCommandBuffers"),
                RealFreeCommandBuffers =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, uint, IntPtr*, void>)ResolveDeviceProc(getDevProc,
                        device, "vkFreeCommandBuffers"),
                RealResetCommandBuffer =
                    (delegate* unmanaged[Stdcall]<IntPtr, uint, int>)ResolveDeviceProc(getDevProc, device,
                        "vkResetCommandBuffer"),
                RealBeginCommandBuffer =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanCommandBufferBeginInfo*, int>)ResolveDeviceProc(
                        getDevProc, device, "vkBeginCommandBuffer"),
                RealEndCommandBuffer =
                    (delegate* unmanaged[Stdcall]<IntPtr, int>)ResolveDeviceProc(getDevProc, device,
                        "vkEndCommandBuffer"),
                RealCmdPipelineBarrier =
                    (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint, uint, IntPtr, uint, IntPtr, uint,
                        VulkanImageMemoryBarrier*, void>)ResolveDeviceProc(getDevProc, device, "vkCmdPipelineBarrier"),
                RealCmdCopyImage =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, int, ulong, int, uint, VulkanImageCopy*, void>)
                    ResolveDeviceProc(getDevProc, device, "vkCmdCopyImage"),
                RealCmdCopyImageToBuffer =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, int, ulong, uint, VulkanBufferImageCopy*, void>)
                    ResolveDeviceProc(getDevProc, device, "vkCmdCopyImageToBuffer"),
                RealQueueSubmit =
                    (delegate* unmanaged[Stdcall]<IntPtr, uint, VulkanSubmitInfo*, ulong, int>)ResolveDeviceProc(
                        getDevProc, device, "vkQueueSubmit"),
                RealCreateSemaphore =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanSemaphoreCreateInfo*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkCreateSemaphore"),
                RealDestroySemaphore =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroySemaphore"),
                RealCreateFence =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanFenceCreateInfo*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkCreateFence"),
                RealDestroyFence =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroyFence"),
                RealWaitForFences =
                    (delegate* unmanaged[Stdcall]<IntPtr, uint, ulong*, int, ulong, int>)ResolveDeviceProc(getDevProc,
                        device, "vkWaitForFences"),
                RealResetFences =
                    (delegate* unmanaged[Stdcall]<IntPtr, uint, ulong*, int>)ResolveDeviceProc(getDevProc, device,
                        "vkResetFences"),
                RealCreateImage =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanImageCreateInfo*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkCreateImage"),
                RealDestroyImage =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroyImage"),
                RealGetImageMemoryRequirements =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, VulkanMemoryRequirements*, void>)ResolveDeviceProc(
                        getDevProc, device, "vkGetImageMemoryRequirements"),
                RealBindImageMemory =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, ulong, int>)ResolveDeviceProc(getDevProc,
                        device, "vkBindImageMemory"),
                RealCreateBuffer =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanBufferCreateInfo*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkCreateBuffer"),
                RealDestroyBuffer =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkDestroyBuffer"),
                RealGetBufferMemoryRequirements =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, VulkanMemoryRequirements*, void>)ResolveDeviceProc(
                        getDevProc, device, "vkGetBufferMemoryRequirements"),
                RealBindBufferMemory =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, ulong, int>)ResolveDeviceProc(getDevProc,
                        device, "vkBindBufferMemory"),
                RealAllocateMemory =
                    (delegate* unmanaged[Stdcall]<IntPtr, VulkanMemoryAllocateInfo*, IntPtr, ulong*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkAllocateMemory"),
                RealFreeMemory =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, IntPtr, void>)ResolveDeviceProc(getDevProc, device,
                        "vkFreeMemory"),
                RealMapMemory =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, ulong, ulong, uint, IntPtr*, int>)ResolveDeviceProc(
                        getDevProc, device, "vkMapMemory"),
                RealUnmapMemory =
                    (delegate* unmanaged[Stdcall]<IntPtr, ulong, void>)ResolveDeviceProc(getDevProc, device,
                        "vkUnmapMemory"),
                RealGetMemoryWin32HandlePropertiesKHR = hasExtMemWin32
                    ? (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, VulkanMemoryWin32HandlePropertiesKHR*, int>)
                    ResolveDeviceProc(getDevProc, device, "vkGetMemoryWin32HandlePropertiesKHR")
                    : null
            };

            _devices[device] = state;
            JvmHost.AppendLog(
                $"[VulkanHooks] vkCreateDevice succeeded (device=0x{device:X}, luid=0x{luid:X}, queueFamily={defaultFamily}, extMemWin32={hasExtMemWin32}, keyedMutex={hasKeyedMutex}, injected={injectedExtMem})");
        }

        return res;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static void Hooked_vkDestroyDevice(IntPtr device, IntPtr pAllocator)
    {
        VulkanCaptureBridge.OnDeviceDestroyed(device);

        if (_devices.TryRemove(device, out var state) && state.RealDestroyDevice != null)
        {
            state.RealDestroyDevice(device, pAllocator);
            return;
        }

        if (_realVkDestroyDevice != null)
            _realVkDestroyDevice(device, pAllocator);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static void Hooked_vkGetDeviceQueue(IntPtr device, uint queueFamilyIndex, uint queueIndex, IntPtr* pQueue)
    {
        if (_devices.TryGetValue(device, out var state) && state.RealGetDeviceQueue != null)
            state.RealGetDeviceQueue(device, queueFamilyIndex, queueIndex, pQueue);
        else if (_realVkGetDeviceQueue != null)
            _realVkGetDeviceQueue(device, queueFamilyIndex, queueIndex, pQueue);

        if (pQueue != null && *pQueue != IntPtr.Zero)
        {
            _queueToFamily[*pQueue] = queueFamilyIndex;
            if (state != null)
                _queueToDevice[*pQueue] = state;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static void Hooked_vkGetDeviceQueue2(IntPtr device, IntPtr pQueueInfo, IntPtr* pQueue)
    {
        if (_devices.TryGetValue(device, out var state) && state.RealGetDeviceQueue2 != null)
            state.RealGetDeviceQueue2(device, pQueueInfo, pQueue);
        else if (_realVkGetDeviceQueue2 != null)
            _realVkGetDeviceQueue2(device, pQueueInfo, pQueue);

        if (pQueue != null && *pQueue != IntPtr.Zero && pQueueInfo != IntPtr.Zero)
        {
            // VkDeviceQueueInfo2: sType(4)+pad(4)+pNext(8)+flags(4)+queueFamilyIndex(4)
            var fam = *(uint*)((byte*)pQueueInfo + 20);
            _queueToFamily[*pQueue] = fam;
            if (state != null)
                _queueToDevice[*pQueue] = state;
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int Hooked_vkCreateWin32SurfaceKHR(IntPtr instance, VulkanWin32SurfaceCreateInfoKHR* pCreateInfo,
        IntPtr pAllocator, ulong* pSurface)
    {
        if (_realVkCreateWin32SurfaceKHR == null)
            return -3;

        var res = _realVkCreateWin32SurfaceKHR(instance, pCreateInfo, pAllocator, pSurface);
        if (res >= 0 && pSurface != null && *pSurface != 0 && pCreateInfo != null)
        {
            var hwnd = pCreateInfo->hwnd;
            if (hwnd != IntPtr.Zero && hwnd != NativeHooks.OsuHwnd)
            {
                var sb = new StringBuilder(256);
                GetWindowText(hwnd, sb, 256);
                var title = sb.ToString();
                if (!title.StartsWith("osu!", StringComparison.OrdinalIgnoreCase) &&
                    !NativeHooks.IsUtilityWindowTitle(title))
                    RegisterMinecraftSurface(*pSurface);
            }
        }

        return res;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static void Hooked_vkDestroySurfaceKHR(IntPtr instance, ulong surface, IntPtr pAllocator)
    {
        _minecraftSurfaces.TryRemove(surface, out _);
        if (_realVkDestroySurfaceKHR != null)
            _realVkDestroySurfaceKHR(instance, surface, pAllocator);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int Hooked_vkCreateSwapchainKHR(IntPtr device, VulkanSwapchainCreateInfoKHR* pCreateInfo,
        IntPtr pAllocator, ulong* pSwapchain)
    {
        _devices.TryGetValue(device, out var devState);
        var realCreate = devState != null && devState.RealCreateSwapchainKHR != null
            ? devState.RealCreateSwapchainKHR
            : _realVkCreateSwapchainKHR;
        if (realCreate == null)
            return -3;

        var canTransferSrc = false;
        int res;

        if (pCreateInfo != null)
        {
            var modified = *pCreateInfo;

            if (devState != null && _vkGetPhysicalDeviceSurfaceCapabilitiesKHR != null)
            {
                VulkanSurfaceCapabilitiesKHR caps = default;
                if (_vkGetPhysicalDeviceSurfaceCapabilitiesKHR(devState.PhysicalDevice, pCreateInfo->surface, &caps) >=
                    0)
                    if ((caps.supportedUsageFlags & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) != 0)
                    {
                        modified.imageUsage |= VK_IMAGE_USAGE_TRANSFER_SRC_BIT;
                        canTransferSrc = true;
                    }
            }

            res = realCreate(device, &modified, pAllocator, pSwapchain);
            if (res < 0 && modified.imageUsage != pCreateInfo->imageUsage)
            {
                canTransferSrc = (pCreateInfo->imageUsage & VK_IMAGE_USAGE_TRANSFER_SRC_BIT) != 0;
                res = realCreate(device, pCreateInfo, pAllocator, pSwapchain);
            }

            if (res >= 0 && pSwapchain != null && *pSwapchain != 0)
            {
                if (pCreateInfo->oldSwapchain != 0)
                    _swapchains.TryRemove(pCreateInfo->oldSwapchain, out _);

                var swapchain = *pSwapchain;
                var images = FetchSwapchainImages(devState, device, swapchain);
                var w = (int)pCreateInfo->imageWidth;
                var h = (int)pCreateInfo->imageHeight;
                var fmt = pCreateInfo->imageFormat;
                var isBgra = fmt is >= 44 and <= 50; // VK_FORMAT_B8G8R8A8_*
                var isMc = _minecraftSurfaces.ContainsKey(pCreateInfo->surface) ||
                           (_minecraftSurfaces.IsEmpty && w >= 200 && h >= 200);

                _swapchains[swapchain] = new VulkanSwapchainState
                {
                    Swapchain = swapchain,
                    Surface = pCreateInfo->surface,
                    Device = device,
                    Width = w,
                    Height = h,
                    Format = fmt,
                    IsBgra = isBgra,
                    CanTransferSrc = canTransferSrc,
                    IsMinecraftSwapchain = isMc,
                    Images = images
                };

                JvmHost.AppendLog(
                    $"[VulkanHooks] vkCreateSwapchainKHR (swap=0x{swapchain:X}, {w}x{h}, fmt={fmt}, isBgra={isBgra}, images={images.Length}, transferSrc={canTransferSrc}, isMc={isMc})");
            }
        }
        else
        {
            res = realCreate(device, pCreateInfo, pAllocator, pSwapchain);
        }

        return res;
    }

    private static ulong[] FetchSwapchainImages(VulkanDeviceState? devState, IntPtr device, ulong swapchain)
    {
        var getImages = devState != null && devState.RealGetSwapchainImagesKHR != null
            ? devState.RealGetSwapchainImagesKHR
            : _realVkGetSwapchainImagesKHR;
        if (getImages == null)
            return [];

        uint count = 0;
        if (getImages(device, swapchain, &count, null) < 0 || count == 0)
            return [];

        var images = new ulong[count];
        fixed (ulong* pImages = images)
        {
            if (getImages(device, swapchain, &count, pImages) < 0)
                return [];
        }

        return images;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static void Hooked_vkDestroySwapchainKHR(IntPtr device, ulong swapchain, IntPtr pAllocator)
    {
        _swapchains.TryRemove(swapchain, out _);

        if (_devices.TryGetValue(device, out var devState) && devState.RealDestroySwapchainKHR != null)
        {
            devState.RealDestroySwapchainKHR(device, swapchain, pAllocator);
            return;
        }

        if (_realVkDestroySwapchainKHR != null)
            _realVkDestroySwapchainKHR(device, swapchain, pAllocator);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int Hooked_vkGetSwapchainImagesKHR(IntPtr device, ulong swapchain, uint* pSwapchainImageCount,
        ulong* pSwapchainImages)
    {
        var getImages = _devices.TryGetValue(device, out var devState) && devState.RealGetSwapchainImagesKHR != null
            ? devState.RealGetSwapchainImagesKHR
            : _realVkGetSwapchainImagesKHR;

        if (getImages == null)
            return -3;

        var res = getImages(device, swapchain, pSwapchainImageCount, pSwapchainImages);
        if (res >= 0 && pSwapchainImages != null && pSwapchainImageCount != null && *pSwapchainImageCount > 0 &&
            _swapchains.TryGetValue(swapchain, out var swapState))
        {
            var imgs = new ulong[*pSwapchainImageCount];
            for (var i = 0; i < imgs.Length; i++)
                imgs[i] = pSwapchainImages[i];
            swapState.Images = imgs;
        }

        return res;
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
    private static int Hooked_vkQueuePresentKHR(IntPtr queue, VulkanPresentInfoKHR* pPresentInfo)
    {
        VulkanDeviceState? devState = null;
        VulkanSwapchainState? targetSwap = null;
        uint targetImageIndex = 0;

        if (pPresentInfo != null && pPresentInfo->swapchainCount > 0 && pPresentInfo->pSwapchains != null &&
            pPresentInfo->pImageIndices != null)
            for (uint i = 0; i < pPresentInfo->swapchainCount; i++)
            {
                var sc = pPresentInfo->pSwapchains[i];
                if (_swapchains.TryGetValue(sc, out var scState) && scState.IsMinecraftSwapchain)
                {
                    targetSwap = scState;
                    targetImageIndex = pPresentInfo->pImageIndices[i];
                    _devices.TryGetValue(scState.Device, out devState);
                    break;
                }
            }

        if (devState == null)
            _queueToDevice.TryGetValue(queue, out devState);

        var realPresent = devState != null && devState.RealQueuePresentKHR != null
            ? devState.RealQueuePresentKHR
            : _realVkQueuePresentKHR;
        if (realPresent == null)
            return -3;

        if (targetSwap != null && devState != null && targetSwap.CanTransferSrc &&
            targetImageIndex < (uint)targetSwap.Images.Length && targetSwap.Width >= 200 && targetSwap.Height >= 200)
        {
            var queueFamily = _queueToFamily.TryGetValue(queue, out var qf) ? qf : devState.DefaultQueueFamilyIndex;

            if (VulkanCaptureBridge.PrepareFrameCapture(
                    devState,
                    targetSwap,
                    targetImageIndex,
                    queue,
                    queueFamily,
                    pPresentInfo,
                    out var captureDoneSemaphore,
                    out var capturedSlot))
            {
                var modifiedPresent = *pPresentInfo;
                modifiedPresent.waitSemaphoreCount = 1;
                modifiedPresent.pWaitSemaphores = &captureDoneSemaphore;

                var presentResult = realPresent(queue, &modifiedPresent);
                VulkanCaptureBridge.CompleteFrameCapture(devState, capturedSlot);
                return presentResult;
            }
        }

        return realPresent(queue, pPresentInfo);
    }
}