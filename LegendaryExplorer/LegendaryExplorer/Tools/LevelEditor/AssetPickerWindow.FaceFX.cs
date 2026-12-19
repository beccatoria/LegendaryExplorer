using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using LegendaryExplorer.Misc;
using LegendaryExplorer.Tools.AssetDatabase;
using LegendaryExplorer.Tools.FaceFXEditor;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.Win32;

namespace LegendaryExplorer.Tools.LevelEditor;

public partial class AssetPickerWindow
{
    private List<AssetChoice> browsedChoices = [];
    private bool standardProfiles = true;
    private bool browsingPackage;

    public bool IsFaceFXProfilePick => request.FaceFXPreview && request.Kind == AssetKind.FaceFXAsset;
    public bool CanBrowsePackage => request.FaceFXPreview && request.OnlyRead;
    public bool CanStartPackageBrowse => CanBrowsePackage && !browsingPackage;
    public bool ShowStandardProfiles
    {
        get => standardProfiles;
        set
        {
            if (!SetProperty(ref standardProfiles, value)) return;
            OnPropertyChanged(nameof(ShowAllFaceFXAssets));
            ApplySearch();
        }
    }
    public bool ShowAllFaceFXAssets { get => !ShowStandardProfiles; set => ShowStandardProfiles = !value; }

    private string previewPickerHint;
    public string PreviewPickerHint { get => previewPickerHint; private set => SetProperty(ref previewPickerHint, value); }
    private string browsedPackageStatus;
    public string BrowsedPackageStatus { get => browsedPackageStatus; private set => SetProperty(ref browsedPackageStatus, value); }

    private static string ChoiceLocation(AssetChoice choice) =>
        $"{(choice.Entry is { } entry ? entry.FileRef.FilePath : choice.Copy.File.FilePath)}|{choice.InstancedFullPath}";

    private IEnumerable<AssetChoice> PreviewChoices()
    {
        if (!request.FaceFXPreview) return choices;
        var all = browsedChoices.Concat(choices).DistinctBy(ChoiceLocation, StringComparer.OrdinalIgnoreCase).ToList();
        if (IsFaceFXProfilePick)
        {
            FaceFXPreviewAssets.LabelProfiles(all);
            var profiles = FaceFXPreviewAssets.Profiles(all);
            PreviewPickerHint = standardProfiles && profiles.Count > 0
                ? $"{profiles.Count} standard profiles. One available copy per profile; choose All assets for scene-specific versions."
                : "Choose a profile for the character's species and sex. All package-specific versions remain available here.";
            return standardProfiles && profiles.Count > 0 ? profiles : all;
        }
        PreviewPickerHint = "Head meshes are listed first. Other skeletal meshes remain available; bone count does not exclude any mesh.";
        var browsed = browsedChoices.Select(ChoiceLocation).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return FaceFXPreviewAssets.HeadsFirst(all).OrderBy(c => !browsed.Contains(ChoiceLocation(c)));
    }

    private async void BrowsePackage_Click(object sender, RoutedEventArgs e)
    {
        if (!CanStartPackageBrowse) return;
        var dialog = new OpenFileDialog
        {
            Title = $"Choose a {request.Destination.Game} package containing {Noun(2)}",
            Filter = GameFileFilters.OpenFileFilter,
            CheckFileExists = true,
            CustomPlaces = AppDirectories.GameCustomPlaces
        };
        if (dialog.ShowDialog(this) == true) await LoadPreviewPackage(dialog.FileName);
    }

    internal async Task LoadPreviewPackage(string filePath)
    {
        if (!CanStartPackageBrowse) return;
        browsingPackage = true;
        OnPropertyChanged(nameof(CanStartPackageBrowse));
        BrowsedPackageStatus = $"Opening {Path.GetFileName(filePath)}…";
        try
        {
            var loaded = await preview.ReadPackages(cache => AssetPicking.InPreviewPackage(request, filePath, cache));
            if (closed) return;
            browsedChoices = loaded;
            BrowsedPackageStatus = $"{loaded.Count:N0} {Noun(loaded.Count)} in {Path.GetFileName(filePath)}. The package is only read for this preview.";
            // An explicit package may contain only scene-specific profiles or unusually named meshes.
            standardProfiles = false;
            OnPropertyChanged(nameof(ShowStandardProfiles));
            OnPropertyChanged(nameof(ShowAllFaceFXAssets));
            Query = "";
            ApplySearch();
            Selected = loaded.FirstOrDefault(c => request.Kind != AssetKind.SkeletalMesh || FaceFXPreviewAssets.LooksLikeHead(c)) ?? loaded.FirstOrDefault();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!closed) BrowsedPackageStatus = $"The package couldn't be used: {error.Message}";
        }
        finally
        {
            browsingPackage = false;
            OnPropertyChanged(nameof(CanStartPackageBrowse));
        }
    }

    private string FaceFXDetails(ExportEntry export)
    {
        if (!request.FaceFXPreview || export is null) return null;
        if (request.Kind == AssetKind.SkeletalMesh)
            return FaceFXPreviewAssets.MeshCompatibility(request.PreviewFaceFXAsset, export.GetBinaryData<SkeletalMesh>());
        return request.Kind == AssetKind.FaceFXAsset
            ? $"{export.GetBinaryData<FaceFXAsset>().RefBones?.Count ?? 0} reference bones. Choose a head mesh, then play or scrub an animation line."
            : null;
    }
}
