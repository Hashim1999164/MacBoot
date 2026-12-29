using System.Buffers.Binary;
using MacBoot.Core;

namespace MacBoot.Packages.Images;

/// <summary>
/// Reads the raw disk inside an Apple disk image (.dmg). The last 512 bytes say where a property list sits, and that
/// lists, for each partition, which runs of sectors are stored where. The format isn't published by Apple; this
/// follows what the open-source readers libdmg-hfsplus and darling-dmg document, checked against Apple's own files.
/// </summary>
public sealed class UdifImage : ByteSource
{
    private const int SectorSize = 512;
    private const int TrailerSize = 512;
    private const int DataPosition = 24;
    private const int ListPosition = 216;
    private const int TableHeaderSize = 204;
    private const int RunSize = 40;
    private const int MaxPropertyList = 64 << 20;
    private readonly ByteSource _file;
    private readonly List<Run> _runs = [];

    public UdifImage(ByteSource file)
    {
        _file = file;
        if (file.Length < TrailerSize)
        {
            throw new InvalidDataException("This isn't a disk image.");
        }

        var trailer = file.ReadBytes(file.Length - TrailerSize, TrailerSize);
        if (!trailer.AsSpan().StartsWith("koly"u8) || BinaryPrimitives.ReadUInt32BigEndian(trailer.AsSpan(4)) != 4)
        {
            throw new InvalidDataException("This isn't a disk image.");
        }

        var dataStart = ReadOffset(trailer.AsSpan(DataPosition));
        var listStart = ReadOffset(trailer.AsSpan(ListPosition));
        var listLength = ReadOffset(trailer.AsSpan(224));
        Length = Sectors(trailer.AsSpan(492));
        if (listLength > MaxPropertyList)
        {
            throw Damaged();
        }

        foreach (var table in ReadTables(file.ReadBytes(listStart, (int)listLength)))
        {
            AddRuns(table, dataStart);
        }

        _runs.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 1; i < _runs.Count; i++)
        {
            if (_runs[i].Start < _runs[i - 1].Start + _runs[i - 1].Length)
            {
                throw Damaged();
            }
        }
    }

    public override long Length { get; }

    /// <summary>
    /// An image can sit inside a larger file that's an image as well. Whoever opens the larger one goes by its last bytes.
    /// This tells whether those lead to the image at <paramref name="start"/>, described exactly as at its own end.
    /// </summary>
    public static bool IsWhatTheEndDescribes(ByteSource file, ByteSource image, long start)
    {
        var expected = image.ReadBytes(image.Length - TrailerSize, TrailerSize);
        foreach (var position in (ReadOnlySpan<int>)[DataPosition, ListPosition])
        {
            var field = expected.AsSpan(position);
            BinaryPrimitives.WriteUInt64BigEndian(field, BinaryPrimitives.ReadUInt64BigEndian(field) + (ulong)start);
        }

        return file.ReadBytes(file.Length - TrailerSize, TrailerSize).AsSpan().SequenceEqual(expected);
    }

    protected override void ReadCore(long offset, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var run = FindRun(offset);
            var count = (int)Math.Min(buffer.Length, run.Start + run.Length - offset);
            if (run.FileOffset is { } start)
            {
                _file.ReadExactly(start + offset - run.Start, buffer[..count]);
            }
            else
            {
                buffer[..count].Clear();
            }

            offset += count;
            buffer = buffer[count..];
        }
    }

    private static IEnumerable<byte[]> ReadTables(byte[] propertyList)
    {
        var root = PropertyList.ReadDictionary(propertyList);
        if (root.GetValueOrDefault("resource-fork") is not Dictionary<string, object> fork || fork.GetValueOrDefault("blkx") is not List<object> tables)
        {
            throw Damaged();
        }

        return tables.Select(table => (table as Dictionary<string, object>)?.GetValueOrDefault("Data") as byte[] ?? throw Damaged());
    }

    private void AddRuns(byte[] table, long dataStart)
    {
        if (table.Length < TableHeaderSize || !table.AsSpan().StartsWith("mish"u8))
        {
            throw Damaged();
        }

        var firstByte = Sectors(table.AsSpan(8));
        var tableData = dataStart + ReadOffset(table.AsSpan(24));
        var count = BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(200));
        if (count > (table.Length - TableHeaderSize) / RunSize)
        {
            throw Damaged();
        }

        for (var i = 0; i < count; i++)
        {
            var entry = table.AsSpan(TableHeaderSize + i * RunSize, RunSize);
            var type = BinaryPrimitives.ReadUInt32BigEndian(entry);
            var start = firstByte + Sectors(entry[8..]);
            var length = Sectors(entry[16..]);
            long? stored = null;
            switch (type)
            {
                case 0xFFFFFFFF or 0x7FFFFFFE: // end of list, comment
                    continue;
                case 0 or 2: // zeros, or free space whose contents don't matter
                    break;
                case 1: // stored as is
                    stored = tableData + ReadOffset(entry[24..]);
                    if (ReadOffset(entry[32..]) != length || stored > _file.Length || length > _file.Length - stored)
                    {
                        throw Damaged();
                    }

                    break;
                default:
                    throw new InvalidDataException($"The disk image uses a compression MacBoot doesn't read ({type:X8}).");
            }

            if (length > 0)
            {
                _runs.Add(start <= Length && length <= Length - start ? new Run(start, length, stored) : throw Damaged());
            }
        }
    }

    private Run FindRun(long offset)
    {
        int low = 0, high = _runs.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var run = _runs[middle];
            if (offset < run.Start)
            {
                high = middle - 1;
            }
            else if (offset >= run.Start + run.Length)
            {
                low = middle + 1;
            }
            else
            {
                return run;
            }
        }

        throw new InvalidDataException("The disk image has a gap where data should be.");
    }

    private static long Sectors(ReadOnlySpan<byte> field) => ReadOffset(field) * SectorSize;

    private static long ReadOffset(ReadOnlySpan<byte> field)
    {
        var value = BinaryPrimitives.ReadUInt64BigEndian(field);

        // Far beyond any real image, and small enough that adding a few of these can't overflow.
        return value <= 1UL << 50 ? (long)value : throw Damaged();
    }

    private static InvalidDataException Damaged() => new("The disk image inside the package is damaged.");

    private readonly record struct Run(long Start, long Length, long? FileOffset);
}
