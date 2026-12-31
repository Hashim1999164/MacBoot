using System.Net;
using System.Net.Http.Headers;
using MacBoot.Core;

namespace MacBoot.Downloader;

/// <summary>
/// The only way MacBoot reaches the network. It talks to Apple's servers and to nobody else, always encrypted, and follows no
/// redirections. When a connection fails, it tries again before it gives up: for a few seconds while somebody waits for a small
/// file, and for about a minute during a download, which may run while nobody is there.
/// </summary>
public sealed class AppleServer : IDisposable
{
    private static readonly TimeSpan[] Pauses = [.. new[] { 1, 2, 4, 8, 15, 30 }.Select(seconds => TimeSpan.FromSeconds(seconds))];

    private const int TriesForSmallFiles = 3;

    /// <summary>How long a server may say nothing.</summary>
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);
    private readonly HttpClient _client;
    private readonly IReadOnlyList<TimeSpan> _pauses;

    public AppleServer()
        : this(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(10) }, Pauses)
    {
    }

    /// <param name="handler">What answers instead of the network, for tests.</param>
    /// <param name="pauses">How long to wait before each new try.</param>
    public AppleServer(HttpMessageHandler handler, IReadOnlyList<TimeSpan> pauses) =>
        (_client, _pauses) = (new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan }, pauses);

    /// <summary>An address may come from a file, and a file can say anything.</summary>
    public static bool IsApples(Uri address) =>
        address is { IsAbsoluteUri: true, IsDefaultPort: true, UserInfo: "" } && address.Scheme == Uri.UriSchemeHttps && address.IdnHost.EndsWith(".apple.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a small file. Null if the server doesn't have it.</summary>
    public Task<byte[]?> ReadAsync(Uri address, int limit, CancellationToken cancel) => TryAsync(
        async silence =>
        {
            using var answer = await SendAsync(address, null, silence);
            if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Gone)
            {
                return null;
            }

            answer.EnsureSuccessStatusCode();
            await using var body = await answer.Content.ReadAsStreamAsync(silence.Token);
            using var all = new MemoryStream();
            var part = new byte[1 << 16];
            for (int count; (count = await body.ReadAsync(part, silence.Token)) > 0;)
            {
                silence.CancelAfter(Silence);
                all.Write(part, 0, count);
                if (all.Length > limit)
                {
                    throw new MacBootException(Problems.AppleAnswerUnknown);
                }
            }

            return all.ToArray();
        },
        Math.Min(TriesForSmallFiles, _pauses.Count),
        cancel);

    /// <summary>Reads one piece of a large file.</summary>
    /// <param name="arrived">Called with the number of bytes whenever some have arrived, and with a negative number when they have to be read again.</param>
    public Task ReadPieceAsync(Uri address, long start, Memory<byte> piece, Action<int> arrived, CancellationToken cancel) => TryAsync(
        async silence =>
        {
            var filled = 0;
            try
            {
                using var answer = await SendAsync(address, new RangeHeaderValue(start, start + piece.Length - 1), silence);
                if (answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden or HttpStatusCode.Gone)
                {
                    throw new MacBootException(Problems.DownloadGone);
                }

                // A server that sends the whole file instead would fill the piece with the wrong bytes.
                if (answer.StatusCode != HttpStatusCode.PartialContent || answer.Content.Headers.ContentRange?.From != start)
                {
                    throw new HttpRequestException("The server didn't send the piece that was asked for.", null, answer.StatusCode);
                }

                await using var body = await answer.Content.ReadAsStreamAsync(silence.Token);
                while (filled < piece.Length)
                {
                    var count = await body.ReadAsync(piece[filled..], silence.Token);
                    if (count == 0)
                    {
                        throw new EndOfStreamException();
                    }

                    silence.CancelAfter(Silence);
                    filled += count;
                    arrived(count);
                }

                return true;
            }
            catch
            {
                arrived(-filled);
                throw;
            }
        },
        _pauses.Count,
        cancel);

    public void Dispose() => _client.Dispose();

    private async Task<HttpResponseMessage> SendAsync(Uri address, RangeHeaderValue? range, CancellationTokenSource silence)
    {
        if (!IsApples(address))
        {
            throw new MacBootException(Problems.AppleAnswerUnknown);
        }

        // One connection for each piece. In HTTP/2, all of them would share a single one.
        using var question = new HttpRequestMessage(HttpMethod.Get, address) { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
        question.Headers.Range = range;
        return await _client.SendAsync(question, HttpCompletionOption.ResponseHeadersRead, silence.Token);
    }

    private async Task<T> TryAsync<T>(Func<CancellationTokenSource, Task<T>> work, int pauses, CancellationToken cancel)
    {
        for (var attempt = 0; ; attempt++)
        {
            Exception failure;
            using (var silence = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                silence.CancelAfter(Silence);
                try
                {
                    return await work(silence);
                }
                catch (Exception error) when (error is HttpRequestException or IOException || (error is OperationCanceledException && !cancel.IsCancellationRequested))
                {
                    failure = error;
                }
            }

            if (attempt == pauses)
            {
                throw new MacBootException(Problems.AppleUnreachable, failure);
            }

            Log.Write($"The connection to Apple failed ({failure.GetType().Name}). Trying again.");
            await Task.Delay(_pauses[attempt], cancel);
        }
    }
}
