using System;
using System.IO;
using System.Numerics;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Pathing;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorerCore.Tests;

[TestClass]
public class LevelTextureStreamingTests
{
    [TestMethod]
    public void RebuildingIncludesPlacedOriginComponentAndSkipsUnplacedComponent()
    {
        GlobalTest.Init();
        using var package = MEPackageHandler.CreateAndOpenPackage(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".pcc"), MEGame.LE3);
        var world = package.CreateExport("TheWorld", "World", indexed: false);
        var level = package.CreateExport("PersistentLevel", "Level", world, indexed: false);
        level.WriteBinary(Level.Create(package.Game));
        var actor = package.CreateExport("AtWorldOrigin", "StaticMeshActor", level);
        var mesh = package.CreateExport("Mesh", "StaticMesh");
        mesh.WriteBinary(StaticMesh.Create());
        var texture = package.CreateExport("BakedLighting", "LightMapTexture2D");

        AddComponent("Placed", actor);
        AddComponent("Unplaced", level);

        LevelTools.CalculateTextureToInstancesMap(package, new TieredPackageCache(null));

        var streamingMap = ObjectBinary.From<Level>(level).TextureToInstancesMap;
        Assert.IsTrue(streamingMap.TryGetValue(texture.UIndex, out var entry));
        Assert.HasCount(1, entry.Instances);
        Assert.AreEqual(Vector3.Zero, entry.Instances[0].BoundingSphere.Center);

        void AddComponent(string name, ExportEntry parent)
        {
            var component = package.CreateExport(name, "StaticMeshComponent", parent);
            component.WriteProperty(new ObjectProperty(mesh, "StaticMesh"));
            var binary = StaticMeshComponent.Create();
            binary.LODData =
            [
                new StaticMeshComponentLODInfo
                {
                    ShadowMaps = [],
                    ShadowVertexBuffers = [],
                    LightMap = new LightMap_2D
                    {
                        LightMapType = ELightMapType.LMT_2D,
                        LightGuids = [],
                        Texture1 = texture.UIndex,
                        CoordinateScale = Vector2.One
                    }
                }
            ];
            component.WriteBinary(binary);
        }
    }
}
