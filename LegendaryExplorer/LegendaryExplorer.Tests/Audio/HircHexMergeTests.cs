using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LegendaryExplorer.UserControls.ExportLoaderControls.Soundpanel;
using LegendaryExplorer.Tools.PackageEditor.Experiments;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.Sound.Wwise;
using LegendaryExplorerCore.Unreal;
using ME3Tweaks.Wwiser.Model;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UnrealBank = LegendaryExplorerCore.Unreal.BinaryConverters.WwiseBank;

namespace LegendaryExplorer.Tests.Audio;

[TestClass]
public class HircHexMergeTests
{
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ConversationBankRename_UpdatesReferencedNameAndIdTogether(bool experimental)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("RenameAudioMerge.pcc", MEGame.LE3);
        const string oldName = "Wwise_Old";
        const string newName = "Wwise_MuchLongerNewName";
        const string externalName = "Wwise_External";
        var export = WwisePackageSync.CreateNewBankExport(package, oldName);
        var bank = export.GetBinaryData<UnrealBank>();
        uint oldId = bank.Bank.BKHD.SoundBankId;
        bank.Bank.STID = new StringMappingChunk
        {
            StringType = AKBKStringType.Bank,
            StringCount = 2,
            BankIdToFilename = [new BankHashHeader(oldId, oldName), new BankHashHeader(123, externalName)]
        };
        export.WriteBinary(bank);

        if (experimental)
            PackageEditorExperimentsO.UpdateAudioIDs_EXPERIMENTAL(export, newName, new Dictionary<uint, uint>(), new Random(1));
        else
            PackageEditorExperimentsO.UpdateAudioIDs_LEGACY(export, newName, new Dictionary<uint, uint>(), new Dictionary<uint, uint>());

        var reloaded = export.GetBinaryData<UnrealBank>().Bank;
        uint newId = WwiseHelper.GetId(newName);
        Assert.AreEqual(newId, unchecked((uint)export.GetProperty<IntProperty>("Id").Value));
        Assert.AreEqual(newId, reloaded.BKHD.SoundBankId);
        Assert.AreEqual(newId, reloaded.STID.BankIdToFilename[0].BankId);
        Assert.AreEqual(newName, reloaded.STID.BankIdToFilename[0].FileName);
        Assert.AreEqual((byte)newName.Length, reloaded.STID.BankIdToFilename[0].StringLength);
        Assert.AreEqual(123u, reloaded.STID.BankIdToFilename[1].BankId);
        Assert.AreEqual(externalName, reloaded.STID.BankIdToFilename[1].FileName);
    }

    [TestMethod]
    [DataRow(MEGame.LE2)]
    [DataRow(MEGame.LE3)]
    public void HexChanges_SurviveHierarchyCommitAndBankReload(MEGame game)
    {
        using var package = MEPackageHandler.CreateMemoryEmptyPackage("HexEditingMerge.pcc", game);
        var export = WwisePackageSync.CreateNewBankExport(package, "HexEditingMerge");
        var bank = export.GetBinaryData<UnrealBank>();
        const uint originalId = 0x10203040;
        const uint editedId = 0x90807060;
        bank.Bank.HIRC.Items.Add(WwiseBankFactory.CreateActorMixer(originalId));
        export.WriteBinary(bank);
        var item = HIRCDisplayObject.CreateFromBank(bank.Bank).Single();
        byte[] original = item.Data.ToArray();
        item.CommitHex(original.ToArray());
        Assert.IsFalse(item.DataChanged, "Leaving the hex unchanged must not create a pending edit.");
        int offset = original.AsSpan().IndexOf(BitConverter.GetBytes(originalId));
        Assert.IsGreaterThanOrEqualTo(0, offset);
        Assert.AreEqual(-1, original.AsSpan(offset + 1).IndexOf(BitConverter.GetBytes(originalId)));
        byte[] edited = original.ToArray();
        BitConverter.GetBytes(editedId).CopyTo(edited, offset);
        item.CommitHex(edited);
        Assert.IsTrue(item.DataChanged);
        Assert.AreEqual(editedId, item.Item.Item.Id);
        CollectionAssert.AreEqual(edited, item.Data);
        Assert.AreEqual(originalId, export.GetBinaryData<UnrealBank>().Bank.HIRC.Items.Single().Item.Id,
            "Save Hex Changes remains pending until the hierarchy is committed to the package.");
        WwiseAudio.ReplaceHierarchy(export, [item.Item]);
        var reloaded = export.GetBinaryData<UnrealBank>();
        Assert.AreEqual(editedId, reloaded.Bank.HIRC.Items.Single().Item.Id);
        CollectionAssert.AreEqual(edited, HIRCDisplayObject.CreateFromBank(reloaded.Bank).Single().Data);
    }
}
