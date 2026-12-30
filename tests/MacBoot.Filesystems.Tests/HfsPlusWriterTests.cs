using System.Security.Cryptography;
using System.Text;
using MacBoot.Core;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.TestKit;
using DiscUtilsVolume = DiscUtils.HfsPlus.HfsPlusFileSystem;

namespace MacBoot.Filesystems.Tests;

public class HfsPlusWriterTests
{
    private static readonly DateTimeOffset Modified = new(2024, 5, 17, 10, 30, 0, TimeSpan.Zero);
    private static readonly HfsPlusAttributes FileAttributes = new(0x1A4, 0, 0, Modified);
    private static readonly HfsPlusAttributes FolderAttributes = new(0x1ED, 0, 0, Modified);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4095)]
    [InlineData(4096)]
    [InlineData(4097)]
    [InlineData((4 << 20) - 1)]
    [InlineData((9 << 20) + 5)]
    public void A_file_of_any_size_reads_back_identically(int size)
    {
        var contents = TestData.Bytes(size);
        var device = Write(writer =>
        {
            writer.AddFolder("folder", FolderAttributes);
            writer.AddFile("folder/data.bin", size, new MemoryStream(contents), FileAttributes, default);
        });
        var volume = new HfsPlusVolume(device);
        var file = volume.Find("folder/data.bin");
        Assert.NotNull(file);
        Assert.Equal(size, file.Size);
        Assert.Equal(contents, volume.Open(file).ReadBytes(0, size));
    }

    [Fact]
    public void The_returned_hash_is_the_hash_of_the_contents()
    {
        var contents = TestData.Bytes(100_000);
        byte[]? hash = null;
        Write(writer => hash = writer.AddFile("x", contents.Length, new MemoryStream(contents), FileAttributes, default));
        Assert.Equal(SHA256.HashData(contents), hash);
    }

    [Fact]
    public void Attributes_links_and_boot_information_are_kept()
    {
        var device = Write(writer =>
        {
            writer.AddFolder("App.app", new HfsPlusAttributes(0x1FD, 501, 20, Modified));
            writer.AddFile("App.app/run", 3, new MemoryStream("abc"u8.ToArray()), new HfsPlusAttributes(0x9ED, 501, 20, Modified), default);
            writer.AddLink("App.app/link", "../elsewhere/näme", FileAttributes);
        });
        var volume = new HfsPlusVolume(device);
        Assert.Equal("Test Volume", volume.Name);

        var folder = volume.Find("App.app")!;
        Assert.Equal((0x41FD, 501u, 20u, Modified, true), (folder.Mode, folder.UserId, folder.GroupId, folder.Modified, folder.IsFolder));
        var file = volume.Find("App.app/run")!;
        Assert.Equal((0x89ED, 3L, Modified, false), (file.Mode, file.Size, file.Modified, file.IsLink));
        var link = volume.Find("App.app/link")!;
        Assert.True(link.IsLink);
        Assert.Equal("../elsewhere/näme", volume.ReadLink(link));

        Assert.Equal((volume.Find("System/CoreServices")!.Id, volume.Find("System/CoreServices/boot.efi")!.Id), volume.BootIds);
        Assert.Equal((3u, 3u), (volume.FileCount, volume.FolderCount));
    }

    [Fact]
    public void A_volume_without_a_startup_file_points_at_none()
    {
        var device = new MemoryDevice(8 << 20);
        using (var writer = new HfsPlusWriter(device, "Test Volume"))
        {
            writer.AddFile("boot.efi", 3, new MemoryStream("abc"u8.ToArray()), FileAttributes, default);
            writer.Finish(bootFile: null, default);
        }

        Assert.Equal((0u, 0u), new HfsPlusVolume(device).BootIds);
    }

    [Fact]
    public void A_startup_file_that_was_never_added_is_a_mistake()
    {
        using var writer = NewWriter(new MemoryDevice(8 << 20));
        Assert.Throws<InvalidDataException>(() => writer.Finish("System/CoreServices/other.efi", default));
        Assert.Throws<InvalidDataException>(() => writer.Finish("Elsewhere/boot.efi", default));
    }

    [Fact]
    public void Lookups_ignore_case_like_a_Mac_does()
    {
        var volume = new HfsPlusVolume(Write(writer =>
        {
            writer.AddFolder("Install macOS Ünïcode.app", FolderAttributes);
            writer.AddFolder("Install macOS Ünïcode.app/Contents", FolderAttributes);
            writer.AddFile("Install macOS Ünïcode.app/Contents/Info.plist", 1, new MemoryStream([1]), FileAttributes, default);
        }));
        Assert.NotNull(volume.Find("INSTALL MACOS ÜNÏCODE.APP/contents/info.PLIST"));
        Assert.Null(volume.Find("Install macOS Ünïcode.app/Contents/Info.plis"));
        Assert.Null(volume.Find("Install macOS Ünïcode.app/Contents/Info.plist/x"));
    }

    [Fact]
    public void Two_names_a_Mac_cannot_tell_apart_are_refused() => Assert.Throws<InvalidDataException>(() => Write(writer =>
    {
        writer.AddFile("Readme", 0, Stream.Null, FileAttributes, default);
        writer.AddFile("README", 0, Stream.Null, FileAttributes, default);
    }));

    [Fact]
    public void Everything_needs_a_folder_that_already_exists()
    {
        using var writer = NewWriter(new MemoryDevice(8 << 20));
        Assert.Throws<InvalidDataException>(() => writer.AddFile("missing/file", 0, Stream.Null, FileAttributes, default));
        Assert.Throws<InvalidDataException>(() => writer.AddFolder("System", FolderAttributes));
    }

    [Fact]
    public void A_volume_with_an_icon_file_is_marked_to_show_it()
    {
        var plain = new HfsPlusVolume(Write(_ => { }));
        var icon = new HfsPlusVolume(Write(writer => writer.AddFile(".VolumeIcon.icns", 1, new MemoryStream([1]), FileAttributes, default)));
        Assert.Equal((0, 0x0400), (plain.Find(string.Empty)!.FinderFlags, icon.Find(string.Empty)!.FinderFlags));
    }

    [Fact]
    public void Thousands_of_files_stay_findable_and_in_order()
    {
        var names = Enumerable.Range(0, 5000).Select(i => $"file {i * 7919 % 5000:D5} {new string('x', i % 90)}").ToList();
        var device = Write(writer =>
        {
            writer.AddFolder("many", FolderAttributes);
            names.ForEach(name => writer.AddFile($"many/{name}", 4, new MemoryStream(Encoding.ASCII.GetBytes(name[5..9])), FileAttributes, default));
        });
        var volume = new HfsPlusVolume(device);
        var listed = volume.List(volume.Find("many")!).Select(entry => entry.Name).ToList();
        Assert.Equal(names.Order(StringComparer.Ordinal), listed);
        Assert.All(names, name => Assert.Equal(Encoding.ASCII.GetBytes(name[5..9]), volume.Open(volume.Find($"many/{name}")!).ReadBytes(0, 4)));
        Assert.Equal(5000 + 4, volume.Walk(volume.Find(string.Empty)!).Count());
        volume.CheckIndexes();
    }

    [Fact]
    public void A_full_check_notices_damage_to_the_structure_of_a_large_index()
    {
        var device = Write(writer =>
        {
            writer.AddFolder("many", FolderAttributes);
            for (var i = 0; i < 3000; i++)
            {
                writer.AddFile($"many/{i} {new string('x', i % 60)}", 0, Stream.Null, FileAttributes, default);
            }
        });
        const int NodeSize = 8192;
        var catalog = new HfsPlusVolume(device).IndexBlocks().ElementAt(2);
        var (start, nodes) = ((long)catalog.Start * 4096, catalog.Count * 4096 / NodeSize);
        Assert.True(nodes > 100);
        for (uint node = 0; node < nodes; node++)
        {
            // Links, kind, height and record count at the start of a node; positions of its records at the end.
            var used = device.ReadBytes(start + (long)node * NodeSize + 10, 2)[1] != 0;
            foreach (var inside in used ? new[] { 3, 7, 8, 9, 11, NodeSize - 1, NodeSize - 3 } : [3, 700, NodeSize - 1])
            {
                var offset = start + (long)node * NodeSize + inside;
                device.Corrupt(offset, 0x02);
                Assert.True(Record.Exception(() => new HfsPlusVolume(device).CheckIndexes()) is InvalidDataException, $"Damage at byte {inside} of node {node} wasn't noticed.");
                device.Corrupt(offset, 0x02);
            }
        }

        new HfsPlusVolume(device).CheckIndexes();
    }

    [Fact]
    public void Any_damaged_header_field_gives_a_clean_error()
    {
        var device = Write(writer => writer.AddFile("file", 5000, new MemoryStream(new byte[5000]), FileAttributes, default));
        for (var offset = 1024; offset < 1536; offset++)
        {
            foreach (var flip in new byte[] { 0x01, 0x80, 0xFF })
            {
                device.Corrupt(offset, flip);
                var error = Record.Exception(() =>
                {
                    var volume = new HfsPlusVolume(device);
                    volume.CheckIndexes();
                    _ = volume.Walk(volume.Find(string.Empty)!).Count();
                });
                device.Corrupt(offset, flip);
                Assert.True(error is null or InvalidDataException or EndOfStreamException, $"Byte {offset}: {error}");
            }
        }
    }

    [Fact]
    public void An_independent_reader_sees_the_same_volume()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["Install macOS Test.app/Contents/Info.plist"] = TestData.Bytes(700, 1),
            ["Install macOS Test.app/Contents/SharedSupport/Big.dmg"] = TestData.Bytes(6_000_000, 2),
            ["Install macOS Test.app/Contents/Resources/ja.lproj/日本語.strings"] = TestData.Bytes(5000, 3),
            [".hidden"] = TestData.Bytes(1, 4),
        };
        var device = Write(writer =>
        {
            foreach (var folder in new[] { "", "/Contents", "/Contents/SharedSupport", "/Contents/Resources", "/Contents/Resources/ja.lproj" })
            {
                writer.AddFolder("Install macOS Test.app" + folder, FolderAttributes);
            }

            foreach (var (path, contents) in files)
            {
                writer.AddFile(path, contents.Length, new MemoryStream(contents), FileAttributes, default);
            }
        });

        using var volume = new DiscUtilsVolume(device.OpenStream());
        Assert.Equal("Test Volume", volume.VolumeLabel);
        foreach (var (path, contents) in files)
        {
            using var stream = volume.OpenFile(path.Normalize(NormalizationForm.FormD).Replace('/', '\\'), FileMode.Open, FileAccess.Read);
            var read = new byte[contents.Length];
            stream.ReadExactly(read);
            Assert.Equal(contents, read);
        }
    }

    [Fact]
    public void The_header_is_written_last_so_an_interrupted_volume_never_looks_finished()
    {
        var device = new MemoryDevice(64 << 20);
        using (var writer = NewWriter(device))
        {
            writer.AddFile("a", 10_000_000, new MemoryStream(TestData.Bytes(10_000_000)), FileAttributes, default);
        }

        Assert.Throws<InvalidDataException>(() => new HfsPlusVolume(device));
        Assert.Equal((0L, 4096), Write(_ => { }).Writes.Last());
    }

    [Fact]
    public void A_volume_that_is_too_small_is_reported_before_the_file_is_written()
    {
        var device = new MemoryDevice(8 << 20);
        using var writer = NewWriter(device);
        var error = Assert.Throws<MacBootException>(() => writer.AddFile("big", 9 << 20, Stream.Null, FileAttributes, default));
        Assert.Equal("drive-too-small", error.Problem.Code);
        Assert.Empty(device.Writes);
    }

    [Fact]
    public void Contents_of_the_wrong_length_are_refused()
    {
        using var writer = NewWriter(new MemoryDevice(8 << 20));
        Assert.Throws<EndOfStreamException>(() => writer.AddFile("short", 10, new MemoryStream(new byte[9]), FileAttributes, default));
        Assert.Throws<InvalidDataException>(() => writer.AddFile("long", 10, new MemoryStream(new byte[11]), FileAttributes, default));
    }

    [Fact]
    public void A_failing_drive_stops_the_writer()
    {
        var device = new MemoryDevice(256 << 20) { BeforeWrite = written => _ = written > 20 << 20 ? throw new IOException("unplugged") : 0 };
        using var writer = NewWriter(device);
        Assert.Throws<IOException>(() => writer.AddFile("big", 100 << 20, new MemoryStream(new byte[100 << 20]), FileAttributes, default));
    }

    [Fact]
    public void Cancelling_stops_the_writer()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        using var writer = NewWriter(new MemoryDevice(8 << 20));
        Assert.Throws<OperationCanceledException>(() => writer.AddFile("x", 1, new MemoryStream([1]), FileAttributes, cancel.Token));
    }

    [Theory]
    [InlineData(32_000_000_000L / 4096 * 4096)]
    [InlineData(2_000_000_000_000L / 4096 * 4096)]
    public void Large_drives_work(long size)
    {
        var device = Write(_ => { }, size);
        var volume = new HfsPlusVolume(device);
        Assert.Equal(size / 4096, volume.TotalBlocks);
        Assert.NotNull(volume.Find("System/CoreServices/boot.efi"));
    }

    [Fact]
    public void Damaged_volumes_never_hang_or_crash_the_reader()
    {
        // Rule 4.5: treat contents as hostile. Damage the indexes in thousands of ways; only clean refusals are allowed.
        var device = Write(writer =>
        {
            for (var i = 0; i < 10; i++)
            {
                writer.AddFolder($"folder {i}", FolderAttributes);
            }

            for (var i = 0; i < 300; i++)
            {
                writer.AddFile($"folder {i % 10}/file {i}", 100, new MemoryStream(TestData.Bytes(100, i)), FileAttributes, default);
            }
        });
        var image = device.ReadBytes(0, 8 << 20);
        var random = new Random(42);
        var refused = 0;
        for (var round = 0; round < 1500; round++)
        {
            var damaged = (byte[])image.Clone();
            for (var hits = random.Next(1, 6); hits > 0; hits--)
            {
                damaged[round % 3 == 0 ? random.Next(1024, 1536) : random.Next(300 * 4096, 500 * 4096)] = (byte)random.Next(256);
            }

            try
            {
                var volume = new HfsPlusVolume(new BytesSource(damaged));
                foreach (var (_, entry) in volume.Walk(volume.Find(string.Empty)!))
                {
                    if (!entry.IsFolder)
                    {
                        volume.Open(entry);
                    }
                }
            }
            catch (Exception error) when (error is InvalidDataException or EndOfStreamException)
            {
                refused++;
            }
        }

        Assert.InRange(refused, 100, 1500);
    }

    private static MemoryDevice Write(Action<HfsPlusWriter> fill, long size = 128 << 20)
    {
        var device = new MemoryDevice(size);
        using var writer = NewWriter(device);
        fill(writer);
        writer.AddFolder("System/CoreServices", FolderAttributes);
        writer.AddFile("System/CoreServices/boot.efi", 5, new MemoryStream([1, 2, 3, 4, 5]), FileAttributes, default);
        writer.Finish("System/CoreServices/boot.efi", default);
        return device;
    }

    private static HfsPlusWriter NewWriter(MemoryDevice device)
    {
        var writer = new HfsPlusWriter(device, "Test Volume");
        writer.AddFolder("System", FolderAttributes);
        return writer;
    }
}
