using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using System.Numerics;
using System.Windows.Controls;
using System.Threading;
using System.Threading.Tasks;
using LegendaryExplorer.Dialogs;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Unreal;
using LegendaryExplorerCore.Unreal.BinaryConverters;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LevelEditorControlsWorkflowTests
{
    [TestMethod]
    public async Task DraftLights_CommitKeepsIndividualHidesSelectionsAndGroupUndo()
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("DraftVisibility.pcc", MEGame.LE2);
        await LevelEditorTestHost.RunAsync(editor =>
        {
            var levelExport = LevelLightPreviewTests.Fixture.CreateExport(package, null, "PersistentLevel", "Level", []);
            levelExport.WriteBinary(Level.Create(package.Game));
            var template = LevelLightPreviewTests.Fixture.CreateExport(package, null, "LightTemplate", "PointLightComponent",
                [new FloatProperty(2, "Brightness"), new FloatProperty(100, "Radius")]);
            template.WriteBinary(LightComponent.Create());
            var lightClass = new ImportEntry(package) { ObjectName = "PointLight", ClassName = "Class", PackageFile = "Engine" };
            package.AddImport(lightClass);
            var file = new OpenLevelFile(editor, package, levelExport);
            editor.OpenFiles.Add(file);
            LightActorProxy Draft(string name, Vector3 location)
            {
                var record = editor.RenderContext.Registry.CreateDraft(package, lightClass, name, false, false);
                var properties = new PropertyCollection { CommonStructs.Vector3Prop(location, "Location") };
                var actor = (LightActorProxy)Activator.CreateInstance(typeof(LightActorProxy), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, [editor, record, properties, template], null);
                actor.OwningFile = file;
                editor.AddActor(actor);
                return actor;
            }
            var first = Draft("PointLight_0", new Vector3(10, 0, 0));
            var second = Draft("PointLight_1", new Vector3(20, 0, 0));
            string firstDraftKey = first.VisibilityKey, secondDraftKey = second.VisibilityKey;
            var outliner = (ListBox)editor.FindName("MeshExportsList");
            outliner.SelectedItems.Add(first);
            outliner.SelectedItems.Add(second);
            ((IActorEditorContext)editor).Select([first, second]);
            Invoke(editor, "CreateActorGroupFromSelection");
            Assert.IsTrue(editor.HasActiveTransformGroup);
            editor.ToggleSelectedActorVisibilityCommand.Execute(first);
            Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
            Assert.IsTrue((bool)Invoke(editor, "CommitChangesForFiles", (object)new[] { file }));

            Assert.IsFalse(first.IsDraft);
            Assert.IsFalse(second.IsDraft);
            Assert.AreNotEqual(firstDraftKey, first.VisibilityKey);
            Assert.AreNotEqual(secondDraftKey, second.VisibilityKey);
            Assert.IsTrue(editor.RenderContext.IndividualVisibility.IsHidden(first.VisibilityKey));
            Assert.IsFalse(editor.RenderContext.IndividualVisibility.IsHidden(firstDraftKey));
            Assert.IsFalse(editor.RenderContext.IsActorVisible(first));
            CollectionAssert.AreEquivalent(new[] { first, second }, outliner.SelectedItems.Cast<ActorProxy>().ToList());
            Assert.IsNull(editor.SelectedActor);
            Assert.AreSame(second, editor.PrimarySelectedActor);
            Assert.AreSame(second, editor.NumericTransformActor);
            CollectionAssert.AreEquivalent(new[] { first, second }, editor.ActiveTransformGroup.Members.ToList());
            Assert.IsFalse(editor.UndoHistory.CanUndo, "Upstream commit clears the preceding undo history.");
            var firstBefore = first.SnapshotTransform();
            var secondBefore = second.SnapshotTransform();
            editor.TransformNudgeCommand.Execute("T+X");
            Assert.AreNotEqual(firstBefore.Location, first.Location);
            Assert.AreNotEqual(secondBefore.Location, second.Location);
            editor.Undo();
            Assert.AreEqual(firstBefore, first.SnapshotTransform());
            Assert.AreEqual(secondBefore, second.SnapshotTransform());
            Assert.IsFalse(editor.UndoHistory.CanUndo, "The whole group nudge is one undo step.");
            Assert.HasCount(2, levelExport.GetBinaryData<Level>().Actors);
            return Task.CompletedTask;
        }).WaitAsync(TimeSpan.FromSeconds(20));
    }
    private static object Invoke(object target, string name, params object[] arguments)
        => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, arguments);

}
