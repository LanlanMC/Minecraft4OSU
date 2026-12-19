using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Game.Rulesets.UI;

namespace osu.Game.Rulesets.Minecraft.UI;

public class MinecraftPlayfield : Playfield
{
    public MinecraftPlayfield()
    {
        RelativeSizeAxes = Axes.Both;
    }

    [BackgroundDependencyLoader]
    private void load()
    {
        // 1. 将 Minecraft 渲染视口置于底层并充满整个区域
        AddInternal(new MinecraftDisplay());
    }
}