using System.Security.Cryptography;
using MacBoot.Core;
using MacBoot.Filesystems;
using MacBoot.Filesystems.HfsPlus;
using MacBoot.Packages;
using MacBoot.Verification;

namespace MacBoot.Installer;

/// <summary>
/// Turns an installer package into an installer drive, in three steps that must run in this order:
/// <see cref="Prepare"/> reads and checks everything and writes nothing; <see cref="Write"/> erases and fills the
/// drive; <see cref="Verify"/> reads it back. Only when the last one returns is the drive finished.
/// </summary>
public sealed class InstallerBuilder(MacInstallerPackage package, IProgress<BuildProgress>? progress = null)
{
    private readonly InstallerMedia _media = new(package);
    private byte[] _packageHash = [];
    private MediaRecord? _plan;

    /// <summary>Whether Intel Macs can start from the drive too, and not only Macs with Apple silicon.</summary>
    public bool HasIntelStartup => _media.BootFile is not null;

    /// <summary>The smallest drive that's certain to be large enough: an estimate at first, exact after <see cref="Prepare"/>.</summary>
    public long RequiredSize => DriveLayout.Overhead + (_plan is { } plan ? SizeOnDrive(plan) : RoundUp(package.File.Length) + _media.EstimatedSize);

    /// <summary>
    /// Checks the whole package against Apple's checksums and, at the same time, goes through writing everything else
    /// without a drive. A damaged or unfamiliar installer is found here, before anything is erased.
    /// </summary>
    public void Prepare(CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var rehearsal = Task.Run(() =>
        {
            _media.CheckBootFiles();
            return WriteVolume(new RehearsalVolume(), packageHash: null, progress: null, stop.Token);
        }, CancellationToken.None);
        try
        {
            _packageHash = package.Check(Report(BuildStage.CheckingInstaller, package.File.Length), cancel);
            _plan = new MediaRecord(_media.VolumeName, _media.BootFile,
                [.. rehearsal.GetAwaiter().GetResult(), Record(_media.PackageItem(_packageHash), _packageHash)]);
        }
        catch (Exception error)
        {
            // Let the other half stop before reporting. What it says no longer matters: this error came first.
            stop.Cancel();
            ((IAsyncResult)rehearsal).AsyncWaitHandle.WaitOne();

            // Past Check, the package is exactly what Apple signed. If it still makes no sense, MacBoot doesn't know it.
            throw Explain(error, Problems.UnknownInstaller);
        }
    }

    /// <summary>Erases the drive and writes the installer to it.</summary>
    public void Write(BlockDevice device, CancellationToken cancel)
    {
        var plan = _plan ?? throw new InvalidOperationException("Prepare has to succeed first.");
        if (device.Length < RequiredSize)
        {
            throw new MacBootException(Problems.DriveTooSmall(RequiredSize, device.Length));
        }

        try
        {
            progress?.Report(new BuildProgress(BuildStage.PreparingDrive, 0, 0));
            var layout = DriveLayout.For(device);
            BlockDevice Open(GptPartition partition) => device.Region(partition.FirstSector * device.SectorSize, partition.SectorCount * device.SectorSize);
            Erase(device, cancel);
            Fat32Formatter.Format(Open(layout.System), "EFI", BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)), cancel);
            var written = WriteVolume(Open(layout.Main), _packageHash, Report(BuildStage.WritingFiles, SizeOnDrive(plan)), cancel);
            if (!written.SequenceEqual(plan.Items))
            {
                throw new InvalidDataException("The package gave other contents than when it was checked.");
            }

            // The partition table goes last. Until it's there, neither Windows nor a Mac sees anything on the drive, so
            // an interrupted one can't be mistaken for a finished one.
            cancel.ThrowIfCancellationRequested();
            new GuidPartitionTable(Guid.NewGuid(), [layout.System, layout.Main]).Write(device);
        }
        catch (Exception error)
        {
            // The package made sense a moment ago, so something has happened to the file since.
            throw Explain(error, Problems.DamagedPackage);
        }
    }

    /// <summary>Reads the whole drive back. Throws if anything on it differs from what the package holds.</summary>
    public void Verify(BlockDevice device, CancellationToken cancel)
    {
        var plan = _plan ?? throw new InvalidOperationException("Prepare has to succeed first.");
        MediaVerifier.Verify(device, plan, Report(BuildStage.VerifyingDrive, plan.Items.Where(item => item.Sha256 is not null).Sum(item => item.Size)), cancel);
    }

    /// <summary>
    /// Clears both ends of the drive, where partition tables live, so that nothing sees the old contents. The end goes
    /// first: Rufus notes that Windows sometimes refuses to have it overwritten, and then the old contents still work.
    /// </summary>
    private static void Erase(BlockDevice device, CancellationToken cancel)
    {
        const int Edge = 1 << 20;
        device.WriteZeros(device.Length - Edge, Edge, cancel);
        device.WriteZeros(0, Edge, cancel);
        device.Flush();
    }

    private List<RecordedItem> WriteVolume(BlockDevice volume, byte[]? packageHash, IProgress<long>? progress, CancellationToken cancel)
    {
        using var writer = new HfsPlusWriter(volume, _media.VolumeName, progress);
        var items = new List<RecordedItem>();
        foreach (var item in _media.Items(packageHash))
        {
            byte[]? hash = null;
            if (item.Target is not null)
            {
                writer.AddLink(item.Path, item.Target, item.Attributes);
            }
            else if (item.Open is not null)
            {
                using var contents = item.Open();
                hash = writer.AddFile(item.Path, item.Size, contents, item.Attributes, cancel);
            }
            else
            {
                writer.AddFolder(item.Path, item.Attributes);
            }

            items.Add(Record(item, hash));
        }

        writer.Finish(_media.BootFile, cancel);
        return items;
    }

    private static RecordedItem Record(MediaItem item, byte[]? hash)
    {
        var type = item.Target is not null ? 0xA000 : item.IsFolder ? 0x4000 : 0x8000;
        var attributes = item.Attributes;
        return new RecordedItem(item.Path, type | attributes.Permissions, attributes.UserId, attributes.GroupId, attributes.StoredTime, item.Size,
            hash is null ? null : Convert.ToHexString(hash), item.Target);
    }

    private static long SizeOnDrive(MediaRecord plan) => plan.Items.Sum(item => RoundUp(item.Size));

    private static long RoundUp(long size) => (size + HfsPlusWriter.BlockSize - 1) / HfsPlusWriter.BlockSize * HfsPlusWriter.BlockSize;

    /// <summary>Drives report their own problems, so any other I/O error comes from the package file.</summary>
    private static Exception Explain(Exception error, Problem unexpectedContents) => error switch
    {
        InvalidDataException or EndOfStreamException => new MacBootException(unexpectedContents, error),
        IOException => new MacBootException(Problems.FileUnreadable, error),
        _ => error,
    };

    private StageReporter? Report(BuildStage stage, long total) => progress is null ? null : new StageReporter(progress, stage, total);

    private sealed class StageReporter(IProgress<BuildProgress> target, BuildStage stage, long total) : IProgress<long>
    {
        public void Report(long value) => target.Report(new BuildProgress(stage, value, total));
    }
}
