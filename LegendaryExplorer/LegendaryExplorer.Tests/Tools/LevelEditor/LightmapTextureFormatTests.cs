using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using LegendaryExplorer.Lightmaps.Codec;
using LegendaryExplorer.Lightmaps.Game;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LightmapTextureFormatTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    [DataRow("PF_DXT1", 8)]
    [DataRow("PF_BC7", 16)]
    [TestCategory("Native")]
    public void NativeEncoderKeepsOpaqueColourAndDecoderCropsPartialBlocks(string format, int bytesPerBlock)
    {
        var level = Solid(4, 4);

        var encoded = LightmapTextureWriter.Encode([level], format).Single();
        var decoded = PackageLightmaps.DecodeRgb(encoded, format, 4, 4);
        var cropped = PackageLightmaps.DecodeRgb(encoded, format, 3, 2);

        Assert.HasCount(bytesPerBlock, encoded);
        Assert.HasCount(4 * 4 * 3, decoded);
        Assert.HasCount(3 * 2 * 3, cropped);
        for (int texel = 0; texel < 16; texel++)
        {
            Assert.AreEqual(16, (int)decoded[texel * 3], 10);
            Assert.AreEqual(128, (int)decoded[texel * 3 + 1], 10);
            Assert.AreEqual(240, (int)decoded[texel * 3 + 2], 10);
        }
        CollectionAssert.AreEqual(decoded[..9].Concat(decoded[12..21]).ToArray(), cropped);
    }

    [TestMethod]
    [DataRow("PF_DXT1", 7)]
    [DataRow("PF_BC7", 15)]
    [DataRow("PF_A8R8G8B8", 15)]
    public void DecoderRejectsTruncatedMipsBeforeNativeConversion(string format, int length)
        => Assert.ThrowsExactly<InvalidDataException>(() => PackageLightmaps.DecodeRgb(new byte[length], format, 2, 2));

    [TestMethod]
    public void CompressedMipsStayWholeBlocksWhileDirectionAtlasReachesOneTexel()
    {
        var top = Solid(8, 8);
        var bc7 = MipChain.BuildDilated(top, MipAveraging.Bytes, minSize: MipChain.MinMipSize("PF_BC7"));
        var direction = MipChain.BuildDilated(top, MipAveraging.Bytes, minSize: MipChain.MinMipSize("PF_A8R8G8B8"));

        CollectionAssert.AreEqual(new[] { 8, 4, 4, 4 }, bc7.Select(mip => mip.Width).ToArray());
        CollectionAssert.AreEqual(new[] { 8, 4, 2, 1 }, direction.Select(mip => mip.Width).ToArray());
        Assert.AreEqual("PF_BC7", LightmapTextureFormats.Default.PixelFormat());
        var bgra = LightmapTextureWriter.Encode([top], "PF_A8R8G8B8").Single();
        CollectionAssert.AreEqual(new byte[] { 240, 128, 16, 0 }, bgra[..4]);
    }

    [TestMethod]
    [DataRow(MEGame.LE1, "PF_BC7")]
    [DataRow(MEGame.LE2, "PF_BC7")]
    [DataRow(MEGame.LE3, "PF_BC7")]
    [DataRow(MEGame.LE3, "PF_DXT1")]
    [TestCategory("Native")]
    public void WritingLightmapPreservesFormatAndFullBlockTailAcrossLegendaryGames(MEGame game, string format)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("LightmapFormat.pcc", game);
        var texture = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Lightmap", "LightMapTexture2D", []);
        texture.WriteBinary(new LightMapTexture2D { Mips = [], TextureGuid = Guid.NewGuid(), LightMapFlags = ELightMapFlags.LMF_None });
        var top = Solid(8, 8);
        var levels = MipChain.BuildDilated(top, MipAveraging.Bytes, minSize: MipChain.MinMipSize(format));
        var encoded = LightmapTextureWriter.Encode(levels, format);

        LightmapTextureWriter.Write(texture, format, 8, 8, encoded, null, true);

        Assert.AreEqual(format, texture.GetProperty<EnumProperty>("Format").Value.Name);
        var parsed = new LegendaryExplorerCore.Unreal.Classes.Texture2D(texture);
        Assert.HasCount(4, parsed.Mips);
        Assert.AreEqual(1, parsed.Mips[^1].width);
        Assert.AreEqual(format == "PF_BC7" ? 16 : 8, parsed.Mips[^1].uncompressedSize);
        var decoded = PackageLightmaps.ReadTopMip(package, texture.UIndex);
        Assert.AreEqual(format, decoded.Format);
        Assert.AreEqual(8, decoded.Width);
        Assert.HasCount(8 * 8 * 3, decoded.Rgb);
    }

    private static MipLevel Solid(int width, int height)
    {
        var level = MipLevel.Create(width, height);
        for (int index = 0; index < width * height; index++)
        {
            level.Rgb[index * 3] = 16;
            level.Rgb[index * 3 + 1] = 128;
            level.Rgb[index * 3 + 2] = 240;
            level.Coverage[index] = 255;
        }
        return level;
    }
}
