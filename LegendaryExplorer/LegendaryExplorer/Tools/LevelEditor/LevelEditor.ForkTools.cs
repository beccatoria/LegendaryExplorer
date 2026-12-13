using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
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
    Hidden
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
    private static readonly Regex CoordinatePasteRegex = new(@"([XYZ])\s*=\s*([+-]?(?:\d+(?:[\.,]\d*)?|[\.,]\d+)(?:[eE][+-]?\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static Rotator? copiedRotation;
    private bool _suppressSelectionFocus;
    private int _selectionFocusSuppressionDepth;
    private bool _isApplyingGroupMove;
    private bool _isApplyingNudge;
    private ActorProxy _numericTransformActor;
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
                RefreshNumericTransformActor();
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool HasActiveTransformGroup => ActiveTransformGroup is not null;
    public bool CanReselectGroup => PackageIsLoaded() && HasActiveTransformGroup;
    public bool CanGroupSelectedActors => CanMutateScene && SelectionCount >= 2
        && SelectedActors.All(actor => !actor.IsReadOnly && actor.CanEditTransform && actor.HasSpatialRepresentation);

    private bool IsActiveGroupSelected => ActiveTransformGroup is { } group
        && group.Members.Count == SelectionCount && group.Members.All(SelectedActors.Contains);

    public ActorProxy NumericTransformActor => IsActiveGroupSelected ? ActiveTransformGroup.LeadActor : SelectedActor;
    public string NumericTransformTitle => IsActiveGroupSelected ? "Group Transform (lead actor)" : "Transform";
    public bool CanEditNumericTransform => CanMutateScene
        && NumericTransformActor is { IsReadOnly: false, CanEditTransform: true, HasSpatialRepresentation: true }
        && (!IsActiveGroupSelected || ActiveTransformGroup.Members.All(actor => !actor.IsReadOnly && Actors.Contains(actor)));

    private void RefreshNumericTransformActor()
    {
        if (_numericTransformActor != NumericTransformActor)
        {
            if (_numericTransformActor is not null) _numericTransformActor.PropertyChanged -= OnActorPropertyChanged;
            _numericTransformActor = NumericTransformActor;
            if (_numericTransformActor is not null) _numericTransformActor.PropertyChanged += OnActorPropertyChanged;
        }
        _preEditSnapshot = _numericTransformActor?.SnapshotTransform();
        OnPropertyChanged(nameof(NumericTransformActor));
        OnPropertyChanged(nameof(NumericTransformTitle));
        OnPropertyChanged(nameof(CanEditNumericTransform));
    }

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


    private bool _showStageNodes = true;
    public bool ShowStageNodes { get => _showStageNodes; set => SetProperty(ref _showStageNodes, value); }
    private bool _showStageCameras = true;
    public bool ShowStageCameras { get => _showStageCameras; set => SetProperty(ref _showStageCameras, value); }
    private bool _tintVolumetricPreview;
    public bool TintVolumetricPreview { get => _tintVolumetricPreview; set => SetProperty(ref _tintVolumetricPreview, value); }
    private bool _outlineSelectedVolumetrics = true;
    public bool OutlineSelectedVolumetrics { get => _outlineSelectedVolumetrics; set => SetProperty(ref _outlineSelectedVolumetrics, value); }
    private int _renderDistance;
    public int RenderDistance
    {
        get => _renderDistance;
        set { if (SetProperty(ref _renderDistance, Math.Max(0, value))) RenderContext.RenderDistance = _renderDistance; }
    }

    private bool _showCameraCoordinates;
    public bool ShowCameraCoordinates
    {
        get => _showCameraCoordinates;
        set
        {
            if (SetProperty(ref _showCameraCoordinates, value))
            {
                if (value)
                {
                    UpdateCameraCoordinatesText();
                }
            }
            OnPropertyChanged(nameof(CameraCoordinatesDisplayText));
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

    private static string GetActorVisibilityKey(ActorProxy actor) => actor.VisibilityKey;

    private ObjectRenderMode _objectRenderMode;
    public ObjectRenderMode ObjectRenderMode
    {
        get => _objectRenderMode;
        set
        {
            if (SetProperty(ref _objectRenderMode, value)) RenderContext.ObjectRenderMode = value;
        }
    }

    public ICommand GroupSelectedActorsCommand { get; set; }
    public ICommand UngroupActorsCommand { get; set; }
    public ICommand ReselectGroupCommand { get; set; }
    public ICommand TransformNudgeCommand { get; set; }

    private void ExecuteTransformNudge(object parameter)
    {
        if (!CanEditNumericTransform || parameter is not string token)
        {
            return;
        }

        if (!TryParseTransformNudge(token, out TransformNudgeKind kind, out EWidgetAxis axis, out float direction))
        {
            return;
        }

        var actor = NumericTransformActor;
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




    private void SetOutlinerSelection(IEnumerable<ActorProxy> actors, ActorProxy primary, bool recordHistory = true)
    {
        var ordered = actors.Where(actor => actor is not null && Actors.Contains(actor)).Distinct().ToList();
        if (primary is not null && ordered.Remove(primary)) ordered.Add(primary);
        SetSelection(ordered, focus: false, recordHistory: recordHistory);
    }

    void IActorEditorContext.OnStageMarkersRefreshed(BioStageActorProxy stage)
    {
        if (!ReferenceEquals(stage, selectedActor)) return;
        if (SelectedBioStageMarker is not null && !stage.StageMarkers.Contains(SelectedBioStageMarker))
            SelectedBioStageMarker = null;
        OnPropertyChanged(nameof(BioStageMarkers));
        OnPropertyChanged(nameof(HasBioStageMarkers));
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
        if (!CanGroupSelectedActors) return;
        ActiveTransformGroup = new ActorTransformGroup($"Group {DateTime.Now:HHmmss}", PrimarySelectedActor, SelectedActors.ToArray());
    }

    private void UngroupActors() => ActiveTransformGroup = null;

    private void ReselectActiveGroup()
    {
        ReevaluateActiveGroup();
        if (ActiveTransformGroup is not { } group) return;
        SetOutlinerSelection(group.Members, group.LeadActor);
        if (!ActorFilter(group.LeadActor)) ActorFilter_TextBox.Clear();
        RevealActorInOutliner(group.LeadActor);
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
            .Where(actor => actor is not null)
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
            lead = PrimarySelectedActor is not null && validMembers.Contains(PrimarySelectedActor)
                ? PrimarySelectedActor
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
        RefreshNumericTransformActor();
    }

    private bool TryApplyGroupedLeadTransformEdit(ActorProxy actor, TransformSnapshot before, TransformSnapshot after, string description)
    {
        if (!IsActiveGroupSelected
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



    private void RestoreCommitSelection(ActorTransformGroup group, IReadOnlyList<ActorProxy> selection,
        ActorProxy primary, IReadOnlyDictionary<ActorProxy, ActorProxy> replacements)
    {
        ActorProxy Resolve(ActorProxy actor) => actor is null ? null : replacements.GetValueOrDefault(actor, actor);
        var groupMembers = group?.Members.Select(Resolve).Where(actor => actor is not null && Actors.Contains(actor)).Distinct().ToList();
        var groupLead = groupMembers is { Count: > 0 } && groupMembers.Contains(Resolve(group.LeadActor))
            ? Resolve(group.LeadActor) : groupMembers?.FirstOrDefault();
        ActiveTransformGroup = groupMembers is { Count: >= 2 }
            ? new ActorTransformGroup(group.Name, groupLead, groupMembers) : null;
        SetOutlinerSelection(selection.Select(Resolve), Resolve(primary), recordHistory: false);
    }
    private void CopyCameraCoordinatesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(FormatLocationCoordinates(RenderContext.Camera.Position));
    }

    internal void CopyLocationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (NumericTransformActor is not null) Clipboard.SetText(FormatLocationCoordinates(NumericTransformActor.Location));
    }

    internal void PasteLocationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        PasteCameraCoordinatesMenuItem_Click(sender, e);
    }

    internal void CopyRotationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (NumericTransformActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Copy Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        copiedRotation = NumericTransformActor.Rotation;
    }

    internal void PasteRotationCoordinatesButton_Click(object sender, RoutedEventArgs e)
    {
        if (NumericTransformActor is null)
        {
            MessageBox.Show(this, "Select an actor first.", "Paste Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!CanEditNumericTransform)
        {
            MessageBox.Show(this, "The selected actor is read-only and cannot be edited.", "Paste Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!copiedRotation.HasValue)
        {
            MessageBox.Show(this, "No copied rotation is available yet.", "Paste Rotation Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        NumericTransformActor.Rotation = copiedRotation.Value;
    }

    private void PasteCameraCoordinatesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!CanEditNumericTransform || NumericTransformActor is not { } actor) return;
        if (!Clipboard.ContainsText() || !TryParseCoordinatesFromText(Clipboard.GetText(), out Vector3 coordinates))
        {
            MessageBox.Show(this, "Clipboard does not contain valid X/Y/Z coordinates.", "Paste Coordinates", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        actor.Location = coordinates;
    }

    internal static string FormatLocationCoordinates(Vector3 position) => FormattableString.Invariant($"X={position.X:R} | Y={position.Y:R} | Z={position.Z:R}");

    internal static bool TryParseCoordinatesFromText(string text, out Vector3 coordinates)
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
            if (!float.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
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
        GroupSelectedActorsCommand = new GenericCommand(CreateActorGroupFromSelection, () => CanGroupSelectedActors);
        UngroupActorsCommand = new GenericCommand(UngroupActors, () => PackageIsLoaded() && HasActiveTransformGroup);
        ReselectGroupCommand = new GenericCommand(ReselectActiveGroup, () => PackageIsLoaded() && HasActiveTransformGroup);
        TransformNudgeCommand = new RelayCommand(ExecuteTransformNudge, _ => CanEditNumericTransform);
    }

    private void UpdateActiveGroupFromSelection()
    {
        // Remembered membership survives unrelated clicks. Only a complete group selection changes its pivot.
        if (IsActiveGroupSelected && PrimarySelectedActor is { } pivot && ActiveTransformGroup.LeadActor != pivot)
            ActiveTransformGroup = new ActorTransformGroup(ActiveTransformGroup.Name, pivot, ActiveTransformGroup.Members);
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
