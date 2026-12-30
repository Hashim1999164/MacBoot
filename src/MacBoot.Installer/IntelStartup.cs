using System.Security.Cryptography;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Packages;
using MacBoot.Packages.Images;

namespace MacBoot.Installer;

/// <summary>
/// The files that let an Intel Mac start from the drive. Apple's packages hold them from macOS 11 to 26. macOS 27 doesn't
/// run on Intel Macs any more, and its packages have none of them.
///
/// How a Mac uses them: the firmware runs boot.efi, which reads com.apple.Boot.plist, loads the kernel, and tells it to
/// use BaseSystem.dmg as its disk. That recovery system finds .IAPhysicalMedia and opens the installer app it names.
/// </summary>
internal sealed class IntelStartup
{
    public const string BootFile = BootFolder + "/boot.efi";
    private const string BootFolder = "System/Library/CoreServices";
    private const string BootBase = BootFolder + "/bootbase.efi";
    private const string Kernel = "System/Library/KernelCollections/BootKernelExtensions.kc";
    private const string TrustCache = "Firmware/BaseSystem.dmg.x86.trustcache";
    private const string BaseSystem = "BaseSystem/BaseSystem.dmg";
    private const string Boot = "AssetData/boot/";
    private const string Booter = Boot + "Firmware/" + BootBase;
    private const string Manifests = Boot + "Firmware/Manifests/InstallerBoot/";
    private const string ChunklistName = "AssetData/Restore/BaseSystem.chunklist";
    private const string PlainBaseSystem = "AssetData/Restore/BaseSystem.dmg";
    private const string WrappedBaseSystem = "AssetData/payloadv2/basesystem_patches/x86_64BaseSystem.dmg";
    private readonly AssetArchive _assets;
    private readonly HfsPlusAttributes _attributes;
    private readonly Chunklist _chunklist;

    private IntelStartup(AssetArchive assets, HfsPlusAttributes attributes)
    {
        (_assets, _attributes, _chunklist) = (assets, attributes, new Chunklist(assets.ReadAll(ChunklistName, 1 << 20)));
        EstimatedSize = assets.SizeOf(Boot + Kernel) + _chunklist.ImageSize;
    }

    /// <summary>About how much space these files take up on the drive. The kernel and the recovery system are nearly all of it.</summary>
    public long EstimatedSize { get; }

    /// <summary>
    /// Null if there are none. Each package so far has either all of these files or not one, so when there's anything, the
    /// rest has to be there too. Otherwise reading them fails, instead of making a drive that an Intel Mac can't use.
    /// </summary>
    public static IntelStartup? Find(AssetArchive assets, HfsPlusAttributes attributes) =>
        new[] { Booter, Boot + Kernel, Boot + TrustCache, ChunklistName, PlainBaseSystem, WrappedBaseSystem }.Any(assets.Contains) ? new IntelStartup(assets, attributes) : null;

    /// <summary>
    /// Compares the startup files with the digests in Apple's boot manifest for installer drives. A match proves that
    /// these are the files Apple intends for this purpose, which matters because the package holds several variants.
    /// </summary>
    public void Check()
    {
        var digests = BootManifest.ReadDigests(_assets.ReadAll($"{Manifests}{BootFile}.x86legacyap.im4m", 1 << 20));
        foreach (var (component, name) in new[] { (BootManifest.Booter, Booter), (BootManifest.Kernel, Boot + Kernel), (BootManifest.TrustCache, Boot + TrustCache) })
        {
            using var file = _assets.Open(name);
            if (!digests.TryGetValue(component, out var expected) || !SHA384.HashData(file).AsSpan().SequenceEqual(expected))
            {
                throw new InvalidDataException($"\"{name}\" isn't the file named in Apple's boot manifest.");
            }
        }
    }

    public IEnumerable<MediaItem> Items()
    {
        yield return MediaItem.FromValues("Library/Preferences/SystemConfiguration/com.apple.Boot.plist", _attributes, new() { ["Kernel Flags"] = $"root-dmg=file:///{BaseSystem}" });
        yield return Asset($"{BootFolder}/SystemVersion.plist", Boot + "SystemVersion.plist");
        yield return Asset($"{BootFolder}/PlatformSupport.plist", Boot + "PlatformSupport.plist");

        // The package names this file "bootbase.efi". Apple's manifests sign it under both names.
        yield return Asset(BootFile, Booter);
        yield return Asset(BootBase, Booter);
        yield return Asset(Kernel, Boot + Kernel);
        yield return Asset(TrustCache, Boot + TrustCache);
        foreach (var path in new[] { BootFile, BootBase, Kernel, TrustCache })
        {
            // One manifest per Mac model with a T2 chip, named "<file>.<model>.im4m". The folder mirrors the drive.
            foreach (var name in _assets.Names.Where(name => IsManifestFor(name, path)).Order(StringComparer.Ordinal))
            {
                yield return Asset(name[Manifests.Length..], name);
            }
        }

        // The recovery system, checked against the same list the Mac's kernel uses.
        yield return Asset("BaseSystem/BaseSystem.chunklist", ChunklistName);
        yield return new MediaItem(BaseSystem, _attributes, _chunklist.ImageSize, () => _chunklist.Check(OpenBaseSystem(), "BaseSystem.dmg"));
    }

    private static bool IsManifestFor(string name, string path)
    {
        var start = $"{Manifests}{path}.";
        return name.StartsWith(start, StringComparison.Ordinal) && name.EndsWith(".im4m", StringComparison.Ordinal)
            && name[start.Length..^".im4m".Length].All(char.IsAsciiLetterOrDigit);
    }

    private Stream OpenBaseSystem() => _assets.Contains(PlainBaseSystem)
        ? _assets.Open(PlainBaseSystem)
        : WrappedImage.Open(_assets.Open(WrappedBaseSystem), _assets.SizeOf(WrappedBaseSystem), "BaseSystem.dmg");

    private MediaItem Asset(string path, string name) => new(path, _attributes, _assets.SizeOf(name), () => _assets.Open(name));
}
