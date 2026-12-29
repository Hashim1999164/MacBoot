using System.IO.Compression;
using MacBoot.Core;

namespace MacBoot.Packages;

/// <summary>
/// The zip archive inside an installer that holds macOS itself. Contents are checked while they're read. All files share
/// one position in the archive, so only one thread at a time may read from it.
/// </summary>
public sealed class AssetArchive : IDisposable
{
    private const int MaxEntries = 100_000;
    private readonly ZipArchive _zip;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);

    public AssetArchive(ByteSource source)
    {
        _zip = new ZipArchive(source.OpenStream(), ZipArchiveMode.Read);
        if (_zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException("The macOS archive has an impossible number of files.");
        }

        foreach (var entry in _zip.Entries)
        {
            _entries[entry.FullName] = entry;
        }
    }

    public IEnumerable<string> Names => _entries.Keys;

    public bool Contains(string name) => _entries.ContainsKey(name);

    public long SizeOf(string name) => Entry(name).Length;

    public Stream Open(string name)
    {
        var entry = Entry(name);
        return CheckedStream.WithCrc32(entry.Open(), entry.Length, name[(name.LastIndexOf('/') + 1)..], entry.Crc32);
    }

    public byte[] ReadAll(string name, int maxSize)
    {
        if (SizeOf(name) > maxSize)
        {
            throw new InvalidDataException($"\"{name}\" is larger than expected.");
        }

        using var stream = Open(name);
        var bytes = new byte[SizeOf(name)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public void Dispose() => _zip.Dispose();

    private ZipArchiveEntry Entry(string name) =>
        _entries.GetValueOrDefault(name) ?? throw new InvalidDataException($"The installer has no \"{name}\".");
}
