using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.Storage;
using MacBoot.TestKit;

namespace MacBoot.Installer.Tests;

/// <summary>The conversation between the window and the process with administrator rights, over real pipes.</summary>
public sealed class WorkerTests : IDisposable
{
    private static readonly InstallerRequest Request = new(Path.GetFullPath("InstallAssistant.pkg"), new DriveIdentity("device", "serial", "model", 1), "PHOTOS (FAT32)");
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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerClient.FollowAsync(_window, Request, Agree, new Callback(_ => cancel.Cancel()), cancel.Token));
        Assert.False(await serving);
    }

    [Fact]
    public async Task The_job_stops_when_the_window_disappears()
    {
        var stopped = false;
        var serving = Serve((report, stop) =>
        {
            _window.Dispose();
            stopped = stop.WaitHandle.WaitOne(10_000);
            report.Report(new BuildProgress(BuildStage.WritingFiles, 1, 100));
        });
        Request.Send(_window);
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

    [Theory]
    [InlineData("not json\n")]
    [InlineData("null\n")]
    [InlineData("[]\n")]
    [InlineData("\n")]
    [InlineData("{\"Outcome\":\"Finished\"}\n")]
    [InlineData("{\"Outcome\":7}\n")]
    [InlineData("{\"Outcome\":0")]
    public async Task Words_that_make_no_sense_are_never_a_success(string line)
    {
        _ = Task.Run(() =>
        {
            InstallerRequest.Receive(_worker);
            _worker.Write(Encoding.UTF8.GetBytes(line));
            _worker.Dispose();
        });
        Assert.Equal("worker-stopped", (await Assert.ThrowsAsync<MacBootException>(() => Follow())).Problem.Code);
    }

    [Fact]
    public async Task The_worker_goes_on_only_after_the_window_has_checked_the_drive()
    {
        var steps = new ConcurrentQueue<string>();
        var serving = Task.Run(() => Worker.Serve(_worker, (_, askWindow, _, _) =>
        {
            steps.Enqueue("the worker holds the drive");
            askWindow();
            steps.Enqueue("the worker goes on");
        }));
        await WorkerClient.FollowAsync(_window, Request, () => steps.Enqueue("the window checks"), null, default).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(await serving);
        Assert.Equal(["the worker holds the drive", "the window checks", "the worker goes on"], steps);
    }

    [Fact]
    public async Task The_worker_stops_when_the_window_does_not_agree()
    {
        var wentOn = false;
        var serving = Task.Run(() => Worker.Serve(_worker, (_, askWindow, _, _) =>
        {
            askWindow();
            wentOn = true;
        }));
        var error = await Assert.ThrowsAsync<MacBootException>(() =>
            WorkerClient.FollowAsync(_window, Request, () => throw new MacBootException(Problems.DriveChanged), null, default).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal("drive-changed", error.Problem.Code);

        // This is how the window ends every conversation.
        _window.Dispose();
        Assert.False(await serving);
        Assert.False(wentOn);
    }

    [Fact]
    public async Task A_stop_just_before_the_go_ahead_wins()
    {
        using var cancel = new CancellationTokenSource();
        var wentOn = false;
        var serving = Task.Run(() => Worker.Serve(_worker, (_, askWindow, _, _) =>
        {
            askWindow();
            wentOn = true;
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerClient.FollowAsync(_window, Request, cancel.Cancel, null, cancel.Token).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(await serving);
        Assert.False(wentOn);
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
        var request = new InstallerRequest(Path.GetFullPath("Installer für \"macOS\"\n& mehr, 安装器 " + new string('器', 30_000)), new DriveIdentity(@"\\?\usbstor#disk&ven_x#1&0#{53f5}", "4C\\5 3\"", "Söme Drive", 62_026_416_128), "Fötos \"1\" (NTFS),  ()");
        InstallerRequest? received = null;
        var serving = Task.Run(() => Worker.Serve(_worker, (what, _, _, _) => received = what));
        await WorkerClient.FollowAsync(_window, request, Agree, null, default).WaitAsync(TimeSpan.FromSeconds(20));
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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerClient.FollowAsync(_window, Request, Agree, null, cancel.Token).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(await serving);
    }

    [Fact]
    public async Task Cancelling_before_the_worker_holds_the_drive_ends_both_sides()
    {
        // Windows may ask for permission for two minutes, so there's plenty of time to change one's mind.
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        var wentOn = false;
        var serving = Task.Run(() => Worker.Serve(_worker, (_, askWindow, _, _) =>
        {
            askWindow();
            wentOn = true;
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkerClient.FollowAsync(_window, Request, Agree, null, cancel.Token).WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(await serving.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.False(wentOn);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"VolumeNames\":\"\"}")]
    [InlineData("{\"Installer\":\"relative.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":1},\"VolumeNames\":\"\"}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"\",\"Serial\":\"\",\"Model\":\"\",\"Size\":1},\"VolumeNames\":\"\"}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Model\":\"\",\"Size\":1},\"VolumeNames\":\"\"}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":0},\"VolumeNames\":\"\"}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":\"1\"},\"VolumeNames\":\"\"}")]
    [InlineData("{\"Installer\":\"/a.pkg\",\"Drive\":{\"DevicePath\":\"x\",\"Serial\":\"\",\"Model\":\"\",\"Size\":1}}")]
    public async Task An_incomplete_request_is_refused_before_the_job_starts(string request)
    {
        var started = false;
        var serving = Task.Run(() => Worker.Serve(_worker, (_, _, _, _) => started = true));
        _window.Write([(byte)request.Length, 0, 0, 0, .. Encoding.UTF8.GetBytes(request)]);
        using var reader = new StreamReader(_window);
        string? line;
        do
        {
            line = await reader.ReadLineAsync();
        }
        while (line is not null && line.Contains("\"Log\":", StringComparison.Ordinal));
        Assert.NotNull(line);
        Assert.Contains("\"Code\":\"unexpected\"", line, StringComparison.Ordinal);
        Assert.False(await serving);
        Assert.False(started);
    }

    [Fact]
    public void A_request_that_ends_too_early_or_never_is_refused()
    {
        var whole = new MemoryStream();
        Request.Send(whole);
        for (var length = 0; length < whole.Length; length++)
        {
            Assert.Throws<EndOfStreamException>(() => InstallerRequest.Receive(new MemoryStream(whole.ToArray()[..length])));
        }

        foreach (var length in new[] { int.MinValue, -1, 0, InstallerRequest.MaxLength + 1, int.MaxValue })
        {
            var request = new MemoryStream([.. BitConverter.GetBytes(length), .. new byte[2 * InstallerRequest.MaxLength]]);
            Assert.Throws<InvalidDataException>(() => InstallerRequest.Receive(request));
            Assert.Equal(sizeof(int), request.Position);
        }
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
        SkipUnlessItMayStartTheWorker();
        var windows = new FakeWindows();
        var file = Path.GetTempFileName();
        windows.Files[file] = null;
        try
        {
            await File.WriteAllTextAsync(file, "This is not an installer.");
            using var drive = new ConnectedDrives(windows).Hold(windows.PlugIn().Identity, file);
            var watch = Stopwatch.StartNew();
            var error = await Assert.ThrowsAsync<MacBootException>(() => WorkerClient.RunAsync(drive, file, null, default));
            Assert.Equal("not-a-package", error.Problem.Code);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    [SupportedOSPlatform("windows10.0")]
    public async Task Another_program_that_connects_first_learns_nothing_and_is_sent_away()
    {
        SkipUnlessItMayStartTheWorker();
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, "This is not an installer.");
            var name = Worker.PipePrefix + Guid.NewGuid().ToString("N");
            var running = WorkerClient.RunAsync(name, Request with { Installer = file }, Agree, null, default);
            await using var stranger = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            if (Environment.IsPrivilegedProcess || Wine.IsRunning)
            {
                // Under Wine, every program has the rights of an administrator, whatever it says about itself.
                await stranger.ConnectAsync(5000);
                Assert.Equal(0, await ReadAsync(stranger));
            }
            else
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() => stranger.ConnectAsync(5000));
            }

            // The worker's own turn comes after that.
            Assert.Equal("not-a-package", (await Assert.ThrowsAsync<MacBootException>(() => running)).Problem.Code);
        }
        finally
        {
            File.Delete(file);
        }

        static async Task<int> ReadAsync(Stream stranger)
        {
            try
            {
                return await stranger.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(20));
            }
            catch (IOException)
            {
                return 0;
            }
        }
    }

    private static void Agree()
    {
    }

    private static void SkipUnlessItMayStartTheWorker()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
        Assert.SkipUnless(Environment.IsPrivilegedProcess || Environment.GetEnvironmentVariable("MACBOOT_TEST_ELEVATION") == "1",
            "Windows would ask for administrator rights. Set MACBOOT_TEST_ELEVATION=1 to run this test anyway.");
    }

    private Task<bool> Serve(Action<IProgress<BuildProgress>, CancellationToken> job) => Task.Run(() => Worker.Serve(_worker, (_, _, progress, stop) => job(progress, stop)));

    private Task Follow(Action<BuildProgress>? progress = null) => WorkerClient.FollowAsync(_window, Request, Agree, new Callback(progress ?? (_ => { })), default).WaitAsync(TimeSpan.FromSeconds(20));

    private sealed class Callback(Action<BuildProgress> action) : IProgress<BuildProgress>
    {
        public void Report(BuildProgress value) => action(value);
    }
}
