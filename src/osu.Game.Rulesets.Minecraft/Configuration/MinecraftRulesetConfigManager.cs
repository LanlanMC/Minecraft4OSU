using System;
using System.IO;
using Minecraft4OSU.Core.Jni;
using osu.Game.Configuration;
using osu.Game.Rulesets.Configuration;

namespace osu.Game.Rulesets.Minecraft.Configuration;

public class MinecraftRulesetConfigManager : RulesetConfigManager<MinecraftRulesetSetting>
{
    public MinecraftRulesetConfigManager(SettingsStore? settings, RulesetInfo? ruleset, int? variant = null)
        : base(settings, ruleset, variant)
    {
        GetBindable<string>(MinecraftRulesetSetting.DotMinecraftPath)
            .BindValueChanged(e =>
            {
                if (!string.IsNullOrWhiteSpace(e.NewValue))
                    CurrentDotMinecraftPath = e.NewValue;
            }, true);
    }

    public static string CurrentDotMinecraftPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        ".minecraft");

    protected override void InitialiseDefaults()
    {
        base.InitialiseDefaults();

        var defaultMcPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ".minecraft");

        SetDefault(MinecraftRulesetSetting.DotMinecraftPath, defaultMcPath);
        SetDefault(MinecraftRulesetSetting.VersionId, "26.3");
        SetDefault(MinecraftRulesetSetting.JvmDllPath, JvmHost.FindDefaultJvmDll() ?? "");
        SetDefault(MinecraftRulesetSetting.MaxMemoryMb, 4096);
        SetDefault(MinecraftRulesetSetting.ResolutionWidth, 1280);
        SetDefault(MinecraftRulesetSetting.ResolutionHeight, 720);
    }
}

public enum MinecraftRulesetSetting
{
    DotMinecraftPath,
    VersionId,
    JvmDllPath,
    MaxMemoryMb,
    ResolutionWidth,
    ResolutionHeight
}