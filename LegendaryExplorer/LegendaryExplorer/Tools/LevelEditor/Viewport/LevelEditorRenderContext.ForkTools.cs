using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;

namespace LegendaryExplorer.Tools.LevelEditor;

public partial class LevelEditorRenderContext
{
    public EditorVisibilityState Visibility { get; } = new();
    public EditorSelectionState Selection { get; } = new();
    public event Action<ActorProxy> FocusActor;
    public event Action<BioStageOverlayMarker> SelectBioStageMarker;
    public bool LastActorSelectionWasAdditive { get; private set; }
    public BioStageOverlayMarker SelectedBioStageMarker { get; set; }

    internal void RefreshStageMarkerHitProxies(BioStageActorProxy stage, IReadOnlyCollection<BioStageOverlayMarker> previous)
    {
        // Retained undo views have no registered proxies until the actor rejoins the scene.
        if (!DrawList_3D.Contains(stage)) return;
        var current = stage.StageMarkers.ToHashSet();
        var old = previous.ToHashSet();
        foreach (var marker in previous)
            if (!current.Contains(marker)) HitProxies.RemoveAt(marker.HitID);
        foreach (var marker in stage.StageMarkers)
            if (!old.Contains(marker)) marker.HitID = HitProxies.Add(marker);
        if (SelectedBioStageMarker is { } selected && selected.Owner == stage && !current.Contains(selected))
            SelectedBioStageMarker = null;
    }
    public bool ShowLights { get; set; } = true;
    public bool ShowVolumes { get; set; } = true;
    public bool ShowVolumetrics { get; set; } = true;
    public bool ShowEmitters { get; set; } = true;
    public bool ShowLocationActors { get; set; } = true;
    public bool ShowSoundPositions { get; set; } = true;
    public bool ShowCinematicActors { get; set; } = true;
    public bool ShowDecalActors { get; set; } = true;
    public bool ShowStageNodes { get; set; } = true;
    public bool ShowStageCameras { get; set; } = true;
    public bool UseVisibleSetOnly { get; set; }
    public bool HideOrdinaryMeshes { get; set; }
    private ObjectRenderMode objectRenderMode;
    public ObjectRenderMode ObjectRenderMode
    {
        get => objectRenderMode;
        set
        {
            objectRenderMode = value;
            Wireframe = value == ObjectRenderMode.Wireframe;
            HideOrdinaryMeshes = value == ObjectRenderMode.Hidden;
        }
    }
    public float VisibleSetDistance { get; set; } = float.PositiveInfinity;
    public float LightRenderDistance { get; set; } = float.PositiveInfinity;
    private ActorProxy _lastLeftClickedActor;
    private int _lastLeftClickX;
    private int _lastLeftClickY;
    private long _lastLeftClickTimestamp;

    protected override bool IsLightContributing(Scene3D.SceneLight light)
        => !ShowLights || !UseVisibleSetOnly || Visibility.VisibleActorKeys.Contains(light.VisibilityKey);

    private bool PassesForkVisibility(ActorProxy actor)
    {
        if (actor is null) return false;
        if (actor.VisibilityOwner is { } owner && !IsActorVisible(owner)) return false;
        if ((actor.IsLight && !ShowLights)
            || (actor.IsVolume && !ShowVolumes)
            || (actor.IsVolumetricMesh && !ShowVolumetrics)
            || (actor.IsEmitter && !ShowEmitters)
            || (actor.IsLocationActor && !ShowLocationActors)
            || (actor.IsAmbientSound && !ShowSoundPositions)
            || (actor.IsCinematicActor && !ShowCinematicActors)
            || (actor.IsDecalActor && !ShowDecalActors))
            return false;
        if (actor.IsLight && Vector3.DistanceSquared(actor.Location, Camera.Position) > LightRenderDistance * LightRenderDistance)
            return false;
        if (actor.VisibilityOwner is null && UseVisibleSetOnly
            && !Visibility.IsInVisibleSet(actor.VisibilityKey, GetVisibleSetDistanceSquared(actor), VisibleSetDistance * VisibleSetDistance))
            return false;
        return !HideOrdinaryMeshes || actor.IsVolume || actor.IsVolumetricMesh || actor.IsLight
            || actor.IsEmitter || actor.IsLocationActor || actor.IsAmbientSound || actor.IsCinematicActor || actor.IsDecalActor;
    }

    public float GetVisibleSetDistanceSquared(ActorProxy actor)
    {
        Vector3 delta = actor.Location - Camera.Position;
        return Camera.IsOrthographic ? delta.X * delta.X + delta.Y * delta.Y : delta.LengthSquared();
    }

    public int RegisterHitProxy(IHitProxy proxy) => HitProxies.Add(proxy);

    private bool IsSecondClickOnSameActor(ActorProxy actor, int x, int y)
    {
        long elapsed = Environment.TickCount64 - _lastLeftClickTimestamp;
        var distance = System.Windows.Forms.SystemInformation.DoubleClickSize;
        return ReferenceEquals(_lastLeftClickedActor, actor) && elapsed >= 0
            && elapsed <= System.Windows.Forms.SystemInformation.DoubleClickTime
            && Math.Abs(x - _lastLeftClickX) <= distance.Width && Math.Abs(y - _lastLeftClickY) <= distance.Height;
    }

    private void RecordLeftClick(ActorProxy actor, int x, int y)
    {
        _lastLeftClickedActor = actor;
        _lastLeftClickX = x;
        _lastLeftClickY = y;
        _lastLeftClickTimestamp = Environment.TickCount64;
    }

    private void ClearLeftClickHistory()
    {
        _lastLeftClickedActor = null;
        _lastLeftClickTimestamp = 0;
        LastActorSelectionWasAdditive = false;
    }
}
