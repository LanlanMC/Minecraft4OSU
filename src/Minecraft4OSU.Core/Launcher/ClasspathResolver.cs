using System;
using System.Collections.Generic;
using System.IO;

namespace Minecraft4OSU.Core.Launcher;

public static class ClasspathResolver
{
    public static (string Classpath, List<string> NativeJars) ResolveClasspath(
        string dotMinecraftPath,
        MinecraftVersionInfo versionInfo)
    {
        var librariesRoot = Path.Combine(dotMinecraftPath, "libraries");
        var classpathEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var nativeJars = new List<string>();

        foreach (var lib in versionInfo.Libraries)
        {
            if (!lib.IsAllowedOnWindows())
                continue;

            // 1. 常规 jar
            var relativePath = lib.Downloads?.Artifact?.Path;
            if (string.IsNullOrEmpty(relativePath) && !string.IsNullOrEmpty(lib.Name))
                relativePath = MavenCoordinateToPath(lib.Name);

            if (!string.IsNullOrEmpty(relativePath))
            {
                var fullPath = Path.Combine(librariesRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath)) classpathEntries.Add(fullPath);
            }

            // 2. Natives jar
            if (lib.Downloads?.Classifiers != null)
            {
                foreach (var pair in lib.Downloads.Classifiers)
                    if (pair.Key.Contains("windows", StringComparison.OrdinalIgnoreCase) && pair.Value.Path != null)
                    {
                        var nativeJarPath = Path.Combine(librariesRoot,
                            pair.Value.Path.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(nativeJarPath)) nativeJars.Add(nativeJarPath);
                    }
            }
            else if (lib.Natives != null && lib.Natives.TryGetValue("windows", out var classifier))
            {
                var nativePath = MavenCoordinateToPath(lib.Name, classifier);
                var fullPath = Path.Combine(librariesRoot, nativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(fullPath)) nativeJars.Add(fullPath);
            }
        }

        // 3. 追加主版本的 client jar
        var versionJar = Path.Combine(dotMinecraftPath, "versions", versionInfo.Id, $"{versionInfo.Id}.jar");
        if (File.Exists(versionJar))
        {
            classpathEntries.Add(versionJar);
        }
        else if (!string.IsNullOrEmpty(versionInfo.InheritsFrom))
        {
            var parentJar = Path.Combine(dotMinecraftPath, "versions", versionInfo.InheritsFrom,
                $"{versionInfo.InheritsFrom}.jar");
            if (File.Exists(parentJar))
                classpathEntries.Add(parentJar);
        }

        var fullClasspath = string.Join(";", classpathEntries);
        return (fullClasspath, nativeJars);
    }

    public static string MavenCoordinateToPath(string coordinate, string? classifier = null)
    {
        // format: group:name:version[:classifier]
        var parts = coordinate.Split(':');
        if (parts.Length < 3)
            return coordinate;

        var groupPath = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        var actualClassifier = classifier ?? (parts.Length > 3 ? parts[3] : null);

        var filename = string.IsNullOrEmpty(actualClassifier)
            ? $"{artifact}-{version}.jar"
            : $"{artifact}-{version}-{actualClassifier}.jar";

        return $"{groupPath}/{artifact}/{version}/{filename}";
    }
}