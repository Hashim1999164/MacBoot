using MacBoot.Core;
using MacBoot.Storage;
using MacBoot.TestKit;

namespace MacBoot.Installer.Tests;

/// <summary>The whole job as the elevated process does it, on a stick of a Windows made of memory.</summary>
public class InstallerJobTests
{
    private const long StickSize = 1L << 30;
    private static readonly string Installer = Path.GetFullPath("InstallAssistant.pkg");
    private readonly FakeWindows _windows = new();

    public InstallerJobTests() => _windows.Files[Installer] = _windows.Files[@"C:\Windows"];

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void A_stick_becomes_an_installer_that_passes_verification(int sectorSize)
    {
        var stick = _windows.PlugIn(size: StickSize, sectorSize: sectorSize);
        var package = new SyntheticInstaller(wrapped: true).Build();
        Run(package, stick, null, default);

        // Whether the drive can be erased is tried out before the installer is checked. And in the end, Windows is told to look
        // at the drive only after everything was written and read back.
        var steps = _windows.History.Aggregate(new List<string>(), (list, step) =>
        {
            if (list.LastOrDefault() != step)
            {
                list.Add(step);
            }

            return list;
        });
        string[] before = ["open disk 2 alone", "lock E:", "dismount E:"], after = ["look at disk 2 again", "unlock E:", "close disk 2"];
        Assert.Equal([.. before, .. after, .. before, "write to disk 2", .. after], steps);

        // Checked once more from outside, against a package that's opened afresh.
        using var again = SyntheticInstaller.Open(package);
        var builder = new InstallerBuilder(again);
        builder.Prepare(default);
        builder.Verify(stick.Contents, default);
    }

    [Fact]
    public void Nothing_is_written_when_the_installer_is_damaged()
    {
        var stick = _windows.PlugIn(size: StickSize);
        var package = new SyntheticInstaller(wrapped: true).Build();
        package[package.Length / 2] ^= 1;
        Assert.Throws<MacBootException>(() => Run(package, stick, null, default));
        Assert.Empty(stick.Contents.Writes);
        Assert.Single(_windows.History, step => step.StartsWith("open", StringComparison.Ordinal));
        Assert.Equal("close disk 2", _windows.History[^1]);
    }

    [Fact]
    public void A_drive_that_cannot_be_erased_is_refused_before_the_minutes_that_checking_the_installer_takes()
    {
        var stick = _windows.PlugIn(size: StickSize);
        _windows.Volumes.Single(volume => volume.Letter == "E:").WriteError = 19;
        var progress = new Recorder();
        var error = Assert.Throws<MacBootException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, progress, default));
        Assert.Equal("drive-write-protected", error.Problem.Code);
        Assert.Empty(progress.Reports);
        Assert.Empty(stick.Contents.Writes);
    }

    [Fact]
    public void A_stick_that_is_too_small_is_refused_before_anything_else()
    {
        var stick = _windows.PlugIn(size: 100 << 20);
        var progress = new Recorder();
        var error = Assert.Throws<MacBootException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, progress, default));
        Assert.Equal("drive-too-small", error.Problem.Code);
        Assert.Empty(progress.Reports);
        Assert.Empty(_windows.History);
    }

    [Fact]
    public void A_stick_swapped_while_the_installer_is_checked_is_not_written()
    {
        var stick = _windows.PlugIn(size: StickSize);
        var progress = new Recorder(report =>
        {
            if (report.Stage == BuildStage.CheckingInstaller && _windows.Disks.Remove(stick))
            {
                _windows.Unplug(stick);
                _windows.PlugIn(size: StickSize);
            }
        });
        var error = Assert.Throws<MacBootException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, progress, default));
        Assert.Equal("drive-changed", error.Problem.Code);
        Assert.Empty(stick.Contents.Writes);
        Assert.Empty(_windows.Disks[^1].Contents.Writes);
    }

    [Theory]
    [InlineData(BuildStage.CheckingInstaller, false)]
    [InlineData(BuildStage.WritingFiles, true)]
    [InlineData(BuildStage.VerifyingDrive, true)]
    public void Cancelling_stops_the_job_and_lets_go_of_the_stick(BuildStage stage, bool erased)
    {
        var stick = _windows.PlugIn(size: StickSize);
        using var cancel = new CancellationTokenSource();
        var progress = new Recorder(report =>
        {
            if (report.Stage == stage)
            {
                cancel.Cancel();
            }
        });
        Assert.ThrowsAny<OperationCanceledException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, progress, cancel.Token));
        Assert.Equal(erased, stick.Contents.Writes.Count > 0);
        Assert.Equal("close disk 2", _windows.History[^1]);
        Assert.All(_windows.Volumes, volume => Assert.Null(volume.LockedBy));
    }

    [Fact]
    public void A_stick_that_refuses_the_first_write_keeps_its_old_partition_table()
    {
        var stick = _windows.PlugIn(size: StickSize);
        stick.Contents.Write(0, TestData.Bytes(4096));
        stick.Contents.BeforeWrite = _ => throw new System.ComponentModel.Win32Exception(5);
        var error = Assert.Throws<MacBootException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, null, default));
        Assert.Equal("drive-blocked", error.Problem.Code);
        Assert.Equal(TestData.Bytes(4096), stick.Contents.ReadBytes(0, 4096));
        Assert.Single(_windows.History, step => step == "write to disk 2");
    }

    [Fact]
    public void The_end_of_the_stick_is_cleared_before_the_start()
    {
        // Windows sometimes refuses to overwrite the end. Then the partition table at the start has to be intact still.
        var stick = _windows.PlugIn(size: StickSize);
        Run(new SyntheticInstaller(wrapped: true).Build(), stick, null, default);
        var writes = stick.Contents.Writes.Select(write => write.Offset).ToList();
        Assert.Equal(StickSize - (1 << 20), writes[0]);
        Assert.InRange(writes.IndexOf(0), 1, int.MaxValue);
    }

    [Fact]
    public void A_stick_that_forgets_what_was_written_is_never_called_finished()
    {
        var stick = _windows.PlugIn(size: StickSize);
        var progress = new Recorder(report =>
        {
            if (report is { Stage: BuildStage.WritingFiles } && report.Done == report.Total)
            {
                stick.Contents.Corrupt(stick.Contents.Writes.MaxBy(write => write.Length).Offset);
            }
        });
        var error = Assert.Throws<MacBootException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, progress, default));
        Assert.Equal("verification-failed", error.Problem.Code);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_window_and_the_worker_do_the_job_together(bool cardReader)
    {
        // Two processes in one: each side has its own view of the drives, and they only share the connection.
        var stick = _windows.PlugIn(size: StickSize);
        using var drive = new ConnectedDrives(_windows).Hold(stick.Identity, Installer);
        Assert.Null(await CreateAsync(drive));
        Assert.NotEmpty(stick.Contents.Writes);

        // Between two runs, somebody plugs in another drive that looks exactly the same.
        var written = stick.Contents.Writes.Count;
        var other = Swap(stick, cardReader);
        Assert.Equal("drive-changed", await CreateAsync(drive));
        Assert.Empty(other.Contents.Writes);
        Assert.Equal(cardReader ? 0 : written, stick.Contents.Writes.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_drive_swapped_while_Windows_asks_for_permission_is_not_even_opened(bool cardReader)
    {
        // The other one looks exactly the same, down to the serial number. The worker alone couldn't tell: it starts too late.
        var stick = _windows.PlugIn(size: StickSize);
        using var drive = new ConnectedDrives(_windows).Hold(stick.Identity, Installer);
        var other = Swap(stick, cardReader);
        Assert.Equal("drive-changed", await CreateAsync(drive));
        Assert.Empty(other.Contents.Writes);
        Assert.Empty(_windows.History);
    }

    [Fact]
    public async Task A_card_is_not_erased_when_the_user_was_shown_the_name_of_the_one_before()
    {
        // Seen on Windows 11: it doesn't notice when a card is swapped within a second. If the window can't make it look
        // again, the user confirms "EMPTY", but the card with the photos is in the reader.
        var reader = _windows.PlugIn(size: StickSize);
        var volume = _windows.Volumes.Single(volume => volume.Letter == "E:");
        (volume.Remembered, volume.MayBeRead) = (("EMPTY", "exFAT"), false);
        using (var drive = new ConnectedDrives(_windows).Hold(reader.Identity, Installer))
        {
            Assert.Equal("EMPTY (exFAT)", drive.Facts.VolumeNames);
            Assert.Equal("drive-changed", await CreateAsync(drive));
            Assert.Empty(reader.Contents.Writes);
        }

        // Once the user chooses it again, the right name is there.
        using var again = new ConnectedDrives(_windows).Hold(reader.Identity, Installer);
        Assert.Equal("PHOTOS (FAT32)", again.Facts.VolumeNames);
        Assert.Null(await CreateAsync(again));
        Assert.NotEmpty(reader.Contents.Writes);
    }

    [Fact]
    public void A_drive_whose_volumes_change_while_the_installer_is_checked_is_not_erased()
    {
        var stick = _windows.PlugIn(size: StickSize);
        var progress = new Recorder(_ => _windows.Volumes.Single(volume => volume.Letter == "E:").Label = "NEW PHOTOS");
        var error = Assert.Throws<MacBootException>(() => Run(new SyntheticInstaller(wrapped: true).Build(), stick, progress, default));
        Assert.Equal("drive-changed", error.Problem.Code);
        Assert.NotEmpty(progress.Reports);
        Assert.Empty(stick.Contents.Writes);
    }

    [Fact]
    public void Nothing_is_done_to_the_drive_unless_the_window_agrees()
    {
        var stick = _windows.PlugIn(size: StickSize);
        var progress = new Recorder();
        Assert.Throws<OperationCanceledException>(() => new InstallerJob(new ConnectedDrives(_windows), _ => SyntheticInstaller.Open(new SyntheticInstaller(wrapped: true).Build()))
            .Run(Confirmed(stick), () => throw new OperationCanceledException(), progress, default));
        Assert.Empty(progress.Reports);
        Assert.Empty(_windows.History);
    }

    /// <summary>Puts a drive in the place of this one that can't be told from it by anything it says.</summary>
    private FakeDisk Swap(FakeDisk stick, bool cardReader)
    {
        if (cardReader)
        {
            stick.SwapCard();
            return stick;
        }

        _windows.Unplug(stick);
        return _windows.PlugIn(size: StickSize);
    }

    /// <summary>Runs both sides as the app does, and returns the window's problem. Null means that the drive is finished.</summary>
    private async Task<string?> CreateAsync(HeldDrive drive)
    {
        var (window, worker) = Duplex.CreatePair();
        var job = Job(new SyntheticInstaller(wrapped: true).Build());
        var serving = Task.Run(() =>
        {
            using (worker)
            {
                return Worker.Serve(worker, job.Run);
            }
        });
        string? problem = null;
        using (window)
        {
            try
            {
                await WorkerClient.FollowAsync(window, new InstallerRequest(Installer, drive.Identity, drive.Facts.VolumeNames), drive.RequireSame, null, default).WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (MacBootException error)
            {
                problem = error.Problem.Code;
            }
        }

        Assert.Equal(problem is null, await serving);
        return problem;
    }

    private void Run(byte[] package, FakeDisk stick, IProgress<BuildProgress>? progress, CancellationToken cancel) =>
        Job(package).Run(Confirmed(stick), () => { }, progress, cancel);

    /// <summary>The request of a user who has seen what Windows says about the stick now.</summary>
    private InstallerRequest Confirmed(FakeDisk stick) =>
        new(Installer, stick.Identity, new ConnectedDrives(_windows).Scan().Single(drive => drive.DevicePath == stick.Path).VolumeNames);

    private InstallerJob Job(byte[] package) => new(new ConnectedDrives(_windows), path => path == Installer ? SyntheticInstaller.Open(package) : throw new FileNotFoundException());

    private sealed class Recorder(Action<BuildProgress>? react = null) : IProgress<BuildProgress>
    {
        public List<BuildProgress> Reports { get; } = [];

        public void Report(BuildProgress value)
        {
            Reports.Add(value);
            react?.Invoke(value);
        }
    }
}
