using System.Collections.Generic;
using System.Linq;
using BinaryPack.Attributes;
using LegendaryExplorer.Tools.AssetDatabase.Filters;
using LegendaryExplorerCore.Packages;

namespace LegendaryExplorer.Tools.AssetDatabase;

/// <summary>Frozen fork v12.0 layout, before FaceFX assets and effect-material metadata.</summary>
public sealed class AssetDBLegacyV12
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

        public List<TextureRecord> Textures { get; set; } = new();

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
        Textures = Textures,
        GUIElements = GUIElements,
        Conversations = Conversations,
        Lines = Lines,
        PlotUsages = PlotUsages,
        RemoteEvents = RemoteEvents
    };
}

/// <summary>Frozen material layout used by databases before upstream v12. Do not add current fields.</summary>
    public class LegacyMaterialRecordV11 : IAssetRecord
    {
        public string MaterialName { get; set; }

        public string InstancedFullPath { get; set; }

        /// <summary>The material's class: Material, DecalMaterial, or a MaterialInstance class</summary>
        public string ClassName { get; set; }

        /// <summary>A material instance's Parent, by instanced full path, or null</summary>
        public string ParentPath { get; set; }

        /// <summary>
        /// Containing memory package
        /// </summary>
        public string ParentPackage { get; set; }

        public bool IsDLCOnly { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<MatUsage> Usages { get; set; } = new();

        public List<MatSetting> MatSettings { get; set; } = new();

        public string DisplayString => $"{MaterialName} ({ParentPackage})";

        public LegacyMaterialRecordV11(string MaterialName, string ParentPackage, bool IsDLCOnly, IEnumerable<MatSetting> MatSettings)
        {
            this.MaterialName = MaterialName;
            this.ParentPackage = ParentPackage;
            this.IsDLCOnly = IsDLCOnly;
            this.MatSettings.AddRange(MatSettings);
        }

        public LegacyMaterialRecordV11()
        { }
    public MaterialRecord ToCurrent() => new()
    {
        MaterialName = MaterialName,
        InstancedFullPath = InstancedFullPath,
        ClassName = ClassName,
        ParentPath = ParentPath,
        ParentPackage = ParentPackage,
        IsDLCOnly = IsDLCOnly,
        Usages = Usages,
        MatSettings = MatSettings
    };

    public static LegacyMaterialRecordV11 FromCurrent(MaterialRecord material) => new()
    {
        MaterialName = material.MaterialName,
        InstancedFullPath = material.InstancedFullPath,
        ClassName = material.ClassName,
        ParentPath = material.ParentPath,
        ParentPackage = material.ParentPackage,
        IsDLCOnly = material.IsDLCOnly,
        Usages = material.Usages,
        MatSettings = material.MatSettings
    };
    }
