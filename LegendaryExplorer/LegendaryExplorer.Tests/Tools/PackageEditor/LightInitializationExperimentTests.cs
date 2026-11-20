using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using LegendaryExplorer.Dialogs;
using LegendaryExplorer.Tools.PackageEditor.Experiments;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static LegendaryExplorerCore.Unreal.UnrealFlags;

namespace LegendaryExplorer.Tests.Tools.PackageEditor;

[TestClass]
public class LightInitializationExperimentTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void List_IncludesCollectionMembersAndStandaloneLightTypesOnce_WithoutChangingExports()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Lights.pcc", MEGame.LE2);
        var collection = CreateExport(package, null, "Collection", "StaticLightCollectionActor", [new NameProperty("CollectionTag", "Tag")]);
        var collectedPoint = CreateExport(package, collection, "Point", "PointLightComponent", [Channels(false)]);
        var collectedSpot = CreateExport(package, collection, "Spot", "SpotLightComponent", [Channels(true)]);
        collection.WriteProperty(new ArrayProperty<ObjectProperty>(
            [new ObjectProperty(collectedPoint), new ObjectProperty(collectedSpot), new ObjectProperty(collectedPoint)], "LightComponents"));
        byte[] collectionBinary = [1, 2, 3, 4];
        collection.WriteBinary(collectionBinary); // Scanning must not require collection transform binary.
        var actor = CreateExport(package, null, "LightActor", "DirectionalLight", [new NameProperty("StandaloneTag", "Tag")]);
        var directional = CreateExport(package, actor, "Directional", "DirectionalLightComponent", [Channels(false)]);
        CreateExport(package, null, "Sky", "SkyLightComponent", [Channels(true)]);
        CreateExport(package, null, "DominantSpot", "DominantSpotLightComponent", [Channels(false)]);
        CreateExport(package, null, "NotALight", "StaticMeshComponent", [Channels(false)]);
        CreateExport(package, null, "Default__PointLightComponent", "PointLightComponent", [], isDefault: true);
        byte[] originalData = collectedPoint.Data.ToArray();

        var items = PackageEditorExperimentsO.BuildLightInitializationItems(package);

        Assert.HasCount(5, items);
        Assert.HasCount(5, items.Select(item => item.Tag).Distinct());
        Assert.IsTrue(items.All(item => item.IsSelected));
        var collectionItem = items.Single(item => item.Tag == collectedPoint);
        StringAssert.Contains(collectionItem.DisplayName, "LightingChannels.bInitialized: False");
        StringAssert.Contains(collectionItem.DisplayName, "Static lighting collection");
        StringAssert.Contains(collectionItem.DisplayName, "CollectionTag");
        var standaloneItem = items.Single(item => item.Tag == directional);
        StringAssert.Contains(standaloneItem.DisplayName, "Outside static lighting collection");
        StringAssert.Contains(standaloneItem.DisplayName, "StandaloneTag");
        CollectionAssert.AreEqual(originalData, collectedPoint.Data);
        CollectionAssert.AreEqual(collectionBinary, collection.GetBinaryData());
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1)]
    [DataRow(MEGame.LE2)]
    [DataRow(MEGame.LE3)]
    public void Initialize_SetsOnlyNestedFlag_AndPreservesChannelsOtherPropertiesAndBinary(MEGame game)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Lights.pcc", game);
        var light = CreateExport(package, null, "Point", "PointLightComponent",
            [Channels(false), new FloatProperty(3, "Brightness"), new BoolProperty(false, "bInitialized")]);
        byte[] originalBinary = [1, 2, 3, 4, 5, 6];
        light.WriteBinary(originalBinary);
        light.WriteProperty(new FloatProperty(7, "Brightness"));

        Assert.IsTrue(PackageEditorExperimentsO.InitializeLight(light));

        var properties = light.GetProperties();
        var channels = properties.GetProp<StructProperty>("LightingChannels");
        Assert.IsTrue(channels.GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsFalse(channels.GetProp<BoolProperty>("Static").Value);
        Assert.IsTrue(channels.GetProp<BoolProperty>("Dynamic").Value);
        Assert.IsFalse(channels.GetProp<BoolProperty>("BSP").Value);
        Assert.AreEqual(7f, properties.GetProp<FloatProperty>("Brightness").Value);
        Assert.IsFalse(properties.GetProp<BoolProperty>("bInitialized").Value);
        CollectionAssert.AreEqual(originalBinary, light.GetBinaryData());
        byte[] initializedData = light.Data.ToArray();
        Assert.IsFalse(PackageEditorExperimentsO.InitializeLight(light));
        CollectionAssert.AreEqual(initializedData, light.Data);
    }

    [TestMethod]
    public void List_ResolvesInheritedFlags_AndInitializeOverridesTheInstanceOnly()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Lights.pcc", MEGame.LE2);
        var template = CreateExport(package, null, "Template", "PointLightComponent", [Channels(false)]);
        var inheritedFalse = CreateExport(package, null, "InheritedFalse", "PointLightComponent",
            [new StructProperty("LightingChannelContainer", new PropertyCollection { new BoolProperty(true, "Static") }, "LightingChannels")]);
        inheritedFalse.Archetype = template;
        var initializedTemplate = CreateExport(package, null, "InitializedTemplate", "PointLightComponent", [Channels(true)]);
        var inheritedTrue = CreateExport(package, null, "InheritedTrue", "PointLightComponent", []);
        inheritedTrue.Archetype = initializedTemplate;
        byte[] templateData = template.Data.ToArray();

        var items = PackageEditorExperimentsO.BuildLightInitializationItems(package);

        StringAssert.Contains(items.Single(item => item.Tag == inheritedFalse).DisplayName, "False (inherited/default)");
        StringAssert.Contains(items.Single(item => item.Tag == inheritedTrue).DisplayName, "True (inherited/default)");
        Assert.IsTrue(PackageEditorExperimentsO.InitializeLight(inheritedFalse));
        Assert.IsTrue(inheritedFalse.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsTrue(inheritedFalse.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("Static").Value);
        CollectionAssert.AreEqual(templateData, template.Data);
        Assert.AreSame(template, inheritedFalse.Archetype);
        Assert.IsTrue(PackageEditorExperimentsO.InitializeLight(inheritedTrue));
        Assert.IsTrue(inheritedTrue.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsNull(inheritedTrue.GetProperty<BoolProperty>("bInitialized"));
    }

    [TestMethod]
    public void Initialize_AddsMissingFlagOrStruct_AndRejectsOtherClasses()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Lights.pcc", MEGame.LE2);
        var missingFlag = CreateExport(package, null, "MissingFlag", "SpotLightComponent",
            [new StructProperty("LightingChannelContainer", new PropertyCollection { new BoolProperty(false, "Static") }, "LightingChannels")]);
        var missingStruct = CreateExport(package, null, "MissingStruct", "SkyLightComponent", []);
        var other = CreateExport(package, null, "Other", "StaticMeshComponent", [Channels(false)]);

        Assert.IsTrue(PackageEditorExperimentsO.InitializeLight(missingFlag));
        Assert.IsFalse(missingFlag.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("Static").Value);
        Assert.IsTrue(PackageEditorExperimentsO.InitializeLight(missingStruct));
        Assert.IsTrue(missingStruct.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsFalse(PackageEditorExperimentsO.InitializeLight(other));
        Assert.IsFalse(other.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
    }

    [STATestMethod]
    public void Filters_UnselectHiddenLights_AndApplyChangesOnlyVisibleCheckedLights()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Lights.pcc", MEGame.LE2);
        var collection = CreateExport(package, null, "Collection", "StaticLightCollectionActor", []);
        var selected = CreateExport(package, collection, "Selected", "PointLightComponent", [Channels(false)]);
        var uncheckedLight = CreateExport(package, null, "Unchecked", "SpotLightComponent", [Channels(false)]);
        var alreadyTrue = CreateExport(package, null, "AlreadyTrue", "SkyLightComponent", [Channels(true)]);
        byte[] uncheckedData = uncheckedLight.Data.ToArray();
        byte[] trueData = alreadyTrue.Data.ToArray();
        var items = PackageEditorExperimentsO.BuildLightInitializationItems(package);
        var filters = PackageEditorExperimentsO.CreateLightInitializationFilters();
        var dialog = new CheckedListDialog(items, "Lights", "Test", null, filters: filters);
        try
        {
            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "True only");
            Assert.AreSame(alreadyTrue, dialog.GetSelectedItems().Single().Tag);
            Assert.IsFalse(items.Single(item => item.Tag == selected).IsSelected);
            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "False only");
            Assert.HasCount(2, ((ItemsControl)dialog.FindName("CheckList")).Items);
            dialog.SetVisibleItemsSelected(true);
            Assert.IsFalse(items.Single(item => item.Tag == alreadyTrue).IsSelected);
            items.Single(item => item.Tag == uncheckedLight).IsSelected = false;
            foreach (var item in dialog.GetSelectedItems())
            {
                Assert.IsTrue(PackageEditorExperimentsO.InitializeLight((ExportEntry)item.Tag));
            }
            Assert.IsTrue(selected.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
            CollectionAssert.AreEqual(uncheckedData, uncheckedLight.Data);
            CollectionAssert.AreEqual(trueData, alreadyTrue.Data);
            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "All");
            Assert.HasCount(3, dialog.GetSelectedItems());
        }
        finally
        {
            dialog.Close();
        }
    }

    private static StructProperty Channels(bool initialized) => new("LightingChannelContainer",
        new PropertyCollection { new BoolProperty(initialized, "bInitialized"), new BoolProperty(false, "Static"),
            new BoolProperty(true, "Dynamic"), new BoolProperty(false, "BSP") }, "LightingChannels");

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
