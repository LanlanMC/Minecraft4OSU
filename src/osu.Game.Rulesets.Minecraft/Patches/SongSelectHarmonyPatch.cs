using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using osu.Framework.Bindables;
using osu.Framework.Extensions;
using osu.Framework.Extensions.LocalisationExtensions;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.UserInterface;
using osu.Game.Beatmaps;
using osu.Game.Graphics.Carousel;
using osu.Game.Graphics.UserInterface;
using osu.Game.IO;
using osu.Game.Localisation;
using osu.Game.Overlays;
using osu.Game.Rulesets.Minecraft.Configuration;
using osu.Game.Rulesets.Minecraft.Selection;
using osu.Game.Screens.Select;
using WebCommonStrings = osu.Game.Resources.Localisation.Web.CommonStrings;

namespace osu.Game.Rulesets.Minecraft.Patches;

public static class SongSelectHarmonyPatch
{
    private static readonly ConditionalWeakTable<BeatmapCarousel, CarouselState> _carouselStates = new();
    private static readonly ConditionalWeakTable<SongSelect, SongSelectState> _songSelectStates = new();
    private static readonly ConcurrentDictionary<Guid, MinecraftInstanceWorkingBeatmap> _workingBeatmapCache = new();
    private static readonly object _installLock = new();
    private static bool _installed;

    private static readonly FieldInfo _carouselItemsField =
        AccessTools.Field(typeof(Carousel<BeatmapInfo>), "Items");

    private static readonly FieldInfo _detachedBeatmapsField =
        AccessTools.Field(typeof(BeatmapCarousel), "detachedBeatmaps");

    private static readonly FieldInfo _workingBeatmapCacheField =
        AccessTools.Field(typeof(BeatmapManager), "workingBeatmapCache");

    private static readonly FieldInfo _songSelectCarouselField =
        AccessTools.Field(typeof(SongSelect), "carousel");

    private static readonly PropertyInfo _screenRulesetProp =
        AccessTools.Property(typeof(SongSelect), "Ruleset");

    private static readonly PropertyInfo _screenBeatmapProp =
        AccessTools.Property(typeof(SongSelect), "Beatmap");

    private static readonly MethodInfo _songSelectAndRunMethod =
        AccessTools.Method(typeof(SongSelect), "SelectAndRun");

    private static readonly MethodInfo _soloOnStartMethod =
        AccessTools.Method(typeof(SoloSongSelect), "OnStart");

    private static readonly MethodInfo _checkBeatmapValidMethod =
        AccessTools.Method(typeof(SongSelect), "checkBeatmapValidForSelection");

    private static readonly FieldInfo _panelSetSongSelectField =
        AccessTools.Field(typeof(PanelBeatmapSet), "<songSelect>k__BackingField");

    private static readonly PropertyInfo _panelSetItemProp =
        AccessTools.Property(typeof(Panel), "Item");

    private static readonly PropertyInfo _footerWorkingBeatmapProp =
        AccessTools.Property(typeof(FooterButtonOptions), "workingBeatmap");

    private static readonly PropertyInfo _footerColourProviderProp =
        AccessTools.Property(typeof(FooterButtonOptions), "colourProvider");

    private static readonly PropertyInfo _footerSongSelectProp =
        AccessTools.Property(typeof(FooterButtonOptions), "songSelect");

    public static void Install()
    {
        lock (_installLock)
        {
            if (_installed)
                return;

            var harmony = new Harmony("osu.Game.Rulesets.Minecraft.SongSelect");

            PatchMethod(harmony,
                AccessTools.Method(typeof(BeatmapCarousel), nameof(BeatmapCarousel.Filter)),
                nameof(BeatmapCarouselFilterPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(BeatmapCarousel), "FilterAsync"),
                nameof(BeatmapCarouselFilterAsyncPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(BeatmapCarousel), "beatmapSetsChanged"),
                nameof(BeatmapSetsChangedPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(BeatmapManager), nameof(BeatmapManager.GetWorkingBeatmap),
                    new[] { typeof(BeatmapInfo), typeof(bool) }),
                nameof(GetWorkingBeatmapPrefix));

            PatchMethod(harmony,
                _checkBeatmapValidMethod,
                nameof(CheckBeatmapValidForSelectionPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SongSelect), "criteriaChanged"),
                nameof(CriteriaChangedPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SongSelect), "newItemsPresented"),
                nameof(NewItemsPresentedPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SongSelect), nameof(SongSelect.OnEntering)),
                nameof(SongSelectEnteringOrResumingPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SongSelect), nameof(SongSelect.OnResuming)),
                nameof(SongSelectEnteringOrResumingPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SongSelect), nameof(SongSelect.Delete)),
                nameof(SongSelectDeletePrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SoloSongSelect), nameof(SoloSongSelect.Edit)),
                nameof(SoloSongSelectEditPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(SoloSongSelect), nameof(SoloSongSelect.GetForwardActions)),
                nameof(SoloGetForwardActionsPrefix));

            PatchMethod(harmony,
                AccessTools.PropertyGetter(typeof(PanelBeatmapSet), nameof(PanelBeatmapSet.ContextMenuItems)),
                nameof(PanelBeatmapSetContextMenuPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(FooterButtonOptions), "beatmapChanged"),
                nameof(FooterButtonOptionsBeatmapChangedPrefix));

            PatchMethod(harmony,
                AccessTools.Method(typeof(FooterButtonOptions), nameof(FooterButtonOptions.GetPopover)),
                nameof(FooterButtonOptionsGetPopoverPrefix));

            _installed = true;
        }
    }

    private static void PatchMethod(Harmony harmony, MethodBase? target, string? prefix = null, string? postfix = null)
    {
        if (target == null)
            return;

        var prefixMethod = prefix != null ? new HarmonyMethod(typeof(SongSelectHarmonyPatch), prefix) : null;
        var postfixMethod = postfix != null ? new HarmonyMethod(typeof(SongSelectHarmonyPatch), postfix) : null;
        harmony.Patch(target, prefixMethod, postfixMethod);
    }

    private static bool IsMinecraftRuleset(RulesetInfo? ruleset)
    {
        return string.Equals(ruleset?.ShortName, "minecraft", StringComparison.OrdinalIgnoreCase);
    }

    private static void SyncCarouselMode(BeatmapCarousel carousel, RulesetInfo? ruleset)
    {
        if (_carouselItemsField.GetValue(carousel) is not BindableList<BeatmapInfo> items)
            return;

        var state = _carouselStates.GetOrCreateValue(carousel);
        var isMinecraft = IsMinecraftRuleset(ruleset);

        if (isMinecraft)
        {
            var hasNonMinecraftItems = items.Any(b => !MinecraftInstanceCatalog.IsMinecraftInstance(b));
            if (!state.IsMinecraftMode || state.NeedsRescan || hasNonMinecraftItems)
            {
                var modeChanged = !state.IsMinecraftMode;
                state.IsMinecraftMode = true;
                state.NeedsRescan = false;
                if (modeChanged)
                    state.ForceClearPanelsOnNextFilter = true;

                var instanceBeatmaps =
                    MinecraftInstanceCatalog.ScanAndBuildBeatmaps(MinecraftRulesetConfigManager
                        .CurrentDotMinecraftPath);
                items.Clear();
                if (instanceBeatmaps.Count > 0)
                    items.AddRange(instanceBeatmaps);
            }
        }
        else if (state.IsMinecraftMode)
        {
            state.IsMinecraftMode = false;
            state.NeedsRescan = false;
            state.ForceClearPanelsOnNextFilter = true;

            items.Clear();
            if (_detachedBeatmapsField.GetValue(carousel) is IBindableList<BeatmapSetInfo> detachedBeatmaps)
                items.AddRange(detachedBeatmaps.SelectMany(s => s.Beatmaps));
        }
    }

    private static void BeatmapCarouselFilterPrefix(BeatmapCarousel __instance, FilterCriteria criteria)
    {
        SyncCarouselMode(__instance, criteria?.Ruleset);
    }

    private static void BeatmapCarouselFilterAsyncPrefix(BeatmapCarousel __instance, ref bool clearExistingPanels)
    {
        SyncCarouselMode(__instance, __instance.Criteria?.Ruleset);

        var state = _carouselStates.GetOrCreateValue(__instance);
        if (state.ForceClearPanelsOnNextFilter)
        {
            clearExistingPanels = true;
            state.ForceClearPanelsOnNextFilter = false;
        }
    }

    private static bool BeatmapSetsChangedPrefix(BeatmapCarousel __instance)
    {
        if (_carouselStates.TryGetValue(__instance, out var state) && state.IsMinecraftMode)
            return false;

        return true;
    }

    private static bool GetWorkingBeatmapPrefix(BeatmapManager __instance, BeatmapInfo? beatmapInfo, bool refetch,
        ref WorkingBeatmap __result)
    {
        if (beatmapInfo == null || !MinecraftInstanceCatalog.TryGetInstance(beatmapInfo, out var descriptor))
            return true;

        if (!refetch && _workingBeatmapCache.TryGetValue(beatmapInfo.ID, out var cached))
        {
            __result = cached;
            return false;
        }

        if (_workingBeatmapCacheField.GetValue(__instance) is IStorageResourceProvider resourceProvider)
        {
            var working = new MinecraftInstanceWorkingBeatmap(
                descriptor.BeatmapInfo,
                descriptor,
                resourceProvider.AudioManager!,
                resourceProvider.Renderer);

            _workingBeatmapCache[beatmapInfo.ID] = working;
            __result = working;
            return false;
        }

        return true;
    }

    private static bool CheckBeatmapValidForSelectionPrefix(SongSelect __instance, BeatmapInfo beatmap,
        ref bool __result)
    {
        var rulesetBindable = _screenRulesetProp.GetValue(__instance) as IBindable<RulesetInfo>;
        if (IsMinecraftRuleset(rulesetBindable?.Value))
        {
            __result = MinecraftInstanceCatalog.IsMinecraftInstance(beatmap);
            return false;
        }

        if (MinecraftInstanceCatalog.IsMinecraftInstance(beatmap))
        {
            __result = false;
            return false;
        }

        return true;
    }

    private static void SongSelectEnteringOrResumingPrefix(SongSelect __instance)
    {
        if (_songSelectCarouselField.GetValue(__instance) is BeatmapCarousel carousel)
        {
            var state = _carouselStates.GetOrCreateValue(carousel);
            state.NeedsRescan = true;
        }
    }

    private static void CriteriaChangedPrefix(SongSelect __instance, FilterCriteria criteria)
    {
        if (_screenBeatmapProp.GetValue(__instance) is not Bindable<WorkingBeatmap> beatmapBindable)
            return;

        var state = _songSelectStates.GetOrCreateValue(__instance);
        if (IsMinecraftRuleset(criteria.Ruleset))
        {
            var current = beatmapBindable.Value;
            if (!beatmapBindable.IsDefault && !MinecraftInstanceCatalog.IsMinecraftInstance(current.BeatmapInfo))
                state.LastNonMinecraftBeatmap = current;
        }
    }

    private static void NewItemsPresentedPrefix(SongSelect __instance)
    {
        var rulesetBindable = _screenRulesetProp.GetValue(__instance) as IBindable<RulesetInfo>;
        if (IsMinecraftRuleset(rulesetBindable?.Value))
            return;

        if (_screenBeatmapProp.GetValue(__instance) is not Bindable<WorkingBeatmap> beatmapBindable)
            return;

        if (!MinecraftInstanceCatalog.IsMinecraftInstance(beatmapBindable.Value.BeatmapInfo))
            return;

        var state = _songSelectStates.GetOrCreateValue(__instance);
        var saved = state.LastNonMinecraftBeatmap;
        state.LastNonMinecraftBeatmap = null;

        if (saved != null)
        {
            var valid = (bool)(_checkBeatmapValidMethod.Invoke(__instance, new object[] { saved.BeatmapInfo }) ??
                               false);
            if (valid) beatmapBindable.Value = saved;
        }
    }

    private static bool SongSelectDeletePrefix(BeatmapSetInfo beatmapSet)
    {
        return !MinecraftInstanceCatalog.IsMinecraftInstanceSet(beatmapSet);
    }

    private static bool SoloSongSelectEditPrefix(BeatmapInfo beatmap)
    {
        return !MinecraftInstanceCatalog.IsMinecraftInstance(beatmap);
    }

    private static bool SoloGetForwardActionsPrefix(SoloSongSelect __instance, BeatmapInfo beatmap,
        ref IEnumerable<OsuMenuItem> __result)
    {
        if (!MinecraftInstanceCatalog.TryGetInstance(beatmap, out var descriptor))
            return true;

        __result = CreateInstanceMenuItems(__instance, beatmap, descriptor);
        return false;
    }

    private static IEnumerable<OsuMenuItem> CreateInstanceMenuItems(SoloSongSelect soloSongSelect, BeatmapInfo beatmap,
        MinecraftInstanceDescriptor descriptor)
    {
        yield return new OsuMenuItem(ButtonSystemStrings.Play.ToSentence(), MenuItemType.Highlighted,
            () => InvokeSelectAndStart(soloSongSelect, beatmap))
        {
            Icon = FontAwesome.Solid.Play
        };

        yield return new OsuMenuItem("打开实例目录", MenuItemType.Standard, () => OpenInstanceFolder(descriptor))
        {
            Icon = FontAwesome.Solid.FolderOpen
        };
    }

    private static bool PanelBeatmapSetContextMenuPrefix(PanelBeatmapSet __instance, ref MenuItem[] __result)
    {
        if (_panelSetItemProp.GetValue(__instance) is not CarouselItem item)
            return true;

        if (item.Model is not GroupedBeatmapSet groupedSet ||
            !MinecraftInstanceCatalog.TryGetInstanceBySet(groupedSet.BeatmapSet, out var descriptor))
            return true;

        var items = new List<MenuItem>();

        if (__instance.Expanded.Value)
        {
            if (_panelSetSongSelectField.GetValue(__instance) is SoloSongSelect soloSongSelect)
                items.Add(new OsuMenuItem(ButtonSystemStrings.Play.ToSentence(), MenuItemType.Highlighted,
                    () => InvokeSelectAndStart(soloSongSelect, descriptor.BeatmapInfo))
                {
                    Icon = FontAwesome.Solid.Play
                });
        }
        else
        {
            items.Add(new OsuMenuItem(WebCommonStrings.ButtonsExpand.ToSentence(), MenuItemType.Highlighted,
                () => __instance.TriggerClick()));
        }

        items.Add(new OsuMenuItem("打开实例目录", MenuItemType.Standard, () => OpenInstanceFolder(descriptor))
        {
            Icon = FontAwesome.Solid.FolderOpen
        });

        __result = items.ToArray();
        return false;
    }

    private static bool FooterButtonOptionsBeatmapChangedPrefix(FooterButtonOptions __instance)
    {
        if (_footerWorkingBeatmapProp.GetValue(__instance) is not IBindable<WorkingBeatmap> workingBeatmap)
            return true;

        if (workingBeatmap.IsDefault || !MinecraftInstanceCatalog.IsMinecraftInstance(workingBeatmap.Value.BeatmapInfo))
            return true;

        __instance.HidePopover();
        __instance.Enabled.Value = true;
        return false;
    }

    private static bool FooterButtonOptionsGetPopoverPrefix(FooterButtonOptions __instance, ref Popover __result)
    {
        if (_footerWorkingBeatmapProp.GetValue(__instance) is not IBindable<WorkingBeatmap> workingBeatmap)
            return true;

        if (workingBeatmap.IsDefault || !MinecraftInstanceCatalog.IsMinecraftInstance(workingBeatmap.Value.BeatmapInfo))
            return true;

        if (_footerColourProviderProp.GetValue(__instance) is not OverlayColourProvider colourProvider)
            return true;

        var songSelect = _footerSongSelectProp.GetValue(__instance) as ISongSelect;
        __result = new FooterButtonOptions.Popover(__instance, workingBeatmap.Value.BeatmapInfo)
        {
            ColourProvider = colourProvider,
            SongSelect = songSelect
        };
        return false;
    }

    private static void InvokeSelectAndStart(SoloSongSelect soloSongSelect, BeatmapInfo beatmap)
    {
        Action onStart = () => _soloOnStartMethod.Invoke(soloSongSelect, null);
        _songSelectAndRunMethod.Invoke(soloSongSelect, new object[] { beatmap, onStart });
    }

    private static void OpenInstanceFolder(MinecraftInstanceDescriptor descriptor)
    {
        try
        {
            if (Directory.Exists(descriptor.InstanceDirectory))
                Process.Start(new ProcessStartInfo
                {
                    FileName = descriptor.InstanceDirectory,
                    UseShellExecute = true
                });
        }
        catch
        {
        }
    }

    private sealed class CarouselState
    {
        public bool ForceClearPanelsOnNextFilter;
        public bool IsMinecraftMode;
        public bool NeedsRescan;
    }

    private sealed class SongSelectState
    {
        public WorkingBeatmap? LastNonMinecraftBeatmap;
    }
}