using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Minecraft4OSU.Core.Jni;

namespace osu.Game.Rulesets.Minecraft.Patches;

public static class HarmonyBootstrap
{
    private const string HarmonyResourceName = "osu.Game.Rulesets.Minecraft.Resources.0Harmony.dll";
    private static int _resolveRegistered;
    private static int _patchesInstalled;

#pragma warning disable CA2255
    [ModuleInitializer]
    public static void Initialize()
#pragma warning restore CA2255
    {
        EnsureInitialized();
    }

    public static void EnsureInitialized()
    {
        if (Interlocked.Exchange(ref _resolveRegistered, 1) == 0)
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbeddedHarmony;

        if (Interlocked.Exchange(ref _patchesInstalled, 1) == 0)
            try
            {
                SongSelectHarmonyPatch.Install();
                RelativeMouseHarmonyPatch.Install();
            }
            catch (Exception ex)
            {
                JvmHost.AppendLog($"[HarmonyBootstrap] Failed to install Harmony patches: {ex}");
            }
    }

    private static Assembly? ResolveEmbeddedHarmony(object? sender, ResolveEventArgs args)
    {
        var requestedName = new AssemblyName(args.Name).Name;
        if (!string.Equals(requestedName, "0Harmony", StringComparison.OrdinalIgnoreCase))
            return null;

        var existing = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, "0Harmony", StringComparison.OrdinalIgnoreCase));
        if (existing != null)
            return existing;

        using var stream = typeof(HarmonyBootstrap).Assembly.GetManifestResourceStream(HarmonyResourceName);
        if (stream == null)
            return null;

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Assembly.Load(ms.ToArray());
    }
}