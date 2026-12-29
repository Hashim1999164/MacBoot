using System.ComponentModel;
using MacBoot.Core;
using Windows.Win32;

namespace MacBoot.Storage;

/// <summary>A USB drive that's open for writing, with all of its volumes locked. Only <see cref="ConfirmedDrive"/> can make one.</summary>
public sealed class UsbDrive : BlockDevice
{
    private readonly IDeviceHandle _disk;
    private readonly IReadOnlyCollection<IDeviceHandle> _volumes;
    private readonly uint _mediaChanges;
    private bool _closed;

    internal UsbDrive(IDeviceHandle disk, IReadOnlyCollection<IDeviceHandle> volumes, long length, int sectorSize, uint mediaChanges) =>
        (_disk, _volumes, Length, SectorSize, _mediaChanges) = (disk, volumes, length, sectorSize, mediaChanges);

    public override long Length { get; }

    public override int SectorSize { get; }

    public override void Flush()
    {
        try
        {
            _disk.Flush();
        }
        catch (Win32Exception error) when (error.NativeErrorCode is WindowsError.InvalidFunction or WindowsError.NotSupported)
        {
            // A drive that doesn't know this command has nothing to flush. Everything is read back at the end anyway.
            Log.Write("The drive has no flush command.");
        }
        catch (Win32Exception error)
        {
            throw WindowsError.Explain(error, Problems.WriteFailed);
        }
    }

    protected override void ReadCore(long offset, Span<byte> buffer)
    {
        try
        {
            // Windows reads whole sectors only, so an uneven beginning or end is cut out of a full sector.
            while (buffer.Length > 0)
            {
                var skip = (int)(offset % SectorSize);
                int count;
                if (skip == 0 && buffer.Length >= SectorSize)
                {
                    count = buffer.Length / SectorSize * SectorSize;
                    _disk.Read(offset, buffer[..count]);
                }
                else
                {
                    var sector = new byte[SectorSize];
                    _disk.Read(offset - skip, sector);
                    count = Math.Min(buffer.Length, SectorSize - skip);
                    sector.AsSpan(skip, count).CopyTo(buffer);
                }

                offset += count;
                buffer = buffer[count..];
            }
        }
        catch (Win32Exception error)
        {
            throw WindowsError.Explain(error, Problems.VerificationFailed);
        }
    }

    protected override void WriteCore(long offset, ReadOnlySpan<byte> data)
    {
        // The PC may have been asleep since the last write, and there may be another card in the reader now.
        if (DiskQuestions.MediaChangesOf(_disk) != _mediaChanges)
        {
            Log.Write("The drive lost its connection or its card, so nothing more is written to it.");
            throw new MacBootException(Problems.DriveGone);
        }

        try
        {
            _disk.Write(offset, data);
        }
        catch (Win32Exception error)
        {
            throw WindowsError.Explain(error, Problems.WriteFailed);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (_closed)
        {
            return;
        }

        _closed = true;
        try
        {
            // Windows still remembers the old partitions. It has to look again before the locks go, or it would use the
            // old volumes on top of the new contents.
            _disk.Ask(PInvoke.IOCTL_DISK_UPDATE_PROPERTIES);
        }
        catch (Win32Exception error)
        {
            Log.Write($"Windows didn't look at the drive's new contents: Windows error {error.NativeErrorCode}");
        }

        foreach (var volume in _volumes)
        {
            volume.Dispose();
        }

        _disk.Dispose();
        base.Dispose(disposing);
    }
}
