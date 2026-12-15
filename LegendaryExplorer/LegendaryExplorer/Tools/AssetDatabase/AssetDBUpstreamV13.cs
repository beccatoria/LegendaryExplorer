using System.Collections.Generic;
using System.Linq;
using LegendaryExplorer.Tools.AssetDatabase.Filters;
using LegendaryExplorerCore.Packages;

namespace LegendaryExplorer.Tools.AssetDatabase;

/// <summary>
/// Upstream Beta v13 wire layout. Do not add fork fields here: BinaryPack is positional.
/// The v14.0 entry retains the complete fork data; this projection is for upstream's reader.
/// </summary>
public sealed class AssetDBUpstreamV13
{
    public MEGame Game { get; set; }
    public string GenerationDate { get; set; }
    public string DatabaseVersion { get; set; }
    public MELocalization Localization { get; set; }
    public List<FileNameDirKeyPair> FileList { get; set; } = [];
    public List<string> ContentDir { get; set; } = [];
    public List<ClassRecord> ClassRecords { get; set; } = [];
    public List<MaterialRecord> Materials { get; set; } = [];
    public List<MaterialBoolSpec> MaterialBoolSpecs { get; set; } = [];
    public List<AnimationRecord> Animations { get; set; } = [];
    public List<MeshRecord> Meshes { get; set; } = [];
    public List<FaceFXAssetRecord> FaceFXAssets { get; set; } = [];
    public List<ParticleSysRecord> Particles { get; set; } = [];
    public List<TextureRecord> Textures { get; set; } = [];
    public List<GUIElement> GUIElements { get; set; } = [];
    public List<Conversation> Conversations { get; set; } = [];
    public List<UpstreamConvoLineV10> Lines { get; set; } = [];
    public PlotUsageDB PlotUsages { get; set; } = new();

    public static AssetDBUpstreamV13 FromAssetDB(AssetDB database) => new()
    {
        Game = database.Game,
        GenerationDate = database.GenerationDate,
        DatabaseVersion = "13",
        Localization = database.Localization,
        FileList = database.FileList.ToList(),
        ContentDir = database.ContentDir.ToList(),
        ClassRecords = database.ClassRecords.ToList(),
        Materials = database.Materials.ToList(),
        MaterialBoolSpecs = database.MaterialBoolSpecs.ToList(),
        Animations = database.Animations.ToList(),
        // Fork volume records are editing aids, not mesh assets upstream can use.
        Meshes = database.Meshes.Where(mesh => !mesh.IsVolume).ToList(),
        FaceFXAssets = database.FaceFXAssets.ToList(),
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
        Materials = Materials,
        MaterialBoolSpecs = MaterialBoolSpecs,
        Animations = Animations,
        Meshes = Meshes,
        FaceFXAssets = FaceFXAssets,
        Particles = Particles,
        GUIElements = GUIElements,
        Conversations = Conversations,
        PlotUsages = PlotUsages,
        Textures = Textures,
        Lines = Lines.Select(line => new ConvoLine { StrRef = line.StrRef, Speaker = line.Speaker, Line = line.Line, Convo = line.Convo }).ToList()
    };
}
