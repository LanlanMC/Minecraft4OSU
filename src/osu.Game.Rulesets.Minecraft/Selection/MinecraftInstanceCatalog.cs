using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Minecraft4OSU.Core.Launcher;
using osu.Game.Beatmaps;
using osu.Game.Models;

namespace osu.Game.Rulesets.Minecraft.Selection;

public sealed class MinecraftInstanceDescriptor
{
    public MinecraftInstanceDescriptor(
        string dotMinecraftPath,
        PclInstanceMetadata metadata,
        BeatmapSetInfo beatmapSetInfo,
        BeatmapInfo beatmapInfo)
    {
        DotMinecraftPath = dotMinecraftPath;
        InstanceName = metadata.InstanceName;
        Metadata = metadata;
        BeatmapSetInfo = beatmapSetInfo;
        BeatmapInfo = beatmapInfo;
    }

    public string DotMinecraftPath { get; }
    public string InstanceName { get; }
    public string InstanceDirectory => Path.Combine(DotMinecraftPath, "versions", InstanceName);
    public PclInstanceMetadata Metadata { get; }
    public BeatmapSetInfo BeatmapSetInfo { get; }
    public BeatmapInfo BeatmapInfo { get; }
}

public static class MinecraftInstanceCatalog
{
    public const string INSTANCE_HASH_PREFIX = "mc-instance:";

    private static readonly ConcurrentDictionary<Guid, MinecraftInstanceDescriptor> _instancesByBeatmapId = new();
    private static readonly ConcurrentDictionary<Guid, MinecraftInstanceDescriptor> _instancesBySetId = new();

    public static RulesetInfo CreateDetachedRulesetInfo()
    {
        return new RulesetInfo(
            "minecraft",
            "Minecraft",
            $"{typeof(MinecraftRuleset).FullName}, {typeof(MinecraftRuleset).Assembly.GetName().Name}",
            -1)
        {
            Available = true
        };
    }

    public static List<BeatmapInfo> ScanAndBuildBeatmaps(string dotMinecraftPath)
    {
        var instances = MinecraftVersionScanner.ScanInstances(dotMinecraftPath);
        var rulesetInfo = CreateDetachedRulesetInfo();
        var result = new List<BeatmapInfo>(instances.Count);

        foreach (var meta in instances)
        {
            var descriptor = CreateDescriptor(dotMinecraftPath, meta, rulesetInfo);
            _instancesByBeatmapId[descriptor.BeatmapInfo.ID] = descriptor;
            _instancesBySetId[descriptor.BeatmapSetInfo.ID] = descriptor;
            result.Add(descriptor.BeatmapInfo);
        }

        return result;
    }

    public static bool IsMinecraftInstance(BeatmapInfo? beatmapInfo)
    {
        if (beatmapInfo == null)
            return false;

        if (beatmapInfo.Hash.StartsWith(INSTANCE_HASH_PREFIX, StringComparison.Ordinal))
            return true;

        return _instancesByBeatmapId.ContainsKey(beatmapInfo.ID);
    }

    public static bool IsMinecraftInstanceSet(BeatmapSetInfo? beatmapSetInfo)
    {
        if (beatmapSetInfo == null)
            return false;

        if (_instancesBySetId.ContainsKey(beatmapSetInfo.ID))
            return true;

        foreach (var b in beatmapSetInfo.Beatmaps)
            if (IsMinecraftInstance(b))
                return true;

        return false;
    }

    public static bool TryGetInstance(BeatmapInfo? beatmapInfo, out MinecraftInstanceDescriptor descriptor)
    {
        if (beatmapInfo != null && _instancesByBeatmapId.TryGetValue(beatmapInfo.ID, out var found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    public static bool TryGetInstanceBySet(BeatmapSetInfo? beatmapSetInfo, out MinecraftInstanceDescriptor descriptor)
    {
        if (beatmapSetInfo != null && _instancesBySetId.TryGetValue(beatmapSetInfo.ID, out var found))
        {
            descriptor = found;
            return true;
        }

        descriptor = null!;
        return false;
    }

    private static MinecraftInstanceDescriptor CreateDescriptor(
        string dotMinecraftPath,
        PclInstanceMetadata meta,
        RulesetInfo rulesetInfo)
    {
        var versionLabel = string.IsNullOrWhiteSpace(meta.VanillaVersion)
            ? "Minecraft"
            : $"Minecraft {meta.VanillaVersion}";
        var isolationLabel = meta.IsIndieDirectory ? "版本隔离" : "共享目录";
        var difficultyLabel = string.IsNullOrWhiteSpace(meta.ModLoaderSummary)
            ? $"{versionLabel} ({isolationLabel})"
            : $"{meta.VanillaVersion} · {meta.ModLoaderSummary}";

        var authorLabel = meta.IsPclSelected
            ? $"PCL-CE 当前选中 · {isolationLabel}"
            : $"PCL-CE · {isolationLabel}";

        var tags =
            $"{meta.InstanceName} {meta.VanillaVersion} {meta.ModLoaderSummary} {(meta.IsIndieDirectory ? "indie" : "shared")} minecraft";

        var metadata = new BeatmapMetadata(new RealmUser { Username = authorLabel })
        {
            Title = meta.InstanceName,
            TitleUnicode = meta.InstanceName,
            Artist = versionLabel,
            ArtistUnicode = versionLabel,
            Source = "Minecraft4OSU",
            Tags = tags.Trim(),
            BackgroundFile = "bg.png",
            AudioFile = "virtual"
        };

        var setId = ComputeDeterministicGuid("mc-set", dotMinecraftPath, meta.InstanceName);
        var mapId = ComputeDeterministicGuid("mc-map", dotMinecraftPath, meta.InstanceName);
        var md5 = ComputeMd5Hex($"{dotMinecraftPath}|{meta.InstanceName}");
        var bgHash = $"mc-bg:{meta.InstanceName}:{meta.LogoPath ?? "none"}";

        var beatmapSet = new BeatmapSetInfo
        {
            ID = setId,
            OnlineID = -1,
            DateAdded = meta.ReleaseTime ??
                        GetSafeDirectoryTimestamp(Path.Combine(dotMinecraftPath, "versions", meta.InstanceName)),
            Status = BeatmapOnlineStatus.LocallyModified,
            Hash = $"{INSTANCE_HASH_PREFIX}set:{meta.InstanceName}",
            Protected = true
        };

        beatmapSet.Files.Add(new RealmNamedFileUsage(new RealmFile { Hash = bgHash }, "bg.png"));

        var beatmap = new BeatmapInfo(
            rulesetInfo.Clone(),
            new BeatmapDifficulty
            {
                CircleSize = 0,
                DrainRate = 0,
                OverallDifficulty = 0,
                ApproachRate = 0
            },
            metadata)
        {
            ID = mapId,
            OnlineID = -1,
            DifficultyName = difficultyLabel,
            BeatmapSet = beatmapSet,
            Status = BeatmapOnlineStatus.LocallyModified,
            Hash = $"{INSTANCE_HASH_PREFIX}{meta.InstanceName}",
            MD5Hash = md5,
            StarRating = 0,
            Length = 0,
            BPM = 0
        };

        beatmapSet.Beatmaps.Add(beatmap);

        return new MinecraftInstanceDescriptor(dotMinecraftPath, meta, beatmapSet, beatmap);
    }

    private static DateTimeOffset GetSafeDirectoryTimestamp(string dirPath)
    {
        try
        {
            if (Directory.Exists(dirPath))
                return new DateTimeOffset(Directory.GetLastWriteTimeUtc(dirPath), TimeSpan.Zero);
        }
        catch
        {
        }

        return DateTimeOffset.UtcNow;
    }

    private static Guid ComputeDeterministicGuid(string kind, string dotMinecraftPath, string instanceName)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes($"{kind}:{dotMinecraftPath.ToLowerInvariant()}|{instanceName}"));
        return new Guid(hash);
    }

    private static string ComputeMd5Hex(string input)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }
}