using System;
using HarmonyLib;
using Minecraft4OSU.Core.Graphics;
using Minecraft4OSU.Core.Input;
using Minecraft4OSU.Core.Jni;
using osu.Framework.Input.Handlers.Mouse;
using osu.Game.Rulesets.Minecraft.Ipc;
using osuTK;

namespace osu.Game.Rulesets.Minecraft.Patches;

public static class RelativeMouseHarmonyPatch
{
    private static readonly object _installLock = new();
    private static bool _installed;
    private static bool _loggedFirstRelative;

    public static void Install()
    {
        lock (_installLock)
        {
            if (_installed)
                return;

            try
            {
                var target = AccessTools.Method(typeof(MouseHandler), "HandleMouseMoveRelative",
                    new[] { typeof(Vector2) });
                if (target == null)
                {
                    JvmHost.AppendLog(
                        "[RelativeMouseHarmonyPatch] Could not find MouseHandler.HandleMouseMoveRelative.");
                    return;
                }

                var harmony = new Harmony("osu.Game.Rulesets.Minecraft.RelativeMouse");
                var postfix = new HarmonyMethod(typeof(RelativeMouseHarmonyPatch),
                    nameof(HandleMouseMoveRelativePostfix));
                harmony.Patch(target, postfix: postfix);
                _installed = true;
            }
            catch (Exception ex)
            {
                JvmHost.AppendLog($"[RelativeMouseHarmonyPatch] Failed to patch MouseHandler: {ex}");
            }
        }
    }

    private static void HandleMouseMoveRelativePostfix(Vector2 delta)
    {
        var canForward = MinecraftHostClient.Instance.IsRunning
            ? !MinecraftHostClient.Instance.IsMinecraftCursorVisible
            : SdlEventRouter.IsInstalled && !SdlEventRouter.IsMinecraftCursorVisible;
        if (!canForward || !SdlEventRouter.ForwardRelativeMouseToMinecraft)
            return;

        var scale = SdlEventRouter.HostWindowScale;
        if (scale <= 0f)
            scale = 1f;

        var dx = delta.X / scale;
        var dy = delta.Y / scale;
        if (dx == 0f && dy == 0f)
            return;

        if (!_loggedFirstRelative)
        {
            _loggedFirstRelative = true;
            JvmHost.AppendLog(
                $"[RelativeMouseHarmonyPatch] Forwarded first osu! relative mouse move: dx={dx:F2}, dy={dy:F2}, scale={scale:F2}");
        }

        MinecraftInputRouter.SendRelativeMouseMove(dx, dy);
    }
}