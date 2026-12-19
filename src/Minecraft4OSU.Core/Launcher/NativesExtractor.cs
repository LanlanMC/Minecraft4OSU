using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Minecraft4OSU.Core.Launcher;

public static class NativesExtractor
{
    public static string ExtractNatives(string dotMinecraftPath, string versionId, IEnumerable<string> nativeJars)
    {
        var nativesDir = Path.Combine(dotMinecraftPath, "versions", versionId, $"{versionId}-natives");
        Directory.CreateDirectory(nativesDir);

        var hostSdl3 = LaunchArgumentsBuilder.GetLoadedSdl3Path();

        foreach (var jarPath in nativeJars)
        {
            if (!File.Exists(jarPath))
                continue;

            try
            {
                using var archive = ZipFile.OpenRead(jarPath);
                foreach (var entry in archive.Entries)
                    // 只解压 dll 文件，跳过 META-INF
                    if (entry.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                        !entry.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase))
                    {
                        var fileName = Path.GetFileName(entry.FullName);
                        var destFile = Path.Combine(nativesDir, fileName);

                        // 如果是 SDL3.dll，并且当前宿主已经加载了高版本 SDL3.dll，优先使用宿主的 SDL3.dll 覆盖，防止同进程双 SDL 实例冲突
                        if (fileName.Equals("SDL3.dll", StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrEmpty(hostSdl3) && File.Exists(hostSdl3))
                            try
                            {
                                if (!File.Exists(destFile) ||
                                    new FileInfo(destFile).Length != new FileInfo(hostSdl3).Length)
                                    File.Copy(hostSdl3, destFile, true);
                                continue;
                            }
                            catch
                            {
                                // 忽略非致命异常
                            }

                        // 如果不存在或者大小不同则解压
                        if (!File.Exists(destFile) || new FileInfo(destFile).Length != entry.Length)
                            entry.ExtractToFile(destFile, true);
                    }
            }
            catch
            {
                // 部分 native jar 可能被占用或重复，忽略非致命解压异常
            }
        }

        // 同步清理/更新可能已存在于子目录中的旧版本 SDL3.dll (例如 LWJGL 历史缓存)
        if (!string.IsNullOrEmpty(hostSdl3) && File.Exists(hostSdl3))
            try
            {
                var destMain = Path.Combine(nativesDir, "SDL3.dll");
                if (!File.Exists(destMain) || new FileInfo(destMain).Length != new FileInfo(hostSdl3).Length)
                    File.Copy(hostSdl3, destMain, true);

                var lwjglDir = Path.Combine(nativesDir, "lwjgl");
                Directory.CreateDirectory(lwjglDir);
                var destLwjgl = Path.Combine(lwjglDir, "SDL3.dll");
                if (!File.Exists(destLwjgl) || new FileInfo(destLwjgl).Length != new FileInfo(hostSdl3).Length)
                    File.Copy(hostSdl3, destLwjgl, true);

                var oldSdlFiles = Directory.GetFiles(nativesDir, "SDL3.dll", SearchOption.AllDirectories);
                foreach (var oldSdl in oldSdlFiles)
                    if (new FileInfo(oldSdl).Length != new FileInfo(hostSdl3).Length)
                        File.Copy(hostSdl3, oldSdl, true);
            }
            catch
            {
            }

        return nativesDir;
    }
}