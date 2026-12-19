using System;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using LegendaryExplorer.Misc.AppSettings;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class VisibilityMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public async Task GameHiddenEdits_KeepEditorHidesGroupsAndUndoIndependent()
    {
        string settings = Path.Combine(Path.GetTempPath(), $"LEX-HideSeparation-{Guid.NewGuid():N}.json");
        try
        {
            using var package = MEPackageHandler.CreateMemoryEmptyPackage("HideSeparation.pcc", MEGame.LE2);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
                level.WriteBinary(Level.Create(package.Game));
                var file = new OpenLevelFile(editor, package, level);
                editor.OpenFiles.Add(file);
                ActorProxy Add(string name, float x)
                {
                    var export = LevelLightPreviewTests.Fixture.CreateExport(package, level, name, "Actor",
                        [CommonStructs.Vector3Prop(new Vector3(x, 0, 0), "Location"), new BoolProperty(false, "bHidden")]);
                    var actor = new TestActor(editor, export) { OwningFile = file };
                    editor.AddActor(actor);
                    var binary = level.GetBinaryData<Level>();
                    binary.Actors.Add(export.UIndex);
                    level.WriteBinary(binary);
                    return actor;
                }
                var first = Add("First", 10);
                var second = Add("Second", 20);
                ((IActorEditorContext)editor).Select([first, second]);
                editor.GroupSelectedActorsCommand.Execute(null);
                var group = editor.ActiveTransformGroup;
                first.HiddenInGame = true;
                Assert.IsTrue(first.IsDirty);
                Assert.IsFalse(first.Export.GetProperty<BoolProperty>("bHidden").Value, "Game visibility must stay uncommitted until Commit Changes.");
                editor.ShowHidden = false;
                editor.RenderContext.ShowHidden = false;
                editor.SelectedActor = second;
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
                editor.ShowHidden = true;
                editor.RenderContext.ShowHidden = true;
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));

                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                editor.SelectedActor = first;
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsTrue(new EditorActorVisibility(settings).IsHidden(first.IndividualVisibilityKey));
                first.HiddenInGame = false;
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first), "Changing the game flag must not undo an editor-only hide.");
                editor.Undo();
                Assert.IsTrue(first.HiddenInGame);
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));
                file.SetReadOnlyDirect(true);
                first.HiddenInGame = false;
                Assert.IsTrue(first.HiddenInGame);
                file.SetReadOnlyDirect(false);

                ActorCommit.Commit([file]);
                Assert.IsTrue(first.Export.GetProperty<BoolProperty>("bHidden").Value);
                Assert.IsFalse(first.IsDirty);
                Assert.AreEqual(0, new EditorActorVisibility(settings).Count);
                editor.ReselectGroupCommand.Execute(null);
                Assert.AreSame(group, editor.ActiveTransformGroup);
                Assert.AreSame(second, editor.NumericTransformActor);
                var before = first.SnapshotTransform();
                editor.TransformNudgeCommand.Execute("T+X");
                Assert.AreNotEqual(before, first.SnapshotTransform());
                editor.Undo();
                Assert.AreEqual(before, first.SnapshotTransform());
                Assert.IsTrue(first.HiddenInGame);
                return Task.CompletedTask;
            }).WaitAsync(TimeSpan.FromSeconds(25));
        }
        finally { File.Delete(settings); }
    }

    [TestMethod]
    public async Task CategorySettingsAndLegacyRecents_KeepExtraHelpersAndSavedViewChoices()
    {
        var original = Settings.LevelEditor_CategoryVisibility;
        try
        {
            Settings.LevelEditor_CategoryVisibility = [];
            foreach (string category in new[] { "Cinematics", "Cameras", "Audio", "Gameplay", "Navigation", "Effects helpers", "Volumes", "Volumetric meshes" })
            {
                CollectionAssert.Contains(System.Linq.Enumerable.ToArray(OutlinerCategories.All), category);
                Assert.IsTrue(OutlinerCategories.IsVisibleByDefault(category), category);
            }
            OutlinerCategories.SetVisibleByDefault([("Cameras", false), ("Cinematics", false)]);
            Assert.IsFalse(new OutlinerCategoryState("Cameras").IsVisible);
            Assert.IsTrue(new OutlinerCategoryState("Audio").IsVisible);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                var pending = typeof(EditorWindow).GetField("pendingRecentSet", BindingFlags.Instance | BindingFlags.NonPublic);
                pending.SetValue(editor, new RecentFileSet { ViewState = new RecentViewState
                {
                    CategoryVisibility = new() { ["Cameras"] = true, ["Cinematics"] = true }, ShowHidden = false, RenderDistance = 18000
                } });
                LevelEditorTestHost.Invoke(editor, "SetStartingVisibility");
                Assert.IsTrue(editor.RenderContext.GetCategoryState("Cameras").IsVisible, "A legacy fork recent set must keep its saved category choice.");
                Assert.IsTrue(editor.RenderContext.GetCategoryState("Cinematics").IsVisible);
                Assert.IsFalse(editor.ShowHidden);
                var sharedRecent = new RecentFileSet { Visibility = new RecentVisibility
                {
                    Categories = new() { ["Cameras"] = true }, ShowHidden = true
                }, ViewState = new RecentViewState
                {
                    CategoryVisibility = new() { ["Cameras"] = false }, ShowHidden = false
                } };
                pending.SetValue(editor, sharedRecent);
                LevelEditorTestHost.Invoke(editor, "ApplyViewState", sharedRecent.ViewState);
                LevelEditorTestHost.Invoke(editor, "SetStartingVisibility");
                Assert.IsTrue(editor.RenderContext.GetCategoryState("Cameras").IsVisible);
                Assert.IsFalse(editor.RenderContext.GetCategoryState("Cinematics").IsVisible, "A category absent from upstream recents must use the user's configured fork default.");
                Assert.IsTrue(editor.RenderContext.GetCategoryState("Audio").IsVisible);
                Assert.IsTrue(editor.ShowHidden);
                pending.SetValue(editor, null);
                return Task.CompletedTask;
            }).WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { Settings.LevelEditor_CategoryVisibility = original; }
    }

    private sealed class TestActor(IActorEditorContext editor, ExportEntry export) : ActorProxy(editor, export);
}
