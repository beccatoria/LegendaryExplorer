using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using BinaryPack;

namespace LegendaryExplorer.Tools.AssetDatabase;

/// <summary>One file with the complete fork database and an upstream nightly compatibility copy.</summary>
public static class AssetDBArchive
{
    public static async Task WriteAsync(Stream destination, AssetDB database)
    {
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        using (var forkStream = archive.CreateEntry($"MasterDB.{database.Game}_{AssetDatabaseWindow.dbCurrentBuild}.bin").Open())
            await Task.Run(() => BinaryConverter.Serialize(database, forkStream));
        using (var upstreamStream = archive.CreateEntry($"MasterDB.{database.Game}_10.0.bin").Open())
            await Task.Run(() => BinaryConverter.Serialize(AssetDBUpstreamV10.FromAssetDB(database), upstreamStream));
    }
}
