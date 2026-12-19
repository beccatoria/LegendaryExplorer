using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LevelEditorRecentsTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public async Task StartingCamera_PrefersRecentThenWorldViewThenSceneFallback()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StartingCamera.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var worldExport = LevelLightPreviewTests.Fixture.CreateExport(package, null, "TheWorld", "World", []);
            var levelExport = LevelLightPreviewTests.Fixture.CreateExport(package, worldExport, "PersistentLevel", "Level", []);
            var world = World.Create();
            world.EditorViews[3].CamPosition = new Vector3(100, 200, 300);
            world.EditorViews[3].CamRotation = new Rotator(60000, 16384, 0);
            worldExport.WriteBinary(world);
            LevelEditorTestHost.Invoke(editor, "PlaceStartingCamera", levelExport);
            Assert.AreEqual(world.EditorViews[3].CamPosition, editor.RenderContext.Camera.Position);
            Assert.AreEqual(-5536f * MathF.PI / 32768, editor.RenderContext.Camera.Pitch, 0.0001f);
            Assert.AreEqual(MathF.PI / 2, editor.RenderContext.Camera.Yaw, 0.0001f);

            var pending = typeof(EditorWindow).GetField("pendingRecentSet", BindingFlags.Instance | BindingFlags.NonPublic);
            pending.SetValue(editor, new RecentFileSet { Camera = new RecentCameraView { X = 9, Y = 8, Z = 7, Pitch = 0.2f, Yaw = 0.4f } });
            LevelEditorTestHost.Invoke(editor, "PlaceStartingCamera", levelExport);
            Assert.AreEqual(new Vector3(9, 8, 7), editor.RenderContext.Camera.Position);
            Assert.AreEqual(0.2f, editor.RenderContext.Camera.Pitch);
            Assert.AreEqual(0.4f, editor.RenderContext.Camera.Yaw);
            pending.SetValue(editor, null);

            world.EditorViews[3].CamPosition = Vector3.Zero;
            world.EditorViews[3].CamRotation = default;
            worldExport.WriteBinary(world);
            LevelEditorTestHost.Invoke(editor, "PlaceStartingCamera", levelExport);
            Assert.AreEqual(Vector3.Zero, editor.RenderContext.Camera.Position);
            Assert.AreEqual(-MathF.PI / 5, editor.RenderContext.Camera.Pitch);
            return Task.CompletedTask;
        });
    }

    [TestMethod]
    public async Task RecentSets_KeepTwentyAndSaveFullViewAlongsidePerspectiveCamera()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"LEX-RecentViews-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            await LevelEditorTestHost.RunAsync(editor =>
            {
                for (int index = 0; index < 21; index++)
                {
                    using var package = MEPackageHandler.CreateMemoryEmptyPackage(Path.Combine(directory, $"Recent{index}.pcc"), MEGame.LE2);
                    var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
                    level.WriteBinary(Level.Create(package.Game));
                    package.Save();
                    using var file = new OpenLevelFile(editor, package, level);
                    editor.OpenFiles.Add(file);
                    LevelEditorTestHost.Invoke(editor, "RecordCurrentFilesAsRecent");
                    editor.OpenFiles.Remove(file);
                }
                Assert.HasCount(20, editor.RecentSets);
                Assert.AreEqual("Recent20.pcc", Path.GetFileName(editor.RecentSets[0].FilePaths[0]));
                Assert.AreEqual("Recent1.pcc", Path.GetFileName(editor.RecentSets[^1].FilePaths[0]));

                using var currentPackage = MEPackageHandler.CreateMemoryEmptyPackage(Path.Combine(directory, "CurrentView.pcc"), MEGame.LE2);
                var currentLevel = LevelLightPreviewTests.Fixture.CreateExport(currentPackage, null, "PersistentLevel", "Level", []);
                currentLevel.WriteBinary(Level.Create(currentPackage.Game));
                currentPackage.Save();
                using var current = new OpenLevelFile(editor, currentPackage, currentLevel);
                editor.OpenFiles.Add(current);
                editor.RenderContext.Camera.Position = new Vector3(11, 22, 33);
                editor.RenderContext.Camera.Pitch = 0.3f;
                editor.RenderContext.Camera.Yaw = 0.6f;
                editor.IsOrthographicView = true;
                editor.RenderContext.Camera.Position = new Vector3(44, 55, 66000);
                editor.RenderContext.Camera.OrthoWidth = 2400;
                editor.RenderDistance = 18000;
                editor.ShowHidden = false;
                editor.RenderContext.GetCategoryState("Cameras").IsVisible = false;
                LevelEditorTestHost.Invoke(editor, "PersistCurrentRecentViewState");
                var saved = editor.RecentSets[0];
                Assert.AreEqual(11f, saved.Camera.X);
                Assert.AreEqual(22f, saved.Camera.Y);
                Assert.AreEqual(33f, saved.Camera.Z);
                Assert.IsTrue(saved.ViewState.IsOrthographicView);
                Assert.AreEqual(66000f, saved.ViewState.CameraZ);
                Assert.AreEqual(2400f, saved.ViewState.CameraOrthoWidth);
                Assert.AreEqual(18000, saved.ViewState.RenderDistance);
                Assert.IsFalse(saved.ViewState.CategoryVisibility["Cameras"]);
                Assert.IsFalse(saved.Visibility.Categories["Cameras"]);
                Assert.IsFalse(saved.Visibility.ShowHidden);
                Assert.IsFalse(saved.ViewState.ShowHidden);
                Assert.AreEqual(new Vector3(11, 22, 33), saved.ViewState.PerspectiveCamera.Value.Position);
                editor.OpenFiles.Remove(current);
                return Task.CompletedTask;
            });
        }
        finally
        {
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }

    [TestMethod]
    public async Task ReopeningCurrentRecentSet_KeepsReadOnlyChangesMadeSinceItWasRecorded()
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-RecentLocks-{Guid.NewGuid():N}.pcc");
        try
        {
            using (var package = MEPackageHandler.CreateMemoryEmptyPackage(path, MEGame.LE2))
            {
                var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
                level.WriteBinary(Level.Create(package.Game));
                package.Save();
            }
            await LevelEditorTestHost.RunAsync(async editor =>
            {
                await editor.LoadFileAsync(path);
                Assert.HasCount(1, editor.OpenFiles);
                var recorded = editor.RecentSets[0];
                Assert.IsEmpty(recorded.ReadOnlyFilePaths);
                editor.OpenFiles[0].IsReadOnly = true;

                LevelEditorTestHost.Invoke(editor, "OpenRecentFileSet", recorded);
                // A queued no-op finishes after the recent-set load, without cancelling it.
                await LevelEditorTestHost.RunOperation(editor, false, _ => Task.CompletedTask);
                Assert.HasCount(1, editor.OpenFiles);
                Assert.IsTrue(editor.OpenFiles[0].IsReadOnly);
            }).WaitAsync(TimeSpan.FromSeconds(20));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
    [TestMethod]
    public void RecentSet_ExternalFileLocationAndTooltipIncludeDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), "LEX-RecentTests");
        string path = Path.Combine(directory, "Level.pcc");
        var set = new RecentFileSet { Game = MEGame.LE2, FilePaths = [path] };
        Assert.AreEqual(directory, set.LocationText);
        Assert.AreEqual(path, set.TooltipText);
    }

    [TestMethod]
    public async Task SharedMemoryPackage_LoadsWithoutDiskAndClosesWithoutCreatingUnusableRecents()
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-UnsavedLevel-{Guid.NewGuid():N}.pcc");
        using var package = MEPackageHandler.CreateMemoryEmptyPackage(path, MEGame.LE2);
        var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
        level.WriteBinary(Level.Create(package.Game));
        await LevelEditorTestHost.RunAsync(async editor =>
        {
            await editor.LoadPackageAsync(package);
            Assert.AreSame(package, editor.OpenFiles.Single().Package);
            Assert.IsFalse(File.Exists(path));
            editor.RenderContext.Camera.Position = new Vector3(123, 456, 789);
            LevelEditorTestHost.Invoke(editor, "PersistCurrentRecentViewState");
            Assert.IsEmpty(editor.RecentSets);
            LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
            Assert.IsEmpty(editor.OpenFiles);
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }
}
