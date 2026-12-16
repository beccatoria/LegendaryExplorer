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
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class AttachmentMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public async Task AttachmentPickingAndRecursiveSelection_KeepRememberedGroupNumbersAndPersistentHides()
    {
        string settings = Path.Combine(Path.GetTempPath(), $"LEX-AttachmentHides-{Guid.NewGuid():N}.json");
        try
        {
            using var package = MEPackageHandler.CreateMemoryEmptyPackage("AttachmentGroups.pcc", MEGame.LE2);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                var (_, root, child, grandchild, other) = Populate(editor, package);
                var starts = new[] { root, child, grandchild }.Select(actor => actor.SnapshotTransform()).ToArray();
                ((IActorEditorContext)editor).Select([child, grandchild, root]);
                editor.GroupSelectedActorsCommand.Execute(null);
                var group = editor.ActiveTransformGroup;

                editor.SelectedActor = root;
                editor.IsPickingAttached = true;
                Assert.IsTrue(editor.IsPickingActors);
                Assert.IsNull(editor.RenderContext.Picker.Refusal(child));
                editor.RenderContext.Picker.Pick(child);
                Assert.AreSame(child, editor.SelectedAttachment.Attached.Single());
                Assert.AreSame(root, editor.SelectedActor, "Picking an attached actor must preserve the current selection.");
                editor.EndActorPicking();
                grandchild.EditAttachment(grandchild.Attachment.To(child));
                Assert.AreSame(root, child.Base);
                Assert.AreSame(child, grandchild.Base);
                Assert.AreEqual(starts[1], child.SnapshotTransform(), "Attaching must leave the actor where it was placed.");
                StringAssert.Contains(ActorAttachment.Refusal(root, grandchild), "can't be the other way round");

                editor.SelectAllAttached();
                CollectionAssert.AreEqual(new[] { child, grandchild, root }, editor.SelectedActors.ToArray());
                Assert.AreSame(root, editor.RenderContext.TransformWidget.PivotActor);
                Assert.AreSame(root, editor.NumericTransformActor);
                Assert.AreSame(group, editor.ActiveTransformGroup);
                editor.NumericTransformActor.Location += new Vector3(5, 0, 0);
                Assert.AreEqual(starts[0].Location + new Vector3(5, 0, 0), root.Location);
                Assert.AreEqual(starts[1].Location + new Vector3(5, 0, 0), child.Location);
                Assert.AreEqual(starts[2].Location + new Vector3(5, 0, 0), grandchild.Location);
                editor.Undo();
                Assert.AreEqual(starts[1], child.SnapshotTransform());

                editor.SelectedActor = root;
                root.Location += Vector3.UnitY;
                Assert.AreEqual(starts[1], child.SnapshotTransform(), "Moving only a base follows upstream's editor behaviour.");
                editor.Undo();
                editor.SelectAllAttached();
                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                var restored = new EditorActorVisibility(settings);
                foreach (var actor in new[] { root, child, grandchild })
                {
                    Assert.IsFalse(editor.RenderContext.IsActorVisible(actor));
                    Assert.IsTrue(restored.IsHidden(actor.IndividualVisibilityKey));
                }
                editor.SelectedActor = other;
                editor.ReselectGroupCommand.Execute(null);
                Assert.AreSame(group, editor.ActiveTransformGroup);
                Assert.AreSame(root, editor.NumericTransformActor);
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(child));

                editor.UndoCommand.Execute(2);
                Assert.IsNull(child.Base);
                Assert.IsNull(grandchild.Base);
                editor.RedoCommand.Execute(2);
                Assert.AreSame(root, child.Base);
                Assert.AreSame(child, grandchild.Base);
                editor.TransformNudgeCommand.Execute("T+X");
                Assert.AreNotEqual(starts[1], child.SnapshotTransform());
                editor.Undo();
                Assert.AreEqual(starts[1], child.SnapshotTransform());
                return Task.CompletedTask;
            }).WaitAsync(TimeSpan.FromSeconds(25));
        }
        finally { File.Delete(settings); }
    }

    [TestMethod]
    public async Task AttachmentCommit_WritesRelationshipsAndOffsetsWithoutLosingGroupOrTransformEdits()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("AttachmentCommit.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (file, root, child, grandchild, _) = Populate(editor, package);
            child.EditAttachment(child.Attachment.To(root));
            grandchild.EditAttachment(grandchild.Attachment.To(child));
            ((IActorEditorContext)editor).Select([child, grandchild, root]);
            editor.GroupSelectedActorsCommand.Execute(null);
            var group = editor.ActiveTransformGroup;
            editor.NumericTransformActor.Location += new Vector3(0, 5, 0);
            var transforms = new[] { root, child, grandchild }.Select(actor => actor.SnapshotTransform()).ToArray();
            ActorCommit.Commit([file]);
            Assert.AreEqual(root.Export.UIndex, child.Export.GetProperty<ObjectProperty>("Base").Value);
            Assert.AreEqual(child.Export.UIndex, grandchild.Export.GetProperty<ObjectProperty>("Base").Value);
            Assert.AreEqual(child.Export.UIndex, root.Export.GetProperty<ArrayProperty<ObjectProperty>>("Attached").Single().Value);
            Assert.AreEqual(grandchild.Export.UIndex, child.Export.GetProperty<ArrayProperty<ObjectProperty>>("Attached").Single().Value);
            Assert.AreEqual(child.Location - root.Location,
                CommonStructs.GetVector3(child.Export.GetProperty<StructProperty>("RelativeLocation")));
            Assert.IsFalse(child.IsAttachmentDirty);
            Assert.IsFalse(root.IsDirty);
            Assert.AreSame(group, editor.ActiveTransformGroup);
            Assert.AreSame(root, editor.NumericTransformActor);
            CollectionAssert.AreEqual(transforms, new[] { root, child, grandchild }.Select(actor => actor.SnapshotTransform()).ToArray());
            editor.SelectedActor = child;
            editor.IsPickingBase = true;
            Assert.IsTrue(editor.IsPickingActors);
            Assert.IsNotNull(editor.RenderContext.Picker.Refusal(grandchild), "A cycle must be refused by the viewport picker.");
            editor.RenderContext.Picker.Pick(root);
            Assert.IsFalse(editor.IsPickingActors);
            Assert.AreSame(root, child.Base);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(25));
    }

    private static (OpenLevelFile, ActorProxy, ActorProxy, ActorProxy, ActorProxy) Populate(EditorWindow editor, IMEPackage package)
    {
        var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
        level.WriteBinary(Level.Create(package.Game));
        var file = new OpenLevelFile(editor, package, level);
        editor.OpenFiles.Add(file);
        ActorProxy Add(string name, float x)
        {
            var export = LevelLightPreviewTests.Fixture.CreateExport(package, level, name, "Actor",
                [CommonStructs.Vector3Prop(new Vector3(x, 0, 0), "Location"), new BoolProperty(false, "bStatic"),
                    new BoolProperty(true, "bMovable"), new BoolProperty(false, "bWorldGeometry")]);
            var actor = new TestActor(editor, export) { OwningFile = file };
            editor.AddActor(actor);
            var binary = level.GetBinaryData<Level>();
            binary.Actors.Add(export.UIndex);
            level.WriteBinary(binary);
            return actor;
        }
        return (file, Add("Root", 10), Add("Child", 20), Add("Grandchild", 30), Add("Other", 40));
    }

    private sealed class TestActor(IActorEditorContext editor, ExportEntry export) : ActorProxy(editor, export);
}
