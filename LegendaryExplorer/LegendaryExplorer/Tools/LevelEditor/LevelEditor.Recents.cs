using LegendaryExplorer.Tools.AssetDatabase;
using LegendaryExplorer.Lightmaps.Lightmass;
using LegendaryExplorer.Misc;
using LegendaryExplorer.SharedUI;
using LegendaryExplorer.SharedUI.Bases;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore.GameFilesystem;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.Misc;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using LegendaryExplorerCore.Unreal.ObjectInfo;
using Microsoft.Win32;
using LegendaryExplorer.Tools.PackageEditor;
using LegendaryExplorer.UserControls.ExportLoaderControls;
using Newtonsoft.Json;
using System;
using System.Numerics;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace LegendaryExplorer.Tools.LevelEditor;

/// <summary>
/// Interaction logic for LevelEditor.xaml
/// </summary>
public class RecentFileSet
{
    public MEGame Game { get; set; }
    public List<string> FilePaths { get; set; } = [];
    public List<string> ReadOnlyFilePaths { get; set; } = [];
    public RecentViewState ViewState { get; set; }

    [JsonIgnore]
    public string DisplayName => FilePaths.Count switch
    {
        0 => "(empty)",
        1 => Path.GetFileName(FilePaths[0]),
        _ => $"{Path.GetFileName(FilePaths[0])} (+{FilePaths.Count - 1} more)"
    };

    /// <summary>Where the camera was when the set was last closed. Null for a set never closed since this was recorded</summary>
    public RecentCameraView Camera { get; set; }

    /// <summary>Where the first file is: Basegame, the DLC folder it's in, or its directory if it's outside the game</summary>
    [JsonIgnore]
    public string LocationText => FilePaths.Count == 0 ? "" : DescribeLocation(Game, FilePaths[0]);

    [JsonIgnore]
    public string TooltipText => string.Join("\n", FilePaths);

    private static string DescribeLocation(MEGame game, string filePath)
    {
        string directory = Path.GetDirectoryName(filePath);
        if (game.IsLEGame())
        {
            if (IsUnder(directory, MEDirectories.GetCookedPath(game))) return "Basegame";
            string dlcPath = MEDirectories.GetDLCPath(game);
            if (IsUnder(directory, dlcPath))
                return Path.GetRelativePath(dlcPath, directory).Split(Path.DirectorySeparatorChar)[0];
        }
        return directory;
    }

    private static bool IsUnder(string directory, string root)
    {
        if (string.IsNullOrEmpty(root)) return false;
        string relative = Path.GetRelativePath(root, directory);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative);
    }
}

/// <summary>The perspective camera's eye and rotation (radians), as <see cref="Scene3D.SceneCamera"/> has them</summary>
public class RecentCameraView
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Pitch { get; set; }
    public float Yaw { get; set; }
}

public class RecentViewState
{
    public float CameraX { get; set; }
    public float CameraY { get; set; }
    public float CameraZ { get; set; }
    public float CameraYaw { get; set; }
    public float CameraPitch { get; set; }
    public float CameraOrthoWidth { get; set; }
    public float CameraFocusDepth { get; set; }
    public CameraViewSnapshot? PerspectiveCamera { get; set; }
    public bool IsOrthographicView { get; set; }
    public bool UseGameShaders { get; set; } = true;
    public ViewportLightingMode LightingMode { get; set; } = ViewportLightingMode.Level;
    public bool UseDynamicLighting { get; set; } = true;
    public bool UseLightMaps { get; set; } = true;
    public bool UseLocalCoordsForWidget { get; set; } = true;

    public ObjectRenderMode ObjectRenderMode { get; set; } = ObjectRenderMode.Full;
    public bool UseVisibleSetOnly { get; set; }
    public bool HasUserEditedVisibleSets { get; set; }
    public int VisibleSetDistance { get; set; } = 5000;
    public List<string> VisibleActorKeys { get; set; } = [];
    public List<string> HiddenActorClasses { get; set; }
    public List<string> VisibleActorClasses { get; set; }
    public Dictionary<string, bool> ActorVisibilityOverrides { get; set; }
    public bool DefaultClassVisibility { get; set; } = true;

    public bool ShowLights { get; set; } = true;
    public int LightRenderDistance { get; set; } = 1000;
    public bool ShowVolumes { get; set; }
    public bool ShowVolumetrics { get; set; }
    public bool OutlineSelectedVolumetrics { get; set; } = true;
    public bool TintVolumetricPreview { get; set; }
    public bool ShowEmitters { get; set; }
    public bool ShowLocationActors { get; set; }
    public bool ShowSoundPositions { get; set; }
    public bool ShowCinematicActors { get; set; }
    public bool ShowDecalActors { get; set; }
    public bool ShowStageNodes { get; set; } = true;
    public bool ShowStageCameras { get; set; } = true;
    public bool ShowCollision { get; set; }
    public bool TurboCameraMovementEnabled { get; set; }
    public int TurboCameraMovementMultiplier { get; set; } = 10;

    public void CaptureCamera(SceneCamera camera)
    {
        CameraX = camera.Position.X;
        CameraY = camera.Position.Y;
        CameraZ = camera.Position.Z;
        CameraYaw = camera.Yaw;
        CameraPitch = camera.Pitch;
        CameraFocusDepth = camera.FocusDepth;
        CameraOrthoWidth = camera.OrthoWidth;
        IsOrthographicView = camera.IsOrthographic;
        PerspectiveCamera = camera.IsOrthographic ? camera.SavedPerspectiveView : null;
    }

    public void RestoreCamera(SceneCamera camera)
    {
        var view = new CameraViewSnapshot(new Vector3(CameraX, CameraY, CameraZ), CameraPitch, CameraYaw, CameraFocusDepth);
        camera.IsOrthographic = IsOrthographicView;
        camera.ApplyView(view);
        if (IsOrthographicView)
        {
            camera.OrthoWidth = float.IsFinite(CameraOrthoWidth) && CameraOrthoWidth > 0 ? CameraOrthoWidth : 5000f;
            camera.SetSavedPerspectiveView(PerspectiveCamera ?? view);
        }
    }
}

public partial class LevelEditor
{
    private readonly bool _persistRecentSets;
    private const int MaxRecentSets = 20;

    public ObservableCollectionExtended<RecentFileSet> RecentSets { get; } = [];

    /// <summary>The camera of the recent set being opened, which its first file starts at instead of the level's own view</summary>
    private RecentCameraView pendingRecentCamera;

    private static string RecentSetsFile => Path.Combine(
        Directory.CreateDirectory(Path.Combine(AppDirectories.AppDataFolder, "LevelEditor")).FullName,
        "RECENTSETS");

    private void LoadRecentSets()
    {
        if (!File.Exists(RecentSetsFile)) return;
        try
        {
            var json = File.ReadAllText(RecentSetsFile);
            var sets = JsonConvert.DeserializeObject<List<RecentFileSet>>(json);
            if (sets is null) return;
            foreach (var set in sets)
            {
                if (set is null) continue;
                set.FilePaths ??= [];
                set.ReadOnlyFilePaths ??= [];
                if (set.ViewState is not null) set.ViewState.VisibleActorKeys ??= [];
                set.FilePaths.RemoveAll(p => !File.Exists(p));
                if (set.FilePaths.Count > 0)
                    RecentSets.Add(set);
            }
        }
        catch { /* corrupt file, ignore */ }
        RefreshRecentsMenu();
    }

    private void SaveRecentSets()
    {
        if (!_persistRecentSets) return;
        var json = JsonConvert.SerializeObject(RecentSets.ToList(), Formatting.Indented);
        File.WriteAllText(RecentSetsFile, json);
        RefreshRecentsMenu();
    }

    private void RecordCurrentFilesAsRecent()
    {
        if (OpenFiles.Count == 0) return;
        var currentPaths = OpenFiles.Select(f => f.FilePath).ToList();

        //(the set keeps its camera until it's closed again)
        RecentCameraView camera = FindRecentSet(currentPaths[0])?.Camera;
        RecentSets.RemoveAll(set => set.FilePaths.Count > 0 && IsSameFile(set.FilePaths[0], currentPaths[0]));

        RecentSets.Insert(0, new RecentFileSet
        {
            ViewState = CaptureCurrentViewState(),
            Game = Game,
            FilePaths = currentPaths,
            ReadOnlyFilePaths = OpenFiles.Where(f => f.IsReadOnly).Select(f => f.FilePath).ToList(),
            Camera = camera
        });

        while (RecentSets.Count > MaxRecentSets)
            RecentSets.RemoveAt(RecentSets.Count - 1);

        SaveRecentSets();
    }

    private RecentFileSet FindRecentSet(string firstFilePath) =>
        RecentSets.FirstOrDefault(set => set.FilePaths.Count > 0 && IsSameFile(set.FilePaths[0], firstFilePath));

    private static bool IsSameFile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private RecentCameraView CaptureRecentCamera()
    {
        (Vector3 position, float pitch, float yaw) = RenderContext.Camera.PerspectiveView;
        return new RecentCameraView { X = position.X, Y = position.Y, Z = position.Z, Pitch = pitch, Yaw = yaw };
    }
    private async void OpenRecentFileSet(RecentFileSet set)
    {
        if (!ConfirmCloseFiles("Open the new files anyway?")) return;
        var paths = set.FilePaths.Where(File.Exists).ToArray();
        var savedView = set.ViewState;
        var savedCamera = set.Camera;
        var savedReadOnly = new HashSet<string>(set.ReadOnlyFilePaths, StringComparer.OrdinalIgnoreCase);
        await RunSceneOperationAsync(true, "Loading recent levels", async token =>
        {
            bool reopeningCurrentSet = paths.Length > 0 && OpenFiles.Count > 0 && IsSameFile(OpenFiles[0].FilePath, paths[0]);
            CloseAllFiles();
            if (reopeningCurrentSet && FindRecentSet(paths[0]) is { } current)
            {
                savedView = current.ViewState;
                savedCamera = current.Camera;
                savedReadOnly = new HashSet<string>(current.ReadOnlyFilePaths, StringComparer.OrdinalIgnoreCase);
            }
            pendingRecentCamera = savedCamera;
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    string path = paths[i];
                    await AddLevelFile(path, token, i + 1, paths.Length).ConfigureAwait(true);
                    var openFile = OpenFiles.LastOrDefault(f => IsSameFile(f.FilePath, path));
                    if (openFile is not null && savedReadOnly.Contains(path)) openFile.IsReadOnly = true;
                }
                token.ThrowIfCancellationRequested();
                ApplyViewState(savedView);
                RecordCurrentFilesAsRecent();
            }
            finally { pendingRecentCamera = null; }
        });
    }
    private void PersistCurrentRecentViewState()
    {
        if (IsBakePreview || OpenFiles.Count == 0)
        {
            return;
        }

        var currentPaths = OpenFiles.Select(f => f.FilePath).ToList();
        var existing = RecentSets.FirstOrDefault(set => set.FilePaths.Count > 0 && string.Equals(set.FilePaths[0], currentPaths[0], StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            RecordCurrentFilesAsRecent();
            existing = FindRecentSet(currentPaths[0]);
        }

        existing.Game = Game;
        existing.FilePaths = currentPaths;
        existing.ReadOnlyFilePaths = OpenFiles.Where(f => f.IsReadOnly).Select(f => f.FilePath).ToList();
        existing.ViewState = CaptureCurrentViewState();
        existing.Camera = CaptureRecentCamera();
        SaveRecentSets();
    }

    private RecentViewState CaptureCurrentViewState()
    {
        var state = new RecentViewState
        {
            UseGameShaders = RenderContext.UseGameShaders,
            LightingMode = LightingMode,
            UseDynamicLighting = UseDynamicLighting,
            UseLightMaps = UseLightMaps,
            UseLocalCoordsForWidget = UseLocalCoordsForWidget,
            ObjectRenderMode = ObjectRenderMode,
            UseVisibleSetOnly = UseVisibleSetOnly,
            HasUserEditedVisibleSets = _hasUserEditedVisibleSets,
            VisibleSetDistance = VisibleSetDistance,
            VisibleActorKeys = _visibleActorSet.ToList(),
            HiddenActorClasses = _explicitlyHiddenVisibleSetClasses.ToList(),
            VisibleActorClasses = RenderContext.Visibility.VisibleActorClasses.ToList(),
            ActorVisibilityOverrides = new Dictionary<string, bool>(RenderContext.Visibility.ActorVisibilityOverrides),
            DefaultClassVisibility = RenderContext.Visibility.DefaultClassVisibility,
            ShowLights = ShowLights,
            LightRenderDistance = LightRenderDistance,
            ShowVolumes = ShowVolumes,
            ShowVolumetrics = ShowVolumetrics,
            OutlineSelectedVolumetrics = OutlineSelectedVolumetrics,
            TintVolumetricPreview = TintVolumetricPreview,
            ShowEmitters = ShowEmitters,
            ShowLocationActors = ShowLocationActors,
            ShowSoundPositions = ShowSoundPositions,
            ShowCinematicActors = ShowCinematicActors,
            ShowDecalActors = ShowDecalActors,
            ShowStageNodes = ShowStageNodes,
            ShowStageCameras = ShowStageCameras,
            ShowCollision = ShowCollision,
            TurboCameraMovementEnabled = TurboCameraMovementEnabled,
            TurboCameraMovementMultiplier = TurboCameraMovementMultiplier
        };
        state.CaptureCamera(RenderContext.Camera);
        return state;
    }

    private void ApplyViewState(RecentViewState viewState)
    {
        if (viewState is null)
        {
            return;
        }

        bool wasSuppressed = _suppressDisplayFilterVisibleSetSync;
        _suppressDisplayFilterVisibleSetSync = true;
        try
        {
            RenderContext.UseGameShaders = viewState.UseGameShaders;
            LightingMode = viewState.LightingMode;
            UseDynamicLighting = viewState.UseDynamicLighting;
            UseLightMaps = viewState.UseLightMaps;
            UseLocalCoordsForWidget = viewState.UseLocalCoordsForWidget;
            ShowLights = viewState.ShowLights;
            LightRenderDistance = viewState.LightRenderDistance;
            ShowVolumes = viewState.ShowVolumes;
            ShowVolumetrics = viewState.ShowVolumetrics;
            OutlineSelectedVolumetrics = viewState.OutlineSelectedVolumetrics;
            TintVolumetricPreview = viewState.TintVolumetricPreview;
            ShowEmitters = viewState.ShowEmitters;
            ShowLocationActors = viewState.ShowLocationActors;
            ShowSoundPositions = viewState.ShowSoundPositions;
            ShowCinematicActors = viewState.ShowCinematicActors;
            ShowDecalActors = viewState.ShowDecalActors;
            ShowStageNodes = viewState.ShowStageNodes;
            ShowStageCameras = viewState.ShowStageCameras;
            ShowCollision = viewState.ShowCollision;
            TurboCameraMovementEnabled = viewState.TurboCameraMovementEnabled;
            TurboCameraMovementMultiplier = viewState.TurboCameraMovementMultiplier <= 0 ? 10 : viewState.TurboCameraMovementMultiplier;

            VisibleSetDistance = viewState.VisibleSetDistance;
            var visibility = RenderContext.Visibility;
            visibility.Reset();
            if (viewState.HiddenActorClasses is { Count: > 0 })
            {
                _explicitlyHiddenVisibleSetClasses.UnionWith(viewState.HiddenActorClasses);
            }
            if (viewState.ActorVisibilityOverrides is not null)
            {
                visibility.DefaultClassVisibility = viewState.DefaultClassVisibility;
                visibility.VisibleActorClasses.UnionWith(viewState.VisibleActorClasses ?? []);
                foreach (var pair in viewState.ActorVisibilityOverrides)
                    visibility.ActorVisibilityOverrides[pair.Key] = pair.Value;
            }
            else if (viewState.HasUserEditedVisibleSets)
            {
                // Old saves stored only flattened membership. Preserve that selection until the
                // user deliberately changes a class (Add All also clears these legacy overrides).
                visibility.DefaultClassVisibility = false;
                var savedKeys = new HashSet<string>(viewState.VisibleActorKeys ?? [], StringComparer.OrdinalIgnoreCase);
                foreach (var actor in Actors.Where(actor => savedKeys.Contains(GetActorVisibilityKey(actor))))
                {
                    string group = GetVisibleSetGroup(actor);
                    if (!_explicitlyHiddenVisibleSetClasses.Contains(group)) visibility.SetClassVisibility(group, true);
                }
                foreach (var actor in Actors)
                {
                    string key = GetActorVisibilityKey(actor);
                    bool visible = savedKeys.Contains(key);
                    if (visible != visibility.IsClassVisible(GetVisibleSetGroup(actor))) visibility.SetActorVisibility(key, visible);
                }
            }
            RegisterVisibleSetActors(Actors);
            _hasUserEditedVisibleSets = viewState.HasUserEditedVisibleSets;

            ObjectRenderMode = viewState.ObjectRenderMode;
            UseVisibleSetOnly = viewState.UseVisibleSetOnly;

            IsOrthographicView = viewState.IsOrthographicView;
            viewState.RestoreCamera(RenderContext.Camera);
            RenderContext.ResetCameraMomentum();
            if (RenderContext.Camera.IsOrthographic) UpdateOrthoDepthRange();
            OnPropertyChanged(nameof(TopDownClipHeight));
        }
        finally
        {
            _suppressDisplayFilterVisibleSetSync = wasSuppressed;
        }
    }

    private void RefreshRecentsMenu()
    {
        Recents_MenuItem.Items.Clear();
        Recents_MenuItem.IsEnabled = RecentSets.Count > 0;
        foreach (var set in RecentSets)
        {
            var mi = new MenuItem
            {
                Header = $"{set.DisplayName}  ({set.LocationText})".Replace("_", "__"),
                ToolTip = set.TooltipText,
                Tag = set
            };
            mi.Click += (_, _) => OpenRecentFileSet((RecentFileSet)mi.Tag);
            Recents_MenuItem.Items.Add(mi);
        }
    }
}
