using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.SharpDX;
using LegendaryExplorerCore.Unreal.BinaryConverters;

namespace LegendaryExplorer.Tools.LevelEditor;
public static class GroupTransformEdit
{
    public static TransformBatchAction Apply(ActorProxy lead, IEnumerable<ActorProxy> members,
        Func<ActorProxy, bool> isAvailable, TransformSnapshot before, TransformSnapshot after, string description,
        IReadOnlyDictionary<ActorProxy, TransformSnapshot> startingTransforms = null)
    {
        bool locationChanged = before.Location != after.Location;
        bool rotationChanged = before.Rotation != after.Rotation;
        Matrix4x4 rotationDelta = Matrix4x4.Identity;
        if (rotationChanged && Matrix4x4.Invert(before.Rotation.ToRotationMatrix(), out Matrix4x4 inverse))
        {
            rotationDelta = inverse * after.Rotation.ToRotationMatrix();
        }

        var entries = new List<(ActorProxy Actor, TransformSnapshot Before, TransformSnapshot After)>
        {
            (lead, before, after)
        };
        var visited = new HashSet<ActorProxy> { lead };
        foreach (ActorProxy member in members)
        {
            if (member is null || !visited.Add(member) || member.IsReadOnly || !isAvailable(member)) continue;
            TransformSnapshot memberBefore = startingTransforms is not null
                ? startingTransforms[member] : member.SnapshotTransform();
            Vector3 location = memberBefore.Location;
            if (rotationChanged)
            {
                location = before.Location + Vector3.Transform(location - before.Location, rotationDelta);
            }
            if (locationChanged) location += after.Location - before.Location;
            var memberAfter = new TransformSnapshot(
                location,
                rotationChanged ? (memberBefore.Rotation.ToRotationMatrix() * rotationDelta).GetRotator() : memberBefore.Rotation,
                before.DrawScale != after.DrawScale ? ApplyScaleDelta(memberBefore.DrawScale, before.DrawScale, after.DrawScale) : memberBefore.DrawScale,
                before.DrawScale3D != after.DrawScale3D ? new Vector3(
                    ApplyScaleDelta(memberBefore.DrawScale3D.X, before.DrawScale3D.X, after.DrawScale3D.X),
                    ApplyScaleDelta(memberBefore.DrawScale3D.Y, before.DrawScale3D.Y, after.DrawScale3D.Y),
                    ApplyScaleDelta(memberBefore.DrawScale3D.Z, before.DrawScale3D.Z, after.DrawScale3D.Z)) : memberBefore.DrawScale3D);
            if (!member.SnapshotTransform().Equals(memberAfter))
            {
                member.RestoreTransform(memberAfter);
            }
            if (!memberBefore.Equals(memberAfter))
            {
                entries.Add((member, memberBefore, member.SnapshotTransform()));
            }
        }
        return new TransformBatchAction(entries, description);
    }

    private static float ApplyScaleDelta(float value, float before, float after)
    {
        if (before != 0f)
        {
            float factor = after / before;
            if (!float.IsNaN(factor) && !float.IsInfinity(factor)) return value * factor;
        }
        return value + after - before;
    }
}

public sealed class GroupTransformDrag
{
    private readonly ActorProxy _pivot;
    private readonly TransformSnapshot _before;
    private readonly Dictionary<ActorProxy, TransformSnapshot> _startingTransforms;
    private readonly Func<ActorProxy, bool> _isAvailable;

    public GroupTransformDrag(ActorProxy pivot, IEnumerable<ActorProxy> members, Func<ActorProxy, bool> isAvailable)
    {
        _pivot = pivot;
        _before = pivot.SnapshotTransform();
        _isAvailable = isAvailable;
        _startingTransforms = members.Where(actor => actor is not null && !actor.IsReadOnly && isAvailable(actor))
            .Distinct().ToDictionary(actor => actor, actor => actor.SnapshotTransform());
    }

    public TransformBatchAction Update(TransformSnapshot after, string description)
        => GroupTransformEdit.Apply(_pivot, _startingTransforms.Keys, _isAvailable, _before, after,
            description, _startingTransforms);
}

public class TransformBatchAction : IUndoAction
{
    private readonly IReadOnlyList<(ActorRef Reference, TransformSnapshot Before, TransformSnapshot After)> _entries;

    public string Description { get; }
    public bool IsOrphaned => _entries.Any(entry => entry.Reference.IsOrphaned);
    public IEnumerable<AssetReference> Assets => [];
    public IReadOnlyCollection<ActorId> Subjects => _entries.Select(entry => entry.Reference.Id).ToArray();

    public TransformBatchAction(IReadOnlyList<(ActorProxy Actor, TransformSnapshot Before, TransformSnapshot After)> entries, string description)
    {
        _entries = entries.Select(entry => (new ActorRef(entry.Actor), entry.Before, entry.After)).ToArray();
        Description = description;
    }

    public void Undo()
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            entry.Reference.View.RestoreTransform(entry.Before);
        }
    }

    public void Redo()
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            entry.Reference.View.RestoreTransform(entry.After);
        }
    }
}
