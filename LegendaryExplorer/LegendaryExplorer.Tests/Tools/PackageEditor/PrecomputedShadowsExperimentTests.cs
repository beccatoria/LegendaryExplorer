using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using LegendaryExplorer.Dialogs;
using LegendaryExplorer.Tools.PackageEditor.Experiments;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.PackageEditor;

[TestClass]
public class PrecomputedShadowsExperimentTests
{
    [ClassInitialize]
    public static void Initialize(TestContext context) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void List_IncludesBothMeshTypesWithExplicitProperties_WithoutChangingThem()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var staticMesh = CreateExport(package, null, "Static", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        var skeletalMesh = CreateExport(package, null, "Skeletal", "SkeletalMeshComponent", [new BoolProperty(true, "bUsePrecomputedShadows")]);
        CreateExport(package, null, "MissingProperty", "StaticMeshComponent", []);
        CreateExport(package, null, "OtherClass", "PointLightComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        byte[] originalData = staticMesh.Data.ToArray();

        var items = PackageEditorExperimentsO.BuildPrecomputedShadowItems(package);

        Assert.HasCount(2, items);
        Assert.IsTrue(items.All(item => item.IsSelected));
        Assert.AreSame(staticMesh, items[0].Tag);
        Assert.AreSame(skeletalMesh, items[1].Tag);
        StringAssert.Contains(items[0].DisplayName, "bUsePrecomputedShadows: False");
        StringAssert.Contains(items[1].DisplayName, "bUsePrecomputedShadows: True");
        CollectionAssert.AreEqual(originalData, staticMesh.Data);
    }

    [TestMethod]
    public void List_ShowsComponentAndOwningActorTags()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var actor = CreateExport(package, null, "Owner", "StaticMeshActor",
            [new NameProperty("ActorTag", "Tag"), new StrProperty("ActorUniqueTag", "m_UniqueTag")]);
        var component = CreateExport(package, actor, "Mesh", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new NameProperty("MeshTag", "Tag")]);

        var item = PackageEditorExperimentsO.BuildPrecomputedShadowItems(package).Single();

        Assert.AreSame(component, item.Tag);
        StringAssert.Contains(item.DisplayName, component.InstancedFullPath);
        StringAssert.Contains(item.DisplayName, "Tag: MeshTag");
        StringAssert.Contains(item.DisplayName, "Owner Tag: ActorTag");
        StringAssert.Contains(item.DisplayName, "Owner UniqueTag: ActorUniqueTag");
    }

    [TestMethod]
    public void Apply_OnlyChangesCheckedComponents_AndPreservesEditsMadeDuringReview()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var selected = CreateExport(package, null, "Selected", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new BoolProperty(false, "CastShadow")]);
        var uncheckedComponent = CreateExport(package, null, "Unchecked", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows")]);
        uncheckedComponent.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });
        var items = PackageEditorExperimentsO.BuildPrecomputedShadowItems(package);
        items.Single(item => item.Tag == uncheckedComponent).IsSelected = false;
        byte[] uncheckedData = uncheckedComponent.Data.ToArray();
        selected.WriteProperty(new BoolProperty(true, "CastShadow"));

        foreach (var item in items.Where(item => item.IsSelected))
        {
            Assert.AreEqual((true, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake((ExportEntry)item.Tag));
        }

        Assert.IsTrue(selected.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsTrue(selected.GetProperty<BoolProperty>("CastShadow").Value);
        CollectionAssert.AreEqual(uncheckedData, uncheckedComponent.Data);
        byte[] selectedData = selected.Data.ToArray();
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(selected));
        CollectionAssert.AreEqual(selectedData, selected.Data);
    }

    [TestMethod]
    public void Apply_DoesNotAddMissingPropertiesOrModifyComponentsReclassifiedDuringReview()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var missing = CreateExport(package, null, "Missing", "StaticMeshComponent", []);
        var reclassified = CreateExport(package, null, "Reclassified", "SkeletalMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows")]);
        var other = CreateExport(package, null, "Other", "PointLightComponent", []);
        reclassified.Class = other.Class;

        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(missing));
        Assert.IsNull(missing.GetProperty<BoolProperty>("bUsePrecomputedShadows"));
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(reclassified));
        Assert.IsFalse(reclassified.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1, false)]
    [DataRow(MEGame.LE1, true)]
    [DataRow(MEGame.LE2, false)]
    [DataRow(MEGame.LE2, true)]
    [DataRow(MEGame.LE3, false)]
    [DataRow(MEGame.LE3, true)]
    public void Prepare_StripsEveryLodLightmap_EvenWhenAlreadyTrue_AndPreservesOtherLightingData(MEGame game, bool alreadyTrue)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", game);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent",
            [new BoolProperty(alreadyTrue, "bUsePrecomputedShadows"), new BoolProperty(true, "CastShadow")]);
        var texture = CreateExport(package, null, "BakedTexture", "LightMapTexture2D", []);
        byte[] textureData = texture.Data.ToArray();
        var mesh = new StaticMeshComponent
        {
            LODData =
            [
                CreateLightmappedLod(texture.UIndex),
                new()
                {
                    ShadowMaps = [101], ShadowVertexBuffers = [202],
                    LightMap = new LightMap_1D
                    {
                        LightMapType = ELightMapType.LMT_1D, LightGuids = [], Owner = component.UIndex,
                        DirectionalSamples = [], SimpleSamples = []
                    }
                },
                new() { ShadowMaps = [], ShadowVertexBuffers = [], LightMap = new LightMap() }
            ]
        };
        if (game == MEGame.LE3)
        {
            mesh.LODData[0].bLoadVertexColorData = 1;
            mesh.LODData[0].OverrideVertexColors = new ColorVertexBuffer
            {
                Stride = 4, NumVertices = 1, VertexData = [new LegendaryExplorerCore.SharpDX.Color(12, 34, 56, 78)]
            };
        }
        component.WriteBinary(mesh);

        var result = PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component);

        Assert.AreEqual((!alreadyTrue, true, false, false), result);
        Assert.IsTrue(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsTrue(component.GetProperty<BoolProperty>("CastShadow").Value);
        var prepared = ObjectBinary.From<StaticMeshComponent>(component);
        Assert.HasCount(3, prepared.LODData);
        for (int i = 0; i < mesh.LODData.Length; i++)
        {
            Assert.AreEqual(ELightMapType.LMT_None, prepared.LODData[i].LightMap.LightMapType);
            CollectionAssert.AreEqual(mesh.LODData[i].ShadowMaps, prepared.LODData[i].ShadowMaps);
            CollectionAssert.AreEqual(mesh.LODData[i].ShadowVertexBuffers, prepared.LODData[i].ShadowVertexBuffers);
        }
        if (game == MEGame.LE3)
        {
            Assert.AreEqual((byte)1, prepared.LODData[0].bLoadVertexColorData);
            CollectionAssert.AreEqual(mesh.LODData[0].OverrideVertexColors.VertexData, prepared.LODData[0].OverrideVertexColors.VertexData);
        }
        CollectionAssert.AreEqual(textureData, texture.Data);
        byte[] preparedData = component.Data.ToArray();
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component));
        CollectionAssert.AreEqual(preparedData, component.Data);
    }

    [TestMethod]
    public void Prepare_SkeletalComponent_EnablesPropertyWithoutInterpretingItsBinaryAsStaticMeshData()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Skeletal", "SkeletalMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        byte[] originalBinary = [1, 2, 3, 4];
        component.WriteBinary(originalBinary);

        Assert.AreEqual((true, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component));
        Assert.IsTrue(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        CollectionAssert.AreEqual(originalBinary, component.GetBinaryData());
    }

    [TestMethod]
    public void Prepare_UnreadableLightmapBinary_LeavesPropertyAndExportUnchanged()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "InvalidBinary", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        component.WriteBinary(System.Array.Empty<byte>());
        byte[] originalData = component.Data.ToArray();

        Assert.Throws<System.IO.EndOfStreamException>(() => PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component, lightMapResolution: 128));

        CollectionAssert.AreEqual(originalData, component.Data);
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1, false, false)]
    [DataRow(MEGame.LE1, false, true)]
    [DataRow(MEGame.LE1, true, false)]
    [DataRow(MEGame.LE1, true, true)]
    [DataRow(MEGame.LE2, false, false)]
    [DataRow(MEGame.LE2, false, true)]
    [DataRow(MEGame.LE2, true, false)]
    [DataRow(MEGame.LE2, true, true)]
    [DataRow(MEGame.LE3, false, false)]
    [DataRow(MEGame.LE3, false, true)]
    [DataRow(MEGame.LE3, true, false)]
    [DataRow(MEGame.LE3, true, true)]
    public void Prepare_PerformsOnlyChosenActions(MEGame game, bool stripLightmaps, bool enablePrecomputedShadows)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", game);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new BoolProperty(true, "CastShadow")]);
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });
        byte[] originalData = component.Data.ToArray();
        byte[] originalBinary = component.GetBinaryData();

        var result = PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component, stripLightmaps, enablePrecomputedShadows);

        Assert.AreEqual((enablePrecomputedShadows, stripLightmaps, false, false), result);
        Assert.AreEqual(enablePrecomputedShadows, component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsTrue(component.GetProperty<BoolProperty>("CastShadow").Value);
        var prepared = ObjectBinary.From<StaticMeshComponent>(component);
        Assert.AreEqual(stripLightmaps ? ELightMapType.LMT_None : ELightMapType.LMT_2D, prepared.LODData.Single().LightMap.LightMapType);
        if (!stripLightmaps)
        {
            CollectionAssert.AreEqual(originalBinary, component.GetBinaryData());
        }
        if (!stripLightmaps && !enablePrecomputedShadows)
        {
            CollectionAssert.AreEqual(originalData, component.Data);
        }
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component, stripLightmaps, enablePrecomputedShadows));
    }

    [TestMethod]
    public void Prepare_SetOnly_DoesNotReadOrRewriteLightmapBinary()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "InvalidBinary", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        component.WriteBinary(System.Array.Empty<byte>());

        Assert.AreEqual((true, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: true));

        Assert.IsTrue(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsEmpty(component.GetBinaryData());
    }

    [TestMethod]
    public void Prepare_StripOnly_DoesNotEnableShadowsOnSkeletalComponents()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Skeletal", "SkeletalMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        byte[] originalData = component.Data.ToArray();

        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: true, enablePrecomputedShadows: false));

        CollectionAssert.AreEqual(originalData, component.Data);
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1, false, 128)]
    [DataRow(MEGame.LE1, true, 256)]
    [DataRow(MEGame.LE2, false, 128)]
    [DataRow(MEGame.LE2, true, 96)]
    [DataRow(MEGame.LE3, false, 0)]
    [DataRow(MEGame.LE3, true, 512)]
    public void ResolutionValue_AddsOrOverwritesOnlyValue_WithoutChangingOverrideFlag(MEGame game, bool existing, int resolution)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", game);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        if (existing)
        {
            component.WriteProperty(new BoolProperty(false, "bOverrideLightMapRes"));
            component.WriteProperty(new IntProperty(64, "OverriddenLightMapRes"));
        }
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });
        byte[] originalBinary = component.GetBinaryData();

        Assert.AreEqual((false, false, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, lightMapResolution: resolution));

        var properties = component.GetProperties();
        if (existing)
        {
            Assert.IsFalse(properties.GetProp<BoolProperty>("bOverrideLightMapRes").Value);
        }
        else
        {
            Assert.IsNull(properties.GetProp<BoolProperty>("bOverrideLightMapRes"));
        }
        Assert.AreEqual(resolution, properties.GetProp<IntProperty>("OverriddenLightMapRes").Value);
        Assert.HasCount(existing ? 1 : 0, properties.Where(property => property.Name.Name == "bOverrideLightMapRes"));
        Assert.HasCount(1, properties.Where(property => property.Name.Name == "OverriddenLightMapRes"));
        Assert.IsFalse(properties.GetProp<BoolProperty>("bUsePrecomputedShadows").Value);
        CollectionAssert.AreEqual(originalBinary, component.GetBinaryData());
        byte[] updatedData = component.Data.ToArray();
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, lightMapResolution: resolution));
        CollectionAssert.AreEqual(updatedData, component.Data);
    }

    [TestMethod]
    public void ResolutionOverride_CanRunWithBothActions_AndLeavesExistingOverridesAloneWhenNotChosen()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new BoolProperty(false, "bOverrideLightMapRes"), new IntProperty(64, "OverriddenLightMapRes")]);
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });

        Assert.AreEqual((true, true, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component));
        Assert.IsFalse(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(64, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
        component.WriteProperty(new BoolProperty(false, "bUsePrecomputedShadows"));
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });

        Assert.AreEqual((true, true, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            lightMapResolution: 256, overrideLightMapRes: true));
        Assert.IsTrue(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsTrue(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(256, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
        Assert.AreEqual(ELightMapType.LMT_None, ObjectBinary.From<StaticMeshComponent>(component).LODData.Single().LightMap.LightMapType);

        Assert.AreEqual((false, false, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, lightMapResolution: 512, overrideLightMapRes: false));
        Assert.IsFalse(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(512, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1, true)]
    [DataRow(MEGame.LE1, false)]
    [DataRow(MEGame.LE2, true)]
    [DataRow(MEGame.LE2, false)]
    [DataRow(MEGame.LE3, true)]
    [DataRow(MEGame.LE3, false)]
    public void OverrideFlag_CanBeSetTrueOrFalse_WithoutChangingLegacyResolution(MEGame game, bool desiredFlag)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", game);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new BoolProperty(!desiredFlag, "bOverrideLightMapRes"),
                new IntProperty(96, "OverriddenLightMapRes")]);
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });
        byte[] originalBinary = component.GetBinaryData();

        Assert.AreEqual((false, false, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, overrideLightMapRes: desiredFlag));

        Assert.AreEqual(desiredFlag, component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(96, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
        Assert.IsFalse(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        CollectionAssert.AreEqual(originalBinary, component.GetBinaryData());
        byte[] updatedData = component.Data.ToArray();
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, overrideLightMapRes: desiredFlag));
        CollectionAssert.AreEqual(updatedData, component.Data);
    }

    [TestMethod]
    public void OverrideFlag_AddsOnlyFlag_WhenThereIsNoStoredResolution()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);

        Assert.AreEqual((false, false, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, overrideLightMapRes: false));

        Assert.IsFalse(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.IsNull(component.GetProperty<IntProperty>("OverriddenLightMapRes"));
        Assert.AreEqual((false, false, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, overrideLightMapRes: true));
        Assert.IsTrue(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.IsNull(component.GetProperty<IntProperty>("OverriddenLightMapRes"));
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ResolutionValue_DoesNotChangeExistingOverrideFlag(bool existingFlag)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new BoolProperty(existingFlag, "bOverrideLightMapRes"),
                new IntProperty(64, "OverriddenLightMapRes")]);

        Assert.AreEqual((false, false, true, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, lightMapResolution: 256));

        Assert.AreEqual(existingFlag, component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(256, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
    }

    [STATestMethod]
    public void OverrideFlagOption_TrueFalseSelector_BindsIndependentlyOfNumericOption()
    {
        var actions = PackageEditorExperimentsO.CreateLightingBakeOptions();
        actions.StripLightmaps.IsChecked = false;
        actions.EnablePrecomputedShadows.IsChecked = false;
        var dialog = new CheckedListDialog([], "Bake actions", "Test", null,
            options: [actions.StripLightmaps, actions.EnablePrecomputedShadows, actions.SetLightmapOverride, actions.SetLightmapResolution, actions.InitializeLightingChannels]);
        try
        {
            var optionsList = (ItemsControl)dialog.FindName("OptionsList");
            var panel = (StackPanel)optionsList.ItemTemplate.LoadContent();
            panel.DataContext = actions.SetLightmapOverride;
            var checkbox = panel.Children.OfType<CheckBox>().Single();
            var selector = panel.Children.OfType<ComboBox>().Single();
            var apply = (Button)dialog.FindName("PrimaryButton");
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.HasCount(2, selector.Items);
            Assert.AreEqual(true, selector.SelectedItem);
            Assert.IsFalse(selector.IsEnabled);
            Assert.IsFalse(apply.IsEnabled);

            checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(selector.IsEnabled);
            Assert.IsTrue(apply.IsEnabled);
            selector.SetCurrentValue(ComboBox.SelectedItemProperty, false);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsFalse(actions.SetLightmapOverride.BooleanValue);
            Assert.IsFalse(actions.SetLightmapResolution.IsChecked);
            Assert.AreEqual(128, actions.SetLightmapResolution.IntegerValue);
            checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsFalse(apply.IsEnabled);
        }
        finally
        {
            dialog.Close();
        }
    }

    [TestMethod]
    public void ResolutionOverride_RejectsNegativeValuesWithoutChangingTheExport()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Baked", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        byte[] originalData = component.Data.ToArray();

        Assert.Throws<System.ArgumentOutOfRangeException>(() => PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component, lightMapResolution: -1));

        CollectionAssert.AreEqual(originalData, component.Data);
    }

    [STATestMethod]
    public void ResolutionOption_DefaultsTo128_AllowsCustomValues_AndRequiresAValueWhenChecked()
    {
        var actions = PackageEditorExperimentsO.CreateLightingBakeOptions();
        actions.StripLightmaps.IsChecked = false;
        actions.EnablePrecomputedShadows.IsChecked = false;
        var dialog = new CheckedListDialog([], "Bake actions", "Test", null,
            options: [actions.StripLightmaps, actions.EnablePrecomputedShadows, actions.SetLightmapOverride, actions.SetLightmapResolution, actions.InitializeLightingChannels]);
        try
        {
            var optionsList = (ItemsControl)dialog.FindName("OptionsList");
            var panel = (StackPanel)optionsList.ItemTemplate.LoadContent();
            panel.DataContext = actions.SetLightmapResolution;
            var checkbox = panel.Children.OfType<CheckBox>().Single();
            var valueField = panel.Children.OfType<Xceed.Wpf.Toolkit.IntegerUpDown>().Single();
            var apply = (Button)dialog.FindName("PrimaryButton");
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.AreEqual(128, valueField.Value);
            Assert.IsFalse(valueField.IsEnabled);
            Assert.IsFalse(apply.IsEnabled);

            checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(valueField.IsEnabled);
            Assert.IsTrue(apply.IsEnabled);
            valueField.SetCurrentValue(Xceed.Wpf.Toolkit.IntegerUpDown.ValueProperty, (int?)256);
            Assert.AreEqual(256, actions.SetLightmapResolution.IntegerValue);
            valueField.SetCurrentValue(Xceed.Wpf.Toolkit.IntegerUpDown.ValueProperty, null);
            Assert.IsFalse(dialog.CanAccept);
            Assert.IsFalse(apply.IsEnabled);
            valueField.SetCurrentValue(Xceed.Wpf.Toolkit.IntegerUpDown.ValueProperty, (int?)0);
            Assert.IsTrue(dialog.CanAccept);
            Assert.IsTrue(apply.IsEnabled);
        }
        finally
        {
            dialog.Close();
        }
    }

    [DataTestMethod]
    [DataRow(MEGame.LE1, "StaticMeshComponent")]
    [DataRow(MEGame.LE1, "SkeletalMeshComponent")]
    [DataRow(MEGame.LE2, "StaticMeshComponent")]
    [DataRow(MEGame.LE2, "SkeletalMeshComponent")]
    [DataRow(MEGame.LE3, "StaticMeshComponent")]
    [DataRow(MEGame.LE3, "SkeletalMeshComponent")]
    public void InitializeMeshChannels_SetsOnlyNestedFlag_AndPreservesOtherData(MEGame game, string className)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", game);
        var component = CreateExport(package, null, "Mesh", className,
            [new BoolProperty(false, "bUsePrecomputedShadows"), new BoolProperty(false, "bInitialized"),
                new BoolProperty(false, "bOverrideLightMapRes"), new IntProperty(64, "OverriddenLightMapRes"),
                new StructProperty("LightingChannelContainer", new PropertyCollection
                {
                    new BoolProperty(false, "bInitialized"), new BoolProperty(true, "Static"),
                    new BoolProperty(false, "Dynamic"), new BoolProperty(false, "BSP")
                }, "LightingChannels")]);
        byte[] originalBinary = component.GetBinaryData();

        Assert.AreEqual((false, false, false, true), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, initializeLightingChannels: true));

        var channels = component.GetProperty<StructProperty>("LightingChannels");
        Assert.IsTrue(channels.GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsTrue(channels.GetProp<BoolProperty>("Static").Value);
        Assert.IsFalse(channels.GetProp<BoolProperty>("Dynamic").Value);
        Assert.IsFalse(channels.GetProp<BoolProperty>("BSP").Value);
        Assert.IsFalse(component.GetProperty<BoolProperty>("bInitialized").Value);
        Assert.IsFalse(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsFalse(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(64, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
        CollectionAssert.AreEqual(originalBinary, component.GetBinaryData());
        byte[] updatedData = component.Data.ToArray();
        Assert.AreEqual((false, false, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, initializeLightingChannels: true));
        CollectionAssert.AreEqual(updatedData, component.Data);
    }

    [DataTestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void InitializeMeshChannels_AddsMissingFlagOrStruct(bool missingStruct)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Mesh", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        if (!missingStruct)
        {
            component.WriteProperty(new StructProperty("LightingChannelContainer",
                new PropertyCollection { new BoolProperty(true, "Static") }, "LightingChannels"));
        }

        Assert.AreEqual((false, false, false, true), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, initializeLightingChannels: true));

        var channels = component.GetProperty<StructProperty>("LightingChannels");
        Assert.IsTrue(channels.GetProp<BoolProperty>("bInitialized").Value);
        if (!missingStruct) Assert.IsTrue(channels.GetProp<BoolProperty>("Static").Value);
        Assert.IsNull(component.GetProperty<BoolProperty>("bInitialized"));
    }

    [TestMethod]
    public void InitializeMeshChannels_OverridesInstanceFlag_WithoutChangingArchetypeChannels()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var template = CreateExport(package, null, "Template", "StaticMeshComponent",
            [new StructProperty("LightingChannelContainer", new PropertyCollection
            {
                new BoolProperty(false, "bInitialized"), new BoolProperty(true, "Static"), new BoolProperty(false, "Dynamic")
            }, "LightingChannels")]);
        var component = CreateExport(package, null, "Mesh", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        component.Archetype = template;
        byte[] templateData = template.Data.ToArray();

        Assert.AreEqual((false, false, false, true), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            stripLightmaps: false, enablePrecomputedShadows: false, initializeLightingChannels: true));

        var effectiveChannels = component.GetCondensedProperties(mergeStructs: true).GetProp<StructProperty>("LightingChannels");
        Assert.IsTrue(effectiveChannels.GetProp<BoolProperty>("bInitialized").Value);
        Assert.IsTrue(effectiveChannels.GetProp<BoolProperty>("Static").Value);
        Assert.IsFalse(effectiveChannels.GetProp<BoolProperty>("Dynamic").Value);
        CollectionAssert.AreEqual(templateData, template.Data);
        Assert.AreSame(template, component.Archetype);
    }

    [TestMethod]
    public void InitializeMeshChannels_IsOptional_AndCanRunWithAllOtherActions()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var component = CreateExport(package, null, "Mesh", "StaticMeshComponent",
            [new BoolProperty(false, "bUsePrecomputedShadows"), new StructProperty("LightingChannelContainer",
                new PropertyCollection { new BoolProperty(false, "bInitialized"), new BoolProperty(true, "Static") }, "LightingChannels")]);
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });

        Assert.AreEqual((true, true, false, false), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component));
        Assert.IsFalse(component.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
        component.WriteProperty(new BoolProperty(false, "bUsePrecomputedShadows"));
        component.WriteBinary(new StaticMeshComponent { LODData = [CreateLightmappedLod()] });

        Assert.AreEqual((true, true, true, true), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake(component,
            lightMapResolution: 256, overrideLightMapRes: true, initializeLightingChannels: true));

        Assert.IsTrue(component.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
        Assert.IsTrue(component.GetProperty<BoolProperty>("bOverrideLightMapRes").Value);
        Assert.AreEqual(256, component.GetProperty<IntProperty>("OverriddenLightMapRes").Value);
        Assert.IsTrue(component.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
        Assert.AreEqual(ELightMapType.LMT_None, ObjectBinary.From<StaticMeshComponent>(component).LODData.Single().LightMap.LightMapType);
    }

    [STATestMethod]
    public void InitializeMeshChannels_OptionCanRunAlone_ForCheckedComponentsOnly()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var selected = CreateExport(package, null, "Selected", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        var uncheckedComponent = CreateExport(package, null, "Unchecked", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        byte[] uncheckedData = uncheckedComponent.Data.ToArray();
        var actions = PackageEditorExperimentsO.CreateLightingBakeOptions();
        actions.StripLightmaps.IsChecked = false;
        actions.EnablePrecomputedShadows.IsChecked = false;
        var items = PackageEditorExperimentsO.BuildPrecomputedShadowItems(package);
        items.Single(item => item.Tag == uncheckedComponent).IsSelected = false;
        var dialog = new CheckedListDialog(items, "Bake actions", "Test", null,
            options: [actions.StripLightmaps, actions.EnablePrecomputedShadows, actions.SetLightmapOverride,
                actions.SetLightmapResolution, actions.InitializeLightingChannels]);
        try
        {
            Assert.IsFalse(actions.InitializeLightingChannels.IsChecked);
            Assert.IsFalse(dialog.CanAccept);
            var panel = (StackPanel)((ItemsControl)dialog.FindName("OptionsList")).ItemTemplate.LoadContent();
            panel.DataContext = actions.InitializeLightingChannels;
            var checkbox = panel.Children.OfType<CheckBox>().Single();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            checkbox.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(dialog.CanAccept);
            Assert.HasCount(1, dialog.GetSelectedItems());
            foreach (var item in dialog.GetSelectedItems())
            {
                Assert.AreEqual((false, false, false, true), PackageEditorExperimentsO.PrepareMeshComponentForLightingBake((ExportEntry)item.Tag,
                    stripLightmaps: false, enablePrecomputedShadows: false, initializeLightingChannels: actions.InitializeLightingChannels.IsChecked));
            }
            Assert.IsTrue(selected.GetProperty<StructProperty>("LightingChannels").GetProp<BoolProperty>("bInitialized").Value);
            Assert.IsFalse(selected.GetProperty<BoolProperty>("bUsePrecomputedShadows").Value);
            CollectionAssert.AreEqual(uncheckedData, uncheckedComponent.Data);
        }
        finally
        {
            dialog.Close();
        }
    }

    [STATestMethod]
    public void Options_StartChecked_BindBothWays_AndRequireAtLeastOneAction()
    {
        var actions = PackageEditorExperimentsO.CreateLightingBakeOptions();
        var dialog = new CheckedListDialog([], "Bake actions", "Test", null,
            options: [actions.StripLightmaps, actions.EnablePrecomputedShadows, actions.SetLightmapOverride, actions.SetLightmapResolution, actions.InitializeLightingChannels]);
        try
        {
            var optionsList = (ItemsControl)dialog.FindName("OptionsList");
            var apply = (Button)dialog.FindName("PrimaryButton");
            Assert.AreEqual(Visibility.Visible, dialog.OptionsVisibility);
            Assert.HasCount(5, optionsList.Items);
            Assert.IsTrue(actions.StripLightmaps.IsChecked);
            Assert.IsTrue(actions.EnablePrecomputedShadows.IsChecked);
            Assert.IsFalse(actions.SetLightmapResolution.IsChecked);
            Assert.IsFalse(actions.SetLightmapOverride.IsChecked);
            Assert.IsFalse(actions.InitializeLightingChannels.IsChecked);
            Assert.IsTrue(actions.SetLightmapOverride.BooleanValue);
            Assert.AreEqual(128, actions.SetLightmapResolution.IntegerValue);
            Assert.IsTrue(apply.IsEnabled);

            var stripPanel = (StackPanel)optionsList.ItemTemplate.LoadContent();
            stripPanel.DataContext = actions.StripLightmaps;
            var stripCheckbox = stripPanel.Children.OfType<CheckBox>().Single();
            var shadowsPanel = (StackPanel)optionsList.ItemTemplate.LoadContent();
            shadowsPanel.DataContext = actions.EnablePrecomputedShadows;
            var shadowsCheckbox = shadowsPanel.Children.OfType<CheckBox>().Single();
            // Process the deferred template bindings without showing a window.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.AreEqual(true, stripCheckbox.IsChecked);
            Assert.AreEqual(true, shadowsCheckbox.IsChecked);
            stripCheckbox.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsFalse(actions.StripLightmaps.IsChecked);
            Assert.IsTrue(dialog.CanAccept);
            shadowsCheckbox.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsFalse(actions.EnablePrecomputedShadows.IsChecked);
            Assert.IsFalse(dialog.CanAccept);
            Assert.IsFalse(apply.IsEnabled);
            actions.StripLightmaps.IsChecked = true;
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.AreEqual(true, stripCheckbox.IsChecked);
            Assert.IsTrue(dialog.CanAccept);
            Assert.IsTrue(apply.IsEnabled);
        }
        finally
        {
            dialog.Close();
        }
    }

    [STATestMethod]
    public void Filter_SwitchesVisibleComponents_AndBulkSelectionExcludesHiddenRows()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var disabled = CreateExport(package, null, "Disabled", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        var enabled = CreateExport(package, null, "Enabled", "SkeletalMeshComponent", [new BoolProperty(true, "bUsePrecomputedShadows")]);
        var items = PackageEditorExperimentsO.BuildPrecomputedShadowItems(package);
        var filters = PackageEditorExperimentsO.CreatePrecomputedShadowFilters();
        var dialog = new CheckedListDialog(items, "Shadows", "Test", null, filters: filters);
        try
        {
            var list = (ItemsControl)dialog.FindName("CheckList");
            Assert.HasCount(2, dialog.GetSelectedItems());
            Assert.AreEqual(Visibility.Visible, dialog.FilterVisibility);

            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "True only");
            Assert.HasCount(1, list.Items);
            Assert.AreSame(enabled, dialog.GetSelectedItems().Single().Tag);
            Assert.IsFalse(items.Single(item => item.Tag == disabled).IsSelected);

            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "False only");
            Assert.HasCount(1, list.Items);
            Assert.AreSame(disabled, dialog.GetSelectedItems().Single().Tag);
            Assert.IsFalse(items.Single(item => item.Tag == enabled).IsSelected);
            dialog.SetVisibleItemsSelected(false);
            Assert.IsEmpty(dialog.GetSelectedItems());
            dialog.SetVisibleItemsSelected(true);
            Assert.AreSame(disabled, dialog.GetSelectedItems().Single().Tag);
            Assert.IsFalse(items.Single(item => item.Tag == enabled).IsSelected);

            // Even a stale checked state on a hidden row must never reach the apply action.
            items.Single(item => item.Tag == enabled).IsSelected = true;
            Assert.AreSame(disabled, dialog.GetSelectedItems().Single().Tag);

            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "All");
            Assert.HasCount(2, list.Items);
            Assert.HasCount(2, dialog.GetSelectedItems());
        }
        finally
        {
            dialog.Close();
        }
    }

    [STATestMethod]
    public void Filter_WithNoMatches_DoesNotSelectOrChangeHiddenComponents()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Shadows.pcc", MEGame.LE2);
        var disabled = CreateExport(package, null, "Disabled", "StaticMeshComponent", [new BoolProperty(false, "bUsePrecomputedShadows")]);
        byte[] originalData = disabled.Data.ToArray();
        var items = PackageEditorExperimentsO.BuildPrecomputedShadowItems(package);
        var filters = PackageEditorExperimentsO.CreatePrecomputedShadowFilters();
        var dialog = new CheckedListDialog(items, "Shadows", "Test", null, filters: filters);
        try
        {
            dialog.SelectedFilter = filters.Single(filter => filter.DisplayName == "True only");
            dialog.SetVisibleItemsSelected(true);
            Assert.IsEmpty(dialog.ItemsView.Cast<CheckedListItem>());
            Assert.IsEmpty(dialog.GetSelectedItems());
            Assert.IsFalse(items.Single().IsSelected);
            CollectionAssert.AreEqual(originalData, disabled.Data);
        }
        finally
        {
            dialog.Close();
        }
    }

    [STATestMethod]
    public void Dialog_WithoutFilters_PreservesExistingSelectionAndBulkActions()
    {
        CheckedListItem[] items = [new() { DisplayName = "Checked", IsSelected = true }, new() { DisplayName = "Unchecked" }];
        var dialog = new CheckedListDialog(items, "Existing dialog", "Test", null);
        try
        {
            Assert.AreEqual(Visibility.Collapsed, dialog.FilterVisibility);
            Assert.AreEqual(Visibility.Collapsed, dialog.OptionsVisibility);
            Assert.IsTrue(dialog.CanAccept);
            Assert.AreSame(items[0], dialog.GetSelectedItems().Single());
            dialog.SetVisibleItemsSelected(true);
            Assert.HasCount(2, dialog.GetSelectedItems());
            dialog.SetVisibleItemsSelected(false);
            Assert.IsEmpty(dialog.GetSelectedItems());
        }
        finally
        {
            dialog.Close();
        }
    }

    private static ExportEntry CreateExport(IMEPackage package, IEntry parent, string name, string className, PropertyCollection properties)
    {
        var classImport = new ImportEntry(package) { ObjectName = className, ClassName = "Class", PackageFile = "Engine" };
        package.AddImport(classImport);
        var export = new ExportEntry(package, parent, name,
            prePropBinary: new byte[className.EndsWith("Component") ? 8 : 4], properties: properties) { Class = classImport };
        package.AddExport(export);
        if (className == "StaticMeshComponent")
        {
            export.WriteBinary(StaticMeshComponent.Create());
        }
        return export;
    }

    private static StaticMeshComponentLODInfo CreateLightmappedLod(int textureIndex = 0) => new()
    {
        ShadowMaps = [101], ShadowVertexBuffers = [202],
        LightMap = new LightMap_2D { LightMapType = ELightMapType.LMT_2D, LightGuids = [], Texture1 = textureIndex }
    };
}
