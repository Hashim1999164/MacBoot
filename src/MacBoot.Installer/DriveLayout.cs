using MacBoot.Core;
using MacBoot.Filesystems;

namespace MacBoot.Installer;

/// <summary>
/// How a drive is divided: a small EFI system partition, as Apple's Disk Utility makes on every drive, and an HFS+
/// partition over the rest. Everything starts on a whole mebibyte, which suits every flash drive.
/// </summary>
public sealed record DriveLayout(GptPartition System, GptPartition Main)
{
    private const long Mebibyte = 1 << 20;

    /// <summary>The space everything except the files themselves needs, with some to spare.</summary>
    public const long Overhead = 400 * Mebibyte;

    public static DriveLayout For(BlockDevice device)
    {
        // FAT32 needs 65,525 clusters, and a cluster can't be smaller than a sector: 200 MB is enough for 512-byte
        // sectors but not for 4096-byte ones.
        var systemSize = device.SectorSize == 512 ? 200 * Mebibyte : 300 * Mebibyte;
        var mainStart = Mebibyte + systemSize;
        var mainEnd = (device.Length - GuidPartitionTable.ReservedSectors(device.SectorSize) * device.SectorSize) / Mebibyte * Mebibyte;
        if (mainEnd - mainStart < 16 * Mebibyte)
        {
            throw new MacBootException(Problems.DriveTooSmall(Overhead, device.Length));
        }

        GptPartition Partition(Guid type, long start, long end, string name) =>
            new(type, Guid.NewGuid(), start / device.SectorSize, (end - start) / device.SectorSize, name);

        return new DriveLayout(
            Partition(PartitionTypes.EfiSystem, Mebibyte, mainStart, "EFI System Partition"),
            Partition(PartitionTypes.AppleHfsPlus, mainStart, mainEnd, "Install macOS"));
    }
}
