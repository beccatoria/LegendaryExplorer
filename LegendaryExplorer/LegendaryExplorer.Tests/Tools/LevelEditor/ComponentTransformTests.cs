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
    public void ActorDisplayEligibility_UsesMembershipDistanceAndObjectMode()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("VisibilityPolicy.pcc", MEGame.LE3);
        var export = CreateExport(package, null, "Actor", "Actor", []);
        using var actor = new TestActor(export);
        Assert.AreSame(actor.VisibilityKey, actor.VisibilityKey);
        var context = new LevelEditorRenderContext { UseVisibleSetOnly = true, VisibleSetDistance = 10 };
        context.Camera.Position = Vector3.Zero;
        Assert.IsFalse(context.IsActorVisible(actor));

        context.Visibility.VisibleActorKeys.Add(EditorVisibilityState.GetActorKey(package.FilePath, export.UIndex));
        Assert.IsTrue(context.IsActorVisible(actor));
        actor.Location = new Vector3(11, 0, 0);
        Assert.IsFalse(context.IsActorVisible(actor));

        context.UseVisibleSetOnly = false;
        Assert.IsTrue(context.IsActorVisible(actor));
        context.HideOrdinaryMeshes = true;
        Assert.IsFalse(context.IsActorVisible(actor));
    }

    [TestMethod]
    public void ActorVisibility_RepeatedModeChangesRetainSelectiveMembershipInTopDownView()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("VisibilityModes.pcc", MEGame.LE2);
        using var first = new TestActor(CreateExport(package, null, "First", "Actor", []));
        using var second = new TestActor(CreateExport(package, null, "Second", "Actor", []));
        var context = new LevelEditorRenderContext { VisibleSetDistance = 5000 };
        context.Camera.IsOrthographic = true;
        context.Camera.Position = new Vector3(0, 0, 40000);
        context.Visibility.RegisterActor(first.VisibilityKey, "Actor");
        context.Visibility.SetActorVisibility(second.VisibilityKey, false);
        for (int i = 0; i < 10; i++)
        {
            context.UseVisibleSetOnly = false;
            Assert.IsTrue(context.IsActorVisible(first));
            Assert.IsTrue(context.IsActorVisible(second));
            context.UseVisibleSetOnly = true;
            Assert.IsTrue(context.IsActorVisible(first));
            Assert.IsFalse(context.IsActorVisible(second));
        }
        context.Visibility.VisibleActorKeys.Clear();
        Assert.IsFalse(context.IsActorVisible(first));
        context.Visibility.RegisterActor(first.VisibilityKey, "Actor");
        Assert.IsTrue(context.IsActorVisible(first));
        Assert.IsFalse(context.IsActorVisible(second));
    }

    [TestMethod]
    public void LightMarkerEligibility_UsesGlobalToggleAndDistance()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("VisibilityPolicy.pcc", MEGame.LE3);
        var export = CreateExport(package, null, "Light", "Actor", []);
        using var actor = new TestLightActor(export);
        var context = new LevelEditorRenderContext { ShowLights = true, LightRenderDistance = 10, HideOrdinaryMeshes = true };
        context.Camera.Position = Vector3.Zero;
        Assert.IsTrue(context.IsActorVisible(actor));
        context.ShowLights = false;
        Assert.IsFalse(context.IsActorVisible(actor));
        context.ShowLights = true;
        actor.Location = new Vector3(11, 0, 0);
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

    private sealed class TestLightActor : ActorProxy
    {
        public TestLightActor(ExportEntry export) : base(new TestContextForActor(), export)
        {
            IsLight = true;
        }
    }

    private sealed class TestContextForActor : IActorEditorContext
    {
        public LevelEditorRenderContext RenderContext { get; } = new();
        public bool IsApplyingUndoRedo => true;
    }
}
