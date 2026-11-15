using LegendaryExplorerCore.Textures;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LegendaryExplorerCore.Tests;

[TestClass]
public class TFCToolsTests
{
    [TestMethod]
    [DataRow("Textures_DLC_MOD_Example_1", true)]
    [DataRow("Textures_DLC_MOD_Example2", true)]
    [DataRow("Textures2_DLC_MOD_Example", true)]
    [DataRow("Textures_DLC_MOD_Example_0", false)]
    [DataRow("Textures_DLC_MOD_Example_Extra", false)]
    public void RecognisesNumberedCachesFromBothNamingSchemes(string name, bool expected)
    {
        Assert.AreEqual(expected, TFCTools.IsTFCFamilyMember(name, "Textures_DLC_MOD_Example"));
    }
}
