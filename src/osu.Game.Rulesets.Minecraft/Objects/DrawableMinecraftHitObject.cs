using osu.Game.Rulesets.Objects.Drawables;
using osu.Game.Rulesets.Scoring;

namespace osu.Game.Rulesets.Minecraft.Objects;

public class DrawableMinecraftHitObject : DrawableHitObject<MinecraftHitObject>
{
    public DrawableMinecraftHitObject(MinecraftHitObject hitObject)
        : base(hitObject)
    {
        Alpha = 0; // 完全透明隐形
    }

    // 彻底静音，绝不发出任何 osu! 打击音效
    public override void PlaySamples()
    {
    }

    protected override void CheckForResult(bool userTriggered, double timeOffset)
    {
        // 纯净沙盒模式：忽略判定，不触发连击/通关结算，保证玩家一直沉浸在 Minecraft 中
        if (timeOffset >= 0 && !Judged) ApplyResult(HitResult.IgnoreHit);
    }
}