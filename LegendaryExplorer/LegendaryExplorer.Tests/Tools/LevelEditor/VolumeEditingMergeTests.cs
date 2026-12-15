using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class VolumeEditingMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public async Task VolumeReshape_CommitAndUndoCoexistWithRememberedGroupsAndIndividualHides()
    {
        string settings = Path.Combine(Path.GetTempPath(), $"LEX-VolumeHides-{Guid.NewGuid():N}.json");
        try
        {
            using var package = MEPackageHandler.CreateMemoryEmptyPackage("VolumeEditingMerge.pcc", MEGame.LE2);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
                level.WriteBinary(Level.Create(package.Game));
                var file = new OpenLevelFile(editor, package, level);
                editor.OpenFiles.Add(file);
                var volumeExport = LevelLightPreviewTests.Fixture.CreateExport(package, level, "Trigger", "TriggerVolume",
                    [CommonStructs.Vector3Prop(new Vector3(10, 0, 0), "Location"), new BoolProperty(true, "bHidden")]);
                var corners = Enumerable.Range(0, 8).Select(i => new Vector3((i & 1) == 0 ? -128 : 128,
                    (i & 2) == 0 ? -128 : 128, (i & 4) == 0 ? -128 : 128)).ToArray();
                var hull = new StructProperty("KConvexElem", [new ArrayProperty<StructProperty>(
                    corners.Select(p => CommonStructs.Vector3Prop(p, "VertexData")), "VertexData")], "ConvexElems");
                var aggGeom = new StructProperty("KAggregateGeom", [new ArrayProperty<StructProperty>([hull], "ConvexElems")], "BrushAggGeom");
                var component = LevelLightPreviewTests.Fixture.CreateExport(package, volumeExport, "BrushComponent", "BrushComponent",
                    [aggGeom, new BoolProperty(true, "bDisableAllRigidBody")]);
                component.WriteBinary(BrushComponent.Create());
                volumeExport.WriteProperty(new ObjectProperty(component, "BrushComponent"));
                var volume = new BrushProxy(editor, volumeExport) { OwningFile = file };
                var otherExport = LevelLightPreviewTests.Fixture.CreateExport(package, level, "Other", "Actor",
                    [CommonStructs.Vector3Prop(new Vector3(30, 0, 0), "Location")]);
                var other = new TestActor(editor, otherExport) { OwningFile = file };
                editor.AddActor(volume);
                editor.AddActor(other);
                var levelData = level.GetBinaryData<Level>();
                levelData.Actors.Add(volumeExport.UIndex);
                levelData.Actors.Add(otherExport.UIndex);
                level.WriteBinary(levelData);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(volume), "Game-hidden volumes must still be displayed by their category.");

                ((IActorEditorContext)editor).Select([volume, other]);
                editor.GroupSelectedActorsCommand.Execute(null);
                var group = editor.ActiveTransformGroup;
                var beforeTransform = volume.SnapshotTransform();
                editor.NumericTransformActor.Location += Vector3.UnitX;
                Assert.AreEqual(beforeTransform.Location + Vector3.UnitX, volume.Location);
                editor.Undo();
                Assert.AreEqual(beforeTransform, volume.SnapshotTransform());

                editor.SelectedActor = volume;
                Assert.IsTrue(editor.CanEditVolumeShape, editor.VolumeShapeRefusal);
                editor.IsEditingVolumeShape = true;
                Assert.AreSame(volume, editor.RenderContext.VolumeGizmo.Attach);
                var beforeShape = volume.Shape;
                var piece = beforeShape.Pieces.Single();
                var moved = piece.Moved(piece.Points.Select((point, index) => (point, index))
                    .Where(pair => pair.point.X > 0).ToDictionary(pair => pair.index, pair => pair.point + new Vector3(64, 0, 0)));
                Assert.IsNotNull(moved);
                var afterShape = beforeShape.With(0, moved);
                volume.RestoreShape(afterShape);
                editor.RenderContext.VolumeGizmo.OnEditComplete(volume, beforeShape, afterShape, "Reshape volume");
                Assert.IsTrue(volume.IsShapeDirty);
                Assert.IsFalse(volume.IsTransformDirty, "This commit must exercise a shape-only edit.");
                editor.Undo();
                Assert.AreSame(beforeShape, volume.Shape);
                editor.Redo();
                Assert.AreSame(afterShape, volume.Shape);

                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsFalse(editor.RenderContext.IsActorVisible(volume));
                Assert.IsTrue(new EditorActorVisibility(settings).IsHidden(volume.IndividualVisibilityKey));
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(volume));
                file.SetReadOnlyDirect(true);
                Assert.IsFalse(editor.CanEditVolumeShape);
                file.SetReadOnlyDirect(false);

                ActorCommit.Commit([file]);
                Assert.IsFalse(volume.IsShapeDirty);
                var saved = VolumeShape.Read(component.GetProperty<StructProperty>("BrushAggGeom"));
                Assert.AreEqual(192f, saved.Pieces.SelectMany(part => part.Points).Max(point => point.X), .01f);
                editor.ReselectGroupCommand.Execute(null);
                Assert.AreSame(group, editor.ActiveTransformGroup);
                Assert.AreEqual(2, editor.SelectionCount);
                Assert.IsFalse(editor.IsEditingVolumeShape, "Selecting the full group must leave point-editing mode.");
                Assert.AreSame(other, editor.NumericTransformActor);
                return Task.CompletedTask;
            }).WaitAsync(TimeSpan.FromSeconds(30));
        }
        finally { File.Delete(settings); }
    }

    private sealed class TestActor(IActorEditorContext editor, ExportEntry export) : ActorProxy(editor, export);
}
