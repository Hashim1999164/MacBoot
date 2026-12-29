using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Packages;
using MacBoot.Packages.Images;

namespace MacBoot.Installer;

/// <summary>One thing to put on the drive: a file that can be opened once, a link with a target, or a folder with neither.</summary>
public sealed record MediaItem(string Path, HfsPlusAttributes Attributes, long Size = 0, Func<Stream>? Open = null, string? Target = null)
{
    public bool IsFolder => Open is null && Target is null;
}

/// <summary>
/// Decides what goes on an installer drive, and where in Apple's package each part comes from. This is the layout for
/// macOS 11 to 26 on Intel Macs; docs/FEASIBILITY.md explains how each path was established.
///
/// How a Mac uses it: the firmware runs boot.efi, which reads com.apple.Boot.plist, loads the kernel, and tells it to
/// use BaseSystem.dmg as its disk. That recovery system finds .IAPhysicalMedia and opens the installer app it names.
/// The app installs macOS from SharedSupport.dmg, which has to be the whole package file, byte for byte.
/// </summary>
public sealed class InstallerMedia
{
    public const string BootFolder = "System/Library/CoreServices";
    public const string BootFile = "boot.efi";
    private const string Kernel = "System/Library/KernelCollections/BootKernelExtensions.kc";
    private const string TrustCache = "Firmware/BaseSystem.dmg.x86.trustcache";
    private const string BaseSystem = "BaseSystem/BaseSystem.dmg";
    private const string Boot = "AssetData/boot/";
    private const string Booter = Boot + "Firmware/System/Library/CoreServices/bootbase.efi";
    private const string Manifests = Boot + "Firmware/Manifests/InstallerBoot/";
    private const string ChunklistName = "AssetData/Restore/BaseSystem.chunklist";
    private const string PlainBaseSystem = "AssetData/Restore/BaseSystem.dmg";
    private const string WrappedBaseSystem = "AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg";
    private const string VolumeIcon = ".VolumeIcon.icns";
    private const int MaxIconSize = 32 << 20;
    private readonly MacInstallerPackage _package;
    private readonly HfsPlusAttributes _attributes;

    public InstallerMedia(MacInstallerPackage package)
    {
        _package = package;
        _attributes = new HfsPlusAttributes(0x1A4, 0, 0, package.Created);
        if (!package.Assets.Contains(Booter))
        {
            throw new MacBootException(Problems.NoIntelSupport);
        }

        try
        {
            EstimatedSize = package.AppSize + package.Assets.SizeOf(Boot + Kernel) + ReadChunklist().ImageSize;
        }
        catch (InvalidDataException error)
        {
            throw new MacBootException(Problems.UnknownInstaller, error);
        }
    }

    private string PackagePath => $"{_package.AppName}/Contents/SharedSupport/SharedSupport.dmg";

    /// <summary>What Apple's own tool calls the volume, for example "Install macOS Big Sur".</summary>
    public string VolumeName => System.IO.Path.GetFileNameWithoutExtension(_package.AppName);

    /// <summary>What everything except the package will take up, judged without unpacking anything.</summary>
    public long EstimatedSize { get; }

    /// <summary>
    /// Compares the startup files with the digests in Apple's boot manifest for installer drives. A match proves that
    /// these are the files Apple intends for this purpose, which matters because the package holds several variants.
    /// </summary>
    public void CheckBootFiles()
    {
        var digests = BootManifest.ReadDigests(_package.Assets.ReadAll($"{Manifests}{BootFolder}/{BootFile}.x86legacyap.im4m", 1 << 20));
        foreach (var (component, name) in new[] { (BootManifest.Booter, Booter), (BootManifest.Kernel, Boot + Kernel), (BootManifest.TrustCache, Boot + TrustCache) })
        {
            using var file = _package.Assets.Open(name);
            if (!digests.TryGetValue(component, out var expected) || !SHA384.HashData(file).AsSpan().SequenceEqual(expected))
            {
                throw new InvalidDataException($"\"{name}\" isn't the file named in Apple's boot manifest.");
            }
        }
    }

    /// <summary>
    /// Everything on the drive, in the order it's written. Files come straight out of the package, so each has to be
    /// opened and read before moving to the next, or not at all.
    /// </summary>
    /// <param name="packageHash">
    /// The package's SHA-256 from <see cref="MacInstallerPackage.Check"/>, to prove that the same bytes are copied.
    /// Without it, the copy of the package is left out, and everything else stays the same.
    /// </param>
    public IEnumerable<MediaItem> Items(byte[]? packageHash)
    {
        var folders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in BootItems().Concat(AppItems()))
        {
            foreach (var folder in MissingFolders(item.Path, folders))
            {
                yield return folder;
            }

            if (item.IsFolder && !folders.Add(item.Path))
            {
                throw new InvalidDataException($"The folder \"{item.Path}\" comes after its contents.");
            }

            yield return item;
        }

        foreach (var folder in MissingFolders(PackagePath, folders))
        {
            yield return folder;
        }

        if (packageHash is not null)
        {
            yield return PackageItem(packageHash);
        }
    }

    /// <summary>The package itself, whole, placed where the installer app looks for the macOS files.</summary>
    public MediaItem PackageItem(byte[] hash) => new(PackagePath, _attributes, _package.File.Length,
        () => CheckedStream.WithHash(_package.File.OpenStream(), _package.File.Length, "InstallAssistant.pkg", HashAlgorithmName.SHA256, hash));

    /// <summary>Paths that MacBoot chooses itself don't come with entries for the folders they're in.</summary>
    private IEnumerable<MediaItem> MissingFolders(string path, HashSet<string> known)
    {
        for (var slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
        {
            if (known.Add(path[..slash]))
            {
                yield return new MediaItem(path[..slash], _attributes with { Permissions = 0x1ED });
            }
        }
    }

    private IEnumerable<MediaItem> BootItems()
    {
        yield return Text(".IAPhysicalMedia", new()
        {
            ["AppName"] = _package.AppName,
            ["ProductBuildVersion"] = _package.Build,
            ["ProductVersion"] = _package.Version,
        });
        yield return Text("Library/Preferences/SystemConfiguration/com.apple.Boot.plist", new() { ["Kernel Flags"] = $"root-dmg=file:///{BaseSystem}" });
        yield return Asset($"{BootFolder}/SystemVersion.plist", Boot + "SystemVersion.plist");
        yield return Asset($"{BootFolder}/PlatformSupport.plist", Boot + "PlatformSupport.plist");

        // The package names this file "bootbase.efi". Apple's manifests sign it under both names.
        yield return Asset($"{BootFolder}/{BootFile}", Booter);
        yield return Asset($"{BootFolder}/bootbase.efi", Booter);
        yield return Asset(Kernel, Boot + Kernel);
        yield return Asset(TrustCache, Boot + TrustCache);
        foreach (var path in new[] { $"{BootFolder}/{BootFile}", $"{BootFolder}/bootbase.efi", Kernel, TrustCache })
        {
            // One manifest per Mac model with a T2 chip, named "<file>.<model>.im4m". The folder mirrors the drive.
            foreach (var name in _package.Assets.Names.Where(name => IsManifestFor(name, path)).Order(StringComparer.Ordinal))
            {
                yield return Asset(name[Manifests.Length..], name);
            }
        }

        yield return Asset("BaseSystem/BaseSystem.chunklist", ChunklistName);
        yield return BaseSystemItem();
    }

    /// <summary>The installer app exactly as Apple packed it: one extra or missing file would break its signature.</summary>
    private IEnumerable<MediaItem> AppItems()
    {
        byte[]? icon = null;
        using var app = _package.OpenApp();
        while (app.Next() is { } entry)
        {
            if (MacInstallerPackage.PathOnDrive(entry) is not { } path)
            {
                continue;
            }

            if (!path.StartsWith(_package.AppName + "/", StringComparison.Ordinal) && path != _package.AppName)
            {
                throw new InvalidDataException($"\"{path}\" lies outside the installer app.");
            }

            var attributes = new HfsPlusAttributes(entry.Mode & 0xFFF, entry.UserId, entry.GroupId, entry.Modified);
            if (entry.IsFile && path == $"{_package.AppName}/Contents/Resources/InstallAssistant.icns" && entry.Size <= MaxIconSize)
            {
                icon = new byte[entry.Size];
                app.Contents.ReadExactly(icon);
                yield return new MediaItem(path, attributes, icon.Length, () => new MemoryStream(icon));
            }
            else
            {
                yield return entry.IsFolder ? new MediaItem(path, attributes)
                    : entry.IsLink ? new MediaItem(path, attributes, entry.Size, Target: app.ReadLinkTarget(entry))
                    : new MediaItem(path, attributes, entry.Size, () => app.Contents);
            }
        }

        // The picture next to the drive's name when a Mac starts up. Apple's tool uses the installer's own icon too.
        if (icon is not null)
        {
            yield return new MediaItem(VolumeIcon, _attributes, icon.Length, () => new MemoryStream(icon));
        }
    }

    private static bool IsManifestFor(string name, string path)
    {
        var start = $"{Manifests}{path}.";
        return name.StartsWith(start, StringComparison.Ordinal) && name.EndsWith(".im4m", StringComparison.Ordinal)
            && name[start.Length..^".im4m".Length].All(char.IsAsciiLetterOrDigit);
    }

    /// <summary>The recovery system the Mac starts from, checked against the same list the Mac's kernel uses.</summary>
    private MediaItem BaseSystemItem()
    {
        var chunklist = ReadChunklist();
        return new MediaItem(BaseSystem, _attributes, chunklist.ImageSize, () => chunklist.Check(OpenBaseSystem(), "BaseSystem.dmg"));
    }

    private Stream OpenBaseSystem() => _package.Assets.Contains(PlainBaseSystem)
        ? _package.Assets.Open(PlainBaseSystem)
        : WrappedImage.Open(_package.Assets.Open(WrappedBaseSystem), _package.Assets.SizeOf(WrappedBaseSystem), "BaseSystem.dmg");

    private Chunklist ReadChunklist() => new(_package.Assets.ReadAll(ChunklistName, 1 << 20));

    private MediaItem Asset(string path, string name) => new(path, _attributes, _package.Assets.SizeOf(name), () => _package.Assets.Open(name));

    private MediaItem Text(string path, Dictionary<string, string> values)
    {
        var contents = PropertyList.Write(values);
        return new MediaItem(path, _attributes, contents.Length, () => new MemoryStream(contents));
    }
}
