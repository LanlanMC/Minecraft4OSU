using System.Collections.Generic;
using System.Threading;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Minecraft.Objects;
using osu.Game.Rulesets.Objects;

namespace osu.Game.Rulesets.Minecraft.Beatmaps;

public class MinecraftBeatmapConverter : BeatmapConverter<MinecraftHitObject>
{
    public MinecraftBeatmapConverter(IBeatmap beatmap, Ruleset ruleset)
        : base(beatmap, ruleset)
    {
    }

    public override bool CanConvert()
    {
        return true;
    }

    protected override IEnumerable<MinecraftHitObject> ConvertHitObject(
        HitObject original,
        IBeatmap beatmap,
        CancellationToken cancellationToken)
    {
        // 纯净沙盒模式：仅生成一个长时间占位的虚拟沙盒对象，不生成密集音符
        yield return new MinecraftHitObject
        {
            StartTime = original.StartTime
        };
    }

    protected override Beatmap<MinecraftHitObject> ConvertBeatmap(IBeatmap original,
        CancellationToken cancellationToken)
    {
        var beatmap = CreateBeatmap();
        beatmap.BeatmapInfo = original.BeatmapInfo;
        beatmap.ControlPointInfo = original.ControlPointInfo;

        // 仅添加单个沙盒生命周期对象，持续至极远未来（避免几分钟后歌曲播完自动退出）
        beatmap.HitObjects.Add(new MinecraftHitObject
        {
            StartTime = 0
        });
        beatmap.HitObjects.Add(new MinecraftHitObject
        {
            StartTime = 36000000 // 10小时后
        });

        return beatmap;
    }
}