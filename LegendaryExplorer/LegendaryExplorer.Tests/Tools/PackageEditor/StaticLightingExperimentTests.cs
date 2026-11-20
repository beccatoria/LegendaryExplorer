using System.Linq;
using System.Threading.Tasks;
using LegendaryExplorer.Dialogs;
using LegendaryExplorer.Tools.PackageEditor.Experiments;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static LegendaryExplorerCore.Unreal.UnrealFlags;

namespace LegendaryExplorer.Tests.Tools.PackageEditor;

[TestClass]
public class StaticLightingExperimentTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void List_IncludesOnlyNonDynamicLights_InsideAndOutsideCollections_WithoutChangingExports()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StaticLights.pcc", MEGame.LE2);
        var collection = CreateExport(package, null, "Collection", "StaticLightCollectionActor", [new NameProperty("CollectionTag", "Tag")]);
        var point = CreateExport(package, collection, "Point", "PointLightComponent", [Channels(false)]);
        CreateExport(package, collection, "Spot", "SpotLightComponent", [Channels(false)]);
        var actor = CreateExport(package, null, "Actor", "DirectionalLight", [new NameProperty("StandaloneTag", "Tag")]);
        var directional = CreateExport(package, actor, "Directional", "DirectionalLightComponent", [Channels(false)]);
        CreateExport(package, null, "Sky", "SkyLightComponent", [Channels(false), new BoolProperty(false, "bEnabled")]);
        CreateExport(package, null, "DominantSpot", "DominantSpotLightComponent", [Channels(false)]);
        CreateExport(package, collection, "Dynamic", "PointLightComponent", [Channels(true)]);
        CreateExport(package, null, "NotALight", "StaticMeshComponent", [Channels(false)]);
        CreateExport(package, null, "Default__PointLightComponent", "PointLightComponent", [Channels(false)], isDefault: true);
        byte[] pointData = point.Data.ToArray();
        byte[] collectionData = collection.Data.ToArray();

        var items = PackageEditorExperimentsO.BuildStaticLightingItems(package);

        Assert.HasCount(5, items);
        Assert.HasCount(5, items.Select(item => item.Tag).Distinct());
        Assert.IsTrue(items.All(item => item.IsSelected));
        var collected = items.Single(item => item.Tag == point);
        StringAssert.Contains(collected.DisplayName, "Dynamic: False");
        StringAssert.Contains(collected.DisplayName, "Static lighting collection");
        StringAssert.Contains(collected.DisplayName, "CollectionTag");
        StringAssert.Contains(items.Single(item => item.Tag == directional).DisplayName, "StandaloneTag");
        CollectionAssert.AreEqual(pointData, point.Data);
        CollectionAssert.AreEqual(collectionData, collection.Data);
    }

    [TestMethod]
    public void List_ResolvesInheritedChannels_AndDoesNotTreatMissingOrUninitializedChannelsAsDisabled()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StaticLights.pcc", MEGame.LE2);
        var template = CreateExport(package, null, "Template", "PointLightComponent", [Channels(false)]);
        var inherited = CreateExport(package, null, "Inherited", "PointLightComponent", []);
        inherited.Archetype = template;
        var overridden = CreateExport(package, null, "Overridden", "PointLightComponent",
            [new StructProperty("LightingChannelContainer", new PropertyCollection { new BoolProperty(true, "Dynamic") }, "LightingChannels")]);
        overridden.Archetype = template;
        CreateExport(package, null, "MissingChannels", "SpotLightComponent", []);
        CreateExport(package, null, "MissingDynamic", "SpotLightComponent",
            [new StructProperty("LightingChannelContainer", new PropertyCollection { new BoolProperty(true, "bInitialized"), new BoolProperty(true, "Static") }, "LightingChannels")]);
        CreateExport(package, null, "Uninitialized", "PointLightComponent", [Channels(false, initialized: false)]);

        var items = PackageEditorExperimentsO.BuildStaticLightingItems(package);

        Assert.HasCount(2, items);
        Assert.IsTrue(items.Any(item => item.Tag == template));
        Assert.IsTrue(items.Any(item => item.Tag == inherited));
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1)]
    [DataRow(MEGame.LE2)]
    [DataRow(MEGame.LE3)]
    public void Disable_AddsOrUpdatesEnabledFlag_AndPreservesChannelsOtherPropertiesAndBinary(MEGame game)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StaticLights.pcc", game);
        using var cache = new PackageCache();
        var missing = CreateExport(package, null, "MissingEnabled", "PointLightComponent", [Channels(false), new FloatProperty(3, "Brightness")]);
        var enabled = CreateExport(package, null, "Enabled", "SpotLightComponent", [Channels(false), new BoolProperty(true, "bEnabled")]);
        var disabled = CreateExport(package, null, "Disabled", "SkyLightComponent", [Channels(false), new BoolProperty(false, "bEnabled")]);
        byte[] disabledData = disabled.Data.ToArray();
        byte[] originalBinary = [1, 2, 3, 4, 5, 6];
        missing.WriteBinary(originalBinary);
        missing.WriteProperty(new FloatProperty(7, "Brightness"));

        Assert.IsTrue(PackageEditorExperimentsO.DisableStaticLight(missing, cache));
        Assert.IsTrue(PackageEditorExperimentsO.DisableStaticLight(enabled, cache));
        Assert.IsFalse(PackageEditorExperimentsO.DisableStaticLight(disabled, cache));

        Assert.IsFalse(missing.GetProperty<BoolProperty>("bEnabled").Value);
        Assert.IsFalse(enabled.GetProperty<BoolProperty>("bEnabled").Value);
        Assert.HasCount(1, missing.GetProperties().Where(property => property.Name.Name == "bEnabled"));
        Assert.HasCount(1, enabled.GetProperties().Where(property => property.Name.Name == "bEnabled"));
        var channels = missing.GetProperty<StructProperty>("LightingChannels");
        Assert.IsTrue(channels.GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsTrue(channels.GetProp<BoolProperty>("Static").Value);
        Assert.IsFalse(channels.GetProp<BoolProperty>("Dynamic").Value);
        Assert.AreEqual(7f, missing.GetProperty<FloatProperty>("Brightness").Value);
        CollectionAssert.AreEqual(originalBinary, missing.GetBinaryData());
        CollectionAssert.AreEqual(disabledData, disabled.Data);
        byte[] updatedData = missing.Data.ToArray();
        Assert.IsFalse(PackageEditorExperimentsO.DisableStaticLight(missing, cache));
        CollectionAssert.AreEqual(updatedData, missing.Data);
    }

    [TestMethod]
    public void Disable_AddsExplicitInstanceProperty_WhenDisabledFlagIsInherited()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StaticLights.pcc", MEGame.LE2);
        using var cache = new PackageCache();
        var template = CreateExport(package, null, "Template", "PointLightComponent", [Channels(false), new BoolProperty(false, "bEnabled")]);
        var light = CreateExport(package, null, "Inherited", "PointLightComponent", []);
        light.Archetype = template;
        byte[] templateData = template.Data.ToArray();

        Assert.IsTrue(PackageEditorExperimentsO.DisableStaticLight(light, cache));

        Assert.IsFalse(light.GetProperty<BoolProperty>("bEnabled").Value);
        Assert.IsNull(light.GetProperty<StructProperty>("LightingChannels"));
        Assert.AreSame(template, light.Archetype);
        CollectionAssert.AreEqual(templateData, template.Data);
    }

    [TestMethod]
    public void Disable_RechecksDynamicChannel_AndRejectsOtherClassesWithoutChangingThem()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StaticLights.pcc", MEGame.LE2);
        using var cache = new PackageCache();
        var light = CreateExport(package, null, "InitiallyStatic", "PointLightComponent", [Channels(false)]);
        Assert.AreSame(light, PackageEditorExperimentsO.BuildStaticLightingItems(package).Single().Tag);
        light.WriteProperty(Channels(true));
        byte[] dynamicData = light.Data.ToArray();
        var other = CreateExport(package, null, "Other", "StaticMeshComponent", [Channels(false)]);
        byte[] otherData = other.Data.ToArray();

        Assert.IsFalse(PackageEditorExperimentsO.DisableStaticLight(light, cache));
        Assert.IsFalse(PackageEditorExperimentsO.DisableStaticLight(other, cache));

        CollectionAssert.AreEqual(dynamicData, light.Data);
        CollectionAssert.AreEqual(otherData, other.Data);
    }

    [STATestMethod]
    public void Selection_DisablesOnlyCheckedNonDynamicLights_AndPreservesCollectionAndUncheckedExports()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("StaticLights.pcc", MEGame.LE2);
        using var cache = new PackageCache();
        var collection = CreateExport(package, null, "Collection", "StaticLightCollectionActor", []);
        var selected = CreateExport(package, collection, "Selected", "PointLightComponent", [Channels(false)]);
        var uncheckedLight = CreateExport(package, null, "Unchecked", "SpotLightComponent", [Channels(false)]);
        var dynamicLight = CreateExport(package, collection, "Dynamic", "PointLightComponent", [Channels(true)]);
        byte[] uncheckedData = uncheckedLight.Data.ToArray();
        byte[] dynamicData = dynamicLight.Data.ToArray();
        byte[] collectionData = collection.Data.ToArray();
        var items = PackageEditorExperimentsO.BuildStaticLightingItems(package);
        var dialog = new CheckedListDialog(items, "turn off static lighting", "Test", null);
        try
        {
            Assert.HasCount(2, dialog.GetSelectedItems());
            dialog.SetVisibleItemsSelected(false);
            Assert.IsEmpty(dialog.GetSelectedItems());
            dialog.SetVisibleItemsSelected(true);
            items.Single(item => item.Tag == uncheckedLight).IsSelected = false;
            Assert.AreSame(selected, dialog.GetSelectedItems().Single().Tag);
            foreach (var item in dialog.GetSelectedItems())
            {
                Assert.IsTrue(PackageEditorExperimentsO.DisableStaticLight((ExportEntry)item.Tag, cache));
            }
            Assert.IsFalse(selected.GetProperty<BoolProperty>("bEnabled").Value);
            CollectionAssert.AreEqual(uncheckedData, uncheckedLight.Data);
            CollectionAssert.AreEqual(dynamicData, dynamicLight.Data);
            CollectionAssert.AreEqual(collectionData, collection.Data);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static StructProperty Channels(bool dynamic, bool initialized = true) => new("LightingChannelContainer",
        new PropertyCollection { new BoolProperty(initialized, "bInitialized"), new BoolProperty(true, "Static"),
            new BoolProperty(dynamic, "Dynamic") }, "LightingChannels");

    private static ExportEntry CreateExport(IMEPackage package, IEntry parent, string name, string className,
        PropertyCollection properties, bool isDefault = false)
    {
        var classImport = new ImportEntry(package) { ObjectName = className, ClassName = "Class", PackageFile = "Engine" };
        package.AddImport(classImport);
        int prePropertySize = isDefault || !className.EndsWith("Component") ? 4 : className == "DominantSpotLightComponent" ? 12 : 8;
        var export = new ExportEntry(package, parent, name, prePropBinary: new byte[prePropertySize], properties: properties) { Class = classImport };
        if (isDefault) export.ObjectFlags |= EObjectFlags.ClassDefaultObject;
        package.AddExport(export);
        return export;
    }
}
