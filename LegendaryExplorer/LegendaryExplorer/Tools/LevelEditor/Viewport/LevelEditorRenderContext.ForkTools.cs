using System;
using System.Numerics;
using System.Collections.Generic;
using System.Linq;

namespace LegendaryExplorer.Tools.LevelEditor;

public partial class LevelEditorRenderContext
{

    public EditorSelectionState Selection { get; } = new();
    internal EditorActorVisibility IndividualVisibility { get; set; } = new();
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
    public bool ShowStageNodes { get; set; } = true;
    public bool ShowStageCameras { get; set; } = true;
    public int RenderDistance { get; set; }
    public bool HideOrdinaryMeshes { get; set; }
    private ObjectRenderMode objectRenderMode;
    public ObjectRenderMode ObjectRenderMode
    {
        get => objectRenderMode;
        set { objectRenderMode = value; Wireframe = value == ObjectRenderMode.Wireframe; HideOrdinaryMeshes = value == ObjectRenderMode.Hidden; }
    }
    internal Dictionary<string, bool> CaptureCategoryVisibility() => _categories.ToDictionary(pair => pair.Key, pair => pair.Value.IsVisible);
    internal void RestoreCategoryVisibility(Dictionary<string, bool> categories)
    {
        foreach (var state in _categories.Values)
            state.IsVisible = state.Name is not ("Data" or "Unsupported");
        if (categories is null) return;
        foreach (var (name, visible) in categories) GetCategoryState(name).IsVisible = visible;
    }

    private ActorProxy _lastLeftClickedActor;
    private int _lastLeftClickX;
    private int _lastLeftClickY;
    private long _lastLeftClickTimestamp;

    private bool PassesForkVisibility(ActorProxy actor)
    {
        if (actor is null) return false;
        if (IndividualVisibility.IsHidden(actor.IndividualVisibilityKey)) return false;
        if (actor.VisibilityOwner is { } owner && !IsActorVisible(owner)) return false;
        if (RenderDistance > 0 && GetActorDistanceSquared(actor) > (float)RenderDistance * RenderDistance) return false;
        return !HideOrdinaryMeshes || actor.IsVolume || actor.IsVolumetricMesh
            || actor is EditorActorProxy or BioStageActorProxy or ILightProxy or DecalActorProxy or SplineActorProxy { IsLoft: false };
    }
    internal float GetActorDistanceSquared(ActorProxy actor)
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
