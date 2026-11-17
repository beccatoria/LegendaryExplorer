using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BinaryPack;
using LegendaryExplorer.Tools.AssetDatabase;
using LegendaryExplorerCore.Packages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.AssetDatabase;

[TestClass]
public class AssetDatabaseCompatibilityTests
{
    private static string LegacyFixturePath => Path.Combine(AppContext.BaseDirectory, "TestData", "AssetDatabase", "AssetDB-v9.bin");

    [TestMethod]
    public void ReadsVersionNineGeneratedByThePreviousFork()
    {
        var legacy = BinaryConverter.Deserialize<AssetDBLegacyV9>(File.ReadAllBytes(LegacyFixturePath));
        var database = legacy.ToAssetDB();

        Assert.AreEqual("9.0", database.DatabaseVersion);
        Assert.AreEqual("Material", database.Materials.Single().MaterialName);
        Assert.AreEqual(42, database.Materials.Single().Usages.Single().UIndex);
        Assert.AreEqual(13, database.Meshes.Single().BoneCount);
        Assert.AreEqual(43, database.Meshes.Single().Usages.Single().UIndex);
        Assert.AreEqual(7, database.Particles.Single().EffectCount);
        Assert.AreEqual(44, database.Particles.Single().Usages.Single().UIndex);
    }

    [TestMethod]
    public void WritingVersionNinePreservesThePreviousBinaryLayout()
    {
        var database = new AssetDB { Game = MEGame.LE2, GenerationDate = "legacy fixture", DatabaseVersion = "11.0" };
        var material = new MaterialRecord("Material", "Package", true, [new MatSetting("bUsedWithDecals", "BoolProperty", "True")])
        {
            InstancedFullPath = "Package.Material",
            ClassName = "Material",
            ParentPath = "Package.Parent"
        };
        material.Usages.Add(new MatUsage(3, 42, true));
        database.Materials.Add(material);
        var mesh = new MeshRecord("Mesh", true, true, 13) { InstancedFullPath = "Package.Mesh" };
        mesh.Usages.Add(new MeshUsage(4, 43, true));
        database.Meshes.Add(mesh);
        var particle = new ParticleSysRecord("Particle", "Package", true, true, 7, ParticleSysRecord.VFXClass.ParticleSystem)
        {
            InstancedFullPath = "Package.Particle"
        };
        particle.Usages.Add(new ParticleSysUsage(5, 44, true, true));
        database.Particles.Add(particle);
        database.RemoteEvents.Add(new RemoteEventRecord("RemoteEvent"));
        using var stream = new MemoryStream();

        BinaryConverter.Serialize(AssetDBLegacyV9.FromAssetDB(database), stream);

        CollectionAssert.AreEqual(File.ReadAllBytes(LegacyFixturePath), stream.ToArray());
    }

    [TestMethod]
    public async Task CurrentContainerRoundtripRetainsAssetPickerMetadataAndForkCatalogRecords()
    {
        var source = new AssetDB { Game = MEGame.LE2, GenerationDate = "combined schema", DatabaseVersion = AssetDatabaseWindow.dbCurrentBuild };
        source.ContentDir.Add("DLC_MOD_Test");
        source.FileList.Add(new FileNameDirKeyPair("BioD_Test.pcc", 0));
        var material = new MaterialRecord("FogInstance", "Effects", true, [new MatSetting("bUsedWithDecals", "BoolProperty", "True")])
        {
            InstancedFullPath = "Effects.FogInstance",
            ClassName = "MaterialInstanceConstant",
            ParentPath = "Effects.FogParent"
        };
        material.Usages.Add(new MatUsage(0, 42, true));
        source.Materials.Add(material);
        var mesh = new MeshRecord("FogCard", false, true, 0) { InstancedFullPath = "VolumetricMeshes.FogCard" };
        mesh.Usages.Add(new MeshUsage(0, 43, true));
        source.Meshes.Add(mesh);
        var volume = new MeshRecord("BlockingVolume", false, true, MeshRecord.BlockingVolumeBoneCountSentinel);
        volume.Usages.Add(new MeshUsage(0, 44, true));
        source.Meshes.Add(volume);
        var particle = new ParticleSysRecord("FogParticle", "Effects", false, true, 7, ParticleSysRecord.VFXClass.ParticleSystem)
        {
            InstancedFullPath = "Effects.FogParticle"
        };
        particle.Usages.Add(new ParticleSysUsage(0, 45, false, true));
        source.Particles.Add(particle);
        var remoteEvent = new RemoteEventRecord("StartFog");
        remoteEvent.Usages.Add(new RemoteEventUsage(0, 46, true, RemoteEventUsageType.SeqAct));
        remoteEvent.Usages.Add(new RemoteEventUsage(0, 47, true, RemoteEventUsageType.SeqEvt));
        source.RemoteEvents.Add(remoteEvent);

        string path = Path.GetTempFileName();
        try
        {
            // Match the writer's container: the combined schema plus its v9 compatibility entry.
            // The public loader must choose the current entry, since v9 loses the new metadata and Remote Events.
            using (var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
            {
                using (var payload = archive.CreateEntry($"MasterDB.LE2_{AssetDatabaseWindow.dbCurrentBuild}.bin").Open())
                    BinaryConverter.Serialize(source, payload);
                using (var legacy = archive.CreateEntry("MasterDB.LE2_9.0.bin").Open())
                    BinaryConverter.Serialize(AssetDBLegacyV9.FromAssetDB(source), legacy);
            }
            var loaded = new AssetDB();

            await AssetDatabaseWindow.LoadDatabase(path, MEGame.LE2, loaded, CancellationToken.None);

            Assert.AreEqual("11.0", loaded.DatabaseVersion);
            Assert.AreEqual(source.Game, loaded.Game);
            Assert.AreEqual(source.GenerationDate, loaded.GenerationDate);
            CollectionAssert.AreEqual(source.FileList, loaded.FileList);
            CollectionAssert.AreEqual(source.ContentDir, loaded.ContentDir);
            var loadedMaterial = loaded.Materials.Single();
            Assert.AreEqual(material.InstancedFullPath, loadedMaterial.InstancedFullPath);
            Assert.AreEqual(material.ClassName, loadedMaterial.ClassName);
            Assert.AreEqual(material.ParentPath, loadedMaterial.ParentPath);
            CollectionAssert.AreEqual(material.MatSettings, loadedMaterial.MatSettings);
            CollectionAssert.AreEqual(material.Usages, loadedMaterial.Usages);
            var loadedMesh = loaded.Meshes.Single(record => !record.IsVolume);
            Assert.AreEqual(mesh.InstancedFullPath, loadedMesh.InstancedFullPath);
            CollectionAssert.AreEqual(mesh.Usages, loadedMesh.Usages);
            var loadedVolume = loaded.Meshes.Single(record => record.IsVolume);
            Assert.IsTrue(loadedVolume.IsBlockingVolume);
            Assert.IsNull(loadedVolume.InstancedFullPath, "Volume catalog entries must not become mesh-picker assets.");
            CollectionAssert.AreEqual(volume.Usages, loadedVolume.Usages);
            Assert.AreEqual(particle.InstancedFullPath, loaded.Particles.Single().InstancedFullPath);
            Assert.AreEqual(particle.EffectCount, loaded.Particles.Single().EffectCount);
            CollectionAssert.AreEqual(particle.Usages, loaded.Particles.Single().Usages);
            Assert.AreEqual(remoteEvent.EventName, loaded.RemoteEvents.Single().EventName);
            CollectionAssert.AreEqual(remoteEvent.Usages, loaded.RemoteEvents.Single().Usages);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task VersionTenRequiresARebuildBeforeReadingItsAmbiguousPayload()
    {
        string path = Path.GetTempFileName();
        try
        {
            using (var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("MasterDB.LE2_10.0.bin");
                using var payload = entry.Open();
                payload.Write([1, 2, 3]);
            }
            var database = new AssetDB();

            await AssetDatabaseWindow.LoadDatabase(path, MEGame.LE2, database, CancellationToken.None);

            Assert.AreEqual("10.0", database.DatabaseVersion);
            Assert.AreNotEqual(AssetDatabaseWindow.dbCurrentBuild, database.DatabaseVersion);
            Assert.IsEmpty(database.Materials);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
