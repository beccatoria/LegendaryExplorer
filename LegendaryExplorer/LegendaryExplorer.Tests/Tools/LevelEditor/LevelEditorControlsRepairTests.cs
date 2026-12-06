using System;
using System.Collections;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LevelEditorControlsRepairTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void Coordinates_RoundTripExactlyRegardlessOfRegionalSettings()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var position = new Vector3(-123456.789f, 0.00000012345678f, float.MaxValue);
            string text = EditorWindow.FormatLocationCoordinates(position);
            Assert.IsTrue(EditorWindow.TryParseCoordinatesFromText(text, out var parsed));
            Assert.AreEqual(position, parsed);
            Assert.IsTrue(EditorWindow.TryParseCoordinatesFromText("Z=-2,5 | Y=+1.2e3 | X=.125", out parsed));
            Assert.AreEqual(new Vector3(.125f, 1200, -2.5f), parsed);
            Assert.IsFalse(EditorWindow.TryParseCoordinatesFromText("X=1e999 Y=2 Z=3", out _));
            Assert.IsFalse(EditorWindow.TryParseCoordinatesFromText("X=1 Y=2", out _));
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }

    [TestMethod]
    public async Task CameraAndActorClipboard_PasteIsUndoableAndRespectsReadOnly()
    {
        await LevelEditorTestHost.RunAsync(editor =>
        {
            IDataObject originalClipboard = Clipboard.GetDataObject();
            try
            {
                using var package = MEPackageHandler.CreateMemoryEmptyPackage("Coordinates.pcc", MEGame.LE2);
                var level = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
                level.WriteBinary(Level.Create(package.Game));
                var file = new OpenLevelFile(editor, package, level);
                editor.OpenFiles.Add(file);
                var export = LevelLightPreviewTests.Fixture.CreateExport(package, level, "Mesh", "StaticMeshActor", []);
                var actor = new TransformActor(editor, export) { OwningFile = file };
                editor.AddActor(actor);
                editor.SelectedActor = actor;
                var camera = new Vector3(1.2345678f, -2345.6789f, 10000.125f);
                editor.RenderContext.Camera.Position = camera;
                LevelEditorTestHost.Invoke(editor, "CopyCameraCoordinatesMenuItem_Click", null, new RoutedEventArgs());
                editor.PasteLocationCoordinatesButton_Click(null, new RoutedEventArgs());
                Assert.AreEqual(camera, actor.Location);
                Assert.IsTrue(editor.UndoHistory.CanUndo);
                Assert.IsNull(export.GetProperty<StructProperty>("Location"), "Pasting must remain an uncommitted editor edit.");
                editor.Undo();
                Assert.AreEqual(Vector3.Zero, actor.Location);
                Assert.IsFalse(editor.UndoHistory.CanUndo);
                editor.Redo();
                Assert.AreEqual(camera, actor.Location);
                editor.CopyLocationCoordinatesButton_Click(null, new RoutedEventArgs());
                Assert.AreEqual(EditorWindow.FormatLocationCoordinates(camera), Clipboard.GetText());
                file.IsReadOnly = true;
                Clipboard.SetText("X=3 Y=4 Z=5");
                editor.PasteLocationCoordinatesButton_Click(null, new RoutedEventArgs());
                Assert.AreEqual(camera, actor.Location);
                LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
            }
            finally
            {
                if (originalClipboard is null) Clipboard.Clear();
                else Clipboard.SetDataObject(originalClipboard, true);
            }
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    [DataRow("CameraActor", "Cameras")]
    [DataRow("SceneCapture2DActor", "Cameras")]
    [DataRow("SceneCaptureReflectActor", "Cameras")]
    [DataRow("WwiseAmbientSound", "Audio")]
    [DataRow("WwiseMicPosOrient", "Audio")]
    [DataRow("WwiseDistanceRTPC", "Audio")]
    [DataRow("AmbientSound", "Audio")]
    [DataRow("SFXPointOfInterest", "Gameplay")]
    [DataRow("BioLookAtTarget", "Gameplay")]
    [DataRow("BioStartPoint", "Gameplay")]
    [DataRow("BioMapNote", "Gameplay")]
    [DataRow("BioTrigger", "Gameplay")]
    [DataRow("BioSquadHoldMarker", "Navigation")]
    [DataRow("SFXEnemySpawnPoint", "Gameplay")]
    [DataRow("SFXOperation_ObjectiveSpawnPoint", "Gameplay")]
    [DataRow("SFXArmorNode", "Gameplay")]
    [DataRow("SFXMiningNode", "Gameplay")]
    [DataRow("SFXTreasureNode", "Gameplay")]
    [DataRow("SFXWeaponFactory", "Gameplay")]
    [DataRow("SFXWeaponModFactory", "Gameplay")]
    [DataRow("SFXWeaponModNode", "Gameplay")]
    [DataRow("SFXWeaponNode", "Gameplay")]
    [DataRow("SFXWeaponNode_BonusWeapon", "Gameplay")]
    [DataRow("SFXSignText", "Gameplay")]
    [DataRow("RB_ConstraintActor", "Gameplay")]
    [DataRow("RB_LineImpulseActor", "Gameplay")]
    [DataRow("RB_RadialForceActor", "Gameplay")]
    [DataRow("RB_RadialImpulseActor", "Gameplay")]
    [DataRow("RB_Thruster", "Gameplay")]
    [DataRow("TargetPoint", "Gameplay")]
    [DataRow("Note", "Gameplay")]
    [DataRow("PlayerStart", "Gameplay")]
    [DataRow("Location", "Gameplay")]
    [DataRow("BioStartLocation", "Gameplay")]
    [DataRow("NavigationPoint", "Navigation")]
    [DataRow("BioPathPoint", "Navigation")]
    [DataRow("PathTargetPoint", "Navigation")]
    [DataRow("Emitter", "Effects helpers")]
    [DataRow("BioEmitter", "Effects helpers")]
    [DataRow("HeightFog", "Effects helpers")]
    [DataRow("FogVolumeDensityInfo", "Effects helpers")]
    [DataRow("LensFlareSource", "Effects helpers")]
    [DataRow("WindDirectionalSource", "Effects helpers")]
    [DataRow("WindPointSource", "Effects helpers")]
    [DataRow("BioSunActor", "Effects helpers")]
    [DataRow("RadialBlurActor", "Effects helpers")]
    [DataRow("SFXAtlasSmokeActor", "Effects helpers")]
    public void SpatialHelpers_CategoryAloneControlsTheirDisplayAtDefaultOrigin(string className, string category)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Helpers.pcc", MEGame.LE2);
        var context = new HelperContext();
        using var cache = context.RenderContext.PackageCache;
        var export = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Helper", className,
            [new BoolProperty(true, "bHidden")]);
        var info = ActorClassification.Get(export);
        Assert.AreEqual(category, info.Category, className);
        using var actor = new EditorActorProxy(context, export, info);
        Assert.IsTrue(actor.HasSpatialRepresentation, "A missing Location property means the game's default origin for a known spatial actor.");
        Assert.AreEqual(Vector3.Zero, actor.Location);
        Assert.IsTrue(context.RenderContext.IsActorVisible(actor), "No selection or hidden-actor switch should be necessary.");
        context.RenderContext.GetCategoryState(category).IsVisible = false;
        Assert.IsFalse(context.RenderContext.IsActorVisible(actor));
        context.RenderContext.SetSelection([actor]);
        Assert.IsFalse(context.RenderContext.IsActorVisible(actor));
        context.RenderContext.GetCategoryState(category).IsVisible = true;
        Assert.IsTrue(context.RenderContext.IsActorVisible(actor));
        Assert.IsNull(export.GetProperty<StructProperty>("Location"));
    }

    [TestMethod]
    public void DataAndUnknownActors_DoNotGainFabricatedPositions()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Data.pcc", MEGame.LE2);
        var context = new HelperContext();
        using var cache = context.RenderContext.PackageCache;
        foreach (string name in new[] { "WorldInfo", "BioSquad", "CoverSlotMarker", "UnknownCustomData" })
        {
            var export = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Data", name, []);
            using var actor = new EditorActorProxy(context, export, ActorClassification.Get(export));
            Assert.IsFalse(actor.HasSpatialRepresentation, name);
            Assert.IsFalse(context.RenderContext.IsActorVisible(actor), name);
        }
    }

    [TestMethod]
    public void BioStageNodesAndCameras_DrawWithoutSelectingStage()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StageDisplay.pcc", MEGame.LE2);
        var context = new HelperContext();
        using var cache = context.RenderContext.PackageCache;
        var stageExport = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Stage", "BioStage", [new BoolProperty(true, "bHidden")]);
        var mesh = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Mesh", "SkeletalMesh", []);
        var skeleton = SkeletalMesh.Create();
        skeleton.RefSkeleton = [new MeshBone { Name = "node1", Orientation = Quaternion.Identity, ParentIndex = -1 },
            new MeshBone { Name = "cam1", Orientation = Quaternion.Identity, ParentIndex = -1 }];
        mesh.WriteBinary(skeleton);
        var component = LevelLightPreviewTests.Fixture.CreateExport(package, stageExport, "StageComponent", "SkeletalMeshComponent",
            [new ObjectProperty(mesh, "SkeletalMesh"), new BoolProperty(true, "HiddenGame")]);
        stageExport.WriteProperty(new ObjectProperty(component, "Mesh"));
        using var stage = new BioStageActorProxy(context, stageExport);
        Assert.AreEqual("Cinematics", stage.Category);
        Assert.IsTrue(context.RenderContext.IsActorVisible(stage));
        Assert.IsTrue(context.RenderContext.IsComponentVisible(stage.MeshComponent));
        stage.Render(context.RenderContext, RenderPass.Base);
        var lines = (IList)typeof(BatchedPrimitives).GetField("LineVerts", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(context.RenderContext.WorldPrimitives);
        Assert.IsGreaterThan(0, lines.Count, "Unselected stage nodes and cameras must produce visible markers.");
        int count = lines.Count;
        stage.Render(context.RenderContext, RenderPass.Hair);
        Assert.AreEqual(count, lines.Count, "Stage markers should be submitted once per frame.");
        context.RenderContext.GetCategoryState(stage.Category).IsVisible = false;
        Assert.IsFalse(context.RenderContext.IsActorVisible(stage));
    }

    [TestMethod]
    public async Task LegacySavedFilters_DoNotHideCategoriesOrRestoreRemovedModes()
    {
        const string legacy = "{\"ObjectRenderMode\":3,\"UseVisibleSetOnly\":true,\"VisibleActorKeys\":[],\"HiddenActorClasses\":[\"CameraActor\"],\"ShowCinematicActors\":false,\"ShowSoundPositions\":false,\"TurboCameraMovementEnabled\":true}";
        var state = JsonConvert.DeserializeObject<RecentViewState>(legacy);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            editor.RenderContext.GetCategoryState("Cameras").IsVisible = false;
            LevelEditorTestHost.Invoke(editor, "ApplyViewState", state);
            Assert.AreEqual(ObjectRenderMode.Full, editor.ObjectRenderMode);
            Assert.AreEqual(0, editor.RenderDistance);
            foreach (string name in new[] { "Cameras", "Cinematics", "Audio", "Gameplay", "Navigation", "Effects helpers" })
                Assert.IsTrue(editor.RenderContext.GetCategoryState(name).IsVisible, name);
            string rewritten = JsonConvert.SerializeObject(LevelEditorTestHost.Invoke(editor, "CaptureCurrentViewState"));
            Assert.IsFalse(rewritten.Contains("VisibleSet"));
            Assert.IsFalse(rewritten.Contains("TurboCamera"));
            return Task.CompletedTask;
        });
    }

    private sealed class TransformActor(IActorEditorContext context, ExportEntry export) : ActorProxy(context, export);

    private sealed class HelperContext : IActorEditorContext
    {
        public LevelEditorRenderContext RenderContext { get; } = new();
        public bool IsApplyingUndoRedo => true;
    }
}
