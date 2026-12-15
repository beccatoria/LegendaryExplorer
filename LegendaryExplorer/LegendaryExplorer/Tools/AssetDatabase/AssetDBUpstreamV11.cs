using System.Collections.Generic;
using System.Linq;
using LegendaryExplorer.Tools.AssetDatabase.Filters;
using LegendaryExplorerCore.Packages;

namespace LegendaryExplorer.Tools.AssetDatabase;

/// <summary>
/// Upstream Beta v11 wire layout. Do not add fork fields here: BinaryPack is positional.
/// Retained for old archives. Current archives use the upstream v13 projection instead.
/// </summary>
public sealed class AssetDBUpstreamV11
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
    public List<TextureRecord> Textures { get; set; } = [];
    public List<GUIElement> GUIElements { get; set; } = [];
    public List<Conversation> Conversations { get; set; } = [];
    public List<UpstreamConvoLineV10> Lines { get; set; } = [];
    public PlotUsageDB PlotUsages { get; set; } = new();

    public static AssetDBUpstreamV11 FromAssetDB(AssetDB database) => new()
    {
        Game = database.Game,
        GenerationDate = database.GenerationDate,
        DatabaseVersion = "11",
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
        Textures = database.Textures.ToList(),
        GUIElements = database.GUIElements.ToList(),
        Conversations = database.Conversations.ToList(),
        Lines = database.Lines.Select(line => new UpstreamConvoLineV10
        {
            StrRef = line.StrRef, Speaker = line.Speaker, Line = line.Line, Convo = line.Convo
        }).ToList(),
        PlotUsages = database.PlotUsages
    };
    public AssetDB ToAssetDB() => new()
    {
        Game = Game,
        GenerationDate = GenerationDate,
        DatabaseVersion = DatabaseVersion,
        Localization = Localization,
        FileList = FileList,
        ContentDir = ContentDir,
        ClassRecords = ClassRecords,
        Materials = Materials.Select(material => material.ToCurrent()).ToList(),
        MaterialBoolSpecs = MaterialBoolSpecs,
        Animations = Animations,
        Meshes = Meshes,
        Particles = Particles,
        GUIElements = GUIElements,
        Conversations = Conversations,
        PlotUsages = PlotUsages,
        Textures = Textures,
        Lines = Lines.Select(line => new ConvoLine { StrRef = line.StrRef, Speaker = line.Speaker, Line = line.Line, Convo = line.Convo }).ToList()
    };
}
