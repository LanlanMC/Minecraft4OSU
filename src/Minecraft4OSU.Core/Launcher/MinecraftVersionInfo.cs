using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Minecraft4OSU.Core.Launcher;

public class MinecraftVersionInfo
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;

    [JsonPropertyName("mainClass")] public string MainClass { get; set; } = "net.minecraft.client.main.Main";

    [JsonPropertyName("inheritsFrom")] public string? InheritsFrom { get; set; }

    [JsonPropertyName("assets")] public string? Assets { get; set; }

    [JsonPropertyName("assetIndex")] public AssetIndexInfo? AssetIndex { get; set; }

    [JsonPropertyName("libraries")] public List<LibraryEntry> Libraries { get; set; } = new();

    [JsonPropertyName("arguments")] public ArgumentEntries? Arguments { get; set; }

    [JsonPropertyName("minecraftArguments")]
    public string? MinecraftArguments { get; set; }

    public static MinecraftVersionInfo Load(string dotMinecraftPath, string versionId)
    {
        var jsonPath = Path.Combine(dotMinecraftPath, "versions", versionId, $"{versionId}.json");
        if (!File.Exists(jsonPath))
            throw new FileNotFoundException($"Minecraft version json not found at: {jsonPath}");

        var jsonContent = File.ReadAllText(jsonPath);
        var info = JsonSerializer.Deserialize<MinecraftVersionInfo>(jsonContent)
                   ?? throw new InvalidOperationException("Failed to deserialize version JSON.");

        // 如果有继承链，递归合并父级
        if (!string.IsNullOrEmpty(info.InheritsFrom))
        {
            var parent = Load(dotMinecraftPath, info.InheritsFrom);
            MergeFromParent(info, parent);
        }

        return info;
    }

    private static void MergeFromParent(MinecraftVersionInfo child, MinecraftVersionInfo parent)
    {
        if (string.IsNullOrEmpty(child.MainClass))
            child.MainClass = parent.MainClass;

        if (string.IsNullOrEmpty(child.Assets))
            child.Assets = parent.Assets;

        if (child.AssetIndex == null && parent.AssetIndex != null)
            child.AssetIndex = parent.AssetIndex;

        // 合并类库
        var mergedLibs = new List<LibraryEntry>(parent.Libraries);
        mergedLibs.AddRange(child.Libraries);
        child.Libraries = mergedLibs;

        // 合并参数
        if (child.Arguments == null && parent.Arguments != null)
        {
            child.Arguments = parent.Arguments;
        }
        else if (child.Arguments != null && parent.Arguments != null)
        {
            if (parent.Arguments.Jvm != null)
                child.Arguments.Jvm.InsertRange(0, parent.Arguments.Jvm);
            if (parent.Arguments.Game != null)
                child.Arguments.Game.InsertRange(0, parent.Arguments.Game);
        }

        if (string.IsNullOrEmpty(child.MinecraftArguments))
            child.MinecraftArguments = parent.MinecraftArguments;
    }
}

public class LibraryEntry
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;

    [JsonPropertyName("downloads")] public LibraryDownloads? Downloads { get; set; }

    [JsonPropertyName("natives")] public Dictionary<string, string>? Natives { get; set; }

    [JsonPropertyName("rules")] public List<RuleEntry>? Rules { get; set; }

    public bool IsAllowedOnWindows()
    {
        if (Rules == null || Rules.Count == 0)
            return true;

        var allowed = false;
        foreach (var rule in Rules)
        {
            var actionAllow = rule.Action == "allow";
            if (rule.Os == null)
                allowed = actionAllow;
            else if (rule.Os.Name == "windows") allowed = actionAllow;
        }

        return allowed;
    }
}

public class LibraryDownloads
{
    [JsonPropertyName("artifact")] public DownloadArtifact? Artifact { get; set; }

    [JsonPropertyName("classifiers")] public Dictionary<string, DownloadArtifact>? Classifiers { get; set; }
}

public class DownloadArtifact
{
    [JsonPropertyName("path")] public string? Path { get; set; }

    [JsonPropertyName("url")] public string? Url { get; set; }

    [JsonPropertyName("sha1")] public string? Sha1 { get; set; }

    [JsonPropertyName("size")] public long Size { get; set; }
}

public class RuleEntry
{
    [JsonPropertyName("action")] public string Action { get; set; } = "allow";

    [JsonPropertyName("os")] public OsRule? Os { get; set; }
}

public class OsRule
{
    [JsonPropertyName("name")] public string? Name { get; set; }

    [JsonPropertyName("arch")] public string? Arch { get; set; }
}

public class ArgumentEntries
{
    [JsonPropertyName("game")] public List<JsonElement> Game { get; set; } = new();

    [JsonPropertyName("jvm")] public List<JsonElement> Jvm { get; set; } = new();
}

public class AssetIndexInfo
{
    [JsonPropertyName("id")] public string? Id { get; set; }

    [JsonPropertyName("sha1")] public string? Sha1 { get; set; }

    [JsonPropertyName("size")] public long Size { get; set; }

    [JsonPropertyName("url")] public string? Url { get; set; }
}