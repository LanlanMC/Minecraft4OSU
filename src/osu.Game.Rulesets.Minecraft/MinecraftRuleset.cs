using System.Collections.Generic;
using osu.Framework.Graphics;
using osu.Framework.Input.Bindings;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Rulesets.Configuration;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Minecraft.Beatmaps;
using osu.Game.Rulesets.Minecraft.Configuration;
using osu.Game.Rulesets.Minecraft.Input;
using osu.Game.Rulesets.Minecraft.Patches;
using osu.Game.Rulesets.Minecraft.UI;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.UI;

namespace osu.Game.Rulesets.Minecraft;

public class MinecraftRuleset : Ruleset
{
    static MinecraftRuleset()
    {
        HarmonyBootstrap.EnsureInitialized();
    }

    public override string Description => "Minecraft";

    public override string ShortName => "minecraft";

    public override string RulesetAPIVersionSupported => CURRENT_RULESET_API_VERSION;

    public override DrawableRuleset CreateDrawableRulesetWith(IBeatmap beatmap, IReadOnlyList<Mod>? mods = null)
    {
        return new DrawableMinecraftRuleset(this, beatmap, mods);
    }

    public override IBeatmapConverter CreateBeatmapConverter(IBeatmap beatmap)
    {
        return new MinecraftBeatmapConverter(beatmap, this);
    }

    public override DifficultyCalculator CreateDifficultyCalculator(IWorkingBeatmap beatmap)
    {
        return new MinecraftDifficultyCalculator(RulesetInfo, beatmap);
    }

    public override IEnumerable<Mod> GetModsFor(ModType type)
    {
        return [];
    }

    public override IRulesetConfigManager CreateConfig(SettingsStore? settings)
    {
        return new MinecraftRulesetConfigManager(settings, RulesetInfo);
    }

    public override IEnumerable<KeyBinding> GetDefaultKeyBindings(int variant = 0)
    {
        return new[]
        {
            new KeyBinding(InputKey.W, MinecraftAction.MoveForward),
            new KeyBinding(InputKey.S, MinecraftAction.MoveBackward),
            new KeyBinding(InputKey.A, MinecraftAction.MoveLeft),
            new KeyBinding(InputKey.D, MinecraftAction.MoveRight),
            new KeyBinding(InputKey.Space, MinecraftAction.Jump),
            new KeyBinding(InputKey.Shift, MinecraftAction.Sneak),
            new KeyBinding(InputKey.Control, MinecraftAction.Sprint),
            new KeyBinding(InputKey.E, MinecraftAction.Inventory),
            new KeyBinding(InputKey.Q, MinecraftAction.Drop),
            new KeyBinding(InputKey.Number1, MinecraftAction.Hotbar1),
            new KeyBinding(InputKey.Number2, MinecraftAction.Hotbar2),
            new KeyBinding(InputKey.Number3, MinecraftAction.Hotbar3),
            new KeyBinding(InputKey.Number4, MinecraftAction.Hotbar4),
            new KeyBinding(InputKey.Number5, MinecraftAction.Hotbar5),
            new KeyBinding(InputKey.Number6, MinecraftAction.Hotbar6),
            new KeyBinding(InputKey.Number7, MinecraftAction.Hotbar7),
            new KeyBinding(InputKey.Number8, MinecraftAction.Hotbar8),
            new KeyBinding(InputKey.Number9, MinecraftAction.Hotbar9),
            new KeyBinding(InputKey.Escape, MinecraftAction.Pause),
            new KeyBinding(InputKey.T, MinecraftAction.Chat)
        };
    }

    public override Drawable CreateIcon()
    {
        return new MinecraftIcon();
    }
}