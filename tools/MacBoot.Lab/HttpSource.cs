using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using MacBoot.Core;

namespace MacBoot.Lab;

/// <summary>
/// Reads small parts of a package straight from Apple's server, so formats can be studied without downloading 12 GB.
/// Blocks are cached on disk. The app itself never does this.
/// </summary>
internal sealed class HttpSource : ByteSource
{
    private const int BlockSize = 256 * 1024;
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly Uri _url;
    private readonly string _cache;
    private readonly long _limit;
    private long _fetched;

    public HttpSource(Uri url, string cacheRoot, long limit)
    {
        if (url.Scheme != Uri.UriSchemeHttps || !url.Host.EndsWith(".apple.com", StringComparison.Ordinal))
        {
            throw new ArgumentException("Only https addresses at apple.com are allowed.");
        }

        (_url, _limit) = (url, limit);
        _cache = Path.Combine(cacheRoot, Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(url.ToString())))[..16]);
        Directory.CreateDirectory(_cache);
        var sizeFile = Path.Combine(_cache, "size");
        if (!File.Exists(sizeFile))
        {
            using var response = Request(0, 0);
            File.WriteAllText(sizeFile, response.Content.Headers.ContentRange!.Length!.Value.ToString());
        }

        Length = long.Parse(File.ReadAllText(sizeFile));
    }

    public override long Length { get; }

    public long Fetched => _fetched;

    protected override void ReadCore(long offset, Span<byte> buffer)
    {
        while (buffer.Length > 0)
        {
            var block = offset / BlockSize;
            var bytes = Block(block);
            var inside = (int)(offset - block * BlockSize);
            var count = Math.Min(buffer.Length, bytes.Length - inside);
            bytes.AsSpan(inside, count).CopyTo(buffer);
            offset += count;
            buffer = buffer[count..];
        }
    }

    private byte[] Block(long index)
    {
        var path = Path.Combine(_cache, index.ToString());
        if (File.Exists(path))
        {
            return File.ReadAllBytes(path);
        }

        if (Interlocked.Add(ref _fetched, BlockSize) > _limit)
        {
            throw new IOException($"This would download more than the {ByteSize.Format(_limit)} allowed for a test.");
        }

        using var response = Request(index * BlockSize, Math.Min(Length, (index + 1) * BlockSize) - 1);
        var bytes = new byte[Math.Min(BlockSize, Length - index * BlockSize)];
        using (var body = response.Content.ReadAsStream())
        {
            body.ReadExactly(bytes);
        }

        var temporary = $"{path}.{Guid.NewGuid():N}";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, path, overwrite: true);
        return bytes;
    }

    private HttpResponseMessage Request(long first, long last)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _url) { Headers = { Range = new RangeHeaderValue(first, last) } };
        var response = Client.Send(request, HttpCompletionOption.ResponseHeadersRead);
        return response.StatusCode == HttpStatusCode.PartialContent ? response : throw new IOException($"The server answered {(int)response.StatusCode}.");
    }
}
