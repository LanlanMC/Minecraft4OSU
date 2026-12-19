using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Minecraft4OSU.Core.Jni;

namespace Minecraft4OSU.Core.Launcher;

public class LaunchConfig
{
    public string DotMinecraftPath { get; set; } = string.Empty;
    public string? GameDirectory { get; set; }
    public string VersionId { get; set; } = "26.3";
    public string PlayerName { get; set; } = "Steve";
    public string PlayerUuid { get; set; } = Guid.NewGuid().ToString("N");
    public string AccessToken { get; set; } = "0";
    public int MaxMemoryMb { get; set; } = 4096;
    public int InitialWidth { get; set; } = 1280;
    public int InitialHeight { get; set; } = 720;
}

public static class LaunchArgumentsBuilder
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern uint GetModuleFileName(IntPtr hModule, StringBuilder lpFilename, int nSize);

    public static string? GetLoadedSdl3Path()
    {
        try
        {
            var hModule = GetModuleHandle("SDL3.dll");
            if (hModule == IntPtr.Zero) hModule = GetModuleHandle("SDL3");

            if (hModule != IntPtr.Zero)
            {
                var sb = new StringBuilder(1024);
                if (GetModuleFileName(hModule, sb, sb.Capacity) > 0)
                {
                    var path = sb.ToString();
                    if (File.Exists(path))
                        return path;
                }
            }

            // 备选 1：宿主应用运行时目录 (如 osu.Desktop/runtimes/win-x64/native/SDL3.dll)
            var runtimeSdl = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "runtimes", "win-x64", "native",
                "SDL3.dll");
            if (File.Exists(runtimeSdl))
                return runtimeSdl;

            // 备选 2：当前程序基目录
            var baseSdl = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SDL3.dll");
            if (File.Exists(baseSdl))
                return baseSdl;
        }
        catch
        {
        }

        return null;
    }

    public static (List<string> JvmOptions, List<string> GameArgs, string MainClass) Build(
        LaunchConfig config,
        MinecraftVersionInfo versionInfo)
    {
        var (classpath, nativeJars) = ClasspathResolver.ResolveClasspath(config.DotMinecraftPath, versionInfo);
        var nativesDir = NativesExtractor.ExtractNatives(config.DotMinecraftPath, versionInfo.Id, nativeJars);

        // 1. JVM 参数
        var jvmOptions = new List<string>
        {
            $"-Djava.class.path={classpath}",
            $"-Djava.library.path={nativesDir}",
            $"-Xmx{config.MaxMemoryMb}m",
            "-Dfile.encoding=UTF-8",
            "-Dstdout.encoding=UTF-8",
            "-Dstderr.encoding=UTF-8",
            "-Dminecraft.launcher.brand=Minecraft4OSU",
            "-Dminecraft.launcher.version=1.0.0",
            "-Dos.name=Windows 10",
            "-Dos.version=10.0",
            "-Dlog4j2.formatMsgNoLookups=true"
        };

        // 强制将 LWJGL 的 SDL3 库绑定到宿主进程已加载的 SDL3 实例，防止同一进程内加载多个版本 SDL3 导致窗口类冲突 (Win32 参数错误 87)
        var sdl3Path = GetLoadedSdl3Path();
        if (string.IsNullOrEmpty(sdl3Path))
        {
            var fallbackSdl = Path.Combine(nativesDir, "SDL3.dll");
            var lwjglSdl = Path.Combine(nativesDir, "lwjgl", "SDL3.dll");
            if (File.Exists(fallbackSdl))
                sdl3Path = fallbackSdl;
            else if (File.Exists(lwjglSdl))
                sdl3Path = lwjglSdl;
        }

        if (!string.IsNullOrEmpty(sdl3Path)) jvmOptions.Add($"-Dorg.lwjgl.sdl.libname={sdl3Path}");

        var gameDir = string.IsNullOrEmpty(config.GameDirectory) ? config.DotMinecraftPath : config.GameDirectory;

        // 绑定 user.dir 到游戏隔离目录，避免 log4j2 将 logs/latest.log 写到宿主 osu! 运行目录
        jvmOptions.Add($"-Duser.dir={gameDir}");

        // 2. 游戏参数
        var gameArgs = new List<string>();
        var assetsDir = Path.Combine(config.DotMinecraftPath, "assets");
        var assetIndex = EnsureAssetIndexAvailable(config.DotMinecraftPath, versionInfo);

        var tokens = new Dictionary<string, string>
        {
            ["${auth_player_name}"] = config.PlayerName,
            ["${version_name}"] = versionInfo.Id,
            ["${game_directory}"] = gameDir,
            ["${assets_root}"] = assetsDir,
            ["${assets_index_name}"] = assetIndex,
            ["${auth_uuid}"] = config.PlayerUuid,
            ["${auth_access_token}"] = config.AccessToken,
            ["${user_type}"] = "msa",
            ["${version_type}"] = "release",
            ["${clientid}"] = config.PlayerUuid,
            ["${auth_xuid}"] = config.PlayerUuid,
            ["${user_properties}"] = "{}",
            ["${quickPlayPath}"] = "",
            ["${quickPlaySingleplayer}"] = "",
            ["${quickPlayMultiplayer}"] = "",
            ["${quickPlayRealms}"] = "",
            ["${resolution_width}"] = config.InitialWidth.ToString(),
            ["${resolution_height}"] = config.InitialHeight.ToString(),
            ["${natives_directory}"] = nativesDir,
            ["${launcher_name}"] = "PCL",
            ["${launcher_version}"] = "1.0.0",
            ["${classpath}"] = classpath,
            ["${classpath_separator}"] = ";",
            ["${library_directory}"] = Path.Combine(config.DotMinecraftPath, "libraries")
        };

        // 补充 JSON 中的 JVM 动态参数 (如 Fabric, 堆参数等)
        if (versionInfo.Arguments?.Jvm != null && versionInfo.Arguments.Jvm.Count > 0)
            for (var i = 0; i < versionInfo.Arguments.Jvm.Count; i++)
            {
                var el = versionInfo.Arguments.Jvm[i];
                if (el.ValueKind == JsonValueKind.String)
                {
                    var s = ReplaceTokens(el.GetString() ?? "", tokens);
                    if ((s == "--add-exports" || s == "--add-opens") && i + 1 < versionInfo.Arguments.Jvm.Count)
                    {
                        i++;
                        var val = ReplaceTokens(versionInfo.Arguments.Jvm[i].GetString() ?? "", tokens);
                        jvmOptions.Add($"{s}={val}");
                    }
                    else if (!s.StartsWith("-cp") && s != "${classpath}" && !s.StartsWith("-Djava.library.path"))
                    {
                        jvmOptions.Add(s);
                    }
                }
                else if (el.ValueKind == JsonValueKind.Object)
                {
                    if (!CheckArgumentRules(el, false))
                        continue;

                    if (el.TryGetProperty("value", out var valProp))
                    {
                        if (valProp.ValueKind == JsonValueKind.String)
                        {
                            var s = ReplaceTokens(valProp.GetString() ?? "", tokens);
                            jvmOptions.Add(s);
                        }
                        else if (valProp.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var arrItem in valProp.EnumerateArray())
                            {
                                var s = ReplaceTokens(arrItem.GetString() ?? "", tokens);
                                jvmOptions.Add(s);
                            }
                        }
                    }
                }
            }

        if (versionInfo.Arguments?.Game != null && versionInfo.Arguments.Game.Count > 0)
        {
            foreach (var el in versionInfo.Arguments.Game)
                if (el.ValueKind == JsonValueKind.String)
                {
                    var str = el.GetString() ?? "";
                    gameArgs.Add(ReplaceTokens(str, tokens));
                }
                else if (el.ValueKind == JsonValueKind.Object)
                {
                    // 包含 rule 的参数：严格根据 PCL-CE 逻辑执行规则检查
                    if (!CheckArgumentRules(el))
                        continue;

                    if (el.TryGetProperty("value", out var valProp))
                    {
                        if (valProp.ValueKind == JsonValueKind.String)
                            gameArgs.Add(ReplaceTokens(valProp.GetString() ?? "", tokens));
                        else if (valProp.ValueKind == JsonValueKind.Array)
                            foreach (var arrItem in valProp.EnumerateArray())
                                gameArgs.Add(ReplaceTokens(arrItem.GetString() ?? "", tokens));
                    }
                }
        }
        else if (!string.IsNullOrEmpty(versionInfo.MinecraftArguments))
        {
            var parts = versionInfo.MinecraftArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var part in parts) gameArgs.Add(ReplaceTokens(part, tokens));
        }
        else
        {
            // 默认通用参数
            gameArgs.AddRange(new[]
            {
                "--username", config.PlayerName,
                "--version", versionInfo.Id,
                "--gameDir", gameDir,
                "--assetsDir", assetsDir,
                "--assetIndex", assetIndex,
                "--uuid", config.PlayerUuid,
                "--accessToken", config.AccessToken,
                "--userType", "msa",
                "--width", config.InitialWidth.ToString(),
                "--height", config.InitialHeight.ToString()
            });
        }

        return (jvmOptions, gameArgs, versionInfo.MainClass);
    }

    public static string EnsureAssetIndexAvailable(string dotMinecraftPath, MinecraftVersionInfo versionInfo)
    {
        var requestedIndex = versionInfo.AssetIndex?.Id ?? versionInfo.Assets ?? versionInfo.Id;
        var indexesDir = Path.Combine(dotMinecraftPath, "assets", "indexes");
        Directory.CreateDirectory(indexesDir);

        var targetPath = Path.Combine(indexesDir, $"{requestedIndex}.json");
        if (File.Exists(targetPath)) return requestedIndex;

        // 1. 尝试从 Mojang 或 BMCLAPI 自动补全缺失的资源索引文件 (例如 34.json)
        var url = versionInfo.AssetIndex?.Url;
        if (!string.IsNullOrEmpty(url))
        {
            var candidateUrls = new List<string> { url };
            if (url.StartsWith("https://piston-meta.mojang.com/", StringComparison.OrdinalIgnoreCase))
                candidateUrls.Add(url.Replace("https://piston-meta.mojang.com/", "https://bmclapi2.bangbang93.com/",
                    StringComparison.OrdinalIgnoreCase));

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            foreach (var candidate in candidateUrls)
                try
                {
                    var content = http.GetStringAsync(candidate).GetAwaiter().GetResult();
                    if (!string.IsNullOrWhiteSpace(content) && content.TrimStart().StartsWith("{"))
                    {
                        File.WriteAllText(targetPath, content, Encoding.UTF8);
                        JvmHost.AppendLog(
                            $"[LaunchArgumentsBuilder] Downloaded missing asset index '{requestedIndex}.json' from {candidate}");
                        return requestedIndex;
                    }
                }
                catch (Exception ex)
                {
                    JvmHost.AppendLog(
                        $"[LaunchArgumentsBuilder] Failed to download asset index '{requestedIndex}.json' from {candidate}: {ex.Message}");
                }
        }

        // 2. 若离线或下载失败，回退到本地已有的最新资源索引 (如 32.json)，确保语言、全景图与基础资源正常加载
        if (Directory.Exists(indexesDir))
        {
            var existing = Directory.GetFiles(indexesDir, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => !string.IsNullOrEmpty(name))
                .OrderByDescending(name => int.TryParse(name, out var num) ? num : -1)
                .ThenByDescending(name => name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (!string.IsNullOrEmpty(existing))
            {
                JvmHost.AppendLog(
                    $"[LaunchArgumentsBuilder] Asset index '{requestedIndex}.json' missing; falling back to existing index '{existing}'");
                return existing;
            }
        }

        return requestedIndex;
    }

    private static string ReplaceTokens(string template, Dictionary<string, string> tokens)
    {
        var result = template;
        foreach (var (k, v) in tokens) result = result.Replace(k, v);
        return result;
    }

    public static bool CheckArgumentRules(JsonElement element, bool hasCustomResolution = true)
    {
        if (!element.TryGetProperty("rules", out var rulesProp) || rulesProp.ValueKind != JsonValueKind.Array)
            return true;

        var allowed = false;

        foreach (var rule in rulesProp.EnumerateArray())
        {
            if (rule.ValueKind != JsonValueKind.Object)
                continue;

            var isMatch = true;

            // 1. OS 检查
            if (rule.TryGetProperty("os", out var osProp) && osProp.ValueKind == JsonValueKind.Object)
            {
                if (osProp.TryGetProperty("name", out var osNameProp))
                {
                    var osName = osNameProp.GetString() ?? "";
                    if (!string.Equals(osName, "windows", StringComparison.OrdinalIgnoreCase)) isMatch = false;
                }

                if (osProp.TryGetProperty("arch", out var archProp))
                {
                    var arch = archProp.GetString() ?? "";
                    if (string.Equals(arch, "x86", StringComparison.OrdinalIgnoreCase)) isMatch = false;
                }
            }

            // 2. Features 检查 (严格对齐 PCL-CE 标准)
            if (rule.TryGetProperty("features", out var featProp) && featProp.ValueKind == JsonValueKind.Object)
                foreach (var prop in featProp.EnumerateObject())
                {
                    if (prop.Name.Equals("is_demo_user", StringComparison.OrdinalIgnoreCase))
                    {
                        isMatch = false;
                        break;
                    }

                    if (prop.Name.Contains("quick_play", StringComparison.OrdinalIgnoreCase))
                    {
                        isMatch = false;
                        break;
                    }

                    if (prop.Name.Equals("has_custom_resolution", StringComparison.OrdinalIgnoreCase))
                        if (!hasCustomResolution)
                        {
                            isMatch = false;
                            break;
                        }
                }

            if (rule.TryGetProperty("action", out var actionProp))
            {
                var action = actionProp.GetString() ?? "allow";
                if (action == "allow")
                {
                    if (isMatch)
                        allowed = true;
                }
                else if (action == "disallow")
                {
                    if (isMatch)
                        allowed = false;
                }
            }
        }

        return allowed;
    }
}