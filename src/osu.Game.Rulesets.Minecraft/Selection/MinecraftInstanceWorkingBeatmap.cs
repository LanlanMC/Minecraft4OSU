using System.IO;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osu.Game.Beatmaps;
using osu.Game.Rulesets.Minecraft.Objects;
using osu.Game.Skinning;

namespace osu.Game.Rulesets.Minecraft.Selection;

public class MinecraftInstanceWorkingBeatmap : WorkingBeatmap
{
    private readonly IRenderer _renderer;
    private readonly object _textureLock = new();
    private bool _backgroundAttempted;
    private Texture? _cachedBackground;

    public MinecraftInstanceWorkingBeatmap(
        BeatmapInfo beatmapInfo,
        MinecraftInstanceDescriptor descriptor,
        AudioManager audioManager,
        IRenderer renderer)
        : base(beatmapInfo, audioManager)
    {
        Descriptor = descriptor;
        _renderer = renderer;
    }

    public MinecraftInstanceDescriptor Descriptor { get; }

    protected override IBeatmap GetBeatmap()
    {
        return new Beatmap
        {
            BeatmapInfo = BeatmapInfo,
            HitObjects =
            {
                new MinecraftHitObject { StartTime = 0 },
                new MinecraftHitObject { StartTime = 36000000 }
            }
        };
    }

    public override Texture GetPanelBackground()
    {
        return GetBackground();
    }

    public override Texture GetBackground()
    {
        lock (_textureLock)
        {
            if (_backgroundAttempted)
                return _cachedBackground!;

            _backgroundAttempted = true;
            var logoPath = Descriptor.Metadata.LogoPath;
            if (!string.IsNullOrEmpty(logoPath) && File.Exists(logoPath))
                try
                {
                    using var stream = File.OpenRead(logoPath);
                    _cachedBackground = Texture.FromStream(_renderer, stream);
                }
                catch
                {
                    _cachedBackground = null;
                }

            return _cachedBackground!;
        }
    }

    protected override Track GetBeatmapTrack()
    {
        return GetVirtualTrack(36000000);
    }

    protected override ISkin GetSkin()
    {
        return null!;
    }

    public override Stream GetStream(string storagePath)
    {
        return null!;
    }
}