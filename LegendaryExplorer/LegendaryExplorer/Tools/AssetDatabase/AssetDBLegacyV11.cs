using System.Collections.Generic;
using System.Linq;
using BinaryPack.Attributes;
using LegendaryExplorer.Tools.AssetDatabase.Filters;
using LegendaryExplorerCore.Packages;

namespace LegendaryExplorer.Tools.AssetDatabase;

/// <summary>Frozen fork v11.0 schema, before texture-picker metadata was added.</summary>
public sealed class AssetDBLegacyV11
{
        public MEGame Game { get; set; }
        public string GenerationDate { get; set; }
        public string DatabaseVersion { get; set; }
        public MELocalization Localization { get; set; }

        public List<FileNameDirKeyPair> FileList { get; set; } = new();
        public List<string> ContentDir { get; set; } = new();

        public List<ClassRecord> ClassRecords { get; set; } = new();

        public List<LegacyMaterialRecordV11> Materials { get; set; } = new();

        public List<MaterialBoolSpec> MaterialBoolSpecs { get; set; } = new();

        public List<AnimationRecord> Animations { get; set; } = new();

        public List<MeshRecord> Meshes { get; set; } = new();

        public List<ParticleSysRecord> Particles { get; set; } = new();

        public List<LegacyTextureRecordV10> Textures { get; set; } = new();

        public List<GUIElement> GUIElements { get; set; } = new();

        public List<Conversation> Conversations { get; set; } = new();

        public List<ConvoLine> Lines { get; set; } = new();

        public PlotUsageDB PlotUsages { get; set; } = new();

        public List<RemoteEventRecord> RemoteEvents { get; set; } = new();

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
        Textures = Textures.Select(texture => texture.ToCurrent()).ToList(),
        Lines = Lines,
        RemoteEvents = RemoteEvents
    };
}

/// <summary>Texture payload shared by the old v9, v10 and fork v11.0 layouts. Keep it frozen.</summary>
public sealed class LegacyTextureRecordV10 : IAssetRecord
{
    public string TextureName { get; set; }
    public string ParentPackage { get; set; }
    public bool IsDLCOnly { get; set; }
    public bool IsModOnly { get; set; }
    public string CFormat { get; set; }
    public string TexGrp { get; set; }
    public int SizeX { get; set; }
    public int SizeY { get; set; }
    public string CRC { get; set; }
    [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
    public List<TextureUsage> Usages { get; set; } = [];
    public TextureRecord ToCurrent() => new()
    {
        TextureName = TextureName,
        ParentPackage = ParentPackage,
        IsDLCOnly = IsDLCOnly,
        IsModOnly = IsModOnly,
        CFormat = CFormat,
        TexGrp = TexGrp,
        SizeX = SizeX,
        SizeY = SizeY,
        CRC = CRC,
        Usages = Usages
    };
    public static LegacyTextureRecordV10 FromCurrent(TextureRecord texture) => new()
    {
        TextureName = texture.TextureName,
        ParentPackage = texture.ParentPackage,
        IsDLCOnly = texture.IsDLCOnly,
        IsModOnly = texture.IsModOnly,
        CFormat = texture.CFormat,
        TexGrp = texture.TexGrp,
        SizeX = texture.SizeX,
        SizeY = texture.SizeY,
        CRC = texture.CRC,
        Usages = texture.Usages.ToList()
    };
}
