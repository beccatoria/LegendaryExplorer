using LegendaryExplorer.Resources;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.D3DCompiler;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using ShaderFlags = LegendaryExplorer.Tools.LevelEditor.Scene3D.RenderContext.ShaderFlags;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class SelectionShaderTests
{
    [TestMethod]
    public void RenderFlags_HaveDistinctBitsAndAgreeWithShaderDefinitions()
    {
        var flags = Enum.GetValues<ShaderFlags>().Where(flag => flag != ShaderFlags.None).ToArray();
        Assert.AreEqual(flags.Length, flags.Distinct().Count(), "Independent render features must never share a flag bit.");
        foreach (var flag in flags) Assert.IsTrue(BitOperations.IsPow2(unchecked((uint)flag)), flag.ToString());

        Dictionary<string, ShaderFlags> shaderFlags = new()
        {
            ["FLAG_OVERLAY"] = ShaderFlags.Overlay,
            ["FLAG_VOLUMETRIC_TINT"] = ShaderFlags.VolumetricTint,
            ["FLAG_SPRITE"] = ShaderFlags.Sprite,
            ["FLAG_HIGHLIGHTED"] = ShaderFlags.Highlighted,
            ["FLAG_UNLIT"] = ShaderFlags.Unlit,
            ["FLAG_WIREFRAME"] = ShaderFlags.Wireframe,
            ["FLAG_SELECTED"] = ShaderFlags.Selected,
            ["FLAG_PRIMITIVE"] = ShaderFlags.PrimitiveRendering
        };
        foreach (var (name, flag) in shaderFlags)
            Assert.AreEqual(unchecked((uint)flag), ShaderFlag(name), name);
    }

    [TestMethod]
    public void OverlayGizmos_DoNotActivateTheVolumetricTintBranch()
    {
        var flags = ShaderFlags.PrimitiveRendering | ShaderFlags.Overlay;
        Assert.AreEqual(0u, unchecked((uint)flags) & ShaderFlag("FLAG_VOLUMETRIC_TINT"));
        Assert.AreNotEqual(0u, unchecked((uint)flags) & ShaderFlag("FLAG_OVERLAY"));
        var context = new MeshRenderContext(sharePackages: false) { RenderFlags = flags };
        using var cache = context.PackageCache;
        Assert.AreEqual(Vector4.Zero, context.SelectionColor);
        context.RenderFlags = ShaderFlags.Selected;
        Assert.IsTrue(context.SelectionColor.Z > 0, "Selected meshes still receive upstream's material tint.");
    }

    private static uint ShaderFlag(string name)
    {
        var match = Regex.Match(EmbeddedResources.LevelEditorShader, @"^#define\s+" + name + @"\s+\(1\s*<<\s*(\d+)\)", RegexOptions.Multiline);
        Assert.IsTrue(match.Success, $"Missing shader flag {name}.");
        return 1u << int.Parse(match.Groups[1].Value);
    }

    [TestMethod]
    [DataRow("PSMain")]
    [DataRow("PSMainHitProxy")]
    public void SelectionMaterialShader_Compiles(string entryPoint)
    {
        using var result = ShaderBytecode.Compile(EmbeddedResources.LevelEditorShader, entryPoint, "ps_5_0");
        Assert.IsNotNull(result.Bytecode);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(8)]
    public void SelectionResolveShader_CompilesForSampleCount(int samples)
    {
        using var result = ShaderBytecode.Compile($"#define MSAA_SAMPLES {samples}\n" + EmbeddedResources.LevelEditorShader,
            "PSMainResolve", "ps_5_0");
        Assert.IsNotNull(result.Bytecode);
    }
}
