using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Numerics;
using System.Threading.Tasks;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LevelLightingOwnershipTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context)
    {
        LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);
    }

    [TestMethod]
    public void RemovingFileLights_RetainsOtherFilesAndChangesVersion()
    {
        using var firstPackage = MEPackageHandler.CreateMemoryEmptyPackage("FirstLevel.pcc", MEGame.LE2);
        using var secondPackage = MEPackageHandler.CreateMemoryEmptyPackage("SecondLevel.pcc", MEGame.LE2);
        var context = new LevelEditorRenderContext();
        var firstLight = CreateLight(firstPackage, context.PackageCache);
        var secondLight = CreateLight(secondPackage, context.PackageCache);
        Assert.IsNotNull(firstLight);
        Assert.IsNotNull(secondLight);
        context.AddLights([firstLight]);
        context.AddLights([secondLight]);
        Assert.HasCount(2, context.GetLights(out int beforeVersion));

        context.RemoveLights([firstLight]);

        var remaining = context.GetLights(out int afterVersion);
        Assert.HasCount(1, remaining);
        Assert.AreSame(secondLight, remaining[0]);
        Assert.IsTrue(afterVersion > beforeVersion);
    }

    [TestMethod]
    public void UnloadLevel_ClearsLightReferencesAndChangesVersion()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("FirstLevel.pcc", MEGame.LE2);
        var context = new LevelEditorRenderContext();
        var light = CreateLight(package, context.PackageCache);
        Assert.IsNotNull(light);
        context.AddLights([light]);
        context.GetLights(out int beforeVersion);

        context.UnloadLevel();

        Assert.HasCount(0, context.GetLights(out int afterVersion));
        Assert.IsTrue(afterVersion > beforeVersion);
    }

    [TestMethod]
    public void MarkerCategoryAndRenderDistance_DoNotExtinguishLevelLights()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("LightPolicy.pcc", MEGame.LE2);
        var context = new LevelEditorRenderContext { RenderDistance = 1 };
        using var cache = context.PackageCache;
        var light = CreateLight(package, cache);
        context.AddLights([light]);
        context.GetLights(out int initialVersion);
        context.GetCategoryState("Lights").IsVisible = false;
        context.Camera.Position = new Vector3(10000);
        CollectionAssert.AreEqual(new[] { light }, context.GetLights(out int afterVersion));
        Assert.AreEqual(initialVersion, afterVersion);
        var replacement = SceneLight.Create(light.Export, "PointLight", cache, Matrix4x4.Identity);
        context.ReplaceLights([light], [replacement]);
        CollectionAssert.AreEqual(new[] { replacement }, context.GetLights(out int replacedVersion));
        Assert.IsTrue(replacedVersion > afterVersion);
        context.RemoveLights([replacement]);
        Assert.IsEmpty(context.GetLights(out _));
    }

    private static SceneLight CreateLight(IMEPackage package, PackageCache cache, ExportEntry owner = null)
    {
        var classImport = new ImportEntry(package)
        {
            ObjectName = "PointLightComponent",
            ClassName = "Class",
            PackageFile = "Engine"
        };
        package.AddImport(classImport);
        var export = new ExportEntry(package, owner, "TestLight", prePropBinary: new byte[8], properties: []) { Class = classImport };
        package.AddExport(export);
        return SceneLight.Create(export, "PointLight", cache, Matrix4x4.Identity);
    }
}
