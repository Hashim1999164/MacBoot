using System.ComponentModel;
using System.Diagnostics;
using MacBoot.Core;
using MacBoot.Core.Drives;
using Windows.Win32;

namespace MacBoot.Storage;

/// <summary>
/// A drive that can't be swapped unnoticed any more. The window takes hold of the drive that the user picked, shows what
/// it read after that, and asks the user to confirm it. The process that writes takes a hold of its own.
/// This is also the only way to get write access to a disk, and it trusts nothing that was found out earlier: the drive is
/// looked up, judged and compared once more, the last time through the same handle that will be written to.
/// </summary>
public sealed class HeldDrive : IDisposable
{
    private readonly IDiskApi _api;
    private readonly ConnectedDrives _drives;
    private readonly string _installer;
    private readonly IDeviceHandle _hold;

    internal HeldDrive(IDiskApi api, ConnectedDrives drives, DriveIdentity chosen, string installer)
    {
        (_api, _drives, Identity, _installer) = (api, drives, chosen, installer);
        try
        {
            _hold = api.Open(chosen.DevicePath, DeviceAccess.Query);
        }
        catch (Win32Exception error)
        {
            throw WindowsError.Explain(error, Problems.DriveGone);
        }

        try
        {
            // MacBoot holds on to the drive now. Whatever it finds out from here on belongs to this drive, or it notices.
            Facts = Find();
        }
        catch
        {
            _hold.Dispose();
            throw;
        }
    }

    public DriveIdentity Identity { get; }

    /// <summary>What Windows says about the drive since MacBoot has held on to it. This is what the user has to confirm.</summary>
    public DriveFacts Facts { get; }

    /// <summary>How long to wait for other programs to let go of the drive.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Fails unless this is still the drive that MacBoot took hold of. Windows drops the first handle when the drive is
    /// unplugged. So as long as it answers, this can't be another drive that looks exactly the same. A card can be swapped
    /// without that, but then the count goes up.
    /// </summary>
    public void RequireSame()
    {
        if (DiskQuestions.NumberOf(_hold) != Facts.Number || DiskQuestions.MediaChangesOf(_hold) != Facts.MediaChanges)
        {
            throw new MacBootException(Problems.DriveChanged);
        }
    }

    /// <summary>
    /// Fails unless the drive holds what the user was shown, given as <see cref="DriveFacts.VolumeNames"/>. This can only be
    /// relied on once the drive has been opened for erasing and closed again. When a card is swapped within about a second,
    /// Windows 11 goes on giving the name of the card before, until something makes it look at the volume again.
    /// </summary>
    public void RequireVolumes(string names)
    {
        if (Find().VolumeNames != names)
        {
            throw new MacBootException(Problems.DriveChanged);
        }
    }

    /// <summary>
    /// Opens the drive for writing and keeps every other program off it. The user must have confirmed it. Nothing has been
    /// written when this returns or fails. After it returns, writing erases the drive.
    /// </summary>
    public UsbDrive OpenForErasing(CancellationToken cancel)
    {
        Find();
        RequireSame();
        var number = Facts.Number!.Value;
        var volumes = new Dictionary<string, IDeviceHandle>();
        IDeviceHandle? disk = null;
        try
        {
            // This time the answers come from the disk that's about to be written. The number is what connects it to the
            // confirmed device path, and Windows doesn't give a number to another disk while the first one is connected.
            disk = Patiently(() => OpenDisk(number), Problems.DriveBlocked, cancel);
            var opened = DiskQuestions.Describe(disk, Identity.DevicePath) with { Volumes = [] };
            Require(opened);
            if (opened.Number != number)
            {
                throw new MacBootException(Problems.DriveChanged);
            }

            RequireSame();

            // Windows refuses writes to any part of a disk that belongs to a volume in use. Another volume can turn up
            // while the first ones are being locked, so this goes on until there are no new ones.
            while (_drives.VolumesOn(number, volumes.Keys).FirstOrDefault() is { } volume)
            {
                volumes.Add(volume, Lock(volume, disk, cancel));
            }

            // Locking can take a while, so this is the last look. From here on, every write starts with one of its own.
            RequireSame();
            return new UsbDrive(disk, volumes.Values, Identity.Size, opened.SectorSize!.Value, Facts.MediaChanges!.Value);
        }
        catch (Exception error)
        {
            foreach (var volume in volumes.Values)
            {
                volume.Dispose();
            }

            disk?.Dispose();
            if (error is Win32Exception windows)
            {
                throw WindowsError.Explain(windows, Problems.DriveBlocked);
            }

            throw;
        }
    }

    public void Dispose() => _hold.Dispose();

    private DriveFacts Find()
    {
        var found = _drives.Scan().FirstOrDefault(drive => drive.DevicePath == Identity.DevicePath) ?? throw new MacBootException(Problems.DriveGone);
        Require(found);
        return found;
    }

    private void Require(DriveFacts drive)
    {
        if (drive.Identity is { } identity && identity != Identity)
        {
            throw new MacBootException(Problems.DriveChanged);
        }

        switch (DriveSafety.Judge(drive, _drives.FindDisksInUse(_installer)))
        {
            case DriveVerdict.Usable:
                return;
            case DriveVerdict.WriteProtected:
                throw new MacBootException(Problems.DriveWriteProtected);
            case var verdict:
                Log.Write($"The drive was refused: {verdict}");
                throw new MacBootException(Problems.DriveNotAllowed);
        }
    }

    private IDeviceHandle OpenDisk(uint number)
    {
        // This is the name Microsoft documents for raw access. Opening it alone keeps a second program from writing to
        // the drive at the same time.
        var path = $@"\\.\PhysicalDrive{number}";
        try
        {
            return _api.Open(path, DeviceAccess.ReadWriteAlone);
        }
        catch (Win32Exception error) when (error.NativeErrorCode == WindowsError.SharingViolation)
        {
            // Some Windows services hold on to a drive without writing to it, which Rufus also ran into. The volume locks
            // and the final check of everything written still protect the result.
            return _api.Open(path, DeviceAccess.ReadWrite);
        }
    }

    private IDeviceHandle Lock(string volume, IDeviceHandle disk, CancellationToken cancel)
    {
        // Open files don't get in the way here, only of the lock below. What does is another program's lock, or a company's
        // rule against writing to USB drives. Windows 11 says "access denied" to both.
        var handle = Patiently(() => _api.Open(volume, DeviceAccess.ReadWrite), Problems.DriveBlocked, cancel);
        try
        {
            // The lock fails while anything on the volume is open, and it's never forced. That also protects drives in
            // ways no list of rules covers: whatever uses this one may be a file the user still needs.
            Patiently(() => handle.Ask(PInvoke.FSCTL_LOCK_VOLUME), Problems.DriveBusy, cancel);
            RequireUnencrypted(handle, disk);
            handle.Ask(PInvoke.FSCTL_DISMOUNT_VOLUME);
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    /// BitLocker goes on protecting what it needs for itself on a drive, even when MacBoot has locked the volume. Windows 11
    /// refused that only after the first GB had been overwritten. BitLocker sits between the volume and the disk, so the
    /// same place doesn't look the same from both sides. That shows it before anything is written.
    /// </summary>
    private void RequireUnencrypted(IDeviceHandle volume, IDeviceHandle disk)
    {
        if (DiskQuestions.StartOf(volume) is not { } start)
        {
            return;
        }

        var (fromVolume, fromDisk) = (new byte[Facts.SectorSize!.Value], new byte[Facts.SectorSize!.Value]);
        try
        {
            volume.Read(0, fromVolume);
            disk.Read(start, fromDisk);
        }
        catch (Win32Exception error) when (error.NativeErrorCode != WindowsError.LockedByBitLocker && !WindowsError.IsGone(error))
        {
            // A place that can't be read may well be written, and then everything is read back anyway.
            Log.Write($"The start of a volume couldn't be read: Windows error {error.NativeErrorCode}");
            return;
        }

        if (!fromVolume.AsSpan().SequenceEqual(fromDisk))
        {
            throw new MacBootException(Problems.DriveEncrypted);
        }
    }

    /// <summary>Virus scanners and Explorer often hold a drive for a moment, so a refusal isn't final right away.</summary>
    private T Patiently<T>(Func<T> attempt, Problem refused, CancellationToken cancel)
    {
        for (var watch = Stopwatch.StartNew(); ;)
        {
            try
            {
                return attempt();
            }
            catch (Win32Exception error) when (error.NativeErrorCode is WindowsError.AccessDenied or WindowsError.SharingViolation)
            {
                if (watch.Elapsed >= Patience)
                {
                    throw new MacBootException(refused, error);
                }

                cancel.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(Math.Min(250, Patience.TotalMilliseconds)));
                cancel.ThrowIfCancellationRequested();
            }
        }
    }
}
