using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Objects;

namespace osu.Game.Rulesets.Minecraft.Objects;

public class MinecraftHitObject : HitObject
{
    public override Judgement CreateJudgement()
    {
        return new IgnoreJudgement();
    }
}