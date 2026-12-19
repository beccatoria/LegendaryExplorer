using System;
using System.Collections.Generic;
using System.Linq;
using LegendaryExplorer.Tools.AssetDatabase;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore.Unreal.BinaryConverters;

namespace LegendaryExplorer.Tools.FaceFXEditor;

/// <summary>Labels and suggestions for a preview. Bone-name overlap is information, never a minimum bone-count requirement.</summary>
internal static class FaceFXPreviewAssets
{
    internal static string StandardProfileLabel(string name)
    {
        const string prefix = "SFX_", suffix = "_FaceFX";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;
        return SpeciesLabel(name[prefix.Length..^suffix.Length]);
    }

    private static string SpeciesLabel(string code) => code.ToUpperInvariant() switch
    {
        "HUMANFEMALE" or "HMF" => "Human female",
        "HUMANMALE" or "HMM" => "Human male",
        "ASARI" or "ASA" => "Asari",
        "TURIAN" or "TUR" => "Turian",
        "SALARIAN" or "SAL" => "Salarian",
        "KROGAN" or "KRO" => "Krogan",
        "DRELL" or "DRL" => "Drell",
        "QUARIAN" or "QRN" => "Quarian",
        "BATARIAN" or "BAT" => "Batarian",
        "ELCOR" => "Elcor",
        "VOLUS" => "Volus",
        "YAHG" => "Yahg",
        "LEGION" or "GTH" => "Legion / Geth",
        "EDI" => "EDI",
        _ => code.Replace('_', ' ')
    };

    internal static void LabelProfiles(IEnumerable<AssetChoice> choices)
    {
        foreach (var choice in choices)
        {
            if (StandardProfileLabel(choice.Name) is { } standard) choice.DisplayName = standard;
            else if (choice.Name.StartsWith("FXA_", StringComparison.OrdinalIgnoreCase))
            {
                string[] parts = choice.Name[4..].Split('_', 2);
                choice.DisplayName = parts.Length == 2 ? $"{SpeciesLabel(parts[0])} — {parts[1].Replace('_', ' ')}" : parts[0];
            }
        }
    }

    /// <summary>One available copy of each standard profile; every scene-specific variant remains in All assets.</summary>
    internal static IReadOnlyList<AssetChoice> Profiles(IEnumerable<AssetChoice> choices) => choices
        .Where(c => StandardProfileLabel(c.Name) is not null)
        .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.OrderBy(c => c.IsMod)
            .ThenBy(c => !c.InstancedFullPath.StartsWith("SFXGame.", StringComparison.OrdinalIgnoreCase))
            .ThenBy(c => c.Origin).ThenBy(c => c.InstancedFullPath, StringComparer.OrdinalIgnoreCase).First())
        .OrderBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();

    internal static bool LooksLikeHead(AssetChoice choice) => choice.Name.Contains("HED", StringComparison.OrdinalIgnoreCase)
        || choice.Name.Contains("head", StringComparison.OrdinalIgnoreCase);

    internal static IEnumerable<AssetChoice> HeadsFirst(IEnumerable<AssetChoice> choices) => choices
        .OrderByDescending(LooksLikeHead).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(c => c.InstancedFullPath, StringComparer.OrdinalIgnoreCase);

    internal static string MeshCompatibility(FaceFXAsset profile, SkeletalMesh mesh)
    {
        if (profile?.RefBones is null || mesh?.RefSkeleton is null) return null;
        var names = profile.RefBones.Where(b => (uint)b.RefBone.BoneName < profile.Names.Count)
            .Select(b => profile.Names[b.RefBone.BoneName]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int matching = mesh.RefSkeleton.Count(b => names.Contains(b.Name.Instanced));
        return matching == 0 ? "No mesh bones match this profile by name. Try a different head or profile."
            : $"{matching} of {mesh.RefSkeleton.Length} mesh bones match this profile by name. Extra profile bones are allowed.";
    }
}
