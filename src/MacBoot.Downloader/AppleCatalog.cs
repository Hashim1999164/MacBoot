using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using MacBoot.Core;

namespace MacBoot.Downloader;

/// <summary>
/// Apple's list of everything that Software Update offers, with the installers for macOS in it. Macs read the same list. How
/// its address is put together, and which entries are installers, is known from the lists themselves (docs/FEASIBILITY.md).
/// </summary>
public static partial class AppleCatalog
{
    private const int MaxPacked = 32 << 20;
    private const int MaxUnpacked = 64 << 20;
    private const int MaxDescription = 1 << 20;
    private const long MaxPackage = 100L << 30;

    /// <summary>
    /// The releases that the address of a list names. The first one may not exist yet. As soon as it does, its list also holds
    /// everything older, so MacBoot finds the next macOS without having to be changed.
    /// </summary>
    private static readonly int[] _releases = [28, 27, 26, 15, 14, 13, 12];

    /// <summary>All complete installers, the newest version first. Installers before macOS 11 are made of many files, and MacBoot can't use those.</summary>
    public static async Task<IReadOnlyList<MacInstaller>> ReadAsync(AppleServer server, CancellationToken cancel)
    {
        try
        {
            var entries = Find(PropertyList.ReadDictionary(await ReadListAsync(server, cancel)));
            var installers = new Described?[entries.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, entries.Count), new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = cancel }, async (i, stop) =>
                installers[i] = await server.ReadAsync(entries[i].Description, MaxDescription, stop) is { } text ? Describe(entries[i], text) : null);
            var found = installers.OfType<Described>().ToList();
            Log.Write($"Apple's list has {found.Count} installers that MacBoot can use, of {entries.Count}.");
            return found.Count == 0
                ? throw new MacBootException(Problems.AppleAnswerUnknown)
                : [.. from item in found
                      let most = found.Where(other => other.Installer.Version == item.Installer.Version).Max(other => other.Models)
                      let installer = item.Installer with { IsForFewMacs = item.Models * 2 < most }
                      orderby Version.Parse(installer.Version) descending, installer.IsForFewMacs, installer.Published descending
                      select installer];
        }
        catch (InvalidDataException error)
        {
            throw new MacBootException(Problems.AppleAnswerUnknown, error);
        }
    }

    private static async Task<byte[]> ReadListAsync(AppleServer server, CancellationToken cancel)
    {
        for (var skip = 0; skip < _releases.Length; skip++)
        {
            var address = new Uri($"https://swscan.apple.com/content/catalogs/others/index-{string.Join('-', _releases.Skip(skip))}"
                + "-10.16-10.15-10.14-10.13-10.12-10.11-10.10-10.9-mountainlion-lion-snowleopard-leopard.merged-1.sucatalog.gz");
            if (await server.ReadAsync(address, MaxPacked, cancel) is { } packed)
            {
                return Unpack(packed);
            }
        }

        throw new MacBootException(Problems.AppleAnswerUnknown);
    }

    private static byte[] Unpack(byte[] packed)
    {
        using var list = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress);
        using var all = new MemoryStream();
        var part = new byte[1 << 16];
        for (int count; (count = list.Read(part)) > 0;)
        {
            all.Write(part, 0, count);
            if (all.Length > MaxUnpacked)
            {
                throw new InvalidDataException("The list is too large.");
            }
        }

        return all.ToArray();
    }

    /// <summary>Everything that has a complete package. What's incomplete, or not on Apple's servers, is left out.</summary>
    private static List<Entry> Find(Dictionary<string, object> list)
    {
        var entries = new List<Entry>();
        foreach (var product in (list.GetValueOrDefault("Products") as Dictionary<string, object>)?.Values.OfType<Dictionary<string, object>>() ?? [])
        {
            var package = (product.GetValueOrDefault("Packages") as List<object>)?.OfType<Dictionary<string, object>>()
                .FirstOrDefault(file => Address(file, "URL")?.AbsolutePath.EndsWith("/InstallAssistant.pkg", StringComparison.Ordinal) == true);
            if (package is not null && Address(package, "IntegrityDataURL") is { } checksums && package.GetValueOrDefault("Size") is long and > 0 and <= MaxPackage and var size
                && product.GetValueOrDefault("PostDate") is DateTime published && product.GetValueOrDefault("Distributions") is Dictionary<string, object> descriptions
                && (Address(descriptions, "English") ?? Address(descriptions, "en")) is { } description)
            {
                entries.Add(new Entry(Address(package, "URL")!, checksums, size, published, description));
            }
        }

        return entries;
    }

    private static Uri? Address(Dictionary<string, object> values, string key) =>
        values.GetValueOrDefault(key) is string text && Uri.TryCreate(text, UriKind.Absolute, out var address) && AppleServer.IsApples(address) ? address : null;

    /// <summary>
    /// The description is a script for Apple's Installer. MacBoot reads the name, the version and the build from it, and the
    /// models that the script allows, but never runs anything. The first three become the name of a file, so they have to look
    /// the way Apple writes them.
    /// </summary>
    private static Described? Describe(Entry entry, byte[] text)
    {
        var root = SafeXml.Load(text, SafeXml.Doctype.Refuse);
        var title = root.Element("title")?.Value.Trim() ?? string.Empty;
        var (version, build) = (Value(root, "VERSION"), Value(root, "BUILD"));
        if (!TitlePattern().IsMatch(title) || !VersionPattern().IsMatch(version) || !BuildPattern().IsMatch(build))
        {
            Log.Write("An installer in Apple's list has no name or version that MacBoot understands.");
            return null;
        }

        var (intel, silicon) = (Models(root.Value, "supportedBoardIDs"), Models(root.Value, "supportedDeviceIDs"));
        return new Described(new MacInstaller(title, version, build, entry.Published, entry.Size, entry.Package, entry.Checksums, intel > 0, false), intel + silicon);
    }

    private static string Value(XElement root, string key) =>
        root.Element("auxinfo")?.Element("dict")?.Elements("key").FirstOrDefault(element => element.Value == key)?.ElementsAfterSelf().FirstOrDefault()?.Value.Trim() ?? string.Empty;

    private static int Models(string script, string list) =>
        Regex.Match(script, $@"\b{list}\s*=\s*\[([^\]]*)\]", RegexOptions.CultureInvariant) is { Success: true } match ? match.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length : 0;

    [GeneratedRegex(@"^macOS( [A-Za-z0-9]{1,20}){1,5}\z")]
    private static partial Regex TitlePattern();

    [GeneratedRegex(@"^[0-9]{2}(\.[0-9]{1,3}){1,2}\z")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^[0-9]{2}[A-Z][0-9]{1,5}[a-z]?\z")]
    private static partial Regex BuildPattern();

    private sealed record Entry(Uri Package, Uri Checksums, long Size, DateTime Published, Uri Description);

    /// <param name="Models">How many models of Macs the installer is for.</param>
    private sealed record Described(MacInstaller Installer, int Models);
}
