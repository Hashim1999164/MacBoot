using Avalonia.Headless.XUnit;
using MacBoot.Core;
using MacBoot.Downloader;
using MacBoot.Installer;
using MacBoot.TestKit;

namespace MacBoot.UI.Tests;

public class DownloadTests
{
    [AvaloniaFact]
    public async Task An_installer_goes_from_Apples_list_to_a_finished_drive()
    {
        using var screen = new Screen();
        var folder = screen.UseFolder();
        screen.Apple.Add("macOS Test", "12.7.4", "21H1123", Screen.Package.Value);
        var stick = screen.Windows.PlugIn();
        await screen.ShowAsync();
        screen.Choose.Drive = screen.Choose.Drives.Single(drive => drive.Identity == stick.Identity);
        await OpenAsync(screen);
        screen.Click(Assert.Single(screen.Model.Catalog.Offers).Spoken);
        await Screen.Until(() => screen.Choose.Installer is not null && screen.Model.Page == screen.Choose);
        Assert.Equal(Path.Combine(folder, "macOS Test 12.7.4 (21H1123).pkg"), screen.Choose.Installer!.Path);

        // The drive that was chosen before is still chosen.
        Assert.True(screen.Choose.CanCreate, screen.Choose.Status);
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        screen.Click("Erase and Continue");
        await Screen.Until(() => screen.Worker.Jobs == 1);
    }

    [AvaloniaFact]
    public async Task The_list_begins_with_the_newest_of_each_macOS()
    {
        using var screen = new Screen();
        var folder = screen.UseFolder();
        screen.Apple.Add("macOS Tahoe", "26.7.4", "25G429", FakeApple.Bytes(1000))
            .Add("macOS Tahoe", "26.7.5", "25G450", FakeApple.Bytes(2000))
            .Add("macOS 27 Golden Gate", "27.2", "26B8125", FakeApple.Bytes(3000), intel: 0, silicon: 1)
            .Add("macOS 27 Golden Gate", "27.2", "26B123", FakeApple.Bytes(4000), intel: 0, silicon: 9);
        await File.WriteAllBytesAsync(Path.Combine(folder, "macOS Tahoe 26.7.5 (25G450).pkg"), FakeApple.Bytes(2000));
        await screen.ShowAsync();
        await OpenAsync(screen);
        Assert.Equal([("26B123", "Only for Macs with Apple silicon"), ("25G450", "Already in the folder")], Lines());
        screen.Click("Show older versions");
        Assert.Equal([("26B123", "Only for Macs with Apple silicon"), ("26B8125", "Only for a few new Mac models"), ("25G450", "Already in the folder"), ("25G429", null)], Lines());
        screen.Click("Show only the newest");
        Assert.Equal(2, screen.Model.Catalog.Offers.Count);

        IEnumerable<(string, string?)> Lines() => screen.Model.Catalog.Offers.Select(offer => (offer.Installer.Build, offer.Note));
    }

    [AvaloniaFact]
    public async Task A_paused_download_goes_on_and_downloads_nothing_twice()
    {
        using var screen = new Screen();
        screen.UseFolder();
        screen.Apple.Add("macOS Test", "12.7.4", "21H1123", FakeApple.Bytes(5000));
        await screen.ShowAsync();
        await OpenAsync(screen);
        screen.Apple.Before = async (request, cancel) =>
        {
            if (request.Headers.Range?.Ranges.Single().From >= 3000)
            {
                await Task.Delay(Timeout.Infinite, cancel);
            }

            return null;
        };
        screen.Click(screen.Model.Catalog.Offers[0].Spoken);
        await Screen.Until(() => screen.Model.Page is DownloadModel { Percent: "60%" });
        screen.Click("Pause");
        await Screen.Until(() => screen.Model.Page is DownloadModel { IsRunning: false });
        var download = Assert.IsType<DownloadModel>(screen.Model.Page);
        Assert.Equal(("Paused", "Continue", "3.0 KB of 5.0 KB", null), (download.Detail, download.Switch, download.Amount, download.Problem));

        screen.Apple.Before = (_, _) => Task.FromResult<HttpResponseMessage?>(null);
        screen.Apple.Requests.Clear();
        screen.Click("Continue");
        await Screen.Until(() => screen.Model.Page == screen.Choose && !screen.Choose.IsReading);
        Assert.Equal([3000, 4000], screen.Apple.Pieces.Order());

        // What arrived is what Apple had. That it isn't an installer is for the first page to say.
        Assert.Equal(Problems.NotAPackage, screen.Choose.InstallerProblem);
    }

    [AvaloniaFact]
    public async Task Going_back_stops_the_download_and_keeps_what_is_there()
    {
        using var screen = new Screen();
        screen.UseFolder();
        screen.Apple.Add("macOS Test", "12.7.4", "21H1123", FakeApple.Bytes(5000));
        await screen.ShowAsync();
        await OpenAsync(screen);
        var stopped = 0;
        screen.Apple.Before = async (request, cancel) =>
        {
            if (request.Headers.Range?.Ranges.Single().From >= 2000)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancel);
                }
                finally
                {
                    Interlocked.Increment(ref stopped);
                }
            }

            return null;
        };
        screen.Click(screen.Model.Catalog.Offers[0].Spoken);
        await Screen.Until(() => screen.Model.Page is DownloadModel { Percent: "40%" });
        screen.Click("Back");
        await Screen.Until(() => screen.Model.Page == screen.Model.Catalog);
        Assert.Equal(3, stopped);
        Assert.Equal("Partly downloaded: 2.0 KB", screen.Model.Catalog.Offers[0].Note);
        screen.Click("Back");
        await Screen.Until(() => screen.Model.Page == screen.Choose);
        Assert.Null(screen.Choose.Installer);
    }

    [AvaloniaFact]
    public async Task Without_a_connection_the_list_can_be_asked_for_again()
    {
        using var screen = new Screen();
        screen.UseFolder();
        screen.Apple.Before = (_, _) => throw new HttpRequestException("offline");
        await screen.ShowAsync();
        await OpenAsync(screen);
        Assert.Equal(Problems.AppleUnreachable, screen.Model.Catalog.Problem);
        Assert.Contains(Problems.AppleUnreachable.What, Screen.TextIn(screen.Window), StringComparison.Ordinal);
        screen.Apple.Add("macOS Test", "12.7.4", "21H1123", FakeApple.Bytes(5000)).Before = (_, _) => Task.FromResult<HttpResponseMessage?>(null);
        screen.Click("Try Again");
        await Screen.Until(() => screen.Model.Catalog.HasOffers);
        Assert.Null(screen.Model.Catalog.Problem);
    }

    [Fact]
    public async Task The_times_of_a_download_are_measured()
    {
        var clock = new Clock();
        var installer = new MacInstaller("macOS Test", "12.7.4", "21H1123", DateTime.UnixEpoch, 18_000_000_000, new Uri("https://a.apple.com/a"), new Uri("https://a.apple.com/b"), true, false);
        IProgress<DownloadProgress>? reports = null;
        var end = new TaskCompletionSource<string>();
        var page = new DownloadModel(new Downloads(_ => throw new InvalidOperationException(), (_, _) => 0, (_, _, progress, cancel) =>
        {
            reports = progress;
            cancel.Register(() => end.TrySetCanceled());
            return end.Task;
        }), installer, "Downloads", clock);
        var running = page.RunAsync();
        Assert.Equal("0:00 elapsed", page.Time);
        for (var second = 0; second <= 10; second++)
        {
            reports!.Report(new DownloadProgress(DownloadStage.Downloading, second * 10_000_000L, installer.Size));
            clock.Pass(1);
        }

        page.Tick();
        Assert.Equal("0:11 elapsed · about 33 minutes left", page.Time);
        Assert.Equal("100.0 MB of 18.0 GB · 10.0 MB per second", page.Amount);

        // A pause isn't counted, and while nothing arrives, nobody knows how long it takes.
        await page.PauseAsync();
        Assert.Null(await running);
        clock.Pass(500);
        page.Tick();
        Assert.Equal(("0:11 elapsed", "100.0 MB of 18.0 GB"), (page.Time, page.Amount));
        end = new TaskCompletionSource<string>();
        running = page.RunAsync();
        clock.Pass(4);
        page.Tick();
        Assert.Equal("0:15 elapsed", page.Time);
        end.SetResult("done");
        Assert.Equal("done", await running);
    }

    [Fact]
    public void The_times_of_a_drive_are_measured_for_each_step()
    {
        var clock = new Clock();
        using var page = new WorkingModel(clock);
        clock.Pass(30);
        page.Tick();

        // Waiting for the user's permission isn't work.
        Assert.Empty(page.Time);
        for (var second = 0; second <= 5; second++)
        {
            page.Report(new BuildProgress(BuildStage.CheckingInstaller, second * 100, 6500));
            clock.Pass(1);
        }

        page.Tick();
        Assert.Equal("0:06 elapsed · about 1 minute left in this step", page.Time);

        // The next step has another speed, which nobody knows yet.
        page.Report(new BuildProgress(BuildStage.WritingFiles, 0, 6500));
        Assert.Equal("0:06 elapsed", page.Time);
        clock.Pass(4);
        page.Report(new BuildProgress(BuildStage.WritingFiles, 40, 6500));
        page.Tick();
        Assert.Equal("0:10 elapsed · about 11 minutes left in this step", page.Time);
    }

    private static async Task OpenAsync(Screen screen)
    {
        screen.Click("Download from Apple");
        await Screen.Until(() => screen.Model.Page == screen.Model.Catalog && !screen.Model.Catalog.IsLoading);
    }

    private sealed class Clock : TimeProvider
    {
        private long _now = 1;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => _now;

        public void Pass(int seconds) => _now += seconds;
    }
}
