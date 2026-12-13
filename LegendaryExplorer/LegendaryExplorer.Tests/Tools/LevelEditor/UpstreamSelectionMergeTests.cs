using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Controls;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class UpstreamSelectionMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public async Task CtrlAndShiftSelection_KeepUpstreamPivotAndRememberedNumericGroup()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("SelectionMerge.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (file, first, second, other) = Populate(editor, package);
            Pick(editor, first, SelectionAction.Replace);
            Pick(editor, second, SelectionAction.Toggle);
            Assert.IsNull(editor.SelectedActor, "Upstream's individual inspector is hidden for multi-selection.");
            Assert.AreSame(second, editor.PrimarySelectedActor);
            Assert.AreSame(second, editor.RenderContext.TransformWidget.PivotActor);
            Assert.AreEqual(2, editor.SelectionCount);
            editor.GroupSelectedActorsCommand.Execute(null);
            var group = editor.ActiveTransformGroup;
            Assert.AreSame(second, editor.NumericTransformActor);
            Assert.IsTrue(editor.CanEditNumericTransform);
            Assert.AreEqual("Group Transform (lead actor)", editor.NumericTransformTitle);

            // The numeric lead's edit moves both actors and records a single undo step.
            var firstBefore = first.SnapshotTransform();
            var secondBefore = second.SnapshotTransform();
            editor.NumericTransformActor.Location += new Vector3(5, 0, 0);
            Assert.AreEqual(firstBefore.Location + new Vector3(5, 0, 0), first.Location);
            editor.Undo();
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            Assert.IsFalse(editor.UndoHistory.CanUndo);

            Pick(editor, other, SelectionAction.Replace);
            Assert.AreSame(group, editor.ActiveTransformGroup, "An unrelated selection must not overwrite the remembered group.");
            editor.ReselectGroupCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { first, second }, editor.SelectedActors.ToArray());
            Assert.AreSame(second, editor.NumericTransformActor);
            Pick(editor, first, SelectionAction.Add);
            Assert.AreSame(first, editor.PrimarySelectedActor, "Shift-add makes an existing member the active pivot.");
            Assert.AreSame(first, editor.ActiveTransformGroup.LeadActor);
            Assert.AreSame(first, editor.NumericTransformActor);
            Pick(editor, first, SelectionAction.Toggle);
            CollectionAssert.AreEqual(new[] { second }, editor.SelectedActors.ToArray());
            Assert.AreSame(second, editor.NumericTransformActor);
            second.Location += Vector3.UnitY;
            Assert.AreEqual(firstBefore, first.SnapshotTransform(), "A single selection edits only itself until the full group is reselected.");
            editor.Undo();
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    public async Task RememberedGroup_UpstreamDragDoesNotDoubleMoveAndNumericUndoTracksDrag()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("GroupDragMerge.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (_, first, second, _) = Populate(editor, package);
            ((IActorEditorContext)editor).Select([first, second]);
            editor.GroupSelectedActorsCommand.Execute(null);
            var firstBefore = first.SnapshotTransform();
            var secondBefore = second.SnapshotTransform();
            var widget = editor.RenderContext.TransformWidget;
            widget.BeginDrag(0, 0);
            widget.DragBy(editor.RenderContext, new Vector3(5, 0, 0));
            widget.DragBy(editor.RenderContext, new Vector3(10, 0, 0));
            widget.EndDrag();
            Assert.AreEqual(firstBefore.Location + new Vector3(10, 0, 0), first.Location);
            Assert.AreEqual(secondBefore.Location + new Vector3(10, 0, 0), second.Location);
            editor.NumericTransformActor.Location += Vector3.UnitY;
            editor.Undo();
            Assert.AreEqual(firstBefore.Location + new Vector3(10, 0, 0), first.Location);
            Assert.AreEqual(secondBefore.Location + new Vector3(10, 0, 0), second.Location);
            editor.Undo();
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            Assert.IsFalse(editor.UndoHistory.CanUndo);
            editor.Redo();
            editor.TransformNudgeCommand.Execute("T+X");
            editor.Undo();
            Assert.AreEqual(firstBefore.Location + new Vector3(10, 0, 0), first.Location);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    public async Task UpstreamGizmo_RotatesAndScalesAroundLastSelectedActorWithSingleStepUndo()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("GroupGizmoMath.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (_, first, second, _) = Populate(editor, package);
            ((IActorEditorContext)editor).Select([first, second]);
            editor.GroupSelectedActorsCommand.Execute(null);
            var firstBefore = first.SnapshotTransform();
            var secondBefore = second.SnapshotTransform();
            var context = editor.RenderContext;
            var widget = context.TransformWidget;
            typeof(RenderContext).GetProperty(nameof(context.Width)).SetValue(context, 1000);
            context.Camera.IsOrthographic = true;
            context.Camera.OrthoWidth = 1000;
            context.Camera.Position = new Vector3(20, 0, 100);
            typeof(Widget).GetField("Origin", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(widget, Vector2.Zero);
            typeof(Widget).GetField("XAxisEnd", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(widget, new Vector2(100, 0));
            widget.UseLocalCoords = false;
            widget.CurrentAxis = EWidgetAxis.Z;
            widget.Mode = EWidgetMode.Rotate;
            widget.RotateSnapEnabled = false;
            widget.BeginDrag(100, 0);
            widget.Drag(context, 0, 100);
            widget.EndDrag();
            Assert.IsLessThan(.001f, Vector3.Distance(new Vector3(20, -10, 0), first.Location));
            Assert.AreEqual(secondBefore.Location, second.Location);
            editor.Undo();
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            Assert.IsFalse(editor.UndoHistory.CanUndo);

            widget.CurrentAxis = EWidgetAxis.X;
            widget.Mode = EWidgetMode.UniformScale;
            widget.ScaleSnapEnabled = false;
            widget.BeginDrag(0, 0);
            widget.Drag(context, 100, 0);
            widget.EndDrag();
            Assert.AreEqual(2f, first.DrawScale);
            Assert.AreEqual(2f, second.DrawScale);
            Assert.AreEqual(Vector3.Zero, first.Location, "Upstream scales spacing as well as size around the last-selected pivot.");
            Assert.AreEqual(secondBefore.Location, second.Location);
            editor.Undo();
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            Assert.IsFalse(editor.UndoHistory.CanUndo);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    public async Task GroupNumericScaleRotationAndReadOnlyGuard_RemainFunctional()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("GroupNumbers.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (file, first, second, _) = Populate(editor, package);
            ((IActorEditorContext)editor).Select([first, second]);
            editor.GroupSelectedActorsCommand.Execute(null);
            var firstBefore = first.SnapshotTransform();
            var secondBefore = second.SnapshotTransform();
            editor.NumericTransformActor.DrawScale = 2;
            Assert.AreEqual(2f, first.DrawScale);
            Assert.AreEqual(firstBefore.Location, first.Location, "Numeric scaling preserves the fork's in-place scaling.");
            editor.Undo();
            editor.NumericTransformActor.Rotation = new Rotator(0, 16384, 0);
            Assert.IsLessThan(.001f, Vector3.Distance(new Vector3(20, -10, 0), first.Location));
            editor.Undo();
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            file.SetReadOnlyDirect(true);
            Assert.IsFalse(editor.CanEditNumericTransform);
            Assert.IsFalse(editor.TransformNudgeCommand.CanExecute("T+X"));
            editor.TransformNudgeCommand.Execute("T+X");
            editor.RenderContext.TransformWidget.BeginDrag(0, 0);
            Assert.IsFalse(editor.RenderContext.TransformWidget.IsDragging);
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.HasCount(2, editor.ActiveTransformGroup.Members, "Read-only mode must not silently shrink the remembered group.");
            file.SetReadOnlyDirect(false);
            Assert.IsTrue(editor.CanEditNumericTransform);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    public async Task MultiSelectionHides_PersistAndRespectCategoriesAndShowAll()
    {
        string settings = Path.Combine(Path.GetTempPath(), $"LEX-MultiHides-{Guid.NewGuid():N}.json");
        try
        {
            using var package = MEPackageHandler.CreateMemoryEmptyPackage("MultiHides.pcc", MEGame.LE2);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                var (_, first, second, other) = Populate(editor, package);
                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                ((IActorEditorContext)editor).Select([first, second]);
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
                Assert.IsFalse(editor.RenderContext.IsActorVisible(second));
                Assert.IsTrue(editor.RenderContext.IsActorVisible(other));
                var restarted = new EditorActorVisibility(settings);
                Assert.IsTrue(restarted.IsHidden(first.IndividualVisibilityKey));
                Assert.IsTrue(restarted.IsHidden(second.IndividualVisibilityKey));
                editor.SetIndividualVisibilityStore(restarted);
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));
                Assert.IsTrue(editor.RenderContext.IsActorVisible(second));
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.AreEqual(0, new EditorActorVisibility(settings).Count);
                editor.RenderContext.GetCategoryState(first.Category).IsVisible = false;
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first), "Selection must still respect category eyes.");
                Assert.IsFalse(editor.IsDirty, "Visibility is editor-only.");
                return Task.CompletedTask;
            }).WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { File.Delete(settings); }
    }

    [TestMethod]
    public async Task SelectionHistory_RestoresRememberedGroupPivotAndNumericEdits()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("GroupSelectionHistory.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (_, first, second, other) = Populate(editor, package);
            Pick(editor, first, SelectionAction.Replace);
            Pick(editor, second, SelectionAction.Add);
            editor.GroupSelectedActorsCommand.Execute(null);
            var group = editor.ActiveTransformGroup;
            Pick(editor, other, SelectionAction.Replace);
            editor.SelectionBackCommand.Execute(null);
            CollectionAssert.AreEqual(new[] { first, second }, editor.SelectedActors.ToArray());
            Assert.AreSame(second, editor.RenderContext.TransformWidget.PivotActor);
            Assert.AreSame(second, editor.NumericTransformActor);
            Assert.AreSame(group, editor.ActiveTransformGroup);
            var before = first.SnapshotTransform();
            editor.TransformNudgeCommand.Execute("T+X");
            Assert.AreNotEqual(before, first.SnapshotTransform());
            editor.Undo();
            Assert.AreEqual(before, first.SnapshotTransform());
            editor.SelectionForwardCommand.Execute(null);
            Assert.AreSame(other, editor.PrimarySelectedActor);
            editor.ReselectGroupCommand.Execute(null);
            editor.SelectionBackCommand.Execute(null);
            Assert.AreSame(other, editor.PrimarySelectedActor, "Reselect Group should be a normal selection-history step.");
            editor.SelectionForwardCommand.Execute(null);
            Assert.AreSame(second, editor.NumericTransformActor);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    public async Task FileVisibility_DoesNotForgetIndividualHidesOrRememberedGroup()
    {
        string settings = Path.Combine(Path.GetTempPath(), $"LEX-FileHides-{Guid.NewGuid():N}.json");
        try
        {
            using var package = MEPackageHandler.CreateMemoryEmptyPackage("FileHides.pcc", MEGame.LE2);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                var (file, first, second, _) = Populate(editor, package);
                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                ((IActorEditorContext)editor).Select([first, second]);
                editor.GroupSelectedActorsCommand.Execute(null);
                var group = editor.ActiveTransformGroup;
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                file.IsVisible = false;
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first), "Show All must not override the file eye.");
                file.IsVisible = true;
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                file.IsVisible = false;
                file.IsVisible = true;
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first), "The file eye must not erase persistent actor hides.");
                Assert.IsTrue(new EditorActorVisibility(settings).IsHidden(first.IndividualVisibilityKey));
                Assert.AreSame(group, editor.ActiveTransformGroup);
                Assert.AreEqual(2, editor.SelectionCount);
                Assert.IsFalse(editor.IsDirty);
                return Task.CompletedTask;
            }).WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { File.Delete(settings); }
    }

    [TestMethod]
    public async Task ControllerGroupTransform_AndMultiStepHistoryKeepNumericGroupInSync()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ControllerGroup.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var (_, first, second, _) = Populate(editor, package);
            ((IActorEditorContext)editor).Select([first, second]);
            editor.GroupSelectedActorsCommand.Execute(null);
            var firstBefore = first.SnapshotTransform();
            var secondBefore = second.SnapshotTransform();
            var widget = editor.RenderContext.TransformWidget;
            widget.TranslateSnapEnabled = false;
            widget.BeginGamepadDrag();
            widget.DragWithGamepad(new Vector3(3, 0, 0), Vector2.Zero, 0, 0);
            widget.DragWithGamepad(new Vector3(7, 0, 0), Vector2.Zero, 0, 0);
            widget.EndDrag();
            Assert.AreEqual(firstBefore.Location + new Vector3(10, 0, 0), first.Location);
            Assert.AreEqual(secondBefore.Location + new Vector3(10, 0, 0), second.Location);
            editor.NumericTransformActor.Location += Vector3.UnitY;
            editor.UndoCommand.Execute(2);
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            Assert.IsFalse(editor.UndoHistory.CanUndo);
            editor.RedoCommand.Execute(2);
            Assert.AreEqual(firstBefore.Location + new Vector3(10, 1, 0), first.Location);
            Assert.AreEqual(secondBefore.Location + new Vector3(10, 1, 0), second.Location);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static void Pick(EditorWindow editor, ActorProxy actor, SelectionAction action)
        => LevelEditorTestHost.Invoke(editor, "ViewportActorPicked", actor, action);

    private static (OpenLevelFile, ActorProxy, ActorProxy, ActorProxy) Populate(EditorWindow editor, IMEPackage package)
    {
        var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
        level.WriteBinary(Level.Create(package.Game));
        var file = new OpenLevelFile(editor, package, level);
        editor.OpenFiles.Add(file);
        ActorProxy Add(string name, float x)
        {
            var export = LevelLightPreviewTests.Fixture.CreateExport(package, null, name, "Actor",
                [CommonStructs.Vector3Prop(new Vector3(x, 0, 0), "Location")]);
            var actor = new TestActor(editor, export) { OwningFile = file };
            editor.AddActor(actor);
            return actor;
        }
        return (file, Add("First", 10), Add("Second", 20), Add("Other", 30));
    }

    private sealed class TestActor(IActorEditorContext editor, ExportEntry export) : ActorProxy(editor, export);
}
