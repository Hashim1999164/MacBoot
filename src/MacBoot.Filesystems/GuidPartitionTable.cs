using System.Buffers.Binary;
using System.Text;
using MacBoot.Core;

namespace MacBoot.Filesystems;

public static class PartitionTypes
{
    public static readonly Guid EfiSystem = new("C12A7328-F81F-11D2-BA4B-00A0C93EC93B");

    /// <summary>Apple's type for HFS+. Macs skip an HFS+ volume whose partition has any other type.</summary>
    public static readonly Guid AppleHfsPlus = new("48465300-0000-11AA-AA11-00306543ECAC");
}

public sealed record GptPartition(Guid Type, Guid Id, long FirstSector, long SectorCount, string Name);

/// <summary>GUID partition table, as defined in chapter 5 of the UEFI specification.</summary>
public sealed class GuidPartitionTable(Guid diskId, IReadOnlyList<GptPartition> partitions)
{
    private const int HeaderSize = 92;
    private const int EntrySize = 128;
    private const int EntryCount = 128;

    public Guid DiskId { get; } = diskId;

    public IReadOnlyList<GptPartition> Partitions { get; } = partitions;

    /// <summary>Sectors taken at each end of the disk, including the protective MBR at the start.</summary>
    public static long ReservedSectors(int sectorSize) => 2 + EntrySize * EntryCount / sectorSize;

    /// <summary>
    /// Writes both copies of the table. The protective MBR goes last: until then nothing on the disk points at our
    /// partitions, so a drive that was unplugged halfway never looks finished.
    /// </summary>
    public void Write(BlockDevice device)
    {
        var sectorSize = device.SectorSize;
        var sectors = device.Length / sectorSize;
        var entrySectors = EntrySize * EntryCount / sectorSize;
        var firstUsable = ReservedSectors(sectorSize);
        var lastUsable = sectors - entrySectors - 2;
        var entries = BuildEntries(firstUsable, lastUsable);
        var entriesCrc = Crc32.Compute(entries);

        byte[] Header(long self, long other, long entriesAt)
        {
            var sector = new byte[sectorSize];
            "EFI PART"u8.CopyTo(sector);
            BinaryPrimitives.WriteUInt32LittleEndian(sector.AsSpan(8), 0x00010000);
            BinaryPrimitives.WriteUInt32LittleEndian(sector.AsSpan(12), HeaderSize);
            BinaryPrimitives.WriteInt64LittleEndian(sector.AsSpan(24), self);
            BinaryPrimitives.WriteInt64LittleEndian(sector.AsSpan(32), other);
            BinaryPrimitives.WriteInt64LittleEndian(sector.AsSpan(40), firstUsable);
            BinaryPrimitives.WriteInt64LittleEndian(sector.AsSpan(48), lastUsable);
            DiskId.TryWriteBytes(sector.AsSpan(56));
            BinaryPrimitives.WriteInt64LittleEndian(sector.AsSpan(72), entriesAt);
            BinaryPrimitives.WriteInt32LittleEndian(sector.AsSpan(80), EntryCount);
            BinaryPrimitives.WriteInt32LittleEndian(sector.AsSpan(84), EntrySize);
            BinaryPrimitives.WriteUInt32LittleEndian(sector.AsSpan(88), entriesCrc);
            BinaryPrimitives.WriteUInt32LittleEndian(sector.AsSpan(16), Crc32.Compute(sector.AsSpan(0, HeaderSize)));
            return sector;
        }

        device.Write((sectors - 1 - entrySectors) * sectorSize, entries);
        device.Write((sectors - 1) * sectorSize, Header(sectors - 1, 1, sectors - 1 - entrySectors));
        device.Write(2L * sectorSize, entries);
        device.Write(sectorSize, Header(1, sectors - 1, 2));
        device.Flush();
        device.Write(0, ProtectiveMbr(sectorSize, sectors));
        device.Flush();
    }

    /// <summary>Reads the primary table, checking its checksums and that every partition fits the disk.</summary>
    public static GuidPartitionTable Read(ByteSource disk, int sectorSize = 512) => ReadCopy(disk, sectorSize, 1);

    /// <summary>Reads the second copy, which sits in the last sector.</summary>
    public static GuidPartitionTable ReadBackup(ByteSource disk, int sectorSize = 512) =>
        ReadCopy(disk, sectorSize, disk.Length / sectorSize - 1);

    private static GuidPartitionTable ReadCopy(ByteSource disk, int sectorSize, long headerSector)
    {
        var header = disk.ReadBytes(headerSector * sectorSize, sectorSize);
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(12));
        if (!header.AsSpan(0, 8).SequenceEqual("EFI PART"u8) || headerSize < HeaderSize || headerSize > sectorSize)
        {
            throw new InvalidDataException("There is no GUID partition table.");
        }

        var expected = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(16));
        header.AsSpan(16, 4).Clear();
        var count = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(80));
        var size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(84));
        if (Crc32.Compute(header.AsSpan(0, headerSize)) != expected || count is < 1 or > 1024 || size is < EntrySize or > 1024
            || BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(24)) != headerSector)
        {
            throw new InvalidDataException("The partition table header is damaged.");
        }

        var entriesAt = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(72));
        if (entriesAt < 0 || entriesAt > disk.Length / sectorSize)
        {
            throw new InvalidDataException("The partition table points outside the disk.");
        }

        var entries = disk.ReadBytes(entriesAt * sectorSize, count * size);
        if (Crc32.Compute(entries) != BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(88)))
        {
            throw new InvalidDataException("The partition list is damaged.");
        }

        var partitions = new List<GptPartition>();
        for (var i = 0; i < count; i++)
        {
            var entry = entries.AsSpan(i * size, size);
            var type = new Guid(entry[..16]);
            if (type == Guid.Empty)
            {
                continue;
            }

            var first = BinaryPrimitives.ReadInt64LittleEndian(entry[32..]);
            var last = BinaryPrimitives.ReadInt64LittleEndian(entry[40..]);
            if (first < 1 || last < first || last >= disk.Length / sectorSize)
            {
                throw new InvalidDataException("A partition lies outside the disk.");
            }

            var name = Encoding.Unicode.GetString(entry.Slice(56, 72)).TrimEnd('\0');
            partitions.Add(new GptPartition(type, new Guid(entry.Slice(16, 16)), first, last - first + 1, name));
        }

        return new GuidPartitionTable(new Guid(header.AsSpan(56, 16)), partitions);
    }

    private byte[] BuildEntries(long firstUsable, long lastUsable)
    {
        var entries = new byte[EntrySize * EntryCount];
        var previousEnd = firstUsable - 1;
        for (var i = 0; i < Partitions.Count; i++)
        {
            var partition = Partitions[i];
            var last = partition.FirstSector + partition.SectorCount - 1;
            if (partition.FirstSector <= previousEnd || partition.SectorCount < 1 || last > lastUsable || partition.Name.Length > 36)
            {
                throw new ArgumentException($"Partition {i + 1} overlaps another one or doesn't fit the disk.");
            }

            previousEnd = last;
            var entry = entries.AsSpan(i * EntrySize, EntrySize);
            partition.Type.TryWriteBytes(entry);
            partition.Id.TryWriteBytes(entry[16..]);
            BinaryPrimitives.WriteInt64LittleEndian(entry[32..], partition.FirstSector);
            BinaryPrimitives.WriteInt64LittleEndian(entry[40..], last);
            Encoding.Unicode.GetBytes(partition.Name, entry[56..]);
        }

        return entries;
    }

    /// <summary>One MBR partition of type 0xEE over the whole disk, so old tools don't think the disk is empty.</summary>
    private static byte[] ProtectiveMbr(int sectorSize, long sectors)
    {
        var mbr = new byte[sectorSize];
        var entry = mbr.AsSpan(446);
        ReadOnlySpan<byte> start = [0x00, 0x00, 0x02, 0x00, 0xEE, 0xFF, 0xFF, 0xFF];
        start.CopyTo(entry);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], (uint)Math.Min(sectors - 1, uint.MaxValue));
        mbr[510] = 0x55;
        mbr[511] = 0xAA;
        return mbr;
    }
}
