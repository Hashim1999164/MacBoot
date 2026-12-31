using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace MacBoot.TestKit;

/// <summary>Apple's servers, made up. The list, the descriptions and the checksums are built the way the real ones are.</summary>
public sealed class FakeApple : HttpMessageHandler
{
    public const int PieceSize = 1000;
    private readonly StringBuilder _products = new();
    private int _count;

    /// <summary>What the servers have, by address.</summary>
    public ConcurrentDictionary<string, byte[]> Files { get; } = [];

    /// <summary>The path of everything that was asked for, and where the piece begins if it's only a piece.</summary>
    public ConcurrentQueue<(string Path, long? From)> Requests { get; } = [];

    /// <summary>Gets each question first, and may answer it, or fail. If it returns null, the usual answer follows.</summary>
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>> Before { get; set; } = (_, _) => Task.FromResult<HttpResponseMessage?>(null);

    /// <summary>The newest release that Apple has a list for.</summary>
    public int Newest { get; set; } = 27;

    public IEnumerable<long> Pieces => Requests.Where(request => request.From is not null).Select(request => request.From!.Value);

    public static byte[] Bytes(int size, int seed = 1)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    public FakeApple Add(string title, string version, string build, byte[] package, int intel = 2, int silicon = 4, string host = "swcdn.apple.com", string name = "InstallAssistant.pkg")
    {
        var folder = $"https://{host}/content/downloads/{_count++}/";
        Files[folder + name] = package;
        Files[folder + name + ".integrityDataV1"] = Containers.Chunklist(package, PieceSize);
        Files[$"https://swdist.apple.com/content/{_count}.English.dist"] = Encoding.UTF8.GetBytes($"""
            <?xml version="1.0" encoding="utf-8"?>
            <installer-gui-script minSpecVersion="2"><title>{title}</title>
            <auxinfo><dict><key>BUILD</key><string>{build}</string><key>VERSION</key><string>{version}</string></dict></auxinfo>
            <script><![CDATA[ var supportedBoardIDs = [{Models("Mac-", intel)}]; var supportedDeviceIDs = [{Models("J", silicon)}]; ]]></script></installer-gui-script>
            """);
        _products.Append($"""
            <key>{_count:000}-00000</key><dict><key>PostDate</key><date>2026-12-{_count:00}T18:00:00Z</date>
            <key>Packages</key><array>
            <dict><key>Size</key><integer>188</integer><key>URL</key><string>{folder}InstallInfo.plist</string></dict>
            <dict><key>Size</key><integer>{package.Length}</integer><key>URL</key><string>{folder}{name}</string><key>IntegrityDataURL</key><string>{folder}{name}.integrityDataV1</string></dict>
            </array><key>Distributions</key><dict><key>English</key><string>https://swdist.apple.com/content/{_count}.English.dist</string></dict></dict>
            """);
        return this;

        static string Models(string start, int count) => string.Join(',', Enumerable.Range(0, count).Select(i => $"'{start}{i}'"));
    }

    public static byte[] Pack(string text)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest))
        {
            gzip.Write(Encoding.UTF8.GetBytes(text));
        }

        return packed.ToArray();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var (address, range) = (request.RequestUri!.AbsoluteUri, request.Headers.Range?.Ranges.Single());
        Requests.Enqueue((request.RequestUri.AbsolutePath, range?.From));
        if (await Before(request, cancellationToken) is { } answer)
        {
            return answer;
        }

        await Task.Yield();
        if (address.StartsWith($"https://swscan.apple.com/content/catalogs/others/index-{Newest}-", StringComparison.Ordinal))
        {
            return Whole(Files.GetValueOrDefault("list") ?? Pack($"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0"><dict><key>CatalogVersion</key><integer>2</integer><key>Products</key><dict>{_products}</dict></dict></plist>
                """));
        }

        return !Files.TryGetValue(address, out var file) ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : range is null ? Whole(file)
            : Piece(file, (int)range.From!, (int)range.To!);
    }

    public static HttpResponseMessage Whole(byte[] contents) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(contents) };

    public static HttpResponseMessage Piece(byte[] file, int from, int to)
    {
        var content = new ByteArrayContent(file[from..(to + 1)]);
        content.Headers.ContentRange = new ContentRangeHeaderValue(from, to, file.Length);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }
}
