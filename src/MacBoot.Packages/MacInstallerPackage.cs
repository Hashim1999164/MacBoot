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
///
/// Every version so far consists of the same parts: a description, the installer app, and a disk image with macOS in it.
/// A drive needs the app and the whole file, and only an Intel Mac needs anything from inside the image. So a macOS that's
/// newer than MacBoot may look different in there and can still be used.
/// </summary>
public sealed class MacInstallerPackage : IDisposable
{
    private const string IdentifierPrefix = "com.apple.pkg.InstallAssistant";
    private const string ImageName = "SharedSupport.dmg";
    private const string AppFolder = "Applications/";

    /// <summary>
    /// The newest release whose package MacBoot knows from the inside, as the first number of its build: macOS 27. Something
    /// strange in there means damage up to this one, and news from Apple in any later one.
    /// </summary>
    private const int NewestKnownRelease = 26;
    private readonly XarArchive _archive;

    private MacInstallerPackage(ByteSource file, XarArchive archive, Description description, UpdateImage? image)
    {
        (File, _archive, AppName, AppSize, PackageVersion) = (file, archive, description.AppName, description.AppSize, description.Version);
        (Version, Build, Assets) = (image?.Version, image?.Build ?? description.Build, image?.Assets);
    }

    /// <summary>For example "macOS Big Sur".</summary>
    public string Name
    {
        get
        {
            const string Start = "Install ";
            var name = Path.GetFileNameWithoutExtension(AppName);
            return name.StartsWith(Start, StringComparison.Ordinal) ? name[Start.Length..] : name;
        }
    }

    /// <summary>For example "Install macOS Big Sur.app".</summary>
    public string AppName { get; }

    /// <summary>About how many bytes the app takes up without the macOS files, according to the package's description.</summary>
    public long AppSize { get; }

    /// <summary>For example "11.7.11". Null if this macOS is newer than MacBoot and keeps its version somewhere else.</summary>
    public string? Version { get; }

    /// <summary>For example "20G1443".</summary>
    public string Build { get; }

    /// <summary>The version of the package itself, for example "20.6.1443".</summary>
    public string PackageVersion { get; }

    /// <summary>
    /// When Apple made the package. It's also the date of the files MacBoot adds, so that a drive made earlier can be
    /// compared with its package again. A package without a date gets the first day of the century.
    /// </summary>
    public DateTimeOffset Created => _archive.Created ?? new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The whole .pkg file.</summary>
    public ByteSource File { get; }

    /// <summary>The archive that holds macOS and its startup files. Null if this macOS is newer than MacBoot and packed differently.</summary>
    public AssetArchive? Assets { get; }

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
        Assets?.Dispose();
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

        var description = ReadDescription(archive);
        if (!archive.Members.ContainsKey(ImageName))
        {
            throw new MacBootException(description.Release > NewestKnownRelease ? Problems.UnknownInstaller : Problems.OldInstaller);
        }

        if (!trust.IsSignedByApple(archive))
        {
            throw new MacBootException(Problems.UntrustedPackage);
        }

        return new MacInstallerPackage(file, archive, description, OpenImage(file, archive, description.Release));
    }

    /// <summary>
    /// The signature covers the parts of the archive, and the disk image is one of them. So MacBoot goes by the description
    /// at the end of that part. A Mac opens the whole package as a disk image and goes by the last bytes of the file, which
    /// nothing covers. They have to say the same, or somebody has added something that Apple never signed. That goes for any
    /// macOS, however new: the installer app opens the whole package as that image, and can't install anything without it.
    /// </summary>
    private static UpdateImage? OpenImage(ByteSource file, XarArchive archive, int release)
    {
        var member = archive.Members[ImageName];
        var image = archive.OpenArchived(member);
        if (!UdifImage.IsWhatTheEndDescribes(file, image, archive.PositionOf(member)))
        {
            var error = new InvalidDataException("The end of the file doesn't describe the disk image that Apple signed.");
            throw release > NewestKnownRelease ? new MacBootException(Problems.UnknownInstaller, error) : error;
        }

        try
        {
            return new UpdateImage(image);
        }
        catch (Exception error) when (release > NewestKnownRelease && error is InvalidDataException or EndOfStreamException)
        {
            // If it's damage after all, Check finds it, and that always runs before anything is written.
            Log.Write($"This macOS is newer than MacBoot and packed in a way that MacBoot doesn't know ({error.GetType().Name}).");
            return null;
        }
    }

    private static Description ReadDescription(XarArchive archive)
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

        const string Start = "./" + AppFolder;
        const string End = ".app";
        var path = info.Element("bundle")?.Attribute("path")?.Value ?? string.Empty;
        if (!path.StartsWith(Start, StringComparison.Ordinal) || !path.EndsWith(End, StringComparison.Ordinal) || path.Length <= Start.Length + End.Length
            || path[Start.Length..].Contains('/') || ReadNumber(info.Element("payload")?.Attribute("installKBytes")?.Value) is not { } kibibytes)
        {
            throw new MacBootException(Problems.UnknownInstaller);
        }

        // The package counts with numbers where a build has a letter: "20.6.1443" is build 20G1443. That was checked with
        // packages of macOS 11 to 27. Without such a version, nobody can tell which release this is, so it isn't a new one.
        var version = info.Attribute("version")?.Value ?? string.Empty;
        var numbers = version.Split('.').Select(ReadNumber).ToList();
        return numbers is [{ } release, { } letter and < 26, { } number, ..]
            ? new Description(path[Start.Length..], kibibytes * 1024L, version, release, $"{release}{(char)('A' + letter)}{number}")
            : new Description(path[Start.Length..], kibibytes * 1024L, version, 0, version);
    }

    private static int? ReadNumber(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private XarMember Member(string name) =>
        _archive.Members.GetValueOrDefault(name) ?? throw new InvalidDataException($"The package has no \"{name}\".");

    /// <summary>What the package says about itself, in a part that Apple's signature covers.</summary>
    /// <param name="Release">The first number of the build. macOS 11 is 20, and each year adds one. Zero if it's not known.</param>
    private sealed record Description(string AppName, long AppSize, string Version, int Release, string Build);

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
