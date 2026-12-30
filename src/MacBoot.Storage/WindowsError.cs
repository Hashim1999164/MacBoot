using System.ComponentModel;
using MacBoot.Core;

namespace MacBoot.Storage;

/// <summary>The Windows error codes MacBoot tells apart. Source: https://learn.microsoft.com/windows/win32/debug/system-error-codes</summary>
internal static class WindowsError
{
    public const int InvalidFunction = 1;
    public const int FileNotFound = 2;
    public const int PathNotFound = 3;
    public const int AccessDenied = 5;
    public const int NoMoreFiles = 18;
    public const int WriteProtected = 19;
    public const int NotReady = 21;
    public const int WriteFault = 29;
    public const int ReadFault = 30;
    public const int SharingViolation = 32;
    public const int NotSupported = 50;
    public const int DeviceNotExist = 55;
    public const int NoSuchDevice = 433;
    public const int FileInvalid = 1006;
    public const int NoMedia = 1112;
    public const int DeviceNotConnected = 1167;
    public const int Timeout = 1460;
    public const int DeviceRemoved = 1617;
    public const int LockedByBitLocker = unchecked((int)0x80310000);

    /// <summary>
    /// What to tell the user when working with the drive fails. This is also used while writing, so none of the problems
    /// chosen here may say that nothing was erased.
    /// </summary>
    public static MacBootException Explain(Win32Exception error, Problem otherwise) => new(error.NativeErrorCode switch
    {
        _ when IsGone(error) => Problems.DriveGone,
        NotReady or FileInvalid or NoMedia => Problems.DriveGone,
        WriteProtected => Problems.DriveWriteProtected,
        AccessDenied => Problems.DriveBlocked,
        LockedByBitLocker => Problems.DriveEncrypted,
        _ => otherwise,
    }, error);

    /// <summary>Whether the device itself isn't there any more. One that only has nothing in it still is.</summary>
    public static bool IsGone(Win32Exception error) =>
        error.NativeErrorCode is FileNotFound or PathNotFound or DeviceNotExist or NoSuchDevice or DeviceNotConnected or DeviceRemoved;
}
