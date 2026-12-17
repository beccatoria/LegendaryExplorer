using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class MaterialActivationMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    [DataRow(false, false, false)]
    [DataRow(true, false, false)]
    [DataRow(false, true, false)]
    [DataRow(true, true, false)]
    [DataRow(false, false, true)]
    public void AnimationActivation_RespectsGameFlagsAndStandalonePreview(bool activateAll, bool activateParameter, bool standalone)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("MaterialActivation.pcc", MEGame.LE3);
        MeshRenderContext context = standalone ? new MeshRenderContext() : new LevelEditorRenderContext();
        using var cache = context.PackageCache;
        context.MaterialTime = 1;
        var parent = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Parent", "MaterialInstanceConstant",
            Parameters(package.Game, 2, false));
        var values = Parameters(package.Game, 10, true, activateParameter);
        values.Add(new ObjectProperty(parent, "Parent"));
        values.Add(new BoolProperty(activateAll, "bAutoActivateAll"));
        var instance = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Animated", "MaterialInstanceTimeVarying", values);
        var material = new MaterialRenderProxy(context, instance);
        Evaluate(material, context);
        float expected = standalone || activateAll || activateParameter ? 5 : 2;
        AssertParameters(material, expected);
    }

    [TestMethod]
    [DataRow(false, 6f)]
    [DataRow(true, 10f)]
    public void InactiveChildAnimation_FallsBackToActiveParentCurve(bool standalone, float expected)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("InheritedMaterialCurves.pcc", MEGame.LE3);
        MeshRenderContext context = standalone ? new MeshRenderContext() : new LevelEditorRenderContext();
        using var cache = context.PackageCache;
        context.MaterialTime = 1;
        var parent = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Parent", "MaterialInstanceTimeVarying",
            Parameters(package.Game, 12, true, true));
        var values = Parameters(package.Game, 20, true);
        values.Add(new ObjectProperty(parent, "Parent"));
        var instance = LevelLightPreviewTests.Fixture.CreateExport(package, null, "Child", "MaterialInstanceTimeVarying", values);
        var material = new MaterialRenderProxy(context, instance);
        Evaluate(material, context);
        AssertParameters(material, expected);
    }

    private static PropertyCollection Parameters(MEGame game, float value, bool animated, bool autoActivate = false)
    {
        PropertyCollection scalar = [new NameProperty("Amount", "ParameterName"), new FloatProperty(value, "ParameterValue")];
        PropertyCollection vector = [new NameProperty("Tint", "ParameterName"), CommonStructs.LinearColorProp(value, value, value, 1, "ParameterValue")];
        if (animated)
        {
            var scalarCurve = new InterpCurve<float>();
            scalarCurve.AddPoint(0, 0, 0, 0, EInterpCurveMode.CIM_Linear);
            scalarCurve.AddPoint(2, value, 0, 0, EInterpCurveMode.CIM_Linear);
            scalar.Add(scalarCurve.ToStructProperty(game, "ParameterValueCurve"));
            scalar.Add(new BoolProperty(autoActivate, "bAutoActivate"));
            var vectorCurve = new InterpCurve<Vector3>();
            vectorCurve.AddPoint(0, Vector3.Zero, Vector3.Zero, Vector3.Zero, EInterpCurveMode.CIM_Linear);
            vectorCurve.AddPoint(2, new Vector3(value), Vector3.Zero, Vector3.Zero, EInterpCurveMode.CIM_Linear);
            vector.Add(vectorCurve.ToStructProperty(game, "ParameterValueCurve"));
            vector.Add(new BoolProperty(autoActivate, "bAutoActivate"));
        }
        return [new ArrayProperty<StructProperty>([new StructProperty("ScalarParameterValueOverTime", scalar, "ScalarParameterValues")], "ScalarParameterValues"),
            new ArrayProperty<StructProperty>([new StructProperty("VectorParameterValueOverTime", vector, "VectorParameterValues")], "VectorParameterValues")];
    }

    private static void Evaluate(MaterialRenderProxy material, MeshRenderContext context) => typeof(MaterialRenderProxy)
        .GetMethod("UpdateCurves", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(material, [context]);

    private static void AssertParameters(MaterialRenderProxy material, float expected)
    {
        var scalars = (Dictionary<string, float>)typeof(MaterialRenderProxy)
            .GetField("ScalarParameterValues", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(material);
        var vectors = (Dictionary<string, LinearColor>)typeof(MaterialRenderProxy)
            .GetField("VectorParameterValues", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(material);
        Assert.AreEqual(expected, scalars["Amount"], .0001f);
        Assert.AreEqual(expected, vectors["Tint"].R, .0001f);
        Assert.AreEqual(expected, vectors["Tint"].G, .0001f);
        Assert.AreEqual(expected, vectors["Tint"].B, .0001f);
    }
}
