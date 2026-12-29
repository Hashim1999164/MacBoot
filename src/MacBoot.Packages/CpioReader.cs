using System.Text;
using MacBoot.Core;

namespace MacBoot.Packages;

/// <summary>A file, folder or link in a package's payload.</summary>
public sealed record CpioEntry(string Path, int Mode, uint UserId, uint GroupId, DateTimeOffset Modified, long Size)
{
    private const int TypeMask = 0xF000;

    public bool IsFolder => (Mode & TypeMask) == 0x4000;

    public bool IsFile => (Mode & TypeMask) == 0x8000;

    public bool IsLink => (Mode & TypeMask) == 0xA000;
}

/// <summary>
/// Reads a cpio archive in the POSIX "odc" format, the one Apple's payloads use: a 76-character header of octal
/// numbers, the name, then the contents. Forward only, so nothing has to be held in memory or on disk.
/// </summary>
public sealed class CpioReader(Stream stream) : IDisposable
{
    private const int HeaderSize = 76;
    private const int MaxPath = 4096;
    private readonly byte[] _header = new byte[HeaderSize];
    private EntryStream? _current;

    /// <summary>Moves to the next entry, skipping whatever is left of this one. Returns null after the last.</summary>
    public CpioEntry? Next()
    {
        _current?.SkipToEnd();
        stream.ReadExactly(_header);
        if (!_header.AsSpan().StartsWith("070707"u8))
        {
            throw new InvalidDataException("The package's payload is damaged.");
        }

        var nameLength = Octal(59, 6);
        var size = Octal(65, 11);
        if (nameLength is < 2 or > MaxPath)
        {
            throw new InvalidDataException("The package's payload is damaged.");
        }

        var name = new byte[nameLength];
        stream.ReadExactly(name);
        var path = Encoding.UTF8.GetString(name.AsSpan(0, name.Length - 1));
        if (path == "TRAILER!!!")
        {
            DrainPadding();
            return null;
        }

        _current = new EntryStream(stream, size);
        var entry = new CpioEntry(CleanPath(path), (int)Octal(18, 6), (uint)Octal(24, 6), (uint)Octal(30, 6), DateTimeOffset.FromUnixTimeSeconds(Octal(48, 11)), size);
        return entry.IsFolder || entry.IsFile || entry.IsLink
            ? entry
            : throw new InvalidDataException($"\"{entry.Path}\" is a kind of file that doesn't belong in an installer.");
    }

    /// <summary>The contents of the entry <see cref="Next"/> returned last.</summary>
    public Stream Contents => _current ?? throw new InvalidOperationException("There's no current entry.");

    public string ReadLinkTarget(CpioEntry link)
    {
        if (!link.IsLink || link.Size is < 1 or > 1024)
        {
            throw new InvalidDataException($"The link \"{link.Path}\" is damaged.");
        }

        var target = new byte[link.Size];
        Contents.ReadExactly(target);
        return Encoding.UTF8.GetString(target);
    }

    public void Dispose() => stream.Dispose();

    /// <summary>Paths look like "./Applications/…". Anything that could climb out of its folder is refused.</summary>
    private static string CleanPath(string path)
    {
        var parts = path.Split('/').Where(part => part != ".").ToList();
        return parts.All(part => part.Length > 0 && part != ".." && !part.Contains('\0'))
            ? string.Join('/', parts)
            : throw new InvalidDataException("The package contains an unsafe file path.");
    }

    private long Octal(int start, int length)
    {
        long value = 0;
        foreach (var digit in _header.AsSpan(start, length))
        {
            value = digit is >= (byte)'0' and <= (byte)'7' ? (value << 3) + digit - '0' : throw new InvalidDataException("The package's payload is damaged.");
        }

        return value;
    }

    /// <summary>Reads what follows the last entry, so the checksums of the surrounding streams get checked too.</summary>
    private void DrainPadding()
    {
        while (stream.Read(_header) > 0)
        {
        }
    }

    private sealed class EntryStream(Stream archive, long length) : ReadOnlyStream
    {
        private long _left = length;

        public override long Length { get; } = length;

        public override int Read(Span<byte> buffer)
        {
            var count = (int)Math.Min(buffer.Length, _left);
            if (count == 0)
            {
                return 0;
            }

            count = archive.Read(buffer[..count]);
            _left -= count;
            return count > 0 ? count : throw new EndOfStreamException("The package's payload ends too early.");
        }

        public void SkipToEnd()
        {
            var buffer = new byte[(int)Math.Min(_left, 1 << 16)];
            while (_left > 0)
            {
                ReadExactly(buffer.AsSpan(0, (int)Math.Min(_left, buffer.Length)));
            }
        }
    }
}
