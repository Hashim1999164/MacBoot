using MacBoot.Core;
using MacBoot.Filesystems;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Packages.Images;

namespace MacBoot.Packages;

/// <summary>
/// The disk image that makes up most of an installer. It holds a small HFS+ volume with an index, and one big zip
/// archive with macOS in it.
/// </summary>
internal sealed class UpdateImage
{
    private const string Folder = "com_apple_MobileAsset_MacSoftwareUpdate";
    private const int MaxIndexSize = 32 << 20;
    private readonly ByteSource _archive;

    public UpdateImage(ByteSource package)
    {
        // The package is also a valid disk image: its last bytes describe the image inside it. Macs open it that way.
        var disk = new UdifImage(package);
        var partition = GuidPartitionTable.Read(disk).Partitions.FirstOrDefault(candidate => candidate.Type == PartitionTypes.AppleHfsPlus)
            ?? throw new InvalidDataException("The disk image inside the package has no Mac partition.");
        var volume = new HfsPlusVolume(disk.Slice(partition.FirstSector * 512, partition.SectorCount * 512));

        // The index repeats the same archive for every Mac model. Anything else would be a layout we haven't seen.
        var assets = ReadIndex(volume).Select(asset => (Version: Text(asset, "OSVersion"), Build: Text(asset, "Build"), Path: Text(asset, "__RelativePath")))
            .Distinct().ToList();
        if (assets.Count != 1 || !assets[0].Path.EndsWith(".zip", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The installer's index doesn't point at exactly one macOS archive.");
        }

        (Version, Build, var path) = assets[0];
        var file = volume.Find(path) is { IsFolder: false } found ? found : throw new InvalidDataException("The macOS archive named in the index is missing.");
        _archive = volume.Open(file);
    }

    public string Version { get; }

    public string Build { get; }

    public AssetArchive OpenArchive() => new(_archive);

    private static IEnumerable<Dictionary<string, object>> ReadIndex(HfsPlusVolume volume)
    {
        var file = volume.Find($"{Folder}/{Folder}.xml");
        if (file is null || file.IsFolder || file.Size > MaxIndexSize)
        {
            throw new InvalidDataException("The installer's index is missing.");
        }

        using var contents = volume.Open(file);
        return PropertyList.ReadDictionary(contents.ReadBytes(0, (int)file.Size)).GetValueOrDefault("Assets") is List<object> assets
            ? assets.OfType<Dictionary<string, object>>()
            : throw new InvalidDataException("The installer's index is damaged.");
    }

    private static string Text(Dictionary<string, object> asset, string key) =>
        asset.GetValueOrDefault(key) as string ?? throw new InvalidDataException($"The installer's index has no \"{key}\".");
}
