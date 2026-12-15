using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LegendaryExplorer.Tests.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.AssetDatabase;
using LegendaryExplorer.Tools.MaterialEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Shaders;
using LegendaryExplorerCore.Unreal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.MaterialEditor;

[TestClass]
public class MaterialGraphMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    [DataRow(MEGame.LE1)]
    [DataRow(MEGame.LE2)]
    [DataRow(MEGame.LE3)]
    public void EmbeddedArchiveAndGraphEdits_WorkWithoutChangingPackages(MEGame game)
    {
        using var archive = new MaterialGraphArchive(game);
        Assert.IsGreaterThan(0, archive.MaterialCount);
        archive.Preload();
        using var document = new MaterialGraphDocument(null, "Material", game: game);
        var before = document.Snapshot();
        var constant = document.Add("MaterialExpressionConstant", new Point(50, 100));
        constant.Properties.AddOrReplaceProp(new FloatProperty(.4f, "R"));
        var diffuse = MaterialGraphDocument.Inputs(document.Draft.Root).Single(input => input.Name == "DiffuseColor");
        MaterialGraphDocument.Connect(diffuse, constant.Id, 0, 0);
        Assert.AreEqual(constant.Id, MaterialGraphDocument.Inputs(document.Draft.Root).Single(input => input.Name == "DiffuseColor").Source);
        var copied = document.AddCopies([constant], new Vector(30, 30)).Single();
        copied.Properties.AddOrReplaceProp(new FloatProperty(.9f, "R"));
        Assert.AreEqual(.4f, constant.Properties.GetProp<FloatProperty>("R").Value);
        var comment = document.AddComment(new Rect(0, 0, 320, 200));
        Assert.IsTrue(comment.IsComment);
        Assert.HasCount(3, document.Draft.Nodes);
        document.Restore(before);
        Assert.IsEmpty(document.Draft.Nodes);
        Assert.AreEqual(0, MaterialGraphDocument.Inputs(document.Draft.Root).Single(input => input.Name == "DiffuseColor").Source);
    }

    [TestMethod]
    public async Task GraphControl_OpensNewMaterialAddsNodesAndSupportsUndoRedo()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("UnsavedGraph.pcc", MEGame.LE3);
        await LevelEditorTestHost.RunAsync(async _ =>
        {
            using var graph = new MaterialGraphEditor();
            Assert.IsTrue(await graph.OpenAsync(package, null, "Material"));
            Assert.HasCount(1, graph.Nodes);
            graph.DropExpression("MaterialExpressionConstant", new Point(100, 150));
            Assert.HasCount(2, graph.Nodes);
            Assert.IsTrue(graph.IsDirty);
            graph.UndoCommand.Execute(null);
            Assert.HasCount(1, graph.Nodes);
            graph.RedoCommand.Execute(null);
            Assert.HasCount(2, graph.Nodes);
            Assert.IsEmpty(package.Exports, "Graph edits must stay outside the game package until saved/committed.");
            graph.Width = 1200;
            graph.Height = 800;
            graph.Measure(new Size(1200, 800));
            graph.Arrange(new Rect(0, 0, 1200, 800));
            graph.UpdateLayout();
            string artifacts = Environment.GetEnvironmentVariable("LEX_LEVEL_EDITOR_ARTIFACT_DIRECTORY");
            if (!string.IsNullOrEmpty(artifacts))
            {
                var bitmap = new RenderTargetBitmap(1200, 800, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(graph);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var output = File.Create(Path.Combine(artifacts, "MaterialGraphEditor-merge-layout.png"));
                encoder.Save(output);
            }
        }).WaitAsync(TimeSpan.FromSeconds(30));
    }

    [TestMethod]
    public void AssetCatalog_SeparatesForkVolumesFromMeshesAndKeepsTexturePickerMetadata()
    {
        var database = new AssetDB { Game = MEGame.LE3, FileList = [new FileNameDirKeyPair("Test.pcc", 0)], ContentDir = ["BioGame"] };
        database.Meshes.Add(new MeshRecord("Mesh", false, false, 0) { InstancedFullPath = "Test.Meshes.Mesh", Usages = [new MeshUsage(0, 10, false)] });
        database.Meshes.Add(new MeshRecord("Volume", false, false, MeshRecord.BlockingVolumeBoneCountSentinel)
            { InstancedFullPath = "Test.Level.Volume", Usages = [new MeshUsage(0, 11, false)] });
        database.Textures.Add(new TextureRecord("Diffuse", "Test", false, false, "DXT1", "World", 4096, 4096, "n/a")
            { InstancedFullPath = "Test.Textures.Diffuse", ClassName = "Texture2D", Usages = [new TextureUsage(0, 12, false, false)] });
        var catalog = AssetCatalog.Build(database, (_, _) => new IndexedFile("Test.pcc", AssetOrigin.BaseGame, "BioGame"));
        Assert.HasCount(1, catalog.Assets(AssetKind.StaticMesh));
        Assert.AreEqual("Test.Meshes.Mesh", catalog.Assets(AssetKind.StaticMesh)[0].InstancedFullPath);
        Assert.HasCount(2, database.Meshes, "Volume records remain available in the fork's database.");
        var texture = catalog.Assets(AssetKind.Texture).Single();
        Assert.AreEqual("Test.Textures.Diffuse", texture.InstancedFullPath);
        Assert.AreEqual("Texture2D", texture.ClassName);
        StringAssert.Contains(texture.Details, "4096");
    }

    [TestMethod]
    public async Task TemporaryMaterialEditingLock_DoesNotBecomeAPermanentRecentFileLock()
    {
        string firstPath = Path.GetTempFileName();
        string secondPath = Path.GetTempFileName();
        try
        {
            using var first = MEPackageHandler.CreateMemoryEmptyPackage(firstPath, MEGame.LE3);
            using var second = MEPackageHandler.CreateMemoryEmptyPackage(secondPath, MEGame.LE3);
            await LevelEditorTestHost.RunAsync(editor =>
            {
                OpenLevelFile Add(IMEPackage package)
                {
                    var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Level", "Level", []);
                    level.WriteBinary(LegendaryExplorerCore.Unreal.BinaryConverters.Level.Create(package.Game));
                    package.Save();
                    var file = new OpenLevelFile(editor, package, level);
                    editor.OpenFiles.Add(file);
                    return file;
                }
                var writable = Add(first);
                var marked = Add(second);
                marked.IsReadOnly = true;
                var session = typeof(EditorWindow).GetField("activeMaterialSession", BindingFlags.Instance | BindingFlags.NonPublic);
                session.SetValue(editor, Activator.CreateInstance(typeof(EditorWindow).GetNestedType("MaterialSession", BindingFlags.NonPublic), nonPublic: true));
                try
                {
                    Assert.IsTrue(writable.IsReadOnly);
                    Assert.IsTrue(marked.IsReadOnly);
                    LevelEditorTestHost.Invoke(editor, "RecordCurrentFilesAsRecent");
                    CollectionAssert.AreEqual(new[] { marked.FilePath }, editor.RecentSets[0].ReadOnlyFilePaths);
                    LevelEditorTestHost.Invoke(editor, "PersistCurrentRecentViewState");
                    CollectionAssert.AreEqual(new[] { marked.FilePath }, editor.RecentSets[0].ReadOnlyFilePaths);
                }
                finally { session.SetValue(editor, null); }
                return Task.CompletedTask;
            });
        }
        finally
        {
            File.Delete(firstPath);
            File.Delete(secondPath);
        }
    }
}
