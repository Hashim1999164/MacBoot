using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Packages;

namespace MacBoot.Installer;

/// <summary>
/// Decides what goes on an installer drive, and where in Apple's package each part comes from. It goes by what's in the
/// package and never by the version of macOS. docs/FEASIBILITY.md explains how each path was established.
///
/// Every drive gets three things: the installer app, the whole package inside it, byte for byte, because the app installs
/// macOS from there, and the marker .IAPhysicalMedia, which names the app. That's all a Mac with Apple silicon needs. It
/// always begins to start from its own disk. The startup options there list every drive with that marker, and the Mac takes
/// the rest from the app. The firmware of an Intel Mac starts from the drive itself, and <see cref="IntelStartup"/> adds the
/// files for that if there are any.
/// </summary>
public sealed class InstallerMedia
{
    private const string VolumeIcon = ".VolumeIcon.icns";
    private const int MaxIconSize = 32 << 20;
    private readonly MacInstallerPackage _package;
    private readonly HfsPlusAttributes _attributes;
    private readonly IntelStartup? _intel;

    public InstallerMedia(MacInstallerPackage package)
    {
        _package = package;
        _attributes = new HfsPlusAttributes(0x1A4, 0, 0, package.Created);
        try
        {
            _intel = package.Assets is { } assets ? IntelStartup.Find(assets, _attributes) : null;
        }
        catch (InvalidDataException error)
        {
            throw new MacBootException(Problems.UnknownInstaller, error);
        }
    }

    private string PackagePath => $"{_package.AppName}/Contents/SharedSupport/SharedSupport.dmg";

    /// <summary>What Apple's own tool calls the volume, for example "Install macOS Big Sur".</summary>
    public string VolumeName => System.IO.Path.GetFileNameWithoutExtension(_package.AppName);

    /// <summary>The program that an Intel Mac starts from the drive. Null if the package has nothing for Intel Macs.</summary>
    public string? BootFile => _intel is null ? null : IntelStartup.BootFile;

    /// <summary>What everything except the package will take up, judged without unpacking anything.</summary>
    public long EstimatedSize => _package.AppSize + (_intel?.EstimatedSize ?? 0);

    /// <summary>Makes sure that the files an Intel Mac starts from are the ones that Apple intends for installer drives.</summary>
    public void CheckBootFiles() => _intel?.Check();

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
        foreach (var item in new[] { Marker() }.Concat(_intel?.Items() ?? []).Concat(AppItems()))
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

    /// <summary>
    /// Says that this is an installer drive, and which app to open. A Mac with Apple silicon doesn't list the drive if one of
    /// the three is missing. It takes any version and build, so a number in the wrong style does no harm.
    /// </summary>
    private MediaItem Marker() => MediaItem.FromValues(".IAPhysicalMedia", _attributes, new()
    {
        ["AppName"] = _package.AppName,
        ["ProductBuildVersion"] = _package.Build,
        ["ProductVersion"] = _package.Version ?? _package.PackageVersion,
    });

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
}
