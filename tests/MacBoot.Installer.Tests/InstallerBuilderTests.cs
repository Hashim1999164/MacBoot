using System.Buffers.Binary;
using System.Text;
using DiscUtils.HfsPlus;
using DiscUtils.Streams;
using MacBoot.Core;
using MacBoot.Filesystems;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.TestKit;

namespace MacBoot.Installer.Tests;

/// <summary>Builds complete installer drives in memory, from a small package made for the purpose.</summary>
public class InstallerBuilderTests
{
    private const long DriveSize = 1L << 30;
    private const string App = "Install macOS Test.app";
    private const string PackageCopy = App + "/Contents/SharedSupport/SharedSupport.dmg";

    [Theory]
    [InlineData("macOS 11", 512)]
    [InlineData("macOS 12", 512)]
    [InlineData("macOS 12", 4096)]
    [InlineData("macOS 27", 512)]
    [InlineData("macOS 27", 4096)]
    [InlineData("a macOS that MacBoot doesn't know", 512)]
    public void A_drive_is_written_and_passes_verification(string version, int sectorSize)
    {
        using var package = SyntheticInstaller.Open(Like(version).Build());
        var progress = new Recorder();
        var builder = new InstallerBuilder(package, progress);
        var estimate = builder.RequiredSize;
        var device = new MemoryDevice(DriveSize, sectorSize);

        builder.Prepare(default);
        Assert.InRange(builder.RequiredSize, estimate - (2 << 20), estimate + (2 << 20));
        builder.Write(device, default);
        builder.Verify(device, default);

        Assert.Equal([BuildStage.CheckingInstaller, BuildStage.PreparingDrive, BuildStage.WritingFiles, BuildStage.VerifyingDrive], progress.Reports.Select(report => report.Stage).Distinct());
        foreach (var stage in progress.Reports.GroupBy(report => report.Stage))
        {
            Assert.Equal(stage.Order(Comparer<BuildProgress>.Create((a, b) => a.Done.CompareTo(b.Done))), stage);
            Assert.Equal(stage.Last().Total, stage.Last().Done);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_drive_holds_what_a_Mac_needs_to_start(bool wrapped)
    {
        var installer = new SyntheticInstaller(wrapped);
        var bytes = installer.Build();
        var device = Build(bytes);

        // Read with somebody else's code, so that a misunderstanding in ours can't hide itself.
        using var volume = new HfsPlusFileSystem(OpenMainPartition(device));
        Assert.Equal("Install macOS Test", volume.VolumeLabel);
        const string Boot = "System/Library/CoreServices/";
        const string Kernel = "System/Library/KernelCollections/BootKernelExtensions.kc";
        const string TrustCache = "Firmware/BaseSystem.dmg.x86.trustcache";
        var signed = new[] { Boot + "boot.efi", Boot + "bootbase.efi", Kernel, TrustCache };
        string[] expected =
        [
            ".IAPhysicalMedia", ".VolumeIcon.icns", "BaseSystem/BaseSystem.chunklist", "BaseSystem/BaseSystem.dmg",
            "Library/Preferences/SystemConfiguration/com.apple.Boot.plist", Boot + "PlatformSupport.plist", Boot + "SystemVersion.plist",
            .. signed, .. signed.SelectMany(path => new[] { path + ".j137ap.im4m", path + ".x86legacyap.im4m" }),
            App + "/Contents/Info.plist", App + "/Contents/MacOS/InstallAssistant", App + "/Contents/Resources/InstallAssistant.icns",
            App + "/Contents/Resources/Empty", App + "/Contents/Resources/Current", PackageCopy,
        ];
        var found = volume.GetFiles("", "*", SearchOption.AllDirectories).Select(path => path.Replace('\\', '/').TrimStart('/'));
        Assert.Equal(expected.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));

        byte[] Read(string path)
        {
            using var file = volume.OpenFile(path.Replace('/', '\\'), FileMode.Open, FileAccess.Read);
            var contents = new byte[file.Length];
            file.ReadExactly(contents);
            return contents;
        }

        Assert.True(Read(PackageCopy).AsSpan().SequenceEqual(bytes));
        Assert.True(Read("BaseSystem/BaseSystem.dmg").AsSpan().SequenceEqual(installer.BaseSystem));
        const string Source = "AssetData/boot/";
        Assert.Equal(installer.Assets[Source + "Firmware/System/Library/CoreServices/bootbase.efi"], Read(Boot + "boot.efi"));
        Assert.Equal(installer.Assets[Source + Kernel], Read(Kernel));
        Assert.Equal(installer.Assets[Source + TrustCache], Read(TrustCache));
        Assert.Equal(installer.Assets[Source + "Firmware/Manifests/InstallerBoot/" + Kernel + ".j137ap.im4m"], Read(Kernel + ".j137ap.im4m"));

        var startup = PropertyList.ReadDictionary(Read("Library/Preferences/SystemConfiguration/com.apple.Boot.plist"));
        Assert.Equal("root-dmg=file:///BaseSystem/BaseSystem.dmg", startup["Kernel Flags"]);
        var marker = PropertyList.ReadDictionary(Read(".IAPhysicalMedia"));
        Assert.Equal((App, "11.7.11", "20G1443"), (marker["AppName"], marker["ProductVersion"], marker["ProductBuildVersion"]));
    }

    [Theory]
    [InlineData("macOS 27", "27.3.1", "26C91")]
    [InlineData("a macOS that MacBoot doesn't know", "30.1.234", "30B234")]
    public void Without_Intel_startup_files_the_drive_holds_what_a_Mac_with_Apple_silicon_needs(string version, string expectedVersion, string expectedBuild)
    {
        var bytes = Like(version).Build();
        var device = Build(bytes);
        using var volume = new HfsPlusFileSystem(OpenMainPartition(device));
        Assert.Equal("Install macOS Test", volume.VolumeLabel);
        string[] expected =
        [
            ".IAPhysicalMedia", ".VolumeIcon.icns", App + "/Contents/Info.plist", App + "/Contents/MacOS/InstallAssistant",
            App + "/Contents/Resources/InstallAssistant.icns", App + "/Contents/Resources/Empty", App + "/Contents/Resources/Current", PackageCopy,
        ];
        var found = volume.GetFiles("", "*", SearchOption.AllDirectories).Select(path => path.Replace('\\', '/').TrimStart('/'));
        Assert.Equal(expected.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));

        // The Mac looks for this file, opens the app it names, and doesn't list the drive if one of the three is missing.
        var own = OpenVolume(device);
        var marker = PropertyList.ReadDictionary(own.Open(own.Find(".IAPhysicalMedia")!).ReadBytes(0, (int)own.Find(".IAPhysicalMedia")!.Size));
        Assert.Equal((App, expectedVersion, expectedBuild), (marker["AppName"], marker["ProductVersion"], marker["ProductBuildVersion"]));
        Assert.True(own.Open(own.Find(PackageCopy)!).ReadBytes(0, bytes.Length).AsSpan().SequenceEqual(bytes));
    }

    [Fact]
    public void The_firmware_is_pointed_at_the_startup_file_if_there_is_one()
    {
        var volume = OpenVolume(Build(new SyntheticInstaller().Build()));
        var folder = volume.Find("System/Library/CoreServices")!;
        Assert.Equal((folder.Id, volume.Find("System/Library/CoreServices/boot.efi")!.Id), volume.BootIds);
        Assert.Equal((0u, 0u), OpenVolume(Build(SyntheticInstaller.ForAppleSilicon().Build())).BootIds);
    }

    [Theory]
    [InlineData("macOS 11", true)]
    [InlineData("macOS 12", true)]
    [InlineData("macOS 27", false)]
    [InlineData("a macOS that MacBoot doesn't know", false)]
    public void Whether_Intel_Macs_can_start_from_the_drive_is_known_from_the_start(string version, bool intel)
    {
        using var package = SyntheticInstaller.Open(Like(version).Build());
        Assert.Equal(intel, new InstallerBuilder(package).HasIntelStartup);
    }

    [Fact]
    public void Permissions_owners_dates_and_links_survive()
    {
        var volume = OpenVolume(Build(new SyntheticInstaller().Build()));
        var program = volume.Find(App + "/Contents/MacOS/InstallAssistant")!;
        Assert.Equal((0x81ED, 0u, 0u), (program.Mode, program.UserId, program.GroupId));
        Assert.Equal(new DateTimeOffset(2026, 1, 17, 3, 0, 0, TimeSpan.Zero), program.Modified);
        Assert.Equal("../MacOS/InstallAssistant", volume.ReadLink(volume.Find(App + "/Contents/Resources/Current")!));
        Assert.Equal(0x81A4, volume.Find(PackageCopy)!.Mode);
        Assert.Equal(0x41ED, volume.Find(App + "/Contents/SharedSupport")!.Mode);

        // MacBoot's own files have the package's date, not today's. Otherwise a drive couldn't be checked again tomorrow.
        foreach (var path in new[] { ".IAPhysicalMedia", ".VolumeIcon.icns", "BaseSystem", "BaseSystem/BaseSystem.dmg", PackageCopy })
        {
            Assert.Equal(new DateTimeOffset(2026, 1, 17, 3, 15, 50, TimeSpan.Zero), volume.Find(path)!.Modified);
        }
    }

    [Theory]
    [InlineData("macOS 12")]
    [InlineData("macOS 27")]
    public void Damage_to_any_file_is_noticed(string version)
    {
        var (builder, device) = Finish(Like(version).Build());
        var table = GuidPartitionTable.Read(device);
        var start = table.Partitions[1].FirstSector * 512;
        var volume = OpenVolume(device);
        var random = new Random(4);
        foreach (var (path, entry) in volume.Walk(volume.Find(string.Empty)!).Where(item => item.Entry.Size > 0))
        {
            var offset = start + (long)volume.BlocksOf(entry)[0].Start * volume.BlockSize + random.NextInt64(entry.Size);
            ExpectFailure(builder, device, offset, path);
        }

        builder.Verify(device, default);
    }

    [Theory]
    [InlineData("macOS 11")]
    [InlineData("macOS 27")]
    public void Damage_to_anything_else_on_the_drive_is_noticed(string version)
    {
        var (builder, device) = Finish(Like(version).Build());
        var partitions = GuidPartitionTable.Read(device).Partitions;
        var (system, main) = (partitions[0].FirstSector * 512, partitions[1].FirstSector * 512);
        var mainLength = partitions[1].SectorCount * 512;
        const int FatSize = 3151 * 512;

        var places = new List<(string What, long Start, long Length)>
        {
            ("protective MBR", 446, 66),
            ("partition table", 512, 92),
            ("partition list", 1024, 16384),
            ("second partition table", device.Length - 512, 92),
            ("second partition list", device.Length - 512 - 16384, 16384),
            ("EFI boot sector", system, 512),
            ("EFI free space", system + 512, 512),
            ("EFI boot sector copy", system + 6 * 512, 512),
            ("EFI first FAT", system + 32 * 512, 4096),
            ("EFI second FAT", system + 32 * 512 + FatSize, 4096),
            ("volume header", main + 1024, 512),
            ("second volume header", main + mainLength - 1024, 512),
        };
        var volume = OpenVolume(device);
        var names = new[] { "allocation map", "extents index", "catalog", "attributes index" };
        places.AddRange(volume.IndexBlocks().Select((run, i) => (names[i], main + (long)run.Start * volume.BlockSize, (long)run.Count * volume.BlockSize)));

        var random = new Random(5);
        foreach (var (what, from, length) in places)
        {
            for (var round = 0; round < 25; round++)
            {
                ExpectFailure(builder, device, from + random.NextInt64(length), what);
            }
        }

        builder.Verify(device, default);
    }

    [Fact]
    public void Nothing_is_written_when_the_package_turns_out_to_be_damaged()
    {
        var bytes = new SyntheticInstaller().Build();
        bytes[bytes.Length / 2] ^= 1;
        using var package = SyntheticInstaller.Open(bytes);
        var builder = new InstallerBuilder(package);
        Assert.Equal("damaged-package", Assert.Throws<MacBootException>(() => builder.Prepare(default)).Problem.Code);
        Assert.Throws<InvalidOperationException>(() => builder.Write(new MemoryDevice(DriveSize), default));
    }

    public static TheoryData<string> Oddities { get; } = new("a startup file Apple's manifest doesn't name", "no trust cache", "no manifests", "a recovery system that fails its chunk list",
        "a patch instead of a recovery system", "a file outside the app", "two names that a Mac can't tell apart", "a folder listed after its contents", "contents without a folder");

    [Theory]
    [MemberData(nameof(Oddities))]
    public void An_installer_with_unexpected_contents_is_refused_before_anything_is_erased(string oddity)
    {
        const string Boot = "AssetData/boot/";
        const string BaseSystem = "AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg";
        const string Folder = "./Applications/Install macOS Test.app/Contents/";
        var installer = new SyntheticInstaller(wrapped: true);
        switch (oddity)
        {
            case "a startup file Apple's manifest doesn't name":
                installer.Assets[Boot + "Firmware/System/Library/CoreServices/bootbase.efi"][100] ^= 1;
                break;
            case "no trust cache":
                installer.Assets.Remove(Boot + "Firmware/BaseSystem.dmg.x86.trustcache");
                break;
            case "no manifests":
                installer.Assets.Keys.Where(name => name.EndsWith(".im4m", StringComparison.Ordinal)).ToList().ForEach(name => installer.Assets.Remove(name));
                break;
            case "a recovery system that fails its chunk list":
                installer.Assets[BaseSystem] = Containers.WrappedImage(TestData.Bytes(installer.BaseSystem.Length, 99));
                break;
            case "a patch instead of a recovery system":
                installer.Assets[BaseSystem] = Containers.WrappedImage(installer.BaseSystem, controlSize: 48);
                break;
            case "a file outside the app":
                installer.Payload.Add(("./Applications/Extra.txt", 0x81A4, [1]));
                break;
            case "two names that a Mac can't tell apart":
                installer.Payload.Add((Folder + "Resources/EMPTY", 0x81A4, [1]));
                break;
            case "a folder listed after its contents":
                installer.Payload.Add((Folder + "Late/File", 0x81A4, [1]));
                installer.Payload.Add((Folder + "Late", 0x41ED, []));
                break;
            case "contents without a folder":
                installer.Payload.Add((Folder + "Info.plist/File", 0x81A4, [1]));
                break;
            default:
                Assert.Fail("This case is missing.");
                break;
        }

        using var package = SyntheticInstaller.Open(installer.Build());
        var builder = new InstallerBuilder(package);
        Assert.Equal("unknown-installer", Assert.Throws<MacBootException>(() => builder.Prepare(default)).Problem.Code);
    }

    [Theory]
    [InlineData("AssetData/boot/Firmware/System/Library/CoreServices/bootbase.efi")]
    [InlineData("AssetData/boot/System/Library/KernelCollections/BootKernelExtensions.kc")]
    [InlineData("AssetData/boot/Firmware/BaseSystem.dmg.x86.trustcache")]
    [InlineData("AssetData/Restore/BaseSystem.chunklist")]
    [InlineData("AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg")]
    public void An_installer_with_only_some_of_the_Intel_startup_files_is_refused(string missing)
    {
        // The packages Apple has made so far hold all of them or none. Leaving them out quietly would be a guess.
        var installer = new SyntheticInstaller(wrapped: true);
        Assert.True(installer.Assets.Remove(missing));
        using var package = SyntheticInstaller.Open(installer.Build());
        Assert.Equal("unknown-installer", Assert.Throws<MacBootException>(() => new InstallerBuilder(package).Prepare(default)).Problem.Code);
    }

    [Fact]
    public void A_drive_that_is_too_small_is_left_alone()
    {
        var builder = Prepare(new SyntheticInstaller().Build());
        var device = new MemoryDevice(builder.RequiredSize / 512 * 512 - 512);
        Assert.Equal("drive-too-small", Assert.Throws<MacBootException>(() => builder.Write(device, default)).Problem.Code);
        Assert.Empty(device.Writes);
    }

    [Theory]
    [InlineData("macOS 11")]
    [InlineData("macOS 27")]
    public void The_required_size_really_is_enough(string version)
    {
        var builder = Prepare(Like(version).Build());
        foreach (var sectorSize in new[] { 512, 4096 })
        {
            var device = new MemoryDevice((builder.RequiredSize / 4096 + 1) * 4096, sectorSize);
            builder.Write(device, default);
            builder.Verify(device, default);
        }
    }

    [Theory]
    [InlineData("macOS 11")]
    [InlineData("macOS 27")]
    public void A_drive_that_fails_halfway_never_looks_finished(string version)
    {
        var bytes = Like(version).Build();
        var total = Build(bytes).Writes.Count;

        // Fail at every single write in turn. The very last one is the sector that makes the drive visible.
        Parallel.For(0, total, failing =>
        {
            var builder = Prepare(bytes);
            var device = new MemoryDevice(DriveSize);
            var count = 0;
            device.BeforeWrite = _ =>
            {
                if (count++ == failing)
                {
                    throw new MacBootException(Problems.WriteFailed);
                }
            };
            Assert.Equal("write-failed", Assert.Throws<MacBootException>(() => builder.Write(device, default)).Problem.Code);
            Assert.False(device.ReadBytes(0, 512).AsSpan().ContainsAnyExcept((byte)0));
            Assert.Throws<MacBootException>(() => builder.Verify(device, default));
        });
    }

    [Fact]
    public void Cancelling_stops_without_leaving_something_that_looks_finished()
    {
        var builder = Prepare(new SyntheticInstaller().Build());
        foreach (var failing in new[] { 0, 5, 12, 20 })
        {
            using var cancel = new CancellationTokenSource();
            var device = new MemoryDevice(DriveSize);
            var count = 0;
            device.BeforeWrite = _ =>
            {
                if (count++ == failing)
                {
                    cancel.Cancel();
                }
            };
            Assert.Throws<OperationCanceledException>(() => builder.Write(device, cancel.Token));
            Assert.False(device.ReadBytes(0, 512).AsSpan().ContainsAnyExcept((byte)0));
        }
    }

    [Fact]
    public void Preparing_can_be_cancelled()
    {
        using var package = SyntheticInstaller.Open(new SyntheticInstaller().Build());
        Assert.Throws<OperationCanceledException>(() => new InstallerBuilder(package).Prepare(new CancellationToken(canceled: true)));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.02)]
    public void A_package_that_changes_after_it_was_checked_is_noticed(double where)
    {
        var bytes = new SyntheticInstaller().Build();
        var builder = Prepare(bytes);
        bytes[(int)(bytes.Length * where)] ^= 1;
        var device = new MemoryDevice(DriveSize);
        Assert.Equal("damaged-package", Assert.Throws<MacBootException>(() => builder.Write(device, default)).Problem.Code);
        Assert.False(device.ReadBytes(0, 512).AsSpan().ContainsAnyExcept((byte)0));
    }

    [Theory]
    [InlineData("InstallAssistant", 1)]
    [InlineData("bootbase.efi", 1)]
    [InlineData("bootbase.efi", 1 | (0xEDB88320UL << 1))]
    public void A_package_that_is_read_wrong_just_once_is_noticed(string victim, ulong flip)
    {
        // The copy of the package comes out right in this case, so only the smaller file shows the mistake. The last pattern
        // is the polynomial of CRC-32, the only checksum on the startup files. It changes the file, but not its CRC-32.
        var installer = new SyntheticInstaller();
        var contents = installer.Assets.Select(asset => (Path: asset.Key, Data: asset.Value)).Concat(installer.Payload.Select(entry => (entry.Path, entry.Data)))
            .First(file => file.Path.EndsWith('/' + victim, StringComparison.Ordinal)).Data;
        var bytes = installer.Build();
        var file = new FlakyFile(bytes);
        using var package = SyntheticInstaller.Open(file);
        var builder = new InstallerBuilder(package);
        builder.Prepare(default);
        file.WrongOnce = (bytes.AsSpan().IndexOf(contents.AsSpan(0, 16)) + 100, flip);
        var device = new MemoryDevice(DriveSize);
        Assert.Equal("damaged-package", Assert.Throws<MacBootException>(() => builder.Write(device, default)).Problem.Code);
        Assert.Null(file.WrongOnce);
        Assert.False(device.ReadBytes(0, 512).AsSpan().ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void Nothing_is_left_of_what_was_on_the_drive_before()
    {
        // The old partition tables have to go, and so does anything in the unused part of a file's last block.
        var device = new MemoryDevice(DriveSize);
        var old = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("PRIVATE!", 1 << 17)));
        for (long offset = 0; offset < 64 << 20; offset += old.Length)
        {
            device.Write(offset, old);
        }

        device.Write(device.Length - old.Length, old);
        var builder = Prepare(new SyntheticInstaller().Build());
        builder.Write(device, default);
        builder.Verify(device, default);

        var volume = OpenVolume(device);
        var start = GuidPartitionTable.Read(device).Partitions[1].FirstSector * 512;
        foreach (var (_, entry) in volume.Walk(volume.Find(string.Empty)!).Where(item => item.Entry.Size > 0))
        {
            var blocks = volume.BlocksOf(entry);
            Assert.Single(blocks);
            var end = start + (long)blocks[0].Start * volume.BlockSize + entry.Size;
            Assert.False(device.ReadBytes(end, (int)(-entry.Size & (volume.BlockSize - 1))).AsSpan().ContainsAnyExcept((byte)0));
        }

        Assert.DoesNotContain("PRIVATE!", Encoding.ASCII.GetString(device.ReadBytes(0, 1 << 20)), StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE!", Encoding.ASCII.GetString(device.ReadBytes(device.Length - (1 << 20), 1 << 20)), StringComparison.Ordinal);
    }

    /// <summary>One package for each way in which Apple has packed macOS so far, and one for a way that nobody has seen yet.</summary>
    private static SyntheticInstaller Like(string version)
    {
        var installer = version switch
        {
            "macOS 11" => new SyntheticInstaller(),
            "macOS 12" => new SyntheticInstaller(wrapped: true),
            _ => SyntheticInstaller.ForAppleSilicon(),
        };
        if (version == "a macOS that MacBoot doesn't know")
        {
            (installer.PackageVersion, installer.IndexName) = ("30.1.234", "com_apple_MobileAsset_Something");
        }

        return installer;
    }

    private static InstallerBuilder Prepare(byte[] bytes)
    {
        var builder = new InstallerBuilder(SyntheticInstaller.Open(bytes));
        builder.Prepare(default);
        return builder;
    }

    private static (InstallerBuilder Builder, MemoryDevice Device) Finish(byte[] bytes)
    {
        var builder = Prepare(bytes);
        var device = new MemoryDevice(DriveSize);
        builder.Write(device, default);
        builder.Verify(device, default);
        return (builder, device);
    }

    private static MemoryDevice Build(byte[] bytes) => Finish(bytes).Device;

    private static void ExpectFailure(InstallerBuilder builder, MemoryDevice device, long offset, string what)
    {
        const byte Flip = 0x04;
        device.Corrupt(offset, Flip);
        var error = Record.Exception(() => builder.Verify(device, default));
        device.Corrupt(offset, Flip);
        Assert.True(error is MacBootException { Problem.Code: "verification-failed" }, $"Damage in {what} at {offset}: {error?.ToString() ?? "not noticed"}");
    }

    private static HfsPlusVolume OpenVolume(MemoryDevice device)
    {
        var partition = GuidPartitionTable.Read(device, device.SectorSize).Partitions[1];
        return new HfsPlusVolume(device.Region(partition.FirstSector * device.SectorSize, partition.SectorCount * device.SectorSize));
    }

    private static SparseStream OpenMainPartition(MemoryDevice device)
    {
        var partition = GuidPartitionTable.Read(device, device.SectorSize).Partitions[1];
        var region = device.Region(partition.FirstSector * device.SectorSize, partition.SectorCount * device.SectorSize);
        return SparseStream.FromStream(region.OpenStream(), Ownership.Dispose);
    }

    /// <summary>A file on a bad disk or a bad network: a few bits are wrong the first time they're read.</summary>
    private sealed class FlakyFile(byte[] bytes) : ByteSource
    {
        public (long At, ulong Flip)? WrongOnce { get; set; }

        public override long Length => bytes.Length;

        protected override void ReadCore(long offset, Span<byte> buffer)
        {
            bytes.AsSpan((int)offset, buffer.Length).CopyTo(buffer);
            if (WrongOnce is { } wrong && wrong.At >= offset && wrong.At + 8 <= offset + buffer.Length)
            {
                var place = buffer[(int)(wrong.At - offset)..];
                BinaryPrimitives.WriteUInt64LittleEndian(place, BinaryPrimitives.ReadUInt64LittleEndian(place) ^ wrong.Flip);
                WrongOnce = null;
            }
        }
    }

    private sealed class Recorder : IProgress<BuildProgress>
    {
        public List<BuildProgress> Reports { get; } = [];

        public void Report(BuildProgress value)
        {
            lock (Reports)
            {
                Reports.Add(value);
            }
        }
    }
}
