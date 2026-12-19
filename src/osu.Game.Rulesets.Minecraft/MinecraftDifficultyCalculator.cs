using System;
using System.Collections.Generic;
using System.Linq;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Difficulty.Preprocessing;
using osu.Game.Rulesets.Difficulty.Skills;
using osu.Game.Rulesets.Mods;

namespace osu.Game.Rulesets.Minecraft;

public class MinecraftDifficultyCalculator : DifficultyCalculator
{
    public MinecraftDifficultyCalculator(IRulesetInfo ruleset, IWorkingBeatmap beatmap)
        : base(ruleset, beatmap)
    {
    }

    protected override DifficultyAttributes CreateDifficultyAttributes(IBeatmap beatmap, Mod[] mods, Skill[] skills)
    {
        return new DifficultyAttributes(mods, 0);
    }

    protected override IEnumerable<DifficultyHitObject> CreateDifficultyHitObjects(IBeatmap beatmap, Mod[] mods)
    {
        return Enumerable.Empty<DifficultyHitObject>();
    }

    protected override Skill[] CreateSkills(IBeatmap beatmap, Mod[] mods)
    {
        return Array.Empty<Skill>();
    }
}