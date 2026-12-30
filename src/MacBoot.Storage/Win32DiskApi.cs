using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MacBoot.Core.Drives;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Diagnostics.Debug;

namespace MacBoot.Storage;

/// <summary>The real Windows. This class only passes calls on and decides nothing, because it can't be tested without Windows.</summary>
[SupportedOSPlatform("windows10.0")]
internal sealed unsafe class Win32DiskApi : IDiskApi
{
    private const int MaxPath = 260;

    public Win32DiskApi()
    {
        // Without the first, Windows shows a message of its own for every empty card reader it's asked about. Without the
        // second, it can report to Microsoft when MacBoot crashes, and .NET adds notes of its own to such a report. Both are
        // from https://learn.microsoft.com/windows/win32/api/errhandlingapi/nf-errhandlingapi-seterrormode
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
    }

    public IReadOnlyList<string> ListDisks()
    {
        for (var attempt = 1; ; attempt++)
        {
            Check(PInvoke.CM_Get_Device_Interface_List_Size(out var length, PInvoke.GUID_DEVINTERFACE_DISK, default,
                CM_GET_DEVICE_INTERFACE_LIST_FLAGS.CM_GET_DEVICE_INTERFACE_LIST_PRESENT));
            var list = new char[length];
            CONFIGRET result;
            fixed (char* start = list)
            {
                result = PInvoke.CM_Get_Device_Interface_List(PInvoke.GUID_DEVINTERFACE_DISK, default, start, length,
                    CM_GET_DEVICE_INTERFACE_LIST_FLAGS.CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
            }

            // The list can grow between the two calls. Microsoft's own example tries again in that case.
            if (result != CONFIGRET.CR_BUFFER_SMALL || attempt == 10)
            {
                Check(result);
                return SplitList(list);
            }
        }
    }

    public IReadOnlyList<string> ListVolumes()
    {
        var name = stackalloc char[MaxPath];
        var search = PInvoke.FindFirstVolume(name, MaxPath);
        if ((nint)search.Value == -1)
        {
            throw LastError();
        }

        try
        {
            var volumes = new List<string>();
            do
            {
                volumes.Add(new string(name).TrimEnd('\\'));
            }
            while (PInvoke.FindNextVolume(search, name, MaxPath));
            return Marshal.GetLastPInvokeError() == WindowsError.NoMoreFiles ? volumes : throw LastError();
        }
        finally
        {
            PInvoke.FindVolumeClose(search);
        }
    }

    public DriveVolume DescribeVolume(string volume)
    {
        // Both calls want the trailing backslash. A volume without a readable format has neither name nor format.
        var root = volume + '\\';
        Span<char> label = stackalloc char[MaxPath + 1];
        Span<char> format = stackalloc char[MaxPath + 1];
        return PInvoke.GetVolumeInformation(root, label, format) || AskOpened(volume, label, format)
            ? new DriveVolume(volume, LetterOf(root), Text(label), Text(format))
            : new DriveVolume(volume, LetterOf(root), null, null);
    }

    public string? VolumeOf(string path) => WindowsPath.VolumeOf(path);

    public IReadOnlyList<string> PathsInUse() =>
    [
        Environment.GetFolderPath(Environment.SpecialFolder.Windows, Environment.SpecialFolderOption.DoNotVerify),
        Environment.ProcessPath ?? throw new Win32Exception(WindowsError.FileNotFound),
    ];

    public string StartupVolume()
    {
        // The Windows kernel stores this at every start, for example "\Device\HarddiskVolume1". ReactOS documents the
        // function, IoSetSystemPartition, in ntoskrnl/io/iomgr/volume.c.
        var device = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\Setup", "SystemPartition", null) as string;
        return device?.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) == true ? @"\\?\GLOBALROOT" + device : throw new Win32Exception(WindowsError.FileNotFound);
    }

    public IDeviceHandle Open(string path, DeviceAccess access)
    {
        var rights = access switch
        {
            DeviceAccess.Query => default,
            DeviceAccess.Read => GENERIC_ACCESS_RIGHTS.GENERIC_READ,
            _ => GENERIC_ACCESS_RIGHTS.GENERIC_READ | GENERIC_ACCESS_RIGHTS.GENERIC_WRITE,
        };
        var sharing = access == DeviceAccess.ReadWriteAlone ? FILE_SHARE_MODE.FILE_SHARE_READ : FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE;

        // Unbuffered, so that reading back really asks the drive and not Windows's memory.
        var flags = access == DeviceAccess.Query ? default : FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_NO_BUFFERING;
        var handle = PInvoke.CreateFile(path, (uint)rights, sharing, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, flags, null);
        if (handle.IsInvalid)
        {
            var error = LastError();
            handle.Dispose();
            throw error;
        }

        return new Win32DeviceHandle(handle);
    }

    public IDisposable Watch(Action changed) => new Watcher(changed);

    public bool Eject(string disk)
    {
        Span<byte> id = stackalloc byte[1024];
        var size = (uint)id.Length;
        Check(PInvoke.CM_Get_Device_Interface_Property(disk, PInvoke.DEVPKEY_Device_InstanceId, out _, id, ref size, 0));
        fixed (byte* start = id)
        {
            Check(PInvoke.CM_Locate_DevNode(out var node, (char*)start, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL));

            // The disk is a child of the USB device, and it's the USB device that gets unplugged.
            Check(PInvoke.CM_Get_Parent(out var parent, node, 0));

            // Asking for the name of what's in the way keeps Windows from showing a message of its own.
            Span<char> obstacle = stackalloc char[MaxPath];
            return PInvoke.CM_Request_Device_Eject(parent, out _, obstacle, 0) switch
            {
                CONFIGRET.CR_SUCCESS => true,
                CONFIGRET.CR_REMOVE_VETOED => false,
                var other => throw Error(other),
            };
        }
    }

    internal static Win32Exception LastError() => new(Marshal.GetLastPInvokeError());

    /// <summary>
    /// NTFS can close the top folder of a drive to this account, and then Windows doesn't give the name either. The open
    /// volume still does, as tried on Windows 11. Microsoft's page about this function only speaks of files, but the one about
    /// NtQueryVolumeInformationFile, which answers the same question in the kernel, names volumes, too. Source:
    /// https://learn.microsoft.com/windows-hardware/drivers/ddi/ntifs/nf-ntifs-ntqueryvolumeinformationfile
    /// </summary>
    private static bool AskOpened(string volume, Span<char> label, Span<char> format)
    {
        if (Marshal.GetLastPInvokeError() != WindowsError.AccessDenied)
        {
            return false;
        }

        using var opened = PInvoke.CreateFile(volume, (uint)GENERIC_ACCESS_RIGHTS.GENERIC_READ, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE,
            null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, default, null);
        return !opened.IsInvalid && PInvoke.GetVolumeInformationByHandle(opened, label, format);
    }

    private static string? LetterOf(string root)
    {
        var paths = new char[MaxPath];
        fixed (char* start = paths)
        {
            // This also lists folders the volume is mounted in. A letter looks like "E:\".
            return PInvoke.GetVolumePathNamesForVolumeName(root, start, MaxPath, out _)
                ? SplitList(paths).FirstOrDefault(path => path.Length == 3 && path[1] == ':')?[..2]
                : null;
        }
    }

    private static string[] SplitList(char[] list) => new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries);

    private static string Text(ReadOnlySpan<char> buffer) => buffer.IndexOf('\0') is >= 0 and var end ? buffer[..end].ToString() : buffer.ToString();

    private static void Check(CONFIGRET result)
    {
        if (result != CONFIGRET.CR_SUCCESS)
        {
            throw Error(result);
        }
    }

    private static Win32Exception Error(CONFIGRET result) => new((int)PInvoke.CM_MapCrToWin32Err(result, WindowsError.InvalidFunction), $"Device manager error {(uint)result}");

    /// <summary>Listens to Plug and Play. Source: https://learn.microsoft.com/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_register_notification</summary>
    private sealed class Watcher : IDisposable
    {
        private readonly GCHandle _self;
        private readonly List<HCMNOTIFICATION> _registrations = [];
        private readonly Action _changed;

        public Watcher(Action changed)
        {
            _changed = changed;
            _self = GCHandle.Alloc(this);
            try
            {
                Register(PInvoke.GUID_DEVINTERFACE_DISK);
                Register(PInvoke.GUID_DEVINTERFACE_VOLUME);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            // Unregistering waits for a callback that's still running, so nothing can use the handle after this.
            foreach (var registration in _registrations)
            {
                PInvoke.CM_Unregister_Notification(registration);
            }

            _registrations.Clear();
            if (_self.IsAllocated)
            {
                _self.Free();
            }
        }

        private void Register(Guid kind)
        {
            var filter = new CM_NOTIFY_FILTER { cbSize = (uint)sizeof(CM_NOTIFY_FILTER), FilterType = CM_NOTIFY_FILTER_TYPE.CM_NOTIFY_FILTER_TYPE_DEVICEINTERFACE };
            filter.u.DeviceInterface.ClassGuid = kind;
            HCMNOTIFICATION registration;
            Check(PInvoke.CM_Register_Notification(&filter, (void*)GCHandle.ToIntPtr(_self), &OnChange, &registration));
            _registrations.Add(registration);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static uint OnChange(HCMNOTIFICATION registration, void* context, CM_NOTIFY_ACTION action, CM_NOTIFY_EVENT_DATA* data, uint size)
        {
            (GCHandle.FromIntPtr((nint)context).Target as Watcher)?._changed();
            return 0;
        }
    }
}
