using System.ComponentModel;
using MacBoot.Core.Drives;

namespace MacBoot.Storage;

internal enum DeviceAccess
{
    /// <summary>Only asking questions. Needs no administrator rights, and can't read or change what's stored.</summary>
    Query,

    /// <summary>Only reading raw contents. With a volume on a removable drive, the account on the PC's own screen may do that.</summary>
    Read,

    /// <summary>Reading and writing raw contents. Windows requires sharing when a volume is opened this way.</summary>
    ReadWrite,

    /// <summary>Reading and writing raw contents while no other program can open the device for writing.</summary>
    ReadWriteAlone,
}

/// <summary>
/// The few things this project needs from Windows, so that every decision built on them can be tested without a drive.
/// Each member throws <see cref="Win32Exception"/> when Windows refuses.
/// </summary>
internal interface IDiskApi
{
    /// <summary>The device paths of all disks that are connected now.</summary>
    IReadOnlyList<string> ListDisks();

    /// <summary>The permanent names of all volumes, "\\?\Volume{...}", without a trailing backslash.</summary>
    IReadOnlyList<string> ListVolumes();

    /// <summary>Letter, name and format of a volume, as far as Windows knows them.</summary>
    DriveVolume DescribeVolume(string volume);

    /// <summary>The volume that holds a file or folder, or null when it's on the network.</summary>
    string? VolumeOf(string path);

    /// <summary>The Windows folder and MacBoot's own program file.</summary>
    IReadOnlyList<string> PathsInUse();

    /// <summary>The volume that this computer started from.</summary>
    string StartupVolume();

    IDeviceHandle Open(string path, DeviceAccess access);

    /// <summary>Calls back whenever a disk or volume comes or goes, until the result is disposed.</summary>
    IDisposable Watch(Action changed);

    /// <summary>Asks Windows to make a disk safe to unplug. False when something still uses it.</summary>
    bool Eject(string disk);
}

/// <summary>An open disk or volume.</summary>
internal interface IDeviceHandle : IDisposable
{
    /// <summary>Sends a control code and returns the answer.</summary>
    byte[] Ask(uint code, ReadOnlySpan<byte> question = default, int maxAnswer = 0);

    /// <summary>Reads whole sectors.</summary>
    void Read(long offset, Span<byte> buffer);

    /// <summary>Writes whole sectors.</summary>
    void Write(long offset, ReadOnlySpan<byte> data);

    void Flush();
}
