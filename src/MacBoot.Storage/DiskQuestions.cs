using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using MacBoot.Core;
using MacBoot.Core.Drives;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Ioctl;

namespace MacBoot.Storage;

/// <summary>
/// Asks Windows about a disk or volume and makes sense of the answers. An answer that doesn't come, or makes no sense,
/// becomes null: a fact that isn't known. Structures: https://learn.microsoft.com/windows/win32/api/winioctl/
/// </summary>
internal static class DiskQuestions
{
    private const uint DiskDevice = 7; // FILE_DEVICE_DISK. DVD drives have another type, and numbers of their own.
    private const uint NoText = 0xFFFFFFFF;

    public static DriveFacts Describe(IDeviceHandle disk, string path)
    {
        // The count comes first. If a card is swapped while the other questions are asked, the count is out of date, and
        // that shows as soon as it's asked again.
        var facts = new DriveFacts(path) { Number = NumberOf(disk), MediaChanges = MediaChangesOf(disk) };
        if (Ask("description", () => ParseDescriptor(QueryDescriptor(disk))) is { } descriptor)
        {
            facts = facts with
            {
                Vendor = descriptor.Vendor,
                Product = descriptor.Product,
                Serial = descriptor.Serial,
                IsUsb = descriptor.IsUsb,
                IsRemovable = descriptor.IsRemovable,
            };
        }

        if (Ask("size", () => ParseGeometry(disk.Ask(PInvoke.IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, maxAnswer: 1024))) is { } geometry)
        {
            facts = facts with { Size = geometry.Size, SectorSize = geometry.SectorSize };
        }

        return facts with { IsWritable = Ask("write protection", () => new Answer<bool>(IsWritable(disk)))?.Value };
    }

    public static uint? NumberOf(IDeviceHandle device) =>
        Ask("number", () => AskNumber(device) is { DeviceType: DiskDevice } number ? new Answer<uint>(number.DeviceNumber) : throw new InvalidDataException("This isn't a disk."))?.Value;

    /// <summary>
    /// A count that goes up whenever the device reports that something else may be in it now: another card, but also a loose
    /// connection. A mistake in that direction does no harm. Asking doesn't wake a sleeping drive. Sources:
    /// https://learn.microsoft.com/windows-hardware/drivers/ddi/ntddstor/ni-ntddstor-ioctl_storage_check_verify2 and
    /// ClassInterpretSenseInfo in https://github.com/microsoft/Windows-driver-samples/blob/main/storage/class/classpnp/src/class.c
    /// </summary>
    public static uint? MediaChangesOf(IDeviceHandle disk) =>
        Ask("media changes", () => new Answer<uint>(Read<uint>(disk.Ask(PInvoke.IOCTL_STORAGE_CHECK_VERIFY2, maxAnswer: sizeof(uint)))))?.Value;

    /// <summary>
    /// The disks a volume is stored on. Usually one, but Windows can spread a volume over several. None for a DVD drive, and
    /// for a volume that another program makes up, like a RAM disk. Null when it can't be found out.
    /// </summary>
    public static IReadOnlyList<uint>? DisksOf(IDeviceHandle volume)
    {
        try
        {
            return [.. AskExtents(volume).Select(extent => extent.DiskNumber).Distinct()];
        }
        catch (Exception first) when (IsNoAnswer(first))
        {
            try
            {
                // Rufus found that some external drives don't answer that question, but do answer this one.
                var number = AskNumber(volume);
                return number.DeviceType == DiskDevice ? [number.DeviceNumber] : [];
            }
            catch (Exception second) when (IsNoAnswer(second))
            {
                if (IsUnknownQuestion(first) && IsUnknownQuestion(second))
                {
                    return [];
                }

                Log.Write($"A volume didn't tell which disk it's on: {Reason(first)}, {Reason(second)}");
                return null;
            }
        }
    }

    /// <summary>Where a volume begins on its disk. Null when it doesn't say, or when it's in more than one piece.</summary>
    public static long? StartOf(IDeviceHandle volume) =>
        Ask("volume's place", () => AskExtents(volume) is [var only] ? new Answer<long>(only.StartingOffset) : throw new InvalidDataException("It's in several pieces."))?.Value;

    private static DISK_EXTENT[] AskExtents(IDeviceHandle volume)
    {
        const int MostExtents = 64;
        var start = (int)Marshal.OffsetOf<VOLUME_DISK_EXTENTS>(nameof(VOLUME_DISK_EXTENTS.Extents));
        var answer = volume.Ask(PInvoke.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS, maxAnswer: start + (MostExtents * Marshal.SizeOf<DISK_EXTENT>()));
        var count = Read<uint>(answer);
        var extents = MemoryMarshal.Cast<byte, DISK_EXTENT>(answer.AsSpan(Math.Min(start, answer.Length)));
        return count > 0 && count <= extents.Length ? extents[..(int)count].ToArray() : throw new InvalidDataException("The answer is incomplete.");
    }

    private static byte[] QueryDescriptor(IDeviceHandle disk)
    {
        var query = new STORAGE_PROPERTY_QUERY { PropertyId = STORAGE_PROPERTY_ID.StorageDeviceProperty, QueryType = STORAGE_QUERY_TYPE.PropertyStandardQuery };
        return disk.Ask(PInvoke.IOCTL_STORAGE_QUERY_PROPERTY, MemoryMarshal.AsBytes(new ReadOnlySpan<STORAGE_PROPERTY_QUERY>(in query)), maxAnswer: 4096);
    }

    private static Descriptor ParseDescriptor(byte[] answer)
    {
        var descriptor = Read<STORAGE_DEVICE_DESCRIPTOR>(answer);
        if (descriptor.Size > answer.Length)
        {
            throw new InvalidDataException("The answer is incomplete.");
        }

        return new Descriptor(Text(answer, descriptor.VendorIdOffset), Text(answer, descriptor.ProductIdOffset), Text(answer, descriptor.SerialNumberOffset),
            descriptor.BusType == STORAGE_BUS_TYPE.BusTypeUsb, descriptor.RemovableMedia);
    }

    private static Geometry ParseGeometry(byte[] answer)
    {
        var geometry = Read<DISK_GEOMETRY_EX>(answer);
        return new Geometry(geometry.DiskSize, checked((int)geometry.Geometry.BytesPerSector));
    }

    private static STORAGE_DEVICE_NUMBER AskNumber(IDeviceHandle device) =>
        Read<STORAGE_DEVICE_NUMBER>(device.Ask(PInvoke.IOCTL_STORAGE_GET_DEVICE_NUMBER, maxAnswer: Marshal.SizeOf<STORAGE_DEVICE_NUMBER>()));

    /// <summary>Asks a disk or a volume. The answers can differ, because each only knows about what protects itself.</summary>
    public static bool IsWritable(IDeviceHandle device)
    {
        try
        {
            device.Ask(PInvoke.IOCTL_DISK_IS_WRITABLE);
            return true;
        }
        catch (Win32Exception error) when (error.NativeErrorCode == WindowsError.WriteProtected)
        {
            return false;
        }
    }

    /// <summary>One of the texts behind a descriptor. Drives fill these with spaces, and cheap ones with anything at all.</summary>
    private static string Text(byte[] answer, uint offset)
    {
        if (offset is 0 or NoText)
        {
            return string.Empty;
        }

        if (offset >= answer.Length)
        {
            throw new InvalidDataException("A text lies outside the answer.");
        }

        var bytes = answer.AsSpan((int)offset);
        var end = bytes.IndexOf((byte)0);
        var text = Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
        return string.Concat(text.Select(letter => letter is > ' ' and <= '~' ? letter : ' ')).Trim();
    }

    private static T Read<T>(ReadOnlySpan<byte> answer) where T : struct =>
        MemoryMarshal.TryRead<T>(answer, out var value) ? value : throw new InvalidDataException("The answer is too short.");

    private static T? Ask<T>(string fact, Func<T> question) where T : class
    {
        try
        {
            return question();
        }
        catch (Exception error) when (IsNoAnswer(error))
        {
            Log.Write($"A disk didn't tell its {fact}: {Reason(error)}");
            return null;
        }
    }

    private static bool IsNoAnswer(Exception error) => error is Win32Exception or InvalidDataException or OverflowException;

    private static bool IsUnknownQuestion(Exception error) => error is Win32Exception { NativeErrorCode: WindowsError.InvalidFunction or WindowsError.NotSupported };

    private static string Reason(Exception error) => error is Win32Exception windows ? $"Windows error {windows.NativeErrorCode}" : error.Message;

    private sealed record Answer<T>(T Value);

    private sealed record Descriptor(string Vendor, string Product, string Serial, bool IsUsb, bool IsRemovable);

    private sealed record Geometry(long Size, int SectorSize);
}
