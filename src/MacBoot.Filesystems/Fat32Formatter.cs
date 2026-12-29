using System.Buffers.Binary;
using System.Text;
using MacBoot.Core;

namespace MacBoot.Filesystems;

/// <summary>
/// Creates an empty FAT32 volume, used for the EFI system partition that Apple's Disk Utility also puts on every drive
/// it prepares. Layout from Microsoft's "FAT32 File System Specification", version 1.03.
/// </summary>
public static class Fat32Formatter
{
    /// <summary>With fewer clusters than this, the specification says the volume isn't FAT32.</summary>
    public const int MinimumClusters = 65525;
    private const int ReservedSectors = 32;
    private const int FatCount = 2;
    private const uint EndOfChain = 0x0FFFFFFF;

    /// <param name="label">At most 11 characters, in capitals.</param>
    public static void Format(BlockDevice volume, string label, uint serial, CancellationToken cancel)
    {
        var sectorSize = volume.SectorSize;
        var sectors = volume.Length / sectorSize;
        var entriesPerSector = sectorSize / 4;

        // One sector per cluster. Each FAT sector describes "entriesPerSector" clusters, and there are two FATs.
        var fatSectors = (sectors - ReservedSectors + 2 + entriesPerSector + FatCount - 1) / (entriesPerSector + FatCount);
        var clusters = sectors - ReservedSectors - FatCount * fatSectors;
        if (clusters < MinimumClusters || sectors > uint.MaxValue || label.Length is 0 or > 11)
        {
            throw new ArgumentException("This size can't hold a FAT32 volume.", nameof(volume));
        }

        var name = Encoding.ASCII.GetBytes(label.PadRight(11));
        volume.WriteZeros(0, (ReservedSectors + FatCount * fatSectors + 1) * sectorSize, cancel);

        var root = new byte[sectorSize];
        name.CopyTo(root, 0);
        root[11] = 0x08; // this entry is the volume's label
        volume.Write((ReservedSectors + FatCount * fatSectors) * sectorSize, root);

        var fat = new byte[sectorSize];
        BinaryPrimitives.WriteUInt32LittleEndian(fat, 0x0FFFFFF8);
        BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(4), EndOfChain);
        BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(8), EndOfChain); // the root folder: one cluster
        volume.Write((long)ReservedSectors * sectorSize, fat);
        volume.Write((ReservedSectors + fatSectors) * sectorSize, fat);

        // Sectors 6 and 7 hold a copy of sectors 0 and 1.
        var info = FreeSpaceSector(sectorSize, (uint)(clusters - 1));
        var boot = BootSector(sectorSize, (uint)sectors, (uint)fatSectors, serial, name);
        volume.Write(7L * sectorSize, info);
        volume.Write(6L * sectorSize, boot);
        volume.Write(sectorSize, info);
        volume.Write(0, boot);
    }

    private static byte[] BootSector(int sectorSize, uint sectors, uint fatSectors, uint serial, byte[] label)
    {
        var boot = new byte[sectorSize];
        ReadOnlySpan<byte> jump = [0xEB, 0x58, 0x90];
        jump.CopyTo(boot);
        "MSWIN4.1"u8.CopyTo(boot.AsSpan(3)); // the value the specification recommends for compatibility
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(11), (ushort)sectorSize);
        boot[13] = 1; // sectors per cluster
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(14), ReservedSectors);
        boot[16] = FatCount;
        boot[21] = 0xF8; // fixed media
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(24), 63);
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(26), 255);
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(32), sectors);
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(36), fatSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(44), 2); // first cluster of the root folder
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(48), 1); // sector with the free space count
        BinaryPrimitives.WriteUInt16LittleEndian(boot.AsSpan(50), 6); // sector with the copy of this one
        boot[64] = 0x80;
        boot[66] = 0x29;
        BinaryPrimitives.WriteUInt32LittleEndian(boot.AsSpan(67), serial);
        label.CopyTo(boot, 71);
        "FAT32   "u8.CopyTo(boot.AsSpan(82));
        boot[510] = 0x55;
        boot[511] = 0xAA;
        return boot;
    }

    private static byte[] FreeSpaceSector(int sectorSize, uint freeClusters)
    {
        var info = new byte[sectorSize];
        BinaryPrimitives.WriteUInt32LittleEndian(info, 0x41615252);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(484), 0x61417272);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(488), freeClusters);
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(492), 3); // where to start looking for a free cluster
        BinaryPrimitives.WriteUInt32LittleEndian(info.AsSpan(508), 0xAA550000);
        return info;
    }
}
