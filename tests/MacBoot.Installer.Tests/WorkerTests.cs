using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.Installer.Tests;

/// <summary>The conversation between the window and the process with administrator rights, over real pipes.</summary>
public sealed class WorkerTests : IDisposable
{
    private static readonly InstallerRequest Request = new(Path.GetFullPath("InstallAssistant.pkg"), new DriveIdentity("device", "serial", "model", 1));
    private readonly Duplex _window;
    private readonly Duplex _worker;

    public WorkerTests() => (_window, _worker) = Duplex.CreatePair();

    public void Dispose()
    {
        _window.Dispose();
        _worker.Dispose();
    }

    [Fact]
    public async Task Progress_arrives_in_order_and_finished_means_finished()
    {
        var progress = new List<BuildProgress>();
        var serving = Serve((report, _) =>
        {
            report.Report(new BuildProgress(BuildStage.CheckingInstaller, 0, 100));
            report.Report(new BuildProgress(BuildStage.CheckingInstaller, 100, 100));
            report.Report(new BuildProgress(BuildStage.WritingFiles, 12_400_000_000, 12_400_000_000));
        });
        await Follow(progress.Add);
        Assert.True(await serving);
        Assert.Equal([(BuildStage.CheckingInstaller, 0), (BuildStage.CheckingInstaller, 100), (BuildStage.WritingFiles, 12_400_000_000)], progress.Select(report => (report.Stage, report.Done)));
    }

    [Fact]
    public async Task A_flood_of_progress_is_thinned_out_without_losing_the_end()
    {
        var progress = new List<BuildProgress>();
        var watch = Stopwatch.StartNew();
        var serving = Serve((report, _) =>
        {
            for (var done = 0; done <= 200_000; done++)
            {
                report.Report(new BuildProgress(BuildStage.WritingFiles, done, 200_000));
            }
        });
        await Follow(progress.Add);
        Assert.True(await serving);
        Assert.Equal((0, 200_000), (progress[0].Done, progress[^1].Done));
        Assert.InRange(progress.Count, 2, 4 + (watch.ElapsedMilliseconds / 100));
    }

    [Fact]
    public async Task A_problem_arrives_with_its_words_and_details()
    {
        var problem = Problems.DriveTooSmall(16_000_000_000, 8_000_000_000);
        var serving = Serve((_, _) => throw new MacBootException(problem, new InvalidDataException("line one\nline two")));
        var error = await Assert.ThrowsAsync<MacBootException>(() => Follow());
        Assert.Equal(problem, error.Problem);
        Assert.Contains("line one\nline two", error.InnerException!.ToString(), StringComparison.Ordinal);
        Assert.False(await serving);
    }

    [Fact]
    public async Task A_mistake_in_the_worker_is_admitted_as_one()
    {
        var serving = Serve((_, _) => throw new InvalidOperationException("oops"));
        var error = await Assert.ThrowsAsync<MacBootException>(() => Follow());
        Assert.Equal("unexpected", error.Problem.Code);
        Assert.Contains("oops", error.InnerException!.ToString(), StringComparison.Ordinal);
        Assert.False(await serving);
    }

    [Fact]
    public async Task Cancelling_in_the_window_stops_the_job()
    {
        using var cancel = new CancellationTokenSource();
        var serving = Serve((report, stop) =>
        {
            report.Report(new BuildProgress(BuildStage.WritingFiles, 1, 100));
            Assert.True(stop.WaitHandle.WaitOne(10_000));
            stop.ThrowIfCancellationRequested();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerClient.FollowAsync(_window, Request, new Callback(_ => cancel.Cancel()), cancel.Token));
        Assert.False(await serving);
    }

    [Fact]
    public async Task The_job_stops_when_the_window_disappears()
    {
        var stopped = false;
        Request.Send(_window);
        var serving = Serve((report, stop) =>
        {
            _window.Dispose();
            stopped = stop.WaitHandle.WaitOne(10_000);
            report.Report(new BuildProgress(BuildStage.WritingFiles, 1, 100));
        });
        Assert.False(await serving);
        Assert.True(stopped);
    }

    [Fact]
    public async Task A_worker_that_vanishes_is_never_a_success()
    {
        _ = Task.Run(() =>
        {
            InstallerRequest.Receive(_worker);
            _worker.Write("{\"Progress\":{\"Stage\":3,\"Done\":100,\"Total\":100}}\n"u8);
            _worker.Dispose();
        });
        var progress = new List<BuildProgress>();
        var error = await Assert.ThrowsAsync<MacBootException>(() => Follow(progress.Add));
        Assert.Equal("worker-stopped", error.Problem.Code);
        Assert.Single(progress);
    }

    [Fact]
    public async Task A_worker_that_ends_before_the_request_is_never_a_success()
    {
        _worker.Dispose();
        Assert.Equal("worker-stopped", (await Assert.ThrowsAsync<MacBootException>(() => Follow())).Problem.Code);
    }

    [Fact]
    public async Task Notes_from_the_worker_reach_the_log()
    {
        var notes = new List<string>();
        var marker = $"note {Guid.NewGuid()}";
        void Listen(string line)
        {
            lock (notes)
            {
                notes.Add(line);
            }
        }

        // Both sides share one process here, so the line is seen twice: when it's written and when it has arrived.
        Log.Written += Listen;
        var serving = Serve((_, _) => Log.Write(marker));
        await Follow();
        await serving;
        Log.Written -= Listen;
        lock (notes)
        {
            Assert.True(notes.Count(line => line == marker) >= 2);
        }
    }

    [Fact]
    public async Task The_request_arrives_unchanged_however_long_the_path_is()
    {
        var request = new InstallerRequest(Path.GetFullPath("Installer für \"macOS\"\n& mehr, 安装器 " + new string('器', 30_000)), new DriveIdentity(@"\\?\usbstor#disk&ven_x#1&0#{53f5}", "4C\\5 3\"", "Söme Drive", 62_026_416_128));
        InstallerRequest? received = null;
        var serving = Task.Run(() => Worker.Serve(_worker, (what, _, _) => received = what));
        await WorkerClient.FollowAsync(_window, request, null, default).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(await serving);
        Assert.Equal(request, received);
    }

    [Fact]
    public async Task A_stop_that_comes_with_the_request_is_not_overlooked()
    {
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var serving = Serve((_, stop) =>
        {
            Assert.True(stop.WaitHandle.WaitOne(10_000));
            stop.ThrowIfCancellationRequested();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerClient.FollowAsync(_window, Request, null, cancel.Token).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(await serving);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Installer\":\"/a.pkg\"}")]
    [InlineData("{\"Installer\":\"relative.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":1}}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"\",\"Serial\":\"\",\"Model\":\"\",\"Size\":1}}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Model\":\"\",\"Size\":1}}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":0}}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":\"1\"}}")]
    public async Task An_incomplete_request_is_refused_before_the_job_starts(string line)
    {
        _window.Write(Encoding.UTF8.GetBytes(line + "\n"));
        var started = false;
        Assert.False(await Task.Run(() => Worker.Serve(_worker, (_, _, _) => started = true)));
        Assert.False(started);
        _worker.Dispose();
        using var reader = new StreamReader(_window);
        Assert.Contains("\"Code\":\"unexpected\"", await reader.ReadToEndAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_request_without_an_end_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => InstallerRequest.Receive(new MemoryStream("{\"Installer\":"u8.ToArray())));
        var endless = new MemoryStream(new byte[2 * InstallerRequest.MaxLength]);
        Assert.Throws<InvalidDataException>(() => InstallerRequest.Receive(endless));
        Assert.InRange(endless.Position, 1, InstallerRequest.MaxLength + 1);
    }

    [Theory]
    [InlineData]
    [InlineData("other")]
    [InlineData("MacBoot-0123456789abcdef0123456789abcdef", "x")]
    [InlineData(@"MacBoot-0123456789abcdef0123456789abcdef\..\x")]
    [InlineData("MacBoot-0123456789ABCDEF0123456789ABCDEF")]
    [InlineData("MacBoot-0123456789abcdef0123456789abcdef\n")]
    public void The_worker_refuses_unknown_arguments(params string[] arguments)
    {
#pragma warning disable CA1416 // It gives up before it reaches anything that needs Windows.
        Assert.Equal(2, Worker.Run(arguments));
#pragma warning restore CA1416
    }

    /// <summary>
    /// The real thing on a real Windows: a second process, a named pipe, and an answer. The file isn't an installer, so
    /// the worker gives up long before it looks at any drive.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows10.0")]
    public async Task A_second_process_receives_the_request_and_answers()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
        Assert.SkipUnless(Environment.IsPrivilegedProcess || Environment.GetEnvironmentVariable("MACBOOT_TEST_ELEVATION") == "1",
            "Windows would ask for administrator rights. Set MACBOOT_TEST_ELEVATION=1 to run this test anyway.");
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "This is not an installer.");
            var watch = Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<MacBootException>(() => WorkerClient.RunAsync(Request with { Installer = file }, null, default));
            Assert.Equal("not-a-package", error.Problem.Code);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
        }
        finally
        {
            File.Delete(file);
        }
    }

    private Task<bool> Serve(Action<IProgress<BuildProgress>, CancellationToken> job) => Task.Run(() => Worker.Serve(_worker, (_, progress, stop) => job(progress, stop)));

    private Task Follow(Action<BuildProgress>? progress = null) => WorkerClient.FollowAsync(_window, Request, new Callback(progress ?? (_ => { })), default).WaitAsync(TimeSpan.FromSeconds(20));

    private sealed class Callback(Action<BuildProgress> action) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => action(value);
    }

    /// <summary>One end of a two-way connection, made of two one-way pipes.</summary>
    private sealed class Duplex(PipeStream input, PipeStream output) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public static (Duplex Window, Duplex Worker) CreatePair()
        {
            var toWorker = new AnonymousPipeServerStream(PipeDirection.Out);
            var toWindow = new AnonymousPipeServerStream(PipeDirection.In);
            return (new Duplex(toWindow, toWorker), new Duplex(new AnonymousPipeClientStream(PipeDirection.In, toWorker.ClientSafePipeHandle),
                new AnonymousPipeClientStream(PipeDirection.Out, toWindow.ClientSafePipeHandle)));
        }

        public override void Flush() => output.Flush();

        public override int Read(byte[] buffer, int offset, int count) => input.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => input.ReadAsync(buffer, cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => output.Write(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            output.Dispose();
            input.Dispose();
            base.Dispose(disposing);
        }
    }
}
