using System;
using Minecraft4OSU.Core.Graphics;
using Minecraft4OSU.Core.Input;
using Minecraft4OSU.Core.Jni;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Cursor;
using osu.Framework.Input.Bindings;
using osu.Framework.Input.Events;
using osu.Framework.Screens;
using osu.Game.Graphics.Cursor;
using osu.Game.Rulesets.Minecraft.Ipc;
using osu.Game.Rulesets.UI;
using osu.Game.Screens.Play;
using osuTK;
using osuTK.Input;

namespace osu.Game.Rulesets.Minecraft.Input;

public class MinecraftInputManager : RulesetInputManager<MinecraftAction>, IKeyBindingHandler<MinecraftAction>,
    IProvideCursor
{
    private bool _loggedFirstKey;
    private bool _loggedFirstMouse;

    public MinecraftInputManager(RulesetInfo ruleset)
        : base(ruleset, 0, SimultaneousBindingMode.Unique)
    {
    }

    public override bool RequestsFocus => true;
    public override bool AcceptsFocus => true;

    public bool OnPressed(KeyBindingPressEvent<MinecraftAction> e)
    {
        // KeyBinding 处理器备用
        return false;
    }

    public void OnReleased(KeyBindingReleaseEvent<MinecraftAction> e)
    {
    }

    CursorContainer IProvideCursor.Cursor => null!;

    public bool ProvidingUserCursor => !(MinecraftHostClient.Instance.IsRunning
        ? MinecraftHostClient.Instance.IsMinecraftCursorVisible
        : SdlEventRouter.IsMinecraftCursorVisible);

    protected override bool OnKeyDown(KeyDownEvent e)
    {
        if (e.Key == Key.F4 && e.AltPressed)
            return false;

        // 将全屏快捷键 (F11 / Alt+Enter) 交由外部 osu! 宿主窗口处理，不转发给离屏 Minecraft 窗口
        if (IsHostFullscreenShortcut(e.Key, e.AltPressed, e.ControlPressed, e.ShiftPressed))
            return false;

        if (!_loggedFirstKey)
        {
            _loggedFirstKey = true;
            JvmHost.AppendLog($"[MinecraftInputManager] First OnKeyDown received: {e.Key}");
        }

        // 如果玩家按下 Shift+Escape 或 Ctrl+Escape，退出当前谱面返回选歌/测试菜单
        if (e.Key == Key.Escape && (e.ShiftPressed || e.ControlPressed))
        {
            var player = this.FindClosestParent<Player>();
            player?.Exit();
            return true;
        }

        // 单按 ESC 键：完全由 Minecraft 自身处理（打开原版菜单/关闭聊天栏/关闭物品栏）
        // 返回 true 彻底阻止事件冒泡到 Player 和 PauseOverlay！
        if (e.Key == Key.Escape)
        {
            MinecraftInputRouter.SendKeyDown(0x1B);
            return true;
        }

        // 将所有物理按键精准映射为 Win32 虚拟键码并转发给 Minecraft
        var vk = KeyToVirtualKey(e.Key);
        if (vk != 0)
        {
            MinecraftInputRouter.SendKeyDown(vk);

            // 如果是可打印字符，同时发送 WM_CHAR / SDL_EVENT_TEXT_INPUT，确保聊天和指令输入能打字
            if (!e.ControlPressed && !e.AltPressed)
            {
                var c = KeyToChar(e.Key, e.ShiftPressed);
                if (c >= ' ') MinecraftInputRouter.SendChar(c);
            }

            return true;
        }

        return base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyUpEvent e)
    {
        if (IsHostFullscreenShortcut(e.Key, e.AltPressed, e.ControlPressed, e.ShiftPressed))
        {
            base.OnKeyUp(e);
            return;
        }

        if (e.Key == Key.Escape)
        {
            MinecraftInputRouter.SendKeyUp(0x1B);
            return;
        }

        var vk = KeyToVirtualKey(e.Key);
        if (vk != 0) MinecraftInputRouter.SendKeyUp(vk);

        base.OnKeyUp(e);
    }

    private static bool IsHostFullscreenShortcut(Key key, bool altPressed, bool controlPressed, bool shiftPressed)
    {
        if (key == Key.F11 && !altPressed && !controlPressed && !shiftPressed)
            return true;

        if ((key == Key.Enter || key == Key.KeypadEnter) && altPressed && !controlPressed && !shiftPressed)
            return true;

        return false;
    }

    protected override void Update()
    {
        base.Update();
        var cursorVisible = MinecraftHostClient.Instance.IsRunning
            ? MinecraftHostClient.Instance.IsMinecraftCursorVisible
            : SdlEventRouter.IsMinecraftCursorVisible;
        SdlEventRouter.ForwardRelativeMouseToMinecraft = !cursorVisible;
    }

    protected override bool OnMouseMove(MouseMoveEvent e)
    {
        var cursorVisible = MinecraftHostClient.Instance.IsRunning
            ? MinecraftHostClient.Instance.IsMinecraftCursorVisible
            : SdlEventRouter.IsMinecraftCursorVisible;

        if (!cursorVisible
            && (MinecraftHostClient.Instance.IsRunning || SdlEventRouter.IsInstalled)
            && SdlEventRouter.ForwardRelativeMouseToMinecraft)
            return base.OnMouseMove(e);

        var (mcX, mcY) = MapToMinecraftCoordinates(e.MousePosition);
        MinecraftInputRouter.SendMouseMove(mcX, mcY);
        return base.OnMouseMove(e);
    }

    protected override bool OnMouseDown(MouseDownEvent e)
    {
        var (mcX, mcY) = MapToMinecraftCoordinates(e.MousePosition);
        if (!_loggedFirstMouse)
        {
            _loggedFirstMouse = true;
            JvmHost.AppendLog(
                $"[MinecraftInputManager] First OnMouseDown received: btn={e.Button}, pos=({mcX},{mcY}), draw=({DrawWidth}x{DrawHeight})");
        }

        if (MapMouseButton(e.Button) is MinecraftMouseButton button)
        {
            MinecraftInputRouter.SendMouseDown(button, mcX, mcY);
            return true;
        }

        return base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseUpEvent e)
    {
        var (mcX, mcY) = MapToMinecraftCoordinates(e.MousePosition);
        if (MapMouseButton(e.Button) is MinecraftMouseButton button)
            MinecraftInputRouter.SendMouseUp(button, mcX, mcY);
        base.OnMouseUp(e);
    }

    private static MinecraftMouseButton? MapMouseButton(MouseButton button)
    {
        return button switch
        {
            MouseButton.Left => MinecraftMouseButton.Left,
            MouseButton.Middle => MinecraftMouseButton.Middle,
            MouseButton.Right => MinecraftMouseButton.Right,
            MouseButton.Button1 => MinecraftMouseButton.X1,
            MouseButton.Button2 => MinecraftMouseButton.X2,
            _ => null
        };
    }

    protected override bool OnScroll(ScrollEvent e)
    {
        var (mcX, mcY) = MapToMinecraftCoordinates(e.MousePosition);
        var delta = (int)(e.ScrollDelta.Y * 120);
        MinecraftInputRouter.SendMouseWheel(delta, mcX, mcY);
        return true;
    }

    private (int X, int Y) MapToMinecraftCoordinates(Vector2 pos)
    {
        var drawW = DrawWidth;
        var drawH = DrawHeight;

        var targetW = NativeHooks.TargetWidth;
        var targetH = NativeHooks.TargetHeight;

        if (drawW <= 0 || drawH <= 0 || targetW <= 0 || targetH <= 0) return (targetW / 2, targetH / 2);

        var x = Math.Clamp((int)(pos.X / drawW * targetW), 0, targetW - 1);
        var y = Math.Clamp((int)(pos.Y / drawH * targetH), 0, targetH - 1);
        return (x, y);
    }

    public static int KeyToVirtualKey(Key key)
    {
        // 字母键 A-Z
        if (key >= Key.A && key <= Key.Z)
            return 0x41 + (key - Key.A);

        // 主键盘数字键 0-9
        if (key >= Key.Number0 && key <= Key.Number9)
            return 0x30 + (key - Key.Number0);

        // 小键盘数字键 0-9
        if (key >= Key.Keypad0 && key <= Key.Keypad9)
            return 0x60 + (key - Key.Keypad0);

        // 功能键 F1-F12
        if (key >= Key.F1 && key <= Key.F12)
            return 0x70 + (key - Key.F1);

        return key switch
        {
            Key.Space => 0x20,
            Key.Escape => 0x1B,
            Key.Enter => 0x0D,
            Key.KeypadEnter => 0x0D,
            Key.Tab => 0x09,
            Key.BackSpace => 0x08,
            Key.ShiftLeft => 0xA0,
            Key.ShiftRight => 0xA1,
            Key.ControlLeft => 0xA2,
            Key.ControlRight => 0xA3,
            Key.AltLeft => 0xA4,
            Key.AltRight => 0xA5,
            Key.CapsLock => 0x14,
            Key.Delete => 0x2E,
            Key.Insert => 0x2D,
            Key.Home => 0x24,
            Key.End => 0x23,
            Key.PageUp => 0x21,
            Key.PageDown => 0x22,
            Key.Up => 0x26,
            Key.Down => 0x28,
            Key.Left => 0x25,
            Key.Right => 0x27,
            Key.Slash => 0xBF,
            Key.BackSlash => 0xDC,
            Key.Minus => 0xBD,
            Key.Plus => 0xBB,
            Key.BracketLeft => 0xDB,
            Key.BracketRight => 0xDD,
            Key.Semicolon => 0xBA,
            Key.Quote => 0xDE,
            Key.Comma => 0xBC,
            Key.Period => 0xBE,
            Key.Tilde => 0xC0,
            _ => 0
        };
    }

    public static char KeyToChar(Key key, bool shift)
    {
        if (key >= Key.A && key <= Key.Z)
        {
            var c = (char)('a' + (key - Key.A));
            return shift ? char.ToUpperInvariant(c) : c;
        }

        if (key >= Key.Number0 && key <= Key.Number9)
        {
            if (!shift) return (char)('0' + (key - Key.Number0));
            return (key - Key.Number0) switch
            {
                1 => '!', 2 => '@', 3 => '#', 4 => '$', 5 => '%',
                6 => '^', 7 => '&', 8 => '*', 9 => '(', 0 => ')',
                _ => '\0'
            };
        }

        if (key >= Key.Keypad0 && key <= Key.Keypad9)
            return (char)('0' + (key - Key.Keypad0));

        return key switch
        {
            Key.Space => ' ',
            Key.Slash => shift ? '?' : '/',
            Key.BackSlash => shift ? '|' : '\\',
            Key.Minus => shift ? '_' : '-',
            Key.Plus => shift ? '+' : '=',
            Key.BracketLeft => shift ? '{' : '[',
            Key.BracketRight => shift ? '}' : ']',
            Key.Semicolon => shift ? ':' : ';',
            Key.Quote => shift ? '"' : '\'',
            Key.Comma => shift ? '<' : ',',
            Key.Period => shift ? '>' : '.',
            Key.Tilde => shift ? '~' : '`',
            _ => '\0'
        };
    }
}