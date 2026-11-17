using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using LegendaryExplorer.Dialogs;
using LegendaryExplorer.Misc;
using LegendaryExplorer.SharedUI;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.SharpDX;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;

namespace LegendaryExplorer.Tools.LevelEditor;
public enum ObjectRenderMode
{
    Full,
    Wireframe,
    Hidden,
    VisibleSetOnly
}

public sealed class ActorTransformGroup
{
    public string Name { get; }
    public ActorProxy LeadActor { get; }
    public IReadOnlyList<ActorProxy> Members { get; }

    public ActorTransformGroup(string name, ActorProxy leadActor, IReadOnlyList<ActorProxy> members)
    {
        Name = name;
        LeadActor = leadActor;
        Members = members;
    }
}


public partial class LevelEditor
{
    private static readonly Regex CoordinatePasteRegex = new(@"([XYZ])\s*=\s*(-?\d+(?:[\.,]\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static Vector3? copiedCoordinates;
    private static Rotator? copiedRotation;
    private bool _suppressSelectionFocus;
    private int _selectionFocusSuppressionDepth;
    private bool _isApplyingGroupMove;
    private bool _isApplyingNudge;
    private bool _isUpdatingGroupSelection;
    private int _groupableSelectionCount;
    private ActorTransformGroup _activeTransformGroup;
    private BioStageOverlayMarker _selectedBioStageMarker;
    private bool _isBioStageMarkersExpanded;

    public ActorTransformGroup ActiveTransformGroup
    {
        get => _activeTransformGroup;
        private set
        {
            if (SetProperty(ref _activeTransformGroup, value))
            {
                OnPropertyChanged(nameof(HasActiveTransformGroup));
                OnPropertyChanged(nameof(ActiveTransformGroupSummary));
                OnPropertyChanged(nameof(CanReselectGroup));
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool HasActiveTransformGroup => ActiveTransformGroup is not null;
    public bool CanReselectGroup => PackageIsLoaded() && HasActiveTransformGroup;
    public bool CanGroupSelectedActors => PackageIsLoaded() && _groupableSelectionCount >= 2;

    public string ActiveTransformGroupSummary
    {
        get
        {
            if (ActiveTransformGroup is null)
            {
                return "No active group";
            }

            string header = $"{ActiveTransformGroup.Name}: {ActiveTransformGroup.Members.Count} actors (Lead: [{ActiveTransformGroup.LeadActor.ActorUIndex}] {ActiveTransformGroup.LeadActor.ActorName})";
            string members = string.Join("\n", ActiveTransformGroup.Members
                .Where(actor => actor is not null)
                .Where(actor => !ReferenceEquals(actor, ActiveTransformGroup.LeadActor))
                .Select(actor => $"  [{actor.ActorUIndex}] {actor.ActorName}"));

            return string.IsNullOrEmpty(members) ? header : $"{header}\n{members}";
        }
    }


    public bool IsBioStageActorSelected => selectedActor is BioStageActorProxy;
    public IReadOnlyList<BioStageOverlayMarker> BioStageMarkers => (selectedActor as BioStageActorProxy)?.StageMarkers ?? Array.Empty<BioStageOverlayMarker>();
    public bool HasBioStageMarkers => BioStageMarkers.Count > 0;

    public BioStageOverlayMarker SelectedBioStageMarker
    {
        get => _selectedBioStageMarker;
        set
        {
            if (value is not null && !ReferenceEquals(selectedActor, value.Owner))
            {
                SelectActor(value.Owner, false);
            }

            if (SetProperty(ref _selectedBioStageMarker, value))
            {
                RenderContext.SelectedBioStageMarker = value;
                OnPropertyChanged(nameof(HasSelectedBioStageMarker));
                if (value is not null)
                {
                    IsBioStageMarkersExpanded = true;
                }
            }
        }
    }

    public bool HasSelectedBioStageMarker => SelectedBioStageMarker is not null;

    public bool IsBioStageMarkersExpanded
    {
        get => _isBioStageMarkersExpanded;
        set => SetProperty(ref _isBioStageMarkersExpanded, value);
    }

    private void RunWithoutSelectionFocus(Action action)
    {
        _selectionFocusSuppressionDepth++;
        try
        {
            action();
        }
        finally
        {
            _selectionFocusSuppressionDepth--;
        }
    }


    private bool _showLights = true;
    public bool ShowLights
    {
        get => _showLights;
        set => SetProperty(ref _showLights, value);
    }

    private bool _showStageNodes = true;
    public bool ShowStageNodes
    {
        get => _showStageNodes;
        set => SetProperty(ref _showStageNodes, value);
    }

    private bool _showStageCameras = true;
    public bool ShowStageCameras
    {
        get => _showStageCameras;
        set => SetProperty(ref _showStageCameras, value);
    }

    private int _lightRenderDistance = 1000000;
    public int LightRenderDistance
    {
        get => _lightRenderDistance;
        set => SetProperty(ref _lightRenderDistance, Math.Max(0, value));
    }

    private bool _showVolumes = true;
    public bool ShowVolumes
    {
        get => _showVolumes;
        set
        {
            if (SetProperty(ref _showVolumes, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsVolume);
            }
        }
    }

    private bool _showVolumetrics = true;
    public bool ShowVolumetrics
    {
        get => _showVolumetrics;
        set
        {
            if (SetProperty(ref _showVolumetrics, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsVolumetricMesh);
            }
        }
    }

    private bool _tintVolumetricPreview;
    public bool TintVolumetricPreview
    {
        get => _tintVolumetricPreview;
        set => SetProperty(ref _tintVolumetricPreview, value);
    }

    private bool _outlineSelectedVolumetrics = true;
    public bool OutlineSelectedVolumetrics
    {
        get => _outlineSelectedVolumetrics;
        set => SetProperty(ref _outlineSelectedVolumetrics, value);
    }

    private bool _showEmitters = true;
    public bool ShowEmitters
    {
        get => _showEmitters;
        set
        {
            if (SetProperty(ref _showEmitters, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsEmitter);
            }
        }
    }

    private bool _showLocationActors = true;
    public bool ShowLocationActors
    {
        get => _showLocationActors;
        set
        {
            if (SetProperty(ref _showLocationActors, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsLocationActor);
            }
        }
    }

    private bool _showSoundPositions = true;
    public bool ShowSoundPositions
    {
        get => _showSoundPositions;
        set
        {
            if (SetProperty(ref _showSoundPositions, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsAmbientSound);
            }
        }
    }

    private bool _showCinematicActors = true;
    public bool ShowCinematicActors
    {
        get => _showCinematicActors;
        set
        {
            if (SetProperty(ref _showCinematicActors, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsCinematicActor);
            }
        }
    }

    private bool _showDecalActors = true;
    public bool ShowDecalActors
    {
        get => _showDecalActors;
        set
        {
            if (SetProperty(ref _showDecalActors, value))
            {
                SyncCategoryWithVisibleSetWhenActive(value, actor => actor.IsDecalActor);
            }
        }
    }

    private bool _showCameraCoordinates;
    public bool ShowCameraCoordinates
    {
        get => _showCameraCoordinates;
        set
        {
            if (SetProperty(ref _showCameraCoordinates, value))
            {
                RenderContext.ShowDebugStatsOverlay = value;
                if (value)
                {
                    UpdateCameraCoordinatesText();
                }
            }
            OnPropertyChanged(nameof(CameraCoordinatesDisplayText));
        }
    }

    private bool _turboCameraMovementEnabled;
    public bool TurboCameraMovementEnabled
    {
        get => _turboCameraMovementEnabled;
        set
        {
            if (SetProperty(ref _turboCameraMovementEnabled, value))
            {
                RenderContext.TurboCameraMovementEnabled = value;
            }
        }
    }

    private int _turboCameraMovementMultiplier = 10;
    public int TurboCameraMovementMultiplier
    {
        get => _turboCameraMovementMultiplier;
        set
        {
            int clampedValue = Math.Max(1, value);
            if (SetProperty(ref _turboCameraMovementMultiplier, clampedValue))
            {
                RenderContext.TurboCameraMovementMultiplier = clampedValue;
            }
        }
    }

    private string _cameraCoordinates = "Camera X=0.0 | Y=0.0 | Z=0.0";
    public string CameraCoordinates
    {
        get => _cameraCoordinates;
        set
        {
            if (SetProperty(ref _cameraCoordinates, value))
            {
                OnPropertyChanged(nameof(CameraCoordinatesDisplayText));
            }
        }
    }

    public string CameraCoordinatesDisplayText => ShowCameraCoordinates ? CameraCoordinates : string.Empty;

    private ObjectRenderMode _objectRenderMode = ObjectRenderMode.Full;
    public ObjectRenderMode ObjectRenderMode
    {
        get => _objectRenderMode;
        set
        {
            if (SetProperty(ref _objectRenderMode, value))
            {
                UseVisibleSetOnly = value is ObjectRenderMode.VisibleSetOnly;
                if (value is ObjectRenderMode.VisibleSetOnly && _visibleActorSet.Count is 0 && !_hasUserEditedVisibleSets)
                {
                    InitializeVisibleSetToAll();
                }
            }
        }
    }

    private HashSet<string> _visibleActorSet => RenderContext.Visibility.VisibleActorKeys;
    private HashSet<string> _explicitlyHiddenVisibleSetClasses => RenderContext.Visibility.HiddenActorClasses;
    private bool _hasUserEditedVisibleSets
    {
        get => RenderContext.Visibility.HasUserEditedVisibleSets;
        set => RenderContext.Visibility.HasUserEditedVisibleSets = value;
    }
    private bool _suppressDisplayFilterVisibleSetSync;

    private bool _useVisibleSetOnly;
    public bool UseVisibleSetOnly
    {
        get => _useVisibleSetOnly;
        set
        {
            if (!SetProperty(ref _useVisibleSetOnly, value))
            {
                return;
            }

            if (value && _visibleActorSet.Count is 0 && !_hasUserEditedVisibleSets)
            {
                InitializeVisibleSetToAll();
            }

            if (ObjectRenderMode is ObjectRenderMode.VisibleSetOnly && !value)
            {
                ObjectRenderMode = ObjectRenderMode.Full;
            }
        }
    }

    private int _visibleSetDistance = 5000;
    public int VisibleSetDistance
    {
        get => _visibleSetDistance;
        set => SetProperty(ref _visibleSetDistance, Math.Max(0, value));
    }


    public ICommand ToggleVisibleSetOnlyCommand { get; set; }
    public ICommand ToggleSelectedActorVisibilityCommand { get; set; }
    public ICommand AddSelectedToVisibleSetCommand { get; set; }
    public ICommand RemoveSelectedFromVisibleSetCommand { get; set; }
    public ICommand ShowOnlySelectedCommand { get; set; }
    public ICommand ClearVisibleSetCommand { get; set; }
    public ICommand ShowAllMeshesCommand { get; set; }
    public ICommand AddSelectedClassToVisibleSetCommand { get; set; }
    public ICommand RemoveSelectedClassFromVisibleSetCommand { get; set; }
    public ICommand ShowOnlySelectedClassCommand { get; set; }
    public ICommand AddNearbyToVisibleSetCommand { get; set; }
    public ICommand ShowOnlyNearbyCommand { get; set; }
    public ICommand OpenVisibleSetsManagerCommand { get; set; }
    public ICommand GroupSelectedActorsCommand { get; set; }
    public ICommand UngroupActorsCommand { get; set; }
    public ICommand ReselectGroupCommand { get; set; }
    public ICommand TransformNudgeCommand { get; set; }

    private void ExecuteTransformNudge(object parameter)
    {
        if (!CanMutateScene || SelectedActor is null || parameter is not string token)
        {
            return;
        }

        if (SelectedActor.IsReadOnly)
        {
            MessageBox.Show(this, "The selected actor is read-only and cannot be edited.", "Nudge Transform", MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (!TryParseTransformNudge(token, out TransformNudgeKind kind, out EWidgetAxis axis, out float direction))
        {
            return;
        }

        var actor = SelectedActor;
        var before = actor.SnapshotTransform();
        try
        {
            _isApplyingNudge = true;
            if (!TransformNudge.TryApply(actor, kind, axis, direction,
                    PosIncrement, RotIncrement, ScaleIncrement, UseLocalCoordsForWidget, out var after))
            {
                return;
            }
            if (TryApplyGroupedLeadTransformEdit(actor, before, after, $"Nudge {DescribeNudge(kind, axis, direction)}"))
            {
                return;
            }

            UndoHistory.Push(new TransformAction(actor, before, after, $"Nudge {DescribeNudge(kind, axis, direction)}"));
            _preEditSnapshot = after;
        }
        finally
        {
            _isApplyingNudge = false;
        }
    }

    private static string DescribeNudge(TransformNudgeKind kind, EWidgetAxis axis, float direction)
    {
        string sign = direction >= 0 ? "+" : "-";
        return kind switch
        {
            TransformNudgeKind.Translate => $"move {sign}{axis}",
            TransformNudgeKind.Rotate => $"rotate {sign}{axis}",
            TransformNudgeKind.Scale => $"scale {sign}{axis}",
            TransformNudgeKind.UniformScale => $"uniform scale {sign}",
            _ => "transform"
        };
    }

    private static bool TryParseTransformNudge(string token, out TransformNudgeKind kind, out EWidgetAxis axis, out float direction)
    {
        kind = TransformNudgeKind.Translate;
        axis = EWidgetAxis.None;
        direction = 0;
        if (string.IsNullOrWhiteSpace(token) || token.Length < 2)
        {
            return false;
        }

        char mode = char.ToUpperInvariant(token[0]);
        char sign = token.Contains('-') ? '-' : '+';
        direction = sign == '-' ? -1f : 1f;

        kind = mode switch
        {
            'T' => TransformNudgeKind.Translate,
            'R' => TransformNudgeKind.Rotate,
            'S' => TransformNudgeKind.Scale,
            'U' => TransformNudgeKind.UniformScale,
            _ => kind
        };
        if (mode is not ('T' or 'R' or 'S' or 'U'))
        {
            return false;
        }

        if (kind is TransformNudgeKind.UniformScale)
        {
            axis = EWidgetAxis.XYZ;
            return true;
        }

        char axisChar = token.LastOrDefault(char.IsLetter);
        axis = char.ToUpperInvariant(axisChar) switch
        {
            'X' => EWidgetAxis.X,
            'Y' => EWidgetAxis.Y,
            'Z' => EWidgetAxis.Z,
            _ => EWidgetAxis.None
        };
        return axis is not EWidgetAxis.None;
    }




    private List<ActorProxy> GetGroupableSelectedActors()
    {
        if (MeshExportsList is null)
        {
            return [];
        }

        return MeshExportsList.SelectedItems
            .OfType<ActorProxy>()
            .Where(actor => !actor.IsReadOnly)
            .Distinct()
            .ToList();
    }

    private void UpdateGroupableSelectionCount()
    {
        _groupableSelectionCount = GetGroupableSelectedActors().Count;
        OnPropertyChanged(nameof(CanGroupSelectedActors));
        SynchronizeViewportSelection();
    }

    private void SetOutlinerSelection(IEnumerable<ActorProxy> actors, ActorProxy primary, bool updateGroup = false)
    {
        bool wasUpdating = _isUpdatingGroupSelection;
        _isUpdatingGroupSelection = true;
        try
        {
            if (MeshExportsList is not null)
            {
                MeshExportsList.SelectedItems.Clear();
                foreach (var actor in actors.Where(actor => Actors.Contains(actor) && ActorsView.Contains(actor)).Distinct())
                    MeshExportsList.SelectedItems.Add(actor);
            }
            SelectActor(primary, false);
        }
        finally { _isUpdatingGroupSelection = wasUpdating; }
        UpdateGroupableSelectionCount();
        if (updateGroup && !wasUpdating) UpdateActiveGroupFromSelection();
    }

    void IActorEditorContext.OnStageMarkersRefreshed(BioStageActorProxy stage)
    {
        if (!ReferenceEquals(stage, selectedActor)) return;
        if (SelectedBioStageMarker is not null && !stage.StageMarkers.Contains(SelectedBioStageMarker))
            SelectedBioStageMarker = null;
        OnPropertyChanged(nameof(BioStageMarkers));
        OnPropertyChanged(nameof(HasBioStageMarkers));
    }
    private void SynchronizeViewportSelection()
    {
        IEnumerable<string> selectedKeys = MeshExportsList?.SelectedItems.OfType<ActorProxy>().Select(GetActorVisibilityKey)
            ?? Enumerable.Empty<string>();
        RenderContext.Selection.SetSelection(selectedKeys, selectedActor is null ? null : GetActorVisibilityKey(selectedActor));
    }

    private void InvalidateSelectionCommands()
    {
        if (Dispatcher.CheckAccess())
        {
            CommandManager.InvalidateRequerySuggested();
            return;
        }

        Dispatcher.BeginInvoke((Action)CommandManager.InvalidateRequerySuggested);
    }

    private void CreateActorGroupFromSelection()
    {
        List<ActorProxy> members = GetGroupableSelectedActors();
        if (members.Count < 2)
        {
            MessageBox.Show(this, "Select at least two editable actors to create a transform group.", "Create Group", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ActorProxy lead = SelectedActor is not null && members.Contains(SelectedActor)
            ? SelectedActor
            : members[0];

        ActiveTransformGroup = new ActorTransformGroup($"Group {DateTime.Now:HHmmss}", lead, members);
        _suppressSelectionFocus = true;
        SelectedActor = lead;
        RenderContext.TransformWidget.Attach = lead;
        SynchronizeViewportSelection();
    }

    private void UngroupActors()
    {
        ActiveTransformGroup = null;
    }

    private void ReselectActiveGroup()
    {
        ReevaluateActiveGroup();
        if (ActiveTransformGroup is null || MeshExportsList is null)
        {
            return;
        }

        try
        {
            _isUpdatingGroupSelection = true;
            MeshExportsList.SelectedItems.Clear();
            foreach (var member in ActiveTransformGroup.Members.Where(actor => actor is not null && Actors.Contains(actor)))
            {
                MeshExportsList.SelectedItems.Add(member);
            }
        }
        finally
        {
            _isUpdatingGroupSelection = false;
        }

        _suppressSelectionFocus = true;
        SelectedActor = ActiveTransformGroup.LeadActor;
        MeshExportsList.ScrollIntoView(ActiveTransformGroup.LeadActor);
        RenderContext.TransformWidget.Attach = ActiveTransformGroup.LeadActor;
        UpdateGroupableSelectionCount();
        CommandManager.InvalidateRequerySuggested();
    }

    private void ReevaluateActiveGroup()
    {
        if (!UndoHistory.IsExecuting) UndoHistory.RemoveOrphaned();
        if (ActiveTransformGroup is null)
        {
            return;
        }

        List<ActorProxy> validMembers = ActiveTransformGroup.Members
            .Where(actor => actor is not null)
            .Select(actor => Actors.FirstOrDefault(candidate => string.Equals(GetActorVisibilityKey(candidate), GetActorVisibilityKey(actor), StringComparison.OrdinalIgnoreCase)))
            .Where(actor => actor is not null && !actor.IsReadOnly)
            .Distinct()
            .ToList();

        if (validMembers.Count < 2)
        {
            UngroupActors();
            return;
        }

        ActorProxy lead = validMembers.FirstOrDefault(actor => string.Equals(GetActorVisibilityKey(actor),
            GetActorVisibilityKey(ActiveTransformGroup.LeadActor), StringComparison.OrdinalIgnoreCase));
        if (!validMembers.Contains(lead))
        {
            lead = SelectedActor is not null && validMembers.Contains(SelectedActor)
                ? SelectedActor
                : validMembers[0];
        }

        if (!ReferenceEquals(lead, ActiveTransformGroup.LeadActor)
            || validMembers.Count != ActiveTransformGroup.Members.Count
            || validMembers.Any(actor => !ActiveTransformGroup.Members.Contains(actor)))
        {
            ActiveTransformGroup = new ActorTransformGroup(ActiveTransformGroup.Name, lead, validMembers);
        }
        else
        {
            OnPropertyChanged(nameof(ActiveTransformGroupSummary));
        }
    }

    private bool TryApplyGroupedLeadTransformEdit(ActorProxy actor, TransformSnapshot before, TransformSnapshot after, string description)
    {
        if (ActiveTransformGroup is null
            || !ReferenceEquals(actor, ActiveTransformGroup.LeadActor)
            || before.Equals(after))
        {
            return false;
        }

        try
        {
            _isApplyingGroupMove = true;
            UndoHistory.Push(GroupTransformEdit.Apply(actor, ActiveTransformGroup.Members,
                Actors.Contains, before, after, description));
        }
        finally
        {
            _isApplyingGroupMove = false;
        }

        _preEditSnapshot = after;
        return true;
    }

    public enum TransformNudgeKind
    {
        Translate,
        Rotate,
        Scale,
        UniformScale
    }

    public static class TransformNudge
    {
        public static bool TryApply(ActorProxy actor, TransformNudgeKind kind, EWidgetAxis axis, float direction,
            float posIncrement, float rotIncrement, float scaleIncrement, bool useLocalCoords, out TransformSnapshot after)
        {
            var before = actor.SnapshotTransform();
            switch (kind)
            {
                case TransformNudgeKind.Translate:
                    {
                        float step = MathF.Abs(posIncrement);
                        if (step <= 0) break;
                        actor.Location += ResolveTranslationDelta(actor.Rotation, axis, direction * step, useLocalCoords);
                        break;
                    }
                case TransformNudgeKind.Rotate:
                    {
                        float step = MathF.Abs(rotIncrement);
                        if (step <= 0) break;
                        float radians = direction * step * (MathF.PI / 180f);
                        Matrix4x4 delta = axis switch
                        {
                            EWidgetAxis.X => Matrix4x4.CreateRotationX(radians),
                            EWidgetAxis.Y => Matrix4x4.CreateRotationY(radians),
                            EWidgetAxis.Z => Matrix4x4.CreateRotationZ(radians),
                            _ => Matrix4x4.Identity
                        };
                        Matrix4x4 current = ActorUtils.ComposeLocalToWorld(Vector3.Zero, actor.Rotation, Vector3.One);
                        actor.Rotation = (useLocalCoords ? delta * current : current * delta).GetRotator();
                        break;
                    }
                case TransformNudgeKind.Scale:
                    {
                        float step = MathF.Abs(scaleIncrement);
                        if (step <= 0) break;
                        Vector3 delta = axis switch
                        {
                            EWidgetAxis.X => new Vector3(step, 0, 0),
                            EWidgetAxis.Y => new Vector3(0, step, 0),
                            EWidgetAxis.Z => new Vector3(0, 0, step),
                            _ => Vector3.Zero
                        };
                        actor.DrawScale3D += delta * direction;
                        break;
                    }
                case TransformNudgeKind.UniformScale:
                    {
                        float step = MathF.Abs(scaleIncrement);
                        if (step <= 0) break;
                        actor.DrawScale += direction * step;
                        break;
                    }
            }

            after = actor.SnapshotTransform();
            return !before.Equals(after);
        }

        private static Vector3 ResolveTranslationDelta(Rotator rotation, EWidgetAxis axis, float magnitude, bool useLocalCoords)
        {
            Vector3 local = axis switch
            {
                EWidgetAxis.X => new Vector3(magnitude, 0, 0),
                EWidgetAxis.Y => new Vector3(0, magnitude, 0),
                EWidgetAxis.Z => new Vector3(0, 0, magnitude),
                _ => Vector3.Zero
            };
            if (!useLocalCoords)
            {
                return local;
            }

            Matrix4x4 basis = ActorUtils.ComposeLocalToWorld(Vector3.Zero, rotation, Vector3.One);
            return Vector3.Transform(local, basis);
        }
    }



    private static string GetActorVisibilityKey(ActorProxy actor)
    {
        return actor.VisibilityKey;
    }

    private static bool IsMeshFilterCandidate(ActorProxy actor)
    {
        return !actor.IsVolume && !actor.IsVolumetricMesh && !actor.IsLight;
    }

    private static bool IsVisibleSetCandidate(ActorProxy actor)
    {
        return true;
    }

    private void SyncCategoryWithVisibleSetWhenActive(bool isEnabled, Func<ActorProxy, bool> predicate)
    {
        if (_suppressDisplayFilterVisibleSetSync)
        {
            return;
        }

        if (!(UseVisibleSetOnly || ObjectRenderMode is ObjectRenderMode.VisibleSetOnly))
        {
            return;
        }

        _hasUserEditedVisibleSets = true;
        foreach (var actor in Actors.Where(actor => IsVisibleSetCandidate(actor) && predicate(actor)))
        {
            RenderContext.Visibility.SetClassVisibility(GetVisibleSetGroup(actor), isEnabled);
            RenderContext.Visibility.ActorVisibilityOverrides.Remove(GetActorVisibilityKey(actor));
            RenderContext.Visibility.RegisterActor(GetActorVisibilityKey(actor), GetVisibleSetGroup(actor));
        }
    }

    private void AddActorsToVisibleSet(IEnumerable<ActorProxy> actors)
    {
        foreach (var actor in actors)
        {
            RenderContext.Visibility.SetActorVisibility(GetActorVisibilityKey(actor), true);
        }
    }

    private void RegisterVisibleSetActors(IEnumerable<ActorProxy> actors)
    {
        foreach (var actor in actors)
            RenderContext.Visibility.RegisterActor(GetActorVisibilityKey(actor), GetVisibleSetGroup(actor));
    }

    private void RefreshVisibleSetDisplay(bool ensureVisibleSetOnly)
    {
        if (ensureVisibleSetOnly)
        {
            if (ObjectRenderMode is not ObjectRenderMode.VisibleSetOnly)
            {
                ObjectRenderMode = ObjectRenderMode.VisibleSetOnly;
            }
            else
            {
                UseVisibleSetOnly = true;
            }
        }

        // Membership is read every frame. Do not resume a viewport paused by a file load.
    }

    private void SyncDisplayFiltersWithVisibleSet()
    {
        bool IsVisible(ActorProxy actor) => _visibleActorSet.Contains(GetActorVisibilityKey(actor));

        _suppressDisplayFilterVisibleSetSync = true;
        try
        {
            ShowVolumes = Actors.Any(a => a.IsVolume && IsVisible(a));
            ShowVolumetrics = Actors.Any(a => a.IsVolumetricMesh && IsVisible(a));
            ShowEmitters = Actors.Any(a => a.IsEmitter && IsVisible(a));
            ShowLocationActors = Actors.Any(a => a.IsLocationActor && IsVisible(a));
            ShowSoundPositions = Actors.Any(a => a.IsAmbientSound && IsVisible(a));
            ShowCinematicActors = Actors.Any(a => a.IsCinematicActor && IsVisible(a));
            ShowDecalActors = Actors.Any(a => a.IsDecalActor && IsVisible(a));
        }
        finally
        {
            _suppressDisplayFilterVisibleSetSync = false;
        }
    }

    private void EnableDisplayFilterForActorType(ActorProxy actor)
    {
        if (actor is null)
        {
            return;
        }

        bool wasSuppressed = _suppressDisplayFilterVisibleSetSync;
        _suppressDisplayFilterVisibleSetSync = true;
        try
        {
            if (actor.IsLight) ShowLights = true;
            if (actor.IsVolume) ShowVolumes = true;
            if (actor.IsVolumetricMesh) ShowVolumetrics = true;
            if (actor.IsEmitter) ShowEmitters = true;
            if (actor.IsLocationActor) ShowLocationActors = true;
            if (actor.IsAmbientSound) ShowSoundPositions = true;
            if (actor.IsCinematicActor) ShowCinematicActors = true;
            if (actor.IsDecalActor) ShowDecalActors = true;
        }
        finally
        {
            _suppressDisplayFilterVisibleSetSync = wasSuppressed;
        }
    }

    private void AddSelectedToVisibleSet()
    {
        if (SelectedActor is null) return;
        _hasUserEditedVisibleSets = true;
        RenderContext.Visibility.SetActorVisibility(GetActorVisibilityKey(SelectedActor), true);
        EnableDisplayFilterForActorType(SelectedActor);
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: true);
    }

    private void ToggleSelectedActorVisibility()
    {
        if (SelectedActor is null)
        {
            return;
        }

        string selectedActorVisibilityKey = GetActorVisibilityKey(SelectedActor);
        if (_visibleActorSet.Contains(selectedActorVisibilityKey))
        {
            RemoveSelectedFromVisibleSet();
        }
        else
        {
            AddSelectedToVisibleSet();
        }
    }

    private void RemoveSelectedFromVisibleSet()
    {
        if (SelectedActor is null) return;
        EnsureVisibleSetInitializedForPreModeRemoval();
        _hasUserEditedVisibleSets = true;
        RenderContext.Visibility.SetActorVisibility(GetActorVisibilityKey(SelectedActor), false);
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: false);
    }

    private void ShowOnlySelected()
    {
        if (SelectedActor is null) return;
        RenderContext.Visibility.Reset(defaultClassVisibility: false);
        _hasUserEditedVisibleSets = true;
        RenderContext.Visibility.SetActorVisibility(GetActorVisibilityKey(SelectedActor), true);
        EnableDisplayFilterForActorType(SelectedActor);
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: true);
    }

    private void AddSelectedClassToVisibleSet()
    {
        if (SelectedActor is null) return;
        _hasUserEditedVisibleSets = true;
        SetSelectedClassVisibility(true);
        EnableDisplayFilterForActorType(SelectedActor);
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: true);
    }

    private void RemoveSelectedClassFromVisibleSet()
    {
        if (SelectedActor is null) return;
        EnsureVisibleSetInitializedForPreModeRemoval();
        _hasUserEditedVisibleSets = true;
        SetSelectedClassVisibility(false);
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: false);
    }

    private void SetSelectedClassVisibility(bool visible)
    {
        string selectedClass = GetVisibleSetGroup(SelectedActor);
        RenderContext.Visibility.SetClassVisibility(selectedClass, visible);
        foreach (var actor in Actors.Where(actor => GetVisibleSetGroup(actor).Equals(selectedClass, StringComparison.OrdinalIgnoreCase)))
        {
            RenderContext.Visibility.ActorVisibilityOverrides.Remove(GetActorVisibilityKey(actor));
            RenderContext.Visibility.RegisterActor(GetActorVisibilityKey(actor), selectedClass);
        }
    }

    private void EnsureVisibleSetInitializedForPreModeRemoval()
    {
        if (_visibleActorSet.Count is 0 && !_hasUserEditedVisibleSets && !UseVisibleSetOnly && ObjectRenderMode is not ObjectRenderMode.VisibleSetOnly)
        {
            InitializeVisibleSetToAll();
        }
    }

    private void ShowOnlySelectedClass()
    {
        if (SelectedActor is null) return;
        RenderContext.Visibility.Reset(defaultClassVisibility: false);
        AddSelectedClassToVisibleSet();
    }

    private void AddNearbyToVisibleSet()
    {
        _hasUserEditedVisibleSets = true;
        float maxDistanceSq = (float)VisibleSetDistance * VisibleSetDistance;
        AddActorsToVisibleSet(Actors.Where(actor => IsMeshFilterCandidate(actor)
                                                     && RenderContext.GetVisibleSetDistanceSquared(actor) <= maxDistanceSq));
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: true);
    }

    private void ShowOnlyNearby()
    {
        RebuildVisibleSetByDistance();
    }

    private void RebuildVisibleSetByDistance()
    {
        RenderContext.Visibility.Reset(defaultClassVisibility: false);
        _hasUserEditedVisibleSets = true;
        float maxDistanceSq = (float)VisibleSetDistance * VisibleSetDistance;
        AddActorsToVisibleSet(Actors.Where(actor => IsMeshFilterCandidate(actor)
                                                     && RenderContext.GetVisibleSetDistanceSquared(actor) <= maxDistanceSq));
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: true);
    }

    private void InitializeVisibleSetToAll()
    {
        RenderContext.Visibility.Reset();
        RegisterVisibleSetActors(Actors);
    }

    private static string GetVisibleSetGroup(ActorProxy actor) =>
        actor.IsVolumetricMesh ? "Volumetric meshes" : actor.ClassName;

    private void RemapActorVisibility(string previousKey, ActorProxy actor)
    {
        string currentKey = actor.VisibilityKey;
        if (string.Equals(previousKey, currentKey, StringComparison.OrdinalIgnoreCase)) return;
        var visibility = RenderContext.Visibility;
        if (visibility.ActorVisibilityOverrides.TryGetValue(previousKey, out bool visible))
            visibility.ActorVisibilityOverrides[currentKey] = visible;
        visibility.ForgetActor(previousKey);
        visibility.RegisterActor(currentKey, GetVisibleSetGroup(actor));
    }

    private void RestoreCommitSelection(ActorTransformGroup group, IReadOnlyList<ActorProxy> selection,
        ActorProxy primary, IReadOnlyDictionary<ActorProxy, ActorProxy> replacements)
    {
        ActorProxy Resolve(ActorProxy actor) => actor is null ? null : replacements.GetValueOrDefault(actor, actor);
        var groupMembers = group?.Members.Select(Resolve).Where(actor => actor is not null && Actors.Contains(actor) && !actor.IsReadOnly).Distinct().ToList();
        var groupLead = groupMembers is { Count: > 0 } && groupMembers.Contains(Resolve(group.LeadActor))
            ? Resolve(group.LeadActor) : groupMembers?.FirstOrDefault();
        ActiveTransformGroup = groupMembers is { Count: >= 2 }
            ? new ActorTransformGroup(group.Name, groupLead, groupMembers) : null;
        _isUpdatingGroupSelection = true;
        try
        {
            MeshExportsList.SelectedItems.Clear();
            foreach (var actor in selection.Select(Resolve).Where(actor => actor is not null && Actors.Contains(actor)).Distinct())
                MeshExportsList.SelectedItems.Add(actor);
            var selected = Resolve(primary);
            SelectActor(selected is not null && Actors.Contains(selected) ? selected : null, false);
        }
        finally { _isUpdatingGroupSelection = false; }
        UpdateGroupableSelectionCount();
    }
    private void OpenVisibleSetsManager()
    {
        List<string> allClasses = Actors.Select(GetVisibleSetGroup)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct()
            .OrderBy(c => c)
            .ToList();
        if (allClasses.Count is 0)
        {
            return;
        }

        if (_visibleActorSet.Count is 0 && !_hasUserEditedVisibleSets)
        {
            InitializeVisibleSetToAll();
        }

        HashSet<string> currentlyVisibleClasses = allClasses
            .Where(RenderContext.Visibility.IsClassVisible)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var dialog = new VisibleSetsManagerDialog(allClasses, currentlyVisibleClasses, this);
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        HashSet<string> desiredVisibleClasses = dialog.GetVisibleClasses();
        _hasUserEditedVisibleSets = true;
        RenderContext.Visibility.ApplyClassSelection(
            Actors.Select(actor => (GetActorVisibilityKey(actor), GetVisibleSetGroup(actor))).ToList(),
            desiredVisibleClasses, dialog.ResetActorSettingsForClasses, dialog.ClearActorLevelSettingsRequested,
            dialog.AllClassesVisibility);

        SyncDisplayFiltersWithVisibleSet();
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: true);
    }

    private void ClearVisibleSet()
    {
        RenderContext.Visibility.Reset(defaultClassVisibility: false);
        _hasUserEditedVisibleSets = true;
        SyncDisplayFiltersWithVisibleSet();
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: false);
    }

    private void ShowAllMeshes()
    {
        RenderContext.Visibility.Reset();
        _hasUserEditedVisibleSets = true;
        RegisterVisibleSetActors(Actors);
        SyncDisplayFiltersWithVisibleSet();
        RefreshVisibleSetDisplay(ensureVisibleSetOnly: false);
    }


    private void CameraCoordinatesMenuGlyph_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } contextMenu } element)
        {
            contextMenu.PlacementTarget = element;
            contextMenu.Placement = PlacementMode.Bottom;
            contextMenu.IsOpen = true;
            e.Handled = true;
        }
    }

    private void CopyCameraCoordinatesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Vector3 position = RenderContext.Camera.Position;
        copiedCoordinates = position;
        string text = $"X={position.X:F1} | Y={position.Y:F1} | Z={position.Z:F1}";
        Clipboard.SetText(text);
    }

    internal void CopyLocationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Copy Location Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        copiedCoordinates = SelectedActor.Location;
    }

    internal void PasteLocationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Paste Location Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (SelectedActor.IsReadOnly)
        {
            MessageBox.Show(this, "The selected actor is read-only and cannot be edited.", "Paste Location Coordinates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!copiedCoordinates.HasValue)
        {
            MessageBox.Show(this, "No copied coordinates are available yet.", "Paste Location Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedActor.Location = copiedCoordinates.Value;
    }

    internal void CopyRotationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Copy Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        copiedRotation = SelectedActor.Rotation;
    }

    internal void PasteRotationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Paste Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (SelectedActor.IsReadOnly)
        {
            MessageBox.Show(this, "The selected actor is read-only and cannot be edited.", "Paste Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!copiedRotation.HasValue)
        {
            MessageBox.Show(this, "No copied rotation is available yet.", "Paste Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedActor.Rotation = copiedRotation.Value;
    }

    private void PasteCameraCoordinatesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Paste Camera Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (SelectedActor.IsReadOnly)
        {
            MessageBox.Show(this, "The selected actor is read-only and cannot be edited.", "Paste Camera Coordinates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string clipboardText = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        if (!TryParseCoordinatesFromText(clipboardText, out Vector3 coordinates))
        {
            MessageBox.Show(this, "Clipboard does not contain valid X/Y/Z coordinates.", "Paste Camera Coordinates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        MessageBoxResult result = MessageBox.Show(this,
            $"Paste coordinates to selected actor '{SelectedActor.ActorName}'?",
            "Confirm Paste Coordinates",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result is not MessageBoxResult.Yes)
        {
            return;
        }

        SelectedActor.Location = coordinates;
    }

    private static bool TryParseCoordinatesFromText(string text, out Vector3 coordinates)
    {
        coordinates = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        float? x = null;
        float? y = null;
        float? z = null;
        MatchCollection matches = CoordinatePasteRegex.Matches(text);
        foreach (Match match in matches)
        {
            if (!match.Success || match.Groups.Count < 3)
            {
                continue;
            }

            string axisText = match.Groups[1].Value;
            string valueText = match.Groups[2].Value.Replace(',', '.');
            if (!float.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
            {
                continue;
            }

            switch (axisText.ToUpperInvariant())
            {
                case "X":
                    x = value;
                    break;
                case "Y":
                    y = value;
                    break;
                case "Z":
                    z = value;
                    break;
            }
        }

        if (x is null || y is null || z is null)
        {
            return false;
        }

        coordinates = new Vector3(x.Value, y.Value, z.Value);
        return true;
    }


    private void UpdateCameraCoordinatesText()
    {
        Vector3 position = RenderContext.Camera.Position;
        float yaw = RenderContext.Camera.Yaw;
        float pitch = RenderContext.Camera.Pitch;
        if (_coordinatesInitialized && position == _lastCoordinatePosition && yaw == _lastCoordinateYaw && pitch == _lastCoordinatePitch)
            return;
        _coordinatesInitialized = true;
        _lastCoordinatePosition = position;
        _lastCoordinateYaw = yaw;
        _lastCoordinatePitch = pitch;
        float yawDegrees = RenderContext.Camera.Yaw * (180f / MathF.PI);
        float pitchDegrees = RenderContext.Camera.Pitch * (180f / MathF.PI);
        CameraCoordinates = $"Camera X={position.X:F1} | Y={position.Y:F1} | Z={position.Z:F1} | Yaw={yawDegrees:F1}° | Pitch={pitchDegrees:F1}°";
    }

    private bool _coordinatesInitialized;
    private Vector3 _lastCoordinatePosition;
    private float _lastCoordinateYaw;
    private float _lastCoordinatePitch;


    private void LoadForkCommands()
    {
        ToggleVisibleSetOnlyCommand = new GenericCommand(() => UseVisibleSetOnly = !UseVisibleSetOnly, PackageIsLoaded);
        ToggleSelectedActorVisibilityCommand = new GenericCommand(ToggleSelectedActorVisibility, () => PackageIsLoaded() && SelectedActor is not null && CanUseSingleKeyShortcut());
        AddSelectedToVisibleSetCommand = new GenericCommand(AddSelectedToVisibleSet, () => PackageIsLoaded() && SelectedActor is not null);
        RemoveSelectedFromVisibleSetCommand = new GenericCommand(RemoveSelectedFromVisibleSet, () => PackageIsLoaded() && SelectedActor is not null);
        ShowOnlySelectedCommand = new GenericCommand(ShowOnlySelected, () => PackageIsLoaded() && SelectedActor is not null);
        ClearVisibleSetCommand = new GenericCommand(ClearVisibleSet, PackageIsLoaded);
        ShowAllMeshesCommand = new GenericCommand(ShowAllMeshes, PackageIsLoaded);
        AddSelectedClassToVisibleSetCommand = new GenericCommand(AddSelectedClassToVisibleSet, () => PackageIsLoaded() && SelectedActor is not null);
        RemoveSelectedClassFromVisibleSetCommand = new GenericCommand(RemoveSelectedClassFromVisibleSet, () => PackageIsLoaded() && SelectedActor is not null);
        ShowOnlySelectedClassCommand = new GenericCommand(ShowOnlySelectedClass, () => PackageIsLoaded() && SelectedActor is not null);
        AddNearbyToVisibleSetCommand = new GenericCommand(AddNearbyToVisibleSet, PackageIsLoaded);
        ShowOnlyNearbyCommand = new GenericCommand(ShowOnlyNearby, PackageIsLoaded);
        OpenVisibleSetsManagerCommand = new GenericCommand(OpenVisibleSetsManager, PackageIsLoaded);
        GroupSelectedActorsCommand = new GenericCommand(CreateActorGroupFromSelection, () => PackageIsLoaded() && GetGroupableSelectedActors().Count >= 2);
        UngroupActorsCommand = new GenericCommand(UngroupActors, () => PackageIsLoaded() && HasActiveTransformGroup);
        ReselectGroupCommand = new GenericCommand(ReselectActiveGroup, () => PackageIsLoaded() && HasActiveTransformGroup);
        TransformNudgeCommand = new RelayCommand(ExecuteTransformNudge);
    }

    private static bool CanUseSingleKeyShortcut()
    {
        if (Keyboard.FocusedElement is not DependencyObject focusedElement)
        {
            return true;
        }

        if (GetAncestor<TextBoxBase>(focusedElement) is not null)
        {
            return false;
        }

        if (GetAncestor<ComboBox>(focusedElement) is { IsEditable: true })
        {
            return false;
        }

        return true;
    }

    private static T GetAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        DependencyObject current = element;
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current switch
            {
                Visual visual => VisualTreeHelper.GetParent(visual),
                Visual3D visual3D => VisualTreeHelper.GetParent(visual3D),
                FrameworkContentElement frameworkContentElement => frameworkContentElement.Parent,
                _ => LogicalTreeHelper.GetParent(current)
            };
        }

        return null;
    }

    private void MeshExportsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox listBox)
        {
            List<ActorProxy> selectedActors = listBox.SelectedItems.OfType<ActorProxy>().ToList();
            ActorProxy primarySelection = selectedActors.LastOrDefault();
            if (primarySelection is null && listBox.SelectedItem is ActorProxy fallbackSelection)
            {
                primarySelection = fallbackSelection;
            }

            if (!ReferenceEquals(SelectedActor, primarySelection))
            {
                _suppressSelectionFocus = true;
                SelectedActor = primarySelection;
            }
        }

        UpdateGroupableSelectionCount();

        if (_isUpdatingGroupSelection)
        {
            return;
        }

        UpdateActiveGroupFromSelection();
    }

    private void UpdateActiveGroupFromSelection()
    {
        if (ActiveTransformGroup is not null)
        {
            List<ActorProxy> selectedGroupableActors = GetGroupableSelectedActors();
            if (selectedGroupableActors.Count >= 2)
            {
                ActorProxy leadActor = SelectedActor is not null && selectedGroupableActors.Contains(SelectedActor)
                    ? SelectedActor
                    : selectedGroupableActors[0];
                ActiveTransformGroup = new ActorTransformGroup(ActiveTransformGroup.Name, leadActor, selectedGroupableActors);
                RenderContext.TransformWidget.Attach = leadActor;
            }
        }

        ReevaluateActiveGroup();
        if (ActiveTransformGroup is not null
            && SelectedActor is not null
            && ActiveTransformGroup.Members.Contains(SelectedActor)
            && !ReferenceEquals(ActiveTransformGroup.LeadActor, SelectedActor))
        {
            ActiveTransformGroup = new ActorTransformGroup(ActiveTransformGroup.Name, SelectedActor, ActiveTransformGroup.Members.ToList());
            RenderContext.TransformWidget.Attach = SelectedActor;
        }

        InvalidateSelectionCommands();
    }

    private void MeshExportsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBox listBox || e.OriginalSource is not DependencyObject source)
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(listBox, source) is not ListBoxItem { DataContext: ActorProxy actor })
        {
            return;
        }

        _suppressSelectionFocus = true;
        listBox.SelectedItem = actor;

        if (FocusSelectedCommand?.CanExecute(null) == true)
        {
            FocusSelectedCommand.Execute(null);
        }
    }

    private void FullObjects_Click(object sender, RoutedEventArgs e) => ObjectRenderMode = ObjectRenderMode.Full;
    private void WireframeObjects_Click(object sender, RoutedEventArgs e) => ObjectRenderMode = ObjectRenderMode.Wireframe;
    private void HiddenObjects_Click(object sender, RoutedEventArgs e) => ObjectRenderMode = ObjectRenderMode.Hidden;
    private void ViewportActorFocus(ActorProxy actor)
    {
        if (actor is null) return;
        SelectAndRevealActor(actor, false);
        if (actor.HasSpatialRepresentation) FocusOnBounds(actor.GetBounds());
    }

    private void ViewportBioStageMarkerSelect(BioStageOverlayMarker marker)
    {
        if (marker is null) return;
        if (!ReferenceEquals(selectedActor, marker.Owner)) SelectAndRevealActor(marker.Owner, false);
        SelectedBioStageMarker = marker;
    }
}