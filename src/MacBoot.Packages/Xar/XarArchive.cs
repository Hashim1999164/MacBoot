using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using MacBoot.Core;

namespace MacBoot.Packages.Xar;

/// <summary>One file inside a XAR archive.</summary>
public sealed record XarMember(string Path, long Offset, long ArchivedSize, long Size, bool IsCompressed, HashAlgorithmName Algorithm, byte[] ArchivedHash);

/// <summary>
/// Reads the outer container of an Apple installer package. Layout: a short header, a zlib-compressed XML table of
/// contents, then the "heap" holding the data. The table's own checksum sits at the start of the heap.
/// </summary>
public sealed class XarArchive
{
    private const int HeaderSize = 28;
    private const int MaxCompressedToc = 4 << 20;
    private const int MaxToc = 32 << 20;
    private const int MaxFolderDepth = 32;
    private readonly ByteSource _source;
    private readonly long _heap;
    private readonly Dictionary<string, XarMember> _members = new(StringComparer.Ordinal);

    public XarArchive(ByteSource source)
    {
        _source = source;
        var header = source.ReadBytes(0, HeaderSize);
        var headerSize = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4));
        var packed = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(8));
        var unpacked = BinaryPrimitives.ReadUInt64BigEndian(header.AsSpan(16));
        if (!header.AsSpan().StartsWith(Magic) || headerSize is < HeaderSize or > 512 || BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(6)) != 1)
        {
            throw new InvalidDataException("This isn't a XAR archive.");
        }

        if (packed is 0 or > MaxCompressedToc || unpacked is 0 or > MaxToc)
        {
            throw new InvalidDataException("The package's table of contents has an impossible size.");
        }

        var compressedToc = source.ReadBytes(headerSize, (int)packed);
        _heap = headerSize + (long)packed;
        TocAlgorithm = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(24)) switch
        {
            1 => HashAlgorithmName.SHA1,
            3 => HashAlgorithmName.SHA256,
            4 => HashAlgorithmName.SHA512,
            var other => throw new InvalidDataException($"The package uses an unsupported checksum type ({other})."),
        };
        TocHash = CryptographicOperations.HashData(TocAlgorithm, compressedToc);
        var toc = ParseToc(compressedToc, (int)unpacked);

        var checksum = toc.Element("checksum") ?? throw Damaged();
        if (!ReadHeap(Number(checksum, "offset"), Number(checksum, "size"), 64).AsSpan().SequenceEqual(TocHash))
        {
            throw new InvalidDataException("The package's table of contents doesn't match its checksum.");
        }

        Signature = ReadSignature(toc);
        Created = DateTimeOffset.TryParseExact(toc.Element("creation-time")?.Value.TrimEnd('Z'), "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var created) ? created : null;
        AddMembers(toc, string.Empty, 0);
        MissingBytes = Math.Max(0, _members.Values.Select(member => _heap + member.Offset + member.ArchivedSize).DefaultIfEmpty(0).Max() - source.Length);
    }

    public static ReadOnlySpan<byte> Magic => "xar!"u8;

    public IReadOnlyDictionary<string, XarMember> Members => _members;

    /// <summary>When the archive was made, or null when it doesn't say so in a way that makes sense.</summary>
    public DateTimeOffset? Created { get; }

    /// <summary>How much of the file is absent, for example after an interrupted download. Zero when it's complete.</summary>
    public long MissingBytes { get; }

    internal HashAlgorithmName TocAlgorithm { get; }

    internal byte[] TocHash { get; }

    internal XarSignature? Signature { get; }

    /// <summary>Where a member's stored bytes start in the package file.</summary>
    public long PositionOf(XarMember member) => _heap + member.Offset;

    /// <summary>The stored bytes of a member, still compressed if it was.</summary>
    public ByteSource OpenArchived(XarMember member) => _source.Slice(PositionOf(member), member.ArchivedSize);

    /// <summary>The contents of a member. Reading to the end checks them against the table of contents.</summary>
    public Stream Open(XarMember member)
    {
        Stream stream = CheckedStream.WithHash(OpenArchived(member).OpenStream(), member.ArchivedSize, member.Path, member.Algorithm, member.ArchivedHash);

        // Archives label these members "application/x-gzip", but what they hold is a zlib stream.
        return member.IsCompressed ? new ZLibStream(stream, CompressionMode.Decompress) : stream;
    }

    public byte[] ReadAll(XarMember member, int maxSize)
    {
        if (member.Size > maxSize)
        {
            throw new InvalidDataException($"\"{member.Path}\" is larger than expected.");
        }

        using var stream = Open(member);
        var bytes = new byte[member.Size];
        stream.ReadExactly(bytes);
        return stream.ReadByte() < 0 ? bytes : throw new InvalidDataException($"\"{member.Path}\" has the wrong length.");
    }

    private static XElement ParseToc(byte[] compressed, int size)
    {
        var xml = new byte[size];
        try
        {
            using var stream = new ZLibStream(new MemoryStream(compressed), CompressionMode.Decompress);
            stream.ReadExactly(xml);
            if (stream.ReadByte() >= 0)
            {
                throw Damaged();
            }

            return SafeXml.Load(xml, SafeXml.Doctype.Refuse).Element("toc") ?? throw Damaged();
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("The package's table of contents is damaged.", error);
        }
    }

    private void AddMembers(XElement parent, string folder, int depth)
    {
        if (depth > MaxFolderDepth)
        {
            throw Damaged();
        }

        foreach (var file in parent.Elements("file"))
        {
            var path = folder + CheckName(file.Element("name") ?? throw Damaged());
            if (file.Element("type")?.Value == "directory")
            {
                AddMembers(file, path + "/", depth + 1);
            }
            else if (file.Element("data") is { } data)
            {
                var hash = data.Element("archived-checksum") ?? throw Damaged();
                var encoding = data.Element("encoding")?.Attribute("style")?.Value;
                var member = new XarMember(path, Number(data, "offset"), Number(data, "length"), Number(data, "size"),
                    encoding switch
                    {
                        "application/x-gzip" => true,
                        "application/octet-stream" => false,
                        _ => throw new InvalidDataException($"\"{path}\" uses an unsupported compression ({encoding})."),
                    },
                    AlgorithmNamed(hash.Attribute("style")?.Value), Convert.FromHexString(hash.Value));
                if (member.Offset > long.MaxValue / 4 || member.ArchivedSize > long.MaxValue / 4 || !_members.TryAdd(path, member))
                {
                    throw Damaged();
                }
            }
        }
    }

    private XarSignature? ReadSignature(XElement toc)
    {
        if (toc.Element("signature") is not { } signature || signature.Attribute("style")?.Value != "RSA")
        {
            return null;
        }

        var certificates = signature.Descendants().Where(element => element.Name.LocalName == "X509Certificate")
            .Select(element => Convert.FromBase64String(element.Value)).ToList();
        return new XarSignature(ReadHeap(Number(signature, "offset"), Number(signature, "size"), 1024), certificates);
    }

    private byte[] ReadHeap(long offset, long size, int maxSize) =>
        size <= maxSize && offset < _source.Length ? _source.ReadBytes(_heap + offset, (int)size) : throw Damaged();

    private static string CheckName(XElement element)
    {
        var name = element.Attribute("enctype")?.Value == "base64" ? Encoding.UTF8.GetString(Convert.FromBase64String(element.Value)) : element.Value;
        return name.Length is > 0 and <= 255 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', '\0']) < 0
            ? name
            : throw new InvalidDataException("The package contains an unsafe file name.");
    }

    private static HashAlgorithmName AlgorithmNamed(string? name) => name?.ToLowerInvariant() switch
    {
        "sha1" => HashAlgorithmName.SHA1,
        "sha256" => HashAlgorithmName.SHA256,
        "sha512" => HashAlgorithmName.SHA512,
        _ => throw new InvalidDataException($"The package uses an unsupported checksum type ({name})."),
    };

    private static long Number(XElement parent, string name) =>
        long.TryParse(parent.Element(name)?.Value, out var value) && value >= 0 ? value : throw Damaged();

    private static InvalidDataException Damaged() => new("The package's table of contents is damaged.");
}
