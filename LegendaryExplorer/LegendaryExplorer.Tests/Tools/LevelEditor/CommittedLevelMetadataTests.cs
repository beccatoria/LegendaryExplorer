using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Helpers;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class CommittedLevelMetadataTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    public void HiddenActorCommittedAtOriginStillUpdatesTextureStreaming()
    {
        using var fixture = new Fixture();
        fixture.Actor.WriteProperty(CommonStructs.Vector3Prop(new Vector3(100, 0, 0), "location"));
        TextureStreamingUpdate.Begin(fixture.Level, [], fixture.Context.PackageCache).Complete([fixture.Component]);
        using var file = new OpenLevelFile(null, fixture.Package, fixture.Level);
        var actor = new TransformActor(fixture.Context, fixture.Actor) { OwningFile = file };
        file.Actors.Add(actor);
        fixture.Context.RenderContext.GetCategoryState(actor.Category).IsVisible = false;
        Assert.IsFalse(fixture.Context.RenderContext.IsActorVisible(actor), "The category eye hides this actor in the preview.");

        actor.Location = Vector3.Zero;
        ActorCommit.Commit([file]);

        var instances = fixture.Level.GetBinaryData<Level>().TextureToInstancesMap[fixture.Texture.UIndex].Instances;
        Assert.HasCount(1, instances);
        Assert.AreEqual(Vector3.Zero, instances[0].BoundingSphere.Center);
        Assert.IsGreaterThan(0f, instances[0].TexelFactor);
        Assert.IsFalse(actor.IsDirty);
    }

    [TestMethod]
    public void MovingOneMeshPreservesOtherInstancesAndDeletionRemovesOnlyItsOwn()
    {
        using var fixture = new Fixture();
        var other = fixture.AddActor("Other", new Vector3(200, 0, 0));
        TextureStreamingUpdate.Begin(fixture.Level, [], fixture.Context.PackageCache).Complete([fixture.Component, other]);
        var update = TextureStreamingUpdate.Begin(fixture.Level, [fixture.Component], fixture.Context.PackageCache);
        fixture.Actor.WriteProperty(CommonStructs.Vector3Prop(new Vector3(50, 0, 0), "location"));
        update.Complete([fixture.Component]);
        var instances = fixture.Level.GetBinaryData<Level>().TextureToInstancesMap[fixture.Texture.UIndex].Instances;
        CollectionAssert.AreEquivalent(new[] { 50f, 200f }, instances.Select(instance => instance.BoundingSphere.Center.X).ToArray());

        TextureStreamingUpdate.Begin(fixture.Level, [fixture.Component], fixture.Context.PackageCache).Complete([]);

        instances = fixture.Level.GetBinaryData<Level>().TextureToInstancesMap[fixture.Texture.UIndex].Instances;
        Assert.HasCount(1, instances);
        Assert.AreEqual(200f, instances[0].BoundingSphere.Center.X);
    }

    [TestMethod]
    public void NewlyBakedLightingAddsOnlyStreamedTexturesAndKeepsMaterialInstances()
    {
        using var fixture = new Fixture();
        TextureStreamingUpdate.Begin(fixture.Level, [], fixture.Context.PackageCache).Complete([fixture.Component]);
        var streamed = fixture.Create(null, "StreamedLightmap", "LightMapTexture2D", []);
        streamed.WriteBinary(new LightMapTexture2D { Mips = [], TextureGuid = Guid.NewGuid(), LightMapFlags = ELightMapFlags.LMF_Streamed });
        var resident = fixture.Create(null, "ResidentLightmap", "LightMapTexture2D", []);
        resident.WriteBinary(new LightMapTexture2D { Mips = [], TextureGuid = Guid.NewGuid(), LightMapFlags = ELightMapFlags.LMF_None });
        var component = StaticMeshComponent.Create();
        component.LODData = [new StaticMeshComponentLODInfo
        {
            ShadowMaps = [], ShadowVertexBuffers = [],
            LightMap = new LightMap_2D
            {
                LightMapType = ELightMapType.LMT_2D, LightGuids = [], Texture1 = streamed.UIndex, Texture2 = resident.UIndex,
                CoordinateScale = new Vector2(0.5f, 0.25f)
            }
        }];
        fixture.Component.WriteBinary(component);

        TextureStreamingUpdate.AddLighting(fixture.Level, [fixture.Component], new System.Collections.Generic.HashSet<ExportEntry> { streamed, resident }, fixture.Context.PackageCache);

        var map = fixture.Level.GetBinaryData<Level>().TextureToInstancesMap;
        Assert.HasCount(1, map[fixture.Texture.UIndex].Instances);
        Assert.HasCount(1, map[streamed.UIndex].Instances);
        Assert.AreEqual(40f, map[streamed.UIndex].Instances[0].TexelFactor, 0.001f);
        Assert.IsFalse(map.ContainsKey(resident.UIndex));
    }

    [TestMethod]
    public void CollectionCollisionUsesCommittedMatrixScaleAndReusesMatchingCacheEntry()
    {
        using var fixture = new Fixture();
        fixture.UseConvexCollisionWithoutCooking();
        var collection = fixture.Create(null, "Collection", "StaticMeshCollectionActor",
            [new ArrayProperty<ObjectProperty>([new ObjectProperty(fixture.Component.UIndex)], "StaticMeshComponents")]);
        fixture.Component.idxLink = collection.UIndex;
        var scale = new Vector3(-2, 3, 4);
        collection.WriteBinary(new StaticMeshCollectionActor
        {
            Export = collection,
            Components = [fixture.Component.UIndex],
            LocalToWorldTransforms = [Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationZ(0.4f)]
        });
        var level = fixture.Level.GetBinaryData<Level>();
        level.CachedPhysSMDataMap.Add(fixture.Mesh.UIndex, new CachedPhysSMData { Scale3D = scale, CachedDataIndex = 0 });
        level.CachedPhysSMDataStore.Add(new KCachedConvexData { CachedConvexElements = [] });
        fixture.Level.WriteBinary(level);
        var before = fixture.Level.Data.ToArray();

        StaticMeshCollisionCache.AddMissing(fixture.Level, [fixture.Component], fixture.Context.PackageCache);

        CollectionAssert.AreEqual(before, fixture.Level.Data, "The actual collection scale already has a cache entry; identity scale must not be cooked instead.");
    }

    [TestMethod]
    public void AbsoluteComponentScaleIgnoresOwnerScaleWhenReusingCollision()
    {
        using var fixture = new Fixture();
        fixture.UseConvexCollisionWithoutCooking();
        fixture.Actor.WriteProperty(new FloatProperty(7f, "DrawScale"));
        fixture.Component.WriteProperties([
            new ObjectProperty(fixture.Mesh, "StaticMesh"), new BoolProperty(true, "AbsoluteScale"),
            new FloatProperty(2f, "Scale"), CommonStructs.Vector3Prop(new Vector3(1, 2, 3), "Scale3D")]);
        var level = fixture.Level.GetBinaryData<Level>();
        level.CachedPhysSMDataMap.Add(fixture.Mesh.UIndex, new CachedPhysSMData { Scale3D = new Vector3(2, 4, 6), CachedDataIndex = 0 });
        level.CachedPhysSMDataStore.Add(new KCachedConvexData { CachedConvexElements = [] });
        fixture.Level.WriteBinary(level);
        var before = fixture.Level.Data.ToArray();

        StaticMeshCollisionCache.AddMissing(fixture.Level, [fixture.Component], fixture.Context.PackageCache);

        CollectionAssert.AreEqual(before, fixture.Level.Data);
    }

    [TestMethod]
    [TestCategory("Native")]
    public void CollisionAndStreamingMetadataRollBackTogetherWhenTransactionIsAbandoned()
    {
        using var fixture = new Fixture();
        fixture.Mesh.WriteProperty(new BoolProperty(false, "UseSimpleRigidBodyCollision"));
        var beforeLevel = fixture.Level.Data.ToArray();
        var beforeActor = fixture.Actor.Data.ToArray();
        using (PackageEditScope.Begin(fixture.Package))
        {
            var streaming = TextureStreamingUpdate.Begin(fixture.Level, [], fixture.Context.PackageCache);
            fixture.Actor.WriteProperty(CommonStructs.Vector3Prop(new Vector3(50, 0, 0), "location"));
            StaticMeshCollisionCache.AddMissing(fixture.Level, [fixture.Component], fixture.Context.PackageCache);
            streaming.Complete([fixture.Component]);
            var changed = fixture.Level.GetBinaryData<Level>();
            Assert.HasCount(1, changed.CachedPhysPerTriSMDataStore);
            Assert.IsGreaterThan(0, changed.CachedPhysPerTriSMDataStore[0].CachedPerTriData.Length);
            Assert.AreEqual(BrushComponent.CurrentCachedPhysBrushDataVersion, changed.CachedPhysSMDataVersion);
            Assert.AreEqual(50f, changed.TextureToInstancesMap[fixture.Texture.UIndex].Instances.Single().BoundingSphere.Center.X);
            // A later participant failed: do not complete the same scope ActorCommit uses.
        }

        CollectionAssert.AreEqual(beforeLevel, fixture.Level.Data);
        CollectionAssert.AreEqual(beforeActor, fixture.Actor.Data);
    }

    private sealed class TransformActor(IActorEditorContext context, ExportEntry export) : ActorProxy(context, export);

    private sealed class Context : IActorEditorContext
    {
        public LevelEditorRenderContext RenderContext { get; } = new();
        public PackageCache PackageCache => RenderContext.PackageCache;
        public bool IsApplyingUndoRedo => true;
    }

    private sealed class Fixture : IDisposable
    {
        public IMEPackage Package { get; } = MEPackageHandler.CreateMemoryEmptyPackage("CommitMetadata.pcc", MEGame.LE3);
        public Context Context { get; } = new();
        public ExportEntry Level { get; }
        public ExportEntry Actor { get; }
        public ExportEntry Component { get; }
        public ExportEntry Mesh { get; }
        public ExportEntry Texture { get; }

        public Fixture()
        {
            Level = Create(null, "PersistentLevel", "Level", []);
            Level.WriteBinary(LegendaryExplorerCore.Unreal.BinaryConverters.Level.Create(Package.Game));
            Texture = Create(null, "Texture", "Texture2D", []);
            var material = Create(null, "Material", "Material", []);
            var materialBinary = Material.Create();
            materialBinary.SM3MaterialResource.UniformExpressionTextures = [Texture.UIndex];
            material.WriteBinary(materialBinary);
            Mesh = Create(null, "Mesh", "StaticMesh", []);
            var mesh = StaticMesh.Create();
            mesh.Bounds = new BoxSphereBounds { Origin = Vector3.Zero, BoxExtent = new Vector3(10), SphereRadius = 17.32f };
            mesh.LODModels = [new StaticMeshRenderData
            {
                RawTriangles = [], Elements = [new StaticMeshElement { Material = material.UIndex, NumTriangles = 1, MaxVertexIndex = 2, Fragments = [] }],
                PositionVertexBuffer = new PositionVertexBuffer { Stride = 12, NumVertices = 3, VertexData = [Vector3.Zero, Vector3.UnitX * 10, Vector3.UnitY * 10] },
                VertexBuffer = new StaticMeshVertexBuffer
                {
                    NumTexCoords = 1, NumVertices = 3, Stride = 16, bUseFullPrecisionUVs = true,
                    VertexData = new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY }.Select(uv => new StaticMeshVertexBuffer.StaticMeshFullVertex { FullPrecisionUVs = [uv] }).ToArray()
                },
                ColorVertexBuffer = new ColorVertexBuffer { Stride = 4, NumVertices = 3, VertexData = new LegendaryExplorerCore.SharpDX.Color[3] },
                ShadowExtrusionVertexBuffer = new ExtrusionVertexBuffer { Stride = 4, NumVertices = 3, VertexData = new float[3] },
                NumVertices = 3, IndexBuffer = [0, 1, 2], WireframeIndexBuffer = [], Edges = [], ShadowTriangleDoubleSided = []
            }];
            Mesh.WriteBinary(mesh);
            Component = AddActor("Actor", Vector3.Zero);
            Actor = Component.Parent as ExportEntry;
        }

        public ExportEntry AddActor(string name, Vector3 location)
        {
            var actor = Create(Level, name, "StaticMeshActor", [CommonStructs.Vector3Prop(location, "location"), new BoolProperty(true, "bStatic")]);
            var component = Create(actor, name + "Component", "StaticMeshComponent", [new ObjectProperty(Mesh, "StaticMesh")]);
            component.WriteBinary(StaticMeshComponent.Create());
            var binary = Level.GetBinaryData<Level>();
            binary.Actors.Add(actor.UIndex);
            Level.WriteBinary(binary);
            return component;
        }

        public void UseConvexCollisionWithoutCooking()
        {
            var body = Create(null, "Body", "RB_BodySetup", [new StructProperty("KAggregateGeom",
                [new ArrayProperty<StructProperty>([new StructProperty("KConvexElem", [], "ConvexElems")], "ConvexElems")], "AggGeom")]);
            Mesh.WriteProperty(new ObjectProperty(body, "BodySetup"));
        }

        public ExportEntry Create(IEntry parent, string name, string className, PropertyCollection properties) =>
            LevelLightPreviewTests.Fixture.CreateExport(Package, parent, name, className, properties);

        public void Dispose()
        {
            Context.RenderContext.UnloadLevel();
            Package.Dispose();
        }
    }
}
