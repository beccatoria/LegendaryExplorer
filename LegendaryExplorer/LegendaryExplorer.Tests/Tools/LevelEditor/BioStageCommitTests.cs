using System;
using System.Numerics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class BioStageCommitTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void FailedCommit_RestoresStageAssetAndKeepsMarkerEditForRetry()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StageRollback.pcc", MEGame.LE2);
        var context = new Context();
        var levelExport = Create(package, null, "PersistentLevel", "Level", []);
        levelExport.WriteBinary(Level.Create(package.Game));
        using var file = new OpenLevelFile(null, package, levelExport);
        var stageExport = Create(package, levelExport, "Stage", "BioStage", []);
        var meshExport = Create(package, null, "StageMesh", "SkeletalMesh", []);
        var originalMaterial = Create(package, null, "OriginalStageMaterial", "Material", []);
        var chosenMaterial = Create(package, null, "ChosenStageMaterial", "Material",
            [new BoolProperty(true, "bUsedWithSkeletalMesh"), new BoolProperty(false, "bUsedWithDecals"),
             new BoolProperty(false, "bUsedWithFogVolumes"), new BoolProperty(false, "bUsedAsSpecialEngineMaterial")]);
        var skeleton = SkeletalMesh.Create();
        skeleton.Materials = [originalMaterial.UIndex];
        skeleton.RefSkeleton = [new MeshBone { Name = "node1", Orientation = Quaternion.Identity, Position = new Vector3(1, 2, 3), ParentIndex = -1 }];
        meshExport.WriteBinary(skeleton);
        var component = Create(package, stageExport, "StageComponent", "SkeletalMeshComponent", [new ObjectProperty(meshExport, "SkeletalMesh")]);
        stageExport.WriteProperty(new ObjectProperty(component, "Mesh"));
        var stage = new BioStageActorProxy(context, stageExport) { OwningFile = file };
        file.Actors.Add(stage);
        var failureExport = Create(package, levelExport, "Failure", "Actor", []);
        var failure = new FailingActor(context, failureExport) { OwningFile = file, Location = Vector3.One };
        file.Actors.Add(failure);
        var level = levelExport.GetBinaryData<Level>();
        level.Actors.Add(stageExport.UIndex);
        level.Actors.Add(failureExport.UIndex);
        levelExport.WriteBinary(level);
        Assert.HasCount(1, stage.StageMarkers);
        stage.StageMarkers[0].XPos = 42;
        Assert.IsTrue(stage.MeshComponent.CanChooseMaterials);
        Assert.HasCount(1, stage.MeshComponent.MaterialSlots);
        stage.MeshComponent.ChooseMaterial(0, AssetReference.To(chosenMaterial));
        Assert.AreEqual(42f, stage.StageMarkers[0].XPos, "Refreshing materials must preserve pending marker edits.");
        Assert.AreEqual(1f, meshExport.GetBinaryData<SkeletalMesh>().RefSkeleton[0].Position.X);

        try
        {
            ActorCommit.Commit([file]);
            Assert.Fail("The second actor should fail after the stage writes its asset.");
        }
        catch (InvalidOperationException exception)
        {
            Assert.AreEqual("Deliberate write failure", exception.Message);
        }

        Assert.AreEqual(1f, meshExport.GetBinaryData<SkeletalMesh>().RefSkeleton[0].Position.X);
        Assert.AreEqual(42f, stage.StageMarkers[0].XPos);
        Assert.IsTrue(stage.IsDirty, "The failed transaction must keep the pending marker edit.");
        Assert.IsNull(component.GetProperty<ArrayProperty<ObjectProperty>>("Materials"), "The failed commit must roll back the material override too.");
        Assert.IsTrue(stage.MeshComponent.HasChosenMaterials);
        Assert.AreSame(package, stage.StageMarkersPackage);
        file.Actors.Remove(failure);
        failure.Dispose();

        ActorCommit.Commit([file]);

        Assert.AreEqual(42f, meshExport.GetBinaryData<SkeletalMesh>().RefSkeleton[0].Position.X);
        Assert.AreEqual(chosenMaterial.UIndex, component.GetProperty<ArrayProperty<ObjectProperty>>("Materials")[0].Value);
        Assert.IsFalse(stage.MeshComponent.HasChosenMaterials);
        Assert.IsFalse(stage.IsDirty);
        Assert.IsNull(stage.StageMarkersPackage);
        context.RenderContext.UnloadLevel();
    }

    [TestMethod]
    public void SkeletonRefresh_RebindsMarkersByNameAndRefusesMissingPendingBones()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StageRefresh.pcc", MEGame.LE2);
        var context = new Context();
        var levelExport = Create(package, null, "PersistentLevel", "Level", []);
        levelExport.WriteBinary(Level.Create(package.Game));
        using var file = new OpenLevelFile(null, package, levelExport);
        var stageExport = Create(package, levelExport, "Stage", "BioStage", []);
        var meshExport = Create(package, null, "StageMesh", "SkeletalMesh", []);
        var skeleton = SkeletalMesh.Create();
        skeleton.RefSkeleton = [Bone("node1"), Bone("cam1")];
        meshExport.WriteBinary(skeleton);
        var component = Create(package, stageExport, "StageComponent", "SkeletalMeshComponent", [new ObjectProperty(meshExport, "SkeletalMesh")]);
        stageExport.WriteProperty(new ObjectProperty(component, "Mesh"));
        var stage = new BioStageActorProxy(context, stageExport) { OwningFile = file };
        file.Actors.Add(stage);
        context.RenderContext.LoadActors([stage]);
        var node = stage.StageMarkers.Single(marker => marker.BoneName == "node1");
        var removedCamera = stage.StageMarkers.Single(marker => marker.BoneName == "cam1");
        var hitActor = typeof(LevelEditorRenderContext).GetMethod("HitActor", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.AreSame(stage, hitActor.Invoke(null, [node]), "The shared mouse/controller hit routing must recognize stage nodes.");
        Assert.AreSame(stage, hitActor.Invoke(null, [removedCamera]), "Stage camera markers must remain selectable too.");
        int nodeHit = node.HitID;
        context.RenderContext.SelectedBioStageMarker = removedCamera;
        node.XPos = 42;

        skeleton.RefSkeleton = [Bone("node2"), Bone("node1")];
        meshExport.WriteBinary(skeleton);
        Assert.IsTrue(stage.TryRefreshPreview(package, [meshExport.UIndex], force: true));

        Assert.AreSame(node, stage.StageMarkers.Single(marker => marker.BoneName == "node1"));
        Assert.AreEqual(1, node.BoneIndex);
        Assert.AreEqual(42f, node.XPos);
        Assert.AreEqual(nodeHit, node.HitID);
        Assert.IsTrue(context.RenderContext.TryGetHitProxy(nodeHit, out var picked));
        Assert.AreSame(node, picked);
        var added = stage.StageMarkers.Single(marker => marker.BoneName == "node2");
        Assert.IsTrue(context.RenderContext.TryGetHitProxy(added.HitID, out picked));
        Assert.AreSame(added, picked);
        Assert.IsFalse(context.RenderContext.TryGetHitProxy(removedCamera.HitID, out picked) && ReferenceEquals(picked, removedCamera));
        Assert.IsNull(context.RenderContext.SelectedBioStageMarker);
        Assert.IsTrue(stage.IsDirty);

        skeleton.RefSkeleton = [Bone("node2")];
        meshExport.WriteBinary(skeleton);
        Assert.IsTrue(stage.TryRefreshPreview(package, [meshExport.UIndex], force: true));
        try
        {
            stage.CommitChanges();
            Assert.Fail("A removed bone's pending transform must not be silently discarded.");
        }
        catch (InvalidOperationException exception)
        {
            StringAssert.Contains(exception.Message, "node1");
        }
        Assert.IsTrue(stage.IsDirty);
        Assert.HasCount(1, meshExport.GetBinaryData<SkeletalMesh>().RefSkeleton);
        context.RenderContext.UnloadLevel();
    }

    private static MeshBone Bone(string name) => new() { Name = name, Orientation = Quaternion.Identity, ParentIndex = -1 };

    [TestMethod]
    public void SharedStageMesh_CommitCombinesViewsAndKeepsFreshUntouchedBones()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("SharedStageMesh.pcc", MEGame.LE2);
        var context = new Context();
        var levelExport = Create(package, null, "PersistentLevel", "Level", []);
        levelExport.WriteBinary(Level.Create(package.Game));
        using var file = new OpenLevelFile(null, package, levelExport);
        var meshExport = Create(package, null, "StageMesh", "SkeletalMesh", []);
        var skeleton = SkeletalMesh.Create();
        skeleton.RefSkeleton = [Bone("node1"), Bone("node2"), Bone("node3")];
        meshExport.WriteBinary(skeleton);
        BioStageActorProxy AddStage(string name)
        {
            var export = Create(package, levelExport, name, "BioStage", []);
            var component = Create(package, export, "StageComponent", "SkeletalMeshComponent", [new ObjectProperty(meshExport, "SkeletalMesh")]);
            export.WriteProperty(new ObjectProperty(component, "Mesh"));
            var stage = new BioStageActorProxy(context, export) { OwningFile = file };
            file.Actors.Add(stage);
            return stage;
        }
        var first = AddStage("FirstStage");
        var second = AddStage("SecondStage");
        var level = levelExport.GetBinaryData<Level>();
        level.Actors.Add(first.Export.UIndex);
        level.Actors.Add(second.Export.UIndex);
        levelExport.WriteBinary(level);
        first.StageMarkers.Single(marker => marker.BoneName == "node1").XPos = 42;
        second.StageMarkers.Single(marker => marker.BoneName == "node2").YPos = 77;
        skeleton.RefSkeleton[2].Position = new Vector3(0, 0, 99);
        meshExport.WriteBinary(skeleton);

        ActorCommit.Commit([file]);

        var committed = meshExport.GetBinaryData<SkeletalMesh>();
        Assert.AreEqual(42f, committed.RefSkeleton[0].Position.X);
        Assert.AreEqual(77f, committed.RefSkeleton[1].Position.Y);
        Assert.AreEqual(99f, committed.RefSkeleton[2].Position.Z);
        Assert.IsFalse(first.IsDirty);
        Assert.IsFalse(second.IsDirty);

        // The live preview has not refreshed: commit still has to check the actual asset's latest bone names.
        first.StageMarkers.Single(marker => marker.BoneName == "node1").XPos = 43;
        committed.RefSkeleton = [.. committed.RefSkeleton.Skip(1)];
        meshExport.WriteBinary(committed);
        try
        {
            first.CommitChanges();
            Assert.Fail("The asset's latest bytes no longer contain the pending marker.");
        }
        catch (InvalidOperationException exception)
        {
            StringAssert.Contains(exception.Message, "node1");
        }
        Assert.IsTrue(first.IsDirty);
        context.RenderContext.UnloadLevel();
    }

    private static ExportEntry Create(IMEPackage package, IEntry parent, string name, string className, PropertyCollection properties)
        => LevelLightPreviewTests.Fixture.CreateExport(package, parent, name, className, properties);

    [TestMethod]
    public void AttachmentBoneLookup_UsesBioStageMarkerEditsAndMeshOrigin()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StageAttachmentBones.pcc", MEGame.LE2);
        var context = new Context();
        using var cache = context.RenderContext.PackageCache;
        var levelExport = Create(package, null, "PersistentLevel", "Level", []);
        levelExport.WriteBinary(Level.Create(package.Game));
        using var file = new OpenLevelFile(null, package, levelExport);
        var stageExport = Create(package, levelExport, "Stage", "BioStage", []);
        var meshExport = Create(package, null, "StageMesh", "SkeletalMesh", []);
        var skeleton = SkeletalMesh.Create();
        skeleton.Origin = new Vector3(5, 0, 0);
        skeleton.RotOrigin = new Rotator(0, 16384, 0);
        skeleton.RefSkeleton = [new MeshBone { Name = "cam1", Position = new Vector3(1, 2, 3), Orientation = Quaternion.Identity, ParentIndex = -1 }];
        meshExport.WriteBinary(skeleton);
        var component = Create(package, stageExport, "StageComponent", "SkeletalMeshComponent", [new ObjectProperty(meshExport, "SkeletalMesh")]);
        stageExport.WriteProperty(new ObjectProperty(component, "Mesh"));
        var stage = new BioStageActorProxy(context, stageExport) { OwningFile = file };
        file.Actors.Add(stage);
        context.RenderContext.LoadActors([stage]);
        Assert.AreEqual("cam1", stage.MeshComponent.Bones.Single().Name);
        var marker = stage.StageMarkers.Single();
        Assert.IsTrue(marker.IsCamera);
        marker.XPos = 42;
        var meshSpace = Matrix4x4.CreateTranslation(skeleton.Origin)
            * ActorUtils.ComposeLocalToWorld(Vector3.Zero, skeleton.RotOrigin, Vector3.One);
        var expected = Vector3.Transform(new Vector3(42, 2, 3), meshSpace);
        Assert.IsLessThan(.001f, Vector3.Distance(expected, stage.MeshComponent.BoneToActor("cam1").Value.Translation));
        Assert.IsLessThan(.001f, Vector3.Distance(expected, stage.MeshComponent.BoneLocation("cam1").Value));
        var level = levelExport.GetBinaryData<Level>();
        level.Actors.Add(stageExport.UIndex);
        levelExport.WriteBinary(level);
        ActorCommit.Commit([file]);
        Assert.AreEqual(42f, meshExport.GetBinaryData<SkeletalMesh>().RefSkeleton.Single().Position.X);
        Assert.IsFalse(stage.IsDirty);
        context.RenderContext.UnloadLevel();
    }

    private sealed class Context : IActorEditorContext
    {
        public LevelEditorRenderContext RenderContext { get; } = new();
        public bool IsApplyingUndoRedo => true;
    }

    private sealed class FailingActor(IActorEditorContext context, ExportEntry export) : ActorProxy(context, export)
    {
        public override void CommitChanges(PackageCache packageCache = null) => throw new InvalidOperationException("Deliberate write failure");
    }
}
