using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using MacBoot.Core;

namespace MacBoot.Filesystems.HfsPlus;

/// <summary>Who owns an item, who may use it, and when it last changed.</summary>
public readonly record struct HfsPlusAttributes(int Permissions, uint UserId, uint GroupId, DateTimeOffset Modified)
{
    /// <summary>The time as the volume keeps it: whole seconds, from 1904 to 2040.</summary>
    public DateTimeOffset StoredTime => HfsPlusFormat.FromMacTime(HfsPlusFormat.ToMacTime(Modified));
}

/// <summary>
/// Writes a complete, new HFS+ volume from start to end. File contents go out in the order they are added, each in one
/// piece, which is the fastest order for a USB drive. The indexes follow in <see cref="Finish"/>, and the volume header
/// comes last, so an interrupted volume is never mistaken for a good one.
/// The volume has no journal: it's written once, and Macs start from it without one. Format: TN1150.
/// </summary>
public sealed class HfsPlusWriter : IDisposable
{
    public const int BlockSize = 4096;
    private const int BufferSize = 4 << 20;
    private const int CatalogNodeSize = 8192;
    private const int CatalogMaxKey = 516;
    private const int ExtentsNodeSize = 4096;
    private const int ExtentsMaxKey = 10;
    private const int AttributesNodeSize = 8192;
    private const int AttributesMaxKey = 266;
    private const int SpareExtentsNodes = 256;
    private const int SpareNodes = 64;
    private const uint RootParentId = 1;
    private const uint RootId = 2;
    private const uint FirstUserId = 16;
    private const uint UnmountedCleanly = 1 << 8;
    private const uint NodesZeroedWhenFreed = 1u << 31;
    private const ushort HasCustomIcon = 0x0400;
    private readonly BlockDevice _volume;
    private readonly IProgress<long>? _progress;
    private readonly DateTimeOffset _created = DateTimeOffset.UtcNow;
    private readonly uint _totalBlocks;
    private readonly List<Item> _items = [];
    private readonly Dictionary<string, Item> _folders = new(StringComparer.Ordinal);
    private byte[] _buffer = new byte[BufferSize];
    private byte[] _spare = new byte[BufferSize];
    private Task _writing = Task.CompletedTask;
    private int _filled;
    private long _bufferStart = BlockSize; // block 0 holds the volume header
    private long _written;
    private uint _nextId = FirstUserId;

    /// <param name="progress">Told how many bytes have reached the device so far.</param>
    public HfsPlusWriter(BlockDevice volume, string name, IProgress<long>? progress = null)
    {
        if (volume.Length % BlockSize != 0 || BlockSize % volume.SectorSize != 0 || volume.Length / BlockSize is < 1024 or > uint.MaxValue)
        {
            throw new ArgumentException("This size can't hold an HFS+ volume.", nameof(volume));
        }

        (_volume, _progress, _totalBlocks) = (volume, progress, (uint)(volume.Length / BlockSize));
        var root = new Item(RootId, RootParentId, HfsPlusNames.ToStored(name), ItemKind.Folder, new HfsPlusAttributes(0x1ED, 0, 0, _created));
        _items.Add(root);
        _folders.Add(string.Empty, root);
    }

    private enum ItemKind
    {
        Folder,
        File,
        Link,
    }

    /// <summary>Adds a folder. Like everything else, it goes into a folder that was added before it.</summary>
    public void AddFolder(string path, HfsPlusAttributes attributes)
    {
        if (!_folders.TryAdd(path, AddItem(path, ItemKind.Folder, attributes)))
        {
            throw new InvalidDataException($"The folder \"{path}\" was added twice.");
        }
    }

    public void AddLink(string path, string target, HfsPlusAttributes attributes)
    {
        var bytes = Encoding.UTF8.GetBytes(target);
        WriteContents(AddItem(path, ItemKind.Link, attributes), bytes.Length, new MemoryStream(bytes), CancellationToken.None);
    }

    /// <summary>Copies a file onto the volume and returns the SHA-256 of what was copied.</summary>
    public byte[] AddFile(string path, long size, Stream contents, HfsPlusAttributes attributes, CancellationToken cancel) =>
        WriteContents(AddItem(path, ItemKind.File, attributes), size, contents, cancel);

    /// <summary>Writes the indexes and the volume header.</summary>
    /// <param name="bootFile">
    /// What "bless" records on a Mac: the program that the firmware of an Intel Mac starts. Null for a volume without one.
    /// </param>
    public void Finish(string? bootFile, CancellationToken cancel)
    {
        var boot = bootFile is null ? null : FindFile(bootFile);
        FlushBuffer();
        WaitForWrite();
        var next = (uint)(_bufferStart / BlockSize);

        Fork Place(long size)
        {
            var blocks = (uint)((size + BlockSize - 1) / BlockSize);
            if (blocks > _totalBlocks - 1 - next)
            {
                throw new MacBootException(Problems.DriveTooSmall(((long)next + blocks + 1) * BlockSize, _volume.Length));
            }

            next += blocks;
            return new Fork(size, next - blocks, blocks);
        }

        void Store(Fork fork, byte[] contents) => _volume.Write((long)fork.Start * BlockSize, contents);

        var catalogTree = new HfsPlusBTreeBuilder(CatalogNodeSize, CatalogMaxKey, HfsPlusBTreeBuilder.BigKeys | HfsPlusBTreeBuilder.VariableIndexKeys)
            .Build(CatalogRecords(), SpareNodes);
        var extentsTree = new HfsPlusBTreeBuilder(ExtentsNodeSize, ExtentsMaxKey, HfsPlusBTreeBuilder.BigKeys).Build([], SpareExtentsNodes);
        var attributesTree = new HfsPlusBTreeBuilder(AttributesNodeSize, AttributesMaxKey, HfsPlusBTreeBuilder.BigKeys | HfsPlusBTreeBuilder.VariableIndexKeys)
            .Build([], SpareNodes);
        var catalog = Place(catalogTree.Length);
        var extents = Place(extentsTree.Length);
        var attributes = Place(attributesTree.Length);
        var bitmap = Place((_totalBlocks + 7L) / 8);
        bitmap = bitmap with { Size = (long)bitmap.Blocks * BlockSize };

        cancel.ThrowIfCancellationRequested();
        Store(catalog, catalogTree);
        Store(extents, extentsTree);
        Store(attributes, attributesTree);
        WriteBitmap(bitmap, next, cancel);
        _volume.Flush();

        // The first and last 1024 bytes of a volume are reserved around the two copies of its header.
        var header = VolumeHeader(boot?.ParentId ?? 0, boot?.Id ?? 0, next, bitmap, extents, catalog, attributes);
        var last = new byte[BlockSize];
        header.CopyTo(last, BlockSize - 1024);
        _volume.Write(_volume.Length - BlockSize, last);
        var first = new byte[BlockSize];
        header.CopyTo(first, 1024);
        _volume.Write(0, first);
        _volume.Flush();
    }

    /// <summary>Waits for a write that's still running, so the device can be closed safely.</summary>
    public void Dispose() => ((IAsyncResult)_writing).AsyncWaitHandle.WaitOne();

    private Item AddItem(string path, ItemKind kind, HfsPlusAttributes attributes)
    {
        var (parent, name) = Locate(path);
        var item = new Item(_nextId++, parent.Id, name, kind, attributes);
        parent.Children++;
        _items.Add(item);
        return item;
    }

    private Item FindFile(string path)
    {
        var (parent, name) = Locate(path);
        return _items.Find(item => item.ParentId == parent.Id && item.Name == name) ?? throw new InvalidDataException($"There's no \"{path}\" on the volume.");
    }

    /// <summary>The folder that an item goes into, and the item's name as the volume keeps it.</summary>
    private (Item Folder, string Name) Locate(string path)
    {
        var slash = path.LastIndexOf('/');
        return _folders.TryGetValue(slash < 0 ? string.Empty : path[..slash], out var folder)
            ? (folder, HfsPlusNames.ToStored(path[(slash + 1)..]))
            : throw new InvalidDataException($"The folder of \"{path}\" doesn't exist.");
    }

    private byte[] WriteContents(Item item, long size, Stream contents, CancellationToken cancel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        var start = _bufferStart + _filled;
        if (size > _volume.Length - BlockSize - start)
        {
            throw new MacBootException(Problems.DriveTooSmall(start + size, _volume.Length));
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var left = size; left > 0;)
        {
            cancel.ThrowIfCancellationRequested();
            var part = _buffer.AsSpan(_filled, (int)Math.Min(left, BufferSize - _filled));
            contents.ReadExactly(part);
            hash.AppendData(part);
            left -= part.Length;
            Advance(part.Length);
        }

        if (contents.ReadByte() >= 0)
        {
            throw new InvalidDataException($"\"{item.Name}\" is larger than it should be.");
        }

        // Fill the rest of the last block with zeros, so nothing from the drive's previous life ends up inside a file.
        var padding = (int)(-size & (BlockSize - 1));
        if (padding > 0)
        {
            _buffer.AsSpan(_filled, padding).Clear();
            Advance(padding);
        }

        item.Data = size == 0 ? default : new Fork(size, (uint)(start / BlockSize), (uint)((size + padding) / BlockSize));
        return hash.GetHashAndReset();
    }

    private void Advance(int count)
    {
        _filled += count;
        if (_filled == BufferSize)
        {
            FlushBuffer();
        }
    }

    /// <summary>Hands the full buffer to a background write and carries on filling the other one.</summary>
    private void FlushBuffer()
    {
        WaitForWrite();
        if (_filled == 0)
        {
            return;
        }

        (_buffer, _spare) = (_spare, _buffer);
        var (offset, length) = (_bufferStart, _filled);
        _writing = Task.Run(() =>
        {
            _volume.Write(offset, _spare.AsSpan(0, length));
            _progress?.Report(_written += length);
        });
        (_bufferStart, _filled) = (offset + length, 0);
    }

    private void WaitForWrite() => _writing.GetAwaiter().GetResult();

    private List<HfsPlusBTreeBuilder.Record> CatalogRecords()
    {
        // A Mac shows a volume's own icon when this file exists and the root folder is marked to say so.
        var hasCustomIcon = _items.Exists(item => item.ParentId == RootId && item.Name == ".VolumeIcon.icns");

        // Every item has two records: one found by its parent and name, and a "thread" found by its own number.
        var records = new List<(uint Parent, string Name, byte[] Data)>(_items.Count * 2);
        foreach (var item in _items)
        {
            records.Add((item.ParentId, item.Name, item.Kind == ItemKind.Folder ? FolderRecord(item, hasCustomIcon) : FileRecord(item)));
            records.Add((item.Id, string.Empty, ThreadRecord(item)));
        }

        records.Sort((a, b) => a.Parent != b.Parent ? a.Parent.CompareTo(b.Parent) : HfsPlusNames.Compare(a.Name, b.Name));
        for (var i = 1; i < records.Count; i++)
        {
            if (records[i].Parent == records[i - 1].Parent && HfsPlusNames.Compare(records[i].Name, records[i - 1].Name) == 0)
            {
                throw new InvalidDataException($"Two items are both called \"{records[i].Name}\".");
            }
        }

        return records.ConvertAll(record => new HfsPlusBTreeBuilder.Record(CatalogKey(record.Parent, record.Name), record.Data));
    }

    private static byte[] CatalogKey(uint parent, string name)
    {
        var key = new byte[8 + 2 * name.Length];
        BinaryPrimitives.WriteUInt16BigEndian(key, (ushort)(key.Length - 2));
        BinaryPrimitives.WriteUInt32BigEndian(key.AsSpan(2), parent);
        BinaryPrimitives.WriteUInt16BigEndian(key.AsSpan(6), (ushort)name.Length);
        Encoding.BigEndianUnicode.GetBytes(name, key.AsSpan(8));
        return key;
    }

    private static byte[] ThreadRecord(Item item)
    {
        var record = new byte[10 + 2 * item.Name.Length];
        BinaryPrimitives.WriteInt16BigEndian(record, item.Kind == ItemKind.Folder ? HfsPlusFormat.FolderThread : HfsPlusFormat.FileThread);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(4), item.ParentId);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(8), (ushort)item.Name.Length);
        Encoding.BigEndianUnicode.GetBytes(item.Name, record.AsSpan(10));
        return record;
    }

    private static byte[] FolderRecord(Item item, bool hasCustomIcon)
    {
        var record = new byte[HfsPlusFormat.FolderRecordSize];
        BinaryPrimitives.WriteInt16BigEndian(record, HfsPlusFormat.FolderRecord);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(4), item.Children);
        WriteCommonFields(record, item, 0x4000);
        if (item.Id == RootId && hasCustomIcon)
        {
            BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(56), HasCustomIcon);
        }

        return record;
    }

    private static byte[] FileRecord(Item item)
    {
        const ushort HasThread = 2;
        var record = new byte[HfsPlusFormat.FileRecordSize];
        BinaryPrimitives.WriteInt16BigEndian(record, HfsPlusFormat.FileRecord);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(2), HasThread);
        WriteCommonFields(record, item, item.Kind == ItemKind.Link ? 0xA000 : 0x8000);
        if (item.Kind == ItemKind.Link)
        {
            "slnkrhap"u8.CopyTo(record.AsSpan(48));
        }

        item.Data.Write(record.AsSpan(88), 0);
        return record;
    }

    private static void WriteCommonFields(byte[] record, Item item, int type)
    {
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(8), item.Id);
        var modified = HfsPlusFormat.ToMacTime(item.Attributes.Modified);
        for (var offset = 12; offset < 28; offset += 4)
        {
            BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(offset), modified);
        }

        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(32), item.Attributes.UserId);
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(36), item.Attributes.GroupId);
        BinaryPrimitives.WriteUInt16BigEndian(record.AsSpan(42), (ushort)(type | (item.Attributes.Permissions & 0xFFF)));
        BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(44), 1); // number of hard links
    }

    /// <summary>Everything up to <paramref name="next"/> is in use, plus the last block with the header's copy.</summary>
    private void WriteBitmap(Fork bitmap, uint next, CancellationToken cancel)
    {
        var chunk = new byte[1 << 20];
        for (long done = 0; done < bitmap.Size; done += chunk.Length)
        {
            cancel.ThrowIfCancellationRequested();
            var part = chunk.AsSpan(0, (int)Math.Min(chunk.Length, bitmap.Size - done));
            var used = Math.Clamp(next - done * 8, 0, part.Length * 8L);
            part.Clear();
            part[..(int)(used / 8)].Fill(0xFF);
            if (used % 8 != 0)
            {
                part[(int)(used / 8)] = (byte)(0xFF << (int)(8 - used % 8));
            }

            var last = _totalBlocks - 1 - done * 8;
            if (last >= 0 && last < part.Length * 8L)
            {
                part[(int)(last / 8)] |= (byte)(0x80 >> (int)(last % 8));
            }

            _volume.Write((long)bitmap.Start * BlockSize + done, part);
        }
    }

    private byte[] VolumeHeader(uint bootFolder, uint bootFile, uint next, Fork bitmap, Fork extents, Fork catalog, Fork attributes)
    {
        var header = new byte[HfsPlusFormat.HeaderSize];
        void Set(int offset, uint value) => BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(offset), value);
        var created = HfsPlusFormat.ToMacTime(_created);
        BinaryPrimitives.WriteUInt16BigEndian(header, HfsPlusFormat.Signature);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), 4); // format version
        Set(4, UnmountedCleanly | NodesZeroedWhenFreed);
        "10.0"u8.CopyTo(header.AsSpan(8)); // last mounted by: Mac OS X without a journal
        Set(16, created);
        Set(20, created);
        Set(28, created);
        Set(32, (uint)_items.Count(item => item.Kind != ItemKind.Folder));
        Set(36, (uint)_items.Count(item => item.Kind == ItemKind.Folder) - 1); // the root folder doesn't count
        Set(40, BlockSize);
        Set(44, _totalBlocks);
        Set(48, _totalBlocks - next - 1);
        Set(52, next);
        Set(56, 65536); // how much to grow a resource fork by
        Set(60, 65536); // how much to grow a data fork by
        Set(64, _nextId);
        Set(68, 1); // times mounted for writing
        Set(76, 1); // text encodings in use: MacRoman

        // "Finder info": 0 and 5 are the folder with the boot program, 1 is the program itself, 6 and 7 a random volume ID.
        // Zero means that there's no such program.
        Set(80, bootFolder);
        Set(84, bootFile);
        Set(100, bootFolder);
        RandomNumberGenerator.Fill(header.AsSpan(104, 8));

        bitmap.Write(header.AsSpan(112), BlockSize);
        extents.Write(header.AsSpan(192), (uint)extents.Size);
        catalog.Write(header.AsSpan(272), (uint)catalog.Size);
        attributes.Write(header.AsSpan(352), (uint)attributes.Size);
        return header;
    }

    /// <summary>Where a file's bytes are. Everything this class writes is in one piece.</summary>
    private readonly record struct Fork(long Size, uint Start, uint Blocks)
    {
        public void Write(Span<byte> target, uint growBy)
        {
            BinaryPrimitives.WriteInt64BigEndian(target, Size);
            BinaryPrimitives.WriteUInt32BigEndian(target[8..], growBy);
            BinaryPrimitives.WriteUInt32BigEndian(target[12..], Blocks);
            BinaryPrimitives.WriteUInt32BigEndian(target[16..], Start);
            BinaryPrimitives.WriteUInt32BigEndian(target[20..], Blocks);
        }
    }

    private sealed class Item(uint id, uint parentId, string name, ItemKind kind, HfsPlusAttributes attributes)
    {
        public uint Id { get; } = id;

        public uint ParentId { get; } = parentId;

        public string Name { get; } = name;

        public ItemKind Kind { get; } = kind;

        public HfsPlusAttributes Attributes { get; } = attributes;

        public uint Children { get; set; }

        public Fork Data { get; set; }
    }
}
