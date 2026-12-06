using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class IndividualActorVisibilityTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void Settings_RetainCommittedHidesAcrossRestartAndCopyToSaveAs()
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-HiddenActors-{Guid.NewGuid():N}.json");
        try
        {
            var store = new EditorActorVisibility(path);
            store.Toggle(@"D:\Levels\First.pcc|12");
            store.Toggle(@"D:\Levels\Second.pcc|12");
            store.Toggle(@"D:\Levels\First.pcc|draft:uncommitted");
            var restarted = new EditorActorVisibility(path);
            Assert.AreEqual(2, restarted.Count, "Drafts do not exist on disk until committed.");
            Assert.IsTrue(restarted.IsHidden(@"d:\levels\FIRST.PCC|12"));
            Assert.IsTrue(restarted.IsHidden(@"D:\Levels\Second.pcc|12"));
            restarted.CopyFile(@"D:\Levels\First.pcc", @"D:\Levels\SavedAs.pcc");
            restarted = new EditorActorVisibility(path);
            Assert.IsTrue(restarted.IsHidden(@"D:\Levels\First.pcc|12"));
            Assert.IsTrue(restarted.IsHidden(@"D:\Levels\SavedAs.pcc|12"));
            restarted.Clear();
            Assert.AreEqual(0, new EditorActorVisibility(path).Count);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void CommitRemapping_PersistsNewExportsAndForgetsCommittedDeletions()
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-HiddenActors-{Guid.NewGuid():N}.json");
        try
        {
            var store = new EditorActorVisibility(path);
            store.Toggle("Level.pcc|draft:newmesh");
            store.Toggle("Level.pcc|10");
            store.Remap(new Dictionary<string, string> { ["Level.pcc|draft:newmesh"] = "Level.pcc|20", ["Level.pcc|10"] = null });
            var restarted = new EditorActorVisibility(path);
            Assert.AreEqual(1, restarted.Count);
            Assert.IsTrue(restarted.IsHidden("Level.pcc|20"));
            Assert.IsFalse(restarted.IsHidden("Level.pcc|10"));
            Assert.IsFalse(store.IsHidden("Level.pcc|draft:newmesh"));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task Commands_HideSelectionWithoutEditingPackagesAndPersistForAnotherEditor()
    {
        string settings = Path.Combine(Path.GetTempPath(), $"LEX-HiddenActors-{Guid.NewGuid():N}.json");
        using var firstPackage = MEPackageHandler.CreateMemoryEmptyPackage("FirstHidden.pcc", MEGame.LE2);
        using var secondPackage = MEPackageHandler.CreateMemoryEmptyPackage("SecondHidden.pcc", MEGame.LE2);
        var firstExport = LevelLightPreviewTests.Fixture.CreateExport(firstPackage, null, "FirstMesh", "StaticMeshActor", []);
        var secondExport = LevelLightPreviewTests.Fixture.CreateExport(secondPackage, null, "OtherMesh", "StaticMeshActor", []);
        byte[] original = firstExport.Data.ToArray();
        try
        {
            await LevelEditorTestHost.RunAsync(editor =>
            {
                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                var firstFile = AddFile(editor, firstPackage);
                var secondFile = AddFile(editor, secondPackage);
                var first = new MeshActor(editor, firstExport) { OwningFile = firstFile };
                var second = new MeshActor(editor, secondExport) { OwningFile = secondFile };
                editor.AddActor(first);
                editor.AddActor(second);
                editor.SelectedActor = first;
                firstFile.SetReadOnlyDirect(true);
                Assert.IsTrue(editor.ToggleSelectedActorVisibilityCommand.CanExecute(null), "Read-only packages may still be hidden in the viewport.");
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsTrue(first.IsHiddenInEditor);
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
                Assert.IsTrue(editor.RenderContext.IsActorVisible(second), "The same export index in another file is a different mesh.");
                Assert.IsTrue(editor.Actors.Contains(first), "Hidden actors must remain available in the outliner.");
                Assert.AreSame(first, editor.SelectedActor, "The same shortcut must be able to show the selection again.");
                Assert.IsFalse(firstFile.IsDirty);
                Assert.IsFalse(editor.UndoHistory.CanUndo, "Display changes must not become game-file edits.");
                CollectionAssert.AreEqual(original, firstExport.Data);
                // Toggle a second time, then leave it hidden for the next window/session.
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
                return Task.CompletedTask;
            });
            await LevelEditorTestHost.RunAsync(editor =>
            {
                editor.SetIndividualVisibilityStore(new EditorActorVisibility(settings));
                var file = AddFile(editor, firstPackage);
                var first = new MeshActor(editor, firstExport) { OwningFile = file };
                editor.AddActor(first);
                editor.SelectedActor = first;
                Assert.IsTrue(first.IsHiddenInEditor);
                Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
                Assert.IsTrue(editor.ShowAllIndividuallyHiddenActorsCommand.CanExecute(null));
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.IsTrue(editor.RenderContext.IsActorVisible(first));
                Assert.IsFalse(first.IsHiddenInEditor);
                Assert.IsFalse(editor.ShowAllIndividuallyHiddenActorsCommand.CanExecute(null));
                Assert.AreEqual(0, new EditorActorVisibility(settings).Count);
                LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
                return Task.CompletedTask;
            });
        }
        finally { File.Delete(settings); }
    }

    [TestMethod]
    public async Task UpgradedCollectionMesh_KeepsItsHideWhenRebuiltAsAnActor()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("UpgradedHidden.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var file = AddFile(editor, package);
            var collection = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Collection", "StaticMeshCollectionActor", []);
            var component = LevelLightPreviewTests.Fixture.CreateExport(package, collection, "Mesh", "StaticMeshComponent", []);
            var member = new MemberActor(editor, component, collection) { OwningFile = file };
            editor.AddActor(member);
            editor.SelectedActor = member;
            string previous = member.IndividualVisibilityKey;
            editor.ToggleSelectedActorVisibilityCommand.Execute(null);
            var upgraded = LevelLightPreviewTests.Fixture.CreateExport(package, null, "UpgradedMesh", "StaticMeshActor", []);
            // CollectionMemberUpgrade.MakeActor reparents this component during commit.
            component.Parent = upgraded;
            LevelEditorTestHost.Invoke(editor, "RemapIndividualVisibility",
                new Dictionary<ActorProxy, string> { [member] = previous }, new Dictionary<ActorProxy, ActorProxy>());
            Assert.IsTrue(member.IsHiddenInEditor);
            Assert.IsFalse(editor.RenderContext.IsActorVisible(member));
            Assert.IsFalse(editor.RenderContext.IndividualVisibility.IsHidden(previous));
            editor.RemoveActor(member);
            var rebuilt = new MeshActor(editor, upgraded) { OwningFile = file };
            editor.AddActor(rebuilt);
            Assert.IsTrue(rebuilt.IsHiddenInEditor);
            Assert.IsFalse(editor.RenderContext.IsActorVisible(rebuilt));
            editor.ToggleSelectedActorVisibilityCommand.Execute(rebuilt);
            Assert.IsTrue(editor.RenderContext.IsActorVisible(rebuilt));
            LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public async Task RestoreAll_KeepsCategoryAndRenderDistanceChoices()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("CategoryHidden.pcc", MEGame.LE2);
        var export = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Mesh", "StaticMeshActor", []);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var actor = new MeshActor(editor, export) { OwningFile = AddFile(editor, package) };
            editor.AddActor(actor);
            editor.SelectedActor = actor;
            editor.ToggleSelectedActorVisibilityCommand.Execute(null);
            editor.RenderContext.GetCategoryState(actor.Category).IsVisible = false;
            editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
            Assert.IsFalse(actor.IsHiddenInEditor);
            Assert.IsFalse(editor.RenderContext.IsActorVisible(actor));
            editor.RenderContext.GetCategoryState(actor.Category).IsVisible = true;
            Assert.IsTrue(editor.RenderContext.IsActorVisible(actor));
            actor.Location = new Vector3(100, 0, 0);
            editor.RenderContext.Camera.Position = Vector3.Zero;
            editor.RenderDistance = 50;
            editor.ToggleSelectedActorVisibilityCommand.Execute(null);
            editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
            Assert.IsFalse(editor.RenderContext.IsActorVisible(actor));
            editor.RenderDistance = 0;
            Assert.IsTrue(editor.RenderContext.IsActorVisible(actor));
            LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
            return Task.CompletedTask;
        });
    }

    private static OpenLevelFile AddFile(LegendaryExplorer.Tools.LevelEditor.LevelEditor editor, IMEPackage package)
    {
        var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
        level.WriteBinary(Level.Create(package.Game));
        var file = new OpenLevelFile(editor, package, level);
        editor.OpenFiles.Add(file);
        return file;
    }

    private sealed class MeshActor(IActorEditorContext context, ExportEntry export) : ActorProxy(context, export)
    {
        public override string Category => "Static meshes";
    }

    private sealed class MemberActor(IActorEditorContext context, ExportEntry export, ExportEntry collection) : ActorProxy(context, export)
    {
        public override string Category => "Static meshes";
        public override ExportEntry CollectionOwner => collection;
    }
}
