using System.Buffers.Binary;
using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Filesystems;
using MacBoot.Filesystems.HfsPlus;

namespace MacBoot.Verification;

/// <summary>
/// Reads a finished installer drive back and compares all of it with what was meant to be written. It finds files the
/// way a Mac does, from the partition table down, and never asks the writer where it put something. It proves that the
/// drive holds the right data. It can't prove that a Mac starts from it.
/// </summary>
public static class MediaVerifier
{
    /// <exception cref="MacBootException">The drive's contents are wrong.</exception>
    public static void Verify(BlockDevice device, MediaRecord expected, IProgress<long>? progress, CancellationToken cancel)
    {
        try
        {
            var (system, main) = CheckPartitions(device);
            CheckSystemPartition(system);
            var volume = new HfsPlusVolume(main);
            volume.CheckIndexes();
            var entries = volume.Walk(volume.Find(string.Empty)!).ToList();
            CheckVolume(volume, main, entries);
            Expect(volume.Name == HfsPlusNames.FromStored(HfsPlusNames.ToStored(expected.VolumeName)), "The volume has the wrong name.");
            Expect(entries.Count == expected.Items.Count, $"The volume holds {entries.Count} items instead of {expected.Items.Count}.");
            Expect(volume.BootIds == (volume.Find(expected.BootFolder)?.Id ?? 0, volume.Find($"{expected.BootFolder}/{expected.BootFile}")?.Id ?? 0),
                "The volume doesn't point at its startup file.");
            CheckContents(volume, expected.Items, progress, cancel);
        }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
        {
            throw new MacBootException(Problems.VerificationFailed, error);
        }
    }

    private static (BlockDevice System, BlockDevice Main) CheckPartitions(BlockDevice device)
    {
        // The first sector says that the whole drive uses a GUID partition table. Without it, nobody reads that table.
        var first = device.ReadBytes(0, 512).AsSpan();
        Expect(first[446..458].SequenceEqual((ReadOnlySpan<byte>)[0, 0, 2, 0, 0xEE, 0xFF, 0xFF, 0xFF, 1, 0, 0, 0])
            && BinaryPrimitives.ReadUInt32LittleEndian(first[458..]) == Math.Min(device.Length / device.SectorSize - 1, uint.MaxValue)
            && !first[462..510].ContainsAnyExcept((byte)0) && first[510] == 0x55 && first[511] == 0xAA, "The first sector is damaged.");
        var table = GuidPartitionTable.Read(device, device.SectorSize);
        var copy = GuidPartitionTable.ReadBackup(device, device.SectorSize);
        Expect(table.DiskId == copy.DiskId && table.Partitions.SequenceEqual(copy.Partitions), "The two partition tables differ.");
        Expect(table.Partitions.Select(partition => partition.Type).SequenceEqual([PartitionTypes.EfiSystem, PartitionTypes.AppleHfsPlus]),
            "The drive has the wrong partitions.");
        BlockDevice Open(GptPartition partition) => device.Region(partition.FirstSector * device.SectorSize, partition.SectorCount * device.SectorSize);
        return (Open(table.Partitions[0]), Open(table.Partitions[1]));
    }

    /// <summary>Checks that the EFI partition is a complete, empty FAT32 volume.</summary>
    private static void CheckSystemPartition(BlockDevice partition)
    {
        const string Damaged = "The EFI partition is damaged.";
        var size = partition.SectorSize;
        var start = partition.ReadBytes(0, 8 * size).AsSpan();
        Expect(start.Slice(82, 8).SequenceEqual("FAT32   "u8) && start[510] == 0x55 && start[511] == 0xAA, "The EFI partition isn't formatted.");
        Expect(start[..size].SequenceEqual(start.Slice(6 * size, size)) && start.Slice(size, size).SequenceEqual(start.Slice(7 * size, size)), Damaged);

        var reserved = BinaryPrimitives.ReadUInt16LittleEndian(start[14..]);
        var sectors = BinaryPrimitives.ReadUInt32LittleEndian(start[32..]);
        long fatSectors = BinaryPrimitives.ReadUInt32LittleEndian(start[36..]);
        var clusters = sectors - reserved - 2 * fatSectors;
        Expect(BinaryPrimitives.ReadUInt16LittleEndian(start[11..]) == size && start[13] == 1 && start[16] == 2 && sectors == partition.Length / size
            && clusters is >= Fat32Formatter.MinimumClusters and < 1 << 28 && (clusters + 2) * 4 <= fatSectors * size
            && BinaryPrimitives.ReadUInt32LittleEndian(start[(size + 488)..]) == clusters - 1, Damaged);

        // Three entries are taken: two fixed ones and the root folder, which holds nothing but the volume's name.
        var fat = partition.ReadBytes(reserved * size, (int)fatSectors * size).AsSpan();
        var root = partition.ReadBytes((reserved + 2 * fatSectors) * size, size).AsSpan();
        Expect(fat.SequenceEqual(partition.ReadBytes((reserved + fatSectors) * size, fat.Length))
            && fat[..12].SequenceEqual((ReadOnlySpan<byte>)[0xF8, 0xFF, 0xFF, 0x0F, 0xFF, 0xFF, 0xFF, 0x0F, 0xFF, 0xFF, 0xFF, 0x0F])
            && !fat[12..].ContainsAnyExcept((byte)0), Damaged);
        Expect(root[..11].SequenceEqual(start.Slice(71, 11)) && root[11] == 0x08 && !root[12..].ContainsAnyExcept((byte)0), Damaged);
    }

    /// <summary>Checks that the volume's own bookkeeping agrees with itself, like fsck does.</summary>
    private static void CheckVolume(HfsPlusVolume volume, ByteSource raw, List<(string Path, HfsPlusEntry Entry)> entries)
    {
        Expect(raw.ReadBytes(1024, 512).AsSpan().SequenceEqual(raw.ReadBytes(raw.Length - 1024, 512)), "The two volume headers differ.");
        var folders = entries.Count(item => item.Entry.IsFolder);
        Expect(volume.FolderCount == folders && volume.FileCount == entries.Count - folders, "The volume's file count is wrong.");

        var children = entries.ToLookup(item => item.Entry.ParentId);
        foreach (var entry in entries.Select(item => item.Entry).Append(volume.Find(string.Empty)!))
        {
            Expect(volume.FindById(entry.Id) == (entry.ParentId, entry.Name), $"\"{entry.Name}\" is filed in the wrong place.");
            Expect(!entry.IsFolder || entry.ChildCount == children[entry.Id].Count(), $"The folder \"{entry.Name}\" has the wrong item count.");
        }

        // Every block must belong to at most one thing, and the map of used blocks must say exactly that.
        var used = entries.SelectMany(item => volume.BlocksOf(item.Entry)).Concat(volume.IndexBlocks())
            .Append((Start: 0u, Count: 1u)).Append((Start: volume.TotalBlocks - 1, Count: 1u)).OrderBy(run => run.Start).ToList();
        for (var i = 1; i < used.Count; i++)
        {
            Expect((long)used[i - 1].Start + used[i - 1].Count <= used[i].Start, "Two files share the same place on the drive.");
        }

        Expect(volume.FreeBlocks == volume.TotalBlocks - used.Sum(run => (long)run.Count), "The volume's free space is wrong.");
        using var map = volume.OpenAllocationMap();
        Expect(map.Length * 8 >= volume.TotalBlocks, "The volume's map of used space is too short.");
        Expect(map.ReadBytes(0, checked((int)map.Length)).AsSpan().SequenceEqual(DrawMap(used, (int)map.Length)), "The volume's map of used space is wrong.");
    }

    /// <summary>One bit per block, highest bit first; a set bit means the block is in use.</summary>
    private static byte[] DrawMap(List<(uint Start, uint Count)> used, int size)
    {
        var map = new byte[size];
        foreach (var (start, count) in used)
        {
            var (block, end) = (start, (long)start + count);
            for (long next = block; next < end;)
            {
                if (next % 8 == 0 && end - next >= 8)
                {
                    var whole = (end - next) / 8;
                    map.AsSpan((int)(next / 8), (int)whole).Fill(0xFF);
                    next += whole * 8;
                }
                else
                {
                    map[next / 8] |= (byte)(0x80 >> (int)(next % 8));
                    next++;
                }
            }
        }

        return map;
    }

    private static void CheckContents(HfsPlusVolume volume, IReadOnlyList<RecordedItem> items, IProgress<long>? progress, CancellationToken cancel)
    {
        var (current, next) = (new byte[4 << 20], new byte[4 << 20]);
        long total = 0;
        foreach (var item in items)
        {
            cancel.ThrowIfCancellationRequested();
            var entry = volume.Find(item.Path) ?? throw new InvalidDataException($"\"{item.Path}\" is missing.");
            Expect((entry.Mode, entry.UserId, entry.GroupId, entry.Modified) == (item.Mode, item.UserId, item.GroupId, item.Modified),
                $"\"{item.Path}\" has the wrong permissions or date.");
            Expect(entry.Size == item.Size, $"\"{item.Path}\" has the wrong size.");
            Expect(entry.IsLink == item.Target is not null && (!entry.IsLink || volume.ReadLink(entry) == item.Target), $"\"{item.Path}\" points to the wrong place.");
            if (item.Sha256 is null)
            {
                continue;
            }

            using var file = volume.Open(entry);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var length = Read(file, 0, current);
            for (long position = 0; length > 0;)
            {
                cancel.ThrowIfCancellationRequested();
                var (following, buffer) = (position + length, next);
                var read = Task.Run(() => Read(file, following, buffer), CancellationToken.None);
                hash.AppendData(current, 0, length);
                position = following;
                progress?.Report(total += length);
                length = read.GetAwaiter().GetResult();
                (current, next) = (next, current);
            }

            Expect(Convert.ToHexString(hash.GetHashAndReset()) == item.Sha256, $"\"{item.Path}\" has the wrong contents.");
        }
    }

    private static int Read(ByteSource file, long offset, byte[] buffer)
    {
        var count = (int)Math.Min(buffer.Length, file.Length - offset);
        file.ReadExactly(offset, buffer.AsSpan(0, count));
        return count;
    }

    private static void Expect(bool condition, string problem)
    {
        if (!condition)
        {
            throw new InvalidDataException(problem);
        }
    }
}
