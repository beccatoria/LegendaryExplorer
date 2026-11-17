using LegendaryExplorer.Misc;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace LegendaryExplorer.Tools.LevelEditor;
public sealed class BioStageOverlayMarker : NotifyPropertyChangedBase, IHitProxy
{
    internal BioStageActorProxy Owner { get; }
    public int BoneIndex { get; internal set; }
    public string BoneName { get; }
    public bool IsCamera { get; }
    public int SequenceNumber { get; internal set; }
    public int OverlayNumber { get; internal set; }
    public string MarkerCategoryText => IsCamera ? "Camera" : "Node";
    public string DisplayLabel => $"{MarkerCategoryText} {SequenceNumber}: {BoneName}";
    internal Matrix4x4 ComponentSpaceTransform;

    public int HitID { get; set; }
    public int HitPriority => IHitProxy.UIPriority;

    public float XPos
    {
        get => Owner.GetMarkerLocalPosition(this).X;
        set => Owner.SetMarkerLocalPosition(this, Owner.GetMarkerLocalPosition(this) with { X = value });
    }

    public float YPos
    {
        get => Owner.GetMarkerLocalPosition(this).Y;
        set => Owner.SetMarkerLocalPosition(this, Owner.GetMarkerLocalPosition(this) with { Y = value });
    }

    public float ZPos
    {
        get => Owner.GetMarkerLocalPosition(this).Z;
        set => Owner.SetMarkerLocalPosition(this, Owner.GetMarkerLocalPosition(this) with { Z = value });
    }

    public float PitchDegrees
    {
        get => Owner.GetMarkerRotator(this).Pitch.UnrealRotationUnitsToDegrees();
        set
        {
            Rotator current = Owner.GetMarkerRotator(this);
            Owner.SetMarkerRotator(this, new Rotator(value.DegreesToUnrealRotationUnits(), current.Yaw, current.Roll));
        }
    }

    public float YawDegrees
    {
        get => Owner.GetMarkerRotator(this).Yaw.UnrealRotationUnitsToDegrees();
        set
        {
            Rotator current = Owner.GetMarkerRotator(this);
            Owner.SetMarkerRotator(this, new Rotator(current.Pitch, value.DegreesToUnrealRotationUnits(), current.Roll));
        }
    }

    public float RollDegrees
    {
        get => Owner.GetMarkerRotator(this).Roll.UnrealRotationUnitsToDegrees();
        set
        {
            Rotator current = Owner.GetMarkerRotator(this);
            Owner.SetMarkerRotator(this, new Rotator(current.Pitch, current.Yaw, value.DegreesToUnrealRotationUnits()));
        }
    }

    internal BioStageOverlayMarker(BioStageActorProxy owner, int boneIndex, string boneName, bool isCamera, int sequenceNumber, int overlayNumber)
    {
        Owner = owner;
        BoneIndex = boneIndex;
        BoneName = boneName;
        IsCamera = isCamera;
        SequenceNumber = sequenceNumber;
        OverlayNumber = overlayNumber;
    }

    internal void NotifyTransformChanged()
    {
        OnPropertyChanged(nameof(DisplayLabel));
        OnPropertyChanged(nameof(SequenceNumber));
        OnPropertyChanged(nameof(OverlayNumber));
        OnPropertyChanged(nameof(XPos));
        OnPropertyChanged(nameof(YPos));
        OnPropertyChanged(nameof(ZPos));
        OnPropertyChanged(nameof(PitchDegrees));
        OnPropertyChanged(nameof(YawDegrees));
        OnPropertyChanged(nameof(RollDegrees));
    }
}

public class BioStageActorProxy : ActorProxy
{
    private static readonly int[] SevenSegmentDigitMasks =
    [
        0b1110111, // 0
        0b0100100, // 1
        0b1011101, // 2
        0b1101101, // 3
        0b0101110, // 4
        0b1101011, // 5
        0b1111011, // 6
        0b0100101, // 7
        0b1111111, // 8
        0b1101111  // 9
    ];

    public SkeletalMeshComponentProxy MeshComponent;
    public StaticMeshComponentProxy StaticMeshComponent;
    public BrushComponentProxy BrushComponent;
    private List<PrimitiveComponentProxy> StageComponents = [];
    private readonly List<BioStageOverlayMarker> _stageMarkers = [];
    private bool _stageMarkersInitialized;
    private bool _stageMarkersDirty;
    private Matrix4x4[] _componentSpaceBoneTransforms = [];
    private readonly Dictionary<string, (Vector3 Position, Quaternion Orientation)> cleanStageBones = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Vector3? Position, Quaternion? Orientation)> stageBoneEdits = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<BioStageOverlayMarker> StageMarkers => _stageMarkers;

    /// <summary>The asset package a marker edit writes, which must participate in the level's commit transaction.</summary>
    internal IMEPackage StageMarkersPackage => _stageMarkersDirty ? MeshComponent?.SkeletalMeshExport?.FileRef : null;

    public BioStageActorProxy(IActorEditorContext context, ExportEntry actorExport) : base(context, actorExport)
    {
        // BioStage implementations vary; try generic actor components first.
        AddComponentArray(context.RenderContext, ref StageComponents, "Components");

        // Many BioStage exports use a direct Mesh -> SkeletalMeshComponent reference.
        // Some also list that same component in Components; retain a single view of it.
        if (Properties.GetProp<ObjectProperty>("Mesh")?.ResolveToEntry(Pcc) is ExportEntry meshExport)
            MeshComponent = Components.OfType<SkeletalMeshComponentProxy>().FirstOrDefault(component => component.Export == meshExport);
        if (MeshComponent is null) AddComponent(context.RenderContext, ref MeshComponent, "Mesh");
        if (MeshComponent is not null)
        {
            MeshComponent.ForceWireframeRender = true;
        }

        // Fallbacks for stage variants that expose explicit component refs.
        if (StageComponents.Count is 0)
        {
            AddComponent(context.RenderContext, ref StaticMeshComponent);
            AddComponent(context.RenderContext, ref BrushComponent);
        }

        MeshComponent ??= Components.OfType<SkeletalMeshComponentProxy>().FirstOrDefault(component => component.RefSkeleton is { Length: > 0 });
        if (MeshComponent is not null)
        {
            MeshComponent.ForceWireframeRender = true;
        }

        BuildStageMarkers();
        CaptureMarkerBaseline();
    }

    public override void CommitChanges(PackageCache packageCache = null)
    {
        SkeletalMesh editedMesh = null;
        if (_stageMarkersDirty)
        {
            if (MeshComponent?.SkeletalMeshExport is not { } meshExport)
                throw new InvalidOperationException("The stage mesh is no longer available. Restore it or discard the pending marker edits before committing.");
            // Several stages can share one mesh. Overlay only this view's edits on the latest asset so the next stage's write keeps them.
            editedMesh = meshExport.GetBinaryData<SkeletalMesh>();
            foreach (var (name, edit) in stageBoneEdits)
            {
                var bone = editedMesh.RefSkeleton.FirstOrDefault(bone => bone.Name.Instanced.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (bone is null)
                    throw new InvalidOperationException($"Stage marker '{name}' no longer exists in the mesh. Restore that bone or discard the pending marker edits before committing.");
                if (edit.Position is { } position) bone.Position = position;
                if (edit.Orientation is { } orientation) bone.Orientation = orientation;
            }
        }
        base.CommitChanges(packageCache);
        if (editedMesh is not null) MeshComponent.SkeletalMeshExport.WriteBinary(editedMesh);
    }

    public override void MarkClean()
    {
        _stageMarkersDirty = false;
        stageBoneEdits.Clear();
        CaptureMarkerBaseline();
        base.MarkClean();
    }

    private void CaptureMarkerBaseline()
    {
        cleanStageBones.Clear();
        foreach (var bone in MeshComponent?.RefSkeleton ?? [])
            cleanStageBones[bone.Name.Instanced] = (bone.Position, bone.Orientation);
    }

    internal override void OnComponentReloaded(SkeletalMeshComponentProxy component)
    {
        base.OnComponentReloaded(component);
        if (component != MeshComponent) return;
        CaptureMarkerBaseline();
        foreach (var bone in component.RefSkeleton ?? [])
        {
            if (!stageBoneEdits.TryGetValue(bone.Name.Instanced, out var edit)) continue;
            if (edit.Position == bone.Position) edit.Position = null;
            if (edit.Orientation == bone.Orientation) edit.Orientation = null;
            RecordMarkerEdit(bone.Name.Instanced, edit);
            if (edit.Position is { } position) bone.Position = position;
            if (edit.Orientation is { } orientation) bone.Orientation = orientation;
        }
        var previous = _stageMarkers.ToArray();
        _stageMarkersInitialized = false;
        BuildStageMarkers();
        Editor?.RenderContext.RefreshStageMarkerHitProxies(this, previous);
        Editor?.OnStageMarkersRefreshed(this);
        UpdateDirty();
    }

    public override string Category => "Cinematics";

    protected override bool HasUncommittedChanges() => _stageMarkersDirty || base.HasUncommittedChanges();

    public override int HitPriority => IHitProxy.WireFramePriority;

    public override void Render(LevelEditorRenderContext context, RenderPass pass)
    {
        base.Render(context, pass);

        if (pass is not (RenderPass.Base or RenderPass.Hair))
        {
            return;
        }

        if (context.IsActorSelected(this))
        {
            RenderStageMarkers(context);
        }

        bool hasRenderableStageGeometry = Components.Any(c => c is BrushComponentProxy or StaticMeshComponentProxy or SkeletalMeshComponentProxy);
        if (hasRenderableStageGeometry)
        {
            return;
        }

        float size = context.Camera.IsOrthographic ? 80f : Math.Clamp(Vector3.Distance(Location, context.Camera.Position) * 0.02f, 50f, 180f);
        float half = size * 0.5f;
        Vector4 color = new(1f, 0.9f, 0.25f, 1f);

        Vector3 p000 = new(-half, -half, -half);
        Vector3 p001 = new(-half, -half, half);
        Vector3 p010 = new(-half, half, -half);
        Vector3 p011 = new(-half, half, half);
        Vector3 p100 = new(half, -half, -half);
        Vector3 p101 = new(half, -half, half);
        Vector3 p110 = new(half, half, -half);
        Vector3 p111 = new(half, half, half);

        Matrix4x4 transform = Matrix4x4.CreateTranslation(Location);
        p000 = Vector3.Transform(p000, transform);
        p001 = Vector3.Transform(p001, transform);
        p010 = Vector3.Transform(p010, transform);
        p011 = Vector3.Transform(p011, transform);
        p100 = Vector3.Transform(p100, transform);
        p101 = Vector3.Transform(p101, transform);
        p110 = Vector3.Transform(p110, transform);
        p111 = Vector3.Transform(p111, transform);

        context.WorldPrimitives.AddLine(p000, p001, color, HitID);
        context.WorldPrimitives.AddLine(p000, p010, color, HitID);
        context.WorldPrimitives.AddLine(p000, p100, color, HitID);
        context.WorldPrimitives.AddLine(p001, p011, color, HitID);
        context.WorldPrimitives.AddLine(p001, p101, color, HitID);
        context.WorldPrimitives.AddLine(p010, p011, color, HitID);
        context.WorldPrimitives.AddLine(p010, p110, color, HitID);
        context.WorldPrimitives.AddLine(p100, p101, color, HitID);
        context.WorldPrimitives.AddLine(p100, p110, color, HitID);
        context.WorldPrimitives.AddLine(p011, p111, color, HitID);
        context.WorldPrimitives.AddLine(p101, p111, color, HitID);
        context.WorldPrimitives.AddLine(p110, p111, color, HitID);
    }

    private void BuildStageMarkers()
    {
        if (_stageMarkersInitialized)
        {
            return;
        }

        _stageMarkersInitialized = true;
        var existing = _stageMarkers.ToDictionary(marker => marker.BoneName, StringComparer.OrdinalIgnoreCase);
        _stageMarkers.Clear();

        if (MeshComponent?.RefSkeleton is not { Length: > 0 })
        {
            return;
        }

        MeshBone[] refSkeleton = MeshComponent.RefSkeleton;
        _componentSpaceBoneTransforms = new Matrix4x4[refSkeleton.Length];
        int nodeSequence = 0;
        int cameraSequence = 0;
        for (int i = 0; i < refSkeleton.Length; i++)
        {
            MeshBone bone = refSkeleton[i];
            string boneName = bone.Name.Instanced;
            bool isCamera = IsStageCameraBoneName(boneName);
            if (!isCamera && !IsStageNodeBoneName(boneName))
            {
                continue;
            }

            int sequenceNumber = isCamera ? ++cameraSequence : ++nodeSequence;
            int overlayNumber = isCamera ? sequenceNumber : ResolveNodeOverlayNumber(boneName, sequenceNumber);
            var marker = existing.GetValueOrDefault(boneName) ?? new BioStageOverlayMarker(this, i, boneName, isCamera, sequenceNumber, overlayNumber);
            marker.BoneIndex = i;
            marker.SequenceNumber = sequenceNumber;
            marker.OverlayNumber = overlayNumber;
            _stageMarkers.Add(marker);
            marker.NotifyTransformChanged();
        }

        UpdateComponentSpaceTransforms();
    }

    private void RenderStageMarkers(LevelEditorRenderContext context)
    {
        if (!context.ShowStageNodes && !context.ShowStageCameras)
        {
            return;
        }

        BuildStageMarkers();
        if (_stageMarkers.Count is 0)
        {
            return;
        }

        UpdateComponentSpaceTransforms();

        Matrix4x4 meshToWorld = MeshComponent?.LocalToWorld ?? LocalToWorld;
        foreach (BioStageOverlayMarker marker in _stageMarkers)
        {
            if (marker.IsCamera && !context.ShowStageCameras)
            {
                continue;
            }

            if (!marker.IsCamera && !context.ShowStageNodes)
            {
                continue;
            }

            Matrix4x4 markerToWorld = marker.ComponentSpaceTransform * meshToWorld;
            Vector3 markerPosition = markerToWorld.Translation;
            float markerSize = context.Camera.IsOrthographic
                ? 18f
                : Math.Clamp(Vector3.Distance(markerPosition, context.Camera.Position) * 0.0065f, 8f, 52f);
            bool isSelectedMarker = ReferenceEquals(context.SelectedBioStageMarker, marker);
            float markerRenderSize = isSelectedMarker ? markerSize * 1.2f : markerSize;

            if (marker.IsCamera)
            {
                RenderCameraMarker(context, marker, markerToWorld, markerPosition, markerRenderSize);
            }
            else
            {
                RenderNodeMarker(context, marker, markerToWorld, markerPosition, markerRenderSize);
            }

            if (isSelectedMarker)
            {
                RenderSelectedMarkerHighlight(context, marker, markerPosition, markerRenderSize);
            }

            RenderMarkerNumber(context, marker, markerToWorld, markerPosition, markerRenderSize, isSelectedMarker);
        }
    }

    private void RenderMarkerNumber(LevelEditorRenderContext context, BioStageOverlayMarker marker, Matrix4x4 markerToWorld, Vector3 markerPosition, float markerSize, bool isSelectedMarker)
    {
        Vector3 upAxis = GetAxis(markerToWorld, Vector3.UnitZ);
        Vector3 rightAxis = context.Camera.CameraRight;
        Vector3 textUp = context.Camera.CameraUp;
        float textScale = markerSize * 0.6f;
        Vector3 anchor = markerPosition + upAxis * (markerSize * 0.9f) + rightAxis * (textScale * 0.15f);

        Vector4 color = isSelectedMarker
            ? new Vector4(1.0f, 0.47f, 0.10f, 1f)
            : marker.IsCamera
                ? new Vector4(1.0f, 0.93f, 0.20f, 1f)
                : new Vector4(1.0f, 1.0f, 1.0f, 1f);

        Vector3 shadowOffset = rightAxis * (textScale * 0.06f) - textUp * (textScale * 0.06f);
        DrawNumber(context, marker.OverlayNumber, anchor + shadowOffset, rightAxis, textUp, textScale * 1.08f, new Vector4(0f, 0f, 0f, 1f), marker.HitID);

        DrawNumber(context, marker.OverlayNumber, anchor, rightAxis, textUp, textScale, color, marker.HitID);
    }

    private static void RenderSelectedMarkerHighlight(LevelEditorRenderContext context, BioStageOverlayMarker marker, Vector3 markerPosition, float markerSize)
    {
        Vector3 right = context.Camera.CameraRight;
        Vector3 up = context.Camera.CameraUp;
        float half = markerSize * 0.9f;
        Vector4 highlightColor = marker.IsCamera
            ? new Vector4(1.0f, 0.78f, 0.22f, 1f)
            : new Vector4(1.0f, 0.56f, 0.15f, 1f);

        Vector3 topLeft = markerPosition + up * half - right * half;
        Vector3 topRight = markerPosition + up * half + right * half;
        Vector3 bottomLeft = markerPosition - up * half - right * half;
        Vector3 bottomRight = markerPosition - up * half + right * half;

        context.WorldPrimitives.AddLine(topLeft, topRight, highlightColor, marker.HitID);
        context.WorldPrimitives.AddLine(topRight, bottomRight, highlightColor, marker.HitID);
        context.WorldPrimitives.AddLine(bottomRight, bottomLeft, highlightColor, marker.HitID);
        context.WorldPrimitives.AddLine(bottomLeft, topLeft, highlightColor, marker.HitID);
    }

    private static void DrawNumber(LevelEditorRenderContext context, int value, Vector3 anchor, Vector3 rightAxis, Vector3 upAxis, float scale, Vector4 color, int hitId)
    {
        string text = Math.Max(0, value).ToString();
        float digitAdvance = scale * 0.85f;
        float centeredOffset = (text.Length - 1) * digitAdvance * 0.5f;
        Vector3 start = anchor - rightAxis * centeredOffset;

        for (int i = 0; i < text.Length; i++)
        {
            if (!char.IsDigit(text[i]))
            {
                continue;
            }

            DrawSevenSegmentDigit(context, text[i] - '0', start + rightAxis * (i * digitAdvance), rightAxis, upAxis, scale, color, hitId);
        }
    }

    private static void DrawSevenSegmentDigit(LevelEditorRenderContext context, int digit, Vector3 origin, Vector3 rightAxis, Vector3 upAxis, float scale, Vector4 color, int hitId)
    {
        if ((uint)digit >= (uint)SevenSegmentDigitMasks.Length)
        {
            return;
        }

        int mask = SevenSegmentDigitMasks[digit];

        Vector2 topLeft = new(-0.30f, 0.50f);
        Vector2 topRight = new(0.30f, 0.50f);
        Vector2 midLeft = new(-0.30f, 0.00f);
        Vector2 midRight = new(0.30f, 0.00f);
        Vector2 bottomLeft = new(-0.30f, -0.50f);
        Vector2 bottomRight = new(0.30f, -0.50f);

        if ((mask & (1 << 0)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, topLeft, topRight, scale, color, hitId);      // top
        if ((mask & (1 << 1)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, topLeft, midLeft, scale, color, hitId);       // upper-left
        if ((mask & (1 << 2)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, topRight, midRight, scale, color, hitId);     // upper-right
        if ((mask & (1 << 3)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, midLeft, midRight, scale, color, hitId);      // middle
        if ((mask & (1 << 4)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, midLeft, bottomLeft, scale, color, hitId);     // lower-left
        if ((mask & (1 << 5)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, midRight, bottomRight, scale, color, hitId);   // lower-right
        if ((mask & (1 << 6)) != 0) DrawGlyphLine(context, origin, rightAxis, upAxis, bottomLeft, bottomRight, scale, color, hitId); // bottom
    }

    private static void DrawGlyphLine(LevelEditorRenderContext context, Vector3 origin, Vector3 rightAxis, Vector3 upAxis, Vector2 a, Vector2 b, float scale, Vector4 color, int hitId)
    {
        Vector3 p1 = origin + rightAxis * (a.X * scale) + upAxis * (a.Y * scale);
        Vector3 p2 = origin + rightAxis * (b.X * scale) + upAxis * (b.Y * scale);
        context.WorldPrimitives.AddLine(p1, p2, color, hitId);
    }

    private void UpdateComponentSpaceTransforms()
    {
        if (MeshComponent?.RefSkeleton is not { Length: > 0 } refSkeleton)
        {
            return;
        }

        if (_componentSpaceBoneTransforms.Length != refSkeleton.Length)
        {
            _componentSpaceBoneTransforms = new Matrix4x4[refSkeleton.Length];
        }

        for (int i = 0; i < refSkeleton.Length; i++)
        {
            MeshBone bone = refSkeleton[i];
            Matrix4x4 localTransform = CreateBoneLocalTransform(bone);
            int parentIndex = bone.ParentIndex;
            if ((uint)parentIndex < (uint)i)
            {
                _componentSpaceBoneTransforms[i] = localTransform * _componentSpaceBoneTransforms[parentIndex];
            }
            else
            {
                _componentSpaceBoneTransforms[i] = localTransform;
            }
        }

        foreach (BioStageOverlayMarker marker in _stageMarkers)
        {
            if ((uint)marker.BoneIndex < (uint)_componentSpaceBoneTransforms.Length)
            {
                marker.ComponentSpaceTransform = _componentSpaceBoneTransforms[marker.BoneIndex];
            }
        }
    }

    internal Vector3 GetMarkerLocalPosition(BioStageOverlayMarker marker)
    {
        if (MeshComponent?.RefSkeleton is not { Length: > 0 } refSkeleton || (uint)marker.BoneIndex >= (uint)refSkeleton.Length)
        {
            return Vector3.Zero;
        }

        return refSkeleton[marker.BoneIndex].Position;
    }

    internal Rotator GetMarkerRotator(BioStageOverlayMarker marker)
    {
        if (MeshComponent?.RefSkeleton is not { Length: > 0 } refSkeleton || (uint)marker.BoneIndex >= (uint)refSkeleton.Length)
        {
            return new Rotator(0, 0, 0);
        }

        Quaternion orientation = refSkeleton[marker.BoneIndex].Orientation;
        if (orientation.LengthSquared() <= 0.0001f)
        {
            orientation = Quaternion.Identity;
        }
        else
        {
            orientation = Quaternion.Normalize(orientation);
        }

        return Rotator.FromQuaternion(orientation);
    }

    internal void SetMarkerLocalPosition(BioStageOverlayMarker marker, Vector3 newPosition)
    {
        if (IsReadOnly || MeshComponent?.RefSkeleton is not { Length: > 0 } refSkeleton || (uint)marker.BoneIndex >= (uint)refSkeleton.Length)
        {
            return;
        }

        MeshBone bone = refSkeleton[marker.BoneIndex];
        if (bone.Position == newPosition)
        {
            return;
        }

        bone.Position = newPosition;
        var edit = stageBoneEdits.GetValueOrDefault(marker.BoneName);
        edit.Position = cleanStageBones.TryGetValue(marker.BoneName, out var clean) && clean.Position == newPosition ? null : newPosition;
        RecordMarkerEdit(marker.BoneName, edit);
        UpdateDirty();
        UpdateComponentSpaceTransforms();
        marker.NotifyTransformChanged();
    }

    internal void SetMarkerRotator(BioStageOverlayMarker marker, Rotator rotator)
    {
        if (IsReadOnly || MeshComponent?.RefSkeleton is not { Length: > 0 } refSkeleton || (uint)marker.BoneIndex >= (uint)refSkeleton.Length)
        {
            return;
        }

        MeshBone bone = refSkeleton[marker.BoneIndex];
        Quaternion newOrientation = Quaternion.Normalize(rotator.ToQuaternion());
        if (bone.Orientation == newOrientation)
        {
            return;
        }

        bone.Orientation = newOrientation;
        var edit = stageBoneEdits.GetValueOrDefault(marker.BoneName);
        edit.Orientation = cleanStageBones.TryGetValue(marker.BoneName, out var clean) && clean.Orientation == newOrientation ? null : newOrientation;
        RecordMarkerEdit(marker.BoneName, edit);
        UpdateDirty();
        UpdateComponentSpaceTransforms();
        marker.NotifyTransformChanged();
    }

    private void RecordMarkerEdit(string name, (Vector3? Position, Quaternion? Orientation) edit)
    {
        if (edit.Position is null && edit.Orientation is null) stageBoneEdits.Remove(name);
        else stageBoneEdits[name] = edit;
        _stageMarkersDirty = stageBoneEdits.Count > 0;
    }

    private void RenderNodeMarker(LevelEditorRenderContext context, BioStageOverlayMarker marker, Matrix4x4 markerToWorld, Vector3 markerPosition, float markerSize)
    {
        Vector4 nodeColor = new(0.23f, 0.90f, 0.43f, 1f);
        float half = markerSize * 0.5f;
        Vector3 xAxis = GetAxis(markerToWorld, Vector3.UnitX);
        Vector3 yAxis = GetAxis(markerToWorld, Vector3.UnitY);
        Vector3 zAxis = GetAxis(markerToWorld, Vector3.UnitZ);

        context.WorldPrimitives.AddLine(markerPosition - xAxis * half, markerPosition + xAxis * half, nodeColor, marker.HitID);
        context.WorldPrimitives.AddLine(markerPosition - yAxis * half, markerPosition + yAxis * half, nodeColor, marker.HitID);
        context.WorldPrimitives.AddLine(markerPosition - zAxis * half, markerPosition + zAxis * half, nodeColor, marker.HitID);
    }

    private void RenderCameraMarker(LevelEditorRenderContext context, BioStageOverlayMarker marker, Matrix4x4 markerToWorld, Vector3 markerPosition, float markerSize)
    {
        Vector4 cameraColor = new(0.30f, 0.62f, 1f, 1f);
        Vector3 forward = GetAxis(markerToWorld, Vector3.UnitX);
        Vector3 right = GetAxis(markerToWorld, Vector3.UnitY);
        Vector3 up = GetAxis(markerToWorld, Vector3.UnitZ);

        float nearDistance = markerSize * 0.8f;
        float farDistance = markerSize * 2.0f;
        float nearHalfWidth = markerSize * 0.35f;
        float nearHalfHeight = markerSize * 0.26f;
        float farHalfWidth = markerSize * 0.85f;
        float farHalfHeight = markerSize * 0.62f;

        Vector3 nearCenter = markerPosition + forward * nearDistance;
        Vector3 farCenter = markerPosition + forward * farDistance;

        Vector3 nearTopLeft = nearCenter + up * nearHalfHeight - right * nearHalfWidth;
        Vector3 nearTopRight = nearCenter + up * nearHalfHeight + right * nearHalfWidth;
        Vector3 nearBottomLeft = nearCenter - up * nearHalfHeight - right * nearHalfWidth;
        Vector3 nearBottomRight = nearCenter - up * nearHalfHeight + right * nearHalfWidth;

        Vector3 farTopLeft = farCenter + up * farHalfHeight - right * farHalfWidth;
        Vector3 farTopRight = farCenter + up * farHalfHeight + right * farHalfWidth;
        Vector3 farBottomLeft = farCenter - up * farHalfHeight - right * farHalfWidth;
        Vector3 farBottomRight = farCenter - up * farHalfHeight + right * farHalfWidth;

        // Camera body
        context.WorldPrimitives.AddLine(markerPosition, nearCenter, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(markerPosition, nearTopLeft, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(markerPosition, nearTopRight, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(markerPosition, nearBottomLeft, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(markerPosition, nearBottomRight, cameraColor, marker.HitID);

        // Near plane
        context.WorldPrimitives.AddLine(nearTopLeft, nearTopRight, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(nearTopRight, nearBottomRight, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(nearBottomRight, nearBottomLeft, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(nearBottomLeft, nearTopLeft, cameraColor, marker.HitID);

        // Frustum edges
        context.WorldPrimitives.AddLine(nearTopLeft, farTopLeft, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(nearTopRight, farTopRight, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(nearBottomLeft, farBottomLeft, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(nearBottomRight, farBottomRight, cameraColor, marker.HitID);

        // Far plane
        context.WorldPrimitives.AddLine(farTopLeft, farTopRight, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(farTopRight, farBottomRight, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(farBottomRight, farBottomLeft, cameraColor, marker.HitID);
        context.WorldPrimitives.AddLine(farBottomLeft, farTopLeft, cameraColor, marker.HitID);

        // Direction and up indicator
        context.WorldPrimitives.AddLine(markerPosition, farCenter, cameraColor, marker.HitID);
        Vector3 farTopCenter = farCenter + up * farHalfHeight;
        context.WorldPrimitives.AddLine(farTopCenter, farTopCenter + up * (markerSize * 0.45f), cameraColor, marker.HitID);
    }

    private static Matrix4x4 CreateBoneLocalTransform(MeshBone bone)
    {
        Quaternion orientation = bone.Orientation;
        if (orientation.LengthSquared() <= 0.0001f)
        {
            orientation = Quaternion.Identity;
        }
        else
        {
            orientation = Quaternion.Normalize(orientation);
        }

        return Matrix4x4.CreateFromQuaternion(orientation) * Matrix4x4.CreateTranslation(bone.Position);
    }

    private static bool IsStageNodeBoneName(string name)
    {
        return name.Contains("node", StringComparison.OrdinalIgnoreCase);
    }

    private static int ResolveNodeOverlayNumber(string boneName, int fallback)
    {
        int index = 0;
        while (index < boneName.Length)
        {
            if (!char.IsDigit(boneName[index]))
            {
                index++;
                continue;
            }

            int start = index;
            while (index < boneName.Length && char.IsDigit(boneName[index]))
            {
                index++;
            }

            if (int.TryParse(boneName.AsSpan(start, index - start), out int parsed))
            {
                return parsed;
            }
        }

        return fallback;
    }

    private static bool IsStageCameraBoneName(string name)
    {
        return name.StartsWith("cam", StringComparison.OrdinalIgnoreCase)
            || name.Contains("camera", StringComparison.OrdinalIgnoreCase);
    }

    private static Vector3 GetAxis(Matrix4x4 transform, Vector3 fallback)
    {
        Vector3 axis = Vector3.TransformNormal(fallback, transform);
        if (axis.LengthSquared() <= 0.0001f)
        {
            return fallback;
        }

        return Vector3.Normalize(axis);
    }
}
