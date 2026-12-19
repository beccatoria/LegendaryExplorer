using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using LegendaryExplorer.Tests.Tools.LevelEditor;
using LegendaryExplorer.Tools.AssetDatabase;
using LegendaryExplorer.Tools.FaceFXEditor;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.FaceFXEditor;

[TestClass]
public class FaceFXPreviewPickerTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void HeadSuggestions_KeepSmallHeadsAndUnusuallyNamedMeshesAvailable()
    {
        var choices = CatalogChoices();
        var sorted = FaceFXPreviewAssets.HeadsFirst(choices).ToArray();
        Assert.AreEqual(choices.Count, sorted.Length);
        Assert.AreEqual("HMF_HED_Test", sorted[0].Name);
        Assert.AreEqual(44, sorted[0].Indexed.BoneCount);
        Assert.IsTrue(sorted.Any(c => c.Name == "CustomFace"), "Unusual names must remain available.");
        Assert.IsTrue(sorted.Any(c => c.Name == "Body"), "Head suggestions must not silently exclude other meshes.");
    }

    [TestMethod]
    public void Compatibility_UsesSharedNamesAndAllowsExtraProfileBones()
    {
        var profile = Profile(112);
        string result = FaceFXPreviewAssets.MeshCompatibility(profile, Mesh(44));
        StringAssert.Contains(result, "44 of 44");
        StringAssert.Contains(result, "Extra profile bones are allowed");
        var unrelated = Mesh(1);
        unrelated.RefSkeleton[0].Name = "Unrelated";
        StringAssert.Contains(FaceFXPreviewAssets.MeshCompatibility(profile, unrelated), "No mesh bones match");
    }

    [TestMethod]
    public void Profiles_PreferStandardCopiesAndSearchHumanReadableLabels()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("Profiles.pcc", MEGame.LE2);
        var choices = ProfileChoices(package);
        FaceFXPreviewAssets.LabelProfiles(choices);
        var profiles = FaceFXPreviewAssets.Profiles(choices);
        Assert.HasCount(2, profiles);
        Assert.AreEqual("Human female", profiles[0].DisplayName);
        Assert.AreEqual("SFXGame.SFX_HumanFemale_FaceFX", profiles[0].InstancedFullPath);
        Assert.AreEqual("Human male", profiles[1].DisplayName);
        Assert.HasCount(3, AssetPicking.Search(choices, "human female").ToArray());
        Assert.IsTrue(choices.Any(c => c.Name == "FXA_HMF_Kasumi"), "Scene-specific profiles remain available in All assets.");
    }

    [TestMethod]
    public void ManualPackage_UsesExplicitCopyWithoutADatabaseOrChangingPackages()
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-FaceFX-Browse-{Guid.NewGuid():N}.pcc");
        try
        {
            using var destination = MEPackageHandler.CreateMemoryEmptyPackage("Destination.pcc", MEGame.LE2);
            var existing = LevelLightPreviewTests.Fixture.CreateExport(destination, null, "HMF_HED_Test", "SkeletalMesh", []);
            existing.WriteBinary(Mesh(3));
            byte[] destinationBefore = existing.Data.ToArray();
            using (var source = MEPackageHandler.CreateMemoryEmptyPackage(path, MEGame.LE2))
            {
                var head = LevelLightPreviewTests.Fixture.CreateExport(source, null, "HMF_HED_Test", "SkeletalMesh", []);
                head.WriteBinary(Mesh(44));
                source.Save();
            }
            byte[] sourceBefore = File.ReadAllBytes(path);
            var request = Request(destination, AssetKind.SkeletalMesh);
            AssetReference reference;
            using (var cache = new PackageCache())
            {
                var choices = AssetPicking.InPreviewPackage(request, path, cache);
                Assert.HasCount(1, choices);
                var resolved = AssetPicking.Resolve(choices[0], request, cache);
                Assert.IsNull(resolved.Problem);
                reference = resolved.Reference;
                Assert.AreEqual(path, reference.SourceFile);
                Assert.AreEqual(44, resolved.Export.GetBinaryData<SkeletalMesh>().RefSkeleton.Length);
            }
            using (var reopened = new PackageCache())
                Assert.AreEqual(44, ((ExportEntry)reference.Find(reopened)).GetBinaryData<SkeletalMesh>().RefSkeleton.Length);
            CollectionAssert.AreEqual(destinationBefore, existing.Data);
            CollectionAssert.AreEqual(sourceBefore, File.ReadAllBytes(path));
            Assert.HasCount(1, destination.Exports);
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public void ManualPackage_RejectsWrongGameAndWritableRequests()
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-FaceFX-WrongGame-{Guid.NewGuid():N}.pcc");
        try
        {
            using (var otherGame = MEPackageHandler.CreateMemoryEmptyPackage(path, MEGame.LE3)) otherGame.Save();
            using var destination = MEPackageHandler.CreateMemoryEmptyPackage("LE2.pcc", MEGame.LE2);
            using var cache = new PackageCache();
            var request = Request(destination, AssetKind.SkeletalMesh);
            StringAssert.Contains(Assert.Throws<InvalidOperationException>(() => AssetPicking.InPreviewPackage(request, path, cache)).Message, "Choose a LE2 package");
            Assert.Throws<InvalidOperationException>(() => AssetPicking.InPreviewPackage(request with { OnlyRead = false }, path, cache));
        }
        finally { File.Delete(path); }
    }

    [TestMethod]
    public async Task ProfilePicker_DefaultsToReadableProfilesAndCanShowEveryVariant()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("ProfilesWindow.pcc", MEGame.LE2);
        await RunPickerTest(async () =>
        {
            var picker = Picker(Request(package, AssetKind.FaceFXAsset));
            try
            {
                typeof(AssetPickerWindow).GetField("choices", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(picker, ProfileChoices(package));
                ApplySearch(picker);
                Assert.IsTrue(picker.ShowStandardProfiles);
                Assert.HasCount(2, picker.VisibleChoices);
                Assert.AreEqual("Human female", picker.VisibleChoices[0].DisplayName);
                picker.ShowAllFaceFXAssets = true;
                Assert.HasCount(4, picker.VisibleChoices);
                picker.Query = "human female";
                ApplySearch(picker);
                Assert.HasCount(3, picker.VisibleChoices);
            }
            finally { ClosePicker(picker); }
            await Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(25));
    }

    [TestMethod]
    [DataRow(AssetKind.SkeletalMesh)]
    [DataRow(AssetKind.FaceFXAsset)]
    public async Task Picker_ManualBrowseListsUnindexedAssetsAndEnablesUse(AssetKind kind)
    {
        string path = Path.Combine(Path.GetTempPath(), $"LEX-FaceFX-Picker-{Guid.NewGuid():N}.pcc");
        try
        {
            using (var source = MEPackageHandler.CreateMemoryEmptyPackage(path, MEGame.LE2))
            {
                var export = LevelLightPreviewTests.Fixture.CreateExport(source, null, kind == AssetKind.SkeletalMesh ? "HMF_HED_Test" : "FXA_HMF_Custom", AssetPicking.ClassOf(kind), []);
                if (kind == AssetKind.SkeletalMesh) export.WriteBinary(Mesh(44));
                else export.WriteBinary(Profile(44));
                source.Save();
            }
            using var destination = MEPackageHandler.CreateMemoryEmptyPackage("Picker.pcc", MEGame.LE2);
            await RunPickerTest(async () =>
            {
                var picker = Picker(Request(destination, kind));
                try
                {
                    picker.Query = "search that must be cleared";
                    await picker.LoadPreviewPackage(path);
                    Assert.HasCount(1, picker.VisibleChoices);
                    Assert.AreEqual("", picker.Query);
                    Assert.IsTrue(picker.CanBrowsePackage);
                    Assert.IsFalse(picker.ShowStandardProfiles);
                    for (int i = 0; i < 50 && !picker.CanUse; i++) await Task.Delay(20);
                    Assert.IsTrue(picker.CanUse, picker.SelectedProblem);
                    StringAssert.Contains(picker.SelectedDetails, path);
                    if (kind == AssetKind.SkeletalMesh) StringAssert.Contains(picker.SelectedDetails, "44 of 44");
                    Assert.IsEmpty(destination.Exports);
                }
                finally { ClosePicker(picker); }
            }).WaitAsync(TimeSpan.FromSeconds(25));
        }
        finally { File.Delete(path); }
    }

    private static AssetPickRequest Request(IMEPackage destination, AssetKind kind) => new("FaceFX preview", destination, kind)
        { OnlyRead = true, FaceFXPreview = true, PreviewFaceFXAsset = Profile(112) };

    private static Task RunPickerTest(Func<Task> test)
    {
        var previousResources = Application.Current?.Resources;
        return LevelEditorTestHost.RunAsync(async _ =>
        {
            try { await test(); }
            finally { Application.Current.Resources = previousResources ?? new ResourceDictionary(); }
        });
    }

    private static AssetPickerWindow Picker(AssetPickRequest request) => (AssetPickerWindow)Activator.CreateInstance(typeof(AssetPickerWindow),
        BindingFlags.Instance | BindingFlags.NonPublic, null, [request, new HashSet<MEGame>(), new Func<AssetReference, AssetReference>(reference => reference)], null);

    private static void ApplySearch(AssetPickerWindow picker) => typeof(AssetPickerWindow).GetMethod("ApplySearch", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(picker, null);

    private static void ClosePicker(AssetPickerWindow picker)
    {
        // These windows are intentionally never shown, so their viewport's Loaded/Closing cleanup isn't attached.
        picker.PreviewViewer.Dispose();
        ((AssetPreviewScene)typeof(AssetPickerWindow).GetField("preview", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(picker)).Context.DisposeResources();
        picker.Close();
    }

    private static FaceFXAsset Profile(int bones)
    {
        var profile = FaceFXAsset.Create(MEGame.LE2);
        for (int i = 0; i < bones; i++)
        {
            profile.Names.Add($"face_{i}");
            profile.RefBones.Add(new FaceFXBoneListEntry
            {
                RefBone = new FaceFxBone { BoneName = i, Rotation = Quaternion.Identity, Scale = Vector3.One },
                RefBoneInverseRot = Quaternion.Identity, Links = []
            });
        }
        return profile;
    }

    private static SkeletalMesh Mesh(int bones)
    {
        var mesh = SkeletalMesh.Create();
        mesh.RefSkeleton = Enumerable.Range(0, bones).Select(i => new MeshBone { Name = $"FACE_{i}", Orientation = Quaternion.Identity, ParentIndex = i - 1 }).ToArray();
        return mesh;
    }

    private static List<AssetChoice> ProfileChoices(IMEPackage package)
    {
        var data = new AssetDB { Game = MEGame.LE2, FileList = [new FileNameDirKeyPair("Profiles.pcc", 0)], ContentDir = ["BioGame"] };
        foreach (string path in new[] { "Scene.SFX_HumanFemale_FaceFX", "SFXGame.SFX_HumanFemale_FaceFX", "SFXGame.SFX_HumanMale_FaceFX", "Scene.FXA_HMF_Kasumi" })
            data.FaceFXAssets.Add(new FaceFXAssetRecord(path) { Usages = [new FaceFXAssetUsage(0, data.FaceFXAssets.Count + 1, false)] });
        var catalog = AssetCatalog.Build(data, (_, _) => new IndexedFile("Profiles.pcc", AssetOrigin.BaseGame, "BioGame"));
        return AssetPicking.WithCatalog(package, [], AssetKind.FaceFXAsset, catalog);
    }

    private static List<AssetChoice> CatalogChoices()
    {
        var data = new AssetDB { Game = MEGame.LE2, FileList = [new FileNameDirKeyPair("Heads.pcc", 0)], ContentDir = ["BioGame"] };
        foreach (var (name, bones) in new[] { ("Body", 130), ("HMF_HED_Test", 44), ("CustomFace", 30) })
            data.Meshes.Add(new MeshRecord(name, true, false, bones) { InstancedFullPath = "Heads." + name, Usages = [new MeshUsage(0, data.Meshes.Count + 1, false)] });
        return AssetCatalog.Build(data, (_, _) => new IndexedFile("Heads.pcc", AssetOrigin.BaseGame, "BioGame")).Assets(AssetKind.SkeletalMesh).Select(AssetChoice.FromIndex).ToList();
    }
}
