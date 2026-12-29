using System.Buffers.Binary;
using System.Text;
using MacBoot.Core;

namespace MacBoot.Filesystems.HfsPlus;

/// <summary>A file, folder or link on an HFS+ volume.</summary>
public sealed record HfsPlusEntry(uint Id, uint ParentId, string Name, ushort Mode, uint UserId, uint GroupId, uint ModifiedRaw, long Size)
{
    internal byte[] DataFork { get; init; } = [];

    public ushort FinderFlags { get; init; }

    public bool IsFolder { get; init; }

    /// <summary>For a folder: how many items the volume says it holds.</summary>
    public uint ChildCount { get; init; }

    public bool IsLink => !IsFolder && (Mode & 0xF000) == 0xA000;

    public DateTimeOffset Modified => HfsPlusFormat.FromMacTime(ModifiedRaw);
}

/// <summary>Reads an HFS+ volume. The format is documented in Apple's technical note TN1150.</summary>
public sealed class HfsPlusVolume
{
    private readonly ByteSource _volume;
    private readonly HfsPlusBTree _catalog;
    private readonly HfsPlusBTree? _extents;
    private readonly byte[] _header;
    private readonly uint _blockSize;
    private readonly bool _caseSensitive;

    public HfsPlusVolume(ByteSource volume)
    {
        _volume = volume;
        _header = volume.ReadBytes(1024, HfsPlusFormat.HeaderSize);
        var signature = BinaryPrimitives.ReadUInt16BigEndian(_header);
        _blockSize = U32(40);
        if (signature is not (HfsPlusFormat.Signature or HfsPlusFormat.CaseSensitiveSignature))
        {
            throw new InvalidDataException("This isn't an HFS+ volume.");
        }

        if (_blockSize is < 512 or > (1 << 20) || !uint.IsPow2(_blockSize) || (long)U32(44) * _blockSize > volume.Length + _blockSize)
        {
            throw new InvalidDataException("The HFS+ volume header has impossible dimensions.");
        }

        _extents = new HfsPlusBTree(OpenFork(_header.AsSpan(192, 80), 3));
        _catalog = new HfsPlusBTree(OpenFork(_header.AsSpan(272, 80), 4));

        // Case-sensitive volumes (HFSX) say in the catalog header how names compare; 0xBC means byte by byte.
        _caseSensitive = signature == HfsPlusFormat.CaseSensitiveSignature
            && OpenFork(_header.AsSpan(272, 80), 4).ReadBytes(14 + 37, 1)[0] == 0xBC;
    }

    public uint FileCount => U32(32);

    public uint FolderCount => U32(36);

    public uint FreeBlocks => U32(48);

    public uint TotalBlocks => U32(44);

    public uint BlockSize => _blockSize;

    public string Name => HfsPlusNames.FromStored(ParseThread(2).Name);

    /// <summary>The folder and file a Mac's firmware starts from, as "bless" records them.</summary>
    public (uint Folder, uint File) BootIds => (U32(80), U32(84));

    /// <summary>Looks a path up through the index, the same way macOS does. Returns null when it doesn't exist.</summary>
    public HfsPlusEntry? Find(string path)
    {
        var current = Lookup(1, ParseThread(2).Name) ?? throw new InvalidDataException("The volume has no root folder.");
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var next = current.IsFolder ? Lookup(current.Id, HfsPlusNames.ToStored(part)) : null;
            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return current;
    }

    /// <summary>Everything directly inside a folder, in catalog order.</summary>
    public IEnumerable<HfsPlusEntry> List(HfsPlusEntry folder)
    {
        for (var position = _catalog.Seek(key => CompareKey(key, folder.Id, string.Empty)); position is { } record; position = record.Next())
        {
            var parent = BinaryPrimitives.ReadUInt32BigEndian(record.Key);
            if (parent > folder.Id)
            {
                yield break;
            }

            if (parent == folder.Id && ParseEntry(record.Key, record.Data) is { } entry)
            {
                yield return entry;
            }
        }
    }

    /// <summary>Everything below a folder, parents before children, with paths relative to it.</summary>
    public IEnumerable<(string Path, HfsPlusEntry Entry)> Walk(HfsPlusEntry folder)
    {
        var pending = new Stack<(string Path, HfsPlusEntry Folder)>([(string.Empty, folder)]);
        long seen = 0;
        while (pending.TryPop(out var next))
        {
            foreach (var entry in List(next.Folder))
            {
                if (++seen > (long)FileCount + FolderCount)
                {
                    throw new InvalidDataException("The volume holds more files than it says it does.");
                }

                var path = next.Path.Length == 0 ? entry.Name : $"{next.Path}/{entry.Name}";
                yield return (path, entry);
                if (entry.IsFolder)
                {
                    pending.Push((path, entry));
                }
            }
        }
    }

    public ByteSource Open(HfsPlusEntry file) =>
        file.IsFolder ? throw new ArgumentException("Folders have no contents to open.") : OpenFork(file.DataFork, file.Id);

    /// <summary>Which blocks a file occupies.</summary>
    public IReadOnlyList<(uint Start, uint Count)> BlocksOf(HfsPlusEntry file) => file.IsFolder ? [] : ReadExtents(file.DataFork, file.Id);

    /// <summary>Which blocks the volume's own indexes occupy: the allocation map, extents, catalog and attributes.</summary>
    public IEnumerable<(uint Start, uint Count)> IndexBlocks() =>
        ReadExtents(_header.AsSpan(112, 80), 6).Concat(ReadExtents(_header.AsSpan(192, 80), 3))
            .Concat(ReadExtents(_header.AsSpan(272, 80), 4)).Concat(ReadExtents(_header.AsSpan(352, 80), 8));

    /// <summary>One bit per block, highest bit first; a set bit means the block is in use.</summary>
    public ByteSource OpenAllocationMap() => OpenFork(_header.AsSpan(112, 80), 6);

    /// <summary>
    /// Checks every part of the volume's indexes. For volumes written by <see cref="HfsPlusWriter"/>, which have no
    /// fragmented files and no extended attributes. Throws <see cref="InvalidDataException"/> if anything is out of place.
    /// </summary>
    public void CheckIndexes()
    {
        _catalog.Check((left, right) =>
        {
            var (parent, name) = ParseKey(right);
            return CompareKey(left, parent, name);
        });
        for (var position = _catalog.First(); position is { } record; position = record.Next())
        {
            var data = record.Data;
            var size = data.Length < 10 ? -1 : BinaryPrimitives.ReadInt16BigEndian(data) switch
            {
                HfsPlusFormat.FolderRecord => HfsPlusFormat.FolderRecordSize,
                HfsPlusFormat.FileRecord => HfsPlusFormat.FileRecordSize,
                HfsPlusFormat.FolderThread or HfsPlusFormat.FileThread => 10 + 2 * BinaryPrimitives.ReadUInt16BigEndian(data[8..]),
                _ => -1,
            };
            if (data.Length != size)
            {
                throw new InvalidDataException("A catalog record has the wrong size.");
            }
        }

        _extents!.Check(null);
        new HfsPlusBTree(OpenFork(_header.AsSpan(352, 80), 8)).Check(null);
    }

    /// <summary>What the item's own record, found by its number, says about where it belongs.</summary>
    public (uint ParentId, string Name) FindById(uint id)
    {
        var (parent, name) = ParseThread(id);
        return (parent, HfsPlusNames.FromStored(name));
    }

    public string ReadLink(HfsPlusEntry link)
    {
        using var target = Open(link);
        return target.Length is > 0 and <= 1024
            ? Encoding.UTF8.GetString(target.ReadBytes(0, (int)target.Length))
            : throw new InvalidDataException($"The link \"{link.Name}\" is damaged.");
    }

    private uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(_header.AsSpan(offset));

    private HfsPlusEntry? Lookup(uint parent, string storedName)
    {
        var position = _catalog.Seek(key => CompareKey(key, parent, storedName));
        return position is { } record && CompareKey(record.Key, parent, storedName) == 0 ? ParseEntry(record.Key, record.Data) : null;
    }

    private int CompareKey(ReadOnlySpan<byte> key, uint parent, string name)
    {
        var (keyParent, keyName) = ParseKey(key);
        return keyParent != parent ? keyParent.CompareTo(parent)
            : _caseSensitive ? string.CompareOrdinal(keyName, name)
            : HfsPlusNames.Compare(keyName, name);
    }

    private static (uint Parent, string Name) ParseKey(ReadOnlySpan<byte> key)
    {
        var length = key.Length >= 6 ? BinaryPrimitives.ReadUInt16BigEndian(key[4..]) : int.MaxValue;
        return length <= HfsPlusNames.MaxLength && 6 + 2 * length <= key.Length
            ? (BinaryPrimitives.ReadUInt32BigEndian(key), Encoding.BigEndianUnicode.GetString(key.Slice(6, 2 * length)))
            : throw new InvalidDataException("A catalog key is damaged.");
    }

    private (uint Parent, string Name) ParseThread(uint id)
    {
        var position = _catalog.Seek(key => CompareKey(key, id, string.Empty));
        if (position is not { } record || CompareKey(record.Key, id, string.Empty) != 0 || record.Data.Length < 10)
        {
            throw new InvalidDataException($"The catalog has no record of item {id}.");
        }

        return ParseKey(record.Data[4..]);
    }

    private static HfsPlusEntry? ParseEntry(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        var type = data.Length >= 2 ? BinaryPrimitives.ReadInt16BigEndian(data) : (short)0;
        if (type is HfsPlusFormat.FolderThread or HfsPlusFormat.FileThread)
        {
            return null;
        }

        var isFolder = type == HfsPlusFormat.FolderRecord;
        if ((!isFolder && type != HfsPlusFormat.FileRecord) || data.Length < (isFolder ? HfsPlusFormat.FolderRecordSize : HfsPlusFormat.FileRecordSize))
        {
            throw new InvalidDataException("A catalog record is damaged.");
        }

        var (parent, name) = ParseKey(key);
        var size = isFolder ? 0 : BinaryPrimitives.ReadInt64BigEndian(data[88..]);
        return new HfsPlusEntry(
            BinaryPrimitives.ReadUInt32BigEndian(data[8..]), parent, HfsPlusNames.FromStored(name),
            BinaryPrimitives.ReadUInt16BigEndian(data[42..]), BinaryPrimitives.ReadUInt32BigEndian(data[32..]),
            BinaryPrimitives.ReadUInt32BigEndian(data[36..]), BinaryPrimitives.ReadUInt32BigEndian(data[16..]), size)
        {
            IsFolder = isFolder,
            FinderFlags = BinaryPrimitives.ReadUInt16BigEndian(data[56..]),
            ChildCount = isFolder ? BinaryPrimitives.ReadUInt32BigEndian(data[4..]) : 0,
            DataFork = isFolder ? [] : data.Slice(88, 80).ToArray(),
        };
    }

    private ByteSource OpenFork(ReadOnlySpan<byte> fork, uint fileId)
    {
        var length = BinaryPrimitives.ReadInt64BigEndian(fork);
        var extents = ReadExtents(fork, fileId);
        return length >= 0 && length <= extents.Sum(extent => (long)extent.Count) * _blockSize
            ? new ForkSource(_volume, extents, _blockSize, length)
            : throw new InvalidDataException("A file claims more data than it has room for.");
    }

    /// <summary>A fork lists its first eight extents itself; a more fragmented file continues in the extents index.</summary>
    private List<(uint Start, uint Count)> ReadExtents(ReadOnlySpan<byte> fork, uint fileId)
    {
        var total = BinaryPrimitives.ReadUInt32BigEndian(fork[12..]);
        var extents = new List<(uint Start, uint Count)>();
        var found = AddExtents(fork[16..], extents);
        while (found < total)
        {
            // The extents index can't list pieces of itself, and it isn't open yet while its own fork is read.
            var start = (uint)found;
            var position = _extents?.Seek(key => CompareExtentKey(key, fileId, start));
            if (position is not { } record || CompareExtentKey(record.Key, fileId, start) != 0 || record.Data.Length < 64)
            {
                throw new InvalidDataException("Part of a fragmented file can't be located.");
            }

            var added = AddExtents(record.Data, extents);
            found += added > 0 ? added : throw new InvalidDataException("Part of a fragmented file can't be located.");
        }

        return found == total ? extents : throw new InvalidDataException("A file has more blocks than it claims.");
    }

    private long AddExtents(ReadOnlySpan<byte> record, List<(uint Start, uint Count)> extents)
    {
        long added = 0;
        for (var i = 0; i < 8; i++)
        {
            var start = BinaryPrimitives.ReadUInt32BigEndian(record[(8 * i)..]);
            var count = BinaryPrimitives.ReadUInt32BigEndian(record[(8 * i + 4)..]);
            if (count == 0)
            {
                break;
            }

            if ((long)start + count > TotalBlocks)
            {
                throw new InvalidDataException("A file lies partly outside the volume.");
            }

            extents.Add((start, count));
            added += count;
        }

        return added;
    }

    private static int CompareExtentKey(ReadOnlySpan<byte> key, uint fileId, uint startBlock)
    {
        if (key.Length < 10)
        {
            throw new InvalidDataException("An extents key is damaged.");
        }

        var id = BinaryPrimitives.ReadUInt32BigEndian(key[2..]);
        return id != fileId ? id.CompareTo(fileId)
            : key[0] != 0 ? 1
            : BinaryPrimitives.ReadUInt32BigEndian(key[6..]).CompareTo(startBlock);
    }

    private sealed class ForkSource : ByteSource
    {
        private readonly ByteSource _volume;
        private readonly (long Start, long Offset, long Length)[] _runs;

        public ForkSource(ByteSource volume, List<(uint Start, uint Count)> extents, uint blockSize, long length)
        {
            (_volume, Length) = (volume, length);
            _runs = new (long, long, long)[extents.Count];
            long start = 0;
            for (var i = 0; i < _runs.Length; i++)
            {
                _runs[i] = (start, (long)extents[i].Start * blockSize, (long)extents[i].Count * blockSize);
                start += _runs[i].Length;
            }
        }

        public override long Length { get; }

        protected override void ReadCore(long offset, Span<byte> buffer)
        {
            var index = Array.FindLastIndex(_runs, run => run.Start <= offset);
            while (buffer.Length > 0)
            {
                var run = _runs[index++];
                var inside = offset - run.Start;
                var count = (int)Math.Min(buffer.Length, run.Length - inside);
                _volume.ReadExactly(run.Offset + inside, buffer[..count]);
                offset += count;
                buffer = buffer[count..];
            }
        }
    }
}
