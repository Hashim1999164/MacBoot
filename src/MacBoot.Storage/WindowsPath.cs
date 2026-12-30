using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MacBoot.Core;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Storage.FileSystem;

namespace MacBoot.Storage;

/// <summary>Finds out where a file really is, whatever links, mounted folders and drive letters lead to it.</summary>
[SupportedOSPlatform("windows10.0")]
public static class WindowsPath
{
    private const string VolumePrefix = @"\\?\Volume{";
    private const string NetworkPrefix = @"\\?\UNC\";

    /// <summary>
    /// The full path of a file in a form that also works with administrator rights. Those come with a session of their
    /// own, where the user's letters for network drives don't exist. Source:
    /// https://learn.microsoft.com/troubleshoot/windows-client/networking/mapped-drives-not-available-from-elevated-command
    /// </summary>
    public static string ForAdministrators(string path)
    {
        try
        {
            using var file = Open(path);
            return Final(file, GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_DOS) ?? Path.GetFullPath(path);
        }
        catch (Win32Exception error)
        {
            throw new MacBootException(Problems.FileUnreadable, error);
        }
    }

    /// <summary>The permanent name of the volume that holds a file or folder, or null when it's on the network.</summary>
    internal static string? VolumeOf(string path)
    {
        using var file = Open(path);
        if (Final(file, GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_GUID) is { } onVolume && onVolume.StartsWith(VolumePrefix, StringComparison.Ordinal))
        {
            return onVolume[..(onVolume.IndexOf('}', StringComparison.Ordinal) + 1)];
        }

        // "Volume GUID paths are not created for network shares." Anything else that has none is unknown territory.
        var error = Win32DiskApi.LastError();
        return Final(file, GETFINALPATHNAMEBYHANDLE_FLAGS.VOLUME_NAME_DOS)?.StartsWith(NetworkPrefix, StringComparison.OrdinalIgnoreCase) == true ? null : throw error;
    }

    /// <summary>"Backup semantics" is what allows opening a folder. Access 0 only allows asking about the file, not reading it.</summary>
    private static SafeFileHandle Open(string path)
    {
        var file = PInvoke.CreateFile(OfAnyLength(path), 0, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE, null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS, null);
        if (!file.IsInvalid)
        {
            return file;
        }

        var error = Win32DiskApi.LastError();
        file.Dispose();
        throw error;
    }

    /// <summary>
    /// Without this prefix, Windows doesn't find a file whose path has 260 letters or more. .NET takes care of that, but only
    /// when it opens the file itself. Source: https://learn.microsoft.com/windows/win32/fileio/maximum-file-path-limitation
    /// </summary>
    private static string OfAnyLength(string path)
    {
        var full = Path.GetFullPath(path);
        return full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal) ? full
            : full.StartsWith(@"\\", StringComparison.Ordinal) ? NetworkPrefix + full[2..]
            : @"\\?\" + full;
    }

    private static string? Final(SafeHandle file, GETFINALPATHNAMEBYHANDLE_FLAGS form)
    {
        var path = new char[short.MaxValue];
        var length = PInvoke.GetFinalPathNameByHandle(file, path, form);
        return length > 0 && length < path.Length ? new string(path, 0, (int)length) : null;
    }
}
