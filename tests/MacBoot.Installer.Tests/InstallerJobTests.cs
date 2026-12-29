using MacBoot.Core;
using MacBoot.Storage;
using MacBoot.TestKit;

namespace MacBoot.Installer.Tests;

/// <summary>The whole job as the elevated process does it, on a stick of a Windows made of memory.</summary>
public class InstallerJobTests
{
    private const long StickSize = 1L << 30;
    private const string Installer = @"C:\InstallAssistant.pkg";
    private readonly FakeWindows _windows = new();

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void A_stick_becomes_an_installer_that_passes_verification(int sectorSize)
    {
        var stick = _windows.PlugIn(size: StickSize, sectorSize: sectorSize);
        var package = new SyntheticInstaller(wrapped: true).Build();
        Job(package).Run(new InstallerRequest(Installer, stick.Identity), null, default);

        // Windows is told to look at the drive only after everything was written and read back.
        var steps = _windows.History.Aggregate(new List<string>(), (list, step) =>
        {
            if (list.LastOrDefault() != step)
            {
                list.Add(step);
            }

            return list;
        });
        Assert.Equal(["open disk 2 alone", "lock E:", "dismount E:", "write to disk 2", "look at disk 2 again", "unlock E:", "close disk 2"], steps);

        // Checked once more from outside, against a package that's opened afresh.
        using var again = SyntheticInstaller.Open(package);
        var builder = new InstallerBuilder(again);
        builder.Prepare(default);
        builder.Verify(stick.Contents, default);
    }

    [Fact]
    public void Nothing_is_opened_for_writing_when_the_installer_is_damaged()
    {
        var stick = _windows.PlugIn(size: StickSize);
        var package = new SyntheticInstaller(wrapped: true).Build();
        package[package.Length / 2] ^= 1;
        Assert.Throws<MacBootException>(() => Job(package).Run(new InstallerRequest(Installer, stick.Identity), null, default));
        Assert.Empty(_windows.History);
    }

    [Fact]
    public void A_stick_that_is_too_small_is_refused_before_anything_else()
    {
        var stick = _windows.PlugIn(size: 100 << 20);
        var progress = new Recorder();
        var error = Assert.Throws<MacBootException>(() => Job(new SyntheticInstaller(wrapped: true).Build()).Run(new InstallerRequest(Installer, stick.Identity), progress, default));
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
        var error = Assert.Throws<MacBootException>(() => Job(new SyntheticInstaller(wrapped: true).Build()).Run(new InstallerRequest(Installer, stick.Identity), progress, default));
        Assert.Equal("drive-changed", error.Problem.Code);
        Assert.Empty(stick.Contents.Writes);
        Assert.Empty(_windows.Disks[^1].Contents.Writes);
    }

    [Theory]
    [InlineData(BuildStage.CheckingInstaller, false)]
    [InlineData(BuildStage.WritingFiles, true)]
    [InlineData(BuildStage.VerifyingDrive, true)]
    public void Cancelling_stops_the_job_and_lets_go_of_the_stick(BuildStage stage, bool opened)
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
        Assert.ThrowsAny<OperationCanceledException>(() => Job(new SyntheticInstaller(wrapped: true).Build()).Run(new InstallerRequest(Installer, stick.Identity), progress, cancel.Token));
        Assert.Equal(opened, _windows.History.Count > 0);
        Assert.True(!opened || _windows.History[^1] == "close disk 2");
        Assert.All(_windows.Volumes, volume => Assert.Null(volume.LockedBy));
    }

    [Fact]
    public void A_stick_that_refuses_the_first_write_keeps_its_old_partition_table()
    {
        var stick = _windows.PlugIn(size: StickSize);
        stick.Contents.Write(0, TestData.Bytes(4096));
        stick.Contents.BeforeWrite = _ => throw new System.ComponentModel.Win32Exception(5);
        var error = Assert.Throws<MacBootException>(() => Job(new SyntheticInstaller(wrapped: true).Build()).Run(new InstallerRequest(Installer, stick.Identity), null, default));
        Assert.Equal("drive-blocked", error.Problem.Code);
        Assert.Equal(TestData.Bytes(4096), stick.Contents.ReadBytes(0, 4096));
        Assert.Single(_windows.History, step => step == "write to disk 2");
    }

    [Fact]
    public void The_end_of_the_stick_is_cleared_before_the_start()
    {
        // Windows sometimes refuses to overwrite the end. Then the partition table at the start has to be intact still.
        var stick = _windows.PlugIn(size: StickSize);
        Job(new SyntheticInstaller(wrapped: true).Build()).Run(new InstallerRequest(Installer, stick.Identity), null, default);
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
        var error = Assert.Throws<MacBootException>(() => Job(new SyntheticInstaller(wrapped: true).Build()).Run(new InstallerRequest(Installer, stick.Identity), progress, default));
        Assert.Equal("verification-failed", error.Problem.Code);
    }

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
