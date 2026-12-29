using System.ComponentModel;
using System.Runtime.Versioning;
using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.Storage;

/// <summary>The drives that are connected to this PC. Everything here works without administrator rights and changes nothing.</summary>
public sealed class ConnectedDrives
{
    private readonly IDiskApi _api;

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
            var volumes = VolumesByDisk();
            return AskAll(_api.ListDisks(), path => Describe(path, volumes), path => new DriveFacts(path));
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
    public IReadOnlySet<uint>? FindDisksInUse(string? installer)
    {
        try
        {
            var paths = _api.PathsInUse().Concat(installer is null ? [] : [installer]);
            var volumes = AskAll(paths, _api.VolumeOf, _ => throw new Win32Exception(WindowsError.Timeout)).OfType<string>().Append(_api.StartupVolume()).Distinct();
            return AskAll(volumes, DisksOf, _ => null).SelectMany(disks => disks ?? throw new Win32Exception(WindowsError.NotSupported)).ToHashSet();
        }
        catch (Win32Exception error)
        {
            Log.Write($"The disks that Windows uses couldn't be found: Windows error {error.NativeErrorCode}");
            return null;
        }
    }

    /// <summary>
    /// Takes hold of a drive, after checking again that it's the chosen one and that it may be erased. Nothing is written.
    /// While it's held, Windows may refuse to eject the drive.
    /// </summary>
    public HeldDrive Hold(DriveIdentity chosen, string installer) => new(_api, this, chosen, installer);

    /// <summary>Calls back whenever a drive may have come or gone, until the result is disposed.</summary>
    public IDisposable Watch(Action changed) => _api.Watch(changed);

    /// <summary>Asks Windows to make the drive safe to unplug. False when it didn't agree.</summary>
    public bool Eject(DriveIdentity drive)
    {
        try
        {
            return Scan().Any(found => found.Identity == drive) && _api.Eject(drive.DevicePath);
        }
        catch (Win32Exception error)
        {
            Log.Write($"The drive couldn't be ejected: Windows error {error.NativeErrorCode}");
            return false;
        }
    }

    internal IReadOnlyList<string> VolumesOn(uint disk) => [.. VolumesByDisk()[disk]];

    private DriveFacts Describe(string path, ILookup<uint, string> volumes)
    {
        try
        {
            using var disk = _api.Open(path, DeviceAccess.Query);
            var facts = DiskQuestions.Describe(disk, path);

            // Only drives that might be offered are asked what's on them. Asking the others could wake a sleeping hard drive.
            return facts is { IsUsb: true, IsRemovable: true, Number: { } number } ? facts with { Volumes = [.. volumes[number].Select(_api.DescribeVolume)] } : facts;
        }
        catch (Win32Exception error)
        {
            Log.Write($"A disk couldn't be opened: Windows error {error.NativeErrorCode}");
            return new DriveFacts(path);
        }
    }

    private ILookup<uint, string> VolumesByDisk() =>
        (from answer in AskAll(_api.ListVolumes(), volume => (Volume: volume, Disks: DisksOf(volume)), volume => (volume, null))
         from disk in answer.Disks ?? []
         select (Disk: disk, answer.Volume)).ToLookup(pair => pair.Disk, pair => pair.Volume);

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

    private IReadOnlyList<uint>? DisksOf(string volume)
    {
        try
        {
            using var handle = _api.Open(volume, DeviceAccess.Query);
            return DiskQuestions.DisksOf(handle);
        }
        catch (Win32Exception error)
        {
            Log.Write($"A volume couldn't be opened: Windows error {error.NativeErrorCode}");
            return null;
        }
    }
}
