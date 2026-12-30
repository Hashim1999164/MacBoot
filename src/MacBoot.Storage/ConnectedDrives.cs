using System.ComponentModel;
using System.Runtime.Versioning;
using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.Storage;

/// <summary>The drives that are connected to this PC. Everything here works without administrator rights and changes nothing.</summary>
public sealed class ConnectedDrives
{
    private readonly IDiskApi _api;

    /// <summary>Taken for a look at all drives and for ejecting one. Windows refuses to eject a drive while it's being looked at.</summary>
    private readonly Lock _oneAtATime = new();

    [SupportedOSPlatform("windows10.0")]
    public ConnectedDrives()
        : this(new Win32DiskApi())
    {
    }

    internal ConnectedDrives(IDiskApi api) => _api = api;

    /// <summary>How long a disk or volume may take to answer.</summary>
    internal TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>
    /// Every disk Windows knows, with all that could be found out about it. <see cref="DriveSafety"/> says which of them
    /// may be erased.
    /// </summary>
    public IReadOnlyList<DriveFacts> Scan()
    {
        try
        {
            lock (_oneAtATime)
            {
                var volumes = VolumesByDisk();
                return AskAll(_api.ListDisks(), path => Describe(path, volumes), path => new DriveFacts(path));
            }
        }
        catch (Win32Exception error)
        {
            throw new MacBootException(Problems.DrivesUnknown, error);
        }
    }

    /// <summary>
    /// The disks that must never be erased: the one this PC started from, the ones Windows and MacBoot run from, and the
    /// one that holds the chosen installer. Null when any of these can't be found out, and then no drive is safe.
    /// </summary>
    /// <exception cref="MacBootException">The installer itself can't be found. That's not the drives' fault.</exception>
    public IReadOnlySet<uint>? FindDisksInUse(string? installer)
    {
        try
        {
            var paths = _api.PathsInUse().Concat(installer is null ? [] : [installer]);
            var volumes = AskAll(paths, VolumeOf, path => throw NotFound(path, new Win32Exception(WindowsError.Timeout))).OfType<string>().Append(_api.StartupVolume()).Distinct();
            return AskAll(volumes, DisksOf, _ => null).SelectMany(disks => disks is { Count: > 0 } ? disks : throw new Win32Exception(WindowsError.NotSupported)).ToHashSet();
        }
        catch (Win32Exception error)
        {
            Log.Write($"The disks that Windows uses couldn't be found: Windows error {error.NativeErrorCode}");
            return null;
        }

        string? VolumeOf(string path)
        {
            try
            {
                return _api.VolumeOf(path);
            }
            catch (Win32Exception error)
            {
                throw NotFound(path, error);
            }
        }

        Exception NotFound(string path, Win32Exception error) => path == installer ? new MacBootException(Problems.FileUnreadable, error) : error;
    }

    /// <summary>
    /// Takes hold of a drive, after checking again that it's the chosen one and that it may be erased. Nothing is written.
    /// While it's held, Windows may refuse to eject the drive.
    /// </summary>
    public HeldDrive Hold(DriveIdentity chosen, string installer) => new(_api, this, chosen, installer);

    /// <summary>
    /// Calls back whenever a drive may have come or gone, until the result is disposed. A card that's put into a card reader
    /// may go unnoticed, because the reader itself doesn't come or go. That's why the list has to be read again when it's opened.
    /// </summary>
    public IDisposable Watch(Action changed) => _api.Watch(changed);

    /// <summary>Asks Windows to make the drive safe to unplug. False when it didn't agree.</summary>
    public bool Eject(DriveIdentity drive)
    {
        try
        {
            lock (_oneAtATime)
            {
                return Scan().Any(found => found.Identity == drive) && _api.Eject(drive.DevicePath);
            }
        }
        catch (Exception error) when (error is Win32Exception or MacBootException)
        {
            Log.Write($"The drive couldn't be ejected: Windows error {(error.GetBaseException() as Win32Exception)?.NativeErrorCode}");
            return false;
        }
    }

    /// <summary>
    /// The volumes on a disk, without the <paramref name="locked"/> ones: Windows may not let anybody look at those. Fails
    /// when a volume doesn't say where it is, because it could be on this disk. Needs administrator rights to be reliable.
    /// </summary>
    internal IReadOnlyList<string> VolumesOn(uint disk, IReadOnlyCollection<string> locked)
    {
        var volumes = AskVolumes(_api.ListVolumes().Except(locked));
        return volumes.All(answer => answer.Disks is not null)
            ? [.. volumes.Where(answer => answer.Disks!.Contains(disk)).Select(answer => answer.Volume)]
            : throw new MacBootException(Problems.DrivesUnknown);
    }

    private DriveFacts Describe(string path, ILookup<uint, string> volumes)
    {
        try
        {
            using var disk = _api.Open(path, DeviceAccess.Query);
            var facts = DiskQuestions.Describe(disk, path);
            if (facts is not { IsUsb: true, IsRemovable: true, Number: { } number })
            {
                // Only drives that might be offered are asked what's on them. Asking the others could wake a sleeping hard drive.
                return facts;
            }

            foreach (var volume in volumes[number])
            {
                MakeWindowsLook(volume);
            }

            // A company can forbid writing to drives without BitLocker, and a partition can be marked as read-only. The disk
            // doesn't know about that and says that it can be written. Windows would then refuse only some of the writes.
            return facts with
            {
                IsWritable = volumes[number].Any(IsWriteProtected) ? false : facts.IsWritable,
                Volumes = [.. volumes[number].Select(_api.DescribeVolume)],
            };
        }
        catch (Win32Exception error)
        {
            Log.Write($"A disk couldn't be opened: Windows error {error.NativeErrorCode}");
            return new DriveFacts(path);
        }
    }

    /// <summary>
    /// When a card in a reader is swapped within about a second, Windows 11 doesn't notice, and goes on giving the name of the
    /// card before. Reading from the volume makes it look. That fails once, with error 34 for "wrong disk", and then the name
    /// is right. Without administrator rights, only the account on the PC's own screen may do this, so the process that
    /// writes compares the names once more.
    /// </summary>
    private void MakeWindowsLook(string volume)
    {
        try
        {
            // This many bytes are whole sectors on every drive that MacBoot accepts.
            using var handle = _api.Open(volume, DeviceAccess.Read);
            handle.Read(0, new byte[4096]);
        }
        catch (Win32Exception error)
        {
            Log.Write($"The start of a volume couldn't be read: Windows error {error.NativeErrorCode}");
        }
    }

    /// <summary>
    /// For showing drives. A volume that doesn't answer is left out here, because a program without administrator rights may
    /// not be allowed to ask every volume, and then the user would never see a drive.
    /// </summary>
    private ILookup<uint, string> VolumesByDisk() =>
        (from answer in AskVolumes(_api.ListVolumes())
         from disk in answer.Disks ?? []
         select (Disk: disk, answer.Volume)).ToLookup(pair => pair.Disk, pair => pair.Volume);

    private (string Volume, IReadOnlyList<uint>? Disks)[] AskVolumes(IEnumerable<string> volumes) =>
        AskAll(volumes, volume => (volume, DisksOf(volume)), volume => (volume, null));

    /// <summary>
    /// Asks many devices at once and keeps the order. A failing one can take minutes to answer. It's given up on after a
    /// while, so that it doesn't hide the others. Rufus does this too.
    /// </summary>
    private T[] AskAll<T>(IEnumerable<string> devices, Func<string, T> question, Func<string, T> withoutAnswer)
    {
        var questions = devices.Select(device => (Device: device, Answer: Task.Factory.StartNew(() => question(device), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default))).ToArray();
        Task.WhenAll(questions.Select(item => item.Answer)).ContinueWith(_ => { }, TaskScheduler.Default).Wait(Patience);
        return [.. questions.Select(item =>
        {
            if (item.Answer.IsCompleted)
            {
                return item.Answer.GetAwaiter().GetResult();
            }

            Log.Write("A disk or volume didn't answer in time.");
            return withoutAnswer(item.Device);
        })];
    }

    private bool IsWriteProtected(string volume)
    {
        try
        {
            using var handle = _api.Open(volume, DeviceAccess.Query);
            return !DiskQuestions.IsWritable(handle);
        }
        catch (Win32Exception error)
        {
            Log.Write($"A volume didn't tell whether it can be written: Windows error {error.NativeErrorCode}");
            return false;
        }
    }

    private IReadOnlyList<uint>? DisksOf(string volume)
    {
        try
        {
            using var handle = _api.Open(volume, DeviceAccess.Query);
            return DiskQuestions.DisksOf(handle);
        }
        catch (Win32Exception error) when (WindowsError.IsGone(error))
        {
            // It disappeared after Windows had listed it.
            return [];
        }
        catch (Win32Exception error)
        {
            Log.Write($"A volume couldn't be opened: Windows error {error.NativeErrorCode}");
            return null;
        }
    }
}
