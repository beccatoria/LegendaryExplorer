using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using BinaryPack.Attributes;
using LegendaryExplorer.Tools.AssetDatabase.Filters;
using LegendaryExplorerCore.Packages;
using LegendaryExplorerCore.PlotDatabase;
using LegendaryExplorerCore.PlotDatabase.PlotElements;

namespace LegendaryExplorer.Tools.AssetDatabase
{
    /*
     * READ THIS BEFORE MODIFYING DATABASE CLASSES!
     * BinaryPack does not work with ValueTuples, and it requires classes to have a parameterless constructor!
     * That is why all the records have seemingly useless contructors.
     */

    /// <summary>
    /// Database of all found records generated from AssetDatabase
    /// </summary>
    public class AssetDB
    {
        public MEGame Game { get; set; }
        public string GenerationDate { get; set; }
        public string DatabaseVersion { get; set; }
        public MELocalization Localization { get; set; }

        public List<FileNameDirKeyPair> FileList { get; set; } = new();
        public List<string> ContentDir { get; set; } = new();

        public List<ClassRecord> ClassRecords { get; set; } = new();

        public List<MaterialRecord> Materials { get; set; } = new();

        public List<MaterialBoolSpec> MaterialBoolSpecs { get; set; } = new();

        public List<AnimationRecord> Animations { get; set; } = new();

        public List<MeshRecord> Meshes { get; set; } = new();

        public List<FaceFXAssetRecord> FaceFXAssets { get; set; } = new();

        public List<ParticleSysRecord> Particles { get; set; } = new();

        public List<TextureRecord> Textures { get; set; } = new();

        public List<GUIElement> GUIElements { get; set; } = new();

        public List<Conversation> Conversations { get; set; } = new();

        public List<ConvoLine> Lines { get; set; } = new();

        public PlotUsageDB PlotUsages { get; set; } = new();

        public List<RemoteEventRecord> RemoteEvents { get; set; } = new();

        public AssetDB(MEGame meGame, string GenerationDate, string databaseVersion, IEnumerable<FileNameDirKeyPair> FileList, IEnumerable<string> ContentDir)
        {
            this.Game = meGame;
            this.GenerationDate = GenerationDate;
            this.DatabaseVersion = databaseVersion;
            this.FileList.AddRange(FileList);
            this.ContentDir.AddRange(ContentDir);
        }

        public AssetDB()
        { }

        public void Clear()
        {
            GenerationDate = null;
            FileList.Clear();
            ContentDir.Clear();
            ClearRecords();
        }

        public void ClearRecords()
        {
            ClassRecords.Clear();
            Animations.Clear();
            Materials.Clear();
            MaterialBoolSpecs.Clear();
            Meshes.Clear();
            FaceFXAssets.Clear();
            Particles.Clear();
            Textures.Clear();
            GUIElements.Clear();
            Conversations.Clear();
            Lines.Clear();
            PlotUsages.ClearRecords();
            RemoteEvents?.Clear();
        }

        public void AddRecords(AssetDB from)
        {
            ClassRecords.AddRange(from.ClassRecords);
            Animations.AddRange(from.Animations);
            Materials.AddRange(from.Materials);
            MaterialBoolSpecs.AddRange(from.MaterialBoolSpecs);
            Meshes.AddRange(from.Meshes);
            FaceFXAssets.AddRange(from.FaceFXAssets);
            Particles.AddRange(from.Particles);
            Textures.AddRange(from.Textures);
            GUIElements.AddRange(from.GUIElements);
            Conversations.AddRange(from.Conversations);
            Lines.AddRange(from.Lines);
            PlotUsages.AddRecords(from.PlotUsages);
            if (from.RemoteEvents != null)
            {
                RemoteEvents.AddRange(from.RemoteEvents);
            }
        }
    }

    public class AssetDBLegacyV9
    {
        public MEGame Game { get; set; }
        public string GenerationDate { get; set; }
        public string DatabaseVersion { get; set; }
        public MELocalization Localization { get; set; }

        public List<FileNameDirKeyPair> FileList { get; set; } = new();
        public List<string> ContentDir { get; set; } = new();

        public List<ClassRecord> ClassRecords { get; set; } = new();
        public List<LegacyMaterialRecordV9> Materials { get; set; } = new();
        public List<MaterialBoolSpec> MaterialBoolSpecs { get; set; } = new();
        public List<AnimationRecord> Animations { get; set; } = new();
        public List<LegacyMeshRecordV9> Meshes { get; set; } = new();
        public List<LegacyParticleSysRecordV9> Particles { get; set; } = new();
        public List<LegacyTextureRecordV10> Textures { get; set; } = new();
        public List<GUIElement> GUIElements { get; set; } = new();
        public List<LegacyConversationV9> Conversations { get; set; } = new();
        public List<LegacyConvoLineV9> Lines { get; set; } = new();
        public PlotUsageDB PlotUsages { get; set; } = new();

        public AssetDB ToAssetDB()
        {
            var db = new AssetDB
            {
                Game = Game,
                GenerationDate = GenerationDate,
                DatabaseVersion = DatabaseVersion,
                Localization = Localization,
                PlotUsages = PlotUsages ?? new PlotUsageDB()
            };

            db.FileList.AddRange(FileList ?? []);
            db.ContentDir.AddRange(ContentDir ?? []);
            db.ClassRecords.AddRange(ClassRecords ?? []);
            db.Materials.AddRange((Materials ?? []).Select(item => item.ToCurrent()));
            db.MaterialBoolSpecs.AddRange(MaterialBoolSpecs ?? []);
            db.Animations.AddRange(Animations ?? []);
            db.Meshes.AddRange((Meshes ?? []).Select(item => item.ToCurrent()));
            db.Particles.AddRange((Particles ?? []).Select(item => item.ToCurrent()));
            db.Textures.AddRange((Textures ?? []).Select(item => item.ToCurrent()));
            db.GUIElements.AddRange(GUIElements ?? []);
            db.Conversations.AddRange((Conversations ?? []).Select(c => c.ToConversation()));
            db.Lines.AddRange((Lines ?? []).Select(l => l.ToConvoLine()));

            return db;
        }

        public static AssetDBLegacyV9 FromAssetDB(AssetDB db)
        {
            var legacy = new AssetDBLegacyV9
            {
                Game = db.Game,
                GenerationDate = db.GenerationDate,
                DatabaseVersion = "9.0",
                Localization = db.Localization,
                PlotUsages = db.PlotUsages ?? new PlotUsageDB()
            };

            legacy.FileList.AddRange(db.FileList ?? []);
            legacy.ContentDir.AddRange(db.ContentDir ?? []);
            legacy.ClassRecords.AddRange(db.ClassRecords ?? []);
            legacy.Materials.AddRange((db.Materials ?? []).Select(LegacyMaterialRecordV9.FromCurrent));
            legacy.MaterialBoolSpecs.AddRange(db.MaterialBoolSpecs ?? []);
            legacy.Animations.AddRange(db.Animations ?? []);
            legacy.Meshes.AddRange((db.Meshes ?? []).Select(LegacyMeshRecordV9.FromCurrent));
            legacy.Particles.AddRange((db.Particles ?? []).Select(LegacyParticleSysRecordV9.FromCurrent));
            legacy.Textures.AddRange((db.Textures ?? []).Select(LegacyTextureRecordV10.FromCurrent));
            legacy.GUIElements.AddRange(db.GUIElements ?? []);
            legacy.Conversations.AddRange((db.Conversations ?? []).Select(LegacyConversationV9.FromConversation));
            legacy.Lines.AddRange((db.Lines ?? []).Select(LegacyConvoLineV9.FromConvoLine));

            return legacy;
        }

    public class LegacyMaterialRecordV9 : IAssetRecord
    {
        public string MaterialName { get; set; }

        /// <summary>
        /// Containing memory package
        /// </summary>
        public string ParentPackage { get; set; }

        public bool IsDLCOnly { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<MatUsage> Usages { get; set; } = new();

        public List<MatSetting> MatSettings { get; set; } = new();

        public string DisplayString => $"{MaterialName} ({ParentPackage})";

        public LegacyMaterialRecordV9(string MaterialName, string ParentPackage, bool IsDLCOnly, IEnumerable<MatSetting> MatSettings)
        {
            this.MaterialName = MaterialName;
            this.ParentPackage = ParentPackage;
            this.IsDLCOnly = IsDLCOnly;
            this.MatSettings.AddRange(MatSettings);
        }

        public LegacyMaterialRecordV9()
        { }

        public MaterialRecord ToCurrent() => new(MaterialName, ParentPackage, IsDLCOnly, MatSettings) { Usages = Usages.ToList() };

        public static LegacyMaterialRecordV9 FromCurrent(MaterialRecord material) => new(material.MaterialName, material.ParentPackage, material.IsDLCOnly, material.MatSettings) { Usages = material.Usages.ToList() };
    }

    public class LegacyMeshRecordV9 : IAssetRecord
    {
        public const int TriggerVolumeBoneCountSentinel = -1;
        public const int BlockingVolumeBoneCountSentinel = -2;

        public string MeshName { get; set; }

        public bool IsSkeleton { get; set; }

        public int BoneCount { get; set; }

        public bool IsModOnly { get; set; }

        [IgnoredMember]
        public bool IsTriggerVolume => !IsSkeleton && BoneCount == TriggerVolumeBoneCountSentinel;

        [IgnoredMember]
        public bool IsBlockingVolume => !IsSkeleton && BoneCount == BlockingVolumeBoneCountSentinel;

        [IgnoredMember]
        public bool IsVolume => IsTriggerVolume || IsBlockingVolume;

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<MeshUsage> Usages { get; set; } = new();

        public string DisplayString
        {
            get
            {
                if (IsSkeleton)
                {
                    return $"{MeshName} (Skeletal Mesh, Bone Count: {BoneCount})";
                }

                if (IsTriggerVolume)
                {
                    return $"{MeshName} (Trigger Volume)";
                }

                if (IsBlockingVolume)
                {
                    return $"{MeshName} (Blocking Volume)";
                }

                return MeshName;
            }
        }

        public LegacyMeshRecordV9(string MeshName, bool IsSkeleton, bool IsModOnly, int BoneCount)
        {
            this.MeshName = MeshName;
            this.IsSkeleton = IsSkeleton;
            this.BoneCount = BoneCount;
            this.IsModOnly = IsModOnly;
        }

        public LegacyMeshRecordV9()
        { }

        public MeshRecord ToCurrent() => new(MeshName, IsSkeleton, IsModOnly, BoneCount) { Usages = Usages.ToList() };

        public static LegacyMeshRecordV9 FromCurrent(MeshRecord mesh) => new(mesh.MeshName, mesh.IsSkeleton, mesh.IsModOnly, mesh.BoneCount) { Usages = mesh.Usages.ToList() };
    }

    public class LegacyParticleSysRecordV9 : IAssetRecord
    {
        public enum VFXClass
        {
            ParticleSystem,
            RvrClientEffect,
            BioVFXTemplate
        }

        public string DisplayString => $"{PSName} ({VFXType})";

        public string PSName { get; set; }

        public string ParentPackage { get; set; }

        public bool IsDLCOnly { get; set; }

        public bool IsModOnly { get; set; }

        public int EffectCount { get; set; }

        public VFXClass VFXType { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<ParticleSysUsage> Usages { get; set; } = new();

        public LegacyParticleSysRecordV9(string PSName, string ParentPackage, bool IsDLCOnly, bool IsModOnly, int EffectCount, VFXClass VFXType)
        {
            this.PSName = PSName;
            this.ParentPackage = ParentPackage;
            this.IsDLCOnly = IsDLCOnly;
            this.IsModOnly = IsModOnly;
            this.EffectCount = EffectCount;
            this.VFXType = VFXType;
        }

        public LegacyParticleSysRecordV9()
        { }

        public ParticleSysRecord ToCurrent() => new(PSName, ParentPackage, IsDLCOnly, IsModOnly, EffectCount, (ParticleSysRecord.VFXClass)VFXType) { Usages = Usages.ToList() };

        public static LegacyParticleSysRecordV9 FromCurrent(ParticleSysRecord effect) => new(effect.PSName, effect.ParentPackage, effect.IsDLCOnly, effect.IsModOnly, effect.EffectCount, (VFXClass)effect.VFXType) { Usages = effect.Usages.ToList() };
    }

    public class LegacyConversationV9
    {
        public string ConvName { get; set; }

        public bool IsAmbient { get; set; }

        public FileKeyExportPair ConvFile { get; set; }

        public LegacyConversationV9(string convName, bool isAmbient, FileKeyExportPair convFile)
        {
            ConvName = convName;
            IsAmbient = isAmbient;
            ConvFile = convFile;
        }

        public LegacyConversationV9()
        { }

        public Conversation ToConversation()
        {
            return new Conversation(ConvName, IsAmbient, ConvFile);
        }

        public static LegacyConversationV9 FromConversation(Conversation conversation)
        {
            if (conversation is null)
            {
                return new LegacyConversationV9();
            }

            return new LegacyConversationV9(conversation.ConvName, conversation.IsAmbient, conversation.ConvFile);
        }
    }

    public class LegacyConvoLineV9
    {
        public int StrRef { get; set; }

        public string Speaker { get; set; }

        public string Line { get; set; }

        public string Convo { get; set; }

        public LegacyConvoLineV9(int strRef, string speaker, string line, string convo)
        {
            StrRef = strRef;
            Speaker = speaker;
            Line = line;
            Convo = convo;
        }

        public LegacyConvoLineV9()
        { }

        public ConvoLine ToConvoLine()
        {
            return new ConvoLine(StrRef, Speaker, Convo)
            {
                Line = Line
            };
        }

        public static LegacyConvoLineV9 FromConvoLine(ConvoLine line)
        {
            if (line is null)
            {
                return new LegacyConvoLineV9();
            }

            return new LegacyConvoLineV9(line.StrRef, line.Speaker, line.Line, line.Convo);
        }
    }
    }

    public interface IAssetRecord
    {
        public IEnumerable<IAssetUsage> AssetUsages { get; }
    }

    public interface IAssetUsage
    {
        public int FileKey { get; init; }
        public int UIndex { get; init; }
    }

    public sealed record FileNameDirKeyPair(string FileName, int DirectoryKey) { public FileNameDirKeyPair() : this(default, default) { } }

    public class PlotUsageDB
    {
        public List<PlotRecord> Bools { get; set; } = new();
        public List<PlotRecord> Ints { get; set; } = new();
        public List<PlotRecord> Floats { get; set; } = new();
        public List<PlotRecord> Conditionals { get; set; } = new();
        public List<PlotRecord> Transitions { get; set; } = new();
        public PlotUsageDB()
        {
        }

        public void ClearRecords()
        {
            Bools.Clear();
            Ints.Clear();
            Floats.Clear();
            Conditionals.Clear();
            Transitions.Clear();
        }

        public void AddRecords(PlotUsageDB fromDb)
        {
            Bools.AddRange(fromDb.Bools);
            Ints.AddRange(fromDb.Ints);
            Floats.AddRange(fromDb.Floats);
            Conditionals.AddRange(fromDb.Conditionals);
            Transitions.AddRange(fromDb.Transitions);
        }

        public bool Any()
        {
            return Bools.Any() || Ints.Any() || Floats.Any() || Conditionals.Any() || Transitions.Any();
        }

        public void LoadPlotPaths(MEGame game)
        {
            foreach (var plot in Bools.Concat(Ints).Concat(Floats).Concat(Conditionals).Concat(Transitions))
            {
                plot.LoadPath(game);
            }
        }
    }

    public class ClassRecord : IAssetRecord
    {
        public string Class { get; set; }

        public int DefinitionFile { get; set; }

        public int DefinitionUIndex { get; set; }

        public string SuperClass { get; set; }

        public bool IsModOnly { get; set; }

        public PropertyRecord[] PropertyRecords { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages.Cast<IAssetUsage>(); // Boxes ClassUsages to IAssetRecord
        public ClassUsage[] Usages { get; set; }

        public ClassRecord(string @class, int definitionFile, int definitionUIndex, string superClass, PropertyRecord[] propertyRecords, ClassUsage[] usages)
        {
            this.Class = @class;
            this.DefinitionFile = definitionFile;
            this.DefinitionUIndex = definitionUIndex;
            this.SuperClass = superClass;
            this.PropertyRecords = propertyRecords;
            this.Usages = usages;
        }

        public ClassRecord()
        {
            DefinitionFile = -1;
            PropertyRecords = Array.Empty<PropertyRecord>();
            Usages = Array.Empty<ClassUsage>();
        }
    }
    public readonly record struct PropertyRecord(string Property, string Type) { public PropertyRecord() : this(default, default) { } }

    public struct ClassUsage : IAssetUsage
    {
        public int FileKey { get; init; }

        //There are millions of ClassUsage instances in a typical db, so bitpacking here can result in major memory savings (>100mb on a lightly modded LE3).
        //UIndex is stored as a 30 bit integer which is still way more bits than are neccesary for any possible file.
        [IgnoredMember]
        private uint _data;
        private const uint ISDEFAULT_MASK = (uint)1 << 31;
        private const uint ISMOD_MASK = (uint)1 << 30;
        private const uint UINDEX_MASK = ~(ISDEFAULT_MASK | ISMOD_MASK);
        public int UIndex
        {
            get => (int)(_data << 2) >> 2;
            init => _data |= (uint)value & UINDEX_MASK;
        }

        public bool IsDefault
        {
            get => (_data & ISDEFAULT_MASK) != 0;
            set
            {
                if (value)
                {
                    _data |= ISDEFAULT_MASK;
                }
                else
                {
                    _data &= ~ISDEFAULT_MASK;
                }
            }
        }

        public bool IsMod
        {
            get => (_data & ISMOD_MASK) != 0;
            set
            {
                if (value)
                {
                    _data |= ISMOD_MASK;
                }
                else
                {
                    _data &= ~ISMOD_MASK;
                }
            }
        }

        public ClassUsage(int fileKey, int uIndex, bool isDefault, bool isMod)
        {
            FileKey = fileKey;
            _data = default;
            UIndex = uIndex;
            IsDefault = isDefault;
            IsMod = isMod;
        }

        public ClassUsage()
        {
            FileKey = default;
            _data = default;
        }
    }

    public class MaterialRecord : IAssetRecord
    {
        public string MaterialName { get; set; }

        public string InstancedFullPath { get; set; }

        /// <summary>The material's class: Material, DecalMaterial, or a MaterialInstance class</summary>
        public string ClassName { get; set; }

        /// <summary>A material instance's Parent, by instanced full path, or null</summary>
        public string ParentPath { get; set; }

        /// <summary>
        /// Whether it's inside an LE3 RvrEffectsMaterialUser (a CombinedEffect material, an instance of one, or the multiplexor): drawn only as what the
        /// user is swapped to, so the Level Editor's asset pickers don't offer it as a material of its own
        /// </summary>
        public bool IsEffectsVariant { get; set; }

        /// <summary>
        /// Containing memory package
        /// </summary>
        public string ParentPackage { get; set; }

        public bool IsDLCOnly { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<MatUsage> Usages { get; set; } = new();

        public List<MatSetting> MatSettings { get; set; } = new();

        public string DisplayString => $"{MaterialName} ({ParentPackage})";

        public MaterialRecord(string MaterialName, string ParentPackage, bool IsDLCOnly, IEnumerable<MatSetting> MatSettings)
        {
            this.MaterialName = MaterialName;
            this.ParentPackage = ParentPackage;
            this.IsDLCOnly = IsDLCOnly;
            this.MatSettings.AddRange(MatSettings);
        }

        public MaterialRecord()
        { }
    }

    public sealed record MatUsage(int FileKey, int UIndex, bool IsInDLC) : IAssetUsage
    {
        public MatUsage() : this(default, default, default) { }
    }

    public sealed record MatSetting(string Name, string Parm1, string Parm2)
    {
        public MatSetting() : this(default, default, default) { }
    }

    public class AnimationRecord : IAssetRecord
    {
        public string AnimSequence { get; set; }

        public string SeqName { get; set; }

        public string AnimData { get; set; }

        public float Length { get; set; }

        public int Frames { get; set; }

        public string Compression { get; set; }

        public string KeyFormat { get; set; }

        public bool IsAmbPerf { get; set; }

        public bool IsModOnly { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;

        public List<AnimUsage> Usages { get; set; } = new();

        public AnimationRecord(string AnimSequence, string SeqName, string AnimData, float Length, int Frames, string Compression, string KeyFormat, bool IsAmbPerf, bool IsModOnly)
        {
            this.AnimSequence = AnimSequence;
            this.SeqName = SeqName;
            this.AnimData = AnimData;
            this.Length = Length;
            this.Frames = Frames;
            this.Compression = Compression;
            this.KeyFormat = KeyFormat;
            this.IsAmbPerf = IsAmbPerf;
            this.IsModOnly = IsModOnly;
        }

        public AnimationRecord()
        { }
    }

    public sealed record AnimUsage(int FileKey, int UIndex, bool IsInMod) : IAssetUsage
    {
        public AnimUsage() : this(default, default, default) { }
    }

    public class MeshRecord : IAssetRecord
    {
        public const int TriggerVolumeBoneCountSentinel = -1;
        public const int BlockingVolumeBoneCountSentinel = -2;

        public string MeshName { get; set; }

        public string InstancedFullPath { get; set; }

        public bool IsSkeleton { get; set; }

        public int BoneCount { get; set; }

        public bool IsModOnly { get; set; }

        [IgnoredMember]
        public bool IsTriggerVolume => !IsSkeleton && BoneCount == TriggerVolumeBoneCountSentinel;

        [IgnoredMember]
        public bool IsBlockingVolume => !IsSkeleton && BoneCount == BlockingVolumeBoneCountSentinel;

        [IgnoredMember]
        public bool IsVolume => IsTriggerVolume || IsBlockingVolume;

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<MeshUsage> Usages { get; set; } = new();

        public string DisplayString
        {
            get
            {
                if (IsSkeleton)
                {
                    return $"{MeshName} (Skeletal Mesh, Bone Count: {BoneCount})";
                }

                if (IsTriggerVolume)
                {
                    return $"{MeshName} (Trigger Volume)";
                }

                if (IsBlockingVolume)
                {
                    return $"{MeshName} (Blocking Volume)";
                }

                return MeshName;
            }
        }

        public MeshRecord(string MeshName, bool IsSkeleton, bool IsModOnly, int BoneCount)
        {
            this.MeshName = MeshName;
            this.IsSkeleton = IsSkeleton;
            this.BoneCount = BoneCount;
            this.IsModOnly = IsModOnly;
        }

        public MeshRecord()
        { }
    }

    public sealed record MeshUsage(int FileKey, int UIndex, bool IsInMod) : IAssetUsage
    {
        public MeshUsage() : this(default, default, default) { }
    }

    /// <summary>A FaceFXAsset, a face's FaceFX actor, which the FaceFX editor's animation preview picks</summary>
    public class FaceFXAssetRecord : IAssetRecord
    {
        public string InstancedFullPath { get; set; }

        public bool IsModOnly { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<FaceFXAssetUsage> Usages { get; set; } = new();

        public FaceFXAssetRecord(string instancedFullPath)
        {
            InstancedFullPath = instancedFullPath;
        }

        public FaceFXAssetRecord()
        { }
    }

    public sealed record FaceFXAssetUsage(int FileKey, int UIndex, bool IsInMod) : IAssetUsage
    {
        public FaceFXAssetUsage() : this(default, default, default) { }
    }

    public class ParticleSysRecord : IAssetRecord
    {
        public enum VFXClass
        {
            ParticleSystem,
            RvrClientEffect,
            BioVFXTemplate
        }

        public string DisplayString => $"{PSName} ({VFXType})";

        public string PSName { get; set; }

        public string InstancedFullPath { get; set; }

        public string ParentPackage { get; set; }

        public bool IsDLCOnly { get; set; }

        public bool IsModOnly { get; set; }

        public int EffectCount { get; set; }

        public VFXClass VFXType { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;
        public List<ParticleSysUsage> Usages { get; set; } = new();

        public ParticleSysRecord(string PSName, string ParentPackage, bool IsDLCOnly, bool IsModOnly, int EffectCount, VFXClass VFXType)
        {
            this.PSName = PSName;
            this.ParentPackage = ParentPackage;
            this.IsDLCOnly = IsDLCOnly;
            this.IsModOnly = IsModOnly;
            this.EffectCount = EffectCount;
            this.VFXType = VFXType;
        }

        public ParticleSysRecord()
        { }
    }

    public sealed record ParticleSysUsage(int FileKey, int UIndex, bool IsInDLC, bool IsInMod) : IAssetUsage
    {
        public ParticleSysUsage() : this(default, default, default, default) { }
    }

    public class TextureRecord : IAssetRecord
    {
        public string InstancedFullPath { get; set; }
        public string ClassName { get; set; }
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

        public List<TextureUsage> Usages { get; set; } = new();

        public TextureRecord(string TextureName, string ParentPackage, bool IsDLCOnly, bool IsModOnly, string CFormat, string TexGrp, int SizeX, int SizeY, string CRC)
        {
            this.TextureName = TextureName;
            this.ParentPackage = ParentPackage;
            this.IsDLCOnly = IsDLCOnly;
            this.IsModOnly = IsModOnly;
            this.CFormat = CFormat;
            this.TexGrp = TexGrp;
            this.SizeX = SizeX;
            this.SizeY = SizeY;
            this.CRC = CRC;
        }

        public TextureRecord()
        { }
    }

    public sealed record TextureUsage(int FileKey, int UIndex, bool IsInDLC, bool IsInMod) : IAssetUsage
    {
        public TextureUsage() : this(default, default, default, default) { }
    }

    public class GUIElement : IAssetRecord
    {
        public string GUIName { get; set; }

        public int DataSize { get; set; }

        public bool IsModOnly { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;

        public List<GUIUsage> Usages { get; set; } = new(); //File reference then export

        public GUIElement(string GUIName, int DataSize, bool IsModOnly)
        {
            this.GUIName = GUIName;
            this.DataSize = DataSize;
            this.IsModOnly = IsModOnly;
        }

        public GUIElement()
        { }
    }

    public sealed record GUIUsage(int FileKey, int UIndex, bool IsInMod) : IAssetUsage
    {
        public GUIUsage() : this(default, default, default) { }
    }

    public class Conversation
    {
        public string ConvName { get; set; }

        public bool IsAmbient { get; set; }

        public FileKeyExportPair ConvFile { get; set; } //file, export

        public Conversation(string ConvName, bool IsAmbient, FileKeyExportPair ConvFile)
        {
            this.ConvName = ConvName;
            this.IsAmbient = IsAmbient;
            this.ConvFile = ConvFile;
        }

        public Conversation()
        { }
    }

    public sealed record FileKeyExportPair(int FileKey, int UIndex) : IAssetUsage
    {
        public FileKeyExportPair() : this(default, default) { }
    }

    public class ConvoLineOccurrence
    {
        public string Convo { get; set; }

        public FileKeyExportPair ConvFile { get; set; }

        public bool IsAmbient { get; set; }

        public ConvoLineOccurrence(string convo, FileKeyExportPair convFile, bool isAmbient)
        {
            Convo = convo;
            ConvFile = convFile;
            IsAmbient = isAmbient;
        }

        public ConvoLineOccurrence()
        { }
    }

    public class ConvoLine
    {
        public int StrRef { get; set; }

        public string Speaker { get; set; }

        public string Line { get; set; }

        public string Convo { get; set; }

        public List<ConvoLineOccurrence> Occurrences { get; set; } = new();

        public ConvoLine(int StrRef, string Speaker, string Convo)
        {
            this.StrRef = StrRef;
            this.Speaker = Speaker;
            this.Convo = Convo;
        }

        public ConvoLine()
        { }
    }

    public enum RemoteEventUsageType
    {
        SeqAct,
        SeqEvt
    }

    public class RemoteEventRecord : IAssetRecord
    {
        public string EventName { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;

        public List<RemoteEventUsage> Usages { get; set; } = new();

        public RemoteEventRecord(string eventName)
        {
            EventName = eventName;
        }

        public RemoteEventRecord()
        { }
    }

    public sealed record RemoteEventUsage(int FileKey, int UIndex, bool IsInMod, RemoteEventUsageType UsageType) : IAssetUsage
    {
        [IgnoredMember]
        public string UsageTypeDisplayString => UsageType == RemoteEventUsageType.SeqAct ? "Sender (SeqAct_ActivateRemoteEvent)" : "Receiver (SeqEvent_RemoteEvent)";

        public RemoteEventUsage() : this(default, default, default, default) { }
    }

    public enum PlotRecordType
    {
        Bool,
        Int,
        Float,
        Conditional,
        Transition
    }

    public enum PlotUsageContext
    {
        Package,
        Sequence,
        Dialogue,
        Conditional,
        CndFile,
        Transition,
        Quest,
        Codex,
        BoolTaskEval,
        IntTaskEval,
        FloatTaskEval,
        Bio2DA
    }
    public static class PlotRecordEnumExtensions
    {
        public static string ToTool(this PlotUsageContext puc) => puc switch
        {
            PlotUsageContext.Sequence => "SeqEd",
            PlotUsageContext.Dialogue => "DlgEd",
            PlotUsageContext.Package => "PackageEd",
            PlotUsageContext.Conditional => "PackageEd",
            PlotUsageContext.CndFile => "CndEd",
            PlotUsageContext.Bio2DA => "PackageEd",
            _ => "PlotEd"
        };

        public static string ToDisplayString(this PlotUsageContext puc) => puc switch
        {
            PlotUsageContext.Dialogue => "Dialogue - StrRef",
            PlotUsageContext.BoolTaskEval => "Bool Task Eval",
            PlotUsageContext.IntTaskEval => "Int Task Eval",
            PlotUsageContext.FloatTaskEval => "Float Task Eval",
            PlotUsageContext.CndFile => "Conditional",
            _ => puc.ToString()
        };

        public static PlotElementType ToPlotElementType(this PlotRecordType prt) => prt switch
        {
            PlotRecordType.Bool => PlotElementType.State,
            PlotRecordType.Int => PlotElementType.Integer,
            PlotRecordType.Float => PlotElementType.Float,
            PlotRecordType.Conditional => PlotElementType.Conditional,
            PlotRecordType.Transition => PlotElementType.Transition,
            _ => PlotElementType.None
        };
    }

    public class PlotRecord : IAssetRecord
    {
        public PlotRecordType ElementType { get; set; }

        public int ElementID { get; set; }

        [IgnoredMember] public IEnumerable<IAssetUsage> AssetUsages => Usages;

        public List<PlotUsage> Usages { get; set; } = new();

        public PlotUsage BaseUsage { get; set; }

        [IgnoredMember]
        public string Path { get; set; }

        [IgnoredMember]
        public string DisplayText => $"{ElementType} {ElementID}{(string.IsNullOrEmpty(Path) ? "" : $" - {Path}")}";

        public PlotRecord(PlotRecordType type, int id)
        {
            this.ElementType = type;
            this.ElementID = id;
        }

        public PlotRecord()
        { }

        public void LoadPath(MEGame game) =>
            Path = PlotDatabases.FindPlotPathFromID(ElementID, ElementType.ToPlotElementType(), game);
    }

    public class PlotUsage : IAssetUsage
    {
        public int? ContainerID { get; set; }
        public int FileKey { get; init; }
        public int UIndex { get; init; }
        public bool IsMod { get; set; }
        public PlotUsageContext Context { get; set; }
        [IgnoredMember] 
        public string ContextDisplayString => Context.ToDisplayString();

        public PlotUsage(int filekey, int uindex, bool ismod, PlotUsageContext context = PlotUsageContext.Package, int? containerID = null)
        {
            FileKey = filekey;
            UIndex = uindex;
            IsMod = ismod;
            Context = context;
            ContainerID = containerID;
        }
        public PlotUsage()
        {
        }
    }
}
