using DiscUtils.Fat;
using MacBoot.Core;
using MacBoot.TestKit;
using DiscUtilsTable = DiscUtils.Partitions.GuidPartitionTable;

namespace MacBoot.Filesystems.Tests;

public class PartitionTests
{
    /// <summary>65,525 clusters of one sector, 32 reserved sectors, and two FATs of 512 sectors.</summary>
    private const int SmallestFat32 = (65525 + 32 + 2 * 512) * 512;

    private static readonly Guid DiskId = new("11111111-2222-3333-4444-555555555555");

    [Theory]
    [InlineData(32_010_928_128, 512)]
    [InlineData(32_010_928_128, 4096)]
    [InlineData(3_000_000_000_512, 512)]
    public void Both_copies_of_the_table_read_back(long size, int sectorSize)
    {
        var device = new MemoryDevice(size / sectorSize * sectorSize, sectorSize);
        var table = Table(device);
        table.Write(device);
        foreach (var read in new[] { GuidPartitionTable.Read(device, sectorSize), GuidPartitionTable.ReadBackup(device, sectorSize) })
        {
            Assert.Equal(DiskId, read.DiskId);
            Assert.Equal(table.Partitions, read.Partitions);
        }
    }

    [Fact]
    public void An_independent_reader_sees_the_same_partitions()
    {
        var device = new MemoryDevice(32_010_928_128);
        var table = Table(device);
        table.Write(device);
        var read = new DiscUtilsTable(device.OpenStream(), DiscUtils.Geometry.FromCapacity(device.Length));
        Assert.Equal(DiskId, read.DiskGuid);
        Assert.Equal(table.Partitions.Select(partition => (partition.Type, partition.FirstSector, partition.SectorCount)),
            read.Partitions.Select(partition => (partition.GuidType, partition.FirstSector, partition.SectorCount)));
    }

    [Fact]
    public void The_protective_record_comes_last()
    {
        var device = new MemoryDevice(1 << 30);
        Table(device).Write(device);
        Assert.Equal(0, device.Writes.Last().Offset);
        var sector = device.ReadBytes(0, 512);
        Assert.Equal((0xEE, 0x55, 0xAA), (sector[450], sector[510], sector[511]));
    }

    [Fact]
    public void Overlapping_partitions_are_refused()
    {
        var device = new MemoryDevice(1 << 30);
        var partitions = new[] { new GptPartition(PartitionTypes.EfiSystem, Guid.NewGuid(), 2048, 4096, "a"), new GptPartition(PartitionTypes.AppleHfsPlus, Guid.NewGuid(), 4096, 4096, "b") };
        Assert.Throws<ArgumentException>(() => new GuidPartitionTable(DiskId, partitions).Write(device));
        Assert.Empty(device.Writes);
    }

    [Theory]
    [InlineData(512 + 40)]
    [InlineData(1024 + 32)]
    public void A_damaged_table_is_refused(long offset)
    {
        var device = new MemoryDevice(1 << 30);
        Table(device).Write(device);
        device.Corrupt(offset);
        Assert.Throws<InvalidDataException>(() => GuidPartitionTable.Read(device));
        Assert.Equal(2, GuidPartitionTable.ReadBackup(device).Partitions.Count);
    }

    [Theory]
    [InlineData(200 << 20, 512)]
    [InlineData(300 << 20, 4096)]
    [InlineData(SmallestFat32, 512)]
    public void An_independent_reader_accepts_the_FAT32_volume(int size, int sectorSize)
    {
        var device = new MemoryDevice(size, sectorSize);
        Fat32Formatter.Format(device, "EFI", 0x12345678, default);
        using var volume = new FatFileSystem(device.OpenStream());
        Assert.Equal(FatType.Fat32, volume.FatVariant);
        Assert.Equal("EFI", volume.VolumeLabel);
        Assert.Empty(volume.GetFileSystemEntries(string.Empty));
        Assert.True(volume.TotalClusterCount() >= Fat32Formatter.MinimumClusters);
    }

    [Fact]
    public void A_partition_too_small_for_FAT32_is_refused() =>
        Assert.Throws<ArgumentException>(() => Fat32Formatter.Format(new MemoryDevice(SmallestFat32 - 512), "EFI", 1, default));

    [Fact]
    public void Writes_cannot_leave_their_partition()
    {
        var device = new MemoryDevice(1 << 20);
        var region = device.Region(4096, 8192);
        region.Write(8192 - 512, new byte[512]);
        Assert.Throws<ArgumentOutOfRangeException>(() => region.Write(8192, new byte[512]));
        Assert.Throws<ArgumentOutOfRangeException>(() => region.Write(8192 - 512, new byte[1024]));
        Assert.Throws<ArgumentOutOfRangeException>(() => region.Write(-512, new byte[512]));
        Assert.Throws<ArgumentException>(() => region.Write(100, new byte[512]));
    }

    private static GuidPartitionTable Table(BlockDevice device)
    {
        var first = (1L << 20) / device.SectorSize;
        var efi = (300L << 20) / device.SectorSize;
        var rest = device.Length / device.SectorSize - first - efi - GuidPartitionTable.ReservedSectors(device.SectorSize);
        return new GuidPartitionTable(DiskId,
        [
            new GptPartition(PartitionTypes.EfiSystem, new Guid("aaaaaaaa-0000-0000-0000-000000000001"), first, efi, "EFI System Partition"),
            new GptPartition(PartitionTypes.AppleHfsPlus, new Guid("aaaaaaaa-0000-0000-0000-000000000002"), first + efi, rest, "Install macOS"),
        ]);
    }
}

internal static class FatExtensions
{
    public static long TotalClusterCount(this FatFileSystem volume) =>
        (volume.TotalSectors - volume.ReservedSectorCount - volume.FatCount * volume.FatSize) / volume.SectorsPerCluster;
}
