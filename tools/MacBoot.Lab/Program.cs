using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.Downloader;
using MacBoot.Filesystems;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Installer;
using MacBoot.Lab;
using MacBoot.Packages;
using MacBoot.Packages.Compression;
using MacBoot.Storage;

// Developer tool. It writes to image files only and has no code that could open a physical disk for writing.
try
{
    return args switch
    {
        ["identify", var package, ..] => Identify(package, args.ElementAtOrDefault(2)),
        ["startup", var package, ..] => CheckStartupFiles(package, args.ElementAtOrDefault(2)),
        ["image", var package, var image, var size] => WriteImage(package, image, long.Parse(size, CultureInfo.InvariantCulture)),
        ["verify", var package, var image] => VerifyImage(package, image),
        ["partial", var package, var image, ..] => WritePartialImage(package, image, args.ElementAtOrDefault(3)),
        ["unpack", var payload] => Unpack(payload),
        ["catalog"] => await ListInstallersAsync(),
        ["download", var build, var folder, ..] => await DownloadAsync(build, folder, args.ElementAtOrDefault(3)),
        ["drives", ..] when OperatingSystem.IsWindowsVersionAtLeast(10) => ListDrives(args.ElementAtOrDefault(1)),
        _ => Usage(),
    };
}
catch (MacBootException error)
{
    Console.Error.WriteLine($"{error.Problem.What}\n{error.Problem.Why}\n{error.Problem.Fix}\n[{error.Problem.Code}] {error.InnerException}");
    return 1;
}

static int Usage()
{
    Console.WriteLine("""
        identify <InstallAssistant.pkg or https URL> [cache folder]   say which macOS a package installs
        startup <InstallAssistant.pkg or https URL> [cache folder]    compare the startup files with Apple's boot manifest
        image <InstallAssistant.pkg> <new image file> <size>          write and verify an installer drive as an image file
        verify <InstallAssistant.pkg> <image file>                    check an existing image against its package
        partial <pkg or https URL> <new image file> [cache folder]    write only the app and the small files, to check the format with Apple's tools
        unpack <Payload file>                                         decompress a payload and print its SHA-256
        catalog                                                       list the installers that Apple offers
        download <build> <folder> [seconds]                           download one, or stop after a while; the next time, it goes on from there
        drives [InstallAssistant.pkg]                                 on Windows, say which drives could be erased and why others couldn't
        """);
    return 2;
}

[SupportedOSPlatform("windows10.0")]
static int ListDrives(string? installer)
{
    var watch = Stopwatch.StartNew();
    Log.Written += line => Console.WriteLine($"  [{watch.Elapsed.TotalSeconds:F2} s] {line}");
    var drives = new ConnectedDrives();
    var inUse = drives.FindDisksInUse(installer);
    Console.WriteLine($"Administrator rights: {(Environment.IsPrivilegedProcess ? "yes. Try again without them, because the window won't have them" : "no, like MacBoot's window")}");
    Console.WriteLine($"Disks in use: {(inUse is null ? "couldn't be found out, so no drive is safe" : string.Join(", ", inUse))}");
    foreach (var drive in drives.Scan())
    {
        Console.WriteLine($"Disk {drive.Number}: {drive.Model}, {(drive.Size is { } size ? ByteSize.Format(size) : "unknown size")}, {drive.SectorSize}-byte sectors");
        Console.WriteLine($"  USB: {drive.IsUsb}, removable: {drive.IsRemovable}, writable: {drive.IsWritable}, media changes: {drive.MediaChanges}, volumes: {string.Join(", ", drive.Volumes?.Select(volume => $"{volume.Letter} {volume.Label} ({volume.FileSystem})") ?? ["not asked"])}");
        Console.WriteLine($"  {DriveSafety.Judge(drive, inUse)}");
    }

    return 0;
}

static ByteSource Open(string location, string? cache) => location.StartsWith("https://", StringComparison.Ordinal)
    ? new HttpSource(new Uri(location), cache ?? throw new ArgumentException("A URL needs a cache folder."), 64_000_000)
    : new FileSource(location);

static int CheckStartupFiles(string location, string? cache)
{
    using var package = MacInstallerPackage.Open(Open(location, cache));
    var media = new InstallerMedia(package);
    media.CheckBootFiles();
    Console.WriteLine($"{package.Name} {package.Version}: "
        + (media.BootFile is null ? "has nothing that an Intel Mac could start from" : "startup file, kernel and trust cache match Apple's boot manifest"));
    return 0;
}

static int WriteImage(string location, string image, long size)
{
    using var package = MacInstallerPackage.Open(new FileSource(location));
    var watch = Stopwatch.StartNew();
    var builder = new InstallerBuilder(package, new ConsoleProgress(watch));
    Console.WriteLine($"{package.Name} {package.Version} ({package.Build}): needs about {ByteSize.Format(builder.RequiredSize)}");
    builder.Prepare(default);
    Console.WriteLine($"  package checked; needs exactly {ByteSize.Format(builder.RequiredSize)}; {watch.Elapsed.TotalSeconds:F1} s");
    using var device = ImageFile.Create(image, size);
    builder.Write(device, default);
    Console.WriteLine($"  written; {watch.Elapsed.TotalSeconds:F1} s");
    builder.Verify(device, default);
    Console.WriteLine($"  verified; {watch.Elapsed.TotalSeconds:F1} s");
    return 0;
}

static int VerifyImage(string location, string image)
{
    using var package = MacInstallerPackage.Open(new FileSource(location));
    var watch = Stopwatch.StartNew();
    var builder = new InstallerBuilder(package, new ConsoleProgress(watch));
    builder.Prepare(default);
    using var device = ImageFile.OpenForReading(image);
    builder.Verify(device, default);
    Console.WriteLine($"  verified; {watch.Elapsed.TotalSeconds:F1} s");
    return 0;
}

static int WritePartialImage(string location, string image, string? cache)
{
    using var package = MacInstallerPackage.Open(Open(location, cache));
    var media = new InstallerMedia(package);
    using var device = ImageFile.Create(image, 1_000_000_512);
    var layout = DriveLayout.For(device);
    Fat32Formatter.Format(Region(layout.System), "EFI", 0x12345678, default);
    using var writer = new HfsPlusWriter(Region(layout.Main), media.VolumeName);
    foreach (var item in media.Items(packageHash: null).Where(item => item.Path != "BaseSystem/BaseSystem.dmg"))
    {
        if (item.Target is not null)
        {
            writer.AddLink(item.Path, item.Target, item.Attributes);
        }
        else if (item.Open is not null)
        {
            using var contents = item.Open();
            writer.AddFile(item.Path, item.Size, contents, item.Attributes, default);
        }
        else
        {
            writer.AddFolder(item.Path, item.Attributes);
        }
    }

    writer.Finish(media.BootFile, default);
    new GuidPartitionTable(Guid.NewGuid(), [layout.System, layout.Main]).Write(device);
    Console.WriteLine($"{package.Name} {package.Version}: wrote \"{media.VolumeName}\" without BaseSystem.dmg and the package");
    return 0;

    BlockDevice Region(GptPartition partition) => device.Region(partition.FirstSector * device.SectorSize, partition.SectorCount * device.SectorSize);
}

static int Identify(string location, string? cache)
{
    var watch = Stopwatch.StartNew();
    var source = Open(location, cache);
    using var package = MacInstallerPackage.Open(source);
    Console.WriteLine($"{package.Name} {package.Version} ({package.Build}), {ByteSize.Format(package.File.Length)}, app \"{package.AppName}\"");
    int files = 0, folders = 0, links = 0;
    long bytes = 0;
    using (var app = package.OpenApp())
    {
        while (app.Next() is { } entry)
        {
            _ = entry.IsFolder ? folders++ : entry.IsLink ? links++ : files++;
            bytes += entry.Size;
        }
    }

    Console.WriteLine($"  app: {files} files, {folders} folders, {links} links, {bytes:N0} bytes; macOS archive: {package.Assets?.Names.Count() ?? 0:N0} entries; {watch.ElapsedMilliseconds} ms"
        + (source is HttpSource web ? $"; downloaded {ByteSize.Format(web.Fetched)}" : string.Empty));
    return 0;
}

static async Task<int> ListInstallersAsync()
{
    var watch = Stopwatch.StartNew();
    using var server = new AppleServer();
    foreach (var installer in await AppleCatalog.ReadAsync(server, CancellationToken.None))
    {
        Console.WriteLine($"{installer.Name} ({installer.Build}), {installer.Published:yyyy-MM-dd}, {ByteSize.Format(installer.Size)}{(installer.IsForIntel ? ", also Intel" : string.Empty)}{(installer.IsForFewMacs ? ", only a few models" : string.Empty)}");
    }

    Console.WriteLine($"{watch.ElapsedMilliseconds} ms");
    return 0;
}

static async Task<int> DownloadAsync(string build, string folder, string? seconds)
{
    var watch = Stopwatch.StartNew();
    Log.Written += line => Console.WriteLine($"  {line}");
    using var server = new AppleServer();
    using var stop = seconds is null ? new CancellationTokenSource() : new CancellationTokenSource(TimeSpan.FromSeconds(double.Parse(seconds, CultureInfo.InvariantCulture)));
    var installer = (await AppleCatalog.ReadAsync(server, CancellationToken.None)).Single(installer => installer.Build == build);
    try
    {
        Console.WriteLine($"{await new InstallerDownload(server).RunAsync(installer, folder, new ConsoleProgress(watch), stop.Token)}\n{watch.ElapsedMilliseconds} ms");
        return 0;
    }
    catch (OperationCanceledException)
    {
        Console.WriteLine($"stopped after {watch.ElapsedMilliseconds} ms with {ByteSize.Format(InstallerDownload.Existing(installer, folder))} in the folder");
        return 3;
    }
}

static int Unpack(string path)
{
    var watch = Stopwatch.StartNew();
    using var file = File.OpenRead(path);
    Span<byte> magic = stackalloc byte[4];
    file.ReadExactly(magic);
    file.Position = 0;
    using Stream stream = magic.SequenceEqual(PbzxStream.Magic) ? new PbzxStream(file) : new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    var buffer = new byte[1 << 20];
    long total = 0;
    for (int count; (count = stream.Read(buffer)) > 0; total += count)
    {
        hash.AppendData(buffer, 0, count);
    }

    Console.WriteLine($"{Convert.ToHexStringLower(hash.GetHashAndReset())} {total} {watch.ElapsedMilliseconds} ms");
    return 0;
}
