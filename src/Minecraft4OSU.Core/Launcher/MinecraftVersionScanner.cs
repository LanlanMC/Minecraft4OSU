using System;
using System.Collections.Generic;
using System.IO;

namespace Minecraft4OSU.Core.Launcher;

public static class MinecraftVersionScanner
{
    public static List<PclInstanceMetadata> ScanInstances(string dotMinecraftPath)
    {
        var result = new List<PclInstanceMetadata>();
        if (string.IsNullOrWhiteSpace(dotMinecraftPath))
            return result;

        var pclSelected = PclLaunchIntegration.GetSelectedVersionFromPclIni(dotMinecraftPath);
        foreach (var versionName in FindAvailableVersions(dotMinecraftPath))
        {
            var meta = PclLaunchIntegration.ReadInstanceMetadata(dotMinecraftPath, versionName);
            meta.IsPclSelected = !string.IsNullOrEmpty(pclSelected) &&
                                 string.Equals(versionName, pclSelected, StringComparison.OrdinalIgnoreCase);
            result.Add(meta);
        }

        result.Sort((a, b) =>
        {
            var sel = b.IsPclSelected.CompareTo(a.IsPclSelected);
            if (sel != 0)
                return sel;

            var launches = b.LaunchCount.CompareTo(a.LaunchCount);
            if (launches != 0)
                return launches;

            return string.Compare(a.InstanceName, b.InstanceName, StringComparison.OrdinalIgnoreCase);
        });

        return result;
    }

    public static List<string> FindAvailableVersions(string dotMinecraftPath)
    {
        var versions = new List<string>();
        if (string.IsNullOrWhiteSpace(dotMinecraftPath))
            return versions;

        var versionsDir = Path.Combine(dotMinecraftPath, "versions");

        if (!Directory.Exists(versionsDir))
            return versions;

        foreach (var dir in Directory.GetDirectories(versionsDir))
        {
            var dirName = Path.GetFileName(dir);
            var jsonPath = Path.Combine(dir, $"{dirName}.json");

            if (File.Exists(jsonPath)) versions.Add(dirName);
        }

        return versions;
    }

    public static string? ResolveBestVersion(string dotMinecraftPath, string preferredVersion)
    {
        // 1. 若首选版本直接存在则优先使用
        var preferredJson = Path.Combine(dotMinecraftPath, "versions", preferredVersion, $"{preferredVersion}.json");
        if (File.Exists(preferredJson))
            return preferredVersion;

        // 2. 尝试从 PCL.ini 读取当前用户在 PCL 中选择的版本
        var pclSelected = PclLaunchIntegration.GetSelectedVersionFromPclIni(dotMinecraftPath);
        if (!string.IsNullOrEmpty(pclSelected))
        {
            var pclJson = Path.Combine(dotMinecraftPath, "versions", pclSelected, $"{pclSelected}.json");
            if (File.Exists(pclJson))
                return pclSelected;
        }

        // 3. 扫描本地所有实例
        var available = FindAvailableVersions(dotMinecraftPath);
        if (available.Count > 0)
        {
            // 3.1 优先查找 PCL 配置或版本名中包含 26.x 的实例 (例如 LiquidBounce 其 VanillaVersion 为 26.3)
            foreach (var ver in available)
            {
                var meta = PclLaunchIntegration.ReadInstanceMetadata(dotMinecraftPath, ver);
                if (meta.VanillaVersion.Contains("26", StringComparison.OrdinalIgnoreCase) ||
                    ver.Contains("26", StringComparison.OrdinalIgnoreCase))
                    return ver;
            }

            // 3.2 默认回退到第一个可用实例
            return available[0];
        }

        return null;
    }
}