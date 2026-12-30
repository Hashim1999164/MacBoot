using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using MacBoot.Core;
using MacBoot.Filesystems;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Packages;

namespace MacBoot.TestKit;

/// <summary>
/// A tiny package with the same nesting as Apple's InstallAssistant.pkg: a signed XAR archive that is also a disk
/// image, holding an HFS+ volume, holding a zip archive, holding a recovery system. All contents are invented.
/// Change its properties before calling <see cref="Build"/> to make one that's wrong in a particular way.
/// </summary>
public sealed class SyntheticInstaller
{
    private const string Boot = "AssetData/boot/";
    private const string Manifests = Boot + "Firmware/Manifests/InstallerBoot/";

    /// <param name="wrapped">True for the macOS 12 and later arrangement of the recovery system, false for macOS 11.</param>
    public SyntheticInstaller(bool wrapped = false)
    {
        BaseSystem = TestData.Bytes(2_345_678, 7);
        var booter = TestData.Bytes(70_000, 8);
        var kernel = TestData.Bytes(300_000, 9);
        var trustCache = TestData.Bytes(4_000, 10);
        Assets = new Dictionary<string, byte[]>
        {
            ["AssetData/Info.plist"] = PropertyList.Write([]),
            [Boot + "SystemVersion.plist"] = PropertyList.Write([new("ProductVersion", "11.7.11"), new("ProductBuildVersion", "20G1443")]),
            [Boot + "PlatformSupport.plist"] = PropertyList.Write([]),
            [Boot + "usr/standalone/i386/boot.efi"] = TestData.Bytes(65_000, 11), // the wrong variant: must not be used
            [Boot + "Firmware/System/Library/CoreServices/bootbase.efi"] = booter,
            [Boot + "System/Library/KernelCollections/BootKernelExtensions.kc"] = kernel,
            [Boot + "Firmware/BaseSystem.dmg.x86.trustcache"] = trustCache,
            ["AssetData/Restore/BaseSystem.chunklist"] = Containers.Chunklist(BaseSystem),
            [wrapped ? "AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg" : "AssetData/Restore/BaseSystem.dmg"] =
                wrapped ? Containers.WrappedImage(BaseSystem) : BaseSystem,
        };
        var manifest = Containers.BootManifest([("efbb", SHA384.HashData(booter)), ("mkrn", SHA384.HashData(kernel)), ("xbtc", SHA384.HashData(trustCache))]);
        foreach (var path in new[] { "System/Library/CoreServices/boot.efi", "System/Library/CoreServices/bootbase.efi", "System/Library/KernelCollections/BootKernelExtensions.kc", "Firmware/BaseSystem.dmg.x86.trustcache" })
        {
            Assets[$"{Manifests}{path}.x86legacyap.im4m"] = Assets[$"{Manifests}{path}.j137ap.im4m"] = manifest;
        }

        Assets[Manifests + "restore/cryptex1/apticket.j137ap.im4m"] = manifest; // for something that isn't on the drive

        const string App = "./Applications/Install macOS Test.app";
        Payload =
        [
            (".", 0x41ED, []),
            ("./Applications", 0x41ED, []),
            (App, 0x41ED, []),
            ($"{App}/Contents", 0x41ED, []),
            ($"{App}/Contents/Info.plist", 0x81A4, PropertyList.Write([new("CFBundleIdentifier", "com.apple.InstallAssistant.test")])),
            ($"{App}/Contents/MacOS", 0x41ED, []),
            ($"{App}/Contents/MacOS/InstallAssistant", 0x81ED, TestData.Bytes(150_000, 12)),
            ($"{App}/Contents/Resources", 0x41ED, []),
            ($"{App}/Contents/Resources/InstallAssistant.icns", 0x81A4, TestData.Bytes(9_000, 13)),
            ($"{App}/Contents/Resources/Empty", 0x81A4, []),
            ($"{App}/Contents/Resources/Current", 0xA1ED, "../MacOS/InstallAssistant"u8.ToArray()),
        ];
    }

    /// <summary>
    /// Like macOS 27, which has nothing that an Intel Mac could start from, but still a few updates for the parts of one.
    /// </summary>
    public static SyntheticInstaller ForAppleSilicon()
    {
        var installer = new SyntheticInstaller { PackageVersion = "26.2.91", Version = "27.3.1", BuildNumber = "26C91" };
        installer.Assets.Clear();
        installer.Assets["AssetData/Info.plist"] = PropertyList.Write([]);
        installer.Assets[Boot + "SystemVersion.plist"] = PropertyList.Write([new("ProductVersion", "27.3.1"), new("ProductBuildVersion", "26C91")]);
        installer.Assets[Boot + "PlatformSupport.plist"] = PropertyList.Write([]);
        installer.Assets[Boot + "kernelcache.release.mac13g"] = TestData.Bytes(200_000, 14);
        installer.Assets[Boot + "EFI/USBCUpdater/HPMUtil.efi"] = TestData.Bytes(20_000, 15);
        installer.Assets["AssetData/payloadv2/basesystem_patches/arm64eBaseSystem.dmg"] = TestData.Bytes(400_000, 16);
        return installer;
    }

    public string Identifier { get; set; } = "com.apple.pkg.InstallAssistant.macOSTest";

    /// <summary>The package's own version number. The first part says which macOS it is: 20 for macOS 11, 26 for macOS 27.</summary>
    public string PackageVersion { get; set; } = "20.6.1443";

    public string BundlePath { get; set; } = "./Applications/Install macOS Test.app";

    public string Version { get; set; } = "11.7.11";

    public string BuildNumber { get; set; } = "20G1443";

    public byte[] BaseSystem { get; }

    /// <summary>The files in the zip archive.</summary>
    public Dictionary<string, byte[]> Assets { get; }

    /// <summary>The installer app, as cpio entries.</summary>
    public List<(string Path, int Mode, byte[] Data)> Payload { get; set; }

    public bool GzipPayload { get; set; }

    public bool HasImage { get; set; } = true;

    public Guid PartitionType { get; set; } = PartitionTypes.AppleHfsPlus;

    /// <summary>What the folder with the index is called, and the index in it.</summary>
    public string IndexName { get; set; } = "com_apple_MobileAsset_MacSoftwareUpdate";

    /// <summary>The archives that the index points at. All of them hold <see cref="Assets"/>.</summary>
    public string[] ArchiveNames { get; set; } = ["0123456789abcdef0123456789abcdef01234567.zip"];

    /// <summary>When the package was made, exactly as it's written in the table of contents.</summary>
    public string CreationTime { get; set; } = "<creation-time>2026-01-17T03:15:50</creation-time>";

    /// <summary>Lets a test replace the package's description, for example with hostile XML.</summary>
    public string? PackageInfo { get; set; }

    internal TestSigner Signer { get; set; } = TestSigner.Default;

    public static MacInstallerPackage Open(byte[] package) => Open(new BytesSource(package));

    /// <summary>Opens a package that <see cref="Build"/> made, trusting the test certificate instead of Apple's.</summary>
    public static MacInstallerPackage Open(ByteSource package) => MacInstallerPackage.Open(package, TestSigner.Default.Trust);

    public byte[] Build()
    {
        var cpio = Containers.Cpio(Payload);
        var info = PackageInfo ?? $"""
            <?xml version="1.0" encoding="utf-8"?>
            <pkg-info identifier="{Identifier}" version="{PackageVersion}" format-version="2"><payload numberOfFiles="11" installKBytes="180"/><bundle path="{BundlePath}" id="com.apple.InstallAssistant.test"/></pkg-info>
            """;
        var (disk, table) = HasImage ? BuildDisk() : ([], []);
        var members = new List<(string Name, byte[] Stored, long Size, bool Compressed)>
        {
            ("PackageInfo", Containers.Zlib(Encoding.UTF8.GetBytes(info)), Encoding.UTF8.GetByteCount(info), true),
            ("Payload", GzipPayload ? Containers.Gzip(cpio) : Containers.Pbzx(cpio), 0, false),
        };
        if (HasImage)
        {
            // The image ends with a description of itself, so the signature covers that too.
            members.Add(("SharedSupport.dmg", [.. disk, .. table, .. Trailer(0, disk.Length, table.Length)], 0, false));
        }

        // Apple repeats the description behind the signed archive, with positions in the whole file. That makes the whole
        // package a disk image as well. In front of it sits an outdated copy, with positions that are a little off.
        var package = BuildXar(members, out var lastMember);
        return HasImage ? [.. package, .. Trailer(lastMember + 8984, disk.Length, table.Length), .. Trailer(lastMember, disk.Length, table.Length)] : package;
    }

    private byte[] BuildXar(List<(string Name, byte[] Stored, long Size, bool Compressed)> members, out long lastMember)
    {
        const int SignatureSize = 256;
        var toc = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><xar><toc>").Append(CreationTime)
            .Append("<checksum style=\"sha1\"><offset>0</offset><size>20</size></checksum>");
        toc.Append($"<signature style=\"RSA\"><offset>20</offset><size>{SignatureSize}</size><KeyInfo xmlns=\"http://www.w3.org/2000/09/xmldsig#\"><X509Data>");
        foreach (var certificate in Signer.Certificates)
        {
            toc.Append($"<X509Certificate>{Convert.ToBase64String(certificate, Base64FormattingOptions.InsertLineBreaks)}</X509Certificate>");
        }

        toc.Append("</X509Data></KeyInfo></signature>");
        var heap = new MemoryStream();
        heap.Write(new byte[20 + SignatureSize]);
        long lastOffset = 0;
        foreach (var (name, stored, size, compressed) in members)
        {
            lastOffset = heap.Length;
            var hash = Convert.ToHexStringLower(SHA1.HashData(stored));
            toc.Append($"<file id=\"{lastOffset}\"><data><length>{stored.Length}</length><offset>{lastOffset}</offset><size>{(compressed ? size : stored.Length)}</size>");
            toc.Append($"<encoding style=\"application/{(compressed ? "x-gzip" : "octet-stream")}\"></encoding><extracted-checksum style=\"sha1\">{hash}</extracted-checksum>");
            toc.Append($"<archived-checksum style=\"sha1\">{hash}</archived-checksum></data><type>file</type><name>{name}</name></file>");
            heap.Write(stored);
        }

        var xml = Encoding.UTF8.GetBytes(toc.Append("</toc></xar>").ToString());
        var compressedToc = Containers.Zlib(xml);
        var tocHash = SHA1.HashData(compressedToc);
        var contents = heap.ToArray();
        tocHash.CopyTo(contents, 0);
        Signer.Sign(tocHash).CopyTo(contents, 20);

        var header = new byte[28];
        "xar!"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4), 28);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(6), 1);
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(8), (ulong)compressedToc.Length);
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(16), (ulong)xml.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(24), 1);
        lastMember = header.Length + compressedToc.Length + lastOffset;
        return [.. header, .. compressedToc, .. contents];
    }

    /// <summary>A partitioned disk with one HFS+ volume, stored as runs of raw and empty sectors, and the list of those runs.</summary>
    private (byte[] Disk, byte[] Table) BuildDisk()
    {
        const int RunSize = 64 << 10;
        var zip = Containers.Zip(Assets);
        string Asset(string name) => $"<dict><key>Build</key><string>{BuildNumber}</string><key>OSVersion</key><string>{Version}</string><key>__RelativePath</key><string>{IndexName}/{name}</string></dict>";
        var index = Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict><key>Assets</key><array>{string.Concat(ArchiveNames.Concat(ArchiveNames).Select(Asset))}</array></dict></plist>
            """);

        var device = new MemoryDevice((zip.Length * ArchiveNames.Length + (16 << 20)) / RunSize * RunSize);
        var partition = new GptPartition(PartitionType, Guid.NewGuid(), 2048, (device.Length - (2 << 20)) / 4096 * 8, "disk image");
        new GuidPartitionTable(Guid.NewGuid(), [partition]).Write(device);
        var attributes = new HfsPlusAttributes(0x1ED, 0, 0, DateTimeOffset.UnixEpoch.AddYears(50));
        using (var writer = new HfsPlusWriter(device.Region(partition.FirstSector * 512, partition.SectorCount * 512), "Shared Support"))
        {
            writer.AddFolder(IndexName, attributes);
            foreach (var name in ArchiveNames)
            {
                writer.AddFile($"{IndexName}/{name}", zip.Length, new MemoryStream(zip), attributes, default);
            }

            writer.AddFile($"{IndexName}/{IndexName}.xml", index.Length, new MemoryStream(index), attributes, default);
            writer.Finish(bootFile: null, default);
        }

        var stored = new MemoryStream();
        var runs = new MemoryStream();
        uint count = 0;
        for (long offset = 0; offset < device.Length; offset += RunSize, count++)
        {
            var bytes = device.ReadBytes(offset, RunSize);
            var empty = !bytes.AsSpan().ContainsAnyExcept((byte)0);
            AddRun(runs, empty ? count % 2 == 0 ? 0u : 2u : 1u, offset, RunSize, stored.Length, empty ? 0 : RunSize);
            if (!empty)
            {
                stored.Write(bytes);
            }
        }

        AddRun(runs, 0xFFFFFFFF, device.Length, 0, stored.Length, 0);
        var header = new byte[204];
        "mish"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 1);
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(16), (ulong)device.Length / 512);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(200), count + 1);
        _diskSectors = device.Length / 512;
        var data = Convert.ToBase64String([.. header, .. runs.ToArray()]);
        return (stored.ToArray(), Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict><key>resource-fork</key><dict><key>blkx</key><array><dict><key>Name</key><string>whole disk</string><key>Data</key><data>{data}</data></dict></array></dict></dict></plist>
            """));
    }

    private long _diskSectors;

    private static void AddRun(MemoryStream runs, uint type, long offset, long length, long storedAt, long storedLength)
    {
        Containers.WriteU64(runs, (ulong)type << 32);
        Containers.WriteU64(runs, (ulong)offset / 512);
        Containers.WriteU64(runs, (ulong)length / 512);
        Containers.WriteU64(runs, (ulong)storedAt);
        Containers.WriteU64(runs, (ulong)storedLength);
    }

    /// <summary>The 512 bytes that describe a disk image and sit at its end.</summary>
    private byte[] Trailer(long diskStart, int diskSize, int tableSize)
    {
        var trailer = new byte[512];
        "koly"u8.CopyTo(trailer);
        BinaryPrimitives.WriteUInt32BigEndian(trailer.AsSpan(4), 4);
        BinaryPrimitives.WriteUInt32BigEndian(trailer.AsSpan(8), 512);
        BinaryPrimitives.WriteUInt64BigEndian(trailer.AsSpan(24), (ulong)diskStart);
        BinaryPrimitives.WriteUInt64BigEndian(trailer.AsSpan(32), (ulong)diskSize);
        BinaryPrimitives.WriteUInt64BigEndian(trailer.AsSpan(216), (ulong)(diskStart + diskSize));
        BinaryPrimitives.WriteUInt64BigEndian(trailer.AsSpan(224), (ulong)tableSize);
        BinaryPrimitives.WriteUInt64BigEndian(trailer.AsSpan(492), (ulong)_diskSectors);
        return trailer;
    }
}
