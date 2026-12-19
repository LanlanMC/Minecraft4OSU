using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using osu.Framework.Allocation;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Textures;
using osu.Game.Rulesets.Minecraft.Configuration;
using osuTK;

namespace osu.Game.Rulesets.Minecraft.UI;

public class MinecraftIcon : CompositeDrawable
{
    private static readonly string[] iconAssetKeys =
    {
        "minecraft/icons/icon_128x128.png",
        "icons/icon_128x128.png",
        "minecraft/icons/icon_48x48.png",
        "icons/icon_48x48.png",
        "minecraft/icons/icon_32x32.png",
        "icons/icon_32x32.png"
    };

    public MinecraftIcon()
    {
        Size = new Vector2(24);
    }

    [BackgroundDependencyLoader]
    private void load(IRenderer renderer)
    {
        var iconPath = findLocalIconPath();
        if (iconPath != null)
        {
            try
            {
                using var stream = File.OpenRead(iconPath);
                var texture = Texture.FromStream(renderer, stream);
                if (texture != null)
                {
                    InternalChild = new Sprite
                    {
                        RelativeSizeAxes = Axes.Both,
                        FillMode = FillMode.Fit,
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Texture = texture
                    };
                    return;
                }
            }
            catch
            {
                // Fall back to FontAwesome icon below.
            }
        }

        InternalChild = new SpriteIcon
        {
            RelativeSizeAxes = Axes.Both,
            Icon = FontAwesome.Solid.Cube,
            Anchor = Anchor.Centre,
            Origin = Anchor.Centre
        };
    }

    private static string? findLocalIconPath()
    {
        var assemblyDir = Path.GetDirectoryName(typeof(MinecraftRuleset).Assembly.Location);
        if (!string.IsNullOrEmpty(assemblyDir))
        {
            var customIcon = Path.Combine(assemblyDir, "minecraft_icon.png");
            if (File.Exists(customIcon))
                return customIcon;

            var sidecarIcon = Path.Combine(assemblyDir, "icon.png");
            if (File.Exists(sidecarIcon))
                return sidecarIcon;
        }

        return findMinecraftAssetIcon(MinecraftRulesetConfigManager.CurrentDotMinecraftPath);
    }

    private static string? findMinecraftAssetIcon(string dotMinecraftPath)
    {
        if (string.IsNullOrWhiteSpace(dotMinecraftPath))
            return null;

        var indexesDir = Path.Combine(dotMinecraftPath, "assets", "indexes");
        var objectsDir = Path.Combine(dotMinecraftPath, "assets", "objects");
        if (!Directory.Exists(indexesDir) || !Directory.Exists(objectsDir))
            return null;

        try
        {
            var indexFiles = Directory.GetFiles(indexesDir, "*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc);

            foreach (var indexFile in indexFiles)
            {
                using var stream = File.OpenRead(indexFile);
                using var doc = JsonDocument.Parse(stream);
                if (!doc.RootElement.TryGetProperty("objects", out var objects))
                    continue;

                foreach (var key in iconAssetKeys)
                {
                    if (!objects.TryGetProperty(key, out var entry) ||
                        !entry.TryGetProperty("hash", out var hashElement))
                        continue;

                    var hash = hashElement.GetString();
                    if (string.IsNullOrEmpty(hash) || hash.Length < 2)
                        continue;

                    var objectPath = Path.Combine(objectsDir, hash.Substring(0, 2), hash);
                    if (File.Exists(objectPath))
                        return objectPath;
                }
            }
        }
        catch
        {
            // Ignore malformed index files and fall back to FontAwesome icon.
        }

        return null;
    }
}