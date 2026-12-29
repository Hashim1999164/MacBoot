using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Packages.Compression;
using MacBoot.Packages.Images;
using MacBoot.Packages.Xar;

namespace MacBoot.Packages;

/// <summary>
/// An official macOS installer: the InstallAssistant.pkg that Apple publishes for macOS 11 and later. Opening one
/// reads a few megabytes at most. <see cref="Check"/> reads all of it.
/// </summary>
public sealed class MacInstallerPackage : IDisposable
{
    private const string IdentifierPrefix = "com.apple.pkg.InstallAssistant";
    private const string ImageName = "SharedSupport.dmg";
    private const string AppFolder = "Applications/";
    private readonly XarArchive _archive;

    private MacInstallerPackage(ByteSource file, XarArchive archive, UpdateImage image, string appName, long appSize)
    {
        (File, _archive, AppName, AppSize, Version, Build) = (file, archive, appName, appSize, image.Version, image.Build);
        Assets = image.OpenArchive();
    }

    /// <summary>For example "macOS Big Sur".</summary>
    public string Name => Path.GetFileNameWithoutExtension(AppName)["Install ".Length..];

    /// <summary>For example "Install macOS Big Sur.app".</summary>
    public string AppName { get; }

    /// <summary>About how many bytes the app takes up without the macOS files, according to the package's description.</summary>
    public long AppSize { get; }

    /// <summary>For example "11.7.11".</summary>
    public string Version { get; }

    /// <summary>For example "20G1443".</summary>
    public string Build { get; }

    /// <summary>
    /// When Apple made the package. It's also the date of the files MacBoot adds, so that a drive made earlier can be
    /// compared with its package again. A package without a date gets the first day of the century.
    /// </summary>
    public DateTimeOffset Created => _archive.Created ?? new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The whole .pkg file.</summary>
    public ByteSource File { get; }

    /// <summary>The archive that holds macOS and its startup files.</summary>
    public AssetArchive Assets { get; }

    public static MacInstallerPackage Open(string path)
    {
        ByteSource file;
        try
        {
            file = new FileSource(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new MacBootException(Problems.FileUnreadable, error);
        }

        return Open(file);
    }

    /// <summary>Takes ownership of <paramref name="file"/>, also when it throws.</summary>
    public static MacInstallerPackage Open(ByteSource file) => Open(file, PackageTrust.Apple);

    internal static MacInstallerPackage Open(ByteSource file, PackageTrust trust)
    {
        try
        {
            return Identify(file, trust);
        }
        catch (Exception error)
        {
            file.Dispose();
            throw error switch
            {
                InvalidDataException or EndOfStreamException => new MacBootException(Problems.DamagedPackage, error),
                IOException => new MacBootException(Problems.FileUnreadable, error),
                _ => error,
            };
        }
    }

    /// <summary>The installer app, as the entries of its archive. Paths start with <see cref="AppName"/>.</summary>
    public CpioReader OpenApp()
    {
        var payload = Member("Payload");
        var magic = _archive.OpenArchived(payload).ReadBytes(0, 4).AsSpan();
        var stream = _archive.Open(payload);
        return magic.SequenceEqual(PbzxStream.Magic) ? new CpioReader(new PbzxStream(stream))
            : magic.StartsWith((ReadOnlySpan<byte>)[0x1F, 0x8B]) ? new CpioReader(new GZipStream(stream, CompressionMode.Decompress))
            : throw new InvalidDataException("The package's payload uses an unknown compression.");
    }

    /// <summary>The path of an entry of <see cref="OpenApp"/> on the installer drive, or null if it doesn't belong there.</summary>
    public static string? PathOnDrive(CpioEntry entry) =>
        entry.Path.StartsWith(AppFolder, StringComparison.Ordinal) ? entry.Path[AppFolder.Length..] : null;

    /// <summary>
    /// Reads the whole file and compares every part with the checksums Apple signed. Returns the SHA-256 of the file,
    /// so that whoever copies it later can prove it copied the same bytes.
    /// </summary>
    public byte[] Check(IProgress<long>? progress, CancellationToken cancel)
    {
        const int BufferSize = 4 << 20;
        using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var parts = _archive.Members.Values.Select(member => new PartHash(member, _archive.PositionOf(member))).ToList();
        try
        {
            var (current, next) = (new byte[BufferSize], new byte[BufferSize]);
            var length = Read(0, current);
            for (long position = 0; length > 0;)
            {
                cancel.ThrowIfCancellationRequested();

                // Reading the next block while hashing this one keeps both the disk and the processor busy.
                var (start, block, reading) = (position, current.AsMemory(0, length), next);
                var read = Task.Run(() => Read(start + block.Length, reading), CancellationToken.None);
                Parallel.Invoke(() => whole.AppendData(block.Span), () => parts.ForEach(part => part.Append(start, block.Span)));
                position += length;
                progress?.Report(position);
                length = read.GetAwaiter().GetResult();
                (current, next) = (next, current);
            }

            if (parts.Find(part => !part.Matches()) is { } damaged)
            {
                throw new MacBootException(Problems.DamagedPackage, new InvalidDataException($"\"{damaged.Name}\" doesn't match its checksum."));
            }

            return whole.GetHashAndReset();
        }
        catch (IOException error)
        {
            throw new MacBootException(Problems.FileUnreadable, error);
        }
        finally
        {
            parts.ForEach(part => part.Dispose());
        }

        int Read(long offset, byte[] buffer)
        {
            var count = (int)Math.Min(buffer.Length, File.Length - offset);
            File.ReadExactly(offset, buffer.AsSpan(0, count));
            return count;
        }
    }

    public void Dispose()
    {
        Assets.Dispose();
        File.Dispose();
    }

    private static MacInstallerPackage Identify(ByteSource file, PackageTrust trust)
    {
        if (file.Length < 4 || !file.ReadBytes(0, 4).AsSpan().SequenceEqual(XarArchive.Magic))
        {
            throw new MacBootException(Problems.NotAPackage);
        }

        var archive = new XarArchive(file);
        if (archive.MissingBytes > 0)
        {
            throw new MacBootException(Problems.Incomplete(archive.MissingBytes));
        }

        var (appName, appSize) = ReadDescription(archive);
        if (!archive.Members.ContainsKey(ImageName))
        {
            throw new MacBootException(Problems.OldInstaller);
        }

        if (!trust.IsSignedByApple(archive))
        {
            throw new MacBootException(Problems.UntrustedPackage);
        }

        return new MacInstallerPackage(file, archive, OpenImage(file, archive), appName, appSize);
    }

    /// <summary>
    /// The signature covers the parts of the archive, and the disk image is one of them. So MacBoot goes by the description
    /// at the end of that part. A Mac opens the whole package as a disk image and goes by the last bytes of the file, which
    /// nothing covers. They have to say the same, or somebody has added something that Apple never signed.
    /// </summary>
    private static UpdateImage OpenImage(ByteSource file, XarArchive archive)
    {
        var member = archive.Members[ImageName];
        var image = archive.OpenArchived(member);
        var contents = new UpdateImage(image);
        return UdifImage.IsWhatTheEndDescribes(file, image, archive.PositionOf(member))
            ? contents
            : throw new InvalidDataException("The end of the file doesn't describe the disk image that Apple signed.");
    }

    private static (string AppName, long AppSize) ReadDescription(XarArchive archive)
    {
        // A package made of several packages has a "Distribution" file and no "PackageInfo" of its own.
        if (!archive.Members.TryGetValue("PackageInfo", out var member))
        {
            throw new MacBootException(Problems.NotAnInstaller);
        }

        var info = SafeXml.Load(archive.ReadAll(member, 1 << 20), SafeXml.Doctype.Refuse);
        if (info.Attribute("identifier")?.Value.StartsWith(IdentifierPrefix, StringComparison.Ordinal) != true)
        {
            throw new MacBootException(Problems.NotAnInstaller);
        }

        const string Start = "./" + AppFolder + "Install ";
        var path = info.Element("bundle")?.Attribute("path")?.Value ?? string.Empty;
        var size = info.Element("payload")?.Attribute("installKBytes")?.Value;
        return path.StartsWith(Start, StringComparison.Ordinal) && path.EndsWith(".app", StringComparison.Ordinal) && !path[Start.Length..].Contains('/')
            && int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var kibibytes)
            ? (path[("./" + AppFolder).Length..], kibibytes * 1024L)
            : throw new MacBootException(Problems.UnknownInstaller);
    }

    private XarMember Member(string name) =>
        _archive.Members.GetValueOrDefault(name) ?? throw new InvalidDataException($"The package has no \"{name}\".");

    /// <summary>Checks one part of the file while blocks of the whole file go past.</summary>
    private sealed class PartHash(XarMember member, long start) : IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(member.Algorithm);

        public string Name => member.Path;

        public void Append(long blockStart, ReadOnlySpan<byte> block)
        {
            var from = Math.Max(start, blockStart);
            var to = Math.Min(start + member.ArchivedSize, blockStart + block.Length);
            if (from < to)
            {
                _hash.AppendData(block[(int)(from - blockStart)..(int)(to - blockStart)]);
            }
        }

        public bool Matches() => _hash.GetHashAndReset().AsSpan().SequenceEqual(member.ArchivedHash);

        public void Dispose() => _hash.Dispose();
    }
}
