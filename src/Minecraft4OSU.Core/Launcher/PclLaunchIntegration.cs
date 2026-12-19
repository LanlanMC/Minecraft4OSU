using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Minecraft4OSU.Core.Graphics;

namespace Minecraft4OSU.Core.Launcher;

public class PclInstanceMetadata
{
    public string InstanceName { get; set; } = string.Empty;
    public string VanillaVersion { get; set; } = string.Empty;
    public string ModLoaderSummary { get; set; } = string.Empty;
    public string? LogoPath { get; set; }
    public DateTimeOffset? ReleaseTime { get; set; }
    public int LaunchCount { get; set; }
    public bool IsIndieDirectory { get; set; }
    public bool IsPclSelected { get; set; }
    public int CustomRamMb { get; set; } = 4096;
}

public static class PclLaunchIntegration
{
    /// <summary>
    ///     从 .minecraft/PCL.ini 读取当前在 PCL 中选中的版本名称
    /// </summary>
    public static string? GetSelectedVersionFromPclIni(string dotMinecraftPath)
    {
        var iniPath = Path.Combine(dotMinecraftPath, "PCL.ini");
        if (!File.Exists(iniPath))
            return null;

        foreach (var line in File.ReadAllLines(iniPath))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Version:", StringComparison.OrdinalIgnoreCase))
            {
                var ver = trimmed.Substring("Version:".Length).Trim();
                if (!string.IsNullOrEmpty(ver))
                    return ver;
            }
        }

        return null;
    }

    /// <summary>
    ///     解析 PCL 实例配置 (.minecraft/versions/{instance}/PCL/config.v1.yml)
    /// </summary>
    public static PclInstanceMetadata ReadInstanceMetadata(string dotMinecraftPath, string instanceName)
    {
        var versionDir = Path.Combine(dotMinecraftPath, "versions", instanceName);
        var meta = new PclInstanceMetadata
        {
            InstanceName = instanceName
        };

        var configPath = Path.Combine(versionDir, "PCL", "config.v1.yml");
        string? fabricVer = null;
        string? neoForgeVer = null;
        string? forgeVer = null;
        string? quiltVer = null;
        string? optiFineVer = null;
        string? legacyFabricVer = null;
        string? cleanroomVer = null;
        string? originalVer = null;
        string? rawLogo = null;

        if (File.Exists(configPath))
            foreach (var line in File.ReadAllLines(configPath))
            {
                var colonIndex = line.IndexOf(':');
                if (colonIndex <= 0)
                    continue;

                var key = line.Substring(0, colonIndex).Trim();
                var val = line.Substring(colonIndex + 1).Trim().Trim('\'', '"');

                if (key.Equals("VersionVanillaName", StringComparison.OrdinalIgnoreCase))
                    meta.VanillaVersion = val;
                else if (key.Equals("VersionOriginal", StringComparison.OrdinalIgnoreCase))
                    originalVer = val;
                else if (key.Equals("VersionArgumentIndieV2", StringComparison.OrdinalIgnoreCase))
                    meta.IsIndieDirectory = bool.TryParse(val, out var b) && b;
                else if (key.Equals("VersionFabric", StringComparison.OrdinalIgnoreCase))
                    fabricVer = val;
                else if (key.Equals("VersionNeoForge", StringComparison.OrdinalIgnoreCase))
                    neoForgeVer = val;
                else if (key.Equals("VersionForge", StringComparison.OrdinalIgnoreCase))
                    forgeVer = val;
                else if (key.Equals("VersionQuilt", StringComparison.OrdinalIgnoreCase))
                    quiltVer = val;
                else if (key.Equals("VersionOptiFine", StringComparison.OrdinalIgnoreCase))
                    optiFineVer = val;
                else if (key.Equals("VersionLegacyFabric", StringComparison.OrdinalIgnoreCase))
                    legacyFabricVer = val;
                else if (key.Equals("VersionCleanroom", StringComparison.OrdinalIgnoreCase))
                    cleanroomVer = val;
                else if (key.Equals("Logo", StringComparison.OrdinalIgnoreCase))
                    rawLogo = val;
                else if (key.Equals("ReleaseTime", StringComparison.OrdinalIgnoreCase) &&
                         DateTimeOffset.TryParse(val, out var dt))
                    meta.ReleaseTime = dt;
                else if (key.Equals("VersionLaunchCount", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(val, out var count))
                    meta.LaunchCount = count;
            }

        if (string.IsNullOrWhiteSpace(meta.VanillaVersion))
            meta.VanillaVersion = !string.IsNullOrWhiteSpace(originalVer)
                ? originalVer
                : TryReadJsonVersionFallback(Path.Combine(versionDir, $"{instanceName}.json"));

        var loaders = new List<string>();
        if (!string.IsNullOrWhiteSpace(fabricVer)) loaders.Add($"Fabric {fabricVer}");
        if (!string.IsNullOrWhiteSpace(neoForgeVer)) loaders.Add($"NeoForge {neoForgeVer}");
        if (!string.IsNullOrWhiteSpace(forgeVer)) loaders.Add($"Forge {forgeVer}");
        if (!string.IsNullOrWhiteSpace(quiltVer)) loaders.Add($"Quilt {quiltVer}");
        if (!string.IsNullOrWhiteSpace(legacyFabricVer)) loaders.Add($"LegacyFabric {legacyFabricVer}");
        if (!string.IsNullOrWhiteSpace(cleanroomVer)) loaders.Add($"Cleanroom {cleanroomVer}");
        if (!string.IsNullOrWhiteSpace(optiFineVer)) loaders.Add($"OptiFine {optiFineVer}");
        meta.ModLoaderSummary = string.Join(" + ", loaders);

        meta.LogoPath = ResolveLogoPath(versionDir, rawLogo);

        return meta;
    }

    private static string TryReadJsonVersionFallback(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath))
                return string.Empty;

            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            var root = doc.RootElement;
            if (root.TryGetProperty("inheritsFrom", out var inherits) && inherits.ValueKind == JsonValueKind.String)
            {
                var s = inherits.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                    return s;
            }

            if (root.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                return id.GetString() ?? string.Empty;
        }
        catch
        {
        }

        return string.Empty;
    }

    private static string? ResolveLogoPath(string versionDir, string? rawLogo)
    {
        if (!string.IsNullOrWhiteSpace(rawLogo) && !rawLogo.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
        {
            var candidate = Path.IsPathRooted(rawLogo) ? rawLogo : Path.Combine(versionDir, rawLogo);
            if (File.Exists(candidate))
                return candidate;
        }

        var defaultPclLogo = Path.Combine(versionDir, "PCL", "Logo.png");
        return File.Exists(defaultPclLogo) ? defaultPclLogo : null;
    }

    /// <summary>
    ///     遵循 PCL-CE 及 Minecraft 离线登录规范（RFC 4122 v3），根据用户名生成标准离线 UUID
    /// </summary>
    public static string GenerateOfflineUuid(string username)
    {
        using var md5 = MD5.Create();
        var hash = md5.ComputeHash(Encoding.UTF8.GetBytes("OfflinePlayer:" + username));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30); // version 3
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80); // IETF variant
        return new Guid(hash).ToString("D");
    }

    /// <summary>
    ///     依据 PCL-CE 核心规范构建完整的启动参数与上下文
    /// </summary>
    public static (List<string> JvmOptions, List<string> GameArgs, string MainClass) BuildPclLaunchContext(
        string dotMinecraftPath,
        string instanceName,
        string playerName = "Player",
        int maxMemoryMb = 4096)
    {
        var meta = ReadInstanceMetadata(dotMinecraftPath, instanceName);
        var versionInfo = MinecraftVersionInfo.Load(dotMinecraftPath, instanceName);

        // 1. 版本隔离路径计算 (参考 PCL-CE VersionArgumentIndieV2)
        var gameDir = meta.IsIndieDirectory
            ? Path.Combine(dotMinecraftPath, "versions", instanceName)
            : dotMinecraftPath;

        Directory.CreateDirectory(gameDir);

        // 2. 离线 UUID 生成
        var uuid = GenerateOfflineUuid(playerName);
        var effectiveRam = meta.CustomRamMb > 0 ? meta.CustomRamMb : maxMemoryMb;

        var initWidth = NativeHooks.TargetWidth > 0 ? NativeHooks.TargetWidth : 1280;
        var initHeight = NativeHooks.TargetHeight > 0 ? NativeHooks.TargetHeight : 720;

        var config = new LaunchConfig
        {
            DotMinecraftPath = dotMinecraftPath, // 始终指向真实 .minecraft 根目录（包含 libraries/assets/versions）
            GameDirectory = gameDir, // 独立版本运行隔离目录
            VersionId = versionInfo.Id,
            PlayerName = playerName,
            PlayerUuid = uuid,
            AccessToken = uuid,
            MaxMemoryMb = effectiveRam,
            InitialWidth = initWidth,
            InitialHeight = initHeight
        };

        // 3. 构建核心参数（包含 natives 提取、SDL3 重定向绑定、Jvm/Game 动态规则解析等）
        var (jvmOptions, gameArgs, mainClass) = LaunchArgumentsBuilder.Build(config, versionInfo);

        // 4. 追加并确保 PCL-CE 专用的 JVM 调优参数
        var youngGen = Math.Max(256, (int)(effectiveRam * 0.15));
        if (!jvmOptions.Any(opt => opt.StartsWith("-Xmn", StringComparison.OrdinalIgnoreCase)))
            jvmOptions.Add($"-Xmn{youngGen}m");

        if (!jvmOptions.Any(opt => opt.StartsWith("-XX:HeapDumpPath=", StringComparison.OrdinalIgnoreCase)))
            jvmOptions.Add("-XX:HeapDumpPath=MojangTricksIntelDriversForPerformance_javaw.exe_minecraft.exe.heapdump");

        return (jvmOptions, gameArgs, mainClass);
    }
}