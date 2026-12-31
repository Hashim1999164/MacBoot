using System.Net;
using MacBoot.Core;
using MacBoot.TestKit;

namespace MacBoot.Downloader.Tests;

public sealed class DownloadTests : IDisposable
{
    private const string Name = "macOS Test 27.3.1 (26C91).pkg";
    private static readonly TimeSpan[] AtOnce = [TimeSpan.Zero, TimeSpan.Zero];
    private readonly byte[] _package = FakeApple.Bytes(20_500);
    private readonly FakeApple _apple;
    private readonly string _folder = Directory.CreateTempSubdirectory("MacBoot").FullName;
    private readonly Reports _reports = new();
    private (long Free, string Format)? _drive = (1L << 40, "NTFS");

    public DownloadTests() => _apple = new FakeApple().Add("macOS 27 Test", "27.3.1", "26C91", _package);

    private string Whole => Path.Combine(_folder, Name);

    private string Part => Whole + ".part";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_download_is_the_same_as_the_file_at_Apple()
    {
        Assert.Equal(Whole, await RunAsync());
        Assert.Equal(_package, File.ReadAllBytes(Whole));
        Assert.False(File.Exists(Part));
        Assert.Equal(Enumerable.Range(0, 21).Select(i => i * 1000L), _apple.Pieces.Order());
        Assert.Equal(new DownloadProgress(DownloadStage.Downloading, 20_500, 20_500), _reports.All[^1]);
    }

    [Fact]
    public async Task A_stopped_download_goes_on_where_it_was()
    {
        using var stop = new CancellationTokenSource();
        _apple.Before = async (request, cancel) =>
        {
            if (request.Headers.Range?.Ranges.Single().From >= 12_000)
            {
                await stop.CancelAsync();
                cancel.ThrowIfCancellationRequested();
            }

            return null;
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(stop.Token));
        Assert.False(File.Exists(Whole));
        var there = Pieces(File.ReadAllBytes(Part)).ToHashSet();
        Assert.NotEmpty(there);

        _apple.Before = (_, _) => Task.FromResult<HttpResponseMessage?>(null);
        _apple.Requests.Clear();
        await RunAsync();
        Assert.Equal(_package, File.ReadAllBytes(Whole));
        Assert.Equal(Enumerable.Range(0, 21).Select(i => i * 1000L).Except(there), _apple.Pieces.Order());
        var kept = KeptBytes(there);
        Assert.Contains(_reports.All, report => report.Stage == DownloadStage.Downloading && report.Done == kept);
    }

    [Fact]
    public async Task A_piece_that_arrived_as_the_download_was_stopped_is_kept()
    {
        using var stop = new CancellationTokenSource();
        _apple.Before = async (request, cancel) =>
        {
            if (request.Headers.Range?.Ranges.Single().From is not { } from)
            {
                return null;
            }

            if (from != 5_000)
            {
                await Task.Delay(from < 5_000 ? 0 : Timeout.Infinite, cancel);
                return null;
            }

            var answer = FakeApple.Piece(_package, 5_000, 5_999);
            var content = new StreamContent(new LastByte(_package[5_000..6_000], stop.Cancel));
            content.Headers.ContentRange = answer.Content.Headers.ContentRange;
            answer.Content = content;
            return answer;
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(stop.Token));
        var there = Pieces(File.ReadAllBytes(Part)).ToHashSet();
        Assert.Contains(5_000, there);

        // And what was reported at the end is what's in the file.
        Assert.Equal(KeptBytes(there), _reports.All[^1].Done);
    }

    [Fact]
    public async Task What_is_wrong_in_an_unfinished_file_is_downloaded_again()
    {
        var part = _package[..15_300];
        part[3_500] ^= 1;
        File.WriteAllBytes(Part, part);
        Assert.Equal(15_300, InstallerDownload.Existing(await FindAsync(), _folder));
        await RunAsync();
        Assert.Equal(_package, File.ReadAllBytes(Whole));
        Assert.Equal([3_000, 15_000, 16_000, 17_000, 18_000, 19_000, 20_000], _apple.Pieces.Order());
    }

    [Fact]
    public async Task An_unfinished_file_that_is_too_long_is_cut()
    {
        File.WriteAllBytes(Part, [.. _package, 1, 2, 3]);
        await RunAsync();
        Assert.Equal(_package, File.ReadAllBytes(Whole));
        Assert.Empty(_apple.Pieces);
    }

    [Fact]
    public async Task A_finished_download_is_checked_and_used_again()
    {
        File.WriteAllBytes(Whole, _package);
        Assert.Equal(_package.Length, InstallerDownload.Existing(await FindAsync(), _folder));
        Assert.Equal(Whole, await RunAsync());
        Assert.Empty(_apple.Pieces);
    }

    [Theory]
    [InlineData(20_500)]
    [InlineData(3)]
    public async Task Another_file_with_the_same_name_stays_as_it_is(int size)
    {
        var other = FakeApple.Bytes(size, seed: 2);
        File.WriteAllBytes(Whole, other);
        var path = await RunAsync();
        Assert.Equal("macOS Test 27.3.1 (26C91) 2.pkg", Path.GetFileName(path));
        Assert.Equal(_package, File.ReadAllBytes(path));
        Assert.Equal(other, File.ReadAllBytes(Whole));
    }

    [Fact]
    public async Task Broken_connections_are_tried_again()
    {
        var tries = 0;
        _apple.Before = (request, _) => (request.Headers.Range is null ? 0 : Interlocked.Increment(ref tries) % 4) switch
        {
            1 => throw new HttpRequestException("reset"),
            2 => Task.FromResult<HttpResponseMessage?>(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            3 => Task.FromResult<HttpResponseMessage?>(HalfAPiece(request)),
            _ => Task.FromResult<HttpResponseMessage?>(null),
        };
        await RunAsync(pauses: [.. Enumerable.Repeat(TimeSpan.Zero, 60)]);
        Assert.Equal(_package, File.ReadAllBytes(Whole));
        Assert.All(_reports.All, report => Assert.InRange(report.Done, 0, report.Total));
        Assert.Equal(20_500, _reports.All[^1].Done);
    }

    [Fact]
    public async Task Without_a_connection_the_download_stops_and_keeps_what_it_has()
    {
        _apple.Before = (request, _) => request.Headers.Range?.Ranges.Single().From >= 9_000 ? throw new HttpRequestException("offline") : Task.FromResult<HttpResponseMessage?>(null);
        Assert.Equal(Problems.AppleUnreachable, await FailAsync());
        Assert.True(File.Exists(Part));
        Assert.False(File.Exists(Whole));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(99, false)]
    public async Task Bytes_that_were_changed_on_the_way_never_reach_the_file(int times, bool succeeds)
    {
        var left = times;
        _apple.Before = (request, _) =>
        {
            if (request.Headers.Range?.Ranges.Single() is not { From: 5_000 } || Interlocked.Decrement(ref left) < 0)
            {
                return Task.FromResult<HttpResponseMessage?>(null);
            }

            var bad = (byte[])_package.Clone();
            bad[5_999] ^= 0x80;
            return Task.FromResult<HttpResponseMessage?>(FakeApple.Piece(bad, 5_000, 5_999));
        };
        if (succeeds)
        {
            await RunAsync();
            Assert.Equal(_package, File.ReadAllBytes(Whole));
        }
        else
        {
            Assert.Equal(Problems.DownloadChanged, await FailAsync());
            Assert.False(File.Exists(Whole));
            Assert.DoesNotContain(5_000L, Pieces(File.ReadAllBytes(Part)));
        }
    }

    [Theory]
    [InlineData("the whole file")]
    [InlineData("another piece")]
    [InlineData("another address")]
    public async Task A_server_that_answers_something_else_is_not_believed(string answer)
    {
        _apple.Before = (request, _) => Task.FromResult(request.Headers.Range is null ? null : answer switch
        {
            "the whole file" => FakeApple.Whole(_package),
            "another piece" => FakeApple.Piece(_package, 100, 1_099),
            _ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://example.org/InstallAssistant.pkg") } },
        });
        Assert.Equal(Problems.AppleUnreachable, await FailAsync());
        Assert.Equal(0, new FileInfo(Part).Length);
    }

    [Fact]
    public async Task An_installer_that_Apple_has_removed_has_its_own_message()
    {
        var installer = await FindAsync();
        _apple.Files.Remove(installer.Package.AbsoluteUri, out _);
        Assert.Equal(Problems.DownloadGone, await FailAsync());
        _apple.Files.Remove(installer.Checksums.AbsoluteUri, out _);
        Assert.Equal(Problems.DownloadGone, (await Assert.ThrowsAsync<MacBootException>(() => RunAsync(installer))).Problem);
    }

    [Fact]
    public async Task Checksums_for_another_file_are_refused()
    {
        var installer = await FindAsync();
        _apple.Files[installer.Checksums.AbsoluteUri] = Containers.Chunklist(_package[..^1], FakeApple.PieceSize);
        Assert.Equal(Problems.AppleAnswerUnknown, await FailAsync());
        _apple.Files[installer.Checksums.AbsoluteUri] = [1, 2, 3];
        Assert.Equal(Problems.AppleAnswerUnknown, await FailAsync());
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Nothing_is_downloaded_without_enough_space()
    {
        _drive = (20_499, "NTFS");
        Assert.Equal(Problems.FolderTooSmall(20_500, 20_499), await FailAsync());
        Assert.Empty(_apple.Pieces);

        // What's there already needs no more space.
        File.WriteAllBytes(Part, _package[..10_000]);
        (_drive, _reports.All) = ((10_500, "NTFS"), []);
        await RunAsync();
        Assert.Equal(_package, File.ReadAllBytes(Whole));
    }

    [Fact]
    public async Task A_folder_that_is_gone_has_its_own_message()
    {
        var installer = await FindAsync();
        var error = await Assert.ThrowsAsync<MacBootException>(() => RunAsync(installer, folder: Path.Combine(_folder, "gone")));
        Assert.Equal(Problems.DownloadNotSaved, error.Problem);
    }

    /// <summary>The first byte of every piece that's right.</summary>
    private IEnumerable<long> Pieces(byte[] part) =>
        from i in Enumerable.Range(0, 21)
        let end = Math.Min((i + 1) * 1000, _package.Length)
        where part.Length >= end && part.AsSpan(i * 1000, end - (i * 1000)).SequenceEqual(_package.AsSpan(i * 1000, end - (i * 1000)))
        select i * 1000L;

    /// <summary>How many bytes those pieces add up to. The last piece is shorter than the others.</summary>
    private long KeptBytes(HashSet<long> there) => there.Sum(start => Math.Min(1000L, _package.Length - start));

    private static HttpResponseMessage HalfAPiece(HttpRequestMessage request)
    {
        var answer = FakeApple.Piece(new byte[30_000], (int)request.Headers.Range!.Ranges.Single().From!, (int)request.Headers.Range.Ranges.Single().From! + 99);
        return answer;
    }

    private async Task<MacInstaller> FindAsync()
    {
        using var server = new AppleServer(_apple, AtOnce);
        return Assert.Single(await AppleCatalog.ReadAsync(server, CancellationToken.None));
    }

    private async Task<Problem> FailAsync() => (await Assert.ThrowsAsync<MacBootException>(() => RunAsync())).Problem;

    private async Task<string> RunAsync(CancellationToken cancel = default, TimeSpan[]? pauses = null) => await RunAsync(await FindAsync(), cancel, pauses);

    private async Task<string> RunAsync(MacInstaller installer, CancellationToken cancel = default, TimeSpan[]? pauses = null, string? folder = null)
    {
        using var server = new AppleServer(_apple, pauses ?? AtOnce);
        return await new InstallerDownload(server, _ => _drive).RunAsync(installer, folder ?? _folder, _reports, cancel);
    }

    /// <summary>Calls somebody at the moment when the last byte is read.</summary>
    private sealed class LastByte(byte[] bytes, Action read) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await base.ReadAsync(buffer, cancellationToken);
            if (count > 0 && Position == Length)
            {
                read();
            }

            return count;
        }
    }

    private sealed class Reports : IProgress<DownloadProgress>
    {
        public List<DownloadProgress> All { get; set; } = [];

        public void Report(DownloadProgress value)
        {
            lock (this)
            {
                All.Add(value);
            }
        }
    }
}
