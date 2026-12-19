using System.ComponentModel;

namespace osu.Game.Rulesets.Minecraft.Input;

public enum MinecraftAction
{
    [Description("Move Forward")] MoveForward,

    [Description("Move Backward")] MoveBackward,

    [Description("Move Left")] MoveLeft,

    [Description("Move Right")] MoveRight,

    [Description("Jump")] Jump,

    [Description("Sneak")] Sneak,

    [Description("Sprint")] Sprint,

    [Description("Inventory")] Inventory,

    [Description("Attack / Destroy")] Attack,

    [Description("Use Item / Place Block")]
    Use,

    [Description("Drop Item")] Drop,

    [Description("Hotbar Slot 1")] Hotbar1,

    [Description("Hotbar Slot 2")] Hotbar2,

    [Description("Hotbar Slot 3")] Hotbar3,

    [Description("Hotbar Slot 4")] Hotbar4,

    [Description("Hotbar Slot 5")] Hotbar5,

    [Description("Hotbar Slot 6")] Hotbar6,

    [Description("Hotbar Slot 7")] Hotbar7,

    [Description("Hotbar Slot 8")] Hotbar8,

    [Description("Hotbar Slot 9")] Hotbar9,

    [Description("Pause / Escape")] Pause,

    [Description("Chat")] Chat
}