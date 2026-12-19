using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Minecraft4OSU.Core.Graphics;
using Minecraft4OSU.Core.Input;
using Minecraft4OSU.Core.Ipc;
using Minecraft4OSU.Core.Jni;
using Minecraft4OSU.Core.Launcher;
using osu.Framework.Allocation;
using osu.Framework.Audio;
using osu.Framework.Bindables;
using osu.Framework.Configuration;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Input;
using osu.Framework.Input.Handlers.Mouse;
using osu.Framework.Input.StateChanges;
using osu.Framework.Platform;
using osu.Framework.Screens;
using osu.Framework.Testing;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Input;
using osu.Game.Input.Handlers;
using osu.Game.Replays;
using osu.Game.Rulesets.Minecraft.Configuration;
using osu.Game.Rulesets.Minecraft.Input;
using osu.Game.Rulesets.Minecraft.Ipc;
using osu.Game.Rulesets.Minecraft.Objects;
using osu.Game.Rulesets.Minecraft.Selection;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.UI;
using osu.Game.Screens.Play;
using osuTK;

namespace osu.Game.Rulesets.Minecraft.UI;

public class DrawableMinecraftRuleset : DrawableRuleset<MinecraftHitObject>
{
    private readonly BindableDouble muteAdjustment = new();
    private OsuConfineMouseMode? _prevConfineMode;
    private bool? _prevShowFps;
    private bool? _prevUseRelativeMode;
    private Player? targetPlayer;

    public DrawableMinecraftRuleset(Ruleset ruleset, IBeatmap beatmap, IReadOnlyList<Mod>? mods = null)
        : base(ruleset, beatmap, mods)
    {
    }

    [Resolved(canBeNull: true)] private MinecraftRulesetConfigManager? config { get; set; }

    private MinecraftRulesetConfigManager? activeConfig => config ?? (MinecraftRulesetConfigManager?)Config;

    [Resolved] private IBindable<WorkingBeatmap> workingBeatmap { get; set; } = null!;

    [Resolved(canBeNull: true)] private Player? player { get; set; }

    [Resolved(canBeNull: true)] private OsuGameBase? game { get; set; }

    [Resolved(canBeNull: true)] private GameHost? host { get; set; }

    [Resolved(canBeNull: true)] private OsuConfigManager? osuConfig { get; set; }

    /// <summary>
    ///     彻底禁用 osu! 默认的 HUD（血条、计分、连击、打击误差）和 BreakOverlay，不遮挡 Minecraft 原生画面
    /// </summary>
    public override bool AllowGameplayOverlays => false;

    /// <summary>
    ///     禁用 osu! 默认光标，由 Minecraft 自行渲染光标
    /// </summary>
    public override GameplayCursorContainer? Cursor => null;

    protected override void LoadComplete()
    {
        base.LoadComplete();

        // 监听宿主窗口分辨率与句柄，动态 1:1 同步 Minecraft 渲染尺寸
        try
        {
            var mainHwnd = Process.GetCurrentProcess().MainWindowHandle;
            if (mainHwnd != IntPtr.Zero) NativeHooks.SetOsuWindow(mainHwnd);
        }
        catch
        {
        }

        if (host?.Window != null)
        {
            var clientWidth = host.Window.ClientSize.Width;
            var clientHeight = host.Window.ClientSize.Height;
            if (clientWidth > 0 && clientHeight > 0) NativeHooks.UpdateTargetResolution(clientWidth, clientHeight);

            SdlEventRouter.HostWindowScale = host.Window.Scale > 0f ? host.Window.Scale : 1f;
            host.Window.Resized += OnWindowResized;
        }

        MinecraftHostClient.Instance.FullscreenRequested += OnMinecraftFullscreenRequested;
        MinecraftHostClient.Instance.CursorVisibilityRequested += OnMinecraftCursorVisibilityRequested;
        MinecraftHostClient.Instance.CursorPositionRequested += OnMinecraftCursorPositionRequested;

        if (host != null) host.Exited += OnHostExited;

        // 隐藏 osu! 帧率叠加层并解除游玩时的鼠标窗口锁定，让鼠标可自由移出 osu! 窗口
        if (osuConfig != null)
        {
            _prevShowFps = osuConfig.Get<bool>(OsuSetting.ShowFpsDisplay);
            osuConfig.SetValue(OsuSetting.ShowFpsDisplay, false);

            _prevConfineMode = osuConfig.Get<OsuConfineMouseMode>(OsuSetting.ConfineMouseMode);
            osuConfig.SetValue(OsuSetting.ConfineMouseMode,
                MinecraftHostClient.Instance.IsMinecraftCursorVisible
                    ? OsuConfineMouseMode.Never
                    : OsuConfineMouseMode.Always);
        }

        var mouseHandler = host?.AvailableInputHandlers.OfType<MouseHandler>().FirstOrDefault();
        if (mouseHandler != null)
        {
            _prevUseRelativeMode = mouseHandler.UseRelativeMode.Value;
            if (!MinecraftHostClient.Instance.IsMinecraftCursorVisible)
                mouseHandler.UseRelativeMode.Value = true;
        }

        // 禁用 osu! 默认的暂停机制，防止窗口失去焦点时弹出 PauseOverlay，完全交由 Minecraft 内部处理
        targetPlayer = player ?? this.FindClosestParent<Player>();
        if (targetPlayer != null)
        {
            targetPlayer.Configuration.AllowPause = false;

            // 彻底移除 HUD 中的 HoldToQuit，阻止 ESC 键触发 osu! 原生退出或暂停确认
            var hud = targetPlayer.ChildrenOfType<HUDOverlay>().FirstOrDefault();
            if (hud != null && hud.HoldToQuit != null) hud.HoldToQuit.Expire();

            // 彻底隐藏并抑制 PauseOverlay
            var pauseOverlay = targetPlayer.ChildrenOfType<PauseOverlay>().FirstOrDefault();
            if (pauseOverlay != null)
            {
                pauseOverlay.Hide();
                pauseOverlay.Alpha = 0;
                pauseOverlay.State.ValueChanged += val =>
                {
                    if (val.NewValue == Visibility.Visible) pauseOverlay.Hide();
                };
            }
        }

        // 监听 osu! 窗口激活与失焦状态，将焦点切换事件透传给 Minecraft 原生窗口
        if (game != null) game.IsActive.BindValueChanged(OnGameActiveChanged, true);

        MinecraftHostClient.Instance.OnMinecraftExited += OnMinecraftExited;

        // 静音 osu! 谱面音乐，完全留给 Minecraft 原版声音引擎（不设置 Looping，避免虚拟音轨回跳触发 MasterGameplayClockContainer 速率校验失败）
        if (workingBeatmap.Value?.Track != null)
            workingBeatmap.Value.Track.AddAdjustment(AdjustableProperty.Volume, muteAdjustment);
    }

    private void OnGameActiveChanged(ValueChangedEvent<bool> e)
    {
        MinecraftHostClient.Instance.SendFocusChanged(e.NewValue);
        if (e.NewValue)
            MinecraftInputRouter.SendWindowActivated();
        else
            MinecraftInputRouter.SendWindowDeactivated();
    }

    private void OnMinecraftFullscreenRequested(bool fullscreen)
    {
        Scheduler.Add(() =>
        {
            var window = host?.Window;
            if (window == null)
                return;

            if (fullscreen)
            {
                var targetMode = window.SupportedWindowModes.Contains(WindowMode.Fullscreen)
                    ? WindowMode.Fullscreen
                    : WindowMode.Borderless;

                if (window.SupportedWindowModes.Contains(targetMode) && window.WindowMode.Value != targetMode)
                {
                    JvmHost.AppendLog(
                        $"[DrawableMinecraftRuleset] Minecraft requested fullscreen -> switching osu! host window to {targetMode}");
                    window.WindowMode.Value = targetMode;
                }
            }
            else
            {
                if (window.SupportedWindowModes.Contains(WindowMode.Windowed) &&
                    window.WindowMode.Value != WindowMode.Windowed)
                {
                    JvmHost.AppendLog(
                        "[DrawableMinecraftRuleset] Minecraft requested windowed -> switching osu! host window to Windowed");
                    window.WindowMode.Value = WindowMode.Windowed;
                }
            }
        });
    }

    private void OnMinecraftCursorVisibilityRequested(bool visible)
    {
        Scheduler.Add(() =>
        {
            if (osuConfig != null)
                osuConfig.SetValue(OsuSetting.ConfineMouseMode,
                    visible ? OsuConfineMouseMode.Never : OsuConfineMouseMode.Always);

            var mouseHandler = host?.AvailableInputHandlers.OfType<MouseHandler>().FirstOrDefault();
            if (mouseHandler != null)
            {
                if (!visible)
                    mouseHandler.UseRelativeMode.Value = true;
                else if (_prevUseRelativeMode.HasValue)
                    mouseHandler.UseRelativeMode.Value = _prevUseRelativeMode.Value;
            }
        });
    }

    private void OnMinecraftCursorPositionRequested(float x, float y)
    {
        Scheduler.Add(() =>
        {
            var targetW = NativeHooks.TargetWidth;
            var targetH = NativeHooks.TargetHeight;
            if (targetW <= 0 || targetH <= 0 || DrawWidth <= 0 || DrawHeight <= 0)
                return;

            var localX = Math.Clamp(x / targetW * DrawWidth, 0f, DrawWidth - 1);
            var localY = Math.Clamp(y / targetH * DrawHeight, 0f, DrawHeight - 1);
            var screenPos = ToScreenSpace(new Vector2(localX, localY));

            var rootInputManager = this.FindClosestParent<UserInputManager>();
            if (rootInputManager != null)
                new MousePositionAbsoluteInput { Position = screenPos }.Apply(rootInputManager.CurrentState,
                    rootInputManager);
        });
    }

    private void OnWindowResized()
    {
        if (host?.Window != null)
        {
            var clientWidth = host.Window.ClientSize.Width;
            var clientHeight = host.Window.ClientSize.Height;
            if (clientWidth > 0 && clientHeight > 0)
            {
                NativeHooks.UpdateTargetResolution(clientWidth, clientHeight);
                MinecraftHostClient.Instance.UpdateTargetResolution(clientWidth, clientHeight);
            }
        }
    }

    private void OnHostExited()
    {
        MinecraftHostClient.Instance.Shutdown(1500);
        JvmHost.TerminateOnHostExit();
    }

    private void OnMinecraftExited()
    {
        Scheduler.Add(() =>
        {
            if (targetPlayer != null && targetPlayer.IsCurrentScreen()) targetPlayer.Exit();
        });
    }

    protected override void Dispose(bool isDisposing)
    {
        MinecraftHostClient.Instance.OnMinecraftExited -= OnMinecraftExited;
        if (osuConfig != null)
        {
            if (_prevShowFps.HasValue)
                osuConfig.SetValue(OsuSetting.ShowFpsDisplay, _prevShowFps.Value);
            if (_prevConfineMode.HasValue)
                osuConfig.SetValue(OsuSetting.ConfineMouseMode, _prevConfineMode.Value);
        }

        if (_prevUseRelativeMode.HasValue)
        {
            var mouseHandler = host?.AvailableInputHandlers.OfType<MouseHandler>().FirstOrDefault();
            if (mouseHandler != null)
                mouseHandler.UseRelativeMode.Value = _prevUseRelativeMode.Value;
        }

        if (host != null) host.Exited -= OnHostExited;
        MinecraftHostClient.Instance.FullscreenRequested -= OnMinecraftFullscreenRequested;
        MinecraftHostClient.Instance.CursorVisibilityRequested -= OnMinecraftCursorVisibilityRequested;
        MinecraftHostClient.Instance.CursorPositionRequested -= OnMinecraftCursorPositionRequested;
        SdlEventRouter.ForwardRelativeMouseToMinecraft = false;

        if (host?.Window != null) host.Window.Resized -= OnWindowResized;
        if (game != null) game.IsActive.ValueChanged -= OnGameActiveChanged;
        workingBeatmap.Value?.Track?.RemoveAdjustment(AdjustableProperty.Volume, muteAdjustment);
        base.Dispose(isDisposing);
    }

    [BackgroundDependencyLoader]
    private void load()
    {
        if (host?.Window != null)
        {
            var clientWidth = host.Window.ClientSize.Width;
            var clientHeight = host.Window.ClientSize.Height;
            if (clientWidth > 0 && clientHeight > 0) NativeHooks.UpdateTargetResolution(clientWidth, clientHeight);
        }

        // 确保 Minecraft 已经在后台 JNI 中运行
        EnsureMinecraftStarted();
    }

    private void EnsureMinecraftStarted()
    {
        MinecraftInstanceDescriptor? selectedInstance = null;
        if (workingBeatmap.Value is MinecraftInstanceWorkingBeatmap mcWorking)
            selectedInstance = mcWorking.Descriptor;
        else if (MinecraftInstanceCatalog.TryGetInstance(workingBeatmap.Value?.BeatmapInfo, out var resolved))
            selectedInstance = resolved;

        var dotMcPath = selectedInstance?.DotMinecraftPath
                        ?? activeConfig?.Get<string>(MinecraftRulesetSetting.DotMinecraftPath)
                        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            ".minecraft");

        var targetVersion = selectedInstance?.InstanceName;

        if (MinecraftHostClient.Instance.IsRunning)
        {
            var runningInstance = MinecraftHostClient.Instance.CurrentInstanceName;
            if (!string.IsNullOrEmpty(targetVersion) &&
                !string.IsNullOrEmpty(runningInstance) &&
                !string.Equals(targetVersion, runningInstance, StringComparison.OrdinalIgnoreCase))
            {
                MinecraftLaunchStatus.Update($"正在切换实例: {runningInstance} -> {targetVersion}...");
            }
            else
            {
                MinecraftLaunchStatus.Update(string.IsNullOrEmpty(runningInstance)
                    ? "Minecraft 正在独立子进程中运行"
                    : $"Minecraft ({runningInstance}) 正在独立子进程中运行");
                return;
            }
        }

        if (!string.IsNullOrEmpty(targetVersion))
            activeConfig?.SetValue(MinecraftRulesetSetting.VersionId, targetVersion);

        var initW = host?.Window?.ClientSize.Width > 0 ? host.Window.ClientSize.Width : 1280;
        var initH = host?.Window?.ClientSize.Height > 0 ? host.Window.ClientSize.Height : 720;

        Task.Run(() =>
        {
            try
            {
                var configuredVersion =
                    targetVersion ?? activeConfig?.Get<string>(MinecraftRulesetSetting.VersionId) ?? "26.3";
                var maxRam = activeConfig?.Get<int>(MinecraftRulesetSetting.MaxMemoryMb) ?? 4096;
                var jvmDll = activeConfig?.Get<string>(MinecraftRulesetSetting.JvmDllPath) ?? "";

                MinecraftLaunchStatus.Update($"正在根据 PCL-CE 配置扫描版本 (路径: {dotMcPath})...");

                var actualVersion = !string.IsNullOrEmpty(targetVersion)
                    ? targetVersion
                    : MinecraftVersionScanner.ResolveBestVersion(dotMcPath, configuredVersion);
                if (string.IsNullOrEmpty(actualVersion))
                {
                    MinecraftLaunchStatus.Update($"错误: 未在 {dotMcPath}\\versions 中找到任何可用版本！请使用 PCL 下载安装 Minecraft。",
                        true);
                    PboSharedMemoryBridge.Instance.Initialize(1280, 720);
                    return;
                }

                if (string.IsNullOrEmpty(jvmDll) || !File.Exists(jvmDll)) jvmDll = JvmHost.FindDefaultJvmDll() ?? "";

                if (string.IsNullOrEmpty(jvmDll) || !File.Exists(jvmDll))
                {
                    MinecraftLaunchStatus.Update("错误: 未找到可用的 jvm.dll (请安装 64 位 JDK 17/21/25)！", true);
                    PboSharedMemoryBridge.Instance.Initialize(1280, 720);
                    return;
                }

                PboSharedMemoryBridge.Instance.ResetFrameState();

                var launchCfg = new LaunchConfigPayload(
                    dotMcPath,
                    actualVersion,
                    "Steve",
                    maxRam,
                    jvmDll,
                    initW,
                    initH);

                MinecraftHostClient.Instance.StartInstance(launchCfg);
            }
            catch (Exception ex)
            {
                MinecraftLaunchStatus.Update($"启动异常: {ex.Message}", true);
                PboSharedMemoryBridge.Instance.Initialize(1280, 720);
            }
        });
    }

    protected override Playfield CreatePlayfield()
    {
        return new MinecraftPlayfield();
    }

    protected override PassThroughInputManager CreateInputManager()
    {
        return new MinecraftInputManager(Ruleset.RulesetInfo);
    }

    public override DrawableHitObject<MinecraftHitObject> CreateDrawableRepresentation(MinecraftHitObject h)
    {
        return new DrawableMinecraftHitObject(h);
    }

    protected override ReplayInputHandler CreateReplayInputHandler(Replay replay)
    {
        return null!;
    }
}