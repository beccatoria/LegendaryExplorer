using System.Collections.Generic;
using System.Linq;
using LegendaryExplorer.Tools.AssetDatabase.Filters;
using LegendaryExplorerCore.Packages;

namespace LegendaryExplorer.Tools.AssetDatabase;

/// <summary>
/// Frozen upstream Beta v10 wire layout. Do not add fork fields here: BinaryPack is positional.
/// Retained to verify old payloads. New archives write fork v14.0 and upstream v13 instead.
/// </summary>
public sealed class AssetDBUpstreamV10
{
    public MEGame Game { get; set; }
    public string GenerationDate { get; set; }
    public string DatabaseVersion { get; set; }
    public MELocalization Localization { get; set; }
    public List<FileNameDirKeyPair> FileList { get; set; } = [];
    public List<string> ContentDir { get; set; } = [];
    public List<ClassRecord> ClassRecords { get; set; } = [];
    public List<LegacyMaterialRecordV11> Materials { get; set; } = [];
    public List<MaterialBoolSpec> MaterialBoolSpecs { get; set; } = [];
    public List<AnimationRecord> Animations { get; set; } = [];
    public List<MeshRecord> Meshes { get; set; } = [];
    public List<ParticleSysRecord> Particles { get; set; } = [];
    public List<LegacyTextureRecordV10> Textures { get; set; } = [];
    public List<GUIElement> GUIElements { get; set; } = [];
    public List<Conversation> Conversations { get; set; } = [];
    public List<UpstreamConvoLineV10> Lines { get; set; } = [];
    public PlotUsageDB PlotUsages { get; set; } = new();

    public static AssetDBUpstreamV10 FromAssetDB(AssetDB database) => new()
    {
        Game = database.Game,
        GenerationDate = database.GenerationDate,
        DatabaseVersion = "10.0",
        Localization = database.Localization,
        FileList = database.FileList.ToList(),
        ContentDir = database.ContentDir.ToList(),
        ClassRecords = database.ClassRecords.ToList(),
        Materials = database.Materials.Select(LegacyMaterialRecordV11.FromCurrent).ToList(),
        MaterialBoolSpecs = database.MaterialBoolSpecs.ToList(),
        Animations = database.Animations.ToList(),
        // Fork volume records are editing aids, not mesh assets upstream can use.
        Meshes = database.Meshes.Where(mesh => !mesh.IsVolume).ToList(),
        Particles = database.Particles.ToList(),
        Textures = database.Textures.Select(LegacyTextureRecordV10.FromCurrent).ToList(),
        GUIElements = database.GUIElements.ToList(),
        Conversations = database.Conversations.ToList(),
        Lines = database.Lines.Select(line => new UpstreamConvoLineV10
        {
            StrRef = line.StrRef, Speaker = line.Speaker, Line = line.Line, Convo = line.Convo
        }).ToList(),
        PlotUsages = database.PlotUsages
    };
}

/// <summary>Upstream lines have no fork-specific occurrence list.</summary>
public sealed class UpstreamConvoLineV10
{
    public int StrRef { get; set; }
    public string Speaker { get; set; }
    public string Line { get; set; }
    public string Convo { get; set; }
}
