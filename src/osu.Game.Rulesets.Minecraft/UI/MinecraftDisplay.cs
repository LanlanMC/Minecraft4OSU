using System;
using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;
using Minecraft4OSU.Core.Graphics;
using Minecraft4OSU.Core.Ipc;
using Minecraft4OSU.Core.Jni;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Platform;
using osu.Game.Rulesets.Minecraft.Ipc;
using osuTK;
using osuTK.Graphics;
using Veldrid;
using Texture = osu.Framework.Graphics.Textures.Texture;

namespace osu.Game.Rulesets.Minecraft.UI;

public unsafe partial class MinecraftDisplay : CompositeDrawable
{
    private const int SHARED_TEXTURE_COUNT = 3;
    private readonly IntPtr[] _remoteDxgiMutexes = new IntPtr[SHARED_TEXTURE_COUNT];
    private readonly IntPtr[] _remoteDxgiTextures = new IntPtr[SHARED_TEXTURE_COUNT];
    private readonly Texture?[] _sharedTextures = new Texture?[SHARED_TEXTURE_COUNT];

    private readonly object _surfaceLock = new();
    private int _activeDxgiGen = -1;
    private int _activePboGen = -1;
    private MethodInfo? _createSamplerMethod;
    private int _currentHeight = 720;

    private int _currentWidth = 1280;
    private IntPtr _d3d11ImmediateContext;
    private BackendInfoD3D11? _d3d11Info;
    private MethodInfo? _getResourceListMethod;
    private GraphicsDevice? _graphicsDevice;
    private volatile bool _hasNewFrame;
    private IntPtr _localDxgiTexture;
    private PropertyInfo? _nativeTextureProp;
    private SurfaceReadyPayload? _pendingSurface;
    private bool _remoteDxgiBottomUp = true;
    private bool _remoteDxgiIsBgra;
    private SharedDxgiStateChannel? _remoteDxgiState;
    private SharedPboChannel? _remotePboConsumer;
    private FieldInfo? _resourceTextureField;
    private PropertyInfo? _resourcesProp;
    private int _sharedHeight;
    private bool _sharedRegistered;
    private int _sharedWidth;

    private Sprite _sprite = null!;
    private Texture? _texture;
    private PropertyInfo? _textureIdProp;

    public MinecraftDisplay()
    {
        RelativeSizeAxes = Axes.Both;
    }

    [Resolved] private IRenderer renderer { get; set; } = null!;

    [Resolved] private GameHost host { get; set; } = null!;

    [BackgroundDependencyLoader]
    private void load()
    {
        InternalChildren = new Drawable[]
        {
            new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = Color4.Black
            },
            _sprite = new Sprite
            {
                RelativeSizeAxes = Axes.Both,
                FillMode = FillMode.Stretch,
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Blending = BlendingParameters.None,
                Alpha = 0
            },
            new OsuContextProbeDrawable
            {
                RelativeSizeAxes = Axes.Both,
                AlwaysPresent = true,
                Alpha = 0.001f
            }
        };

        RecreateTexture(_currentWidth, _currentHeight);
        CaptureOsuGraphicsBackendContext();

        // 监听新帧通知（本地兜底状态 & 跨进程 SurfaceReady）
        PboSharedMemoryBridge.Instance.FrameArrived += OnFrameArrived;
        MinecraftHostClient.Instance.SurfaceReady += OnRemoteSurfaceReady;
        if (MinecraftHostClient.Instance.LatestSurface is SurfaceReadyPayload existing)
            OnRemoteSurfaceReady(existing);
    }

    private void OnRemoteSurfaceReady(SurfaceReadyPayload surface)
    {
        lock (_surfaceLock)
        {
            _pendingSurface = surface;
        }
    }

    private void CaptureOsuGraphicsBackendContext()
    {
        try
        {
            // Veldrid Direct3D 11 后端（Windows 默认）：提取 ID3D11Device 走跨进程 DXGI 共享纹理
            var deviceProp = renderer.GetType().GetProperty("Device", BindingFlags.Instance | BindingFlags.Public);
            if (deviceProp?.GetValue(renderer) is GraphicsDevice graphicsDevice)
                if (graphicsDevice.BackendType == GraphicsBackend.Direct3D11 &&
                    graphicsDevice.GetD3D11Info(out var d3d11Info))
                {
                    _graphicsDevice = graphicsDevice;
                    _d3d11Info = d3d11Info;
                    EnableD3D11Multithread(d3d11Info.Device);
                    _d3d11ImmediateContext = CrossProcessDxgiNative.GetImmediateContext(d3d11Info.Device);
                }
        }
        catch
        {
        }
    }

    private void OnFrameArrived(MinecraftFrameEventArgs e)
    {
        _hasNewFrame = true;
    }

    protected override void Update()
    {
        base.Update();

        ProcessPendingRemoteSurface();

        if (_remoteDxgiState != null && _sharedTextures[0] != null && _localDxgiTexture != IntPtr.Zero &&
            _d3d11ImmediateContext != IntPtr.Zero)
        {
            var readyIdx = _remoteDxgiState.TryAcquireReadySlot();
            if (readyIdx >= 0 && readyIdx < SHARED_TEXTURE_COUNT && _remoteDxgiTextures[readyIdx] != IntPtr.Zero)
            {
                var mutex = _remoteDxgiMutexes[readyIdx];
                if (mutex == IntPtr.Zero || CrossProcessDxgiNative.AcquireKeyedMutex(mutex, 1, 2))
                {
                    CrossProcessDxgiNative.CopyResource(_d3d11ImmediateContext, _localDxgiTexture,
                        _remoteDxgiTextures[readyIdx]);
                    if (mutex != IntPtr.Zero)
                        CrossProcessDxgiNative.ReleaseKeyedMutex(mutex, 0);

                    _sprite.Texture = _sharedTextures[0];
                    _sprite.Scale = _remoteDxgiBottomUp ? new Vector2(1, -1) : Vector2.One;
                    _sprite.Alpha = 1;
                }
            }

            return;
        }

        if (_remotePboConsumer != null)
        {
            var pRemoteFrame = _remotePboConsumer.TryAcquireLatestFrame(out var rW, out var rH, out var rBottomUp);
            if (pRemoteFrame != IntPtr.Zero && rW > 0 && rH > 0)
            {
                if (_texture == null || _currentWidth != rW || _currentHeight != rH)
                    RecreateTexture(rW, rH);

                if (_texture != null)
                {
                    var upload = new MinecraftTextureUpload(pRemoteFrame, rW, rH);
                    _texture.SetData(upload);
                    _sprite.Texture = _texture;
                    _sprite.Scale = rBottomUp ? new Vector2(1, -1) : Vector2.One;
                    _sprite.Alpha = 1;
                }
            }

            return;
        }

        if (_hasNewFrame)
        {
            _hasNewFrame = false;
            var pFrame = PboSharedMemoryBridge.Instance.AcquireLatestFrame(out var width, out var height,
                out var isBottomUp, out var generation);

            if (pFrame != IntPtr.Zero && width > 0 && height > 0)
            {
                if (_texture == null || _currentWidth != width || _currentHeight != height)
                    RecreateTexture(width, height);

                if (_texture != null)
                {
                    var upload = new MinecraftTextureUpload(pFrame, width, height, generation);
                    _texture.SetData(upload);
                    _sprite.Scale = isBottomUp ? new Vector2(1, -1) : Vector2.One;
                    _sprite.Alpha = 1;
                }
                else
                {
                    generation?.Release();
                }
            }
            else
            {
                generation?.Release();
            }
        }
    }

    private void UpdateD3D11InteropPath()
    {
        var reqW = WglDxInteropBridge.RequestedWidth;
        var reqH = WglDxInteropBridge.RequestedHeight;
        if (reqW <= 0 || reqH <= 0)
            return;

        if (_sharedWidth != reqW || _sharedHeight != reqH || _sharedTextures[0] == null)
        {
            RecreateSharedTextures(reqW, reqH, true, true);
            return;
        }

        if (!_sharedRegistered && _d3d11Info != null)
        {
            var ptrs = new IntPtr[SHARED_TEXTURE_COUNT];
            for (var i = 0; i < SHARED_TEXTURE_COUNT; i++)
            {
                ptrs[i] = TryGetD3D11TexturePointer(_sharedTextures[i], _d3d11Info);
                if (ptrs[i] == IntPtr.Zero)
                    return; // Wait for Draw thread to allocate Veldrid D3D11Texture2D
            }

            WglDxInteropBridge.RegisterD3D11Textures(ptrs, _sharedWidth, _sharedHeight);
            _sharedRegistered = true;
        }

        if (!WglDxInteropBridge.IsActive)
            return;

        var readyIdx = WglDxInteropBridge.AcquireReadyTextureIndex();
        if (readyIdx >= 0 && readyIdx < SHARED_TEXTURE_COUNT && _sharedTextures[readyIdx] != null)
        {
            _sprite.Texture = _sharedTextures[readyIdx];
            _sprite.Scale = new Vector2(1, -1);
            _sprite.Alpha = 1;
        }
    }

    private void UpdateOpenGlSharedTexturePath()
    {
        var reqW = OpenGlContextSharing.RequestedWidth;
        var reqH = OpenGlContextSharing.RequestedHeight;
        if (reqW <= 0 || reqH <= 0)
            return;

        if (_sharedWidth != reqW || _sharedHeight != reqH || _sharedTextures[0] == null)
        {
            RecreateSharedTextures(reqW, reqH, true, false);
            return;
        }

        if (!_sharedRegistered)
        {
            var ids = new int[SHARED_TEXTURE_COUNT];
            for (var i = 0; i < SHARED_TEXTURE_COUNT; i++)
            {
                ids[i] = TryGetOpenGlTextureId(_sharedTextures[i]);
                if (ids[i] <= 0)
                    return;
            }

            OpenGlContextSharing.RegisterSharedTextures(ids, _sharedWidth, _sharedHeight);
            _sharedRegistered = true;
        }

        var readyIdx = OpenGlContextSharing.AcquireReadyTextureIndex();
        if (readyIdx >= 0 && readyIdx < SHARED_TEXTURE_COUNT && _sharedTextures[readyIdx] != null)
        {
            _sprite.Texture = _sharedTextures[readyIdx];
            _sprite.Scale = new Vector2(1, -1);
            _sprite.Alpha = 1;
        }
    }

    private void RecreateSharedTextures(int width, int height, bool manualMipmaps, bool isD3D11)
    {
        var oldTextures = new Texture?[SHARED_TEXTURE_COUNT];
        for (var i = 0; i < SHARED_TEXTURE_COUNT; i++)
        {
            oldTextures[i] = _sharedTextures[i];
            _sharedTextures[i] = null;
        }

        // Revert sprite to fallback texture before retiring old shared textures
        _sprite.Texture = _texture;

        if (isD3D11)
        {
            WglDxInteropBridge.RetireCurrentTextures(() => Schedule(() =>
            {
                for (var i = 0; i < oldTextures.Length; i++)
                    oldTextures[i]?.Dispose();
            }));
        }
        else
        {
            OpenGlContextSharing.ClearSharedTextures();
            for (var i = 0; i < oldTextures.Length; i++)
                oldTextures[i]?.Dispose();
        }

        _sharedRegistered = false;
        _sharedWidth = width;
        _sharedHeight = height;

        for (var i = 0; i < SHARED_TEXTURE_COUNT; i++)
        {
            var tex = renderer.CreateTexture(width, height, manualMipmaps,
                initialisationColour: isD3D11 ? null : Color4.Transparent);
            if (isD3D11)
                InitializeSingleMipD3D11Texture(tex, width, height);
            else
                tex.SetData(new MinecraftTextureUpload(IntPtr.Zero, 0, 0));

            _sharedTextures[i] = tex;
        }
    }

    private void ProcessPendingRemoteSurface()
    {
        SurfaceReadyPayload? pending;
        lock (_surfaceLock)
        {
            pending = _pendingSurface;
            _pendingSurface = null;
        }

        if (pending is not SurfaceReadyPayload surface)
            return;

        if (surface.Mode == SurfaceBridgeMode.DxgiSharedTexture)
        {
            if (_d3d11Info == null)
            {
                MinecraftHostClient.Instance.RequestPboFallback();
                return;
            }

            if (_activeDxgiGen == surface.Generation &&
                _remoteDxgiBottomUp == surface.IsBottomUp &&
                _remoteDxgiIsBgra == surface.IsBgra)
                return;

            ReleaseRemoteDxgiResources();

            var sessionId = MinecraftHostClient.Instance.CurrentSessionId;
            if (string.IsNullOrEmpty(sessionId))
                return;

            string[] names = { surface.Name0, surface.Name1, surface.Name2 };
            var allOk = true;
            for (var i = 0; i < SHARED_TEXTURE_COUNT; i++)
                if (!CrossProcessDxgiNative.OpenSharedTextureByName(_d3d11Info.Device, names[i],
                        out _remoteDxgiTextures[i], out _remoteDxgiMutexes[i]))
                {
                    allOk = false;
                    break;
                }

            var dxgiFormat = surface.IsBgra ? 87u : 28u;
            if (!allOk || !CrossProcessDxgiNative.CreateLocalTexture(_d3d11Info.Device, surface.Width, surface.Height,
                    out _localDxgiTexture, dxgiFormat))
            {
                ReleaseRemoteDxgiResources();
                MinecraftHostClient.Instance.RequestPboFallback();
                return;
            }

            _remoteDxgiState = SharedDxgiStateChannel.OpenConsumer(sessionId, surface.Generation);
            _activeDxgiGen = surface.Generation;
            _remoteDxgiBottomUp = surface.IsBottomUp;
            _remoteDxgiIsBgra = surface.IsBgra;
            _sharedWidth = surface.Width;
            _sharedHeight = surface.Height;

            var tex = renderer.CreateTexture(surface.Width, surface.Height, true, initialisationColour: null);
            InitializeSingleMipD3D11Texture(tex, surface.Width, surface.Height, _localDxgiTexture, surface.IsBgra);
            _sharedTextures[0] = tex;
        }
        else if (surface.Mode == SurfaceBridgeMode.PboSharedMemory)
        {
            ReleaseRemoteDxgiResources();
            _activeDxgiGen = -1;

            if (_activePboGen == surface.Generation)
                return;

            _remotePboConsumer?.Dispose();
            _remotePboConsumer = SharedPboChannel.OpenConsumer(surface.Name0, surface.Width, surface.Height);
            _activePboGen = surface.Generation;
        }
    }

    private void ReleaseRemoteDxgiResources()
    {
        _remoteDxgiState?.Dispose();
        _remoteDxgiState = null;
        _sprite.Texture = _texture;

        for (var i = 0; i < SHARED_TEXTURE_COUNT; i++)
        {
            _sharedTextures[i]?.Dispose();
            _sharedTextures[i] = null;

            if (_remoteDxgiMutexes[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_remoteDxgiMutexes[i]);
                _remoteDxgiMutexes[i] = IntPtr.Zero;
            }

            if (_remoteDxgiTextures[i] != IntPtr.Zero)
            {
                CrossProcessDxgiNative.ReleaseCom(_remoteDxgiTextures[i]);
                _remoteDxgiTextures[i] = IntPtr.Zero;
            }
        }

        if (_localDxgiTexture != IntPtr.Zero)
        {
            CrossProcessDxgiNative.ReleaseCom(_localDxgiTexture);
            _localDxgiTexture = IntPtr.Zero;
        }
    }

    private void InitializeSingleMipD3D11Texture(Texture texture, int width, int height,
        IntPtr existingD3d11TexPtr = default, bool isBgra = false)
    {
        if (_graphicsDevice == null || _d3d11Info == null)
            return;

        try
        {
            _nativeTextureProp ??= typeof(Texture).GetProperty("NativeTexture",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var native = _nativeTextureProp?.GetValue(texture);
            if (native == null)
                return;

            var dxgiFormat = isBgra ? 87u : 28u;
            // Veldrid's ResourceFactory.CreateTexture(TextureDescription) creates DXGI_FORMAT_R8G8B8A8_TYPELESS,
            // which WGL_NV_DX_interop2 rejects with GL_INVALID_OPERATION (0x502). Create concrete UNORM instead.
            var pTex = existingD3d11TexPtr != IntPtr.Zero
                ? existingD3d11TexPtr
                : CreateUnormD3D11Texture2D(_d3d11Info.Device, width, height, dxgiFormat);
            if (pTex == IntPtr.Zero)
                throw new InvalidOperationException("ID3D11Device::CreateTexture2D failed.");

            var desc = TextureDescription.Texture2D(
                (uint)width,
                (uint)height,
                1,
                1,
                isBgra ? PixelFormat.B8G8R8A8UNorm : PixelFormat.R8G8B8A8UNorm,
                TextureUsage.Sampled | TextureUsage.RenderTarget);

            var veldridTex = _graphicsDevice.ResourceFactory.CreateTexture((ulong)pTex, ref desc);

            _createSamplerMethod ??=
                native.GetType().GetMethod("createSampler", BindingFlags.Instance | BindingFlags.NonPublic);
            var sampler = _createSamplerMethod?.Invoke(native, null);

            var resType = native.GetType().Assembly
                .GetType("osu.Framework.Graphics.Veldrid.Textures.VeldridTextureResources");
            if (resType == null)
                return;

            var res = Activator.CreateInstance(resType,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new[] { renderer, veldridTex, sampler }, null);
            _resourcesProp ??=
                native.GetType().GetProperty("resources", BindingFlags.Instance | BindingFlags.NonPublic);
            _resourcesProp?.SetValue(native, res);
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[MinecraftDisplay] InitializeSingleMipD3D11Texture failed: {ex.Message}");
            texture.SetData(new MinecraftTextureUpload(IntPtr.Zero, 0, 0));
        }
    }

    private static IntPtr CreateUnormD3D11Texture2D(IntPtr d3d11Device, int width, int height, uint dxgiFormat = 28)
    {
        if (d3d11Device == IntPtr.Zero || width <= 0 || height <= 0)
            return IntPtr.Zero;

        var vtbl = *(void***)d3d11Device;
        var createTex2D = (delegate* unmanaged[Stdcall]<IntPtr, D3D11_TEXTURE2D_DESC*, IntPtr, IntPtr*, int>)vtbl[5];

        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = dxgiFormat,
            SampleCount = 1,
            SampleQuality = 0,
            Usage = 0, // D3D11_USAGE_DEFAULT
            BindFlags = 0x8 | 0x20, // D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET
            CPUAccessFlags = 0,
            MiscFlags = 0
        };

        var pTex = IntPtr.Zero;
        var hr = createTex2D(d3d11Device, &desc, IntPtr.Zero, &pTex);
        return hr >= 0 ? pTex : IntPtr.Zero;
    }

    private static void EnableD3D11Multithread(IntPtr d3d11Device)
    {
        if (d3d11Device == IntPtr.Zero)
            return;

        try
        {
            var iid = new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"); // IID_ID3D10Multithread
            var devVtbl = *(void***)d3d11Device;
            var qi = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)devVtbl[0];
            var pMt = IntPtr.Zero;
            if (qi(d3d11Device, &iid, &pMt) >= 0 && pMt != IntPtr.Zero)
            {
                var mtVtbl = *(void***)pMt;
                var setMtProtected =
                    (delegate* unmanaged[Stdcall]<IntPtr, int, int>)mtVtbl[5]; // SetMultithreadProtected
                var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)mtVtbl[2];
                var prev = setMtProtected(pMt, 1);
                release(pMt);
                JvmHost.AppendLog($"[WglDxInterop] Enabled ID3D10Multithread protection on D3D11Device (prev={prev}).");
            }
        }
        catch (Exception ex)
        {
            JvmHost.AppendLog($"[WglDxInterop] EnableD3D11Multithread failed: {ex.Message}");
        }
    }

    private IntPtr TryGetD3D11TexturePointer(Texture? texture, BackendInfoD3D11 d3d11Info)
    {
        if (texture == null)
            return IntPtr.Zero;

        try
        {
            _nativeTextureProp ??= typeof(Texture).GetProperty("NativeTexture",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var native = _nativeTextureProp?.GetValue(texture);
            if (native == null)
                return IntPtr.Zero;

            _getResourceListMethod ??=
                native.GetType().GetMethod("GetResourceList", BindingFlags.Instance | BindingFlags.Public);
            if (_getResourceListMethod?.Invoke(native, null) is IList list && list.Count > 0)
            {
                var res = list[0];
                if (res != null)
                {
                    _resourceTextureField ??=
                        res.GetType().GetField("Texture", BindingFlags.Instance | BindingFlags.Public);
                    if (_resourceTextureField?.GetValue(res) is Veldrid.Texture veldridTex)
                        return d3d11Info.GetTexturePointer(veldridTex);
                }
            }
        }
        catch
        {
        }

        return IntPtr.Zero;
    }

    private int TryGetOpenGlTextureId(Texture? texture)
    {
        if (texture == null)
            return 0;

        try
        {
            _nativeTextureProp ??= typeof(Texture).GetProperty("NativeTexture",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            var native = _nativeTextureProp?.GetValue(texture);
            if (native == null)
                return 0;

            _textureIdProp ??= native.GetType().GetProperty("TextureId", BindingFlags.Instance | BindingFlags.Public);
            if (_textureIdProp?.GetValue(native) is int id)
                return id;
        }
        catch
        {
        }

        return 0;
    }

    private void RecreateTexture(int width, int height)
    {
        _currentWidth = width;
        _currentHeight = height;

        _texture?.Dispose();
        _texture = renderer.CreateTexture(width, height, initialisationColour: Color4.Transparent);
        _texture.BypassTextureUploadQueueing = true;
        _sprite.Texture = _texture;
    }

    protected override void Dispose(bool isDisposing)
    {
        PboSharedMemoryBridge.Instance.FrameArrived -= OnFrameArrived;
        MinecraftHostClient.Instance.SurfaceReady -= OnRemoteSurfaceReady;
        _remotePboConsumer?.Dispose();
        _remotePboConsumer = null;
        ReleaseRemoteDxgiResources();

        if (_d3d11ImmediateContext != IntPtr.Zero)
        {
            CrossProcessDxgiNative.ReleaseCom(_d3d11ImmediateContext);
            _d3d11ImmediateContext = IntPtr.Zero;
        }

        _texture?.Dispose();
        base.Dispose(isDisposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3D11_TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize, Format;
        public uint SampleCount, SampleQuality;
        public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }

    private sealed class OsuContextProbeDrawable : Drawable
    {
        protected override DrawNode CreateDrawNode()
        {
            return new ProbeDrawNode(this);
        }

        private sealed class ProbeDrawNode : DrawNode
        {
            public ProbeDrawNode(IDrawable source)
                : base(source)
            {
            }

            protected override void Draw(IRenderer renderer)
            {
                base.Draw(renderer);

                if (!OpenGlContextSharing.HasOsuContext && !WglDxInteropBridge.HasD3D11Device)
                {
                    var ctx = OpenGlContextSharing.wglGetCurrentContext();
                    if (ctx != IntPtr.Zero)
                        OpenGlContextSharing.SetOsuContext(ctx);
                }
            }
        }
    }
}