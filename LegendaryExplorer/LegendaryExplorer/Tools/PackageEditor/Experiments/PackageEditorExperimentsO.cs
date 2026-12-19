using LegendaryExplorer.Dialogs;
using LegendaryExplorer.Tools.TlkManagerNS;
using LegendaryExplorerCore.Dialogue;
using LegendaryExplorerCore.GameFilesystem;
using LegendaryExplorerCore.Gammtek.Extensions.Collections.Generic;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.Kismet;
using LegendaryExplorerCore.Misc;
using LegendaryExplorerCore.Matinee;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Packages.CloningImportingAndRelinking;
using LegendaryExplorerCore.SharpDX;
using LegendaryExplorerCore.Textures;
using LegendaryExplorerCore.TLK.ME1;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using LegendaryExplorerCore.Unreal.ObjectInfo;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reactive;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LegendaryExplorer.SharedUI;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using Microsoft.WindowsAPICodePack.Dialogs;
using Microsoft.WindowsAPICodePack.Taskbar;
using ME3Tweaks.Wwiser.Model.Action;
using static LegendaryExplorer.Misc.ExperimentsTools.PackageAutomations;
using static LegendaryExplorer.Misc.ExperimentsTools.SequenceAutomations;
using static LegendaryExplorer.Misc.ExperimentsTools.SharedMethods;
using UnrealTexture2D = LegendaryExplorerCore.Unreal.Classes.Texture2D;
using UnrealTexture2DMipInfo = LegendaryExplorerCore.Unreal.Classes.Texture2DMipInfo;

namespace LegendaryExplorer.Tools.PackageEditor.Experiments
{
    /// <summary>
    /// Class for 'Others' package experiments who aren't main devs
    /// </summary>
    static class PackageEditorExperimentsO
    {
        private readonly record struct SceneOffsetState(Vector3 Pivot, Vector3 Translation, float DeltaYawDegrees, float SinYaw, float CosYaw);
        private static SceneOffsetState? _savedSceneOffset;

        private sealed class MemoryCoverageAnalysisResult
        {
            public ExportEntry ExistingReferencer { get; init; }
            public List<ExportEntry> CandidateExports { get; init; }
            public Dictionary<int, ExportEntry> ExportsByUIndex { get; init; }
            public Dictionary<int, HashSet<int>> Adjacency { get; init; }
            public HashSet<int> CoveredByExisting { get; init; }
            public HashSet<int> CoveredByWorldPersistent { get; init; }
            public HashSet<int> Uncovered { get; init; }
            public HashSet<int> WorldPersistentSeeds { get; init; }
            public bool HasWorldPersistentCoverageSource { get; init; }
            public List<ObjectReferencerCoverageNode> RootNodes { get; init; }
            public string EarlyExitMessage { get; init; }
            public MessageBoxImage EarlyExitIcon { get; init; } = MessageBoxImage.Information;
        }

        private sealed class KismetShortLinkIssue
        {
            public int ExportNumber { get; init; }
            public string ExportPath { get; init; }
            public string ClassName { get; init; }
            public int? ExplicitInputCount { get; init; }
            public int? DefaultInputCount { get; init; }
            public int? ExplicitOutputCount { get; init; }
            public int? DefaultOutputCount { get; init; }

            public string BuildIssueSummary()
            {
                List<string> issues = [];
                if (ExplicitInputCount.HasValue && DefaultInputCount.HasValue && ExplicitInputCount.Value < DefaultInputCount.Value)
                {
                    issues.Add($"InputLinks {ExplicitInputCount.Value}/{DefaultInputCount.Value}");
                }

                if (ExplicitOutputCount.HasValue && DefaultOutputCount.HasValue && ExplicitOutputCount.Value < DefaultOutputCount.Value)
                {
                    issues.Add($"OutputLinks {ExplicitOutputCount.Value}/{DefaultOutputCount.Value}");
                }

                return string.Join(", ", issues);
            }
        }

        internal sealed class LightInitializationListItem : CheckedListItem
        {
            public bool IsInitialized { get; init; }
        }

        public static void TurnOffStaticLighting(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            const string title = "turn off static lighting";
            IMEPackage package = pew.Pcc;
            List<CheckedListItem> items = BuildStaticLightingItems(package);
            if (items.Count == 0)
            {
                MessageBox.Show(pew, "No lights without the Dynamic lighting channel were found in this package.",
                    title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new CheckedListDialog(items, title,
                $"Found {items.Count} light component(s) without the Dynamic lighting channel in {package.FileNameNoExtension}, including collection members.\n"
                + "Channel values include inherited/default settings. Double-click a row to inspect its light component while this window stays open.\n"
                + "Add or update bEnabled = false for checked lights. Unchecked lights will remain unchanged.",
                pew, "Turn Off Selected")
            {
                Width = 1100,
                Height = 600
            };
            dialog.DoubleClickItemHandler = item =>
            {
                if (pew.Pcc == package && item?.Tag is ExportEntry export
                    && package.GetEntry(export.UIndex) == export)
                {
                    pew.GoToNumber(export.UIndex);
                    pew.Activate();
                }
            };
            dialog.Closed += (_, _) =>
            {
                if (!dialog.IsAccepted)
                {
                    return;
                }
                if (pew.Pcc != package)
                {
                    MessageBox.Show(pew, "The open package has changed. Run the experiment again for the current package.",
                        title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var selectedItems = dialog.GetSelectedItems();
                using var cache = new PackageCache(title);
                int changedCount = 0;
                List<EntryStringPair> failures = [];
                foreach (var item in selectedItems)
                {
                    if (item.Tag is not ExportEntry export)
                    {
                        continue;
                    }
                    try
                    {
                        if (DisableStaticLight(export, cache))
                        {
                            changedCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Add(new EntryStringPair(export, $"[{export.UIndex}] {export.InstancedFullPath}: {ex.Message}"));
                    }
                }

                string summary = $"Selected: {selectedItems.Count}. Disabled: {changedCount}.\n"
                    + $"Already explicitly disabled, now dynamic, or no longer eligible: {selectedItems.Count - changedCount - failures.Count}.";
                if (changedCount > 0)
                {
                    summary += "\n\nRemember to save the package.";
                }
                if (failures.Count > 0)
                {
                    new ListDialog(failures, title, $"{summary}\nFailed: {failures.Count}.", pew, 1000, 500).Show();
                }
                else
                {
                    MessageBox.Show(pew, summary, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };
            dialog.Show();
        }

        internal static List<CheckedListItem> BuildStaticLightingItems(IMEPackage package)
        {
            using var cache = new PackageCache("turn off static lighting");
            List<CheckedListItem> items = [];
            foreach (ExportEntry light in package.Exports.Where(IsLightExperimentCandidate))
            {
                var effective = EffectiveLightingProperties.Read(light, cache);
                if (HasDynamicLighting(effective))
                {
                    continue;
                }

                bool enabled = effective.GetProp<BoolProperty>("bEnabled") is not { Value: false };
                string displayName = $"{BuildActorSelectionDisplayName(light)} ({light.ClassName}) | Dynamic: False | bEnabled: {enabled}";
                if (light.Parent is ExportEntry owner)
                {
                    displayName += owner.IsA("StaticLightCollectionActor") ? " | Static lighting collection" : " | Outside static lighting collection";
                    displayName += $" | Owner: {BuildActorSelectionDisplayName(owner)}";
                }
                else
                {
                    displayName += " | Outside static lighting collection";
                }
                items.Add(new CheckedListItem { DisplayName = displayName, IsSelected = true, Tag = light });
            }
            return items;
        }

        internal static bool DisableStaticLight(ExportEntry light, PackageCache cache)
        {
            if (light.FileRef.GetEntry(light.UIndex) != light || !IsLightExperimentCandidate(light))
            {
                return false;
            }
            // A light may have acquired the Dynamic channel while the modeless list was open.
            if (HasDynamicLighting(EffectiveLightingProperties.Read(light, cache)))
            {
                return false;
            }
            var properties = light.GetProperties();
            if (properties.GetProp<BoolProperty>("bEnabled") is { Value: false })
            {
                return false;
            }
            properties.AddOrReplaceProp(new BoolProperty(false, "bEnabled"));
            light.WriteProperties(properties);
            return true;
        }

        private static bool HasDynamicLighting(PropertyCollection properties)
            => (LightingChannels.FromProperty(properties.GetProp<StructProperty>("LightingChannels"), LightingChannels.LightDefault,
                isInitialized: true, LightingChannels.LightDefault).Channels & LightingChannels.DynamicBit) != 0;

        public static void CheckInitializedLights(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            const string title = "check bInitialized Lights";
            IMEPackage package = pew.Pcc;
            List<CheckedListItem> items = BuildLightInitializationItems(package);
            if (items.Count == 0)
            {
                MessageBox.Show(pew, "No light component exports were found in this package.", title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new CheckedListDialog(items, title,
                $"Found {items.Count} light component(s) in {package.FileNameNoExtension}, including lights in static lighting collections.\n"
                + "Shows LightingChannels.bInitialized, including inherited/default values.\n"
                + "Changing Show selects matching lights and unchecks the rest. Select All affects only visible rows.\n"
                + "Double-click a row to inspect its light component while this window stays open.\n"
                + "Set LightingChannels.bInitialized to true for checked lights. Unchecked lights will remain unchanged.",
                pew, "Set Selected to True", filters: CreateLightInitializationFilters())
            {
                Width = 1100,
                Height = 600
            };
            dialog.DoubleClickItemHandler = item =>
            {
                if (pew.Pcc == package && item?.Tag is ExportEntry export
                    && package.GetEntry(export.UIndex) == export)
                {
                    pew.GoToNumber(export.UIndex);
                    pew.Activate();
                }
            };
            dialog.Closed += (_, _) =>
            {
                if (!dialog.IsAccepted)
                {
                    return;
                }
                if (pew.Pcc != package)
                {
                    MessageBox.Show(pew, "The open package has changed. Run the experiment again for the current package.",
                        title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var selectedItems = dialog.GetSelectedItems();
                int changedCount = 0;
                List<EntryStringPair> failures = [];
                foreach (var item in selectedItems)
                {
                    if (item.Tag is not ExportEntry export)
                    {
                        continue;
                    }
                    try
                    {
                        if (InitializeLight(export))
                        {
                            changedCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Add(new EntryStringPair(export, $"[{export.UIndex}] {export.InstancedFullPath}: {ex.Message}"));
                    }
                }

                string summary = $"Selected: {selectedItems.Count}. Updated: {changedCount}. "
                    + $"Already explicitly true or no longer eligible: {selectedItems.Count - changedCount - failures.Count}.";
                if (changedCount > 0)
                {
                    summary += "\n\nRemember to save the package.";
                }
                if (failures.Count > 0)
                {
                    new ListDialog(failures, title, $"{summary}\nFailed: {failures.Count}.", pew, 1000, 500).Show();
                }
                else
                {
                    MessageBox.Show(pew, summary, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };
            dialog.Show();
        }

        internal static List<CheckedListFilter> CreateLightInitializationFilters() =>
        [
            new("All", _ => true),
            new("True only", item => item is LightInitializationListItem { IsInitialized: true }),
            new("False only", item => item is LightInitializationListItem { IsInitialized: false })
        ];

        internal static List<CheckedListItem> BuildLightInitializationItems(IMEPackage package)
        {
            using var cache = new PackageCache("check bInitialized Lights");
            List<CheckedListItem> items = [];
            // Enumerating components directly includes collection members and standalone lights exactly once.
            foreach (ExportEntry light in package.Exports.Where(IsLightExperimentCandidate))
            {
                var explicitFlag = light.GetProperty<StructProperty>("LightingChannels")?.GetProp<BoolProperty>("bInitialized");
                bool initialized = explicitFlag?.Value
                    ?? EffectiveLightingProperties.Read(light, cache).GetProp<StructProperty>("LightingChannels")?.GetProp<BoolProperty>("bInitialized")?.Value
                    ?? true; // Match LightSettings.Read's LightComponent default when no serialized flag can be resolved.
                string displayName = $"{BuildActorSelectionDisplayName(light)} ({light.ClassName}) | LightingChannels.bInitialized: {initialized}";
                if (explicitFlag is null)
                {
                    displayName += " (inherited/default)";
                }
                if (light.Parent is ExportEntry owner)
                {
                    displayName += owner.IsA("StaticLightCollectionActor") ? " | Static lighting collection" : " | Outside static lighting collection";
                    displayName += $" | Owner: {BuildActorSelectionDisplayName(owner)}";
                }
                else
                {
                    displayName += " | Outside static lighting collection";
                }
                items.Add(new LightInitializationListItem
                {
                    DisplayName = displayName, IsInitialized = initialized, IsSelected = true, Tag = light
                });
            }
            return items;
        }

        internal static bool InitializeLight(ExportEntry light)
        {
            if (light.FileRef.GetEntry(light.UIndex) != light || !IsLightExperimentCandidate(light))
            {
                return false;
            }

            // Only edit the instance's flag; preserve its other channel settings, properties and binary.
            var properties = light.GetProperties();
            if (!SetLightingChannelsInitialized(properties))
            {
                return false;
            }
            light.WriteProperties(properties);
            return true;
        }

        private static bool SetLightingChannelsInitialized(PropertyCollection properties)
        {
            var channels = properties.GetProp<StructProperty>("LightingChannels");
            if (channels?.GetProp<BoolProperty>("bInitialized") is { Value: true })
            {
                return false;
            }
            if (channels is null)
            {
                channels = new StructProperty("LightingChannelContainer", new PropertyCollection(), "LightingChannels");
                properties.Add(channels);
            }
            channels.Properties.AddOrReplaceProp(new BoolProperty(true, "bInitialized"));
            return true;
        }

        private static bool IsLightExperimentCandidate(ExportEntry export)
            => !export.IsDefaultObject && export.IsA("LightComponent");

        public static void StripLightmapsAndPrepForLightingBake(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            const string title = "strip lightmaps and prep for lighting bake";
            IMEPackage package = pew.Pcc;
            List<CheckedListItem> items = BuildPrecomputedShadowItems(package);
            if (items.Count == 0)
            {
                MessageBox.Show(pew,
                    "No StaticMeshComponent or SkeletalMeshComponent exports with an explicit bUsePrecomputedShadows property were found in this package.",
                    title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var actions = CreateLightingBakeOptions();
            var dialog = new CheckedListDialog(items, title,
                $"Found {items.Count} mesh component(s) in {package.FileNameNoExtension}.\n"
                + "Double-click a row to inspect its export while this window stays open.\n"
                + "Changing Show selects matching components and unchecks the rest. Select All affects only visible rows.\n"
                + "Choose any combination of actions below. Each unchecked action leaves its corresponding property unchanged.\n"
                + "Unchecked components will remain unchanged.",
                pew, "Apply to Selected", filters: CreatePrecomputedShadowFilters(),
                options: [actions.StripLightmaps, actions.EnablePrecomputedShadows, actions.SetLightmapOverride,
                    actions.SetLightmapResolution, actions.InitializeLightingChannels])
            {
                Width = 1100,
                Height = 600
            };
            dialog.DoubleClickItemHandler = item =>
            {
                if (pew.Pcc == package && item?.Tag is ExportEntry export
                    && package.GetEntry(export.UIndex) == export)
                {
                    pew.GoToNumber(export.UIndex);
                    pew.Activate();
                }
            };
            dialog.Closed += (_, _) =>
            {
                if (!dialog.IsAccepted)
                {
                    return;
                }

                // The modeless dialog allows the editor to load a different package during review.
                if (pew.Pcc != package)
                {
                    MessageBox.Show(pew, "The open package has changed. Run the experiment again for the current package.",
                        title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                var selectedItems = dialog.GetSelectedItems();
                int changedCount = 0;
                int shadowsEnabledCount = 0;
                int lightmapsStrippedCount = 0;
                int resolutionsOverriddenCount = 0;
                int lightingChannelsInitializedCount = 0;
                List<EntryStringPair> failures = [];
                foreach (var item in selectedItems)
                {
                    if (item.Tag is not ExportEntry export)
                    {
                        continue;
                    }

                    try
                    {
                        var result = PrepareMeshComponentForLightingBake(export,
                            stripLightmaps: actions.StripLightmaps.IsChecked,
                            enablePrecomputedShadows: actions.EnablePrecomputedShadows.IsChecked,
                            lightMapResolution: actions.SetLightmapResolution.IsChecked ? actions.SetLightmapResolution.IntegerValue : null,
                            overrideLightMapRes: actions.SetLightmapOverride.IsChecked ? actions.SetLightmapOverride.BooleanValue : null,
                            initializeLightingChannels: actions.InitializeLightingChannels.IsChecked);
                        if (result.ShadowsEnabled || result.LightmapStripped || result.ResolutionOverridden || result.LightingChannelsInitialized)
                        {
                            changedCount++;
                        }
                        if (result.ShadowsEnabled)
                        {
                            shadowsEnabledCount++;
                        }
                        if (result.LightmapStripped)
                        {
                            lightmapsStrippedCount++;
                        }
                        if (result.ResolutionOverridden)
                        {
                            resolutionsOverriddenCount++;
                        }
                        if (result.LightingChannelsInitialized)
                        {
                            lightingChannelsInitializedCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Add(new EntryStringPair(export, $"[{export.UIndex}] {export.InstancedFullPath}: {ex.Message}"));
                    }
                }

                string summary = $"Selected: {selectedItems.Count}. Changed: {changedCount}.\n"
                    + $"bUsePrecomputedShadows changed to true: {shadowsEnabledCount}. Components with lightmaps stripped: {lightmapsStrippedCount}.\n"
                    + $"Components with lightmap override flag or resolution updated: {resolutionsOverriddenCount}.\n"
                    + $"LightingChannels.bInitialized set to true: {lightingChannelsInitializedCount}.\n"
                    + $"No change needed or no longer eligible: {selectedItems.Count - changedCount - failures.Count}.";
                if (changedCount > 0)
                {
                    summary += "\n\nRemember to save the package.";
                }

                if (failures.Count > 0)
                {
                    new ListDialog(failures, title, $"{summary}\nFailed: {failures.Count}.", pew, 1000, 500).Show();
                }
                else
                {
                    MessageBox.Show(pew, summary, title, MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };
            dialog.Show();
        }

        internal static (CheckedListOption StripLightmaps, CheckedListOption EnablePrecomputedShadows,
            CheckedListOption SetLightmapOverride, CheckedListOption SetLightmapResolution,
            CheckedListOption InitializeLightingChannels) CreateLightingBakeOptions()
            => (new() { DisplayName = "Strip lightmaps" }, new() { DisplayName = "Set bUsePrecomputedShadows to true" },
                new() { DisplayName = "Set bOverrideLightMapRes", IsChecked = false, HasBooleanValue = true },
                new() { DisplayName = "Set OverriddenLightMapRes", IsChecked = false, HasIntegerValue = true, IntegerValue = 128 },
                new() { DisplayName = "Set LightingChannels.bInitialized to true", IsChecked = false });

        internal static List<CheckedListFilter> CreatePrecomputedShadowFilters() =>
        [
            new("All", _ => true),
            new("True only", item => item.Tag is ExportEntry export
                && export.GetProperty<BoolProperty>("bUsePrecomputedShadows")?.Value == true),
            new("False only", item => item.Tag is ExportEntry export
                && export.GetProperty<BoolProperty>("bUsePrecomputedShadows")?.Value == false)
        ];

        internal static List<CheckedListItem> BuildPrecomputedShadowItems(IMEPackage package)
        {
            List<CheckedListItem> items = [];
            foreach (ExportEntry export in package.Exports)
            {
                if (!IsPrecomputedShadowMeshComponent(export)
                    || export.GetProperty<BoolProperty>("bUsePrecomputedShadows") is not { } property)
                {
                    continue;
                }

                string displayName = $"{BuildActorSelectionDisplayName(export)} ({export.ClassName}) | bUsePrecomputedShadows: {property.Value}";
                // Tags usually belong to the actor rather than its mesh component.
                for (IEntry parent = export.Parent; parent is not null; parent = parent.Parent)
                {
                    if (parent is not ExportEntry owner || !owner.IsA("Actor"))
                    {
                        continue;
                    }

                    string tag = GetTagOrUniqueTagValue(owner, "Tag", "m_Tag");
                    string uniqueTag = GetTagOrUniqueTagValue(owner, "UniqueTag", "m_UniqueTag");
                    if (!string.IsNullOrWhiteSpace(tag))
                    {
                        displayName += $" | Owner Tag: {tag}";
                    }
                    if (!string.IsNullOrWhiteSpace(uniqueTag))
                    {
                        displayName += $" | Owner UniqueTag: {uniqueTag}";
                    }
                    break;
                }

                items.Add(new CheckedListItem { DisplayName = displayName, IsSelected = true, Tag = export });
            }
            return items;
        }

        internal static (bool ShadowsEnabled, bool LightmapStripped, bool ResolutionOverridden, bool LightingChannelsInitialized) PrepareMeshComponentForLightingBake(ExportEntry export,
            bool stripLightmaps = true, bool enablePrecomputedShadows = true, int? lightMapResolution = null,
            bool? overrideLightMapRes = null, bool initializeLightingChannels = false)
        {
            if (lightMapResolution < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(lightMapResolution), "Lightmap resolution must be zero or greater.");
            }
            if (!stripLightmaps && !enablePrecomputedShadows && lightMapResolution is null && overrideLightMapRes is null && !initializeLightingChannels)
            {
                return default;
            }
            // Re-read properties so edits made while reviewing the list are preserved.
            if (export.FileRef.GetEntry(export.UIndex) != export || !IsPrecomputedShadowMeshComponent(export))
            {
                return default;
            }

            var properties = export.GetProperties();
            if (properties.GetProp<BoolProperty>("bUsePrecomputedShadows") is not { } property)
            {
                return default;
            }

            bool shadowsEnabled = enablePrecomputedShadows && !property.Value;
            bool overrideFlagChanged = overrideLightMapRes.HasValue
                && (properties.GetProp<Property>("bOverrideLightMapRes") as BoolProperty)?.Value != overrideLightMapRes.Value;
            bool resolutionChanged = lightMapResolution.HasValue
                && (properties.GetProp<Property>("OverriddenLightMapRes") as IntProperty)?.Value != lightMapResolution.Value;
            bool resolutionOverridden = overrideFlagChanged || resolutionChanged;
            bool lightmapStripped = false;
            StaticMeshComponent mesh = null;
            // The original strip experiment applies to static mesh LOD lightmaps, not skeletal mesh binary.
            if (stripLightmaps && !export.IsDefaultObject && export.IsA("StaticMeshComponent"))
            {
                mesh = ObjectBinary.From<StaticMeshComponent>(export);
                lightmapStripped = PackageEditorExperimentsM.StripComponentLightmaps(mesh);
            }

            bool lightingChannelsInitialized = initializeLightingChannels && SetLightingChannelsInitialized(properties);
            if (!shadowsEnabled && !lightmapStripped && !resolutionOverridden && !lightingChannelsInitialized)
            {
                return default;
            }

            if (shadowsEnabled)
            {
                property.Value = true;
            }
            if (overrideFlagChanged)
            {
                properties.AddOrReplaceProp(new BoolProperty(overrideLightMapRes.Value, "bOverrideLightMapRes"));
            }
            if (resolutionChanged)
            {
                properties.AddOrReplaceProp(new IntProperty(lightMapResolution.Value, "OverriddenLightMapRes"));
            }
            // Commit together so a lightmap parsing/serialization failure cannot leave a partial property edit.
            if (lightmapStripped)
            {
                export.WritePropertiesAndBinary(properties, mesh);
            }
            else
            {
                export.WriteProperties(properties);
            }
            return (shadowsEnabled, lightmapStripped, resolutionOverridden, lightingChannelsInitialized);
        }

        private static bool IsPrecomputedShadowMeshComponent(ExportEntry export)
            => export.IsA("StaticMeshComponent") || export.IsA("SkeletalMeshComponent");

        public static void FindClosestLights(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            Vector3 defaultPosition = Vector3.Zero;
            if (pew.TryGetSelectedExport(out ExportEntry selectedExport)
                && TryGetReferencePosition(selectedExport, out Vector3 selectedPosition))
            {
                defaultPosition = selectedPosition;
            }

            if (!ClosestLightsPromptDialog.Prompt(pew, defaultPosition, 10, out Vector3 target, out int lightCount))
            {
                return;
            }
            HashSet<int> persistentActorIds = GetPersistentLevelActorIds(pew.Pcc);

            List<EntryStringPair> closestLights = pew.Pcc.Exports
                .Where(exp => exp.IsA("LightComponent"))
                .Select(exp => TryCreateClosestLightResult(exp, target, persistentActorIds))
                .Where(result => result is not null)
                .OrderBy(result => result.DistanceSquared)
                .Take(lightCount)
                .Select(result => result.ToEntryStringPair())
                .ToList();

            if (closestLights.Count == 0)
            {
                MessageBox.Show(pew, "No placed lights were found in this package.", "Find Closest Lights", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new ListDialog(closestLights, "Closest Lights",
                $"Closest lights to ({target.X:F2}, {target.Y:F2}, {target.Z:F2})",
                pew, 900, 500)
            {
                DoubleClickEntryHandler = entryItem =>
                {
                    if (entryItem?.Entry is IEntry entryToSelect)
                    {
                        pew.GoToNumber(entryToSelect.UIndex);
                        pew.Activate();
                    }
                }
            };
            dlg.Show();
        }

        public static void ScanKismetLinksShorterThanClassDefault(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            IMEPackage pcc = pew.Pcc;
            var unresolvedClasses = new HashSet<string>(StringComparer.Ordinal);
            List<KismetShortLinkIssue> issues = AnalyzePackageForShortKismetLinks(pcc, unresolvedClasses);
            List<EntryStringPair> findings = issues
                .Select(issue => new EntryStringPair(pcc.GetEntry(issue.ExportNumber),
                    $"#{issue.ExportNumber} {issue.ExportPath} ({issue.ClassName}) - {issue.BuildIssueSummary()}"))
                .OrderBy(x => (x.Entry as IEntry)?.UIndex ?? int.MaxValue)
                .ToList();

            if (findings.Count == 0)
            {
                string unresolvedSuffix = unresolvedClasses.Count > 0
                    ? $"\n\nSkipped {unresolvedClasses.Count} classes where default links could not be resolved."
                    : "";
                MessageBox.Show(pew,
                    $"No exports were found with explicit InputLinks/OutputLinks shorter than class defaults.{unresolvedSuffix}",
                    "Scan Kismet Links Shorter Than Class Default",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string subtitle = $"Found {findings.Count} possible issues in {pcc.FileNameNoExtension}";
            if (unresolvedClasses.Count > 0)
            {
                subtitle += $" (skipped {unresolvedClasses.Count} unresolved class defaults)";
            }

            var dlg = new ListDialog(findings,
                "Kismet links shorter than class default",
                subtitle,
                pew,
                1100,
                600)
            {
                DoubleClickEntryHandler = entryItem =>
                {
                    if (entryItem?.Entry is IEntry entryToSelect)
                    {
                        pew.GoToNumber(entryToSelect.UIndex);
                        pew.Activate();
                    }
                }
            };
            dlg.Show();
        }

        public static async void ScanFolderForKismetLinksShorterThanClassDefault(PackageEditorWindow pew)
        {
            if (pew is null)
            {
                return;
            }

            var folderDialog = new CommonOpenFileDialog("Select folder to scan")
            {
                IsFolderPicker = true,
                EnsurePathExists = true,
                Multiselect = false
            };

            if (folderDialog.ShowDialog(pew) != CommonFileDialogResult.Ok || string.IsNullOrWhiteSpace(folderDialog.FileName))
            {
                return;
            }

            string rootPath = folderDialog.FileName;
            List<string> packageFiles;
            try
            {
                packageFiles = Directory
                    .EnumerateFiles(rootPath, "*.pcc", SearchOption.AllDirectories)
                    .ToList();
            }
            catch (Exception ex)
            {
                MessageBox.Show(pew,
                    $"Could not enumerate .pcc files in the selected folder.\n\n{ex.Message}",
                    "Scan Folder for Short Kismet Links", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (!packageFiles.Any())
            {
                MessageBox.Show(pew,
                    "No .pcc files were found in the selected folder.",
                    "Scan Folder for Short Kismet Links", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                pew.IsBusy = true;
                pew.BusyText = $"Scanning Kismet links: 0/{packageFiles.Count} (0%)";
                TaskbarHelper.SetProgressState(TaskbarProgressBarState.Normal);
                TaskbarHelper.SetProgress(0, packageFiles.Count);

                (int scannedPackages, int skippedFiles, int totalIssues, int unresolvedClassTotal, List<string> findings) results =
                    await Task.Run(() =>
                    {
                        int scannedPackages = 0;
                        int skippedFiles = 0;
                        int totalIssues = 0;
                        int unresolvedClassTotal = 0;
                        List<string> findings = [];

                        for (int i = 0; i < packageFiles.Count; i++)
                        {
                            string filePath = packageFiles[i];

                            try
                            {
                                using IMEPackage package = MEPackageHandler.OpenMEPackage(filePath, forceLoadFromDisk: true);
                                scannedPackages++;

                                var unresolvedClasses = new HashSet<string>(StringComparer.Ordinal);
                                List<KismetShortLinkIssue> issues = AnalyzePackageForShortKismetLinks(package, unresolvedClasses)
                                    .OrderBy(x => x.ExportNumber)
                                    .ToList();

                                unresolvedClassTotal += unresolvedClasses.Count;
                                totalIssues += issues.Count;

                                findings.AddRange(issues.Select(issue =>
                                    $"{filePath} | #{issue.ExportNumber} {issue.ExportPath} ({issue.ClassName}) - {issue.BuildIssueSummary()}"));
                            }
                            catch
                            {
                                skippedFiles++;
                            }

                            int completed = i + 1;
                            int percent = (int)((completed / (double)packageFiles.Count) * 100);
                            pew.Dispatcher.Invoke(() =>
                            {
                                pew.BusyText = $"Scanning Kismet links: {completed}/{packageFiles.Count} ({percent}%)";
                                TaskbarHelper.SetProgress(completed, packageFiles.Count);
                            }, DispatcherPriority.Background);
                        }

                        return (scannedPackages, skippedFiles, totalIssues, unresolvedClassTotal, findings);
                    });

                if (!results.findings.Any())
                {
                    MessageBox.Show(pew,
                        $"Scanned {results.scannedPackages} .pcc file(s). No exports were found with explicit InputLinks/OutputLinks shorter than class defaults. Skipped {results.skippedFiles} file(s).",
                        "Scan Folder for Short Kismet Links", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                string subtitle = $"Found {results.totalIssues} possible issue(s) in {results.scannedPackages} scanned .pcc file(s). Skipped {results.skippedFiles} file(s).";
                if (results.unresolvedClassTotal > 0)
                {
                    subtitle += $" Skipped {results.unresolvedClassTotal} unresolved class default lookup(s).";
                }

                ListDialog dialog = new(results.findings,
                    "Folder scan: Kismet links shorter than class default",
                    subtitle,
                    pew, 1700, 700);
                dialog.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(pew,
                    $"Folder scan failed.\n\n{ex.Message}",
                    "Scan Folder for Short Kismet Links", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                pew.IsBusy = false;
                pew.BusyText = "";
                TaskbarHelper.SetProgressState(TaskbarProgressBarState.NoProgress);
            }
        }

        private static List<KismetShortLinkIssue> AnalyzePackageForShortKismetLinks(IMEPackage pcc, HashSet<string> unresolvedClasses)
        {
            var defaultLinkCountCache = new Dictionary<string, (int? InputCount, int? OutputCount)?>(StringComparer.Ordinal);
            var classDefaultsPackageCache = new PackageCache();
            List<KismetShortLinkIssue> issues = [];

            foreach (ExportEntry export in pcc.Exports.Where(x => x.IsA("SequenceOp")))
            {
                PropertyCollection props = export.GetProperties();
                ArrayProperty<StructProperty> explicitInputLinks = props.GetProp<ArrayProperty<StructProperty>>("InputLinks");
                ArrayProperty<StructProperty> explicitOutputLinks = props.GetProp<ArrayProperty<StructProperty>>("OutputLinks");

                if (explicitInputLinks is null && explicitOutputLinks is null)
                {
                    continue;
                }

                if (!TryGetDefaultLinkCounts(pcc, export.ClassName, defaultLinkCountCache, classDefaultsPackageCache, out var defaultCounts))
                {
                    unresolvedClasses.Add(export.ClassName);
                    continue;
                }

                bool hasInputIssue = explicitInputLinks is not null
                                     && defaultCounts.InputCount.HasValue
                                     && explicitInputLinks.Count < defaultCounts.InputCount.Value;
                bool hasOutputIssue = explicitOutputLinks is not null
                                      && defaultCounts.OutputCount.HasValue
                                      && explicitOutputLinks.Count < defaultCounts.OutputCount.Value;

                if (!hasInputIssue && !hasOutputIssue)
                {
                    continue;
                }

                issues.Add(new KismetShortLinkIssue
                {
                    ExportNumber = export.UIndex,
                    ExportPath = export.InstancedFullPath,
                    ClassName = export.ClassName,
                    ExplicitInputCount = explicitInputLinks?.Count,
                    DefaultInputCount = defaultCounts.InputCount,
                    ExplicitOutputCount = explicitOutputLinks?.Count,
                    DefaultOutputCount = defaultCounts.OutputCount
                });
            }

            return issues;
        }

        private static bool TryGetDefaultLinkCounts(
            IMEPackage pcc,
            string className,
            Dictionary<string, (int? InputCount, int? OutputCount)?> defaultLinkCountCache,
            PackageCache classDefaultsPackageCache,
            out (int? InputCount, int? OutputCount) defaultCounts)
        {
            if (defaultLinkCountCache.TryGetValue(className, out var cachedCounts))
            {
                if (cachedCounts.HasValue)
                {
                    defaultCounts = cachedCounts.Value;
                    return true;
                }

                defaultCounts = default;
                return false;
            }

            try
            {
                ClassInfo classInfo = GlobalUnrealObjectInfo.GetClassOrStructInfo(pcc.Game, className);
                if (classInfo is null)
                {
                    defaultLinkCountCache[className] = null;
                    defaultCounts = default;
                    return false;
                }

                int? inputCount = null;
                int? outputCount = null;
                while (classInfo is not null && (!inputCount.HasValue || !outputCount.HasValue))
                {
                    if (TryGetClassDefaultsProperties(pcc, classInfo, classDefaultsPackageCache, out PropertyCollection classDefaultProps))
                    {
                        inputCount ??= classDefaultProps.GetProp<ArrayProperty<StructProperty>>("InputLinks")?.Count;
                        outputCount ??= classDefaultProps.GetProp<ArrayProperty<StructProperty>>("OutputLinks")?.Count;
                    }

                    classInfo = classInfo.baseClass is not null
                        && GlobalUnrealObjectInfo.GetClasses(pcc.Game).TryGetValue(classInfo.baseClass, out ClassInfo baseClassInfo)
                        ? baseClassInfo
                        : null;
                }

                defaultCounts = (inputCount, outputCount);

                defaultLinkCountCache[className] = defaultCounts;
                return true;
            }
            catch
            {
                defaultLinkCountCache[className] = null;
                defaultCounts = default;
                return false;
            }
        }

        private static bool TryGetClassDefaultsProperties(IMEPackage targetPackage, ClassInfo classInfo, PackageCache packageCache, out PropertyCollection classDefaultProps)
        {
            classDefaultProps = null;
            string filepath = Path.Combine(MEDirectories.GetBioGamePath(targetPackage.Game), classInfo.pccPath);
            string loadPath = null;
            Stream loadStream = null;

            if (File.Exists(classInfo.pccPath))
            {
                loadPath = classInfo.pccPath;
            }
            else if (classInfo.pccPath == GlobalUnrealObjectInfo.Me3ExplorerCustomNativeAdditionsName)
            {
                loadStream = LegendaryExplorerCoreUtilities.GetCustomAppResourceStream(targetPackage.Game);
            }
            else if (File.Exists(filepath))
            {
                loadPath = filepath;
            }
            else if (targetPackage.Game == MEGame.ME1)
            {
                filepath = Path.Combine(ME1Directory.DefaultGamePath, classInfo.pccPath);
                if (File.Exists(filepath))
                {
                    loadPath = filepath;
                }
            }

            if (loadStream is null && loadPath is null && targetPackage.FilePath != classInfo.pccPath)
            {
                return false;
            }

            IMEPackage importPcc;
            if (loadStream is not null)
            {
                importPcc = MEPackageHandler.OpenMEPackageFromStream(loadStream);
            }
            else if (loadPath is not null)
            {
                packageCache.TryGetCachedPackage(loadPath, true, out importPcc);
            }
            else
            {
                importPcc = targetPackage;
            }

            try
            {
                ExportEntry classExport = importPcc.GetUExport(classInfo.exportIndex);
                UClass classBin = ObjectBinary.From<UClass>(classExport);
                ExportEntry classDefaults = importPcc.GetUExport(classBin.Defaults);
                classDefaultProps = classDefaults.GetProperties();
                return true;
            }
            finally
            {
                if (loadPath is not null && !packageCache.TryGetCachedPackage(loadPath, false, out _))
                {
                    importPcc.Dispose();
                }
                loadStream?.Dispose();
            }
        }

        /// <summary>
        /// Applies a reusable scene offset (translation + yaw rotation around pivot) to the currently selected export.
        /// If no offset exists, or user chooses not to reuse it, a new one is computed from old/new coordinates.
        /// </summary>
        public static void ApplySavedSceneOffsetToSelectedExport(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            if (!pew.TryGetSelectedExport(out ExportEntry selectedExport))
            {
                MessageBox.Show(pew,
                    "Select an export with Location, InterpTrackMove, or BioInterpTrackMove first.",
                    "Apply Saved Scene Offset", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool supportsOffset = TryGetActorLocation(selectedExport, out Vector3 _)
                                  || IsTrackMoveExport(selectedExport);
            if (!supportsOffset)
            {
                MessageBox.Show(pew,
                    "The selected export does not support this operation. Pick an export with Location, InterpTrackMove, or BioInterpTrackMove.",
                    "Apply Saved Scene Offset", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                SceneOffsetState? offsetToApply = _savedSceneOffset;
                if (_savedSceneOffset.HasValue)
                {
                    MessageBoxResult choice = MessageBox.Show(pew,
                        "Reuse the saved offset?\n\nYes = apply saved offset\nNo = enter a new offset\nCancel = abort",
                        "Apply Saved Scene Offset",
                        MessageBoxButton.YesNoCancel,
                        MessageBoxImage.Question);

                    if (choice == MessageBoxResult.Cancel)
                    {
                        return;
                    }

                    if (choice == MessageBoxResult.No)
                    {
                        if (!TryPromptForSceneOffset(pew, selectedExport, out SceneOffsetState newOffset))
                        {
                            return;
                        }

                        _savedSceneOffset = newOffset;
                        offsetToApply = newOffset;
                    }
                }
                else
                {
                    if (!TryPromptForSceneOffset(pew, selectedExport, out SceneOffsetState newOffset))
                    {
                        return;
                    }

                    _savedSceneOffset = newOffset;
                    offsetToApply = newOffset;
                }

                if (!offsetToApply.HasValue)
                {
                    return;
                }

                if (!TryApplyOffsetToExport(selectedExport, offsetToApply.Value))
                {
                    MessageBox.Show(pew,
                        "The selected export does not contain editable Location/track data.",
                        "Apply Saved Scene Offset", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                pew.Pcc.Save();
                MessageBox.Show(pew,
                    $"Applied saved offset to #{selectedExport.UIndex} {selectedExport.InstancedFullPath}.",
                    "Apply Saved Scene Offset", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (FormatException)
            {
                // User cancelled or entered invalid number.
            }
        }

        public static void ResetSavedSceneOffset(PackageEditorWindow pew)
        {
            _savedSceneOffset = null;
            if (pew != null)
            {
                MessageBox.Show(pew,
                    "Saved scene offset reset.",
                    "Apply Saved Scene Offset", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private static bool TryPromptForSceneOffset(PackageEditorWindow pew, ExportEntry selectedExport, out SceneOffsetState offset)
        {
            offset = default;

            Vector3 defaultOldLocation;
            float defaultOldYaw;
            if (TryGetActorLocation(selectedExport, out Vector3 actorLocation))
            {
                defaultOldLocation = actorLocation;
                defaultOldYaw = GetActorYawDegrees(selectedExport);
            }
            else if (TryGetTrackMoveDefaultValues(selectedExport, out Vector3 trackLocation, out float trackYaw))
            {
                defaultOldLocation = trackLocation;
                defaultOldYaw = trackYaw;
            }
            else
            {
                return false;
            }

            string oldXStr = PromptDialog.Prompt(pew, "Enter ORIGINAL X", "Original X", defaultOldLocation.X.ToString("0.###"), true);
            string oldYStr = PromptDialog.Prompt(pew, "Enter ORIGINAL Y", "Original Y", defaultOldLocation.Y.ToString("0.###"), true);
            string oldZStr = PromptDialog.Prompt(pew, "Enter ORIGINAL Z", "Original Z", defaultOldLocation.Z.ToString("0.###"), true);
            string oldYawStr = PromptDialog.Prompt(pew, "Enter ORIGINAL Yaw (degrees)", "Original Yaw", defaultOldYaw.ToString("0.###"), true);

            string newXStr = PromptDialog.Prompt(pew, "Enter NEW X", "New X", defaultOldLocation.X.ToString("0.###"), true);
            string newYStr = PromptDialog.Prompt(pew, "Enter NEW Y", "New Y", defaultOldLocation.Y.ToString("0.###"), true);
            string newZStr = PromptDialog.Prompt(pew, "Enter NEW Z", "New Z", defaultOldLocation.Z.ToString("0.###"), true);
            string newYawStr = PromptDialog.Prompt(pew, "Enter NEW Yaw (degrees)", "New Yaw", defaultOldYaw.ToString("0.###"), true);

            float oldX = float.Parse(oldXStr);
            float oldY = float.Parse(oldYStr);
            float oldZ = float.Parse(oldZStr);
            float oldYaw = float.Parse(oldYawStr);

            float newX = float.Parse(newXStr);
            float newY = float.Parse(newYStr);
            float newZ = float.Parse(newZStr);
            float newYaw = float.Parse(newYawStr);

            Vector3 oldLocation = new(oldX, oldY, oldZ);
            Vector3 translation = new(newX - oldX, newY - oldY, newZ - oldZ);
            float deltaYawDegrees = newYaw - oldYaw;
            float deltaYawRadians = MathF.PI * (deltaYawDegrees / 180f);

            offset = new SceneOffsetState(
                oldLocation,
                translation,
                deltaYawDegrees,
                MathF.Sin(deltaYawRadians),
                MathF.Cos(deltaYawRadians));

            return true;
        }

        private static bool TryApplyOffsetToExport(ExportEntry export, SceneOffsetState offset)
        {
            if (IsTrackMoveExport(export))
            {
                return TryApplyOffsetToTrackMove(export, offset);
            }

            StructProperty locationProp = export.GetProperty<StructProperty>("location") ?? export.GetProperty<StructProperty>("Location");
            if (locationProp == null)
            {
                return false;
            }

            float oldX = locationProp.GetProp<FloatProperty>("X")?.Value ?? 0;
            float oldY = locationProp.GetProp<FloatProperty>("Y")?.Value ?? 0;
            float oldZ = locationProp.GetProp<FloatProperty>("Z")?.Value ?? 0;

            (float rotatedX, float rotatedY) = RotateAroundPivot(oldX, oldY, offset.Pivot.X, offset.Pivot.Y, offset.SinYaw, offset.CosYaw);
            locationProp.Properties.AddOrReplaceProp(new FloatProperty(rotatedX + offset.Translation.X, "X"));
            locationProp.Properties.AddOrReplaceProp(new FloatProperty(rotatedY + offset.Translation.Y, "Y"));
            locationProp.Properties.AddOrReplaceProp(new FloatProperty(oldZ + offset.Translation.Z, "Z"));
            export.WriteProperty(locationProp);

            StructProperty rotationProp = export.GetProperty<StructProperty>("Rotation") ?? export.GetProperty<StructProperty>("rotation");
            if (rotationProp != null)
            {
                int deltaYawUnits = offset.DeltaYawDegrees.DegreesToUnrealRotationUnits();
                (int pitch, int yaw, int roll) = CommonStructs.GetRotator(rotationProp);
                export.WriteProperty(CommonStructs.RotatorProp(new Rotator(pitch, yaw + deltaYawUnits, roll), rotationProp.Name));
            }

            return true;
        }

        private static bool IsTrackMoveExport(ExportEntry export)
        {
            return export?.ClassName is "InterpTrackMove" or "BioInterpTrackMove";
        }

        private static bool TryGetTrackMoveDefaultValues(ExportEntry trackMove, out Vector3 location, out float yawDegrees)
        {
            location = Vector3.Zero;
            yawDegrees = 0;

            if (!IsTrackMoveExport(trackMove))
            {
                return false;
            }

            PropertyCollection props = trackMove.GetProperties();
            var points = props.GetProp<StructProperty>("PosTrack")?.GetProp<ArrayProperty<StructProperty>>("Points");
            if (points == null || points.Count == 0)
            {
                return false;
            }

            StructProperty firstOutVal = points[0].GetProp<StructProperty>("OutVal");
            if (firstOutVal == null)
            {
                return false;
            }

            location = new Vector3(
                firstOutVal.GetProp<FloatProperty>("X")?.Value ?? 0,
                firstOutVal.GetProp<FloatProperty>("Y")?.Value ?? 0,
                firstOutVal.GetProp<FloatProperty>("Z")?.Value ?? 0);

            var eulerPoints = props.GetProp<StructProperty>("EulerTrack")?.GetProp<ArrayProperty<StructProperty>>("Points");
            if (eulerPoints != null && eulerPoints.Count > 0)
            {
                StructProperty firstRot = eulerPoints[0].GetProp<StructProperty>("OutVal");
                yawDegrees = firstRot?.GetProp<FloatProperty>("Z")?.Value ?? 0;
            }

            return true;
        }

        private static bool TryApplyOffsetToTrackMove(ExportEntry trackMove, SceneOffsetState offset)
        {
            PropertyCollection props = trackMove.GetProperties();
            var points = props.GetProp<StructProperty>("PosTrack")?.GetProp<ArrayProperty<StructProperty>>("Points");
            if (points == null)
            {
                return false;
            }

            var eulerPoints = props.GetProp<StructProperty>("EulerTrack")?.GetProp<ArrayProperty<StructProperty>>("Points");
            for (int n = 0; n < points.Count; n++)
            {
                StructProperty outVal = points[n].GetProp<StructProperty>("OutVal");
                if (outVal != null)
                {
                    float x = outVal.GetProp<FloatProperty>("X")?.Value ?? 0;
                    float y = outVal.GetProp<FloatProperty>("Y")?.Value ?? 0;
                    float z = outVal.GetProp<FloatProperty>("Z")?.Value ?? 0;
                    (float newX, float newY) = RotateAroundPivot(x, y, offset.Pivot.X, offset.Pivot.Y, offset.SinYaw, offset.CosYaw);
                    outVal.GetProp<FloatProperty>("X").Value = newX + offset.Translation.X;
                    outVal.GetProp<FloatProperty>("Y").Value = newY + offset.Translation.Y;
                    outVal.GetProp<FloatProperty>("Z").Value = z + offset.Translation.Z;
                }

                if (eulerPoints != null && n < eulerPoints.Count)
                {
                    StructProperty outRot = eulerPoints[n].GetProp<StructProperty>("OutVal");
                    if (outRot?.GetProp<FloatProperty>("Z") is { } yawProp)
                    {
                        yawProp.Value += offset.DeltaYawDegrees;
                    }
                }
            }

            trackMove.WriteProperties(props);
            return true;
        }

        #region Move & Rotate Conversation Scene

        /// <summary>
        /// Select a BioStage, enter its NEW absolute location + yaw, and move AND yaw-rotate the entire
        /// conversation scene as a rigid unit. Transforms placed actors/cameras/props (and the BioStage) in the
        /// currently open base package, and all world-frame InterpTrackMove keys in both the base package and its
        /// sibling _LOC_INT package. Anchor-relative (IMF_AnchorObject) tracks are left untouched.
        /// </summary>
        public static void MoveAndRotateConversationScene(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            if (!pew.TryGetSelectedExport(out ExportEntry selectedExport) || !selectedExport.IsA("BioStage"))
            {
                MessageBox.Show(pew,
                    "Select the BioStage for the conversation you want to move in the tree first, then run this experiment.",
                    "Move & Rotate Conversation Scene", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Read the BioStage's current location + yaw. This is the pivot the whole scene rotates around.
            if (!TryGetActorLocation(selectedExport, out Vector3 oldLocation))
            {
                MessageBox.Show(pew,
                    "The selected BioStage has no Location property, so its current position can't be read.",
                    "Move & Rotate Conversation Scene", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            float oldYawDegrees = GetActorYawDegrees(selectedExport);

            try
            {
                float newX = float.Parse(PromptDialog.Prompt(pew, "Enter the NEW stage X location", "New Stage X", oldLocation.X.ToString("0.###"), true));
                float newY = float.Parse(PromptDialog.Prompt(pew, "Enter the NEW stage Y location", "New Stage Y", oldLocation.Y.ToString("0.###"), true));
                float newZ = float.Parse(PromptDialog.Prompt(pew, "Enter the NEW stage Z location", "New Stage Z", oldLocation.Z.ToString("0.###"), true));
                float newYawDegrees = float.Parse(PromptDialog.Prompt(pew, "Enter the NEW stage Yaw (degrees)", "New Stage Yaw", oldYawDegrees.ToString("0.###"), true));

                var translation = new Vector3(newX - oldLocation.X, newY - oldLocation.Y, newZ - oldLocation.Z);
                float deltaYawDegrees = newYawDegrees - oldYawDegrees;

                if (translation.Length() < 0.0001f && MathF.Abs(deltaYawDegrees) < 0.0001f)
                {
                    MessageBox.Show(pew, "The new values match the current values, so there is nothing to move.",
                        "Move & Rotate Conversation Scene", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                // Resolve the sibling localized (_LOC_INT) package.
                string locPath = ResolveLocFilePath(pew, pew.Pcc.FilePath);

                List<ExportEntry> baseActorCandidates = GetTransformableSceneActors(pew.Pcc);
                HashSet<int> selectedBaseActorUIndexes = PromptForActorSelection(pew, baseActorCandidates);
                if (selectedBaseActorUIndexes is null)
                {
                    return;
                }

                HashSet<int> selectedLocConversationUIndexes = null;
                int locConversationTotal = 0;
                if (locPath != null)
                {
                    using IMEPackage locPackageForSelection = MEPackageHandler.OpenMEPackage(locPath, forceLoadFromDisk: true);
                    List<ExportEntry> locConversationCandidates = GetConversationsInPackage(locPackageForSelection);
                    locConversationTotal = locConversationCandidates.Count;
                    selectedLocConversationUIndexes = PromptForConversationSelection(pew, locConversationCandidates, Path.GetFileName(locPath));
                    if (selectedLocConversationUIndexes is null)
                    {
                        return;
                    }
                }

                float deltaYawRadians = MathF.PI * (deltaYawDegrees / 180f);
                float sinYaw = MathF.Sin(deltaYawRadians);
                float cosYaw = MathF.Cos(deltaYawRadians);

                string locSummary = locPath != null ? Path.GetFileName(locPath) : "(none - base file only)";
                string locConvoSummary = locPath != null
                    ? $"Selected LOC conversations: {selectedLocConversationUIndexes.Count}/{locConversationTotal}"
                    : "Selected LOC conversations: (not applicable)";
                MessageBoxResult confirm = MessageBox.Show(pew,
                    $"About to move & rotate the whole scene as one unit.\n\n" +
                    $"Pivot (current stage): ({oldLocation.X:0.###}, {oldLocation.Y:0.###}, {oldLocation.Z:0.###}), yaw {oldYawDegrees:0.###}\n" +
                    $"Translation: ({translation.X:0.###}, {translation.Y:0.###}, {translation.Z:0.###})\n" +
                    $"Yaw change: {deltaYawDegrees:0.###} degrees\n\n" +
                    $"Base file: {Path.GetFileName(pew.Pcc.FilePath)}\n" +
                    $"Localized file: {locSummary}\n" +
                    $"Selected base actors: {selectedBaseActorUIndexes.Count}/{baseActorCandidates.Count}\n\n" +
                    $"{locConvoSummary}\n\n" +
                    "This edits placed actors/cameras/props and cinematic (InterpTrackMove/BioInterpTrackMove) keys.\n" +
                    "EXPERIMENTAL - MAKE BACKUPS FIRST.\n\nProceed?",
                    "Move & Rotate Conversation Scene", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.OK)
                {
                    return;
                }

                // --- Transform the base (non-localized) package ---
                int baseActors = TransformSceneActorsInPackage(pew.Pcc, oldLocation, translation, deltaYawDegrees, sinYaw, cosYaw, selectedBaseActorUIndexes);
                int baseTracks = TransformInterpTrackMovesInPackage(pew.Pcc, oldLocation, translation, deltaYawDegrees, sinYaw, cosYaw);
                pew.Pcc.Save();

                // --- Transform the localized (_LOC_INT) package, if found ---
                int locActors = 0;
                int locTracks = 0;
                if (locPath != null)
                {
                    using IMEPackage locPackage = MEPackageHandler.OpenMEPackage(locPath, forceLoadFromDisk: true);
                    locActors = TransformSceneActorsInPackage(locPackage, oldLocation, translation, deltaYawDegrees, sinYaw, cosYaw);
                    HashSet<int> selectedLocInterpDataUIndexes = ResolveInterpDataUIndexesForSelectedConversations(locPackage, selectedLocConversationUIndexes);
                    locTracks = TransformInterpTrackMovesInPackage(locPackage, oldLocation, translation, deltaYawDegrees, sinYaw, cosYaw, selectedLocInterpDataUIndexes);
                    locPackage.Save();
                }

                MessageBox.Show(pew,
                    $"Scene moved & rotated.\n\n" +
                    $"Base file: {baseActors} actor(s), {baseTracks} InterpTrackMove/BioInterpTrackMove track(s).\n" +
                    $"Localized file: {locActors} actor(s), {locTracks} InterpTrackMove/BioInterpTrackMove track(s).\n\n" +
                    "Note: anchor-relative (IMF_AnchorObject) tracks were left as-is (they follow their anchor actor). " +
                    "Items referenced only by tag from other files are not adjusted.",
                    "Move & Rotate Conversation Scene", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (FormatException)
            {
                // user typed something non-numeric or cancelled a prompt
            }
        }

        /// <summary>
        /// Works out the sibling _LOC_INT package path for a base package, and lets the user confirm or pick a different file.
        /// Returns null if the user chooses to skip the localized file.
        /// </summary>
        private static string ResolveLocFilePath(PackageEditorWindow pew, string basePath)
        {
            string dir = Path.GetDirectoryName(basePath) ?? string.Empty;
            string nameNoExt = Path.GetFileNameWithoutExtension(basePath);
            string ext = Path.GetExtension(basePath);

            // If the base file already looks like a localized file, don't try to add another suffix.
            string candidate = nameNoExt.Contains("_LOC_", StringComparison.OrdinalIgnoreCase)
                ? basePath
                : Path.Combine(dir, $"{nameNoExt}_LOC_INT{ext}");

            bool candidateExists = File.Exists(candidate);
            string prompt = candidateExists
                ? $"Localized file found:\n{candidate}\n\nUse this file? (No = pick a different one, Cancel = skip localized file)"
                : $"Expected localized file was not found:\n{candidate}\n\nPick one manually? (Cancel = skip localized file)";

            MessageBoxResult choice = MessageBox.Show(pew, prompt, "Localized (_LOC_INT) File",
                MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            switch (choice)
            {
                case MessageBoxResult.Yes when candidateExists:
                    return candidate;
                case MessageBoxResult.Cancel:
                    return null;
                default:
                    var dlg = new CommonOpenFileDialog("Select the localized (_LOC_INT) package")
                    {
                        InitialDirectory = dir,
                        EnsureFileExists = true
                    };
                    dlg.Filters.Add(new CommonFileDialogFilter("Package files", "*.pcc;*.upk"));
                    dlg.Filters.Add(new CommonFileDialogFilter("All files", "*.*"));
                    return dlg.ShowDialog() == CommonFileDialogResult.Ok ? dlg.FileName : null;
            }
        }

        /// <summary>
        /// Gets transformable placed actors used by the scene move/rotate experiment.
        /// </summary>
        private static List<ExportEntry> GetTransformableSceneActors(IMEPackage package)
        {
            return package.Exports
                .Where(actor => !actor.IsDefaultObject && actor.IsA("Actor") && actor.ClassName != "BioWorldInfo")
                .ToList();
        }

        private static HashSet<int> PromptForActorSelection(PackageEditorWindow pew, List<ExportEntry> actorCandidates)
        {
            if (actorCandidates.Count == 0)
            {
                MessageBox.Show(pew,
                    "No placed actors were found in the base file, so there is nothing to move.",
                    "Move & Rotate Conversation Scene", MessageBoxButton.OK, MessageBoxImage.Information);
                return [];
            }

            List<CheckedListItem> dialogItems = actorCandidates
                .OrderBy(x => x.InstancedFullPath)
                .Select(x => new CheckedListItem
                {
                    DisplayName = BuildActorSelectionDisplayName(x),
                    IsSelected = true,
                    Tag = x
                }).ToList();

            var dialog = new CheckedListDialog(
                dialogItems,
                "Move & Rotate Conversation Scene - Select Base Actors",
                "Select which actors in the base (non-localized) package should move and rotate.",
                pew,
                "Use Selection");
            dialog.DoubleClickItemHandler = item =>
            {
                if (item?.Tag is ExportEntry entry)
                {
                    pew.GoToNumber(entry.UIndex);
                    pew.Activate();
                }
            };

            if (!ShowCheckedListDialogNonModal(dialog))
            {
                return null;
            }

            return dialog.GetSelectedItems()
                .Select(i => i.Tag as ExportEntry)
                .Where(i => i is not null)
                .Select(i => i.UIndex)
                .ToHashSet();
        }

        private static string BuildActorSelectionDisplayName(ExportEntry actor)
        {
            string displayName = $"[{actor.UIndex}] {actor.InstancedFullPath}";
            string tag = GetTagOrUniqueTagValue(actor, "Tag", "m_Tag");
            string uniqueTag = GetTagOrUniqueTagValue(actor, "UniqueTag", "m_UniqueTag");

            if (!string.IsNullOrWhiteSpace(tag))
            {
                displayName += $" | Tag: {tag}";
            }

            if (!string.IsNullOrWhiteSpace(uniqueTag))
            {
                displayName += $" | UniqueTag: {uniqueTag}";
            }

            return displayName;
        }

        private static string GetTagOrUniqueTagValue(ExportEntry export, string nameProp, string altNameProp)
        {
            var properties = export.GetProperties();
            var primary = properties.GetProp<Property>(nameProp);
            var alternate = properties.GetProp<Property>(altNameProp);
            return (primary as NameProperty)?.Value.Instanced
                ?? (alternate as NameProperty)?.Value.Instanced
                ?? (primary as StrProperty)?.Value
                ?? (alternate as StrProperty)?.Value;
        }

        private static bool ShowCheckedListDialogNonModal(CheckedListDialog dialog)
        {
            bool accepted = false;
            var frame = new DispatcherFrame();

            dialog.Closed += (_, _) =>
            {
                accepted = dialog.IsAccepted;
                frame.Continue = false;
            };

            dialog.Show();
            Dispatcher.PushFrame(frame);
            return accepted;
        }

        private static List<ExportEntry> GetConversationsInPackage(IMEPackage package)
        {
            return package.Exports
                .Where(exp => !exp.IsDefaultObject && exp.ClassName == "BioConversation")
                .OrderBy(exp => exp.InstancedFullPath)
                .ToList();
        }

        private static HashSet<int> PromptForConversationSelection(PackageEditorWindow pew, List<ExportEntry> conversationCandidates, string locFileName)
        {
            if (conversationCandidates.Count == 0)
            {
                MessageBox.Show(pew,
                    "No BioConversation exports were found in the localized file. Localized InterpTrackMove edits will be skipped.",
                    "Move & Rotate Conversation Scene", MessageBoxButton.OK, MessageBoxImage.Information);
                return [];
            }

            Dictionary<int, string> conversationTagHintsByUIndex = BuildConversationTagHints(conversationCandidates);

            List<CheckedListItem> dialogItems = conversationCandidates
                .Select(x => new CheckedListItem
                {
                    DisplayName = BuildConversationSelectionDisplayName(x, conversationTagHintsByUIndex),
                    IsSelected = true,
                    Tag = x
                }).ToList();

            var dialog = new CheckedListDialog(
                dialogItems,
                "Move & Rotate Conversation Scene - Select LOC Conversations",
                $"Localized file: {locFileName}\n\nSelect which conversations should have InterpTrackMove keys edited.",
                pew,
                "Use Selection");

            if (!ShowCheckedListDialogNonModal(dialog))
            {
                return null;
            }

            return dialog.GetSelectedItems()
                .Select(i => i.Tag as ExportEntry)
                .Where(i => i is not null)
                .Select(i => i.UIndex)
                .ToHashSet();
        }

        private static string BuildConversationSelectionDisplayName(ExportEntry conversation, Dictionary<int, string> conversationTagHintsByUIndex)
        {
            string displayName = $"[{conversation.UIndex}] {conversation.InstancedFullPath}";
            if (conversationTagHintsByUIndex.TryGetValue(conversation.UIndex, out string tags)
                && !string.IsNullOrWhiteSpace(tags))
            {
                displayName += $" | Tags: {tags}";
            }

            return displayName;
        }

        private static Dictionary<int, string> BuildConversationTagHints(List<ExportEntry> conversationCandidates)
        {
            Dictionary<int, string> hints = [];

            foreach (ExportEntry conversation in conversationCandidates)
            {
                List<string> tags = [];

                string tag = GetTagOrUniqueTagValue(conversation, "Tag", "m_Tag");
                if (!string.IsNullOrWhiteSpace(tag))
                {
                    tags.Add(tag);
                }

                string uniqueTag = GetTagOrUniqueTagValue(conversation, "UniqueTag", "m_UniqueTag");
                if (!string.IsNullOrWhiteSpace(uniqueTag))
                {
                    tags.Add(uniqueTag);
                }

                if (tags.Count > 0)
                {
                    hints[conversation.UIndex] = string.Join(", ", tags);
                }
            }

            return hints;
        }

        private static HashSet<int> ResolveInterpDataUIndexesForSelectedConversations(IMEPackage package, HashSet<int> selectedConversationUIndexes)
        {
            if (selectedConversationUIndexes is null)
            {
                return null;
            }

            HashSet<int> interpDataUIndexes = [];
            List<ExportEntry> selectedConversations = package.Exports
                .Where(x => !x.IsDefaultObject && x.ClassName == "BioConversation" && selectedConversationUIndexes.Contains(x.UIndex))
                .ToList();

            List<ExportEntry> startConversationActions = package.Exports
                .Where(x => !x.IsDefaultObject && IsStartConversationAction(x)
                    && TryGetConversationUIndex(x, out int conversationUIndex)
                    && selectedConversationUIndexes.Contains(conversationUIndex))
                .ToList();

            foreach (ExportEntry startConversationAction in startConversationActions)
            {
                List<ExportEntry> sequenceElements = KismetHelper.GetAllSequenceElements(startConversationAction)
                    ?.OfType<ExportEntry>()
                    .ToList() ?? [];

                if (sequenceElements.Count == 0)
                {
                    continue;
                }

                HashSet<int> visited = [startConversationAction.UIndex];
                var queue = new Queue<ExportEntry>();
                queue.Enqueue(startConversationAction);

                while (queue.Count > 0)
                {
                    ExportEntry current = queue.Dequeue();

                    if (current.ClassName == "SeqAct_Interp" && TryResolveInterpDataFromSeqActInterp(current, out ExportEntry interpData))
                    {
                        interpDataUIndexes.Add(interpData.UIndex);
                    }

                    foreach (OutputLink link in KismetHelper.GetOutputLinksOfNode(current).SelectMany(x => x))
                    {
                        if (link?.LinkedOp is not ExportEntry linkedExport)
                        {
                            continue;
                        }

                        if (!sequenceElements.Any(x => x.UIndex == linkedExport.UIndex))
                        {
                            continue;
                        }

                        if (visited.Add(linkedExport.UIndex))
                        {
                            queue.Enqueue(linkedExport);
                        }
                    }
                }
            }

            // Fallback/augment path: include InterpData under the selected conversation's parent subtree.
            // This matches layouts where conversation and sequence/interpdata are grouped under the same parent export
            // but not reliably connected through StartConversation output links.
            foreach (ExportEntry conversation in selectedConversations)
            {
                foreach (int interpDataUIndex in GetInterpDataUIndexesFromConversationParentSubtree(conversation))
                {
                    interpDataUIndexes.Add(interpDataUIndex);
                }
            }

            return interpDataUIndexes;
        }

        private static HashSet<int> GetInterpDataUIndexesFromConversationParentSubtree(ExportEntry conversation)
        {
            var interpDataUIndexes = new HashSet<int>();
            if (conversation?.Parent is not ExportEntry parentExport)
            {
                return interpDataUIndexes;
            }

            foreach (IEntry descendant in parentExport.GetAllDescendants())
            {
                if (descendant is ExportEntry export
                    && !export.IsDefaultObject
                    && export.ClassName == "InterpData")
                {
                    interpDataUIndexes.Add(export.UIndex);
                }
            }

            return interpDataUIndexes;
        }

        private static bool IsStartConversationAction(ExportEntry export)
        {
            return export.ClassName is "BioSeqAct_StartConversation" or "SFXSeqAct_StartConversation";
        }

        private static bool TryGetConversationUIndex(ExportEntry startConversationAction, out int conversationUIndex)
        {
            conversationUIndex = startConversationAction.GetProperty<ObjectProperty>("Conv")?.Value
                                 ?? startConversationAction.GetProperty<ObjectProperty>("m_pConversation")?.Value
                                 ?? 0;
            return conversationUIndex > 0;
        }

        private static bool TryResolveInterpDataFromSeqActInterp(ExportEntry seqActInterp, out ExportEntry interpData)
        {
            interpData = null;

            foreach (VarLinkInfo varLink in KismetHelper.GetVariableLinksOfNode(seqActInterp))
            {
                ExportEntry linkedInterpData = varLink.LinkedNodes
                    .OfType<ExportEntry>()
                    .FirstOrDefault(x => x.ClassName == "InterpData");
                if (linkedInterpData != null)
                {
                    interpData = linkedInterpData;
                    return true;
                }
            }

            int interpDataUIndex = seqActInterp.GetProperty<ObjectProperty>("InterpData")?.Value
                                   ?? seqActInterp.GetProperty<ObjectProperty>("InterpDataRef")?.Value
                                   ?? 0;
            if (interpDataUIndex > 0 && seqActInterp.FileRef.IsUExport(interpDataUIndex))
            {
                ExportEntry maybeInterpData = seqActInterp.FileRef.GetUExport(interpDataUIndex);
                if (maybeInterpData.ClassName == "InterpData")
                {
                    interpData = maybeInterpData;
                    return true;
                }
            }

            return false;
        }

        private static bool TryGetOwningInterpDataUIndex(ExportEntry export, out int interpDataUIndex)
        {
            interpDataUIndex = 0;
            IEntry current = export;
            while (current?.Parent is IEntry parent)
            {
                if (parent is ExportEntry parentExport && parentExport.ClassName == "InterpData")
                {
                    interpDataUIndex = parentExport.UIndex;
                    return true;
                }

                current = parent;
            }

            return false;
        }

        /// <summary>
        /// Yaw-rotates (around <paramref name="pivot"/>) and translates the Location/Rotation of every placed actor in the
        /// package, including StaticCollectionActor components. Returns how many actors were changed.
        /// </summary>
        private static int TransformSceneActorsInPackage(IMEPackage package, Vector3 pivot, Vector3 translation, float deltaYawDegrees, float sinYaw, float cosYaw, HashSet<int> allowedActorUIndexes = null)
        {
            int changed = 0;
            int deltaYawUnits = deltaYawDegrees.DegreesToUnrealRotationUnits();

            foreach (ExportEntry actor in package.Exports)
            {
                if (actor.IsDefaultObject || !actor.IsA("Actor") || actor.ClassName == "BioWorldInfo")
                {
                    continue;
                }
                if (allowedActorUIndexes != null && !allowedActorUIndexes.Contains(actor.UIndex))
                {
                    continue;
                }

                // StaticCollectionActors hold multiple components in a single transform array.
                if (actor.ClassName.Contains("CollectionActor"))
                {
                    if (ObjectBinary.From(actor) is StaticCollectionActor sca
                        && actor.GetProperty<ArrayProperty<ObjectProperty>>(sca.ComponentPropName) is { } components
                        && sca.LocalToWorldTransforms.Count >= components.Count)
                    {
                        for (int index = 0; index < components.Count; index++)
                        {
                            ((float posX, float posY, float posZ), Vector3 scale, (int uuPitch, int uuYaw, int uuRoll)) = sca.LocalToWorldTransforms[index].UnrealDecompose();
                            (float newX, float newY) = RotateAroundPivot(posX, posY, pivot.X, pivot.Y, sinYaw, cosYaw);
                            sca.LocalToWorldTransforms[index] = ActorUtils.ComposeLocalToWorld(
                                new Vector3(newX + translation.X, newY + translation.Y, posZ + translation.Z),
                                new Rotator(uuPitch, uuYaw + deltaYawUnits, uuRoll),
                                scale);
                        }
                        actor.WriteBinary(sca);
                        changed++;
                    }
                    continue;
                }

                StructProperty locationProp = actor.GetProperty<StructProperty>("location") ?? actor.GetProperty<StructProperty>("Location");
                if (locationProp == null)
                {
                    continue;
                }

                float oldX = locationProp.GetProp<FloatProperty>("X")?.Value ?? 0;
                float oldY = locationProp.GetProp<FloatProperty>("Y")?.Value ?? 0;
                float oldZ = locationProp.GetProp<FloatProperty>("Z")?.Value ?? 0;

                (float rotatedX, float rotatedY) = RotateAroundPivot(oldX, oldY, pivot.X, pivot.Y, sinYaw, cosYaw);
                locationProp.Properties.AddOrReplaceProp(new FloatProperty(rotatedX + translation.X, "X"));
                locationProp.Properties.AddOrReplaceProp(new FloatProperty(rotatedY + translation.Y, "Y"));
                locationProp.Properties.AddOrReplaceProp(new FloatProperty(oldZ + translation.Z, "Z"));
                actor.WriteProperty(locationProp);

                StructProperty rotationProp = actor.GetProperty<StructProperty>("Rotation") ?? actor.GetProperty<StructProperty>("rotation");
                if (rotationProp != null)
                {
                    (int pitch, int yaw, int roll) = CommonStructs.GetRotator(rotationProp);
                    actor.WriteProperty(CommonStructs.RotatorProp(new Rotator(pitch, yaw + deltaYawUnits, roll), rotationProp.Name));
                }

                changed++;
            }

            return changed;
        }

        /// <summary>
        /// Yaw-rotates (around <paramref name="pivot"/>) and translates every world-frame InterpTrackMove/BioInterpTrackMove key in the package.
        /// Non-world tracks (IMF_AnchorObject and IMF_RelativeToInitial) are skipped. Returns how many tracks were changed.
        /// </summary>
        private static int TransformInterpTrackMovesInPackage(IMEPackage package, Vector3 pivot, Vector3 translation, float deltaYawDegrees, float sinYaw, float cosYaw, HashSet<int> allowedInterpDataUIndexes = null)
        {
            int changed = 0;

            foreach (ExportEntry exp in package.Exports.Where(x => !x.IsDefaultObject && (x.ClassName == "InterpTrackMove" || x.ClassName == "BioInterpTrackMove")))
            {
                if (allowedInterpDataUIndexes != null)
                {
                    if (allowedInterpDataUIndexes.Count == 0)
                    {
                        continue;
                    }

                    if (!TryGetOwningInterpDataUIndex(exp, out int ownerInterpDataUIndex)
                        || !allowedInterpDataUIndexes.Contains(ownerInterpDataUIndex))
                    {
                        continue;
                    }
                }

                string moveFrame = exp.GetProperty<EnumProperty>("MoveFrame")?.Value;
                if (moveFrame is "IMF_AnchorObject" or "IMF_RelativeToInitial")
                {
                    continue; // non-world frame; moving/rotating the bound actor already carries these correctly
                }

                PropertyCollection props = exp.GetProperties();
                var points = props.GetProp<StructProperty>("PosTrack")?.GetProp<ArrayProperty<StructProperty>>("Points");
                if (points == null)
                {
                    continue;
                }
                var eulerPoints = props.GetProp<StructProperty>("EulerTrack")?.GetProp<ArrayProperty<StructProperty>>("Points");

                for (int n = 0; n < points.Count; n++)
                {
                    StructProperty outVal = points[n].GetProp<StructProperty>("OutVal");
                    if (outVal != null)
                    {
                        float x = outVal.GetProp<FloatProperty>("X")?.Value ?? 0;
                        float y = outVal.GetProp<FloatProperty>("Y")?.Value ?? 0;
                        float z = outVal.GetProp<FloatProperty>("Z")?.Value ?? 0;
                        (float newX, float newY) = RotateAroundPivot(x, y, pivot.X, pivot.Y, sinYaw, cosYaw);
                        outVal.GetProp<FloatProperty>("X").Value = newX + translation.X;
                        outVal.GetProp<FloatProperty>("Y").Value = newY + translation.Y;
                        outVal.GetProp<FloatProperty>("Z").Value = z + translation.Z;
                    }

                    if (eulerPoints != null && n < eulerPoints.Count)
                    {
                        StructProperty outRot = eulerPoints[n].GetProp<StructProperty>("OutVal");
                        if (outRot?.GetProp<FloatProperty>("Z") is { } yawProp)
                        {
                            yawProp.Value += deltaYawDegrees; // EulerTrack yaw is stored in degrees
                        }
                    }
                }

                exp.WriteProperties(props);
                changed++;
            }

            return changed;
        }

        private static (float x, float y) RotateAroundPivot(float x, float y, float pivotX, float pivotY, float sinYaw, float cosYaw)
        {
            float relX = x - pivotX;
            float relY = y - pivotY;
            float rotX = relX * cosYaw - relY * sinYaw;
            float rotY = relX * sinYaw + relY * cosYaw;
            return (pivotX + rotX, pivotY + rotY);
        }

        private static bool TryGetActorLocation(ExportEntry actor, out Vector3 location)
        {
            StructProperty loc = actor.GetProperty<StructProperty>("location") ?? actor.GetProperty<StructProperty>("Location");
            if (loc == null)
            {
                location = Vector3.Zero;
                return false;
            }
            location = new Vector3(
                loc.GetProp<FloatProperty>("X")?.Value ?? 0,
                loc.GetProp<FloatProperty>("Y")?.Value ?? 0,
                loc.GetProp<FloatProperty>("Z")?.Value ?? 0);
            return true;
        }

        private static float GetActorYawDegrees(ExportEntry actor)
        {
            StructProperty rot = actor.GetProperty<StructProperty>("Rotation") ?? actor.GetProperty<StructProperty>("rotation");
            if (rot == null)
            {
                return 0;
            }
            (int _, int yaw, int _) = CommonStructs.GetRotator(rot);
            return yaw.UnrealRotationUnitsToDegrees();
        }

        #endregion

        public static async void BuildObjectReferencerCoverageGraph(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            IMEPackage package = pew.Pcc;
            bool isMapPackage = package.Flags.HasFlag(UnrealFlags.EPackageFlags.Map);

            void reportProgress(string phase, int current, int total)
            {
                if (total <= 0)
                {
                    return;
                }

                int percent = (int)((current / (double)total) * 100);
                pew.Dispatcher.Invoke(() =>
                {
                    pew.BusyText = $"{phase} {current}/{total} ({percent}%)";
                    TaskbarHelper.SetProgressState(TaskbarProgressBarState.Normal);
                    TaskbarHelper.SetProgress(current, total);
                }, DispatcherPriority.Background);
            }

            try
            {
                pew.IsBusy = true;
                pew.BusyText = "Preparing memory coverage graph...";
                TaskbarHelper.SetProgressState(TaskbarProgressBarState.Indeterminate);

                MemoryCoverageAnalysisResult analysis = await Task.Run(() =>
                    AnalyzeMemoryCoverageGraph(package, isMapPackage, reportProgress));

                if (analysis.EarlyExitMessage is not null)
                {
                    MessageBox.Show(pew, analysis.EarlyExitMessage, "Build Package Memory Coverage", MessageBoxButton.OK, analysis.EarlyExitIcon);
                    return;
                }

                string topText;
                if (isMapPackage)
                {
                    topText = $"Map package mode (TheWorld.ExtraReferencedObjects).\nTheWorld/PersistentLevel currently covers {analysis.CoveredByWorldPersistent.Count}/{analysis.CandidateExports.Count}.\nMissing: {analysis.Uncovered.Count}\n\nOnly roots that add missing coverage are shown.";
                }
                else if (analysis.ExistingReferencer is not null)
                {
                    topText = $"Existing ObjectReferencer found.\nCovered now: {analysis.CoveredByExisting.Count}/{analysis.CandidateExports.Count}\nMissing: {analysis.Uncovered.Count}\n\nChecked roots target currently missing coverage.";
                }
                else if (analysis.HasWorldPersistentCoverageSource)
                {
                    topText = $"No ObjectReferencer found.\nTheWorld/PersistentLevel currently covers {analysis.CoveredByWorldPersistent.Count}/{analysis.CandidateExports.Count}.\nMissing: {analysis.Uncovered.Count}\n\nOnly roots that add missing coverage are shown.";
                }
                else
                {
                    topText = $"No ObjectReferencer found.\n\nSelect root objects to add.\nThese roots cover {analysis.CandidateExports.Count} non-trash exports total.";
                }

                var dialog = new ObjectReferencerCoverageDialog(
                    analysis.RootNodes,
                    "Build Package Memory Coverage Graph",
                    topText,
                    pew,
                    "Apply Selected Roots");
                dialog.DoubleClickItemHandler = node =>
                {
                    if (node?.Tag is ExportEntry export)
                    {
                        pew.GoToNumber(export.UIndex);
                        pew.Activate();
                    }
                };

                pew.IsBusy = false;
                pew.BusyText = "";
                TaskbarHelper.SetProgressState(TaskbarProgressBarState.NoProgress);

                if (!ShowObjectReferencerCoverageDialogNonModal(dialog))
                {
                    return;
                }

                List<ExportEntry> selectedRoots = dialog.GetSelectedRoots()
                    .Select(x => x.Tag as ExportEntry)
                    .Where(x => x is not null)
                    .Distinct()
                    .ToList();

                if (selectedRoots.Count == 0)
                {
                    MessageBox.Show(pew,
                        "No roots were selected. No changes were made.",
                        "Build Package Memory Coverage", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                pew.IsBusy = true;
                pew.BusyText = "Applying selected memory roots...";
                TaskbarHelper.SetProgressState(TaskbarProgressBarState.Indeterminate);

                if (isMapPackage)
                {
                    ExportEntry theWorld = package.FindExport("TheWorld");
                    if (theWorld is null)
                    {
                        MessageBox.Show(pew,
                            "Could not find TheWorld export, so map memory roots could not be updated.",
                            "Build Package Memory Coverage", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    World worldBinary = ObjectBinary.From<World>(theWorld);
                    List<int> extraRefs = worldBinary.ExtraReferencedObjects?.Where(x => x > 0).Distinct().ToList() ?? [];
                    HashSet<int> extraRefSet = extraRefs.ToHashSet();

                    List<ExportEntry> rootsToAdd = selectedRoots
                        .Where(x => !extraRefSet.Contains(x.UIndex))
                        .ToList();

                    if (rootsToAdd.Count > 0)
                    {
                        extraRefs.AddRange(rootsToAdd.Select(x => x.UIndex));
                        worldBinary.ExtraReferencedObjects = extraRefs.Distinct().ToArray();
                        theWorld.WriteBinary(worldBinary);
                    }

                    HashSet<int> finalCoverage = ExpandCoverage(analysis.WorldPersistentSeeds.Concat(selectedRoots.Select(x => x.UIndex)), analysis.Adjacency);
                    int remainingMissing = analysis.ExportsByUIndex.Keys.Count(x => !finalCoverage.Contains(x));

                    MessageBox.Show(pew,
                        $"Added {rootsToAdd.Count} root reference(s) to TheWorld.ExtraReferencedObjects.\n" +
                        $"Covered after update: {finalCoverage.Count}/{analysis.CandidateExports.Count}.\n" +
                        $"Still uncovered: {remainingMissing}",
                        "Build Package Memory Coverage", MessageBoxButton.OK,
                        remainingMissing == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);

                    pew.GoToNumber(theWorld.UIndex);
                    return;
                }

                ExportEntry referencer = analysis.ExistingReferencer ?? package.CreateObjectReferencer();
                var refs = referencer.GetProperty<ArrayProperty<ObjectProperty>>("ReferencedObjects")
                           ?? new ArrayProperty<ObjectProperty>("ReferencedObjects");

                HashSet<int> referencerDirectRefs = refs.Values
                    .Select(x => x.Value)
                    .Where(x => x > 0)
                    .ToHashSet();

                List<ExportEntry> referencerRootsToAdd = selectedRoots
                    .Where(x => !referencerDirectRefs.Contains(x.UIndex))
                    .ToList();

                if (referencerRootsToAdd.Count > 0)
                {
                    refs.AddRange(referencerRootsToAdd.Select(x => new ObjectProperty(x)));
                    refs.Values = refs.Values.Distinct().ToList();
                    referencer.WriteProperty(refs);
                }

                HashSet<int> finalDirectRefs = GetObjectReferencerDirectReferences(referencer, analysis.ExportsByUIndex.Keys);
                finalDirectRefs.UnionWith(selectedRoots.Select(x => x.UIndex));
                HashSet<int> finalReferencerCoverage = ExpandCoverage(finalDirectRefs, analysis.Adjacency);
                int referencerRemainingMissing = analysis.ExportsByUIndex.Keys.Count(x => !finalReferencerCoverage.Contains(x));

                MessageBox.Show(pew,
                    $"Added {referencerRootsToAdd.Count} root reference(s) to ObjectReferencer.\n" +
                    $"Covered after update: {finalReferencerCoverage.Count}/{analysis.CandidateExports.Count}.\n" +
                    $"Still uncovered: {referencerRemainingMissing}",
                    "Build Package Memory Coverage", MessageBoxButton.OK,
                    referencerRemainingMissing == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);

                pew.GoToNumber(referencer.UIndex);
            }
            catch (Exception ex)
            {
                MessageBox.Show(pew,
                    $"Failed to build memory coverage graph: {ex.Message}",
                    "Build Package Memory Coverage", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                pew.IsBusy = false;
                pew.BusyText = "";
                TaskbarHelper.SetProgressState(TaskbarProgressBarState.NoProgress);
            }
        }

        private static bool ShowObjectReferencerCoverageDialogNonModal(ObjectReferencerCoverageDialog dialog)
        {
            bool accepted = false;
            var frame = new DispatcherFrame();

            dialog.Closed += (_, _) =>
            {
                accepted = dialog.IsAccepted;
                frame.Continue = false;
            };

            dialog.Show();
            Dispatcher.PushFrame(frame);
            return accepted;
        }

        private static MemoryCoverageAnalysisResult AnalyzeMemoryCoverageGraph(IMEPackage package, bool isMapPackage, Action<string, int, int> reportProgress)
        {
            ExportEntry existingReferencer = isMapPackage
                ? null
                : package.Exports.FirstOrDefault(x => x.ClassName == "ObjectReferencer" && !x.IsDefaultObject && !IsInTrashPackage(x));

            List<ExportEntry> candidateExports = package.Exports
                .Where(x => (!x.IsDefaultObject
                             || x.ObjectName == "TheWorld"
                             || x.InstancedFullPath == "TheWorld.PersistentLevel")
                            && x.ClassName != "Package"
                            && x.ClassName != "ShaderCache"
                            && x.ClassName != "ObjectReferencer"
                            && !IsInTrashPackage(x))
                .OrderBy(x => x.InstancedFullPath)
                .ToList();

            if (candidateExports.Count == 0)
            {
                return new MemoryCoverageAnalysisResult
                {
                    EarlyExitMessage = "No non-trash exports were found to process."
                };
            }

            Dictionary<int, ExportEntry> exportsByUIndex = candidateExports.ToDictionary(x => x.UIndex);
            reportProgress?.Invoke("Analyzing references:", 0, candidateExports.Count);
            Dictionary<int, HashSet<int>> adjacency = BuildCoverageAdjacency(package, candidateExports, exportsByUIndex,
                (done, total) => reportProgress?.Invoke("Analyzing references:", done, total));

            reportProgress?.Invoke("Computing root candidates:", 1, 3);
            List<List<int>> stronglyConnectedComponents = FindStronglyConnectedComponents(adjacency);
            Dictionary<int, int> componentByNode = BuildComponentIndex(stronglyConnectedComponents);
            List<ExportEntry> rootCandidates = GetRootCandidates(stronglyConnectedComponents, componentByNode, adjacency, exportsByUIndex)
                .OrderBy(x => x.InstancedFullPath)
                .ToList();

            if (rootCandidates.Count == 0)
            {
                return new MemoryCoverageAnalysisResult
                {
                    EarlyExitMessage = "No root candidates were found for package memory coverage."
                };
            }

            HashSet<int> existingDirectRefs = GetObjectReferencerDirectReferences(existingReferencer, exportsByUIndex.Keys);
            HashSet<int> coveredByExisting = IncludeCoveredOuters(
                ExpandCoverage(existingDirectRefs, adjacency),
                exportsByUIndex);

            HashSet<int> worldPersistentSeeds = GetWorldPersistentCoverageSeeds(package, exportsByUIndex);
            HashSet<int> mapImplicitSeeds = isMapPackage
                ? GetMapImplicitCoverageSeeds(exportsByUIndex)
                : [];
            bool hasWorldPersistentCoverageSource = worldPersistentSeeds.Count > 0;
            HashSet<int> coveredByWorldPersistent = hasWorldPersistentCoverageSource
                ? GetWorldPersistentCoverage(package, worldPersistentSeeds, adjacency, exportsByUIndex.Keys)
                : [];

            if (isMapPackage && mapImplicitSeeds.Count > 0)
            {
                coveredByWorldPersistent.UnionWith(IncludeCoveredOuters(
                    ExpandCoverage(mapImplicitSeeds, adjacency),
                    exportsByUIndex));
            }

            if (hasWorldPersistentCoverageSource)
            {
                coveredByWorldPersistent = RefineCoverageWithInboundReferenceScan(
                    coveredByWorldPersistent,
                    exportsByUIndex,
                    GetWorldPersistentSubtreeMembers(exportsByUIndex, mapImplicitSeeds),
                    (done, total) => reportProgress?.Invoke("Refining missing coverage:", done, total));

                coveredByWorldPersistent = IncludeCoveredOuters(
                    coveredByWorldPersistent,
                    exportsByUIndex);
            }

            HashSet<int> baselineCoverage = isMapPackage
                ? coveredByWorldPersistent
                : (existingReferencer is not null
                    ? coveredByExisting
                    : (hasWorldPersistentCoverageSource ? coveredByWorldPersistent : []));
            HashSet<int> uncovered = exportsByUIndex.Keys.Where(idx => !baselineCoverage.Contains(idx)).ToHashSet();

            if (isMapPackage && !hasWorldPersistentCoverageSource)
            {
                return new MemoryCoverageAnalysisResult
                {
                    EarlyExitMessage = "This package is marked as a map, but TheWorld/PersistentLevel could not be found in the non-trash export graph.",
                    EarlyExitIcon = MessageBoxImage.Warning
                };
            }

            if (hasWorldPersistentCoverageSource && uncovered.Count == 0)
            {
                return new MemoryCoverageAnalysisResult
                {
                    EarlyExitMessage = isMapPackage
                        ? "TheWorld/PersistentLevel already references all non-trash exports. No extra memory roots are needed."
                        : "TheWorld/PersistentLevel already references all non-trash exports. ObjectReferencer is not required for this package."
                };
            }

            reportProgress?.Invoke("Building tree view:", 2, 3);
            List<ExportEntry> displayExports = package.Exports
                .Where(x => !x.IsDefaultObject
                            && x.ClassName != "ObjectReferencer"
                            && !IsInTrashPackage(x))
                .OrderBy(x => x.InstancedFullPath)
                .ToList();

            Dictionary<int, ExportEntry> displayExportsByUIndex = displayExports.ToDictionary(x => x.UIndex);

            var childrenByParent = displayExports
                .Where(x => x.idxLink > 0 && displayExportsByUIndex.ContainsKey(x.idxLink))
                .GroupBy(x => x.idxLink)
                .ToDictionary(g => g.Key, g => g.OrderBy(x => x.InstancedFullPath).ToList());

            Dictionary<int, ExportEntry> selectableRootsByUIndex = uncovered
                .Where(exportsByUIndex.ContainsKey)
                .Select(idx => exportsByUIndex[idx])
                .Where(x => x.ClassName != "Package")
                .ToDictionary(x => x.UIndex);

            Dictionary<int, List<ExportEntry>> rootCandidatesByParent = rootCandidates
                .Where(x => x.idxLink > 0 && displayExportsByUIndex.ContainsKey(x.idxLink))
                .GroupBy(x => x.idxLink)
                .ToDictionary(g => g.Key, g => g.ToList());

            HashSet<int> visibleTreeUIndexes = [];
            foreach (ExportEntry missingExport in selectableRootsByUIndex.Values)
            {
                visibleTreeUIndexes.Add(missingExport.UIndex);

                int parentUIndex = missingExport.idxLink;
                while (parentUIndex > 0 && displayExportsByUIndex.TryGetValue(parentUIndex, out ExportEntry parentExport))
                {
                    if (!visibleTreeUIndexes.Add(parentExport.UIndex))
                    {
                        break;
                    }

                    parentUIndex = parentExport.idxLink;
                }
            }

            List<ExportEntry> displayRootExports = visibleTreeUIndexes
                .Select(uIndex => displayExportsByUIndex[uIndex])
                .Where(x => x.idxLink <= 0 || !visibleTreeUIndexes.Contains(x.idxLink))
                .OrderBy(x => x.InstancedFullPath)
                .ToList();

            List<ObjectReferencerCoverageNode> rootNodes = [];
            foreach (ExportEntry displayRoot in displayRootExports)
            {
                ObjectReferencerCoverageNode rootNode = BuildCoverageTreeNode(
                    displayRoot,
                    true,
                    true,
                    childrenByParent,
                    0,
                    visibleTreeUIndexes,
                    selectableRootsByUIndex,
                    rootCandidatesByParent);
                if (rootNode is not null)
                {
                    rootNodes.Add(rootNode);
                }
            }

            if (rootNodes.Count == 0)
            {
                return new MemoryCoverageAnalysisResult
                {
                    EarlyExitMessage = "No additional roots are needed. Existing references already cover what this tool can trace."
                };
            }

            reportProgress?.Invoke("Finalizing:", 3, 3);
            return new MemoryCoverageAnalysisResult
            {
                ExistingReferencer = existingReferencer,
                CandidateExports = candidateExports,
                ExportsByUIndex = exportsByUIndex,
                Adjacency = adjacency,
                CoveredByExisting = coveredByExisting,
                CoveredByWorldPersistent = coveredByWorldPersistent,
                Uncovered = uncovered,
                WorldPersistentSeeds = worldPersistentSeeds,
                HasWorldPersistentCoverageSource = hasWorldPersistentCoverageSource,
                RootNodes = rootNodes
            };
        }

        private static bool IsInTrashPackage(IEntry entry)
        {
            IEntry current = entry;
            while (current is not null)
            {
                if (current.ObjectName == UnrealPackageFile.TrashPackageName)
                {
                    return true;
                }

                current = current.Parent;
            }

            return false;
        }

        private static HashSet<int> GetWorldPersistentCoverageSeeds(IMEPackage package, Dictionary<int, ExportEntry> exportsByUIndex)
        {
            HashSet<int> seeds = [];

            ExportEntry theWorld = package.FindExport("TheWorld");
            if (theWorld is not null && exportsByUIndex.ContainsKey(theWorld.UIndex))
            {
                seeds.Add(theWorld.UIndex);
            }

            ExportEntry persistentLevel = null;
            if (theWorld is not null)
            {
                persistentLevel = package.Exports.FirstOrDefault(x => x.ClassName == "Level" && x.Parent == theWorld);
            }

            persistentLevel ??= package.FindExport("TheWorld.PersistentLevel");
            persistentLevel ??= package.Exports.FirstOrDefault(x => x.ClassName == "Level" && x.ObjectName == "PersistentLevel");
            if (persistentLevel is not null && exportsByUIndex.ContainsKey(persistentLevel.UIndex))
            {
                seeds.Add(persistentLevel.UIndex);
            }

            return seeds;
        }

        private static HashSet<int> GetWorldPersistentCoverage(
            IMEPackage package,
            HashSet<int> worldPersistentSeeds,
            Dictionary<int, HashSet<int>> adjacency,
            IEnumerable<int> allowedUIndexes)
        {
            HashSet<int> allowed = allowedUIndexes.ToHashSet();
            Dictionary<int, ExportEntry> exportsByUIndex = package.Exports
                .Where(x => allowed.Contains(x.UIndex))
                .ToDictionary(x => x.UIndex, x => x);
            HashSet<int> covered = IncludeCoveredOuters(ExpandCoverage(worldPersistentSeeds, adjacency), exportsByUIndex);

            foreach (int seed in worldPersistentSeeds)
            {
                if (!package.TryGetUExport(seed, out ExportEntry seedExport))
                {
                    continue;
                }

                try
                {
                    covered.UnionWith(package.GetReferencedEntries(startatexport: seedExport));
                }
                catch
                {
                    // Ignore malformed graphs for this seed.
                }
            }

            covered.RemoveWhere(x => x <= 0 || !allowed.Contains(x));
            return covered;
        }

        private static HashSet<int> IncludeCoveredOuters(HashSet<int> coverage, Dictionary<int, ExportEntry> exportsByUIndex)
        {
            HashSet<int> expanded = coverage.ToHashSet();

            foreach (int uIndex in coverage.ToArray())
            {
                if (!exportsByUIndex.TryGetValue(uIndex, out ExportEntry export))
                {
                    continue;
                }

                IEntry parent = export.Parent;
                while (parent is ExportEntry parentExport)
                {
                    if (!exportsByUIndex.ContainsKey(parentExport.UIndex))
                    {
                        break;
                    }

                    expanded.Add(parentExport.UIndex);
                    parent = parentExport.Parent;
                }
            }

            return expanded;
        }

        private static HashSet<int> RefineCoverageWithInboundReferenceScan(
            HashSet<int> baselineCoverage,
            Dictionary<int, ExportEntry> exportsByUIndex,
            HashSet<int> alwaysCoveredReferrers = null,
            Action<int, int> progressCallback = null)
        {
            HashSet<int> covered = baselineCoverage.ToHashSet();
            HashSet<int> forcedReferrers = alwaysCoveredReferrers ?? [];
            List<ExportEntry> unresolved = exportsByUIndex.Values.Where(x => !covered.Contains(x.UIndex)).ToList();
            int total = unresolved.Count;
            Dictionary<int, HashSet<int>> inboundByTarget = [];

            for (int i = 0; i < unresolved.Count; i++)
            {
                ExportEntry target = unresolved[i];
                HashSet<int> inboundRefs = [];

                try
                {
                    Dictionary<IEntry, List<string>> inbound = target.GetEntriesThatReferenceThisOne();
                    foreach (ExportEntry inboundExport in inbound.Keys.OfType<ExportEntry>())
                    {
                        if (exportsByUIndex.ContainsKey(inboundExport.UIndex))
                        {
                            inboundRefs.Add(inboundExport.UIndex);
                        }
                    }
                }
                catch
                {
                    // Ignore individual scan failures.
                }

                inboundByTarget[target.UIndex] = inboundRefs;

                if (i == total - 1 || i % 25 == 0)
                {
                    progressCallback?.Invoke(i + 1, total);
                }
            }

            bool changed;
            do
            {
                changed = false;
                foreach (ExportEntry target in unresolved)
                {
                    if (covered.Contains(target.UIndex))
                    {
                        continue;
                    }

                    if (inboundByTarget.TryGetValue(target.UIndex, out HashSet<int> inboundRefs)
                        && inboundRefs.Any(x => covered.Contains(x) || forcedReferrers.Contains(x)))
                    {
                        covered.Add(target.UIndex);
                        changed = true;
                    }
                }
            } while (changed);

            return covered;
        }

        private static HashSet<int> GetWorldPersistentSubtreeMembers(Dictionary<int, ExportEntry> exportsByUIndex, HashSet<int> additionalAlwaysCovered = null)
        {
            HashSet<int> set = [];
            foreach ((int uIndex, ExportEntry export) in exportsByUIndex)
            {
                string path = export.InstancedFullPath;
                if (path == "TheWorld"
                    || path.StartsWith("TheWorld.PersistentLevel.", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("TheWorld.PersistentLevel", StringComparison.OrdinalIgnoreCase))
                {
                    set.Add(uIndex);
                }
            }

            if (additionalAlwaysCovered is not null)
            {
                set.UnionWith(additionalAlwaysCovered);
            }

            return set;
        }

        private static HashSet<int> GetMapImplicitCoverageSeeds(Dictionary<int, ExportEntry> exportsByUIndex)
        {
            HashSet<int> seeds = [];

            foreach ((int uIndex, ExportEntry export) in exportsByUIndex)
            {
                if (export.ClassName.StartsWith("SFXSeqAct_InitLoadingMovies", StringComparison.OrdinalIgnoreCase))
                {
                    seeds.Add(uIndex);
                }
            }

            return seeds;
        }

        private static HashSet<int> GetObjectReferencerDirectReferences(ExportEntry referencer, IEnumerable<int> allowedUIndexes)
        {
            if (referencer is null)
            {
                return [];
            }

            HashSet<int> allowed = allowedUIndexes.ToHashSet();
            var refs = referencer.GetProperty<ArrayProperty<ObjectProperty>>("ReferencedObjects");
            if (refs is null)
            {
                return [];
            }

            return refs
                .Select(x => x.Value)
                .Where(x => x > 0 && allowed.Contains(x))
                .ToHashSet();
        }

        private static Dictionary<int, HashSet<int>> BuildCoverageAdjacency(
            IMEPackage package,
            List<ExportEntry> exports,
            Dictionary<int, ExportEntry> exportsByUIndex,
            Action<int, int> progressCallback = null)
        {
            HashSet<int> exportUIndexes = exportsByUIndex.Keys.ToHashSet();
            Dictionary<int, HashSet<int>> adjacency = exportUIndexes.ToDictionary(x => x, _ => new HashSet<int>());

            Dictionary<int, List<int>> childMap = exports
                .Where(x => x.idxLink > 0 && exportUIndexes.Contains(x.idxLink))
                .Where(x => !exportsByUIndex.TryGetValue(x.idxLink, out ExportEntry parentExport) || parentExport.ClassName != "Package")
                .GroupBy(x => x.idxLink)
                .ToDictionary(g => g.Key, g => g.Select(x => x.UIndex).ToList());

            int total = exports.Count;
            for (int i = 0; i < exports.Count; i++)
            {
                ExportEntry export = exports[i];
                if (childMap.TryGetValue(export.UIndex, out List<int> children))
                {
                    foreach (int child in children)
                    {
                        adjacency[export.UIndex].Add(child);
                    }
                }

                try
                {
                    foreach (int referencedUIndex in GetDirectReferenceUIndexes(export))
                    {
                        if (referencedUIndex != export.UIndex
                            && exportUIndexes.Contains(referencedUIndex))
                        {
                            adjacency[export.UIndex].Add(referencedUIndex);
                        }
                    }
                }
                catch
                {
                    // Skip malformed/unsupported exports during graph generation.
                }

                if (i == total - 1 || i % 25 == 0)
                {
                    progressCallback?.Invoke(i + 1, total);
                }
            }

            return adjacency;
        }

        private static HashSet<int> GetDirectReferenceUIndexes(ExportEntry export)
        {
            HashSet<int> references = [];

            byte[] prePropBinary = export.GetPrePropBinary();
            if (export.HasStack)
            {
                if (prePropBinary.Length >= 8)
                {
                    references.Add(BitConverter.ToInt32(prePropBinary, 0));
                    references.Add(BitConverter.ToInt32(prePropBinary, 4));
                }
            }
            else if (export.TemplateOwnerClassIdx is var toci and >= 0)
            {
                if (prePropBinary.Length >= toci + 4)
                {
                    references.Add(BitConverter.ToInt32(prePropBinary, toci));
                }
            }

            if (export.SuperClass != null)
            {
                references.Add(export.idxSuperClass);
            }

            if (export.Archetype != null)
            {
                references.Add(export.idxArchetype);
            }

            if (export.Class != null)
            {
                references.Add(export.idxClass);
            }

            if (export.HasComponentMap)
            {
                foreach ((_, int index) in export.ComponentMap)
                {
                    references.Add(index + 1);
                }
            }

            try
            {
                PropertyCollection props = export.GetProperties();
                foreach (Property prop in props)
                {
                    CollectPropertyReferenceUIndexes(prop, references);
                }
            }
            catch
            {
                // Ignore malformed properties.
            }

            try
            {
                ObjectBinary bin = ObjectBinary.From(export);
                if (bin != null)
                {
                    foreach (int binRef in bin.GetUIndexes(export.Game))
                    {
                        references.Add(binRef);
                    }
                }
            }
            catch
            {
                // Ignore malformed binary.
            }

            references.RemoveWhere(x => x <= 0);
            return references;
        }

        private static void CollectPropertyReferenceUIndexes(Property prop, HashSet<int> references)
        {
            switch (prop)
            {
                case ObjectProperty op:
                    references.Add(op.Value);
                    break;
                case DelegateProperty dp:
                    references.Add(dp.Value.ContainingObjectUIndex);
                    break;
                case StructProperty sp:
                    foreach (Property nested in sp.Properties)
                    {
                        CollectPropertyReferenceUIndexes(nested, references);
                    }

                    break;
                case ArrayProperty<ObjectProperty> aop:
                    foreach (ObjectProperty objectProperty in aop)
                    {
                        references.Add(objectProperty.Value);
                    }

                    break;
                case ArrayProperty<StructProperty> asp:
                    foreach (StructProperty nestedStruct in asp)
                    {
                        foreach (Property nested in nestedStruct.Properties)
                        {
                            CollectPropertyReferenceUIndexes(nested, references);
                        }
                    }

                    break;
            }
        }

        private static HashSet<int> ExpandCoverage(IEnumerable<int> seedNodes, Dictionary<int, HashSet<int>> adjacency)
        {
            HashSet<int> covered = [];
            Stack<int> stack = new(seedNodes.Where(adjacency.ContainsKey));

            while (stack.Count > 0)
            {
                int current = stack.Pop();
                if (!covered.Add(current))
                {
                    continue;
                }

                foreach (int child in adjacency[current])
                {
                    if (!covered.Contains(child))
                    {
                        stack.Push(child);
                    }
                }
            }

            return covered;
        }

        private static Dictionary<int, int> BuildComponentIndex(List<List<int>> stronglyConnectedComponents)
        {
            Dictionary<int, int> componentByNode = [];
            for (int i = 0; i < stronglyConnectedComponents.Count; i++)
            {
                foreach (int node in stronglyConnectedComponents[i])
                {
                    componentByNode[node] = i;
                }
            }

            return componentByNode;
        }

        private static List<ExportEntry> GetRootCandidates(
            List<List<int>> stronglyConnectedComponents,
            Dictionary<int, int> componentByNode,
            Dictionary<int, HashSet<int>> adjacency,
            Dictionary<int, ExportEntry> exportsByUIndex)
        {
            int[] incomingCounts = new int[stronglyConnectedComponents.Count];
            foreach ((int node, HashSet<int> edges) in adjacency)
            {
                int fromComponent = componentByNode[node];
                foreach (int target in edges)
                {
                    int toComponent = componentByNode[target];
                    if (toComponent != fromComponent)
                    {
                        incomingCounts[toComponent]++;
                    }
                }
            }

            List<ExportEntry> roots = [];
            for (int i = 0; i < stronglyConnectedComponents.Count; i++)
            {
                if (incomingCounts[i] != 0)
                {
                    continue;
                }

                ExportEntry representative = stronglyConnectedComponents[i]
                    .Select(x => exportsByUIndex[x])
                    .OrderBy(GetOuterDepth)
                    .ThenBy(x => x.InstancedFullPath)
                    .First();
                roots.Add(representative);
            }

            return roots;
        }

        private static int GetOuterDepth(ExportEntry export)
        {
            int depth = 0;
            IEntry current = export;
            while (current?.Parent is not null)
            {
                depth++;
                current = current.Parent;
            }

            return depth;
        }

        private static List<List<int>> FindStronglyConnectedComponents(Dictionary<int, HashSet<int>> adjacency)
        {
            Dictionary<int, int> indexMap = [];
            Dictionary<int, int> lowMap = [];
            Stack<int> stack = [];
            HashSet<int> inStack = [];
            List<List<int>> components = [];
            int index = 0;

            void StrongConnect(int v)
            {
                indexMap[v] = index;
                lowMap[v] = index;
                index++;

                stack.Push(v);
                inStack.Add(v);

                foreach (int w in adjacency[v])
                {
                    if (!indexMap.ContainsKey(w))
                    {
                        StrongConnect(w);
                        lowMap[v] = Math.Min(lowMap[v], lowMap[w]);
                    }
                    else if (inStack.Contains(w))
                    {
                        lowMap[v] = Math.Min(lowMap[v], indexMap[w]);
                    }
                }

                if (lowMap[v] == indexMap[v])
                {
                    List<int> component = [];
                    int w;
                    do
                    {
                        w = stack.Pop();
                        inStack.Remove(w);
                        component.Add(w);
                    } while (w != v);

                    components.Add(component);
                }
            }

            foreach (int node in adjacency.Keys)
            {
                if (!indexMap.ContainsKey(node))
                {
                    StrongConnect(node);
                }
            }

            return components;
        }

        private static ObjectReferencerCoverageNode BuildCoverageTreeNode(
            ExportEntry export,
            bool isSelected,
            bool isRoot,
            Dictionary<int, List<ExportEntry>> childrenByParent,
            int coveredCount,
            HashSet<int> visibleUIndexes = null,
            Dictionary<int, ExportEntry> selectableRootsByUIndex = null,
            Dictionary<int, List<ExportEntry>> rootCandidatesByParent = null)
        {
            bool isSelectableRoot = selectableRootsByUIndex?.ContainsKey(export.UIndex) ?? false;
            bool isPackageFolder = export.ClassName == "Package";
            bool isDisplayOnlyFolder = isPackageFolder && !isSelectableRoot;

            int addsMissingCount = 0;
            if (visibleUIndexes is not null && isSelectableRoot)
            {
                addsMissingCount = visibleUIndexes.Count;
            }
            else if (visibleUIndexes is not null && isDisplayOnlyFolder && rootCandidatesByParent is not null
                     && rootCandidatesByParent.TryGetValue(export.UIndex, out List<ExportEntry> folderRoots))
            {
                HashSet<int> folderVisible = [];
                foreach (ExportEntry folderRoot in folderRoots)
                {
                    if (visibleUIndexes.Contains(folderRoot.UIndex))
                    {
                        folderVisible.Add(folderRoot.UIndex);
                    }
                }

                addsMissingCount = folderVisible.Count;
            }

            string suffix = isRoot
                ? (visibleUIndexes is null
                    ? $"  (covers {coveredCount})"
                    : $"  (adds {addsMissingCount} missing)")
                : string.Empty;

            var node = new ObjectReferencerCoverageNode
            {
                DisplayName = $"[{export.UIndex}] {export.InstancedFullPath} ({export.ClassName}){suffix}",
                UIndex = export.UIndex,
                IsRootCandidate = isSelectableRoot,
                Tag = export,
                IsSelected = isSelectableRoot && isSelected
            };

            if (!childrenByParent.TryGetValue(export.UIndex, out List<ExportEntry> children))
            {
                if (!isRoot && visibleUIndexes is not null && !visibleUIndexes.Contains(export.UIndex))
                {
                    return null;
                }

                return node;
            }

            foreach (ExportEntry child in children)
            {
                ObjectReferencerCoverageNode childNode = BuildCoverageTreeNode(
                    child,
                    isSelected,
                    false,
                    childrenByParent,
                    0,
                    visibleUIndexes,
                    selectableRootsByUIndex,
                    rootCandidatesByParent);
                if (childNode is not null)
                {
                    node.Children.Add(childNode);
                }
            }

            if (!isRoot && visibleUIndexes is not null && !visibleUIndexes.Contains(export.UIndex) && node.Children.Count == 0)
            {
                return null;
            }

            return node;
        }

        public static void BeccaSquidSelectiveTexturesToTfc(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            string tfcName = DetermineDlcModTextureTfcName(pew);
            if (string.IsNullOrWhiteSpace(tfcName))
            {
                MessageBox.Show(pew,
                    "Unable to determine target TFC name. Open a package under a non-official DLC_* folder first.",
                    "Move Selected Package Textures to TFC", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string targetTfcPath = FindTargetTfcPathInPackageParentStructure(pew, tfcName);

            List<ExportEntry> packageStoredTextures = [];
            foreach (ExportEntry textureExport in pew.Pcc.Exports.Where(x => x.ClassName == "Texture2D"))
            {
                try
                {
                    var texture = new UnrealTexture2D(textureExport);
                    if (texture.GetTopMip().IsPackageStored)
                    {
                        packageStoredTextures.Add(textureExport);
                    }
                }
                catch
                {
                    // Skip anything that cannot be parsed as a normal Texture2D payload.
                }
            }

            if (packageStoredTextures.Count == 0)
            {
                MessageBox.Show(pew,
                    "No package-stored Texture2D exports were found in this package.",
                    "Move Selected Package Textures to TFC", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            List<CheckedListItem> dialogItems = packageStoredTextures
                .OrderBy(x => x.InstancedFullPath)
                .Select(x => new CheckedListItem
                {
                    DisplayName = $"[{x.UIndex}] {x.InstancedFullPath}",
                    IsSelected = true,
                    Tag = x
                }).ToList();

            var dialog = new CheckedListDialog(
                dialogItems,
                "becca butchers squid's experiment: move selected package stored textures to tfc",
                $"Target TFC: {tfcName}\nTarget Path: {targetTfcPath}\n\nSelect the textures you want moved to TFC. Unchecked textures will remain package-stored.",
                pew,
                "Move Selected");
            dialog.DoubleClickItemHandler = item =>
            {
                if (item?.Tag is ExportEntry entry)
                {
                    pew.GoToNumber(entry.UIndex);
                    pew.Activate();
                }
            };

            dialog.Closed += (_, _) =>
            {
                if (!dialog.IsAccepted)
                {
                    return;
                }

                List<ExportEntry> selectedExports = dialog.GetSelectedItems()
                    .Select(x => x.Tag as ExportEntry)
                    .Where(x => x is not null)
                    .ToList();

                if (selectedExports.Count == 0)
                {
                    MessageBox.Show(pew,
                        "No textures were selected. No changes were made.",
                        "Move Selected Package Textures to TFC", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                int movedCount = 0;
                List<EntryStringPair> failed = [];
                foreach (ExportEntry textureExport in selectedExports)
                {
                    try
                    {
                        var texture = new UnrealTexture2D(textureExport);
                        if (!texture.GetTopMip().IsPackageStored)
                        {
                            continue;
                        }

                        var image = texture.ToImage(LegendaryExplorerCore.Textures.Image.getPixelFormatType(texture.TextureFormat));
                        var props = textureExport.GetProperties();
                        texture.Replace(image, props, forcedTFCName: tfcName, forcedTFCPath: targetTfcPath);
                        movedCount++;
                    }
                    catch (Exception ex)
                    {
                        failed.Add(new EntryStringPair(textureExport, $"[{textureExport.UIndex}] {textureExport.InstancedFullPath}: {ex.Message}"));
                    }
                }

                if (failed.Count > 0)
                {
                    new ListDialog(failed,
                        "Move Selected Package Textures to TFC",
                        $"Moved {movedCount} texture(s) to {tfcName}. Failed: {failed.Count}.",
                        pew, 900, 500).Show();
                }
                else
                {
                    MessageBox.Show(pew,
                        $"Moved {movedCount} texture(s) to {tfcName}.\n\nRemember to save the package.",
                        "Move Selected Package Textures to TFC", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            };

            dialog.Show();
            dialog.Activate();
        }

        private static string DetermineDlcModTextureTfcName(PackageEditorWindow pew)
        {
            var containingFolderInfo = Directory.GetParent(pew.Pcc.FilePath);
            if (containingFolderInfo is null)
            {
                return null;
            }

            DirectoryInfo current = containingFolderInfo;
            while (current != null)
            {
                if (current.Name.StartsWith("DLC_", StringComparison.InvariantCultureIgnoreCase))
                {
                    var possibleDLCName = current.Name;
                    if (!MEDirectories.OfficialDLC(pew.Pcc.Game).Contains(possibleDLCName))
                    {
                        return $"Textures_{possibleDLCName}";
                    }

                    break;
                }

                current = current.Parent;
            }

            return null;
        }

        private static string FindTargetTfcPathInPackageParentStructure(PackageEditorWindow pew, string tfcName)
        {
            string tfcFileName = $"{tfcName}.tfc";
            var packageDirInfo = Directory.GetParent(pew.Pcc.FilePath);
            if (packageDirInfo is null)
            {
                return Path.Combine(Path.GetDirectoryName(pew.Pcc.FilePath) ?? string.Empty, tfcFileName);
            }

            DirectoryInfo nearestCookedPcDir = null;
            DirectoryInfo current = packageDirInfo;
            while (current != null)
            {
                if (current.Name.StartsWith("CookedPC", StringComparison.InvariantCultureIgnoreCase))
                {
                    nearestCookedPcDir = current;
                }

                string candidatePath = Path.Combine(current.FullName, tfcFileName);
                if (File.Exists(candidatePath))
                {
                    return candidatePath;
                }

                if (current.Name.StartsWith("DLC_", StringComparison.InvariantCultureIgnoreCase))
                {
                    break;
                }

                current = current.Parent;
            }

            string baseDirectory = nearestCookedPcDir?.FullName ?? packageDirInfo.FullName;
            return Path.Combine(baseDirectory, tfcFileName);
        }

        public static void ScanAndRegenerateCorruptedSmallBlockCompressedMips(PackageEditorWindow pew)
        {
            if (pew?.Pcc is null)
            {
                return;
            }

            List<CorruptedSmallMipIssue> detectedIssues = FindCorruptedSmallMipIssues(pew.Pcc, out int scannedTextures);
            HashSet<int> textureIdsToRepair = detectedIssues.Select(x => x.TextureExport.UIndex).ToHashSet();

            if (textureIdsToRepair.Count == 0)
            {
                MessageBox.Show(pew,
                    $"Scanned {scannedTextures} block-compressed textures. No corrupted 2x2/1x1 mips were detected.",
                    "Small Mip Corruption Scan", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            List<CheckedListItem> dialogItems = detectedIssues.Select(issue => new CheckedListItem
            {
                DisplayName = issue.ToEntryStringPair().Message,
                IsSelected = true,
                Tag = issue
            }).ToList();

            var dialog = new CheckedListDialog(
                dialogItems,
                "Potentially Corrupted Small Mips",
                $"Found {detectedIssues.Count} potentially corrupted 2x2/1x1 block-compressed mips.\n\nDouble-click an item to jump to the export. Uncheck any items you do not want to repair.",
                pew,
                "Regenerate Mips");
            dialog.DoubleClickItemHandler = item =>
            {
                if (item?.Tag is CorruptedSmallMipIssue issue)
                {
                    pew.GoToNumber(issue.TextureExport.UIndex);
                    pew.Activate();
                }
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            textureIdsToRepair = dialog.GetSelectedItems()
                .Select(i => i.Tag as CorruptedSmallMipIssue)
                .Where(i => i is not null)
                .Select(i => i.TextureExport.UIndex)
                .ToHashSet();

            if (textureIdsToRepair.Count == 0)
            {
                MessageBox.Show(pew,
                    "No items were selected for regeneration.",
                    "Regenerate Corrupted Small Mips", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int repairedTextures = 0;
            List<EntryStringPair> failures = [];
            foreach (ExportEntry textureExport in pew.Pcc.Exports.Where(x => textureIdsToRepair.Contains(x.UIndex)))
            {
                try
                {
                    RegenerateOnlySmallMips(textureExport);
                    repairedTextures++;
                }
                catch (Exception ex)
                {
                    string firstLine = ex.Message?.Split('\n').FirstOrDefault() ?? ex.GetType().Name;
                    failures.Add(new EntryStringPair(textureExport,
                        $"#{textureExport.UIndex,-6} {textureExport.InstancedFullPath}: Failed to regenerate mips ({firstLine})"));
                }
            }

            List<CorruptedSmallMipIssue> remainingIssues = FindCorruptedSmallMipIssues(pew.Pcc, out _)
                .Where(issue => textureIdsToRepair.Contains(issue.TextureExport.UIndex))
                .ToList();

            if (!failures.Any() && !remainingIssues.Any())
            {
                MessageBox.Show(pew,
                    $"Regenerated mip chains for {repairedTextures} texture(s). No corrupted 2x2/1x1 block-compressed mips remain in those textures.",
                    "Regenerate Corrupted Small Mips", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            List<EntryStringPair> resultEntries = [];
            resultEntries.AddRange(failures);
            resultEntries.AddRange(remainingIssues.Select(issue => issue.ToEntryStringPair("Still corrupted after regeneration")));

            ListDialog resultDialog = new(resultEntries,
                "Regenerate Corrupted Small Mips Results",
                $"Repaired {repairedTextures}/{textureIdsToRepair.Count} textures. {remainingIssues.Count} issue(s) remain and {failures.Count} texture(s) failed to regenerate.",
                pew, 1200, 500)
            {
                DoubleClickEntryHandler = entryItem =>
                {
                    if (entryItem?.Entry is IEntry entryToSelect)
                    {
                        pew.GoToNumber(entryToSelect.UIndex);
                        pew.Activate();
                    }
                }
            };
            resultDialog.Show();
        }

        public static void ScanFolderForCorruptedSmallBlockCompressedMips(PackageEditorWindow pew)
        {
            if (pew is null)
            {
                return;
            }

            var folderDialog = new CommonOpenFileDialog("Select folder to scan")
            {
                IsFolderPicker = true,
                EnsurePathExists = true,
                Multiselect = false
            };

            if (folderDialog.ShowDialog(pew) != CommonFileDialogResult.Ok || string.IsNullOrWhiteSpace(folderDialog.FileName))
            {
                return;
            }

            string rootPath = folderDialog.FileName;
            HashSet<string> packageExtensions = new(StringComparer.OrdinalIgnoreCase)
            {
                ".pcc", ".upk", ".sfm", ".u", ".udk"
            };

            List<string> packageFiles = Directory
                .EnumerateFiles(rootPath, "*", SearchOption.AllDirectories)
                .Where(path => packageExtensions.Contains(Path.GetExtension(path)))
                .ToList();

            if (!packageFiles.Any())
            {
                MessageBox.Show(pew,
                    "No package files were found in the selected folder.",
                    "Scan Folder for Corrupted Small Mips", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int scannedPackages = 0;
            int filesWithCorruption = 0;
            int skippedFiles = 0;
            List<string> affectedFiles = [];

            foreach (string filePath in packageFiles)
            {
                try
                {
                    using IMEPackage package = MEPackageHandler.OpenMEPackage(filePath, forceLoadFromDisk: true);
                    List<CorruptedSmallMipIssue> issues = FindCorruptedSmallMipIssues(package, out _);
                    scannedPackages++;
                    if (!issues.Any())
                    {
                        continue;
                    }

                    filesWithCorruption++;
                    string firstReason = issues[0].Details;
                    affectedFiles.Add($"{issues.Count,4} issue(s) | {filePath} | {firstReason}");
                }
                catch
                {
                    skippedFiles++;
                }
            }

            if (!affectedFiles.Any())
            {
                MessageBox.Show(pew,
                    $"Scanned {scannedPackages} package files. No corrupted 2x2/1x1 mips were detected. Skipped {skippedFiles} file(s).",
                    "Scan Folder for Corrupted Small Mips", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            ListDialog dialog = new(affectedFiles,
                "Files With Corrupted Small Mips",
                $"Found {filesWithCorruption} file(s) with corrupted 2x2/1x1 mips out of {scannedPackages} scanned package file(s). Skipped {skippedFiles} file(s).",
                pew, 1400, 600);
            dialog.Show();
        }

        private static List<CorruptedSmallMipIssue> FindCorruptedSmallMipIssues(IMEPackage package, out int scannedTextures)
        {
            scannedTextures = 0;
            List<CorruptedSmallMipIssue> issues = [];

            foreach (ExportEntry textureExport in package.Exports.Where(x => !x.IsDefaultObject && x.IsTexture()))
            {
                UnrealTexture2D texture;
                try
                {
                    texture = new UnrealTexture2D(textureExport);
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(texture.TextureFormat))
                {
                    continue;
                }

                PixelFormat pixelFormat;
                try
                {
                    pixelFormat = Image.getPixelFormatType(texture.TextureFormat);
                }
                catch
                {
                    continue;
                }

                if (!IsBlockCompressedFormat(pixelFormat))
                {
                    continue;
                }

                scannedTextures++;

                foreach (UnrealTexture2DMipInfo mip in texture.Mips.Where(m => m.storageType != StorageTypes.empty && IsSmallMip(m.width, m.height)))
                {
                    int expectedSize = GetExpectedBlockCompressedMipSize(mip.width, mip.height, pixelFormat);
                    if (mip.uncompressedSize <= 0 || mip.compressedSize <= 0)
                    {
                        issues.Add(new CorruptedSmallMipIssue(textureExport,
                            $"{mip.width}x{mip.height} {mip.storageType}: Null/empty mip metadata (UncompressedSize={mip.uncompressedSize}, CompressedSize={mip.compressedSize})"));
                        continue;
                    }

                    if (mip.uncompressedSize != expectedSize)
                    {
                        issues.Add(new CorruptedSmallMipIssue(textureExport,
                            $"{mip.width}x{mip.height} {mip.storageType}: UncompressedSize={mip.uncompressedSize}, expected {expectedSize}"));
                        continue;
                    }

                    try
                    {
                        byte[] mipData = UnrealTexture2D.GetTextureData(mip, textureExport.Game);
                        if (mipData is null || mipData.Length != expectedSize)
                        {
                            issues.Add(new CorruptedSmallMipIssue(textureExport,
                                $"{mip.width}x{mip.height} {mip.storageType}: Loaded {mipData?.Length ?? 0} bytes, expected {expectedSize}"));
                            continue;
                        }

                        if (mipData.All(b => b == 0))
                        {
                            issues.Add(new CorruptedSmallMipIssue(textureExport,
                                $"{mip.width}x{mip.height} {mip.storageType}: Mip payload is blank/all zeroes"));
                        }
                    }
                    catch (Exception ex)
                    {
                        string firstLine = ex.Message?.Split('\n').FirstOrDefault() ?? ex.GetType().Name;
                        issues.Add(new CorruptedSmallMipIssue(textureExport,
                            $"{mip.width}x{mip.height} {mip.storageType}: Failed to read mip ({firstLine})"));
                    }
                }
            }

            return issues;
        }

        private sealed class CorruptedSmallMipIssue
        {
            public CorruptedSmallMipIssue(ExportEntry textureExport, string details)
            {
                TextureExport = textureExport;
                Details = details;
            }

            public ExportEntry TextureExport { get; }
            public string Details { get; }

            public EntryStringPair ToEntryStringPair(string prefix = null)
            {
                string messagePrefix = string.IsNullOrWhiteSpace(prefix) ? string.Empty : $"{prefix}: ";
                return new EntryStringPair(TextureExport,
                    $"#{TextureExport.UIndex,-6} {TextureExport.InstancedFullPath} | {messagePrefix}{Details}");
            }
        }

        public static void DumpPackageToT3D(IMEPackage package)
        {
            var levelExport = package.Exports.FirstOrDefault(x => x.ObjectName == "Level" && x.ClassName == "PersistentLevel");
            if (levelExport != null)
            {
                var level = ObjectBinary.From<Level>(levelExport);
                foreach (var actoruindex in level.Actors)
                {
                    if (package.TryGetUExport(actoruindex, out var actorExport))
                    {
                        switch (actorExport.ClassName)
                        {
                            case "StaticMesh":
                                var sm = ObjectBinary.From<StaticMesh>(actorExport);

                                // Look at vars in sm to find what you need
                                //ExportT3D(sm, "FILENAMEHERE.txt", null); //??
                                break;
                            case "StaticMeshCollectionActor":

                                break;
                        }
                    }
                }
            }
        }

        // Might already be in ME3EXP?
        //A function for converting radians to unreal rotation units (necessary for UDK)
        private static float RadianToUnrealDegrees(float Angle)
        {
            return Angle * (32768 / 3.1415f);
        }

        // Might already be in ME3EXP?
        //A function for converting radians to degrees
        private static float RadianToDegrees(float Angle)
        {
            return Angle * (180 / 3.1415f);
        }

        private sealed class ClosestLightResult
        {
            public IEntry Entry { get; init; }
            public Vector3 Location { get; init; }
            public float DistanceSquared { get; init; }
            public string Description { get; init; }

            public EntryStringPair ToEntryStringPair()
            {
                float distance = MathF.Sqrt(DistanceSquared);
                return new EntryStringPair(Entry,
                    $"{distance,9:F2} uu  ({Location.X,9:F2}, {Location.Y,9:F2}, {Location.Z,9:F2})  {Description}");
            }
        }

        private static ClosestLightResult TryCreateClosestLightResult(ExportEntry lightComponent, Vector3 target, HashSet<int> persistentActorIds)
        {
            if (!TryGetPlacedLightEntry(lightComponent, persistentActorIds, out IEntry displayEntry))
            {
                return null;
            }

            if (!TryGetLightWorldPosition(lightComponent, out Vector3 worldPosition))
            {
                return null;
            }

            return new ClosestLightResult
            {
                Entry = displayEntry,
                Location = worldPosition,
                DistanceSquared = Vector3.DistanceSquared(worldPosition, target),
                Description = FormatLightDescription(displayEntry, lightComponent, worldPosition)
            };
        }

        private static string FormatLightDescription(IEntry displayEntry, ExportEntry lightComponent, Vector3 worldPosition)
        {
            string entryPath = displayEntry.InstancedFullPath;
            if (!ReferenceEquals(displayEntry, lightComponent))
            {
                entryPath += $"  [{lightComponent.ObjectName.Instanced}]";
            }

            return $"{displayEntry.UIndex,7}  {displayEntry.ClassName,-28}  {entryPath}";
        }

        private static bool TryGetPlacedLightEntry(ExportEntry lightComponent, HashSet<int> persistentActorIds, out IEntry displayEntry)
        {
            if (lightComponent.Parent is ExportEntry parent)
            {
                if (parent.ClassName == "StaticLightCollectionActor")
                {
                    displayEntry = persistentActorIds is null || persistentActorIds.Contains(parent.UIndex)
                        ? lightComponent
                        : null;
                    return displayEntry is not null;
                }

                if (parent.IsA("Light") && (persistentActorIds is null || persistentActorIds.Contains(parent.UIndex)))
                {
                    displayEntry = parent;
                    return true;
                }
            }

            displayEntry = null;
            return false;
        }

        private static bool TryGetLightWorldPosition(ExportEntry lightComponent, out Vector3 worldPosition)
        {
            if (StaticCollectionActor.TryGetStaticCollectionActorAndIndex(lightComponent, out StaticCollectionActor sca, out int index))
            {
                worldPosition = GetComponentWorldPosition(lightComponent, sca.LocalToWorldTransforms[index]);
                return true;
            }

            if (lightComponent.Parent is ExportEntry parentActor)
            {
                worldPosition = GetComponentWorldPosition(lightComponent, GetActorLocalToWorld(parentActor));
                return true;
            }

            worldPosition = Vector3.Zero;
            return false;
        }

        private static Vector3 GetComponentWorldPosition(ExportEntry componentExport, Matrix4x4 parentMatrix)
        {
            PropertyCollection props = componentExport.GetCondensedProperties();
            StructProperty translationProp = props.GetProp<StructProperty>("Translation");
            StructProperty rotationProp = props.GetProp<StructProperty>("Rotation");
            StructProperty scale3DProp = props.GetProp<StructProperty>("Scale3D");

            Vector3 translation = translationProp is not null ? CommonStructs.GetVector3(translationProp) : Vector3.Zero;
            Vector3 scale3D = scale3DProp is not null ? CommonStructs.GetVector3(scale3DProp) : Vector3.One;
            Rotator rotation = rotationProp is not null ? CommonStructs.GetRotator(rotationProp) : new Rotator(0, 0, 0);
            float scale = props.GetProp<FloatProperty>("Scale")?.Value ?? 1f;
            bool absoluteTranslation = props.GetProp<BoolProperty>("AbsoluteTranslation")?.Value ?? false;
            bool absoluteRotation = props.GetProp<BoolProperty>("AbsoluteRotation")?.Value ?? false;
            bool absoluteScale = props.GetProp<BoolProperty>("AbsoluteScale")?.Value ?? false;

            if (absoluteTranslation)
            {
                parentMatrix.Translation = Vector3.Zero;
            }
            if (absoluteRotation || absoluteScale)
            {
                Vector3 x = parentMatrix.GetAxis(0);
                Vector3 y = parentMatrix.GetAxis(1);
                Vector3 z = parentMatrix.GetAxis(2);

                if (absoluteScale)
                {
                    x = x.Normal();
                    y = y.Normal();
                    z = z.Normal();
                }
                if (absoluteRotation)
                {
                    x = new Vector3(x.Length(), 0, 0);
                    y = new Vector3(0, y.Length(), 0);
                    z = new Vector3(0, 0, z.Length());
                }

                parentMatrix[0, 0] = x.X; parentMatrix[0, 1] = x.Y; parentMatrix[0, 2] = x.Z;
                parentMatrix[1, 0] = y.X; parentMatrix[1, 1] = y.Y; parentMatrix[1, 2] = y.Z;
                parentMatrix[2, 0] = z.X; parentMatrix[2, 1] = z.Y; parentMatrix[2, 2] = z.Z;
            }

            Matrix4x4 localToWorld = ActorUtils.ComposeLocalToWorld(translation, rotation, scale * scale3D) * parentMatrix;
            return localToWorld.Translation;
        }

        private static Matrix4x4 GetActorLocalToWorld(ExportEntry actorExport)
        {
            PropertyCollection props = actorExport.GetCondensedProperties();
            string locationPropName = actorExport.Game.IsGame3() ? "location" : "Location";
            StructProperty locationProp = props.GetProp<StructProperty>(locationPropName) ?? props.GetProp<StructProperty>("Location");
            StructProperty rotationProp = props.GetProp<StructProperty>("Rotation");
            StructProperty drawScale3DProp = props.GetProp<StructProperty>("DrawScale3D");
            StructProperty prePivotProp = props.GetProp<StructProperty>("PrePivot");

            Vector3 location = locationProp is not null ? CommonStructs.GetVector3(locationProp) : Vector3.Zero;
            Vector3 drawScale3D = drawScale3DProp is not null ? CommonStructs.GetVector3(drawScale3DProp) : Vector3.One;
            Vector3 prePivot = prePivotProp is not null ? CommonStructs.GetVector3(prePivotProp) : Vector3.Zero;
            Rotator rotation = rotationProp is not null ? CommonStructs.GetRotator(rotationProp) : new Rotator(0, 0, 0);
            float drawScale = props.GetProp<FloatProperty>("DrawScale")?.Value ?? 1f;
            return ActorUtils.ComposeLocalToWorld(location, rotation, drawScale * drawScale3D, prePivot);
        }

        private static HashSet<int> GetPersistentLevelActorIds(IMEPackage pcc)
        {
            ExportEntry persistentLevel = pcc.FindExport("TheWorld.PersistentLevel")
                                         ?? pcc.Exports.FirstOrDefault(x => x.ClassName == "Level" && x.ObjectName == "PersistentLevel");
            if (persistentLevel is null)
            {
                return null;
            }

            Level level = ObjectBinary.From<Level>(persistentLevel);
            return level.Actors.Where(uIndex => uIndex > 0).ToHashSet();
        }

        private static bool TryGetReferencePosition(ExportEntry export, out Vector3 position)
        {
            if (export.IsA("LightComponent"))
            {
                return TryGetLightWorldPosition(export, out position);
            }

            if (export.IsA("Actor"))
            {
                position = GetActorLocalToWorld(export).Translation;
                return true;
            }

            position = Vector3.Zero;
            return false;
        }

        private static bool IsSmallMip(int width, int height)
        {
            return (width == 2 && height == 2) || (width == 1 && height == 1);
        }

        private static void RegenerateOnlySmallMips(ExportEntry textureExport)
        {
            UnrealTexture2D texture = new UnrealTexture2D(textureExport);
            if (string.IsNullOrWhiteSpace(texture.TextureFormat))
            {
                throw new Exception("Texture has no format property");
            }

            PixelFormat format = Image.getPixelFormatType(texture.TextureFormat);
            if (!IsBlockCompressedFormat(format))
            {
                throw new Exception("Texture format is not block-compressed");
            }

            UnrealTexture2DMipInfo topMip = texture.GetTopMip() ?? throw new Exception("Texture has no non-empty mips");
            byte[] topMipData = UnrealTexture2D.GetTextureData(topMip, textureExport.Game);
            Image regenerated = new(new List<MipMap> { new(topMipData, topMip.width, topMip.height, format) }, format);
            regenerated.correctMips(format);

            UTexture2D textureBinary = textureExport.GetBinaryData<UTexture2D>();
            bool storeExternally = ((StorageFlags)topMip.storageType).Has(StorageFlags.externalFile);
            string textureCacheName = topMip.TextureCacheName;
            Guid tfcGuid = Guid.Empty;
            string tfcPath = null;

            if (storeExternally)
            {
                if (string.IsNullOrWhiteSpace(textureCacheName))
                {
                    throw new Exception("Top mip is external but TextureCacheName is missing");
                }

                if (textureExport.Game == MEGame.ME1)
                {
                    throw new Exception("External small-mip regeneration is not supported for ME1 textures");
                }

                tfcPath = ResolveTextureCachePathForWrite(textureExport, textureCacheName);
                using FileStream tfcStream = new(tfcPath, FileMode.OpenOrCreate, FileAccess.ReadWrite);
                if (tfcStream.Length >= 16)
                {
                    tfcGuid = tfcStream.ReadGuid();
                }
                else
                {
                    tfcGuid = Guid.NewGuid();
                    tfcStream.WriteGuid(tfcGuid);
                }
            }

            bool modified = false;

            foreach (UnrealTexture2DMipInfo existingMipInfo in texture.Mips.Where(m => m.storageType != StorageTypes.empty && IsSmallMip(m.width, m.height)))
            {
                MipMap regeneratedMip = regenerated.mipMaps.FirstOrDefault(m => m.origWidth == existingMipInfo.width && m.origHeight == existingMipInfo.height);
                if (regeneratedMip is null)
                {
                    continue;
                }

                int binaryMipIndex = textureBinary.Mips.Count - existingMipInfo.index;
                if (binaryMipIndex < 0 || binaryMipIndex >= textureBinary.Mips.Count)
                {
                    continue;
                }

                UTexture2D.Texture2DMipMap binaryMip = textureBinary.Mips[binaryMipIndex];
                binaryMip.StorageType = topMip.storageType;
                binaryMip.UncompressedSize = regeneratedMip.data.Length;

                if (!storeExternally)
                {
                    if (binaryMip.StorageType is StorageTypes.pccLZO or StorageTypes.pccZlib or StorageTypes.pccOodle)
                    {
                        byte[] compressedMip = TextureCompression.CompressTexture(regeneratedMip.data, binaryMip.StorageType);
                        binaryMip.CompressedSize = compressedMip.Length;
                        binaryMip.Mip = compressedMip;
                    }
                    else
                    {
                        binaryMip.CompressedSize = regeneratedMip.data.Length;
                        binaryMip.Mip = regeneratedMip.data;
                    }
                }
                else
                {
                    byte[] externalPayload = binaryMip.StorageType switch
                    {
                        StorageTypes.extLZO or StorageTypes.extZlib or StorageTypes.extOodle => TextureCompression.CompressTexture(regeneratedMip.data, binaryMip.StorageType),
                        _ => regeneratedMip.data
                    };

                    using FileStream tfcStream = new(tfcPath, FileMode.Open, FileAccess.ReadWrite);
                    tfcStream.Seek(0, SeekOrigin.End);
                    binaryMip.DataOffset = (int)tfcStream.Position;
                    binaryMip.CompressedSize = externalPayload.Length;
                    tfcStream.Write(externalPayload, 0, externalPayload.Length);

                    // External mip payload is not serialized in the package binary.
                    binaryMip.Mip = [];
                }

                textureBinary.Mips[binaryMipIndex] = binaryMip;
                modified = true;
            }

            if (!modified)
            {
                throw new Exception("No eligible 2x2/1x1 mips were found to replace");
            }

            PropertyCollection props = textureExport.GetProperties();
            if (storeExternally)
            {
                props.AddOrReplaceProp(new NameProperty(textureCacheName, "TextureFileCacheName"));
                props.AddOrReplaceProp(tfcGuid.ToGuidStructProp("TFCFileGuid"));
                textureExport.WriteProperties(props);
            }

            textureExport.WriteBinary(textureBinary);
        }

        private static string ResolveTextureCachePathForWrite(ExportEntry textureExport, string textureCacheName)
        {
            string tfcArchiveName = textureCacheName + ".tfc";
            string localDirectoryTfcPath = Path.Combine(Path.GetDirectoryName(textureExport.FileRef.FilePath), tfcArchiveName);
            if (File.Exists(localDirectoryTfcPath))
            {
                return localDirectoryTfcPath;
            }

            var gameFiles = MELoadedFiles.GetFilesLoadedInGame(textureExport.Game, includeTFCs: true);
            if (gameFiles.TryGetValue(tfcArchiveName, out string archivePath))
            {
                return archivePath;
            }

            return localDirectoryTfcPath;
        }

        private static bool IsBlockCompressedFormat(PixelFormat format)
        {
            return format is PixelFormat.DXT1 or PixelFormat.DXT3 or PixelFormat.DXT5 or PixelFormat.ATI2 or PixelFormat.BC5 or PixelFormat.BC7;
        }

        private static int GetExpectedBlockCompressedMipSize(int width, int height, PixelFormat format)
        {
            int paddedWidth = Math.Max(width, 4);
            int paddedHeight = Math.Max(height, 4);
            return MipMap.getBufferSize(paddedWidth, paddedHeight, format);
        }

        public static void ExportT3D(StaticMesh staticMesh, string Filename, Matrix4x4 m, Vector3 IncScale3D)
        {
            StreamWriter Writer = new StreamWriter(Filename, true);

            Vector3 Rotator = new Vector3(MathF.Atan2(m.M32, m.M33), MathF.Asin(-1 * m.M31), MathF.Atan2(-1 * m.M21, m.M11));
            float RotatorX = Rotator.X;
            RotatorX = RadianToDegrees(RotatorX);
            float RotatorY = Rotator.Y;
            RotatorY = RadianToDegrees(RotatorY);
            float RotatorZ = Rotator.Z;
            RotatorZ = RadianToDegrees(RotatorZ);

            Vector3 Location = new Vector3(m.M41, m.M42, m.M43);

            //Only rotation, location, scale, actor name and model name are needed for a level recreation, everything else is just a placeholder
            //Need to override ToString to use US CultureInfo to avoid "commas instead of dots" bug
            //Indexes here is just to make names unique
            if (staticMesh != null)
            {
                Writer.WriteLine($"Begin Actor Class=StaticMeshActor Name={staticMesh.Export.ObjectName} Archetype=StaticMeshActor'/Script/Engine.Default__StaticMeshActor'");
                Writer.WriteLine("        Begin Object Class=StaticMeshComponent Name=\"StaticMeshComponent0\" Archetype=StaticMeshComponent'/Script/Engine.Default__StaticMeshActor:StaticMeshComponent0'");
                Writer.WriteLine("        End Object");
                Writer.WriteLine("        Begin Object Name=\"StaticMeshComponent0\"");
                Writer.WriteLine("            StaticMesh=StaticMesh'/Game/ME3/ME3Architecture/Static/" + staticMesh.Export.ObjectName + "." + staticMesh.Export.ObjectName + "'"); //oriignal code was duplicated
                Writer.WriteLine("            RelativeLocation=(X=" + Location.X.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Y=" + Location.Y.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Z=" + Location.Z.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
                Writer.WriteLine("            RelativeRotation=(Pitch=" + RotatorY.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Yaw=" + RotatorZ.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Roll=" + RotatorX.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + ")");
                Writer.WriteLine("            RelativeScale3D=(X=" + IncScale3D.X.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Y=" + IncScale3D.Y.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Z=" + IncScale3D.Z.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + ")");
                Writer.WriteLine("        End Object");
                Writer.WriteLine("        StaticMeshComponent=StaticMeshComponent0");
                Writer.WriteLine($"        ActorLabel=\"{staticMesh.Export.ObjectName}\"");
                Writer.WriteLine("End Actor");
            }
            Writer.Close();
        }

        //UDK version, need to figure out how to apply rotation properly
        public static void ExportT3D_UDK(StaticMesh STM, string Filename, Matrix4x4 m, Vector3 IncScale3D)
        {
            StreamWriter Writer = new StreamWriter(Filename, true);

            Vector3 Rotator = new Vector3(MathF.Atan2(m.M32, m.M33), MathF.Asin(-1 * m.M31), MathF.Atan2(-1 * m.M21, m.M11));
            float RotatorX = Rotator.X;
            RotatorX = RadianToUnrealDegrees(RotatorX);
            float RotatorY = Rotator.Y;
            RotatorY = RadianToUnrealDegrees(RotatorY);
            float RotatorZ = Rotator.Z;
            RotatorZ = RadianToUnrealDegrees(RotatorZ);

            Vector3 Location = new Vector3(m.M41, m.M42, m.M43);

            if (STM != null)
            {
                Writer.WriteLine("      Begin Actor Class=StaticMeshActor Name=STMC_" + STM.Export.ObjectName.Number + " Archetype=StaticMeshActor'Engine.Default__StaticMeshActor'");
                Writer.WriteLine("          Begin Object Class=StaticMeshComponent Name=STMC_" + STM.Export.ObjectName.Number + " ObjName=" + STM.Export.ObjectName.Instanced + " Archetype=StaticMeshComponent'Engine.Default__StaticMeshActor:StaticMeshComponent0'");
                Writer.WriteLine("              StaticMesh=StaticMesh'A_Cathedral.Static." + STM.Export.ObjectName + "'");
                Writer.WriteLine("              LODData(0)=");
                Writer.WriteLine("              VertexPositionVersionNumber=1");
                Writer.WriteLine("              ReplacementPrimitive=None");
                Writer.WriteLine("              bAllowApproximateOcclusion=True");
                Writer.WriteLine("              bForceDirectLightMap=True");
                Writer.WriteLine("              bUsePrecomputedShadows=True");
                Writer.WriteLine("              LightingChannels=(bInitialized=True,Static=True)");
                Writer.WriteLine("              Name=\"" + STM.Export.ObjectName + "_" + STM.Export.ObjectName.Number + "\"");
                Writer.WriteLine("              ObjectArchetype=StaticMeshComponent'Engine.Default__StaticMeshActor:StaticMeshComponent0'");
                Writer.WriteLine("          End Object");
                Writer.WriteLine("          StaticMeshComponent=StaticMeshComponent'" + STM.Export.ObjectName.Instanced + "'");
                Writer.WriteLine("          Components(0)=StaticMeshComponent'" + STM.Export.ObjectName.Instanced + "'");
                Writer.WriteLine("          Location=(X=" + Location.X.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Y=" + Location.Y.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Z=" + Location.Z.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
                Writer.WriteLine("          Rotation=(Pitch=" + RotatorY.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                "Yaw=" + RotatorZ.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Roll=" + RotatorX.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + ")");
                Writer.WriteLine("          DrawScale=(X=" + IncScale3D.X.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Y=" + IncScale3D.Y.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "," +
                "Z=" + IncScale3D.Z.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + ")");
                Writer.WriteLine("          CreationTime=1.462282");
                Writer.WriteLine("          Tag=\"StaticMeshActor\"");
                Writer.WriteLine("          CollisionComponent=StaticMeshComponent'" + STM.Export.ObjectName + "'");
                Writer.WriteLine("          Name=\"STMC_" + STM.Export.ObjectName.Number.ToString("D") + "\"");
                Writer.WriteLine("          ObjectArchetype=StaticMeshActor'Engine.Default__StaticMeshActor'");
                Writer.WriteLine("      End Actor");
            }
            Writer.Close();
        }

        //an attempt to recreate the assembling process in MaxScript similar to unreal t3d
        //Rotation is buggy, doesn't properly for now
        public static void ExportT3D_MS(StaticMesh STM, string Filename, Matrix4x4 m, Vector3 IncScale3D)
        {
            StreamWriter Writer = new StreamWriter(Filename, true);

            Vector3 Rotator = new Vector3(MathF.Atan2(m.M32, m.M33), MathF.Asin(-1 * m.M31), MathF.Atan2(-1 * m.M21, m.M11));
            float RotatorX = Rotator.X;
            RotatorX = RadianToDegrees(RotatorX);
            float RotatorY = Rotator.Y;
            RotatorY = RadianToDegrees(RotatorY);
            float RotatorZ = Rotator.Z;
            RotatorZ = RadianToDegrees(RotatorZ);

            Vector3 Location = new Vector3(m.M41, m.M42, m.M43);

            if (STM != null)
            {
                Writer.WriteLine($"{STM.Export.ObjectName} = instance ${STM.Export.ObjectName}");
                Writer.WriteLine($"{STM.Export.ObjectName}.name = \"{STM.Export.ObjectName}\" --name the copy as \"{STM.Export.ObjectName}\"");
                Writer.WriteLine("$" + STM.Export.ObjectName + ".Position=[" + Location.X.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    ", " + Location.Y.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    ", " + Location.Z.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "]");
                Writer.WriteLine("$" + STM.Export.ObjectName + ".scale=[" + IncScale3D.X.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    ", " + IncScale3D.Y.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    ", " + IncScale3D.Z.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) + "]");
                Writer.WriteLine("--Setting the rotation");
                Writer.WriteLine("fn SetObjectRotation obj rx ry rz =");
                Writer.WriteLine("(");
                Writer.WriteLine("-- Reset the object's transformation matrix so that");
                Writer.WriteLine("-- it only includes position and scale information.");
                Writer.WriteLine("-- Doing this clears out any previous object rotation.");
                Writer.WriteLine("local translateMat = transMatrix obj.transform.pos");
                Writer.WriteLine("local scaleMat = scaleMatrix obj.transform.scale");
                Writer.WriteLine("obj.transform = scaleMat * translateMat");
                Writer.WriteLine("-- Perform each axis rotation individually");
                Writer.WriteLine("rotate obj (angleaxis rx [1,0,0])");
                Writer.WriteLine("rotate obj (angleaxis ry [0,1,0])");
                Writer.WriteLine("rotate obj (angleaxis rz [0,0,1])");
                Writer.WriteLine(")");
                Writer.WriteLine("-- Set currently selected Object's rotation to " + RotatorX.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    " " + RotatorY.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    " " + RotatorZ.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
                Writer.WriteLine("SetObjectRotation $" + STM.Export.ObjectName +
                    " " + RotatorX.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    " " + RotatorY.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")) +
                    " " + RotatorZ.ToString("F3", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
                Writer.WriteLine("-------------------------------------------------------");
                Writer.WriteLine("-------------------------------------------------------");
            }
            Writer.Close();
        }

        public static void AddPresetGroup(string preset, PackageEditorWindow pew)
        {
            if (pew.SelectedItem != null && pew.SelectedItem.Entry != null && pew.Pcc != null)
            {
                var game = pew.Pcc.Game;

                if (!(game.IsGame3() || game.IsGame2()))
                {
                    MessageBox.Show("This experiment is not available for ME1/LE1 files.", "Warning", MessageBoxButton.OK);
                    return;
                }

                if (pew.SelectedItem.Entry.ClassName != "InterpData")
                {
                    MessageBox.Show("InterpData not selected.", "Warning", MessageBoxButton.OK);
                    return;
                }

                if (pew.SelectedItem.Entry is not ExportEntry interp)
                    return;

                switch (preset)
                {
                    case "Director":
                        MatineeHelper.AddPreset(preset, interp, game);
                        break;

                    case "Camera":
                        var camActor = PromptForStr("Name of camera actor:", "Not a valid camera actor name.");
                        if (!string.IsNullOrEmpty(camActor))
                        {
                            MatineeHelper.AddPreset(preset, interp, game, camActor);
                        }
                        break;

                    case "Actor":
                        var actActor = PromptForStr("Name of actor:", "Not a valid actor name.");
                        if (!string.IsNullOrEmpty(actActor))
                        {
                            MatineeHelper.AddPreset(preset, interp, game, actActor);
                        }
                        break;
                }
            }
            return;
        }

        public static void AddPresetTrack(string preset, PackageEditorWindow pew)
        {
            if (pew.SelectedItem != null && pew.SelectedItem.Entry != null && pew.Pcc != null)
            {
                var game = pew.Pcc.Game;

                if (!(game.IsGame3() || game.IsGame2()))
                {
                    MessageBox.Show("This experiment is not available for ME1/LE1 files.", "Warning", MessageBoxButton.OK);
                    return;
                }

                if (pew.SelectedItem.Entry.ClassName != "InterpGroup")
                {
                    MessageBox.Show("InterpGroup not selected.", "Warning", MessageBoxButton.OK);
                    return;
                }

                if (pew.SelectedItem.Entry is not ExportEntry interp)
                    return;

                switch (preset)
                {
                    case "Gesture":
                    case "Gesture2":
                        var actor = PromptForStr("Name of gesture actor:", "Not a valid gesture actor name.");
                        if (!string.IsNullOrEmpty(actor))
                        {
                            MatineeHelper.AddPreset(preset, interp, game, actor);
                        }
                        break;
                }
            }
            return;
        }

        /// <summary>
        /// Batch patch parameters in a list of materials
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void BatchPatchMaterialsParameters(PackageEditorWindow pew)
        {
            // --DATA GATHERING--
            // Get game to patch
            string gameString = InputComboBoxDialog.GetValue(null, "Choose game to patch a material for:", "Select game to patch",
                new[] { "LE3", "LE2", "LE1", "ME3", "ME2", "ME1" }, "LE3");
            if (string.IsNullOrEmpty(gameString)) { return; }

            if (Enum.TryParse(gameString, out MEGame game))
            {
                // Get DLC to patch
                // The user must put the files to patch in the DLC folder. This helps avoid mount priority headaches
                string dlc = PromptDialog.Prompt(null, "Write the name of the DLC containing the files to patch");
                if (string.IsNullOrEmpty(dlc))
                {
                    ShowError("Invalid DLC name");
                    return;
                }
                string dlcPath = Path.Combine(MEDirectories.GetDLCPath(game), $@"{dlc}\CookedPCConsole");
                if (!Directory.Exists(dlcPath))
                {
                    ShowError($"The {dlc} DLC could not be found in the {game} directory.");
                    return;
                }

                // Get materials to patch
                string materialsString = PromptDialog.Prompt(null, "Write a comma separated list of materials to patch");
                if (string.IsNullOrEmpty(materialsString))
                {
                    ShowError("Invalid material list");
                    return;
                }
                string[] materials = materialsString.Split(",");

                // Get whether to patch vector or scalar parameters
                string parameterType = InputComboBoxDialog.GetValue(null, "Patch vector or scalar parameters?", "Patch vector or scalar",
                    new[] { "Vector", "Scalar" }, "Vector");
                if (string.IsNullOrEmpty(parameterType)) { return; }

                // Get parameters and values to patch
                string paramsAndValsString = PromptDialog.Prompt(null,
                    "Write a list of parameters and values to patch, in the following form:\n" +
                    "<paramName1>:<values(comma separated)>;<paramName2>:<values(comma separated)>...\n\n" +
                    "Example: HighlightColor1: 1.2, 3, 4, 5.32; HED_HAIR_Colour_Vector: 1, 0.843, 1, 1\n" +
                    "Use periods for decimals, not commas."
                    );
                if (string.IsNullOrEmpty(paramsAndValsString))
                {
                    ShowError("Invalid material list");
                    return;
                }

                Dictionary<string, List<float>> paramsAndVals = new();

                foreach (string s in paramsAndValsString.Split(";"))
                { // Check that all strings are <parameter>:<values>
                    if (!s.Contains(':'))
                    {
                        ShowError("Wrong formatting for parameter and values");
                        return;
                    }

                    // Validate values
                    string[] temp = s.Split(":");
                    string param = temp[0].Trim();
                    string[] valsString = temp[1].Split(",");
                    // Check that the values are correct
                    if (parameterType.Equals("Vector") && valsString.Length != 4)
                    {
                        ShowError("Vector parameter values must be 4 per parameter, in the form of \"R,G,B,A\"");
                        return;
                    }
                    else if (parameterType.Equals("Scalar") && valsString.Length != 1)
                    {
                        ShowError("Scalar parameter values must be 1 per parameter");
                        return;
                    }
                    List<float> vals = new();
                    foreach (string val in valsString)
                    {
                        bool res = float.TryParse(val.Trim(), out float d);
                        if (!res)
                        {
                            ShowError($"Error parsing the value \"{val.Trim()}\" for the \"{param}\" parameter");
                            return;
                        }
                        vals.Add(d);
                    }

                    paramsAndVals.Add(param, vals);
                }

                // --PATCHING--
                // Iterate through the files
                foreach (string file in Directory.EnumerateFiles(dlcPath, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).Equals(".pcc")))
                {
                    using IMEPackage pcc = MEPackageHandler.OpenMEPackage(file);
                    // Check if it the file contains the materials to patch
                    foreach (string targetMat in materials)
                    {
                        List<ExportEntry> pccMats = pcc.Exports.Where(exp => exp.ClassName == "MaterialInstanceConstant" && exp.ObjectName == targetMat.Trim()).ToList();

                        // Iterate through the usages of the material
                        foreach (ExportEntry mat in pccMats)
                        {
                            string paramTypeName = $"{(parameterType.Equals("Vector") ? "VectorParameterValues" : "ScalarParameterValues")}";
                            ArrayProperty<StructProperty> oldList = mat.GetProperty<ArrayProperty<StructProperty>>(paramTypeName);
                            mat.RemoveProperty(paramTypeName);

                            // Iterate through the parameters to patch
                            foreach (KeyValuePair<string, List<float>> pAv in paramsAndVals)
                            {
                                // Filter the parameter from the properties list
                                List<StructProperty> filtered = oldList.Where(property =>
                                {
                                    NameProperty nameProperty = (NameProperty)property.Properties.First(prop => prop.Name.Equals("ParameterName"));
                                    string name = nameProperty.Value;
                                    if (string.IsNullOrEmpty(name)) { return false; }
                                    return !name.Equals(pAv.Key, StringComparison.OrdinalIgnoreCase);
                                }).ToList();

                                PropertyCollection props = [];

                                // Generate and add the ExpressionGUID
                                PropertyCollection expressionGUIDprops =
                                [
                                    new IntProperty(0, "A"),
                                    new IntProperty(0, "B"),
                                    new IntProperty(0, "C"),
                                    new IntProperty(0, "D"),
                                ];

                                props.Add(new StructProperty("Guid", expressionGUIDprops, "ExpressionGUID", true));

                                if (parameterType.Equals("Vector"))
                                {
                                    PropertyCollection color =
                                    [
                                        new FloatProperty(pAv.Value[0], "R"),
                                        new FloatProperty(pAv.Value[1], "G"),
                                        new FloatProperty(pAv.Value[2], "B"),
                                        new FloatProperty(pAv.Value[3], "A"),
                                    ];

                                    props.Add(new StructProperty("LinearColor", color, "ParameterValue", true));
                                    props.Add(new NameProperty(pAv.Key, "ParameterName"));

                                    filtered.Add(new StructProperty("VectorParameterValue", props));
                                }
                                else
                                {
                                    props.Add(new NameProperty(pAv.Key, "ParameterName"));
                                    props.Add(new FloatProperty(pAv.Value[0], "ParameterValue"));

                                    filtered.Add(new StructProperty("ScalarParameterValue", props));
                                }

                                ArrayProperty<StructProperty> newList = new(paramTypeName);
                                foreach (StructProperty prop in filtered) { newList.Add(prop); }
                                mat.WriteProperty(newList);
                                oldList = newList;
                            }
                        }
                    }
                    pcc.Save();
                }
            }

            MessageBox.Show("All materials were sucessfully patched", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Batch set the value of a property
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void BatchSetBoolPropVal(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            // Get game to patch
            string gameString = InputComboBoxDialog.GetValue(null, "Choose game to set bools for:", "Batch set bools",
                new[] { "LE3", "LE2", "LE1", "ME3", "ME2", "ME1" }, "LE3");
            if (string.IsNullOrEmpty(gameString)) { return; }

            if (Enum.TryParse(gameString, out MEGame game))
            {
                // Get DLC to patch
                // The user must put the files to patch in the DLC folder. This helps avoid mount priority headaches
                string dlc = PromptDialog.Prompt(null, "Write the name of the DLC containing the files to patch");
                if (string.IsNullOrEmpty(dlc))
                {
                    ShowError("Invalid DLC name");
                    return;
                }
                string dlcPath = Path.Combine(MEDirectories.GetDLCPath(game), $@"{dlc}\CookedPCConsole");
                if (!Directory.Exists(dlcPath))
                {
                    ShowError($"The {dlc} DLC could not be found in the {game} directory");
                    return;
                }

                // Get class name containing the property to set
                string className = PromptDialog.Prompt(null, "Write the name of the class containing the bool property. It is case sensitive");
                if (string.IsNullOrEmpty(className))
                {
                    ShowError("Invalid class name");
                    return;
                }

                // Get name of bool property to set
                string boolName = PromptDialog.Prompt(null, "Write the name of the bool property to set. It is case sensitive");
                if (string.IsNullOrEmpty(boolName))
                {
                    ShowError("Invalid bool property name");
                    return;
                }

                bool addBool = MessageBoxResult.Yes == MessageBox.Show(
                        "Add boolean property if an object does not not have it?",
                        "Add bool", MessageBoxButton.YesNo);

                // Get the state to set the booleans to
                string stateString = InputComboBoxDialog.GetValue(null, "State to set the bools to", "Bool state",
                    new[] { "True", "False" }, "True");
                if (string.IsNullOrEmpty(stateString)) { return; }
                bool state = stateString.Equals("True");

                foreach (string file in Directory.EnumerateFiles(dlcPath, "*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f).Equals(".pcc")))
                {
                    using IMEPackage pcc = MEPackageHandler.OpenMEPackage(file);
                    List<ExportEntry> exports = pcc.Exports.Where(export => export.ClassName.Equals(className)).ToList();

                    foreach (ExportEntry export in exports)
                    {
                        BoolProperty currProp = export.GetProperty<BoolProperty>(boolName);
                        if ((currProp == null) && !addBool) { continue; }
                        export.WriteProperty(new BoolProperty(state, boolName));
                    }
                    pcc.Save();
                }
            }
            MessageBox.Show("All bools were sucessfully set", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Modify the hair morph targets of a male headmorph to make it bald.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void Baldinator(PackageEditorWindow pew)
        {
            if (pew.SelectedItem == null || pew.SelectedItem.Entry == null || pew.Pcc == null) { return; }

            MEGame game = pew.Pcc.Game;

            string baldPccPath = Path.Combine(MEDirectories.GetCookedPath(game),
                game.IsGame3() ? "BioD_CitHub_Underbelly.pcc" : game.IsGame2() ? "BioH_Wilson.pcc" : "BIOA_FRE32_00_DSG.pcc");

            string baldMorphName = game.IsGame3() ? "BioChar_CitHub.Faces.HMM_Deco_1" :
                game.IsGame2() ? "BIOG_Hench_FAC.HMM.hench_wilson" : "BIOA_UNC_FAC.HMM.Plot.FRE32_BioticLeader";

            MorphMaleHair(pew, "bald", baldPccPath, baldMorphName);
        }

        /// <summary>
        /// Modify the hair morph targets of a male headmorph to make it rollins.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void Rollinator(PackageEditorWindow pew)
        {
            if (pew.SelectedItem == null || pew.SelectedItem.Entry == null || pew.Pcc == null) { return; }

            MEGame game = pew.Pcc.Game;

            string rollinPccPath = Path.Combine(MEDirectories.GetCookedPath(game),
                game.IsGame3() ? "BioD_CitHub_Dock.pcc" : game.IsGame2() ? "BIOA_STA60_07A_DSG.pcc" : "BIOA_STA60_07A_DSG.pcc");

            string rollinMorphName = game.IsGame3() ? "BioChar_CitHub.Faces.cit_news_announcer" :
                game.IsGame2() ? "BIOA_STA_FAC.HMM.Plot.rp107_keeler" : "BIOA_STA_FAC.HMM.Plot.rp107_keeler";

            MorphMaleHair(pew, "rollins", rollinPccPath, rollinMorphName);
        }

        /// <summary>
        /// Modify the hair morph targets of a male headmorph to make it like the parameters.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        /// <param name="name">Name of the modification, used for messages.</param>
        /// <param name="modelPccPath">Path to the pcc containing the morph to copy.</param>
        /// <param name="morphName">Instanced name of the morph in the modelPccPath pcc.</param>
        public static void MorphMaleHair(PackageEditorWindow pew, string name, string modelPccPath, string morphName)
        {
            if (pew.SelectedItem == null || pew.SelectedItem.Entry == null || pew.Pcc == null) { return; }

            if (pew.SelectedItem.Entry.ClassName != "BioMorphFace")
            {
                ShowError("Selected item is not a BioMorphFace");
                return;
            }

            MEGame game = pew.Pcc.Game;

            // Get the export that we'll use to find the vertices to modify
            string morphTargetsPccPath = Path.Combine(MEDirectories.GetCookedPath(game), "BIOG_HMM_HED_PROMorph.pcc");
            if (!File.Exists(morphTargetsPccPath))
            {
                ShowError("Could not find the BIOG_HMM_HED_PROMorph file. Please ensure the vanilla game files have not been modified.");
                return;
            }
            using IMEPackage morphTargetsPcc = MEPackageHandler.OpenMEPackage(morphTargetsPccPath);

            ExportEntry morphTargetSet = morphTargetsPcc.FindExport("HMM_BaseMorphSet");
            if (morphTargetSet == null || morphTargetSet.ClassName != "MorphTargetSet")
            {
                ShowError("Could not find the morph targets in BIOG_HMM_HED_PROMorph. Please ensure the vanilla game files have not been modified.");
                return;
            }

            // Get the export that we'll use as the values to set the target like
            if (!File.Exists(modelPccPath))
            {
                ShowError($"Could not find the {Path.GetFileNameWithoutExtension(modelPccPath)} file. Please ensure the vanilla game files have not been modified.");
                return;
            }
            using IMEPackage modelPcc = MEPackageHandler.OpenMEPackage(modelPccPath);

            ExportEntry modelMorph = modelPcc.FindExport(morphName);
            if (modelMorph == null || modelMorph.ClassName != "BioMorphFace")
            {
                ShowError($"Could not find the {name} headmorph. Please ensure the vanilla game files have not been modified.");
                return;
            }

            ExportEntry targetMorph = (ExportEntry)pew.SelectedItem.Entry;

            LegendaryExplorerCore.Unreal.BinaryConverters.BioMorphFace modelMorphFace = ObjectBinary.From<LegendaryExplorerCore.Unreal.BinaryConverters.BioMorphFace>(modelMorph);
            LegendaryExplorerCore.Unreal.BinaryConverters.BioMorphFace targetMorphFace = ObjectBinary.From<LegendaryExplorerCore.Unreal.BinaryConverters.BioMorphFace>(targetMorph);

            if (modelMorphFace.LODs[0].Length != targetMorphFace.LODs[0].Length)
            {
                ShowError($"The selected headmorph differs from the expected one. This experiment only works for male human headmorphs.");
                return;
            }

            List<string> targetNames = new()
                {
                    "Afro",
                    "Buzzcut",
                    "BuzzCut_WidowsPeak",
                    "Deiter",
                    "Greezer",
                    "HAIR_pulledbackslick",
                    "HAIR_sidepart",
                    "HAIR_slickWidowsPeak",
                    "HAIR_pulledBackBig",
                    "Hair_splitSide",
                    "HAIR_centerPart",
                    "Flattop",
                    "flattop_widowspeak",
                    "Eastwood",
                    "widowsPeak",
                    "rollins",
                    "straightHairLine",
                };

            // Get a list of the hair morph targets that exist in the targetMorph morphFeatures property.
            // If the property does not exist or no feature matches the targetNames, we'll use all the default hair targets.
            List<string> targetsInMorph = targetNames.Where(targetName =>
            {
                ArrayProperty<StructProperty> features = targetMorph.GetProperty<ArrayProperty<StructProperty>>("m_aMorphFeatures");
                if (features.Any())
                {
                    // Compare the targetName against the names of the features
                    List<string> featureNames = features.Select(feature => feature.GetProp<NameProperty>("sFeatureName").Value.Name).ToList();
                    return featureNames.Exists(featureName => string.Equals(featureName, targetName, StringComparison.OrdinalIgnoreCase));
                }
                else { return true; }
            }).ToList();

            if (targetsInMorph.Count == 0) { targetsInMorph = targetNames; }

            // Collect the vertex indices from the targets
            List<int>[] indices = morphTargetSet.GetProperty<ArrayProperty<ObjectProperty>>("Targets")
                .Select(prop => morphTargetsPcc.GetUExport(prop.Value))
                .Where(entry => targetsInMorph.Exists(name => string.Equals(entry.ObjectName, name, StringComparison.OrdinalIgnoreCase)))
                .Aggregate(new List<int>[2], (lods, t) =>
                {
                    MorphTarget target = ObjectBinary.From<MorphTarget>(t);
                    for (int i = 0; i < 2; i++) // Adds indices for two lods, since the morphTargets only have two lod models
                    {
                        List<int> lod = new();
                        foreach (MorphTarget.MorphVertex vertex in target.MorphLODModels[i].Vertices)
                        {
                            if (!lod.Contains(vertex.SourceIdx) && (vertex.SourceIdx != 495)) // 495 is a nose vertex
                            {
                                lod.Add(vertex.SourceIdx);
                            }
                        }
                        lods[i] = lod;
                    }
                    return lods;
                });

            // Modify the targetMorph based on the baldMorph
            for (int l = 0; l < indices.Length; l++)
            {
                List<int> lod = indices[l];
                foreach (int i in lod)
                {
                    targetMorphFace.LODs[l][i].X = modelMorphFace.LODs[l][i].X;
                    targetMorphFace.LODs[l][i].Y = modelMorphFace.LODs[l][i].Y;
                    targetMorphFace.LODs[l][i].Z = modelMorphFace.LODs[l][i].Z;
                }
            }

            targetMorph.WriteBinary(targetMorphFace);
            MessageBox.Show($"The selected morph's hair has been cut and offered as a sacrifice to the Reape-- The morph is now {name}.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Removes SMC references to a SkeletalMesh or StaticMesh within a given distance.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void SMRefRemover(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.SelectedItem.Entry.ClassName is not ("SkeletalMesh" or "StaticMesh"))
            {
                ShowError("Selected export is not a SkeletalMesh or StaticMesh");
                return;
            }

            // Prompt for and validate origin position
            string promptOrigin = PromptDialog.Prompt(null, "Write the origin coordinates from which to remove references to the mesh. It must be a comma separated list: X, Y, Z");
            if (string.IsNullOrEmpty(promptOrigin))
            {
                ShowError("Invalid origin");
                return;
            }

            string[] strOrigins = promptOrigin.Split(",");
            if (strOrigins.Length != 3)
            {
                ShowError("Wrong number of coordinates. You must provide 3 coordinates in the form of: X, Y, Z");
                return;
            }
            List<float> origins = new();
            foreach (string strOrigin in strOrigins)
            {
                if (!float.TryParse(strOrigin, out float origin))
                {
                    ShowError($"Distance {strOrigin} is not a valid decimal");
                    return;
                }
                origins.Add(origin);
            }

            // Prompt for and validate distance
            string promptDist = PromptDialog.Prompt(null, "Write the distance from each origin coordinate in which to remove references. It must be a comma separated list: distX, distY, distZ");
            if (string.IsNullOrEmpty(promptDist))
            {
                ShowError("Invalid distance");
                return;
            }

            string[] strDists = promptDist.Split(",");
            if (strDists.Length != 3)
            {
                ShowError("Wrong number of distances. You must provide 3 distances, in the form of: distX, distY, distZ");
                return;
            }
            List<float> dists = new();
            foreach (string strDist in strDists)
            {
                if (!float.TryParse(strDist, out float dist))
                {
                    ShowError($"Distance {strDist} is not a valid decimal");
                    return;
                }
                if (dist < 0)
                {
                    ShowError($"Distance {strDist} must be a positive value.");
                    return;
                }
                dists.Add(dist);
            }

            var mesh = (ExportEntry)pew.SelectedItem.Entry;
            // Get a list of SMC/SMAs referencing the selected mesh
            List<IEntry> references = mesh.GetEntriesThatReferenceThisOne()
                .Where(kvp => kvp.Key.ClassName is "SkeletalMeshComponent" or "StaticMeshComponent")
                .Select(kvp => kvp.Key).ToList();

            if (references.Count == 0)
            {
                ShowError("Found no SMCs referencing the selected mesh");
                return;
            }

            List<string> removedReferences = new();
            foreach (var entry in references)
            {
                var reference = entry as ExportEntry;
                if (reference?.ClassName == "StaticMeshComponent")
                {
                    switch (reference.Parent.ClassName)
                    {
                        case "StaticMeshCollectionActor":
                            var parent = ObjectBinary.From<StaticMeshCollectionActor>((ExportEntry)reference.Parent);
                            int smcaIndex = parent.Components.IndexOf(reference.UIndex);
                            ((float destX, float destY, float destZ), _, _) = parent.LocalToWorldTransforms[smcaIndex].UnrealDecompose();

                            // Check if the component is within the given distance, and if so remove the reference
                            if (InDist(origins[0], destX, dists[0]) && InDist(origins[1], destY, dists[1]) && InDist(origins[2], destZ, dists[2]))
                            {
                                ObjectProperty prop = new ObjectProperty(0, "StaticMesh");
                                reference.WriteProperty(prop);
                                removedReferences.Add($"{reference.ObjectName}_{reference.indexValue}");
                            }
                            break;
                        case "StaticMeshActor":
                            StructProperty location = ((ExportEntry)reference.Parent).GetProperty<StructProperty>("location");
                            if (location == null) { continue; }
                            // Check if the component is within the given distance, and if so remove the reference
                            if (InDist(origins[0], location.GetProp<FloatProperty>("X"), dists[0])
                                && InDist(origins[1], location.GetProp<FloatProperty>("Y"), dists[1])
                                && InDist(origins[2], location.GetProp<FloatProperty>("Z"), dists[2]))
                            {
                                ObjectProperty prop = new ObjectProperty(0, "StaticMesh");
                                reference.WriteProperty(prop);
                                removedReferences.Add($"{reference.ObjectName}_{reference.indexValue}");
                            }
                            break;
                        default:
                            continue;
                    }
                }
                else if (reference?.ClassName == "SkeletalMeshComponent")
                {
                    ExportEntry parent = (ExportEntry)reference.Parent;
                    StructProperty location = parent.GetProperty<StructProperty>("Location");
                    if (location == null) { continue; }

                    // Check if the component is within the given distance, and if so remove the reference
                    if (InDist(origins[0], location.GetProp<FloatProperty>("X"), dists[0])
                        && InDist(origins[1], location.GetProp<FloatProperty>("Y"), dists[1])
                        && InDist(origins[2], location.GetProp<FloatProperty>("Z"), dists[2]))
                    {
                        ObjectProperty prop = new ObjectProperty(0, "SkeletalMesh");
                        reference.WriteProperty(prop);
                        removedReferences.Add($"{reference.ObjectName}_{reference.indexValue}");
                    }
                }
            }

            if (removedReferences.Count > 0)
            {
                MessageBox.Show($"Removed references to the mesh in the following objects: {string.Join(", ", removedReferences.ToArray())}",
                    "Success", MessageBoxButton.OK);
            }
            else
            {
                MessageBox.Show("No references were found within the given distance");
            }
        }

        /// <summary>
        /// Copy the selected property to another export of the same class.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void CopyProperty(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem == null || pew.SelectedItem.Entry == null) { return; }

            ExportEntry selectedEntry = (ExportEntry)pew.SelectedItem.Entry;
            if (selectedEntry == null)
            {
                ShowError("Invalid entry");
                return;
            }

            // Get an array of available properties so the user can select one
            string[] properties = selectedEntry.GetProperties().Select(property => property.Name.Name).ToArray();
            if (properties.Length == 0)
            {
                ShowError("Export contains no properties");
                return;
            }

            string sourcePropName = InputComboBoxDialog.GetValue(null, "Choose the property to copy:", "Copy property",
                properties);
            if (string.IsNullOrEmpty(sourcePropName))
            {
                ShowError("Invalid property");
                return;
            }

            int targetID;
            string strID = PromptDialog.Prompt(null, "Export ID of the export to copy into");
            if (string.IsNullOrEmpty(strID) || !int.TryParse(strID, out targetID))
            {
                ShowError("Invalid ID");
                return;
            }

            ExportEntry targetExport;
            if (!pew.Pcc.TryGetUExport(targetID, out targetExport))
            {
                ShowError("Target export not found");
                return;
            }
            if (targetExport.ClassName != selectedEntry.ClassName)
            {
                ShowError("Target export's class is different from the source");
                return;
            }

            Property sourceProp = selectedEntry.GetProperty<Property>(sourcePropName);
            targetExport.WriteProperty(sourceProp);

            MessageBox.Show($"Property {sourcePropName} copied succesfully", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Copies the texture, vector, and scalar properties of a BioMaterialOverride into [Bio]MaterialInstanceConstants, or vice-versa.
        /// </summary>
        /// <param name="pew">Current PE widow.</param>
        public static void CopyMatToBMOorMIC(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem == null || pew.SelectedItem.Entry == null) { return; }

            if (pew.SelectedItem == null || !(pew.SelectedItem.Entry.ClassName is "BioMaterialOverride" or "MaterialInstanceConstant" or "BioMaterialInstanceConstant"))
            {
                ShowError("Invalid selection. Select a BioMaterialOverride, a BioMaterialInstanceConstant, or a MaterialInstanceConstant to proceed");
                return;
            }

            // True if we copy from BMO to MIC, false if we copy from MIC to BMO
            bool isBMO = pew.SelectedItem.Entry.ClassName == "BioMaterialOverride";

            ExportEntry selectedEntry = (ExportEntry)pew.SelectedItem.Entry;
            ArrayProperty<StructProperty> textureProperty = selectedEntry.GetProperty<ArrayProperty<StructProperty>>
                ($"{(isBMO ? "m_aTextureOverrides" : "TextureParameterValues")}");
            ArrayProperty<StructProperty> vectorProperty = selectedEntry.GetProperty<ArrayProperty<StructProperty>>
                ($"{(isBMO ? "m_aColorOverrides" : "VectorParameterValues")}");
            ArrayProperty<StructProperty> scalarProperty = selectedEntry.GetProperty<ArrayProperty<StructProperty>>
                ($"{(isBMO ? "m_aScalarOverrides" : "ScalarParameterValues")}");
            if (textureProperty == null && vectorProperty == null && scalarProperty == null)
            {
                ShowError("No texture, vector, or scalar properties were found");
                return;
            }

            string strIDs = PromptDialog.Prompt(null, "Comma separated list of the Export ID of the target exports");
            if (string.IsNullOrEmpty(strIDs))
            {
                ShowError("Invalid IDs");
                return;
            }

            // Validate and load the provided export IDs.
            // We check first before running any operations on the actual properties.
            List<ExportEntry> targetExports = new();
            foreach (string id in strIDs.Split(","))
            {
                int targetID;
                if (!int.TryParse(id, out targetID))
                {
                    ShowError($"ID {id} is invalid");
                    return;
                }
                ExportEntry targetExport;
                if (!pew.Pcc.TryGetUExport(targetID, out targetExport))
                {
                    ShowError($"Target export with ID {id} not found");
                    return;
                }
                if (isBMO)
                {
                    if (!(targetExport.ClassName is "MaterialInstanceConstant" or "BioMaterialInstanceConstant"))
                    {
                        ShowError($"Target export {id}'s class is not MaterialInstanceConstant or BioMaterialInstanceConstant");
                        return;
                    }
                }
                else
                {
                    if (targetExport.ClassName != "BioMaterialOverride")
                    {
                        ShowError($"Target export {id}'s class is not BioMaterialOverride");
                        return;
                    }
                }
                targetExports.Add(targetExport);
            }

            ArrayProperty<StructProperty> TextureValues = new($"{(isBMO ? "TextureParameterValues" : "m_aTextureOverrides")}");
            ArrayProperty<StructProperty> VectorValues = new($"{(isBMO ? "VectorParameterValues" : "m_aColorOverrides")}");
            ArrayProperty<StructProperty> ScalarValues = new($"{(isBMO ? "ScalarParameterValues" : "m_aScalarOverrides")}");

            if (textureProperty != null)
            {
                foreach (StructProperty parameter in textureProperty)
                {
                    PropertyCollection props = new PropertyCollection();
                    if (isBMO) { props.Add(GenerateExpressionGUID()); }
                    props.Add(new NameProperty(parameter.GetProp<NameProperty>($"{(isBMO ? "nName" : "ParameterName")}").Value,
                        $"{(isBMO ? "ParameterName" : "nName")}"));
                    props.Add(new ObjectProperty(parameter.GetProp<ObjectProperty>($"{(isBMO ? "m_pTexture" : "ParameterValue")}").Value,
                        $"{(isBMO ? "ParameterValue" : "m_pTexture")}"));
                    TextureValues.Add(new StructProperty($"{(isBMO ? "TextureParameterValue" : "TextureParameter")}", props));
                }
            }

            if (vectorProperty != null)
            {
                foreach (StructProperty parameter in vectorProperty)
                {
                    PropertyCollection props = new();
                    PropertyCollection color = new();
                    color.Add(parameter.GetProp<StructProperty>($"{(isBMO ? "cValue" : "ParameterValue")}").GetProp<FloatProperty>("R"));
                    color.Add(parameter.GetProp<StructProperty>($"{(isBMO ? "cValue" : "ParameterValue")}").GetProp<FloatProperty>("G"));
                    color.Add(parameter.GetProp<StructProperty>($"{(isBMO ? "cValue" : "ParameterValue")}").GetProp<FloatProperty>("B"));
                    color.Add(parameter.GetProp<StructProperty>($"{(isBMO ? "cValue" : "ParameterValue")}").GetProp<FloatProperty>("A"));
                    StructProperty ParameterValue = new("LinearColor", color, $"{(isBMO ? "ParameterValue" : "cValue")}", true);
                    if (isBMO) { props.Add(GenerateExpressionGUID()); }
                    props.Add(ParameterValue);
                    props.Add(new NameProperty(parameter.GetProp<NameProperty>($"{(isBMO ? "nName" : "ParameterName")}").Value,
                        $"{(isBMO ? "ParameterName" : "nName")}"));
                    VectorValues.Add(new StructProperty($"{(isBMO ? "VectorParameterValue" : "ColorParameter")}", props));
                }
            }

            if (scalarProperty != null)
            {
                foreach (StructProperty parameter in scalarProperty)
                {
                    PropertyCollection props = new();
                    if (isBMO) { props.Add(GenerateExpressionGUID()); }
                    props.Add(new NameProperty(parameter.GetProp<NameProperty>($"{(isBMO ? "nName" : "ParameterName")}").Value,
                        $"{(isBMO ? "ParameterName" : "nName")}"));
                    props.Add(new FloatProperty(parameter.GetProp<FloatProperty>($"{(isBMO ? "sValue" : "ParameterValue")}").Value,
                        $"{(isBMO ? "ParameterValue" : "sValue")}"));
                    ScalarValues.Add(new StructProperty($"{(isBMO ? "ScalarParameterValue" : "ScalarParameter")}", props));
                }
            }

            foreach (ExportEntry targetExport in targetExports)
            {
                if (textureProperty != null) { targetExport.WriteProperty(TextureValues); }
                if (vectorProperty != null) { targetExport.WriteProperty(VectorValues); }
                if (scalarProperty != null) { targetExport.WriteProperty(ScalarValues); }
            }

            MessageBox.Show("Properties copied successfully", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Keeps only the things that are essential to the conversation and give its elements
        /// unique names and IDs so it can be used as a template for new ones.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void CleanConvoDonor(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.Pcc.Game is MEGame.ME1)
            {
                ShowError("Not available for ME1");
                return;
            }

            if (pew.SelectedItem.Entry.ClassName is not "BioConversation")
            {
                ShowError("Selected export is not a BioConversation");
                return;
            }

            string newName = PromptDialog.Prompt(null, "New conversation name:", "New name");
            // Check that the new name is not empty, no longe than 255, and doesn't contain white-spaces or symbols aside from _ or -
            if (string.IsNullOrEmpty(newName) || newName.Length > 240 || newName.Any(c => char.IsWhiteSpace(c) || (!(c is '_' or '-') && !char.IsLetterOrDigit(c))))
            {
                ShowError("Invalid new name. It must not be empty, be longer than 240 characters, or contain whitespaces or symbols aside from '-' and '_'");
                return;
            }

            int newConvResRefID = PromptForInt("New ConvResRefID:", "Not a valid ref id. It must be positive integer", -1, "New ConvResRefID");
            if (newConvResRefID == -1) { return; }

            int convNodeIDBase = PromptForInt("New ConvNodeID base range:", "Not a valid base. It must be positive integer", -1, "New NodeID range");
            if (convNodeIDBase == -1) { return; }

            bool updateAllAudioIDs = false;
            bool updateOnlyWwiseBankID = false;
            if (!pew.Pcc.Game.IsGame1())
            {
                updateAllAudioIDs = PromptForBool("Update all audio IDs?\n" +
                    "This will give the give the conversation fully unique IDs," +
                    "hashing the names for the WwiseBank and Stream IDs, and using random generation for the Event IDs," +
                    "then doing a blind replacement in the binary of the bank. There is a very small chance it may replace something" +
                    "it shouldn't, so do this at your own risk.", "Update all audio IDs");

                if (!updateAllAudioIDs)
                {
                    updateOnlyWwiseBankID = PromptForBool("Update the ID of the WwiseBank?\n" +
                        "In general it's safe and better to do so, but there may be edge cases" +
                        "where doing so may overwrite parts of the WwiseBank binary that are not its ID.",
                        "Update WwiseBank ID");
                }
            }

            bool bringTrash = MessageBoxResult.No == MessageBox.Show(
                "Discard sequence objects that are not Interp, InterpData, ConvNode or EndConvNode but link to them?\n" +
                "In general it's better to discard them, but there may be edge cases where you may want to preserve them.",
                "Discard unneeded objects", MessageBoxButton.YesNo);

            ExportEntry bioConversation = (ExportEntry)pew.SelectedItem.Entry;

            // Load the conversation. We use ConversationExtended since it aggregates most of the elements we'll need to
            // operate on
            ConversationExtended conversation = new(bioConversation);
            conversation.LoadConversation(TLKManagerWPF.GlobalFindStrRefbyID, true);

            // Check that the conversation has a normal package structure. Otherwise it can lead to unexpected edge cases when trying to gather
            // the different sound elements.
            string structureCheckResult = CheckConversationStructure(pew.Pcc, bioConversation, conversation);
            if (!string.IsNullOrEmpty(structureCheckResult))
            {
                ShowError(structureCheckResult);
                return;
            }

            // Rename the conversation, its package, the FXAs, and the related audio elements
            string conversationResult = RenameConversation(pew.Pcc, bioConversation, conversation, newName, updateAllAudioIDs, updateOnlyWwiseBankID);
            if (!string.IsNullOrEmpty(conversationResult))
            {
                ShowError(conversationResult);
                return;
            }

            // Change the conversations ResRefID an the ConvNodes IDs
            ChangeConvoIDandConvNodeIDs(bioConversation, (ExportEntry)conversation.Sequence, newConvResRefID, convNodeIDBase);

            // Clean the sequence of unneeded objects and keep only Conversation InterpGroups and VOElements InterpTracks
            // We'll trash unnecessary InterpTracks, InterpGroups and no longer used objects. It's necessary so users of the experiment
            // can clone the package of a conversation instead of the BioConversation directly.
            List<string> disconnectedConvNodes = CleanSequence(pew.Pcc, (ExportEntry)conversation.Sequence, true, bringTrash, true);

            string successMessage = "Conversation cleaned successfully.";
            if (disconnectedConvNodes.Count > 0)
            {
                successMessage += $"\nThe following ConvNodes were found to be disconnected after the process: {string.Join(", ", disconnectedConvNodes)}";
            }

            MessageBox.Show(successMessage, "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Wrapper for CleanSequence so it can used as a full experiment on its own.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void CleanSequenceExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.Pcc.Game is MEGame.ME1)
            {
                ShowError("Not available for ME1");
                return;
            }

            if (pew.SelectedItem.Entry.ClassName is not "Sequence")
            {
                ShowError("Selected export is not a Sequence");
                return;
            }

            bool cleanGroups = MessageBoxResult.Yes == MessageBox.Show(
                "Clean sequence of unused InterpGroups and InterpTracks?", "Clean groups and tracks", MessageBoxButton.YesNo);

            bool trashItems = MessageBoxResult.Yes == MessageBox.Show(
                "Trash unused objects and elements?", "Trash unusued", MessageBoxButton.YesNo);

            bool bringTrash = MessageBoxResult.No == MessageBox.Show(
                "Discard sequence objects that are not Interp, InterpData, ConvNode or EndConvNode but link to them?\n" +
                "In general it's better to discard them, but there may be edge cases where you may want to preserve them.",
                "Discard unneeded objects", MessageBoxButton.YesNo);

            ExportEntry sequence = (ExportEntry)pew.SelectedItem.Entry;

            List<string> disconnectedConvNodes = CleanSequence(pew.Pcc, sequence, trashItems, bringTrash, cleanGroups);

            string successMessage = "Sequence cleaned successfully.";
            if (disconnectedConvNodes.Count > 0)
            {
                successMessage += $"\nThe following ConvNodes were found to be disconnected after the process: {string.Join(", ", disconnectedConvNodes)}";
            }
            MessageBox.Show(successMessage, "Success", MessageBoxButton.OK);
            return;
        }

        /// <summary>
        /// Cleans a sequence of objects that are not needed for a basic conversation.
        /// This experiment DOES NOT update the varLinks.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="sequence">Sequence to clean.</param>
        /// <param name="trashItems">Whether to trash unused groups and tracks.</param>
        /// <param name="bringTrash">Whether to keep all objects that point to conversation classes, or only essential ones.</param>
        /// <param name="cleanGroups">Whether to clean InterpGroups and InterpTracks.</param>
        /// <returns>List of ConvNodes that may no longer connect to Interps.</returns>
        public static List<string> CleanSequence(IMEPackage pcc, ExportEntry sequence, bool trashItems, bool bringTrash, bool cleanGroups)
        {
            List<IEntry> itemsToTrash = new();

            if (cleanGroups)
            {
                List<IEntry> groupsTrash = CleanSequenceInterpDatas(pcc, sequence);
                if (groupsTrash != null) { itemsToTrash.AddRange(groupsTrash); }
            }

            // Remove animation sets
            string animsetsPropName = pcc.Game.IsGame3() ? "m_aSFXSharedAnimsets" : "m_aBioDynAnimSets";
            ArrayProperty<ObjectProperty> animSets = sequence.GetProperty<ArrayProperty<ObjectProperty>>(animsetsPropName);
            if (animSets != null)
            {
                // Store KYS objects to trash
                foreach (ObjectProperty kysRef in animSets)
                {
                    if (kysRef == null || kysRef.Value == 0) { continue; }
                    ExportEntry kys = pcc.GetUExport(kysRef.Value);
                    if (kys != null) { itemsToTrash.Add(kys); }
                }
                sequence.RemoveProperty(animsetsPropName);
            }

            // Keep only objects essential to the conversation
            ArrayProperty<ObjectProperty> seqObjRefs = sequence.GetProperty<ArrayProperty<ObjectProperty>>("SequenceObjects");
            // Keep a list of disconnected convNodes in case removal of certain objects breaks their links to Interps
            List<string> disconnectedConvNodes = new();
            if (seqObjRefs != null)
            {
                List<string> validClasses = new() { "BioSeqAct_EndCurrentConvNode", "BioSeqEvt_ConvNode", "InterpData", "SeqAct_Interp" };
                List<ObjectProperty> filteredObjRefs = new();
                List<ExportEntry> filteredObjs = new();

                foreach (ObjectProperty objRef in seqObjRefs)
                {
                    if (objRef == null || objRef.Value == 0) { continue; }

                    ExportEntry seqObj = pcc.GetUExport(objRef.Value);

                    if (seqObj == null) { continue; }

                    // Check if the object links to a valid class.
                    // We do this regardless of bringTrash in order to know whether a valid convNode may be
                    // an orphan.
                    List<List<OutputLink>> outboundLinks = KismetHelper.GetOutputLinksOfNode(seqObj);
                    // Link is valid if it has outbound links, and at least 1 one is linked to 1 valid class
                    bool linksToValid = (outboundLinks.Count > 0) && outboundLinks
                        .Any(outboundLink => outboundLink
                            .Any(link =>
                                link != null && validClasses.Contains(link.LinkedOp.ClassName, StringComparer.OrdinalIgnoreCase)
                            )
                        );
                    // Keep a list of convNodes that link to nothing
                    if (!linksToValid && seqObj.ClassName == "BioSeqEvt_ConvNode")
                    {
                        disconnectedConvNodes.Add(seqObj.ObjectName.Instanced.Replace("BioSeqEvt_", ""));
                    }

                    // Override linkToValid if we want to ignore the object unless it's a valid class
                    if (!bringTrash) { linksToValid = false; }

                    // Skip objects that are not essential for the conversation
                    // If linktsToValid, we won't recalculate validClasses.Contains, so we're all good
                    if (!linksToValid && !validClasses.Contains(seqObj.ClassName, StringComparer.OrdinalIgnoreCase))
                    {
                        itemsToTrash.Add(seqObj);
                        continue;
                    }

                    // Save only Data var links of Interps
                    if (seqObj.ClassName == "SeqAct_Interp")
                    {
                        IEnumerable<StructProperty> varLinks = seqObj.GetProperty<ArrayProperty<StructProperty>>("VariableLinks");

                        if (varLinks != null)
                        {
                            List<StructProperty> newVarLinks = new();

                            StructProperty dataLink = varLinks.FirstOrDefault(link =>
                                string.Equals(link.GetProp<StrProperty>("LinkDesc").Value, "Data", StringComparison.OrdinalIgnoreCase));

                            if (dataLink != null) { newVarLinks.Add(dataLink); }

                            newVarLinks.Add(CreateVarLink(pcc, "Anchor"));
                            newVarLinks.Add(CreateVarLink(pcc, "Conversation"));

                            seqObj.WriteProperty(new ArrayProperty<StructProperty>(newVarLinks, "VariableLinks"));
                        }
                    }

                    filteredObjRefs.Add(objRef);
                    filteredObjs.Add(seqObj);
                }

                sequence.WriteProperty(new ArrayProperty<ObjectProperty>(filteredObjRefs, "SequenceObjects"));

                // Remove links to objects no longer in the sequence
                foreach (ExportEntry seqObj in filteredObjs)
                {
                    // Keep only outbound links to valid classes
                    List<List<OutputLink>> outboundLinks = KismetHelper.GetOutputLinksOfNode(seqObj);
                    if (outboundLinks.Count > 0)
                    {
                        List<List<OutputLink>> filteredOutboundLinks = new();
                        foreach (List<OutputLink> outboundLink in outboundLinks)
                        {
                            // Add to filteredOutboundLinks the elements of this outbound link that connect to a valid class
                            filteredOutboundLinks.Add(outboundLink
                                .Where(link =>
                                    link == null || validClasses.Contains(link.LinkedOp.ClassName, StringComparer.OrdinalIgnoreCase)
                                ).ToList());
                        }
                        KismetHelper.WriteOutputLinksToNode(seqObj, filteredOutboundLinks);
                    }
                }
            }

            if (trashItems) { EntryPruner.TrashEntries(pcc, itemsToTrash); }

            return disconnectedConvNodes;
        }

        /// <summary>
        /// Wrapper for CleanSequenceInterpDatas so it can used as a full experiment on its own.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void CleanSequenceInterpDatasExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.Pcc.Game is MEGame.ME1)
            {
                ShowError("Not available for ME1");
                return;
            }

            if (pew.SelectedItem.Entry.ClassName is not "Sequence")
            {
                ShowError("Selected export is not a Sequence");
                return;
            }

            bool trashItems = MessageBoxResult.Yes == MessageBox.Show(
                "Trash unused InterpGroups and InterpTracks?", "Trash unusued", MessageBoxButton.YesNo);

            ExportEntry sequence = (ExportEntry)pew.SelectedItem.Entry;

            List<IEntry> itemsToTrash = CleanSequenceInterpDatas(pew.Pcc, sequence);

            if (trashItems) { EntryPruner.TrashEntries(pew.Pcc, itemsToTrash); }

            MessageBox.Show("Sequence cleaned of non-Conversation InterpGroups and  non-VOElements InterpTracks.", "Success", MessageBoxButton.OK);
            return;
        }

        /// <summary>
        /// Cleans a sequence's InterpDatas of non-Conversation InterpGroups and non-VOElements InterpTracks.
        /// This experiment DOES NOT update the varLinks.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="sequence">Sequence to clean.</param>
        public static List<IEntry> CleanSequenceInterpDatas(IMEPackage pcc, ExportEntry sequence)
        {
            List<IEntry> itemsToTrash = new();

            List<IEntry> interpDatas = new(KismetHelper.GetAllSequenceElements(sequence)
                .Where(el => el.ClassName == "InterpData"));

            // Keep only InterpGroups named "Conversation" and only the BioEvtSysTrackVOElements InterpTracks
            foreach (ExportEntry interpData in interpDatas.Cast<ExportEntry>())
            {
                ArrayProperty<ObjectProperty> interpGroupsRefs = interpData.GetProperty<ArrayProperty<ObjectProperty>>("InterpGroups");
                if (interpGroupsRefs == null) { continue; }
                List<ObjectProperty> filteredGroupsRefs = [];

                // Save "Conversation" InterpGroup, trash the rest
                foreach (ObjectProperty groupRef in interpGroupsRefs)
                {
                    if (groupRef.Value == 0) { continue; }

                    ExportEntry group = pcc.GetUExport(groupRef.Value);
                    if (group == null) { continue; }

                    NameProperty name = group.GetProperty<NameProperty>("GroupName");

                    if (name != null && !string.IsNullOrEmpty(name.Value) && name.Value.Name.Equals("Conversation", StringComparison.OrdinalIgnoreCase))
                    {
                        filteredGroupsRefs.Add(groupRef);
                    }
                    else
                    {
                        itemsToTrash.Add(group);
                    }
                }

                // Keep only BioEvtSysTrackVOElements InterpTracks
                foreach (ObjectProperty interpGroupRef in filteredGroupsRefs)
                {
                    ExportEntry interpGroup = pcc.GetUExport(interpGroupRef.Value);

                    ArrayProperty<ObjectProperty> interpTracksRefs = interpGroup.GetProperty<ArrayProperty<ObjectProperty>>("InterpTracks");
                    if (interpTracksRefs == null) { continue; }
                    List<ObjectProperty> filteredTracksRefs = new();

                    foreach (ObjectProperty trackRef in interpTracksRefs)
                    {
                        if (trackRef.Value == 0) { continue; }

                        ExportEntry track = pcc.GetUExport(trackRef.Value);
                        if (track == null) { continue; }

                        if (track.ClassName == "BioEvtSysTrackVOElements")
                        {
                            filteredTracksRefs.Add(trackRef);
                        }
                        else
                        {
                            itemsToTrash.Insert(0, track); // Insert first so they are trashed first
                        }
                    }

                    interpGroup.WriteProperty(new ArrayProperty<ObjectProperty>(filteredTracksRefs, "InterpTracks"));
                }

                interpData.WriteProperty(new ArrayProperty<ObjectProperty>(filteredGroupsRefs, "InterpGroups"));
                interpData.RemoveProperty("m_aBioPreloadData"); // Make sure not to keep extra stuff here
            }

            return itemsToTrash;
        }

        /// <summary>
        /// Wrapper for ChangeConvoIDandConvNodeIDs, so it can used as a full experiment on its own.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void ChangeConvoIDandConvNodeIDsExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.Pcc.Game is MEGame.ME1)
            {
                ShowError("Not available for ME1");
                return;
            }

            if (pew.SelectedItem.Entry.ClassName is not "BioConversation")
            {
                ShowError("Selected export is not a BioConversation");
                return;
            }

            int newConvResRefID = PromptForInt("New ConvResRefID:", "Not a valid ref id. It must be positive integer", -1, "New ConvResRefID");
            if (newConvResRefID == -1) { return; }

            int convNodeIDBase = PromptForInt("New ConvNodeID base range:", "Not a valid base. It must be positive integer", -1, "New NodeID range");
            if (convNodeIDBase == -1) { return; }

            ExportEntry bioConversation = (ExportEntry)pew.SelectedItem.Entry;

            // Load the conversation. We use ConversationExtended since it aggregates most of the elements we'll need to
            // operate on. Is it overkill? Yes. Does it get the job done more cleanly and safely? yes.
            ConversationExtended conversation = new(bioConversation);
            conversation.LoadConversation(TLKManagerWPF.GlobalFindStrRefbyID, true);

            ExportEntry sequence = (ExportEntry)conversation.Sequence;

            ChangeConvoIDandConvNodeIDs(bioConversation, sequence, newConvResRefID, convNodeIDBase);

            MessageBox.Show("Conversation's ResRefID and ConvNodes' ID updated successfully.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Changes the conversation's ResRefID and its ConvNodes' ID.
        /// </summary>
        /// <param name="bioConversation">Conversation to edit.</param>
        /// <param name="sequence">Conversation's sequence.</param>
        /// <param name="newConvResRefID">newConvResRefID to set.</param>
        /// <param name="convNodeIDBase">convNodeIDBase to use.</param>
        public static void ChangeConvoIDandConvNodeIDs(ExportEntry bioConversation, ExportEntry sequence, int newConvResRefID, int convNodeIDBase)
        {
            PropertyCollection conversationProps = bioConversation.GetProperties();

            // Update the conversation's refId
            IntProperty m_nResRefID = new(newConvResRefID, "m_nResRefID");
            conversationProps.AddOrReplaceProp(m_nResRefID);

            // Update the convNodes nodeId and convResRefId
            int count = 0;
            List<IEntry> convNodes = new(KismetHelper.GetAllSequenceElements(sequence)
                .Where(el => el.ClassName == "BioSeqEvt_ConvNode"));

            Dictionary<int, int> remappedIDs = new(); // Save references of old id for update of entry and reply lists
            foreach (ExportEntry convNode in convNodes.Cast<ExportEntry>())
            {
                PropertyCollection nodeProps = convNode.GetProperties();

                IntProperty oldNodeID = nodeProps.GetProp<IntProperty>("m_nNodeID");
                if (oldNodeID == null) { continue; }

                remappedIDs.Add(oldNodeID.Value, convNodeIDBase + count);

                IntProperty m_nNodeID = new(convNodeIDBase + count, "m_nNodeID");
                IntProperty m_nConvResRefID = new(newConvResRefID, "m_nConvResRefID");
                nodeProps.AddOrReplaceProp(m_nNodeID);
                nodeProps.AddOrReplaceProp(m_nConvResRefID);

                convNode.WriteProperties(nodeProps);
                count++;
            }

            // Update the nExportIDs of the Entry list
            ArrayProperty<StructProperty> entryNodes = conversationProps.GetProp<ArrayProperty<StructProperty>>("m_EntryList");
            if (entryNodes != null)
            {
                foreach (StructProperty entryNode in entryNodes)
                {
                    IntProperty oldNodeID = entryNode.GetProp<IntProperty>("nExportID");
                    if (oldNodeID == null) { continue; }

                    if (!remappedIDs.ContainsKey(oldNodeID.Value))
                    {
                        remappedIDs.Add(oldNodeID.Value, convNodeIDBase + count);
                        count++;
                    }

                    PropertyCollection properties = entryNode.Properties;
                    IntProperty nExportID = new(remappedIDs[oldNodeID.Value], "nExportID");
                    properties.AddOrReplaceProp(nExportID);
                    entryNode.Properties = properties;
                }
            }

            // Update the nExportIDs of the Reply list
            ArrayProperty<StructProperty> replyNodes = conversationProps.GetProp<ArrayProperty<StructProperty>>("m_ReplyList");
            if (replyNodes != null)
            {
                foreach (StructProperty replyNode in replyNodes)
                {
                    IntProperty oldNodeID = replyNode.GetProp<IntProperty>("nExportID");
                    if (oldNodeID == null) { continue; }
                    if (!remappedIDs.ContainsKey(oldNodeID.Value))
                    {
                        remappedIDs.Add(oldNodeID.Value, convNodeIDBase + count);
                        count++;
                    }

                    PropertyCollection properties = replyNode.Properties;
                    IntProperty nExportID = new(remappedIDs[oldNodeID.Value], "nExportID");
                    properties.AddOrReplaceProp(nExportID);
                    replyNode.Properties = properties;
                }
            }

            bioConversation.WriteProperties(conversationProps);
        }

        /// <summary>
        /// Wrapper for RenameConversation so it can used as a full experiment on its own.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void RenameConversationExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.Pcc.Game is MEGame.ME1)
            {
                ShowError("Not available for ME1");
                return;
            }

            if (pew.SelectedItem.Entry.ClassName is not "BioConversation")
            {
                ShowError("Selected export is not a BioConversation");
                return;
            }

            string newName = PromptDialog.Prompt(null, "New conversation name:", "New name");
            // Check that the new name is not empty, no longe than 255, and doesn't contain white-spaces or symbols aside from _ or -
            if (string.IsNullOrEmpty(newName) || newName.Length > 240 || newName.Any(c => char.IsWhiteSpace(c) || (!(c is '_' or '-') && !char.IsLetterOrDigit(c))))
            {
                ShowError("Invalid new name. It must not be empty, be longer than 240 characters, or contain whitespaces or symbols aside from '-' and '_'");
                return;
            }

            bool updateAllAudioIDs = false;
            bool updateOnlyWwiseBankID = false;
            if (!pew.Pcc.Game.IsGame1())
            {
                updateAllAudioIDs = PromptForBool("Update all audio IDs?\n" +
                    "This will give the give the conversation fully unique IDs," +
                    "hashing the names for the WwiseBank and Stream IDs, and using random generation for the Event IDs," +
                    "then doing a blind replacement in the binary of the bank. There is a very small chance it may replace something" +
                    "it shouldn't, so do this at your own risk.", "Update all audio IDs");

                if (!updateAllAudioIDs)
                {
                    updateOnlyWwiseBankID = PromptForBool("Update the ID of the WwiseBank?\n" +
                        "In general it's safe and better to do so, but there may be edge cases" +
                        "where doing so may overwrite parts of the WwiseBank binary that are not its ID.",
                        "Update WwiseBank ID");
                }
            }

            ExportEntry bioConversation = (ExportEntry)pew.SelectedItem.Entry;

            // Load the conversation. We use ConversationExtended since it aggregates most of the elements we'll need to
            // operate on. Is it overkill? Yes. Does it get the job done more cleanly and safely? yes.
            ConversationExtended conversation = new(bioConversation);
            conversation.LoadConversation(TLKManagerWPF.GlobalFindStrRefbyID, true);

            // Check that the conversation has a normal package structure. Otherwise it can lead to unexpected edge cases when trying to gather
            // the different sound elements.
            string structureCheckResult = CheckConversationStructure(pew.Pcc, bioConversation, conversation);
            if (!string.IsNullOrEmpty(structureCheckResult))
            {
                ShowError(structureCheckResult);
                return;
            }

            string conversationResult = RenameConversation(pew.Pcc, bioConversation, conversation, newName, updateAllAudioIDs, updateOnlyWwiseBankID);
            if (!string.IsNullOrEmpty(conversationResult))
            {
                ShowError(conversationResult);
                return;
            }

            MessageBox.Show("Conversation renamed successfully.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Rename a conversation, changing the WwiseBank name and FXAs and related elements too.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">BioConversation entry to edit.</param>
        /// <param name="conversation">Loaded conversation to edit.</param>
        /// <param name="newName">New name.</param>
        /// <param name="updateAllAudioIDs">Whether to update the IDs of Bank, Events, and Streams.</param>
        /// <param name="updateOnlyWwiseBankID">Whether to only update the ID of the Bank.</param>
        /// <returns>Empty string if no errors, otherwise an error message to display to the user.</returns>
        public static string RenameConversation(IMEPackage pcc, ExportEntry bioConversation, ConversationExtended conversation, string newName, bool updateAllAudioIDs, bool updateOnlyWwiseBankID)
        {
            string oldBioConversationName = bioConversation.ObjectName;
            string oldName = GetOldName(pcc, bioConversation, conversation);

            if (string.IsNullOrEmpty(oldName))
            {
                string nameSource = pcc.Game.IsGame1() ? "TlkSet" : "WwiseBank";
                return $"A common name could not be found between the conversation name and the {nameSource} name.\n" +
                    $"Make sure that the elements related to the conversation follow the conventional naming scheme for the game.";
            }

            RenamePackages(pcc, bioConversation, conversation, oldName, newName);

            if (pcc.Game.IsGame1())
            {
                ObjectProperty m_oTlkFileSet = bioConversation.GetProperty<ObjectProperty>("m_oTlkFileSet");
                ExportEntry tlkFileSet = null;
                if (m_oTlkFileSet != null && m_oTlkFileSet.Value != 0 && pcc.TryGetUExport(m_oTlkFileSet.Value, out tlkFileSet))
                {
                    string name = tlkFileSet.ObjectName.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                    tlkFileSet.ObjectName = new NameReference(name, tlkFileSet.ObjectName.Number);
                }

                RenameISACTAudio(pcc, bioConversation, tlkFileSet, oldName, newName, conversation);
            }
            else
            {
                RenameWwiseAudio(pcc, conversation.WwiseBank, bioConversation, oldName, newName, updateAllAudioIDs, updateOnlyWwiseBankID, conversation);
            }

            // Rename bioConversation after the audio, since it needs the old name
            string newBioConversationName = oldBioConversationName.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
            bioConversation.ObjectName = newBioConversationName;

            return "";
        }

        /// <summary>
        /// Get the old name found in all pieces of the conversation by getting the union of the bioconversation and the wwise bank names,
        /// or tlk file set in ME1.
        /// Assumes that both begin the same, since that's the behavior in all vanilla occurences, and helps keep the logic simple.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">BioConversation to get the name from.</param>
        /// <param name="conversation">Loaded Conversation, to avoid copy/pasting some its code.</param>
        /// <returns>Old name found in the bioConversation.</returns>
        private static string GetOldName(IMEPackage pcc, ExportEntry bioConversation, ConversationExtended conversation)
        {
            string oldBioConversationName = bioConversation.ObjectName;
            string oldName;

            if (pcc.Game.IsGame1())
            {
                ObjectProperty m_oTlkFileSet = bioConversation.GetProperty<ObjectProperty>("m_oTlkFileSet");
                if (m_oTlkFileSet != null && pcc.TryGetUExport(m_oTlkFileSet.Value, out ExportEntry tlkFileSet))
                {
                    // All Tlk file sets begin with TlkSet_, followed by the name they have in common with the package
                    oldName = GetCommonPrefix(tlkFileSet.ObjectName.Name[7..], oldBioConversationName);
                }
                else
                {
                    // I've been told all LE1 conversations have a tlk file set, so this won't ever be reached,
                    // but better safe than sorry.
                    oldName = oldBioConversationName;
                }
            }
            else
            {
                oldName = GetCommonPrefix(conversation.WwiseBank.ObjectName, bioConversation.ObjectName);
            }

            return oldName;
        }

        /// <summary>
        /// Rename the packages associated with the bioConversation.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">BioConveration to get the packages from.</param>
        /// <param name="conversation">Loaded Conversation, to avoid copy/pasting some its code.</param>
        /// <param name="oldName">Old name to replace in packages.</param>
        /// <param name="newName">Name to replace old name with.</param>
        private static void RenamePackages(IMEPackage pcc, ExportEntry bioConversation, ConversationExtended conversation,
            string oldName, string newName)
        {
            // Replace package's name
            if (bioConversation.idxLink != 0)
            {
                ExportEntry link = pcc.GetUExport(bioConversation.idxLink);
                if (link.ClassName == "Package")
                {
                    string name = link.ObjectName.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                    link.ObjectName = new NameReference(name, link.ObjectName.Number);
                }
            }

            // Replace name of the sound, sequence, and FXA package, which is separate in ME1
            if (pcc.Game.IsGame1())
            {
                ExportEntry link = pcc.GetUExport(conversation.Sequence.idxLink);
                if (link.ClassName == "Package")
                {
                    string name = link.ObjectName.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                    link.ObjectName = new NameReference(name, link.ObjectName.Number);
                }
            }
            // Replace name of the sounds package, which is separate in ME2
            if (pcc.Game.IsGame2())
            {
                ExportEntry link = pcc.GetUExport(conversation.WwiseBank.idxLink);
                if (link.ClassName == "Package")
                {
                    string name = link.ObjectName.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                    link.ObjectName = new NameReference(name, link.ObjectName.Number);
                }
            }
        }

        /// <summary>
        /// Wrapper for RenameAudio so it can used as a full experiment on its own.
        /// </summary>
        /// <param name="pew">Current PE instance.</param>
        public static void RenameAudioExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.SelectedItem.Entry.ClassName is not "BioConversation")
            {
                ShowError("Selected export is not a BioConversation");
                return;
            }

            bool updateAllAudioIDs = false;
            bool updateOnlyWwiseBankID = false;
            if (!pew.Pcc.Game.IsGame1())
            {
                updateAllAudioIDs = PromptForBool("Update all audio IDs?\n" +
                    "This will give the give the conversation fully unique IDs," +
                    "hashing the names for the WwiseBank and Stream IDs, and using random generation for the Event IDs," +
                    "then doing a blind replacement in the binary of the bank. There is a very small chance it may replace something" +
                    "it shouldn't, so do this at your own risk.", "Update all audio IDs");

                if (!updateAllAudioIDs)
                {
                    updateOnlyWwiseBankID = PromptForBool("Update the ID of the WwiseBank?\n" +
                        "In general it's safe and better to do so, but there may be edge cases" +
                        "where doing so may overwrite parts of the WwiseBank binary that are not its ID.",
                        "Update WwiseBank ID");
                }
            }

            string newName = PromptDialog.Prompt(null, "New common name:", "New name");
            // Check that the new name is not empty, no longe than 255, and doesn't contain white-spaces or symbols aside from _ or -
            if (string.IsNullOrEmpty(newName) || newName.Length > 240 || newName.Any(c => char.IsWhiteSpace(c) || (!(c is '_' or '-') && !char.IsLetterOrDigit(c))))
            {
                ShowError("Invalid new name. It must not be empty, be longer than 240 characters, or contain whitespaces or symbols aside from '-' and '_'");
                return;
            }

            ExportEntry bioConversation = (ExportEntry)pew.SelectedItem.Entry;

            // Load the conversation. We use ConversationExtended since it aggregates most of the elements we'll need to
            // operate on. Is it overkill? Yes. Does it get the job done more cleanly and safely? yes.
            ConversationExtended conversation = new(bioConversation);
            conversation.LoadConversation(TLKManagerWPF.GlobalFindStrRefbyID, true);

            // Check that the conversation has a normal package structure. Otherwise it can lead to unexpected edge cases when trying to gather
            // the different sound elements.
            string structureCheckResult = CheckConversationStructure(pew.Pcc, bioConversation, conversation);
            if (!string.IsNullOrEmpty(structureCheckResult))
            {
                ShowError(structureCheckResult);
                return;
            }

            string oldName = GetOldName(pew.Pcc, bioConversation, conversation);

            if (pew.Pcc.Game.IsGame1())
            {
                ObjectProperty m_oTlkFileSet = bioConversation.GetProperty<ObjectProperty>("m_oTlkFileSet");
                ExportEntry tlkFileSet = null;
                if (m_oTlkFileSet != null)
                {
                    pew.Pcc.TryGetUExport(m_oTlkFileSet.Value, out tlkFileSet);
                }
                RenameISACTAudio(pew.Pcc, bioConversation, tlkFileSet, oldName, newName, conversation);
            }
            else
            {
                RenameWwiseAudio(pew.Pcc, conversation.WwiseBank, bioConversation, oldName, newName, updateAllAudioIDs, updateOnlyWwiseBankID, conversation);
            }

            MessageBox.Show($"Audio renamed successfully.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Change the WwiseBank, WwiseEvents, and WwiseStreams' names, and update their IDs accordingly.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="wwiseBankEntry">WwiseBank entry to edit.</param>
        /// <param name="bioConversation">Selected BioConversation.</param>
        /// <param name="oldName">Old name to replace.</param>
        /// <param name="newName">New name for the elements.</param>
        /// <param name="updateAllAudioIDs">Whether to update the IDs of the Bank, Events, and Streams.</param>
        /// <param name="updateOnlyWwiseBankID">Whether to only update the ID of the Bank.</param>
        /// <param name="conversation">Loaded Conversation, to avoid copy/pasting some its code.</param>
        public static void RenameWwiseAudio(IMEPackage pcc, ExportEntry wwiseBankEntry, ExportEntry bioConversation,
            string oldName, string newName, bool updateAllAudioIDs, bool updateOnlyWwiseBankID, ConversationExtended conversation)
        {
            string oldWwiseBankName = wwiseBankEntry.ObjectName;
            string newWwiseBankName = oldWwiseBankName.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);

            List<ExportEntry> wwiseEvents = GetAudioExports(pcc, bioConversation, AudioClass.WwiseEvent, conversation);
            List<ExportEntry> wwiseStreams = GetAudioExports(pcc, bioConversation, AudioClass.WwiseStream, conversation);

            // RenameWwiseEvents(pcc, wwiseEvents, newName);
            RenameWwiseStreams(pcc, wwiseStreams, oldName, newName);

            if (updateAllAudioIDs)
            {
                Random random = new();

                Dictionary<uint, uint> idPairs = new();
                idPairs.AddRange(pcc.Game == MEGame.LE2 ? UpdateLE2EventIDs_EXPERIMENTAL(wwiseEvents, random) : UpdateIDs_EXPERIMENTAL(wwiseEvents, random)); // LE2 WwiseEvent IDs are in the Binary, instead of being a prop
                idPairs.AddRange(UpdateIDs_EXPERIMENTAL(wwiseStreams));

                UpdateAudioIDs_EXPERIMENTAL(wwiseBankEntry, newWwiseBankName, idPairs, random);
            }
            else
            {
                if (updateOnlyWwiseBankID)
                {
                    // Dictionary<uint, uint> wwiseEventsIDs = UpdateIDs(wwiseEvents);
                    // Dictionary<uint, uint> wwiseStreamsIDs = UpdateIDs(wwiseStreams);

                    UpdateAudioIDs_LEGACY(wwiseBankEntry, newWwiseBankName, null, null);
                }
            }

            wwiseBankEntry.ObjectName = newWwiseBankName;

            RenameFXAs(pcc, bioConversation, oldName, newName);
        }

        /// <summary>
        /// Rename the SoundCues, and SoundNodeWaves' names.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">Selected BioConversation.</param>
        /// <param name="tlkFileSet">TLK FileSet export.</param>
        /// <param name="oldName">Old name to replace.</param>
        /// <param name="newName">New name for the elements.</param>
        /// <param name="conversation">Loaded Conversation, to avoid copy/pasting some its code.</param>
        public static void RenameISACTAudio(IMEPackage pcc, ExportEntry bioConversation, ExportEntry tlkFileSet,
            string oldName, string newName, ConversationExtended conversation)
        {
            List<ExportEntry> nodeWaves = GetAudioExports(pcc, bioConversation, AudioClass.SoundNodeWave, conversation);

            RenameSoundNodeWaves(pcc, nodeWaves, oldName, newName);

            RenameFXAs(pcc, bioConversation, oldName, newName);
        }

        /// <summary>
        /// Update a WwiseBank's ID by hashing a new name and changing it in the binary data where appropriate.
        /// </summary>
        /// <param name="wwiseBankEntry">The WwiseBank entry to edit.</param>
        /// <param name="newWwiseBankName">The new wwise bank name. Needed for ME3 ReferencedBanks.</param>
        /// <param name="idPairs">Dictionary<oldID, newID> Found IDs to update.</param>
        /// <param name="random">Random object to generate IDs.</param>
        public static void UpdateAudioIDs_EXPERIMENTAL(ExportEntry wwiseBankEntry, string newWwiseBankName,
            Dictionary<uint, uint> idPairs, Random random)
        {
            string oldBankName = wwiseBankEntry.ObjectName;

            (uint oldBankID, uint newBankID) = UpdateID_EXPERIMENTAL(wwiseBankEntry, null, newWwiseBankName);

            var wwiserBinary = wwiseBankEntry.GetBinaryData<WwiseBank>();
            var wwiseBank = wwiserBinary.Bank;
            // Update the bank id
            wwiseBank.BKHD.SoundBankId = newBankID;

            idPairs.Add(oldBankID, newBankID);

            // Update referenced banks kvp that reference the old bank name
            if (wwiseBank.STID != null)
                foreach (var refBank in wwiseBank.STID.BankIdToFilename)
                {
                    if (refBank.FileName.Equals(oldBankName, StringComparison.OrdinalIgnoreCase))
                    {
                        refBank.BankId = newBankID;
                        refBank.FileName = newWwiseBankName;
                        refBank.StringLength = (byte)Math.Min(byte.MaxValue, newWwiseBankName.Length);
                    }
                }

            // Gather all the IDs we don't know about yet
            if (wwiseBank.HIRC != null)
            {
                foreach (var hirc in wwiseBank.HIRC.Items)
                {
                    if (hirc.Item.Id != 0 && !idPairs.ContainsKey(hirc.Item.Id))
                    {
                        idPairs.Add(hirc.Item.Id, GenerateRandomID(random));
                    }
                }
            }

            // Update references to old wwiseEvents' hashes, which are the ID of Event HIRCs.
            // Update references to old wwiseStreams' hashes, which are in the unknown bytes of Sound HIRCs.
            // Update references to old bank hash, which I'm certain is at the end of Event Action HIRCs,
            // but we check in all of them just in case.
            // byte[] bankIDArr = BitConverter.GetBytes(oldBankID);
            // byte[] newBankIDArr = BitConverter.GetBytes(newBankID);

            //foreach (WwiseBank.HIRCObject hirc in wwiseBank.HIRCObjects.Values)
            //{
            //if (hirc.Type == HIRCType.Event) // References a WwiseEvent
            //{
            //    if (wwiseEventIDs.TryGetValue(hirc.ID, out uint newEventID))
            //    {
            //        hirc.ID = newEventID;
            //    }
            //}
            //else if (hirc.Type == HIRCType.SoundSXFSoundVoice) // References a WwiseStream
            //{
            //    // 4 bytes ID is located at the start after 14 bytes
            //    Span<byte> streamIDSpan = hirc.unparsed.AsSpan(5..9);
            //    uint streamIDUInt = BitConverter.ToUInt32(streamIDSpan);

            //    if (wwiseStreamIDs.TryGetValue(streamIDUInt, out uint newStreamIDUInt))
            //    {
            //        byte[] newStreamIDArr = BitConverter.GetBytes(newStreamIDUInt);
            //        newStreamIDArr.CopyTo(streamIDSpan);
            //    }
            //}

            // Check for bank ID in all HIRCs, even though I'm almost certain it only appears
            // in Event Actions
            //    if (hirc.unparsed != null && hirc.unparsed.Length >= 4) // Only replace if not null and at least width of hash
            //    {
            //        Span<byte> bankIDSpan = hirc.unparsed.AsSpan(^4..);
            //        if (bankIDSpan.SequenceEqual(bankIDArr))
            //        {
            //            newBankIDArr.CopyTo(bankIDSpan);
            //        }
            //    }
            //}
            
            wwiseBankEntry.WriteBinary(wwiserBinary);

            string bankBinaryAsString = Convert.ToHexString(wwiseBankEntry.GetBinaryData());

            // Blindly replace all the IDs found in the WwiseBank
            foreach (KeyValuePair<uint, uint> id in idPairs)
            {
                bankBinaryAsString = bankBinaryAsString.Replace(
                    BigToLittleEndian(string.Format("{0:X2}", id.Key).PadLeft(8, '0')),
                    BigToLittleEndian(string.Format("{0:X2}", id.Value).PadLeft(8, '0')),
                    StringComparison.OrdinalIgnoreCase);
            }

            wwiseBankEntry.WriteBinary(Convert.FromHexString(bankBinaryAsString));

        }

        /// <summary>
        /// Update a WwiseBank's ID by hashing a new name and changing it in the binary data where appropriate.
        /// </summary>
        /// <param name="wwiseBankEntry">The WwiseBank entry to edit.</param>
        /// <param name="newWwiseBankName">The new wwise bank name. Needed for ME3 ReferencedBanks.</param>
        /// <param name="wwiseEventIDs">Dictionary<oldID, newID> The event IDs to update</param>
        /// <param name="wwiseStreamIDs">Dictionary<oldID, newID> The stream IDs to update</param>
        public static void UpdateAudioIDs_LEGACY(ExportEntry wwiseBankEntry, string newWwiseBankName,
            Dictionary<uint, uint> wwiseEventIDs, Dictionary<uint, uint> wwiseStreamIDs)
        {
            string oldBankName = wwiseBankEntry.ObjectName;

            (uint oldBankID, uint newBankID) = UpdateID_LEGACY(wwiseBankEntry, newWwiseBankName);

            var wwiseBankBin = wwiseBankEntry.GetBinaryData<WwiseBank>();
            var wwiseBank = wwiseBankBin.Bank;
            
            // Update the bank id
            wwiseBank.BKHD.SoundBankId = newBankID;

            // Update referenced banks kvp that reference the old bank name
            if (wwiseBank.STID != null)
                foreach (var refBank in wwiseBank.STID.BankIdToFilename)
                {
                    if (refBank.FileName.Equals(oldBankName, StringComparison.OrdinalIgnoreCase))
                    {
                        refBank.BankId = newBankID;
                        refBank.FileName = newWwiseBankName;
                        refBank.StringLength = (byte)Math.Min(byte.MaxValue, newWwiseBankName.Length);
                    }
                }

            // DISABLED: Update references to old wwiseEvents' hashes, which are the ID of Event HIRCs.
            // DISABLED: Update references to old wwiseStreams' hashes, which are in the unknown bytes of Sound HIRCs.
            // Update references to old bank hash, which I'm certain is at the end of Event Action HIRCs,
            // but we check in all of them just in case.
            byte[] bankIDArr = BitConverter.GetBytes(oldBankID);
            byte[] newBankIDArr = BitConverter.GetBytes(newBankID);
            if(wwiseBank.HIRC != null)
                foreach (var hircC in wwiseBank.HIRC.Items)
                {
                    //if (hirc.Type == HIRCType.Event) // References a WwiseEvent
                    //{
                    //    if (wwiseEventIDs.TryGetValue(hirc.ID, out uint newEventID))
                    //    {
                    //        hirc.ID = newEventID;
                    //    }
                    //}
                    //else if (hirc.Type == HIRCType.SoundSXFSoundVoice) // References a WwiseStream
                    //{
                    //    // 4 bytes ID is located at the start after 14 bytes
                    //    Span<byte> streamIDSpan = hirc.unparsed.AsSpan(5..9);
                    //    uint streamIDUInt = BitConverter.ToUInt32(streamIDSpan);
                    //    if (wwiseStreamIDs.TryGetValue(streamIDUInt, out uint newStreamIDUInt))
                    //    {
                    //        byte[] newStreamIDArr = BitConverter.GetBytes(newStreamIDUInt);
                    //        newStreamIDArr.CopyTo(streamIDSpan);
                    //    }
                    //}

                    // Check for bank ID in all HIRCs, even though I'm almost certain it only appears
                    // in Event Actions - Updated 6/19/25 by HenBagle to just update Play action?
                    if (hircC.Item is ME3Tweaks.Wwiser.Model.Hierarchy.Action action)
                    {
                        if(action.BankData.BankId == oldBankID)
                        {
                            action.BankData.BankId = newBankID;
                        }
                    }
                }

            wwiseBankEntry.WriteBinary(wwiseBankBin);
        }

        /// <summary>
        /// Rename a list of WwiseEvents by addig a prefix.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="wwiseEvents">WwiseEvents to rename.</param>
        /// <param name="prefix">Prefix to add to the names.</param>
        private static void RenameWwiseEvents(IMEPackage pcc, List<ExportEntry> wwiseEvents, string prefix)
        {
            foreach (ExportEntry wwiseEvent in wwiseEvents)
            {
                if (!pcc.Game.IsGame1())
                {
                    wwiseEvent.ObjectName = new NameReference($"I{wwiseEvent.ObjectName.Name}", wwiseEvent.ObjectName.Number);
                }
            }
        }

        /// <summary>
        /// Rename a list of WwiseStreams.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="wwiseStreams">WwiseStreams to rename.</param>
        /// <param name="oldName">Old name to replace.</param>
        /// <param name="newName">New name to replace with.</param>
        private static void RenameWwiseStreams(IMEPackage pcc, List<ExportEntry> wwiseStreams, string oldName, string newName)
        {
            foreach (ExportEntry wwiseStream in wwiseStreams)
            {
                if (!pcc.Game.IsGame1())
                {
                    string name = wwiseStream.ObjectName.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                    wwiseStream.ObjectName = new NameReference(name, wwiseStream.ObjectName.Number);

                    if (pcc.Game.IsGame2())
                    {
                        NameProperty bankName = wwiseStream.GetProperty<NameProperty>("BankName");
                        if (bankName == null) { continue; }
                        bankName.Value = bankName.Value.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                        wwiseStream.WriteProperty(bankName);
                    }
                }
            }
        }

        /// <summary>
        /// Rename a list of SoundNodeWaves.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="nodeWaves">SoundNodeWaves to rename.</param>
        /// <param name="oldName">Old name to replace.</param>
        /// <param name="newName">New name to replace with.</param>
        private static void RenameSoundNodeWaves(IMEPackage pcc, List<ExportEntry> nodeWaves, string oldName, string newName)
        {
            foreach (ExportEntry nodeWave in nodeWaves)
            {
                string name = nodeWave.ObjectName.Name.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);
                nodeWave.ObjectName = new NameReference(name, nodeWave.ObjectName.Number);
            }
        }

		/// <summary>
		/// Update the IDs of a list of LE2 WwiseEvents with random IDs.
		/// </summary>
		/// <param name="wwiseEvts">Events to update.</param>
		/// <param name="random">The random object to generate ids.</param>
		/// <returns>KVP of old and new IDs. Used to update references.</returns>
		private static Dictionary<uint, uint> UpdateLE2EventIDs_EXPERIMENTAL(List<ExportEntry> events, Random random)
        {
            Dictionary<uint, uint> oldAndNewIDs = new();

            foreach (ExportEntry evt in events)
            {
                (uint oldID, uint newID) = UpdateLE2EventID_EXPERIMENTAL(evt, random);

                if (newID == 0) { continue; }

                oldAndNewIDs.Add(oldID, newID);
            }

            return oldAndNewIDs;
        }

		/// <summary>
		/// Update the ID of an LE2 WwiseEvent with a random ID, as they appear in the binary, instead of as props.
		/// </summary>
		/// <param name="wwiseEvt">Event to update.</param>
		/// <param name="random">The random object to generate the id.</param>
		/// <returns>KVP of old and new ID. Used to update references.</returns>
		private static (uint, uint) UpdateLE2EventID_EXPERIMENTAL(ExportEntry wwiseEvt, Random random)
        {
            WwiseEvent wwiseEvent = wwiseEvt.GetBinaryData<WwiseEvent>();
            uint oldID = wwiseEvent.WwiseEventID;
            uint newID = GenerateRandomID(random);
            wwiseEvent.WwiseEventID = newID;
            wwiseEvt.WriteBinary(wwiseEvent);

            return (oldID, newID);
		}

		/// <summary>
		/// Update the IDs of a list of ExportEntries with hashes of their names.
		/// </summary>
		/// <param name="entries">WwiseStreams to update.</param>
		/// <param name="random">If not null, the random object to generate ids, instead of the name.</param>
		/// <returns>KVP of old and new IDs. Used to update references.</returns>
		private static Dictionary<uint, uint> UpdateIDs_EXPERIMENTAL(List<ExportEntry> entries, Random random = null)
        {
            Dictionary<uint, uint> oldAndNewIDs = new();

            foreach (ExportEntry entry in entries)
            {
                (uint oldID, uint newID) = UpdateID_EXPERIMENTAL(entry, random);

                if (newID == 0) { continue; }

                oldAndNewIDs.Add(oldID, newID);
            }

            return oldAndNewIDs;
        }

        /// <summary>
        /// Update the ID of an ExportEntry with a hash of the provided name.
        /// </summary>
        /// <param name="entry">Entry to update.</param>
        /// <param name="random">Random object used for generating random IDs, otherwise use the object's name.</param>
        /// <param name="name">Name to use for the name generation, if not random. If not random and empty, use the object's name.</param>
        /// <returns>KVP of old and new ID. Used to update references.</returns>
        private static (uint, uint) UpdateID_EXPERIMENTAL(ExportEntry entry, Random random = null, string name = "")
        {
            IntProperty IDProp = entry.GetProperty<IntProperty>("Id");
            if (IDProp == null) { return (0, 0); }

            // Get/Generate IDs and little endian hashes
            uint oldID = unchecked((uint)IDProp.Value);
            uint newID = random != null
                ? GenerateRandomID(random)
                : CalculateFNV132Hash(string.IsNullOrEmpty(name) ? entry.ObjectName.Name : name);

            // Update the ID property
            IDProp.Value = unchecked((int)newID);
            entry.WriteProperty(IDProp);

            return (oldID, newID);
        }

        /// <summary>
        /// Update the IDs of a list of ExportEntries with hashes of their names.
        /// </summary>
        /// <param name="entries">WwiseStreams to update.</param>
        /// <returns>KVP of old and new IDs. Used to update references.</returns>
        private static Dictionary<uint, uint> UpdateIDs_LEGACY(List<ExportEntry> entries)
        {
            Dictionary<uint, uint> oldAndNewIDs = new();
            foreach (ExportEntry entry in entries)
            {
                (uint oldID, uint newID) = UpdateID_LEGACY(entry);

                if (newID == 0) { continue; }
                oldAndNewIDs.Add(oldID, newID);
            }

            return oldAndNewIDs;
        }

        /// <summary>
        /// Update the ID of an ExportEntry with a hash of its name.
        /// </summary>
        /// <param name="entry">Entry to update.</param>
        /// <returns>KVP of old and new ID. Used to update references.</returns>
        private static (uint, uint) UpdateID_LEGACY(ExportEntry entry)
        {
            string name = entry.ObjectName.Name;
            return UpdateID_LEGACY(entry, name);
        }

        /// <summary>
        /// Update the ID of an ExportEntry with a hash of the provided name.
        /// </summary>
        /// <param name="entry">Entry to update.</param>
        /// <param name="name">Name to use for hash.</param>
        /// <returns>KVP of old and new ID. Used to update references.</returns>
        private static (uint, uint) UpdateID_LEGACY(ExportEntry entry, string name)
        {
            IntProperty IDProp = entry.GetProperty<IntProperty>("Id");

            if (IDProp == null) { return (0, 0); }

            // Get/Generate IDs and little endian hashes
            uint oldID = unchecked((uint)IDProp.Value);
            uint newID = CalculateFNV132Hash(name);

            // Update the ID property
            IDProp.Value = unchecked((int)newID);
            entry.WriteProperty(IDProp);

            return (oldID, newID);
        }

        /// <summary>
        /// Rename a bioConversation's FXAs.
        /// Not useful as a standalone experiment, since other semi-unrelated elements need to be renamed too.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">Conversation the elements belong to.</param>
        /// <param name="oldName">Old name to replace in the elements.</param>
        /// <param name="newName">New name to replace in the elements.</param>
        private static void RenameFXAs(IMEPackage pcc, ExportEntry bioConversation, string oldName, string newName)
        {
            if (pcc == null || (pcc.Game is MEGame.ME1)) { return; }

            List<ExportEntry> fxas = GetFXAs(pcc, bioConversation);
            RenameFXAs(pcc, fxas, oldName, newName);
        }

        /// <summary>
        /// Rename a bioConversation's FXAs.
        /// Not useful as a standalone experiment, since other semi-unrelated elements need to be renamed too.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">Conversation the elements belong to.</param>
        /// <param name="fxas">List of FXAs to rename.</param>
        /// <param name="oldName">Old name to replace in the elements.</param>
        /// <param name="newName">New name to replace in the elements.</param>
        public static void RenameFXAs(IMEPackage pcc, List<ExportEntry> fxas, string oldName, string newName)
        {
            if (pcc == null || (pcc.Game is MEGame.ME1)) { return; }

            foreach (ExportEntry fxaExport in fxas)
            {
                string oldFxaFullName = fxaExport.ObjectName; // May contain _M, _F, or _NonSpkr
                string oldFxaName = oldFxaFullName; // Full name minus _M/_F, or including _NonSpkr

                if (oldFxaFullName[^2..].ToLower() is "_m" or "_f")
                {
                    oldFxaName = oldFxaFullName.Remove(oldFxaFullName.Length - 2);
                }
                else
                {
                    // Most likely a NonSpkr, in which case we'll use the full name
                    if (oldFxaFullName.EndsWith("_nonspkr", StringComparison.OrdinalIgnoreCase))
                    {
                        oldFxaName = oldFxaFullName;
                    }
                }

                string newFxaName = oldFxaName.Replace(oldName, newName);
                fxaExport.ObjectName = oldFxaFullName.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase);

                FaceFXAnimSet faceFXAnimSet = fxaExport.GetBinaryData<FaceFXAnimSet>();
                // Replace the old name in the name chunk
                List<string> names = faceFXAnimSet.Names.Select(name => name == oldFxaName ? newFxaName : name).ToList();
                faceFXAnimSet.Names = names;

                ArrayProperty<ObjectProperty> eventRefs = fxaExport.GetProperty<ArrayProperty<ObjectProperty>>("ReferencedSoundCues");
                // Set the paths with the new names and update the names of WwiseStreams
                if (eventRefs != null)
                {
                    foreach (FaceFXLine line in faceFXAnimSet.Lines)
                    {
                        // Update the ID for ME1
                        if (pcc.Game.IsGame1())
                        {
                            line.ID = line.ID.Replace(oldName, newName);
                        }

                        ExportEntry soundEvent;
                        if (pcc.Game is MEGame.ME2)
                        {
                            if (string.IsNullOrEmpty(line.Path)) { continue; }
                            soundEvent = pcc.FindExport(line.Path.Replace(oldName, newName, StringComparison.OrdinalIgnoreCase));
                        }
                        else
                        {
                            if (line.Index < 0 || eventRefs[line.Index].Value <= 0) { continue; }
                            soundEvent = pcc.GetUExport(eventRefs[line.Index].Value);
                        }

                        // We can't really do anything else if the sound event is null
                        if (soundEvent == null) { continue; }

                        line.Path = soundEvent.FullPath;
                    }
                }

                fxaExport.WriteBinary(faceFXAnimSet);
            }
        }

        /// <summary>
        /// Get a list containing all FXAs in a BioConversation.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">Conversation to get FXAs from.</param>
        /// <returns>List containing found FXAs.</returns>
        private static List<ExportEntry> GetFXAs(IMEPackage pcc, ExportEntry bioConversation)
        {
            List<ExportEntry> fxas = new();
            List<ObjectProperty> fxaRefs = new();

            ArrayProperty<ObjectProperty> maleFXAs = bioConversation.GetProperty<ArrayProperty<ObjectProperty>>("m_aMaleFaceSets");
            if (maleFXAs != null) { fxaRefs.AddRange(maleFXAs); }
            ArrayProperty<ObjectProperty> femaleFXAs = bioConversation.GetProperty<ArrayProperty<ObjectProperty>>("m_aFemaleFaceSets");
            if (femaleFXAs != null) { fxaRefs.AddRange(femaleFXAs); }
            ObjectProperty nonSpkrFxa = bioConversation.GetProperty<ObjectProperty>("m_pNonSpeakerFaceFXSet");
            if (nonSpkrFxa != null) { fxaRefs.Add(nonSpkrFxa); }

            foreach (ObjectProperty fxa in fxaRefs)
            {
                if (fxa.Value == 0) { continue; }

                ExportEntry fxaExport = pcc.GetUExport(fxa.Value);
                if (fxaExport == null) { continue; }

                fxas.Add(fxaExport);
            }

            return fxas;
        }

        /// <summary>
        /// Get a list of SoundCues, SoundNodeWaves, WwiseStreams, or WwiseEvents related to the given BioConversation.
        /// Assumes that found IEntries are ExportEntries.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">BioConversation the exports are referenced by.</param>
        /// <param name="targetClass">Class of exports to get.</param>
        /// <param name="conversation">Loaded Conversation, to avoid copy/pasting some its code.</param>
        /// <returns>List of ExportEntries of the given class.</returns>
        private static List<ExportEntry> GetAudioExports(IMEPackage pcc, ExportEntry bioConversation, AudioClass targetClass, ConversationExtended conversation = null)
        {
            if (pcc == null || bioConversation.ClassName != "BioConversation") { return null; }

            if (conversation == null)
            {
                conversation = new(bioConversation);
                conversation.LoadConversation(TLKManagerWPF.GlobalFindStrRefbyID, true);
            }

            ExportEntry package;

            // Try to get the parent package that contains the audio elements, which varies between games.
            if (pcc.Game.IsGame1())
            {
                if (!pcc.TryGetUExport(conversation.Sequence.idxLink, out package)) { return null; }
            }
            else if (pcc.Game.IsGame2())
            {
                if (!pcc.TryGetUExport(conversation.WwiseBank.idxLink, out package)) { return null; }
            }
            else
            {
                if (!pcc.TryGetUExport(bioConversation.idxLink, out package)) { return null; }
            }

            if (package != null && package.ClassName != "Package") { return new(); }

            // Avoid trying to get exports that belong to a different game
            if (pcc.Game.IsGame1())
            {
                if (targetClass is not (AudioClass.SoundCue or AudioClass.SoundNodeWave)) { return null; }
            }
            else
            {
                if (targetClass is (AudioClass.SoundCue or AudioClass.SoundNodeWave)) { return null; }
            }

            switch (targetClass)
            {
                case AudioClass.SoundCue:
                    return package.GetAllDescendants().Where(e => e.ClassName == "SoundCue")
                        .Select(e => (ExportEntry)e).ToList();
                case AudioClass.SoundNodeWave:
                    return package.GetAllDescendants().Where(e => e.ClassName == "SoundNodeWave")
                        .Select(e => (ExportEntry)e).ToList();
                case AudioClass.WwiseStream:
                    return package.GetAllDescendants().Where(e => e.ClassName == "WwiseStream")
                        .Select(e => (ExportEntry)e).ToList();
                case AudioClass.WwiseEvent:
                    return package.GetAllDescendants().Where(e => e.ClassName == "WwiseEvent")
                        .Select(e => (ExportEntry)e).ToList();
            }

            return null;
        }

        /// <summary>
        /// Check that the bioConversation follows the games' normal conversation structure.
        /// It does not display error messages to the user, as that's handled by the experiment callers.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="bioConversation">BioConversation to check.</param>
        /// <param name="conversation">Loaded Conversation, to avoid copy/pasting some its code.</param>
        /// <returns>Error message resulting of the check, if one is found; empty string otherwise.</returns>
        private static string CheckConversationStructure(IMEPackage pcc, ExportEntry bioConversation, ConversationExtended conversation = null)
        {
            if (bioConversation.ClassName != "BioConversation")
            {
                return "Selected export is not a BioConversation";
            }

            if (conversation == null)
            {
                conversation = new(bioConversation);
                conversation.LoadConversation(TLKManagerWPF.GlobalFindStrRefbyID, true);
            }

            if (bioConversation.idxLink == 0 || !pcc.TryGetUExport(bioConversation.idxLink, out ExportEntry dLink) || dLink.ClassName != "Package")
            {
                return "BioConversation not children of a Package export. Make sure to keep the normal structure of the game's conversations.";
            }

            // ME1 and ME2 have the audio elements in a separate package.
            if (pcc.Game.IsGame1() && (!pcc.TryGetUExport(conversation.Sequence.idxLink, out ExportEntry sLink) || sLink.ClassName != "Package"))
            {
                return "BioConversation's audio package not children of a Package export. Make sure to keep the normal structure of ME1's conversations.";
            }
            else if (pcc.Game.IsGame2() && (!pcc.TryGetUExport(conversation.WwiseBank.idxLink, out ExportEntry wLink) || wLink.ClassName != "Package"))
            {
                return "BioConversation's audio package not children of a Package export. Make sure to keep the normal structure of ME2's conversations.";
            }

            return "";
        }

        /// <summary>
        /// Wrapper for UpdateAmbPerfClass so it can used as a full experiment on its own.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void UpdateAmbPerfClassExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.SelectedItem.Entry.ClassName is not "SFXAmbPerfGameData")
            {
                ShowError("Selected export is not an SFXAmbPerfGameData");
                return;
            }

            int propResourceID = PromptForInt("PropResource export number:", "Not a valid export number. It must be positive integer", -1, "PropResouce export number");
            if (propResourceID == -1) { return; }
            if (!pew.Pcc.TryGetUExport(propResourceID, out ExportEntry propResource))
            {
                ShowError("Could not find the export number.");
                return;
            }
            if (propResource.ClassName != "Class")
            {
                ShowError("Provided export is not a class.");
                return;
            }

            UpdateAmbPerfClass(pew.Pcc, (ExportEntry)pew.SelectedItem.Entry, propResource);

            MessageBox.Show("Properties of SFXAmbPerfGameData updated successfully.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Batch update WepPropClass, PropName, and PropResource props of an AmbPerfs in a selected Package.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void BatchUpdateAmbPerfClassExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.SelectedItem.Entry.ClassName is not "Package")
            {
                ShowError("Selected export is not an Package");
                return;
            }

            int propResourceID = PromptForInt("PropResource export number:", "Not a valid export number. It must be positive integer", -1, "PropResouce export number");
            if (propResourceID == -1) { return; }
            if (!pew.Pcc.TryGetUExport(propResourceID, out ExportEntry propResource))
            {
                ShowError("Could not find the export number.");
                return;
            }
            if (propResource.ClassName != "Class")
            {
                ShowError("Provided export is not a class.");
                return;
            }

            string propClass = propResource.InstancedFullPath;
            string propName = propResource.ObjectName.Name.Replace("SFXWeapon_", "", StringComparison.OrdinalIgnoreCase);

            pew.SelectedItem.Entry.GetAllDescendants().ForEach(entry =>
            {
                if (entry.ClassName == "SFXAmbPerfGameData")
                {
                    UpdateAmbPerfClass(pew.Pcc, (ExportEntry)entry, propResource, propClass, propName);
                }
            });

            MessageBox.Show("Properties of children SFXAmbPerfGameDatas updated successfully.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Update WepPropClass, PropName, and PropResource props of an AmbPerf.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="ambPerfGameData">Export to update.</param>
        /// <param name="propResource">Weapon class export entry, from which all the needed information is derived.</param>
        /// <param name="propClass">Prop class instantiated named. Passed when used in a batch.</param>
        /// <param name="propName">Prop class name minus the SFXWeapon_ part. Passed when used in a batch.</param>
        public static void UpdateAmbPerfClass(IMEPackage pcc, ExportEntry ambPerfGameData, ExportEntry propResource, string propClass = "", string propName = "")
        {
            if (string.IsNullOrEmpty(propClass))
            {
                propClass = propResource.InstancedFullPath;
            }

            if (string.IsNullOrEmpty(propName))
            {
                propName = propResource.ObjectName.Name.Replace("SFXWeapon_", "", StringComparison.OrdinalIgnoreCase);
            }

            PropertyCollection props = ambPerfGameData.GetProperties();

            props.AddOrReplaceProp(new StrProperty(propClass, "m_sWepPropClass"));
            props.AddOrReplaceProp(new NameProperty(propName, "m_nmPropName"));
            props.AddOrReplaceProp(new ObjectProperty(propResource, "m_pPropResource"));

            ambPerfGameData.WriteProperties(props);
        }

        /// <summary>
        /// Replaces the colors in the DirectionalSamples of the 1D Lightmap of a StaticMeshComponent
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void Replace1DLightMapColors(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            IMEPackage pcc = pew.Pcc;
            if (pew.SelectedItem.Entry.ClassName is not "StaticMeshComponent")
            {
                ShowError("Selected export is not an StaticMeshComponent");
                return;
            }

            ExportEntry component = pew.SelectedItem.Entry as ExportEntry;

            if (ObjectBinary.From(component) is not StaticMeshComponent sc)
            {
                ShowError("Wrong binary data.");
                return;
            }

            Dictionary<int, string> colorMap = GetColorMap(sc.LODData);

            string colors = string.Join("; ", colorMap.Select(pair => $"{pair.Key}: {pair.Value}"));

            MessageBoxResult response = MessageBox.Show($"Found {colorMap.Count} colors.\n\nDo you want to copy them to the clipboard?\nThey'll appear in the form of <color id>: <hexadecimal>.", "", MessageBoxButton.YesNo);
            if (response == MessageBoxResult.Yes) { Clipboard.SetText(colors); }

            string newColorsString = PromptDialog.Prompt(null,
                "Paste a ; separated list of color IDs and the new hexadecimal color values to patch, in the following form:\n" +
                "<color id 1>: <hexadecimal 1>; <color id 2>: <hexadecimal 2>; ...\n\n");

            if (string.IsNullOrEmpty(newColorsString))
            {
                ShowError("Invalid colors list.");
                return;
            }

            Dictionary<int, (int, int, int)> newColorMap = new();

            foreach (string s in newColorsString.Split(";"))
            {
                if (!s.Contains(':'))
                {
                    ShowError("Wrong formatting for color ids and hex.");
                    return;
                }

                // Validate values
                string[] temp = s.Trim().Split(":");
                if (!int.TryParse(temp[0], out int id))
                {
                    ShowError($"The {s}'s id is not an int.");
                    return;
                }

                newColorMap.Add(id, HexToRGB(temp[1].Trim()));
            }

            ApplyColorMap(newColorMap, sc.LODData);

            component.WriteBinary(sc);

            MessageBox.Show("The colors were sucessfully replaced", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Replaces the colors in the DirectionalSamples of the 1D Lightmap of the StaticMeshComponent of the given export IDs.
        /// /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void Replace1DLightMapColorsOfExports(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            IMEPackage pcc = pew.Pcc;

            // Get IDs of exports to edit
            string exportsString = PromptDialog.Prompt(null, "Write a comma separated list of export IDs of the StaticMeshComponents to edit");
            if (string.IsNullOrEmpty(exportsString))
            {
                ShowError("Invalid list");
                return;
            }

            List<ExportEntry> components = new();

            foreach (string exportStr in exportsString.Split(','))
            {
                if (!int.TryParse(exportStr, out int id))
                {
                    ShowError($"{exportStr} is not a valid ID");
                    return;
                }

                if (!pcc.TryGetUExport(id, out ExportEntry export))
                {
                    ShowError($"{exportStr} is not a valid export");
                    return;
                }

                if (export.ClassName != "StaticMeshComponent")
                {
                    ShowError($"{exportStr} is not a StaticMeshComponent");
                    return;
                }

                components.Add(export);
            }

            string colors = "";
            int mapCount = 0;

            foreach (ExportEntry component in components)
            {
                if (ObjectBinary.From(component) is not StaticMeshComponent sc) { continue; }

                Dictionary<int, string> colorMap = GetColorMap(sc.LODData);
                if (colorMap.Count == 0) { continue; } // Takes care of components with no 1D LightMaps

                colors += $"IDX{component.UIndex} - {string.Join("; ", colorMap.Select(pair => $"{pair.Key}: {pair.Value}"))}@\n";

                mapCount++;
            }

            if (string.IsNullOrEmpty(colors))
            {
                ShowError("No 1D LightMaps were found in the file.");
                return;
            }

            MessageBoxResult response = MessageBox.Show($"Found {mapCount} 1D LightMaps.\n\nDo you want to copy the colors to the clipboard?\n\nThey'll appear in the following form:\nIDX<lightMap index> - <color id>: <hexadecimal>; ...", "", MessageBoxButton.YesNo);
            if (response == MessageBoxResult.Yes) { Clipboard.SetText(colors); }

            string newColorsString = PromptDialog.Prompt(null,
                "Paste a list of light map IDs and a ; separated list of their color IDs and the new hexadecimal color values to patch, in the following form:\n" +
                "IDX<map export index 1> - <color id 1>: <hexadecimal 1>; <color id 2>: <hexadecimal 2>; ...\n" +
                "IDX<map export index n> - <color id n>: <hexadecimal n>; <color id n>: <hexadecimal n>; ...\n\n");

            if (string.IsNullOrEmpty(newColorsString))
            {
                ShowError("Invalid colors list.");
                return;
            }

            foreach (string line in newColorsString.Split('@'))
            {
                if (string.IsNullOrEmpty(line)) { continue; }

                string[] parts = line.Split("-");
                if (!int.TryParse(parts[0].Trim()[3..], out int idx)) { continue; }
                string newColors = parts[1].Trim();

                if (!pcc.TryGetUExport(idx, out ExportEntry component)) { continue; }
                if (ObjectBinary.From(component) is not StaticMeshComponent sc) { continue; }

                Dictionary<int, (int, int, int)> newColorMap = new();

                foreach (string s in newColors.Split(";"))
                {
                    if (!s.Contains(':')) { continue; }

                    // Validate values
                    string[] temp = s.Trim().Split(":");
                    if (!int.TryParse(temp[0], out int id)) { continue; }

                    newColorMap.Add(id, HexToRGB(temp[1].Trim()));
                }

                ApplyColorMap(newColorMap, sc.LODData);

                component.WriteBinary(sc);
            }

            MessageBox.Show("The colors were sucessfully replaced", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Replaces the colors in the DirectionalSamples of the 1D Lightmap of all StaticMeshComponent
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void BatchReplace1DLightMapColors(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            IMEPackage pcc = pew.Pcc;

            List<ExportEntry> components = pcc.Exports.Where(exp => exp.ClassName == "StaticMeshComponent").ToList();

            if (components.Count == 0)
            {
                ShowError("No StaticMeshComponents found in the file.");
                return;
            }

            string colors = "";
            int mapCount = 0;

            foreach (ExportEntry component in components)
            {
                if (ObjectBinary.From(component) is not StaticMeshComponent sc) { continue; }

                Dictionary<int, string> colorMap = GetColorMap(sc.LODData);
                if (colorMap.Count == 0) { continue; } // Takes care of components with no 1D LightMaps

                colors += $"IDX{component.UIndex} - {string.Join("; ", colorMap.Select(pair => $"{pair.Key}: {pair.Value}"))}@\n";

                mapCount++;
            }

            if (string.IsNullOrEmpty(colors))
            {
                ShowError("No 1D LightMaps were found in the file.");
                return;
            }

            MessageBoxResult response = MessageBox.Show($"Found {mapCount} 1D LightMaps.\n\nDo you want to copy the colors to the clipboard?\n\nThey'll appear in the following form:\nIDX<lightMap index> - <color id>: <hexadecimal>; ...", "", MessageBoxButton.YesNo);
            if (response == MessageBoxResult.Yes) { Clipboard.SetText(colors); }

            string newColorsString = PromptDialog.Prompt(null,
                "Paste a list of light map IDs and a ; separated list of their color IDs and the new hexadecimal color values to patch, in the following form:\n" +
                "IDX<map export index 1> - <color id 1>: <hexadecimal 1>; <color id 2>: <hexadecimal 2>; ...\n" +
                "IDX<map export index n> - <color id n>: <hexadecimal n>; <color id n>: <hexadecimal n>; ...\n\n");

            if (string.IsNullOrEmpty(newColorsString))
            {
                ShowError("Invalid colors list.");
                return;
            }

            foreach (string line in newColorsString.Split('@'))
            {
                if (string.IsNullOrEmpty(line)) { continue; }

                string[] parts = line.Split("-");
                if (!int.TryParse(parts[0].Trim()[3..], out int idx)) { continue; }
                string newColors = parts[1].Trim();

                if (!pcc.TryGetUExport(idx, out ExportEntry component)) { continue; }
                if (ObjectBinary.From(component) is not StaticMeshComponent sc) { continue; }

                Dictionary<int, (int, int, int)> newColorMap = new();

                foreach (string s in newColors.Split(";"))
                {
                    if (!s.Contains(':')) { continue; }

                    // Validate values
                    string[] temp = s.Trim().Split(":");
                    if (!int.TryParse(temp[0], out int id)) { continue; }

                    newColorMap.Add(id, HexToRGB(temp[1].Trim()));
                }

                ApplyColorMap(newColorMap, sc.LODData);

                component.WriteBinary(sc);
            }

            MessageBox.Show("The colors were sucessfully replaced", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Sets/unsets forced export flag on an export and all sub children
        /// </summary>
        /// <param name="exp"></param>
        /// <param name="set"></param>
        public static void SetForcedExportFlag(ExportEntry exp, bool set)
        {
            List<IEntry> entries = exp.GetAllDescendants();
            entries.Add(exp);

            foreach (IEntry entry in entries)
            {
                if (entry is not ExportEntry export) { continue; }

                if (export.ClassName == "ObjectReferencer") { continue; }

                export.SetForcedExportFlag(set);
            }
        }

        /// <summary>
        /// Adds the ForcedExport flag to all descendant exports of the selected export, including itself
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void MakeExportsNonForced(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            IMEPackage pcc = pew.Pcc;

            if (pew.SelectedItem == null) { return; }

            if (pew.SelectedItem.Entry is not ExportEntry)
            {
                ShowError("The selected entry is not an export");
                return;
            }

            SetForcedExportFlag(pew.SelectedItem.Entry as ExportEntry, false);
            MessageBox.Show("Removed ForcedExport flag in all exports", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Adds the ForcedExport flag to all descendant exports of the selected export, including itself
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void MakeExportsForced(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            IMEPackage pcc = pew.Pcc;

            if (pew.SelectedItem == null) { return; }

            if (pew.SelectedItem.Entry is not ExportEntry)
            {
                ShowError("The selected entry is not an export");
                return;
            }

            SetForcedExportFlag(pew.SelectedItem.Entry as ExportEntry, true);
            MessageBox.Show("Set the ForcedExport flag in all exports", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Gathers all the colors in the DirectionalSamples of a the 1D LightMap in the LODData.
        /// </summary>
        /// <param name="LODData">LODs to get the samples from.</param>
        /// <returns>A dictionary of packged RGBA integer keys and its corresponding hex color.</returns>
        private static Dictionary<int, string> GetColorMap(StaticMeshComponentLODInfo[] LODData)
        {
            Dictionary<int, string> colorMap = new();

            foreach (StaticMeshComponentLODInfo lod in LODData)
            {
                if (lod.LightMap.LightMapType == ELightMapType.LMT_1D && lod.LightMap is LightMap_1D lm1)
                {
                    foreach (QuantizedDirectionalLightSample qds in lm1.DirectionalSamples)
                    {
                        List<string> sample = new();
                        colorMap[qds.Coefficient1.ToRgba()] = RGBToHex(qds.Coefficient1);
                        colorMap[qds.Coefficient2.ToRgba()] = RGBToHex(qds.Coefficient2);
                        colorMap[qds.Coefficient3.ToRgba()] = RGBToHex(qds.Coefficient3);
                    }
                }
            }

            return colorMap;
        }

        /// <summary>
        /// Applies a color map of packed rgba int keys and (r, g, b) colors to the directional samples in the 1D maps.
        /// </summary>
        /// <param name="newColorMap">New colors to apply.</param>
        /// <param name="LODData">LOD to apply the colors to.</param>
        private static void ApplyColorMap(Dictionary<int, (int, int, int)> newColorMap, StaticMeshComponentLODInfo[] LODData)
        {
            foreach (StaticMeshComponentLODInfo lod in LODData)
            {
                if (lod.LightMap.LightMapType == ELightMapType.LMT_1D && lod.LightMap is LightMap_1D lm1)
                {
                    foreach (QuantizedDirectionalLightSample qds in lm1.DirectionalSamples)
                    {
                        List<string> sample = new();
                        qds.Coefficient1 = EditColor(qds.Coefficient1, newColorMap);
                        qds.Coefficient2 = EditColor(qds.Coefficient2, newColorMap);
                        qds.Coefficient3 = EditColor(qds.Coefficient3, newColorMap);
                    }
                }
            }
        }

        /// <summary>
        /// Converts the RGB values in a Color to hexadecimal.
        /// </summary>
        /// <param name="coefficient">Color to edit.</param>
        /// <returns>The hexadecimal string.</returns>
        private static string RGBToHex(Color coefficient)
        {
            byte red = Convert.ToByte(coefficient.R);
            byte green = Convert.ToByte(coefficient.G);
            byte blue = Convert.ToByte(coefficient.B);

            return $"#{red:X2}{green:X2}{blue:X2}";
        }

        /// <summary>
        /// Converts a hexadecimal color into R,G,B values.
        /// </summary>
        /// <param name="hexColor">Hexadecimal color.</param>
        /// <returns>R,G,B tuple.</returns>
        private static (int, int, int) HexToRGB(string hexColor)
        {
            if (hexColor.Length == 7 && hexColor[0] == '#')
            {
                byte red = Convert.ToByte(hexColor.Substring(1, 2), 16);
                byte green = Convert.ToByte(hexColor.Substring(3, 2), 16);
                byte blue = Convert.ToByte(hexColor.Substring(5, 2), 16);


                return (red, green, blue);
            }
            else
            {
                return (0, 0, 0);
            }
        }

        /// <summary>
        /// Edit the R,G,B values of a Color with the ones provided in the colorMap.
        /// </summary>
        /// <param name="color">Color to edit.</param>
        /// <param name="colorMap">Map containing the new color.</param>
        /// <returns>Edited color.</returns>
        private static Color EditColor(Color color, Dictionary<int, (int, int, int)> colorMap)
        {
            if (colorMap.TryGetValue(color.ToRgba(), out (int, int, int) rgb))
            {
                color.R = (byte)rgb.Item1;
                color.G = (byte)rgb.Item2;
                color.B = (byte)rgb.Item3;
            }
            return color;
        }

        /// <summary>
        /// Collect all StaticMeshComponents, referenced by StatichMeshActors, and add them into a new StaticMeshCollectionActor
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void CollectSMCsintoSMCA(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            IMEPackage pcc = pew.Pcc;

            bool trashActors = MessageBoxResult.Yes == MessageBox.Show(
                "Trash actors that referenced the StaticMeshComponents?\n" +
                "References to the actors in the PersistentLevel will be removed, but other references may remain.",
                "Trash actors", MessageBoxButton.YesNo);

            List<ExportEntry> actors = pcc.Exports.Where(exp => exp.ClassName == "StaticMeshActor").ToList();

            if (actors.Count == 0)
            {
                ShowError("No StaticMeshActors found in the file.");
                return;
            }

            Dictionary<ExportEntry, (Vector3, Rotator, Vector3)> SMCsAndPos = [];
            List<IEntry> actorsToTrash = [];

            // Collect components referenced by actors and the location, rotation, and draw scale values
            foreach (ExportEntry actor in actors)
            {
                PropertyCollection actorProps = actor.GetProperties();

                ObjectProperty smcRef = actorProps.GetProp<ObjectProperty>("StaticMeshComponent");

                if (smcRef == null || !pcc.TryGetUExport(smcRef.Value, out ExportEntry smc))
                {
                    continue;
                }

                Vector3 loc = GetTransformationData(actor, "Location");
                Vector3 rot = GetTransformationData(actor, "Rotation");
                Vector3 draw = GetTransformationData(actor, "DrawScale3D");

                SMCsAndPos.Add(smc, (loc, new Rotator((int)rot.X, (int)rot.Y, (int)rot.Z), draw));

                actor.RemoveProperty("StaticMeshComponent");
                actorsToTrash.Add(actor);
            }

            // Prepare the props for the new StaticMeshCollectionActor
            PropertyCollection collectionProps = [
                new ArrayProperty<ObjectProperty>(
                    SMCsAndPos.Select(kvp => new ObjectProperty(kvp.Key)), "StaticMeshComponents"),
                new NameProperty("StaticMeshCollectionActor", "Tag")
            ];

            ExportEntry persistentLevel = pcc.FindExport("TheWorld.PersistentLevel");

            // Create the actor
            ExportEntry smca = CreateExport(pcc, pcc.GetNextIndexedName("StaticMeshCollectionActor"), "StaticMeshCollectionActor",
                persistentLevel, collectionProps);

            // Prepare the binary for the new StaticMeshCollectionActor
            StaticMeshCollectionActor collectionBinary = new()
            {
                Export = smca,
                Components = SMCsAndPos.Select(kvp => kvp.Key.UIndex).ToList(),
                LocalToWorldTransforms = SMCsAndPos.Select(kvp =>
                {
                    (Vector3 loc, Rotator rot, Vector3 draw) = kvp.Value;
                    return ActorUtils.ComposeLocalToWorld(loc, rot, draw);
                }).ToList()
            };
            smca.WriteBinary(collectionBinary);

            // Add the new collection actor reference to the PersistentLevel
            Level plBinary = ObjectBinary.From<Level>(persistentLevel);
            plBinary.Actors.Add(smca.UIndex);
            if (trashActors)
            {
                foreach (IEntry actor in actorsToTrash)
                {
                    plBinary.Actors.TryRemove((uidx => uidx == actor.UIndex), out _);
                }
            }
            persistentLevel.WriteBinary(plBinary);

            // Relink the components to the new collection actor
            foreach (KeyValuePair<ExportEntry, (Vector3, Rotator, Vector3)> kvp in SMCsAndPos)
            {
                kvp.Key.idxLink = smca.UIndex;
            }

            if (trashActors)
            {
                EntryPruner.TrashEntries(pcc, actorsToTrash);
            }

            MessageBox.Show($"Created {smca.InstancedFullPath} with {SMCsAndPos.Count} StaticMeshComponents", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Get the transformation data that matches the given propName.
        /// </summary>
        /// <param name="actor">Actor to find the data on.</param>
        /// <param name="propName">Name of the prop to get the data of.</param>
        /// <returns>Vector3 containing the three transformation values of the prop.</returns>
        private static Vector3 GetTransformationData(ExportEntry actor, string propName)
        {
            StructProperty prop = actor.GetProperty<StructProperty>(propName);
            PackageCache cache = new PackageCache();
            // Try to get the data from the archetype.
            // Useful in case of prefabs.
            if (prop == null)
            {
                IEntry archetype = actor.Archetype;

                if (archetype == null) { return new Vector3(); } // Exit if no prop in actor or archeytpe

                if (archetype is ImportEntry entry)
                {
                    archetype = EntryImporter.ResolveImport(entry, cache);
                }

                prop = ((ExportEntry)archetype).GetProperty<StructProperty>(propName);
            }

            switch (propName)
            {
                case "Location":
                case "DrawScale3D":
                    return prop != null
                        ? new Vector3(prop.GetProp<FloatProperty>("X"), prop.GetProp<FloatProperty>("Y"), prop.GetProp<FloatProperty>("Z"))
                        : new Vector3(0, 0, 0);
                case "Rotation":
                    return prop != null
                        ? new Vector3(prop.GetProp<FloatProperty>("Pitch"), prop.GetProp<FloatProperty>("Yaw"), prop.GetProp<FloatProperty>("Roll"))
                        : new Vector3(0, 0, 0);
                default:
                    return new Vector3(0, 0, 0);
            }
        }

        /// <summary>
        /// Creates instances of all the prefab archetypes of a Prefab into the file's persistent level.
        /// </summary>
        /// <param name="pew">Current PE window.</param>
        public static void AddPrefabToLevel(PackageEditorWindow pew)
        {
            PackageCache cache = new PackageCache();
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null) { return; }

            if (pew.SelectedItem.Entry.ClassName is not "Prefab" || !(pew.SelectedItem.Entry is ExportEntry prefab))
            {
                ShowError("Selected export is not Prefab");
                return;
            }

            ArrayProperty<ObjectProperty> prefabArchetypes = prefab.GetProperty<ArrayProperty<ObjectProperty>>("PrefabArchetypes");
            if (prefabArchetypes == null)
            {
                ShowError("The Prefab contains no PrefabArchetypes property");
                return;
            }

            if (!(pew.Pcc.FindExport("TheWorld.PersistentLevel") is ExportEntry { ClassName: "Level" } levelExport))
            {
                ShowError("No PersistentLevel found in the file.");
                return;
            }

            Level level = ObjectBinary.From<Level>(levelExport);

            foreach (ObjectProperty archRef in prefabArchetypes)
            {
                // Either cast the archetype or resolve it, so we clone an ExportEntry
                IEntry entry = pew.Pcc.GetEntry(archRef.Value);
                ExportEntry archetype = ResolveEntryToExport(entry, cache);

                ExportEntry newExport;

                // General creation
                switch (archetype.ClassName)
                {
                    case "BioDoor":
                        continue; // Skip BioDoors, as adding the causes crashes
                    case "PointLight":
                    case "SpotLight":
                    case "StaticMeshActor":
                        newExport = CreateExport(pew.Pcc, archetype.ObjectName, archetype.ClassName, levelExport, archetype.GetProperties(),
                            null, null, null, archetype); // Create the export
                        AddStack(newExport); // Add preProps binary
                        break;
                    default:
                        newExport = ClonePrefabArchetype(entry, archetype, levelExport);
                        break;
                }

                // Specific operations on the different classes. We could have a single switch case, but given that they need the export to already
                // be created, and the specificities, it's cleaner to have two separate steps.
                switch (archetype.ClassName)
                {
                    case "PointLight":
                    case "SpotLight":
                        AddLightingChannelsToComponent(pew.Pcc, archetype);
                        break;
                    case "StaticMeshActor":
                        AddComponentsToActor(pew.Pcc, archetype, newExport); // Copy relevant components
                        break;
                    case "BioSunActor":
                        FixPackageOfSunSprites(pew.Pcc, archetype.GetProperties());
                        break;
                    default:
                        break;
                }

                level.Actors.Add(newExport.UIndex);
            }

            levelExport.WriteBinary(level);

            MessageBox.Show("Added instances of all the archetypes in the Prefab to the PersistentLevel.", "Success", MessageBoxButton.OK);
        }

        /// <summary>
        /// Add the StaticMeshComponent and CollisionComponent of the source into the target, adding their proper binary in the process.
        /// </summary>
        /// <param name="pcc">Package to operate on.</param>
        /// <param name="source">Source export to clone the components from.</param>
        /// <param name="target">Target export to clone the components into.</param>
        private static void AddComponentsToActor(IMEPackage pcc, ExportEntry source, ExportEntry target)
        {
            PropertyCollection sourceProps = source.GetProperties();
            PropertyCollection targetProps = target.GetProperties();

            switch (target.ClassName)
            {
                case "StaticMeshActor":
                    CopyComponentToProps(pcc, "StaticMeshComponent", target, sourceProps, targetProps);
                    CopyComponentToProps(pcc, "CollisionComponent", target, sourceProps, targetProps);
                    break;
                default:
                    break;
            }

            target.WriteProperties(targetProps);
        }

        /// <summary>
        /// Copy a source component into a new object, and add the new property to the target collection.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="componentName">Name of the component to copy.</param>
        /// <param name="parent">Parent export to link the component to.</param>
        /// <param name="sourceProps">Props possibly containing the component to copy.</param>
        /// <param name="targetProps">Props to copy the component into.</param>
        /// <returns></returns>
        private static void CopyComponentToProps(IMEPackage pcc, string componentName, ExportEntry parent, PropertyCollection sourceProps, PropertyCollection targetProps)
        {
            PackageCache cache = new PackageCache();
            ObjectProperty componentRef = sourceProps.GetProp<ObjectProperty>(componentName);

            if (componentRef != null)
            {
                ExportEntry sourceComponent = ResolveEntryToExport(pcc.GetEntry(componentRef.Value), cache);
                PropertyCollection sourceComponentProps = sourceComponent.GetProperties();
                ExportEntry newComponent = CreateExport(pcc, sourceComponent.ObjectName, sourceComponent.ClassName, parent, sourceComponentProps,
                    sourceComponent.GetBinaryData(), new byte[8]);

                targetProps.AddOrReplaceProp(new ObjectProperty(newComponent.UIndex, componentName));
            }
        }

        /// <summary>
        /// Clone an archetype from a prefab into the PersistentLevel.
        /// </summary>
        /// <param name="archetypeEntry">Archetype entry, may be an import or an export.</param>
        /// <param name="archetype">Resolved export of the archetype, in case it was an import.</param>
        /// <param name="persistentLevel">PersistentLevel to add the clone to.</param>
        /// <returns></returns>
        private static ExportEntry ClonePrefabArchetype(IEntry archetypeEntry, ExportEntry archetype, ExportEntry persistentLevel)
        {
            ExportEntry newExport = EntryCloner.CloneEntry(archetype);
            newExport.Archetype = archetypeEntry;
            newExport.idxLink = persistentLevel.UIndex;

            // Set the proper flags
            newExport.ObjectFlags &= ~UnrealFlags.EObjectFlags.ArchetypeObject;
            newExport.ObjectFlags &= ~UnrealFlags.EObjectFlags.Public;
            newExport.ObjectFlags |= UnrealFlags.EObjectFlags.Transactional;

            ObjectBinary binary = ObjectBinary.From(newExport);
            if (binary == null) { newExport.WriteBinary(ObjectBinary.Create(newExport.ClassName, newExport.FileRef.Game, newExport.GetProperties())); }

            return newExport;
        }

        /// <summary>
        /// Add lighting channels to the LightComponents, in case they don't have them, as otherwise they won't appear.
        /// You'd think that you'd be better copying the component and adding it in the PersistentLevel,
        /// but that seems to do nothing, they need to be added to the archetype in the Prefab.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="parent">Parent export of the LightComponent.</param>
        private static void AddLightingChannelsToComponent(IMEPackage pcc, ExportEntry parent)
        {
            PackageCache cache = new PackageCache();
            ObjectProperty componentRef = parent.GetProperties().GetProp<ObjectProperty>("LightComponent");

            if (componentRef != null)
            {
                ExportEntry lightComponent = ResolveEntryToExport(pcc.GetEntry(componentRef.Value), cache);

                StructProperty lightingChannels = lightComponent.GetProperty<StructProperty>("LightingChannels")
                    ?? new StructProperty("LightingChannelContainer", new PropertyCollection(), "LightingChannels");

                lightingChannels.Properties.AddOrReplaceProp(new BoolProperty(true, "Static"));
                lightingChannels.Properties.AddOrReplaceProp(new BoolProperty(true, "Dynamic"));

                lightComponent.WriteProperty(lightingChannels);
            }
        }

        /// <summary>
        /// Find the SunSprite components that are ImportEntries, if any, then change their package file to SFXGame, if it's BIOC_Base.
        /// </summary>
        /// <param name="pcc">Pcc to operate on.</param>
        /// <param name="props">Props containing the components references.</param>
        private static void FixPackageOfSunSprites(IMEPackage pcc, PropertyCollection props)
        {
            foreach (Property prop in props)
            {
                if (prop.PropType != PropertyType.ObjectProperty && !prop.Name.Name.Contains("Sprite")) { continue; }
                // if (prop.PropType != PropertyType.ObjectProperty || (!prop.Name.Name.Contains("HaloSprite") && !prop.Name.Name.Contains("FlareSprite"))) { continue; }

                IEntry flareEntry = pcc.GetEntry(((ObjectProperty)prop).Value);

                ImportEntry flareImport;

                // Try to find if the component or its archetype are an import,
                // so we can operate on them
                if (flareEntry is ExportEntry export)
                {
                    IEntry flareArchetype = export.Archetype;

                    if (flareArchetype is ImportEntry import) { flareImport = import; }
                    else { continue; } // Neither the component nor its archetype were an import, so we skip it
                }
                else
                {
                    flareImport = (ImportEntry)flareEntry;
                }

                if (flareImport.PackageFile.CaseInsensitiveEquals("BIOC_Base"))
                {
                    flareImport.PackageFile = "SFXGame";
                }
            }
        }

        /// <summary>
        /// Adds a level streaming kismet to either TheWorld or PersistentLevel.
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void AddStreamingKismetExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            string filename = PromptForStr("Name of file to set in the streaming kismet:", "Not a valid file name.");
            if (string.IsNullOrEmpty(filename))
            {
                ShowError("Not a valid file name.");
                return;
            }
            bool inPersistentLevel = PromptForBool("Yes adds the object to the PersistentLevel. No adds the object to TheWorld", "To PersistentLevel?");

            AddStreamingKismet(pew.Pcc, filename, inPersistentLevel);

            ShowSuccess($"{filename} streaming kismet added to {(inPersistentLevel ? "the PersistentLevel" : "TheWorld")}");
        }

        /// <summary>
        /// Set the loading and streaming of the given file name in all the BioTriggerStreams where the conditional file is present.
        /// </summary>
        /// <param name="pew">Current PE window</param>
        public static void StreamFileExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null) { return; }

            string filename = PromptForStr("Name of file to stream:", "Not a valid file name.");
            if (string.IsNullOrEmpty(filename))
            {
                ShowError("Not a valid file name.");
                return;
            }
            string conditionalFile = PromptForStr("Name of conditional file:", "Not a valid file name.");
            if (string.IsNullOrEmpty(conditionalFile))
            {
                ShowError("Not a valid file name.");
                return;
            }

            StreamFile(pew.Pcc, filename, conditionalFile);

            ShowSuccess($"Added loading and streaming for {filename} wherever {conditionalFile} is present");
        }
        /// <summary>
        /// Add all the strings in a tlk file as entries/replies in a BioConversation.
        /// </summary>
        /// <param name="pcc">Package to operate on.</param>
        /// <param name="talkfile">BioTlkFile export.</param>
        /// <param name="bioConversation">Conversation to be edited.</param>
        public static void CreateConversation(ME1TalkFile talkfile, IMEPackage pcc, ExportEntry bioConversation)
        {
            ConversationExtended conversation = new(bioConversation);
            int totalStrings = talkfile.StringRefs?.Count ?? 0;
            int processedCount = 0;

            // If more than 20 strings, tell the user there's gonna be a lot of dialogs
            if (totalStrings > 20)
            {
                bool proceed = PromptForBool(
                    $"This TLK contains {totalStrings} strings. You will be prompted once for each string to determine whether it is a reply node. Do you want to continue?",
                    "Warning");
                if (!proceed)
                {
                    ShowError("Operation cancelled.");
                    return;
                }
            }

            // Enumerate all strings in the TLK export and ask the user if they are reply nodes or entry nodes,
            // then add them to the conversation accordingly
            foreach (var stringref in talkfile.StringRefs)
            {
                string message = $"Is this a reply node?\n\n{stringref.Data}";
                MessageBoxResult choice = MessageBox.Show(message, "Select node type", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

                if (choice == MessageBoxResult.Cancel)
                {
                    conversation.Export.WriteProperties(conversation.BioConvo);
                    ShowSuccess($"Operation cancelled. {processedCount} strings were added.");
                    return;
                }

                // Build reply/entry properties
                bool isReply = choice == MessageBoxResult.Yes;
                string structType = isReply ? "BioDialogReplyNode" : "BioDialogEntryNode";
                string listPropName = isReply ? "m_ReplyList" : "m_EntryList";
                PropertyCollection newprop = GlobalUnrealObjectInfo.getDefaultStructValue(pcc.Game, structType, true, pcc);
                newprop.AddOrReplaceProp(new EnumProperty("GUI_STYLE_NONE", "EConvGUIStyles", pcc.Game, "eGUIStyle"));
                if (isReply)
                {
                    newprop.GetProp<IntProperty>("nListenerIndex").Value = -1;
                    newprop.GetProp<EnumProperty>("ReplyType").Value = "REPLY_STANDARD";
                }
                else
                {
                    newprop.GetProp<IntProperty>("nSpeakerIndex").Value = -1;
                    newprop.GetProp<IntProperty>("nListenerIndex").Value = -2;
                    newprop.GetProp<BoolProperty>("bSkippable").Value = true;
                }
                newprop.GetProp<IntProperty>("nScriptIndex").Value = -1;
                newprop.GetProp<StringRefProperty>("srText").Value = stringref.StringID;
                newprop.GetProp<BoolProperty>("bFireConditional").Value = true;
                newprop.GetProp<IntProperty>("nConditionalFunc").Value = -1;
                newprop.GetProp<IntProperty>("nConditionalParam").Value = -1;
                newprop.GetProp<IntProperty>("nStateTransition").Value = -1;
                newprop.GetProp<IntProperty>("nStateTransitionParam").Value = -1;
                newprop.GetProp<IntProperty>("nCameraIntimacy").Value = 1;
                var props = conversation.BioConvo.GetProp<ArrayProperty<StructProperty>>(listPropName) ??
                            new ArrayProperty<StructProperty>(listPropName);
                props.Add(new StructProperty(structType, newprop));
                conversation.BioConvo.AddOrReplaceProp(props);
                processedCount++;
            }
            conversation.Export.WriteProperties(conversation.BioConvo);
            ShowSuccess($"Added {processedCount} strings to {conversation.ConvName}");
        }

        /// <summary>
        /// Populates a conversation object with replies/entries based on a TLK export in the specified package editor
        /// window.
        /// </summary>
        /// <remarks>This method is intended for use with LE1 conversation exports
        /// only. The selected export must be of the BioConversation class, and a valid BioTlkFile export must be
        /// selected as a source. If these conditions are not met, the method will display an error and return without making
        /// changes.</remarks>
        /// <param name="pew">The package editor window containing the package and selected export to use for the conversation experiment.
        /// Cannot be null.</param>
        public static void CreateConversationExperiment(PackageEditorWindow pew)
        {
            if (pew.Pcc == null || pew.SelectedItem?.Entry == null)
            {
                return;
            }
            if (pew.Pcc.Game != MEGame.LE1)
            {
                ShowError("This experiment is only for LE1 conversations currently.");
                return;
            }
            var selectedEntry = pew.SelectedItem.Entry;
            if (selectedEntry.ClassName != "BioConversation")
            {
                ShowError("Selected entry is not a BioConversation");
                return;
            }

            PackageCache cache = new PackageCache();
            var convoExport = ResolveEntryToExport(selectedEntry, cache);

            ExportEntry TLKExport = EntrySelector.GetEntry<ExportEntry>(pew, pew.Pcc, "Select BioTlkFile export", 
                exp => exp.ClassName == "BioTlkFile");

            if (TLKExport == null)
            {
                // User cancelled or no valid BioTlkFile found
                return;
            }
         
            var talkfile = new ME1TalkFile(pew.Pcc, TLKExport.UIndex);
            CreateConversation(talkfile, pew.Pcc, convoExport);
        }

        // HELPER FUNCTIONS
        #region Helper functions
        /// <summary>
        /// Indicates a class that is related to the audio elements of a BioConversation.
        /// </summary>
        private enum AudioClass
        {
            WwiseStream, WwiseEvent, SoundCue, SoundNodeWave
        }
        #endregion
    }
}
