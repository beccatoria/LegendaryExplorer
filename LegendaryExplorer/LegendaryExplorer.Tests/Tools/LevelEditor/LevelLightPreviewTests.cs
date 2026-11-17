using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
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
public class LevelLightPreviewTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void PendingLightEdits_PreviewWithoutWritingExportsAndKeepHiddenLightsHidden()
    {
        using var fixture = new Fixture(3);
        fixture.Context.Visibility.SetActorVisibility(fixture.Actors[1].VisibilityKey, false);
        fixture.Context.RefreshLightVisibility();
        var originals = fixture.File.Lights.ToArray();
        foreach (var actor in fixture.Actors) actor.Light.Brightness = 4;
        Assert.HasCount(2, fixture.Context.GetLights(out _));
        for (int i = 0; i < fixture.Actors.Count; i++)
        {
            var actor = fixture.Actors[i];
            var preview = fixture.File.Lighting.Find(actor.Light.Component);
            Assert.AreEqual(originals[i].Color * 2, preview.Color);
            Assert.AreEqual(2f, actor.Light.Component.GetProperty<FloatProperty>("Brightness").Value);
            Assert.IsTrue(actor.IsDirty);
        }
        fixture.Context.ShowLights = false;
        fixture.Context.RefreshLightVisibility();
        Assert.HasCount(3, fixture.Context.GetLights(out _));
        fixture.Context.ShowLights = true;
        fixture.Context.RefreshLightVisibility();
        Assert.HasCount(2, fixture.Context.GetLights(out _));
    }

    [TestMethod]
    public void ExternalLightChanges_KeepPendingFieldsAndAdoptFreshUntouchedSettings()
    {
        using var fixture = new Fixture(1);
        var actor = fixture.Actors[0];
        var component = actor.Light.Component;
        var originalColor = fixture.File.Lights[0].Color;
        actor.Light.Brightness = 4;
        component.WriteProperty(new FloatProperty(200, "Radius"));
        Assert.IsTrue(actor.TryRefreshPreview(component.FileRef, [component.UIndex]));
        var preview = fixture.File.Lighting.Find(component);
        Assert.AreEqual(200f, preview.Radius, "A fresh saved radius must not become an unintended pending edit.");
        Assert.AreEqual(originalColor * 2, preview.Color);
        Assert.AreEqual(200f, actor.Light.Radius);
        Assert.AreEqual(4f, actor.Light.Brightness);
        Assert.AreEqual(2f, component.GetProperty<FloatProperty>("Brightness").Value);
        actor.Light.Brightness = 2;
        Assert.IsFalse(actor.Light.HasChanges);
        Assert.AreEqual(200f, fixture.File.Lighting.Find(component).Radius);
    }

    [TestMethod]
    public void LightTransformAndColor_PreviewThroughTheFileAndRevertWithoutWrites()
    {
        using var fixture = new Fixture(1);
        var actor = fixture.Actors[0];
        var component = actor.Light.Component;
        var initial = fixture.File.Lights[0];
        var initialColor = actor.Light.Color;
        actor.Location = new Vector3(10, 20, 30);
        actor.Light.Color = System.Windows.Media.Colors.Red;
        actor.Light.Radius = 200;
        var preview = fixture.File.Lighting.Find(component);
        Assert.AreEqual(actor.Location, preview.Position);
        Assert.AreEqual(new Vector3(2, 0, 0), preview.Color);
        Assert.AreEqual(200f, preview.Radius);
        Assert.IsNull(component.GetProperty<StructProperty>("LightColor"));
        Assert.AreEqual(100f, component.GetProperty<FloatProperty>("Radius").Value);
        Assert.IsNull(actor.Export.GetProperty<StructProperty>("Location"));
        actor.Location = Vector3.Zero;
        actor.Light.Color = initialColor;
        actor.Light.Radius = 100;
        preview = fixture.File.Lighting.Find(component);
        Assert.AreEqual(initial.Position, preview.Position);
        Assert.AreEqual(initial.Color, preview.Color);
        Assert.IsFalse(actor.IsDirty);
    }

    [TestMethod]
    public void CancelledMaterialPreparation_RemovesPendingWorkAndModelDisposalReleasesIt()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("PendingShaders.pcc", MEGame.LE3);
        var context = new LevelEditorRenderContext();
        var export = Fixture.CreateExport(package, null, "Material", "MaterialInstanceConstant", []);
        var material = new MaterialRenderProxy(context, export);
        material.QueueGameShaderLoad(ELightMapType.LMT_None);
        material.QueueGameShaderLoad(ELightMapType.LMT_None);
        Assert.IsTrue(context.HasPendingGameShaderLoads);
        material.CancelPendingShaderLoad();
        Assert.IsFalse(context.HasPendingGameShaderLoads);
        var preview = new ModelPreview<LEVertex>(context, new Mesh<LEVertex>(null, [], []));
        var tracked = new TrackedMaterial(context, export, material);
        preview.Materials.Add("tracked", tracked);
        material.QueueGameShaderLoad(ELightMapType.LMT_None);
        preview.Dispose();
        Assert.IsTrue(tracked.Released);
        Assert.IsFalse(context.HasPendingGameShaderLoads);
    }

    [TestMethod]
    public void FailedConstructionScope_RemovesNewRegistrationsAndPreservesExistingMaterials()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ShaderRollback.pcc", MEGame.LE3);
        var context = new LevelEditorRenderContext();
        var export = Fixture.CreateExport(package, null, "Material", "MaterialInstanceConstant", []);
        var original = new MaterialRenderProxy(context, export);
        original.QueueGameShaderLoad(ELightMapType.LMT_None);
        using (context.TrackSceneLoadResources())
        {
            var incomplete = new MaterialRenderProxy(context, export);
            incomplete.QueueGameShaderLoad(ELightMapType.LMT_None);
        }
        Assert.IsTrue(context.HasPendingGameShaderLoads);
        original.CancelPendingShaderLoad();
        Assert.IsFalse(context.HasPendingGameShaderLoads, "The failed construction's material retained a pending reference.");
        using (var scope = context.TrackSceneLoadResources())
        {
            original.QueueGameShaderLoad(ELightMapType.LMT_None);
            scope.Commit();
        }
        Assert.IsTrue(context.HasPendingGameShaderLoads);
        original.CancelPendingShaderLoad();
    }

    private sealed class TrackedMaterial(MeshRenderContext context, ExportEntry export, MaterialRenderProxy proxy)
        : ModelPreviewMaterial<LEVertex>(context, export)
    {
        public bool Released { get; private set; }
        protected override LegendaryExplorerCore.Unreal.Classes.MaterialInstanceConstantLevelEditor CreateMaterial(MeshRenderContext renderContext, ExportEntry entry)
            => new(entry, renderContext.PackageCache);
        public override void ReleasePendingShaders() { Released = true; proxy.CancelPendingShaderLoad(); }
        public override void RenderSection(ModelPreviewLOD<LEVertex> lod, ModelPreviewSection section, MeshRenderContext context) { }
    }

    internal sealed class Fixture : IDisposable, IActorEditorContext
    {
        private readonly IMEPackage package = MEPackageHandler.CreateMemoryEmptyPackage("LightFrames.pcc", MEGame.LE2);
        public List<LightActorProxy> Actors { get; } = [];
        public OpenLevelFile File { get; }
        public LevelEditorRenderContext Context { get; } = new() { ShowLights = true, UseVisibleSetOnly = true };
        public LevelEditorRenderContext RenderContext => Context;
        public bool IsApplyingUndoRedo => true;

        public Fixture(int count)
        {
            var levelExport = CreateExport(package, null, "PersistentLevel", "Level", []);
            File = new OpenLevelFile(null, package, levelExport);
            var level = Level.Create(package.Game);
            for (int i = 0; i < count; i++)
            {
                var actorExport = CreateExport(package, null, $"Actor{i}", "PointLight", []);
                var componentExport = CreateExport(package, actorExport, $"Light{i}", "PointLightComponent",
                    [new FloatProperty(2, "Brightness"), new FloatProperty(100, "Radius")]);
                actorExport.WriteProperty(new ObjectProperty(componentExport, "LightComponent"));
                var actor = new LightActorProxy(this, actorExport) { OwningFile = File };
                Actors.Add(actor);
                File.Actors.Add(actor);
                level.Actors.Add(actorExport.UIndex);
                Context.Visibility.SetActorVisibility(actor.VisibilityKey, true);
            }
            levelExport.WriteBinary(level);
            File.ReloadLights(levelExport.GetBinaryData<Level>(), Context);
        }

        public void OnLightEdited(ILightProxy light) => File?.UpdateLight(light, Context);

        public static ExportEntry CreateExport(IMEPackage package, IEntry parent, string name, string className, PropertyCollection props)
        {
            var classImport = new ImportEntry(package) { ObjectName = className, ClassName = "Class", PackageFile = "Engine" };
            package.AddImport(classImport);
            var export = new ExportEntry(package, parent, name, prePropBinary: new byte[className.EndsWith("Component") ? 8 : 4], properties: props) { Class = classImport };
            package.AddExport(export);
            return export;
        }

        public void Dispose()
        {
            File.Dispose();
            Context.UnloadLevel();
            package.Dispose();
        }
    }
}
