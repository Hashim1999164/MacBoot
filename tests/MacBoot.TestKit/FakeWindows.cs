using System.Buffers.Binary;
using System.ComponentModel;
using System.Text;
using MacBoot.Core.Drives;
using MacBoot.Storage;

namespace MacBoot.TestKit;

/// <summary>A disk for <see cref="FakeWindows"/>. By default it's an ordinary USB stick.</summary>
internal sealed class FakeDisk(uint number, long size = 32_000_000_000, int sectorSize = 512)
{
    public uint Number { get; set; } = number;

    public string Path { get; set; } = $@"\\?\usbstor#disk&ven_sandisk&prod_ultra&rev_1.00#4c53000{number}&0#{{53f56307-b6bf-11d0-94f2-00a0c91efb8b}}";

    public string? Vendor { get; set; } = "SanDisk ";

    public string? Product { get; set; } = "Ultra USB 3.0   ";

    public string? Serial { get; set; } = $"4C53000{number}";

    public uint Bus { get; set; } = 7;

    public bool Removable { get; set; } = true;

    public bool WriteProtected { get; set; }

    public MemoryDevice Contents { get; private set; } = new(size, sectorSize);

    /// <summary>How often the driver heard that something else may be in the device now.</summary>
    public uint MediaChanges { get; private set; }

    /// <summary>Error codes for questions this disk doesn't answer.</summary>
    public Dictionary<uint, int> Refusals { get; } = [];

    /// <summary>Changes an answer on its way back.</summary>
    public Func<uint, byte[], byte[]>? Distort { get; set; }

    /// <summary>How many times opening it for writing fails, and with which error.</summary>
    public (int Times, int Error) OpenFailures { get; set; }

    /// <summary>True while another program has it open for writing.</summary>
    public bool SharedByOthers { get; set; }

    /// <summary>
    /// Puts another card of the same size into this card reader. The reader stays connected, so every handle and every lock
    /// goes on working. Only the count tells.
    /// </summary>
    public void SwapCard() => (Contents, MediaChanges) = (new MemoryDevice(Contents.Length, Contents.SectorSize), MediaChanges + 1);

    public DriveIdentity Identity => new(Path, Serial ?? string.Empty, $"{Vendor?.Trim()} {Product?.Trim()}".Trim(), Contents.Length);
}

/// <summary>A volume for <see cref="FakeWindows"/>.</summary>
internal sealed class FakeVolume(string letter, params FakeDisk[] disks)
{
    public string Name { get; } = $@"\\?\Volume{{{Guid.NewGuid()}}}";

    public string Letter { get; } = letter;

    public FakeDisk[] Disks { get; } = disks;

    public string? Label { get; set; } = "PHOTOS";

    public string? Format { get; set; } = "FAT32";

    /// <summary>
    /// The card that was in the reader before this one, when Windows hasn't noticed the swap. It goes on giving that one's
    /// name and format until somebody reads from the volume or takes it out of use, as Windows 11 does.
    /// </summary>
    public (string? Label, string? Format)? Remembered { get; set; }

    /// <summary>Whether this account may read from it. On Windows 11, the one on the PC's own screen may, and administrators.</summary>
    public bool MayBeRead { get; set; } = true;

    /// <summary>How many more times locking fails because something on the volume is open.</summary>
    public int BusyFor { get; set; }

    /// <summary>Error codes for questions this volume doesn't answer.</summary>
    public Dictionary<uint, int> Refusals { get; } = [];

    /// <summary>The error when somebody only wants to ask it something.</summary>
    public int? OpenError { get; set; }

    /// <summary>The error when somebody wants to write to it. Windows 11 says 5 when a policy forbids writing to USB drives.</summary>
    public int? WriteError { get; set; }

    /// <summary>The error when somebody reads from it.</summary>
    public int? ReadError { get; set; }

    /// <summary>Whether Windows keeps this volume from being changed. The disk it's on says nothing about that.</summary>
    public bool WriteProtected { get; set; }

    /// <summary>Whether something like BitLocker sits between the volume and the disk. Then the two don't show the same.</summary>
    public bool IsEncrypted { get; set; }

    /// <summary>Called before each answer. Tests use it to keep others waiting.</summary>
    public Action? BeforeAnswer { get; set; }

    /// <summary>7 is a disk, 2 a CD or DVD drive.</summary>
    public uint DeviceType { get; set; } = 7;

    public object? LockedBy { get; set; }
}

/// <summary>
/// A Windows made of memory. It answers in the same bytes as the real one. They are laid out here by hand from
/// Microsoft's documentation, not with the structures the app uses, so a mistake in those shows up. It also refuses what
/// Windows refuses: writing into a volume that isn't locked, uneven transfers, and using a drive that was unplugged.
/// </summary>
internal sealed class FakeWindows : IDiskApi
{
    private const uint QueryProperty = 0x2D1400, DeviceNumber = 0x2D1080, Geometry = 0x700A0, Writable = 0x70024, LookAgain = 0x70140, CheckVerify = 0x2D0800;
    private const uint Extents = 0x560000, Lock = 0x90018, Dismount = 0x90020;
    private const long VolumeStart = 1L << 20;
    private readonly List<string> _history = [];

    public FakeWindows()
    {
        var system = new FakeDisk(0) { Path = @"\\?\scsi#disk&ven_nvme&prod_samsung#5&1#{53f56307-b6bf-11d0-94f2-00a0c91efb8b}", Vendor = "NVMe", Product = "Samsung SSD", Serial = "S5G", Bus = 17, Removable = false };
        Disks.Add(system);
        Volumes.Add(StartupDisk = new FakeVolume(string.Empty, system));
        Volumes.Add(new FakeVolume("C:", system) { Format = "NTFS" });
        Files[@"C:\Windows"] = Volumes[1];
        Files[@"C:\Tools\MacBoot.exe"] = Volumes[1];
        Files[@"C:\InstallAssistant.pkg"] = Volumes[1];
    }

    public List<FakeDisk> Disks { get; } = [];

    public List<FakeVolume> Volumes { get; } = [];

    public FakeVolume? StartupDisk { get; set; }

    /// <summary>Which volume a file is on. Null is the network, and a missing file is an error.</summary>
    public Dictionary<string, FakeVolume?> Files { get; } = [];

    /// <summary>Called with the path before Windows says where a file is. Lets a test make that take a long time.</summary>
    public Action<string>? BeforeVolumeOf { get; set; }

    /// <summary>Everything that was opened for writing, locked, written or closed, in order.</summary>
    public IReadOnlyList<string> History => _history;

    /// <summary>Called before each step with the text that will go into <see cref="History"/>. Tests change things here.</summary>
    public Action<string>? Before { get; set; }

    public int? ListingError { get; set; }

    public List<Action> Watchers { get; } = [];

    /// <summary>Plugs in a stick with one volume.</summary>
    public FakeDisk PlugIn(uint number = 2, string letter = "E:", long size = 32_000_000_000, int sectorSize = 512)
    {
        var disk = new FakeDisk(number, size, sectorSize);
        Disks.Add(disk);
        Volumes.Add(new FakeVolume(letter, disk));
        return disk;
    }

    public void Unplug(FakeDisk disk)
    {
        Disks.Remove(disk);
        Volumes.RemoveAll(volume => volume.Disks.Contains(disk));
    }

    public IReadOnlyList<string> ListDisks() => ListingError is { } error ? throw new Win32Exception(error) : [.. Disks.Select(disk => disk.Path)];

    public IReadOnlyList<string> ListVolumes() => [.. Volumes.Select(volume => volume.Name)];

    public DriveVolume DescribeVolume(string name)
    {
        var volume = Volumes.Single(volume => volume.Name == name);
        var (label, format) = volume.Remembered ?? (volume.Label, volume.Format);
        return new DriveVolume(name, volume.Letter.Length > 0 ? volume.Letter : null, label, format);
    }

    public string? VolumeOf(string path)
    {
        BeforeVolumeOf?.Invoke(path);
        return Files.TryGetValue(path, out var volume) ? volume?.Name : throw new Win32Exception(2);
    }

    public IReadOnlyList<string> PathsInUse() => [@"C:\Windows", @"C:\Tools\MacBoot.exe"];

    public string StartupVolume() => StartupDisk?.Name ?? throw new Win32Exception(2);

    public IDeviceHandle Open(string path, DeviceAccess access)
    {
        if (Volumes.Find(volume => volume.Name == path) is { } volume)
        {
            if (volume.LockedBy is not null)
            {
                throw new Win32Exception(5);
            }

            if (access switch { DeviceAccess.Query => volume.OpenError, DeviceAccess.Read => volume.MayBeRead ? null : 5, _ => volume.WriteError } is { } error)
            {
                throw new Win32Exception(error);
            }

            return new VolumeHandle(this, volume, access);
        }

        var disk = Disks.Find(disk => disk.Path == path || path == $@"\\.\PhysicalDrive{disk.Number}") ?? throw new Win32Exception(2);
        if (access != DeviceAccess.Query)
        {
            Do($"open disk {disk.Number}{(access == DeviceAccess.ReadWriteAlone ? " alone" : string.Empty)}");
            if (disk.OpenFailures is { Times: > 0 } failures)
            {
                disk.OpenFailures = (failures.Times - 1, failures.Error);
                throw new Win32Exception(failures.Error);
            }

            if (disk.SharedByOthers && access == DeviceAccess.ReadWriteAlone)
            {
                throw new Win32Exception(32);
            }

            // The test may just have swapped the drive. What's opened is whatever has the number now.
            disk = Disks.Find(other => other.Number == disk.Number) ?? throw new Win32Exception(2);
        }

        return new DiskHandle(this, disk, access);
    }

    public IDisposable Watch(Action changed)
    {
        Watchers.Add(changed);
        return new Registration(() => Watchers.Remove(changed));
    }

    public bool Eject(string path)
    {
        Do($"eject disk {Disks.Single(disk => disk.Path == path).Number}");
        return true;
    }

    private void Do(string step)
    {
        Before?.Invoke(step);
        _history.Add(step);
    }

    private static byte[] Descriptor(FakeDisk disk)
    {
        var bytes = new List<byte>(new byte[40]);
        var offsets = new uint[3];
        foreach (var (index, text) in new[] { disk.Vendor, disk.Product, disk.Serial }.Index())
        {
            if (text is not null)
            {
                offsets[index] = (uint)bytes.Count;
                bytes.AddRange(Encoding.Latin1.GetBytes(text + '\0'));
            }
        }

        var answer = bytes.ToArray();
        Put(answer, 0, 40);
        Put(answer, 4, (uint)answer.Length);
        answer[10] = disk.Removable ? (byte)1 : (byte)0;
        Put(answer, 12, offsets[0]);
        Put(answer, 16, offsets[1]);
        Put(answer, 24, offsets[2]);
        Put(answer, 28, disk.Bus);
        return answer;
    }

    private static void Put(byte[] bytes, int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    private static void Put(byte[] bytes, int offset, long value) => BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset), value);

    private sealed class Registration(Action remove) : IDisposable
    {
        public void Dispose() => remove();
    }

    private sealed class DiskHandle(FakeWindows windows, FakeDisk disk, DeviceAccess access) : IDeviceHandle
    {
        public byte[] Ask(uint code, ReadOnlySpan<byte> question, int maxAnswer)
        {
            RequireConnected();
            if (disk.Refusals.TryGetValue(code, out var error))
            {
                throw new Win32Exception(error);
            }

            var answer = Array.Empty<byte>();
            switch (code)
            {
                case QueryProperty:
                    // Property 0 is the device, query type 0 is "standard".
                    answer = question.Length >= 8 && !question[..8].ContainsAnyExcept((byte)0) ? Descriptor(disk) : throw new Win32Exception(87);
                    break;
                case DeviceNumber:
                    answer = new byte[12];
                    Put(answer, 0, 7u);
                    Put(answer, 4, disk.Number);
                    break;
                case Geometry:
                    answer = new byte[40];
                    Put(answer, 8, disk.Removable ? 11u : 12u);
                    Put(answer, 20, (uint)disk.Contents.SectorSize);
                    Put(answer, 24, disk.Contents.Length);
                    break;
                case CheckVerify:
                    answer = new byte[4];
                    Put(answer, 0, disk.MediaChanges);
                    break;
                case Writable:
                    if (disk.WriteProtected)
                    {
                        throw new Win32Exception(19);
                    }

                    break;
                case LookAgain:
                    windows.Do($"look at disk {disk.Number} again");
                    break;
                default:
                    throw new Win32Exception(1);
            }

            answer = disk.Distort?.Invoke(code, answer) ?? answer;
            return answer[..Math.Min(answer.Length, maxAnswer)];
        }

        public void Read(long offset, Span<byte> buffer)
        {
            RequireTransfer(offset, buffer.Length);
            disk.Contents.ReadExactly(offset, buffer);
        }

        public void Write(long offset, ReadOnlySpan<byte> data)
        {
            RequireTransfer(offset, data.Length);
            if (disk.WriteProtected)
            {
                throw new Win32Exception(19);
            }

            // Windows: "sectors to be written to fall within a mounted volume, but you have explicitly locked" it.
            if (windows.Volumes.Any(volume => volume.Disks.Contains(disk) && volume.LockedBy is null))
            {
                throw new Win32Exception(5);
            }

            windows.Do($"write to disk {disk.Number}");
            RequireConnected();
            disk.Contents.Write(offset, data);
        }

        public void Flush() => RequireConnected();

        public void Dispose()
        {
            if (access != DeviceAccess.Query)
            {
                windows.Do($"close disk {disk.Number}");
            }
        }

        private void RequireConnected()
        {
            // By reference: a handle never follows to another drive, even one that looks the same.
            if (!windows.Disks.Any(connected => ReferenceEquals(connected, disk)))
            {
                throw new Win32Exception(433);
            }
        }

        private void RequireTransfer(long offset, int length)
        {
            RequireConnected();
            if (access == DeviceAccess.Query)
            {
                throw new Win32Exception(5);
            }

            if (offset % disk.Contents.SectorSize != 0 || length % disk.Contents.SectorSize != 0)
            {
                throw new Win32Exception(87);
            }
        }
    }

    private sealed class VolumeHandle(FakeWindows windows, FakeVolume volume, DeviceAccess access) : IDeviceHandle
    {
        public byte[] Ask(uint code, ReadOnlySpan<byte> question, int maxAnswer)
        {
            volume.BeforeAnswer?.Invoke();
            if (volume.Refusals.TryGetValue(code, out var error))
            {
                throw new Win32Exception(error);
            }

            switch (code)
            {
                case Extents when volume.DeviceType != 7:
                    throw new Win32Exception(1);
                case Extents:
                    var extents = new byte[8 + (24 * volume.Disks.Length)];
                    Put(extents, 0, (uint)volume.Disks.Length);
                    foreach (var (index, disk) in volume.Disks.Index())
                    {
                        Put(extents, 8 + (24 * index), disk.Number);
                        Put(extents, 16 + (24 * index), VolumeStart);
                        Put(extents, 24 + (24 * index), disk.Contents.Length - VolumeStart);
                    }

                    return extents.Length <= maxAnswer ? extents : throw new Win32Exception(234);
                case DeviceNumber:
                    var number = new byte[12];
                    Put(number, 0, volume.DeviceType);
                    Put(number, 4, volume.Disks.Length > 0 ? volume.Disks[0].Number : 0);
                    return number;
                case Writable:
                    return volume.WriteProtected ? throw new Win32Exception(19) : [];
                case Lock when access == DeviceAccess.ReadWrite:
                    windows.Do($"lock {volume.Letter}");
                    if (volume.BusyFor > 0)
                    {
                        volume.BusyFor--;
                        throw new Win32Exception(5);
                    }

                    volume.LockedBy = this;
                    return [];
                case Dismount when access == DeviceAccess.ReadWrite && volume.LockedBy == this:
                    windows.Do($"dismount {volume.Letter}");
                    volume.Remembered = null;
                    return [];
                default:
                    throw new Win32Exception(1);
            }
        }

        public void Read(long offset, Span<byte> buffer)
        {
            if ((access == DeviceAccess.Query ? 5 : volume.ReadError) is { } error)
            {
                throw new Win32Exception(error);
            }

            if (volume.Remembered is not null)
            {
                // "The wrong disk is in the drive." Windows says so once, and then it knows what's there.
                volume.Remembered = null;
                throw new Win32Exception(34);
            }

            volume.Disks[0].Contents.ReadExactly(VolumeStart + offset, buffer);
            foreach (ref var value in buffer)
            {
                value ^= volume.IsEncrypted ? (byte)0x5A : (byte)0;
            }
        }

        public void Write(long offset, ReadOnlySpan<byte> data) => throw new NotSupportedException();

        public void Flush() => throw new NotSupportedException();

        public void Dispose()
        {
            if (volume.LockedBy == this)
            {
                windows.Do($"unlock {volume.Letter}");
                volume.LockedBy = null;
            }
        }
    }
}
