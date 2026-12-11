using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using LegendaryExplorer.Tools.MaterialEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Packages.CloningImportingAndRelinking;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorer.Tests.Tools.MaterialEditor;

[TestClass]
[DoNotParallelize]
public class CrossGameMaterialMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    [DataRow(MEGame.LE1, MEGame.LE2)]
    [DataRow(MEGame.LE2, MEGame.LE3)]
    [DataRow(MEGame.LE3, MEGame.LE1)]
    public void WritingTranslatedGraph_PreservesDestinationIdentityBinaryAndUnrelatedExports(MEGame sourceGame, MEGame targetGame)
    {
        using var source = MEPackageHandler.CreateMemoryEmptyPackage("SourceGraph.pcc", sourceGame);
        var material = CreateMaterial(source);
        var sourceBytes = source.Exports.ToDictionary(export => export.UIndex, export => export.Data.ToArray());
        using var document = new MaterialGraphDocument(material);
        var translated = MaterialGraphTranslation.Translate(document, document.Snapshot(), targetGame, _ => null);
        Assert.IsTrue(translated.Success, string.Join("; ", translated.Refusals.Select(refusal => refusal.Message)));
        using var destination = MEPackageHandler.CreateMemoryEmptyPackage("TargetGraph.pcc", targetGame);
        var target = destination.CreateExport("TargetMaterial", "Material", indexed: false);
        var binary = Material.Create();
        binary.SM3MaterialResource.ID = Guid.NewGuid();
        target.WriteBinary(binary);
        var unrelated = destination.CreateExport("Unrelated", "Actor", indexed: false);
        unrelated.WriteProperty(new FloatProperty(42, "DrawScale"));
        byte[] unrelatedBefore = unrelated.Data.ToArray();
        int targetIndex = target.UIndex;

        var written = document.WriteGraphOver(target, translated.State,
            entry => destination.GetEntryOrAddImport(entry.InstancedFullPath, entry.ClassName));

        Assert.AreSame(target, written);
        Assert.AreEqual(targetIndex, target.UIndex);
        Assert.AreEqual("TargetMaterial", target.ObjectName.Instanced);
        Assert.AreEqual(binary.SM3MaterialResource.ID, target.GetBinaryData<Material>().SM3MaterialResource.ID,
            "Writing the graph must leave the ported binary for the shader rebuild step.");
        var expressions = target.GetProperty<ArrayProperty<ObjectProperty>>("Expressions")
            .Select(reference => destination.GetUExport(reference.Value)).ToArray();
        Assert.HasCount(2, expressions);
        Assert.IsTrue(expressions.All(expression => expression.Parent == target));
        var constant = expressions.Single(expression => expression.ClassName == "MaterialExpressionConstant");
        var multiply = expressions.Single(expression => expression.ClassName == "MaterialExpressionMultiply");
        Assert.AreEqual(.25f, constant.GetProperty<FloatProperty>("R").Value);
        Assert.AreEqual(constant.UIndex, multiply.GetProperty<StructProperty>("A").GetProp<ObjectProperty>("Expression").Value);
        CollectionAssert.AreEqual(unrelatedBefore, unrelated.Data);
        foreach (var export in source.Exports) CollectionAssert.AreEqual(sourceBytes[export.UIndex], export.Data);
    }

    [TestMethod]
    public void CrossGameClipboard_KeepsInternalWiresAndIndependentCopiesAndCanRestorePreviousGraph()
    {
        using var source = MEPackageHandler.CreateMemoryEmptyPackage("CopySource.pcc", MEGame.LE2);
        using var destination = MEPackageHandler.CreateMemoryEmptyPackage("CopyTarget.pcc", MEGame.LE3);
        using var sourceDocument = new MaterialGraphDocument(CreateMaterial(source));
        using var destinationDocument = new MaterialGraphDocument(null, "Material", game: MEGame.LE3);
        destinationDocument.Add("MaterialExpressionConstant", new Point(10, 10));
        var before = destinationDocument.Snapshot();
        try
        {
            Assert.IsTrue(MaterialGraphClipboard.Copy(sourceDocument, sourceDocument.Draft.Nodes, source, true, out var copyIssues));
            Assert.IsEmpty(copyIssues);
            var pasted = MaterialGraphClipboard.Paste(destinationDocument, destination, null, new Point(200, 200), out var pasteIssues);
            Assert.IsEmpty(pasteIssues);
            Assert.HasCount(2, pasted);
            Assert.HasCount(3, destinationDocument.Draft.Nodes);
            var constant = pasted.Single(node => node.ClassName == "MaterialExpressionConstant");
            var multiply = pasted.Single(node => node.ClassName == "MaterialExpressionMultiply");
            Assert.AreEqual(constant.Id, MaterialGraphDocument.Inputs(multiply).Single(input => input.Name == "A").Source);
            constant.Properties.AddOrReplaceProp(new FloatProperty(.9f, "R"));
            Assert.AreEqual(.25f, sourceDocument.Draft.Nodes.Single(node => node.ClassName == "MaterialExpressionConstant").Properties.GetProp<FloatProperty>("R").Value);
            destinationDocument.Restore(before);
            Assert.HasCount(1, destinationDocument.Draft.Nodes);
            Assert.IsEmpty(destination.Exports, "Pasting nodes must stay local to the graph until it is written.");
        }
        finally { MaterialGraphClipboard.Clear(); }
    }

    private static ExportEntry CreateMaterial(IMEPackage package)
    {
        var material = package.CreateExport("SourceMaterial", "Material", indexed: false);
        var constant = package.CreateExport("Constant", "MaterialExpressionConstant", material, indexed: false);
        constant.WriteProperties([new FloatProperty(.25f, "R"), new IntProperty(10, "MaterialExpressionEditorX"), new IntProperty(20, "MaterialExpressionEditorY")]);
        var multiply = package.CreateExport("Multiply", "MaterialExpressionMultiply", material, indexed: false);
        multiply.WriteProperties([Input("A", constant), Input("B", constant), new IntProperty(100, "MaterialExpressionEditorX"), new IntProperty(20, "MaterialExpressionEditorY")]);
        material.WriteProperties([new ArrayProperty<ObjectProperty>([new(constant.UIndex), new(multiply.UIndex)], "Expressions"), Input("DiffuseColor", multiply)]);
        material.WriteBinary(Material.Create());
        return material;
    }

    private static StructProperty Input(string name, ExportEntry expression) => new("ExpressionInput",
        [new ObjectProperty(expression.UIndex, "Expression"), new IntProperty(0, "OutputIndex")], name);
}
