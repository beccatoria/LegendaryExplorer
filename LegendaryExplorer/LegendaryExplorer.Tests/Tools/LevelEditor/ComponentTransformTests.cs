using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Numerics;
using System.Threading.Tasks;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class ComponentTransformTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context)
    {
        LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);
    }

    [TestMethod]
    public void ActorHiddenFlag_IsReadWithoutChangingProperties()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ComponentTests.pcc", MEGame.LE3);
        var export = CreateExport(package, null, "Actor", "Actor", [new BoolProperty(true, "bHidden")]);
        using var actor = new TestActor(export);

        Assert.IsTrue(actor.IsHidden);
        Assert.IsTrue(export.GetProperty<BoolProperty>("bHidden").Value);
    }

    [TestMethod]
    public void ComponentHiddenFlag_IsSeparateFromActorHiddenFlag()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ComponentTests.pcc", MEGame.LE3);
        var export = CreateExport(package, null, "Actor", "Actor", []);
        using var actor = new TestActor(export);
        var componentExport = CreateExport(package, export, "Body", "SkeletalMeshComponent", [new BoolProperty(true, "HiddenGame")]);
        using var component = new SkeletalMeshComponentProxy(actor.Editor.RenderContext, componentExport, actor);

        Assert.IsFalse(actor.IsHidden);
        Assert.IsTrue(component.HiddenGame);
    }

    [TestMethod]
    public void AnimationParent_PreservesChildOffsetWhenActorMoves()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ComponentTests.pcc", MEGame.LE3);
        var export = CreateExport(package, null, "Actor", "Actor", []);
        using var actor = new TestActor(export);
        var bodyExport = CreateExport(package, export, "Body", "SkeletalMeshComponent",
            [CommonStructs.Vector3Prop(new Vector3(10, 0, 0), "Translation")]);
        var body = new SkeletalMeshComponentProxy(actor.Editor.RenderContext, bodyExport, actor);
        actor.Components.Add(body);
        var hairExport = CreateExport(package, export, "Hair", "SkeletalMeshComponent",
            [new ObjectProperty(bodyExport.UIndex, "ParentAnimComponent"), CommonStructs.Vector3Prop(new Vector3(0, 5, 0), "Translation")]);
        var hair = new SkeletalMeshComponentProxy(actor.Editor.RenderContext, hairExport, actor);
        actor.Components.Add(hair);

        Assert.AreEqual(new Vector3(10, 5, 0), hair.LocalToWorld.Translation);
        actor.Location = new Vector3(100, 200, 300);
        Assert.AreEqual(new Vector3(110, 205, 300), hair.LocalToWorld.Translation);
        actor.Location = Vector3.Zero;
        Assert.AreEqual(new Vector3(10, 5, 0), hair.LocalToWorld.Translation);
    }

    [TestMethod]
    public void DisabledAnimationParent_UsesActorTransform()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ComponentTests.pcc", MEGame.LE3);
        var export = CreateExport(package, null, "Actor", "Actor", []);
        using var actor = new TestActor(export);
        var bodyExport = CreateExport(package, export, "Body", "SkeletalMeshComponent",
            [CommonStructs.Vector3Prop(new Vector3(10, 0, 0), "Translation")]);
        var body = new SkeletalMeshComponentProxy(actor.Editor.RenderContext, bodyExport, actor);
        actor.Components.Add(body);
        var hairExport = CreateExport(package, export, "Hair", "SkeletalMeshComponent",
            [new ObjectProperty(bodyExport.UIndex, "ParentAnimComponent"), new BoolProperty(false, "bTransformFromAnimParent"),
             CommonStructs.Vector3Prop(new Vector3(0, 5, 0), "Translation")]);
        var hair = new SkeletalMeshComponentProxy(actor.Editor.RenderContext, hairExport, actor);
        actor.Components.Add(hair);

        actor.Location = new Vector3(100, 200, 300);
        Assert.AreEqual(new Vector3(100, 205, 300), hair.LocalToWorld.Translation);
    }

    [TestMethod]
    public void RenderDistance_AppliesToSelectedActorsAndZeroMeansUnlimited()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Distance.pcc", MEGame.LE3);
        using var actor = new TestActor(CreateExport(package, null, "Actor", "Actor", []));
        var context = actor.Editor.RenderContext;
        using var cache = context.PackageCache;
        context.RenderDistance = 10;
        context.Camera.Position = Vector3.Zero;
        actor.Location = new Vector3(10, 0, 0);
        Assert.IsTrue(context.IsActorVisible(actor));
        actor.Location = new Vector3(11, 0, 0);
        context.SelectedActor = actor;
        Assert.IsFalse(context.IsActorVisible(actor));
        context.RenderDistance = 0;
        Assert.IsTrue(context.IsActorVisible(actor));
        context.GetCategoryState(actor.Category).IsVisible = false;
        Assert.IsFalse(context.IsActorVisible(actor), "Selection must not bypass the category eye.");
        context.GetCategoryState(actor.Category).IsVisible = true;
        context.HideOrdinaryMeshes = true;
        Assert.IsFalse(context.IsActorVisible(actor));
    }

    [TestMethod]
    public void TopDownRenderDistance_UsesHorizontalDistance()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("TopDown.pcc", MEGame.LE2);
        using var actor = new TestActor(CreateExport(package, null, "Actor", "Actor", []));
        var context = actor.Editor.RenderContext;
        using var cache = context.PackageCache;
        context.RenderDistance = 5000;
        context.Camera.Position = new Vector3(0, 0, 40000);
        Assert.IsFalse(context.IsActorVisible(actor));
        context.Camera.IsOrthographic = true;
        Assert.IsTrue(context.IsActorVisible(actor));
        actor.Location = new Vector3(5001, 0, 0);
        Assert.IsFalse(context.IsActorVisible(actor));
    }

    private static ExportEntry CreateExport(IMEPackage package, IEntry parent, string name, string className, PropertyCollection properties)
    {
        var classImport = new ImportEntry(package)
        {
            ObjectName = className,
            ClassName = "Class",
            PackageFile = "Engine"
        };
        package.AddImport(classImport);
        byte[] prePropertyBinary = className.EndsWith("Component") ? new byte[8] : new byte[4];
        var export = new ExportEntry(package, parent, name, prePropBinary: prePropertyBinary, properties: properties) { Class = classImport };
        package.AddExport(export);
        return export;
    }

    private sealed class TestActor(ExportEntry export) : ActorProxy(new TestContextForActor(), export);

    private sealed class TestContextForActor : IActorEditorContext
    {
        public LevelEditorRenderContext RenderContext { get; } = new();
        public bool IsApplyingUndoRedo => true;
    }
}
