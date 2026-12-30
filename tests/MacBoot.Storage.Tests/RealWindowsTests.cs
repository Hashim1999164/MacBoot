using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.TestKit;

namespace MacBoot.Storage.Tests;

/// <summary>
/// Checks the calls to the real Windows, and skips itself everywhere else. Disks are only asked about, never opened for
/// writing: reading and writing is tested on an ordinary file, which Windows opens the same way.
/// </summary>
[SupportedOSPlatform("windows10.0")]
public class RealWindowsTests
{
    public RealWindowsTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");

    [Fact]
    public void Windows_describes_its_own_disks_and_none_of_them_is_the_system_disk_and_usable()
    {
        Assert.SkipWhen(Wine.IsRunning, "Wine has no list of disks (Device Manager error 46, \"no such registry key\") and doesn't say which one the PC started from.");
        var drives = new ConnectedDrives();
        var inUse = drives.FindDisksInUse(Environment.ProcessPath);
        foreach (var drive in drives.Scan())
        {
            var verdict = DriveSafety.Judge(drive, inUse);
            TestContext.Current.TestOutputHelper?.WriteLine($"disk {drive.Number}: \"{drive.Model}\", {drive.Size} bytes, {drive.SectorSize}-byte sectors, "
                + $"USB {drive.IsUsb}, removable {drive.IsRemovable}, writable {drive.IsWritable}, media changes {drive.MediaChanges}, {drive.Volumes?.Count} volumes: {verdict}");
            Assert.True(verdict != DriveVerdict.Usable || inUse is not null);
            if (drive.Number is { } number && inUse?.Contains(number) == true)
            {
                // Windows runs from this one, so it answers every question. A null here means that a question is asked wrong.
                Assert.NotEqual(DriveVerdict.Usable, verdict);
                Assert.True(drive is { Size: > 0, SectorSize: > 0, MediaChanges: not null, IsUsb: not null, IsRemovable: not null, IsWritable: true });
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"in use: {(inUse is null ? "unknown" : string.Join(", ", inUse))}");
    }

    [Fact]
    public void The_volume_of_a_file_is_one_of_the_listed_volumes()
    {
        var windows = new Win32DiskApi();
        var volumes = windows.ListVolumes();
        Assert.NotEmpty(volumes);
        Assert.All(volumes, volume => Assert.Matches(@"^\\\\\?\\Volume\{[0-9a-fA-F-]{36}\}$", volume));
        var own = windows.VolumeOf(Environment.ProcessPath!);
        Assert.Contains(own, volumes, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(windows.VolumeOf(Path.GetTempPath()), volumes, StringComparer.OrdinalIgnoreCase);
        Assert.NotNull(windows.DescribeVolume(own!).Letter);
    }

    [Fact]
    public void The_path_for_administrators_leads_to_the_same_file()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "contents");
            var full = WindowsPath.ForAdministrators(path);
            Assert.StartsWith(@"\\?\", full, StringComparison.Ordinal);
            Assert.Equal("contents", File.ReadAllText(full));
            using var source = new FileSource(full);
            Assert.Equal("contents"u8, source.ReadBytes(0, 8));
        }
        finally
        {
            File.Delete(path);
        }

        Assert.Equal("file-unreadable", Assert.Throws<MacBootException>(() => WindowsPath.ForAdministrators(path)).Problem.Code);
    }

    [Fact]
    public void A_file_is_found_however_long_its_path_is()
    {
        var top = Directory.CreateTempSubdirectory("MacBoot-test-");
        try
        {
            var folder = top.FullName;
            while (folder.Length < 400)
            {
                folder = Path.Combine(folder, "Téléchargements 下载 Ж");
            }

            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "InstallAssistant.pkg");
            File.WriteAllText(path, "contents");
            Assert.Equal(new Win32DiskApi().VolumeOf(top.FullName), new Win32DiskApi().VolumeOf(path));
            Assert.Equal("contents", File.ReadAllText(WindowsPath.ForAdministrators(path)));
        }
        finally
        {
            top.Delete(recursive: true);
        }
    }

    [Fact]
    public void Only_administrators_may_connect_to_the_window()
    {
        using var pipe = AdministratorPipe.Create($"MacBoot-test-{Guid.NewGuid():N}");
        var rule = Assert.Single(pipe.GetAccessControl().GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>());
        Assert.Equal(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), rule.IdentityReference);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
    }

    [Fact]
    public void Errors_keep_their_Windows_code()
    {
        var windows = new Win32DiskApi();
        Assert.Equal(2, Assert.Throws<Win32Exception>(() => windows.Open(@"C:\there is no such file", DeviceAccess.Query)).NativeErrorCode);
        Assert.Equal(2, Assert.Throws<Win32Exception>(() => windows.VolumeOf(@"C:\there is no such file")).NativeErrorCode);
    }

    [Fact]
    public void Whole_sectors_are_written_and_read_at_their_place()
    {
        const long FarOffset = (5L << 30) + 4096;
        var path = Path.GetTempFileName();
        try
        {
            // The far offset needs more than 32 bits, which is where a mistake in the call would show.
            using (var file = File.OpenWrite(path))
            {
                file.SetLength(FarOffset + (3 << 20));
            }

            var data = TestData.Bytes((2 << 20) + 4096);
            using (var handle = new Win32DiskApi().Open(path, DeviceAccess.ReadWrite))
            {
                handle.Write(8192, data);
                handle.Write(FarOffset, data);
                handle.Flush();
                var back = new byte[data.Length];
                handle.Read(FarOffset, back);
                Assert.Equal(data, back);
                handle.Read(8192, back);
                Assert.Equal(data, back);
                Assert.Throws<Win32Exception>(() => handle.Ask(0x2D1400));
            }

            using var check = File.OpenRead(path);
            var plain = new byte[data.Length];
            check.Position = 8192;
            check.ReadExactly(plain);
            Assert.Equal(data, plain);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Watching_for_drives_starts_and_stops()
    {
        for (var round = 0; round < 3; round++)
        {
            new Win32DiskApi().Watch(() => { }).Dispose();
        }
    }
}
