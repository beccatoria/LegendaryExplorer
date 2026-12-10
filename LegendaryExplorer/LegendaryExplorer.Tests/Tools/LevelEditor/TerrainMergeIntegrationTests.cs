using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Interop;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class TerrainMergeIntegrationTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public async Task TerrainWindow_ShadingUndoCommitAndIndividualHidesShareTheEditorSafely()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("TerrainMerge.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
            var levelBinary = Level.Create(package.Game);
            var terrainExport = LevelLightPreviewTests.Fixture.CreateExport(package, level, "Terrain", "Terrain",
                [new IntProperty(2, "NumVerticesX"), new IntProperty(2, "NumVerticesY"),
                 new IntProperty(1, "NumPatchesX"), new IntProperty(1, "NumPatchesY")]);
            var binary = Terrain.Create();
            binary.Heights = [32768, 32768, 32768, 32768];
            binary.InfoData = new TerrainInfoFlags[4];
            terrainExport.WriteBinary(binary);
            levelBinary.Actors.Add(terrainExport.UIndex);
            level.WriteBinary(levelBinary);
            var file = new OpenLevelFile(editor, package, level);
            editor.OpenFiles.Add(file);
            var terrain = new TerrainProxy(editor, terrainExport) { OwningFile = file };
            editor.AddActor(terrain);
            editor.SelectedActor = terrain;
            Assert.IsNotNull(terrain.HeightField);
            Assert.IsNotNull(editor.SelectedTerrain);
            Assert.IsTrue(terrain.Shading.IsEditable);
            new WindowInteropHelper(editor).EnsureHandle();
            var window = new TerrainEditorWindow(editor);
            try
            {
                var tabs = (TabControl)window.FindName("Tabs");
                Assert.HasCount(3, tabs.Items, "Manage, Sculpt and Paint must load alongside the fork's editor controls.");
                Assert.AreSame(editor, window.DataContext);
                Assert.AreSame(terrain, editor.NumericTransformActor);
                terrain.Shading.EnableSpecular = true;
                Assert.IsTrue(terrain.HasShadingChanges);
                Assert.IsNull(terrainExport.GetProperty<BoolProperty>("bEnableSpecular"), "Edits stay local until committed.");
                editor.Undo();
                Assert.IsFalse(terrain.Shading.EnableSpecular);
                Assert.IsFalse(terrain.HasShadingChanges);
                editor.Redo();
                editor.ToggleSelectedActorVisibilityCommand.Execute(null);
                Assert.IsTrue(terrain.IsHiddenInEditor);
                ActorCommit.Commit([file]);
                Assert.IsTrue(terrainExport.GetProperty<BoolProperty>("bEnableSpecular").Value);
                Assert.IsFalse(terrain.HasShadingChanges);
                Assert.IsTrue(terrain.IsHiddenInEditor, "Terrain commits must preserve editor-only hides.");
                editor.ShowAllIndividuallyHiddenActorsCommand.Execute(null);
                Assert.IsFalse(terrain.IsHiddenInEditor);
                file.SetReadOnlyDirect(true);
                Assert.IsFalse(terrain.Shading.IsEditable);
                Assert.IsFalse(editor.CanEditNumericTransform);
                Assert.AreSame(terrain, editor.SelectedTerrainActor);
            }
            finally { window.CloseForGood(); }
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }
}
