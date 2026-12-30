using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.TestKit;

namespace MacBoot.Storage.Tests;

public class ConnectedDrivesTests
{
    private const string Installer = @"C:\InstallAssistant.pkg";
    private readonly FakeWindows _windows = new();

    private ConnectedDrives Drives => new(_windows);

    [Fact]
    public void A_USB_stick_is_described_in_full()
    {
        var stick = _windows.PlugIn();
        var facts = Drives.Scan().Single(drive => drive.DevicePath == stick.Path);
        Assert.Equal(2u, facts.Number);
        Assert.Equal("SanDisk Ultra USB 3.0", facts.Model);
        Assert.Equal("4C530002", facts.Serial);
        Assert.Equal(32_000_000_000, facts.Size);
        Assert.Equal(512, facts.SectorSize);
        Assert.True(facts is { IsUsb: true, IsRemovable: true, IsWritable: true });
        var volume = Assert.Single(facts.Volumes!);
        Assert.Equal(("E:", "PHOTOS", "FAT32"), (volume.Letter, volume.Label, volume.FileSystem));
        Assert.Equal(DriveVerdict.Usable, Judge(stick));
    }

    [Theory]
    [InlineData(true, "PHOTOS (FAT32)")]
    [InlineData(false, "EMPTY (exFAT)")]
    public void A_card_that_was_swapped_too_quickly_for_Windows_shows_its_own_name_if_it_may_be_read(bool mayBeRead, string names)
    {
        // Without administrator rights, only the account on the PC's own screen may read from it. For others, there's still
        // HeldDrive.RequireVolumes in the process that writes.
        var reader = _windows.PlugIn();
        var volume = _windows.Volumes.Single(volume => volume.Letter == "E:");
        (volume.Remembered, volume.MayBeRead) = (("EMPTY", "exFAT"), mayBeRead);
        Assert.Equal(names, Drives.Scan().Single(drive => drive.DevicePath == reader.Path).VolumeNames);
        Assert.Equal(DriveVerdict.Usable, Judge(reader));
    }

    [Fact]
    public void Finding_drives_never_opens_one_for_writing()
    {
        _windows.PlugIn();
        Drives.Scan();
        Drives.FindDisksInUse(Installer);
        Assert.Empty(_windows.History);
    }

    [Theory]
    [InlineData(0x2D1400u)]
    [InlineData(0x2D1080u)]
    [InlineData(0x700A0u)]
    [InlineData(0x70024u)]
    [InlineData(0x2D0800u)]
    public void A_drive_that_leaves_any_question_unanswered_is_not_usable(uint question)
    {
        var stick = _windows.PlugIn();
        stick.Refusals[question] = 1;
        Assert.Equal(DriveVerdict.Unknown, Judge(stick));
    }

    [Theory]
    [InlineData(0x2D1400u)]
    [InlineData(0x2D1080u)]
    [InlineData(0x700A0u)]
    [InlineData(0x2D0800u)]
    public void An_answer_that_is_cut_short_is_not_used(uint question)
    {
        // The geometry ends with 8 bytes that MacBoot doesn't need, so losing only those is fine.
        var stick = _windows.PlugIn();
        var asked = false;
        for (var length = 0; length < 200; length++)
        {
            var cut = false;
            stick.Distort = (code, answer) =>
            {
                if (code != question || answer.Length <= length)
                {
                    return answer;
                }

                cut = true;
                return answer[..length];
            };
            var verdict = Judge(stick);
            asked |= cut;
            Assert.True(verdict == DriveVerdict.Unknown || !cut || (question == 0x700A0 && length > 32), $"{length} bytes: {verdict}");
        }

        Assert.True(asked);
    }

    [Fact]
    public void Nonsense_answers_never_make_a_drive_usable_or_crash()
    {
        // Every byte of every answer is changed, one at a time. The drive may only stay usable if it still tells the truth
        // about everything that keeps other drives safe.
        var stick = _windows.PlugIn();
        foreach (var question in new[] { 0x2D1400u, 0x2D1080u, 0x700A0u })
        {
            for (var index = 0; index < 96; index++)
            {
                foreach (var flip in new byte[] { 0x01, 0x80, 0xFF })
                {
                    stick.Distort = (code, answer) =>
                    {
                        if (code == question && index < answer.Length)
                        {
                            answer[index] ^= flip;
                        }

                        return answer;
                    };
                    var facts = Drives.Scan().Single(drive => drive.DevicePath == stick.Path);
                    if (DriveSafety.Judge(facts, Drives.FindDisksInUse(null)) == DriveVerdict.Usable)
                    {
                        Assert.True(facts is { IsUsb: true, IsRemovable: true, IsWritable: true, Size: > 0, SectorSize: 512 or 4096 });
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(3u)]
    [InlineData(11u)]
    [InlineData(14u)]
    [InlineData(17u)]
    [InlineData(99u)]
    public void Only_USB_counts_as_USB(uint bus)
    {
        var disk = _windows.PlugIn();
        disk.Bus = bus;
        Assert.Equal(DriveVerdict.NotUsb, Judge(disk));
    }

    [Fact]
    public void An_external_hard_drive_is_never_usable()
    {
        var disk = _windows.PlugIn();
        disk.Removable = false;
        Assert.Equal(DriveVerdict.NotRemovable, Judge(disk));
    }

    [Fact]
    public void An_empty_card_reader_is_not_usable()
    {
        var reader = _windows.PlugIn();
        reader.Refusals[0x700A0] = 21;
        Assert.Equal(DriveVerdict.Unknown, Judge(reader));
    }

    [Fact]
    public void A_write_protected_stick_is_recognised()
    {
        var stick = _windows.PlugIn();
        stick.WriteProtected = true;
        Assert.Equal(DriveVerdict.WriteProtected, Judge(stick));
    }

    [Fact]
    public void A_drive_with_one_volume_that_may_not_be_changed_is_write_protected()
    {
        // Seen on Windows 11 with a company's rule that only drives with BitLocker may be written, and with a partition that's
        // marked as read-only. The disk says that it can be written, but Windows then refuses some of the writes.
        var stick = _windows.PlugIn();
        var volume = new FakeVolume("F:", stick);
        _windows.Volumes.Add(volume);
        Assert.Equal(DriveVerdict.Usable, Judge(stick));
        volume.WriteProtected = true;
        Assert.Equal(DriveVerdict.WriteProtected, Judge(stick));

        // One that doesn't know the question says nothing against the drive.
        (volume.WriteProtected, volume.Refusals[0x70024]) = (false, 1);
        Assert.Equal(DriveVerdict.Usable, Judge(stick));
    }

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\Tools\MacBoot.exe")]
    [InlineData(Installer)]
    public void A_stick_that_holds_Windows_MacBoot_or_the_installer_is_never_usable(string file)
    {
        // For example Windows running from a stick, or MacBoot started from the stick it's supposed to erase.
        var stick = _windows.PlugIn();
        _windows.Files[file] = _windows.Volumes.Single(volume => volume.Letter == "E:");
        Assert.Equal(DriveVerdict.InUse, Judge(stick));
    }

    [Fact]
    public void The_stick_this_PC_started_from_is_never_usable()
    {
        var stick = _windows.PlugIn();
        _windows.StartupDisk = _windows.Volumes.Single(volume => volume.Letter == "E:");
        Assert.Equal(DriveVerdict.InUse, Judge(stick));
    }

    [Fact]
    public void A_volume_spread_over_several_disks_protects_all_of_them()
    {
        var stick = _windows.PlugIn();
        _windows.Files[@"C:\Windows"] = new FakeVolume("W:", _windows.Disks[0], stick);
        _windows.Volumes.Add(_windows.Files[@"C:\Windows"]!);
        Assert.Equal(DriveVerdict.InUse, Judge(stick));
    }

    [Fact]
    public void No_drive_is_usable_while_it_is_unknown_where_Windows_is()
    {
        var stick = _windows.PlugIn();
        Assert.NotNull(Drives.FindDisksInUse(Installer));

        _windows.StartupDisk = null;
        Assert.Null(Drives.FindDisksInUse(Installer));
        Assert.Equal(DriveVerdict.Unknown, Judge(stick));

        _windows.StartupDisk = _windows.Volumes[0];
        _windows.Files.Remove(@"C:\Windows");
        Assert.Equal(DriveVerdict.Unknown, Judge(stick));

        // The installer's place matters too: it could be on this very stick.
        _windows.Files[@"C:\Windows"] = _windows.Volumes[1];
        _windows.Files.Remove(Installer);
        Assert.Throws<MacBootException>(() => Judge(stick));
    }

    [Fact]
    public void An_installer_that_cannot_be_found_is_not_blamed_on_the_drives()
    {
        // Seen on Windows 11: with a file that was gone, MacBoot said to choose another drive. That wouldn't have helped.
        _windows.Files.Remove(Installer);
        Assert.Equal("file-unreadable", Assert.Throws<MacBootException>(() => Drives.FindDisksInUse(Installer)).Problem.Code);

        // The same goes for one that's on a server or a disk that doesn't answer.
        using var end = new ManualResetEventSlim();
        _windows.Files[Installer] = _windows.Volumes[1];
        _windows.BeforeVolumeOf = path => (path == Installer ? end : null)?.Wait();
        var drives = new ConnectedDrives(_windows) { Patience = TimeSpan.FromMilliseconds(100) };
        Assert.Equal("file-unreadable", Assert.Throws<MacBootException>(() => drives.FindDisksInUse(Installer)).Problem.Code);

        // Without an answer about Windows itself, no drive is safe, whatever is wrong with the installer.
        _windows.Files.Remove(@"C:\Windows");
        Assert.Null(drives.FindDisksInUse(Installer));
        end.Set();
    }

    [Fact]
    public void A_disk_that_Windows_uses_but_cannot_place_makes_every_drive_unusable()
    {
        var stick = _windows.PlugIn();
        _windows.Volumes[1].DeviceType = 2;
        Assert.Equal(DriveVerdict.Unknown, Judge(stick));

        // Neither question means anything to a RAM disk. An installer on one could still come from a file on the stick.
        _windows.Volumes[1].DeviceType = 7;
        (_windows.Volumes[1].Refusals[0x560000], _windows.Volumes[1].Refusals[0x2D1080]) = (1, 1);
        Assert.Equal(DriveVerdict.Unknown, Judge(stick));
    }

    [Fact]
    public void A_volume_that_does_not_answer_does_not_hide_the_drives_from_the_user()
    {
        // The window may not be allowed to ask every volume. The process that writes is, and it needs all the answers.
        var stick = _windows.PlugIn();
        _windows.Volumes.Add(new FakeVolume("X:", stick) { OpenError = 5 });
        Assert.Equal(DriveVerdict.Usable, Judge(stick));
    }

    [Fact]
    public void An_installer_on_the_network_protects_no_disk()
    {
        var stick = _windows.PlugIn();
        _windows.Files[Installer] = null;
        Assert.Equal([0u], Drives.FindDisksInUse(Installer)!);
        Assert.Equal(DriveVerdict.Usable, Judge(stick));
    }

    [Fact]
    public void Volumes_are_also_found_by_the_second_way_of_asking()
    {
        var stick = _windows.PlugIn();
        _windows.Volumes.Single(volume => volume.Letter == "E:").Refusals[0x560000] = 1;
        Assert.Single(Drives.Scan().Single(drive => drive.DevicePath == stick.Path).Volumes!);
    }

    [Fact]
    public void A_DVD_drive_is_not_mistaken_for_the_disk_with_the_same_number()
    {
        var stick = _windows.PlugIn(number: 2);
        _windows.Volumes.Add(new FakeVolume("D:", new FakeDisk(2)) { DeviceType = 2 });
        Assert.Equal("E:", Assert.Single(Drives.Scan().Single(drive => drive.DevicePath == stick.Path).Volumes!).Letter);
    }

    [Fact]
    public void Missing_names_stay_empty_and_strange_letters_are_removed()
    {
        var stick = _windows.PlugIn();
        (stick.Vendor, stick.Product, stick.Serial) = (null, "USB\u0001\u00FF DISK\t", null);
        var facts = Drives.Scan().Single(drive => drive.DevicePath == stick.Path);
        Assert.Equal((string.Empty, "USB   DISK", string.Empty), (facts.Vendor, facts.Product, facts.Serial));
        Assert.Equal(DriveVerdict.Usable, Judge(stick));
    }

    [Fact]
    public void A_failed_listing_is_reported_and_not_shown_as_no_drives()
    {
        _windows.ListingError = 1450;
        Assert.Equal("drives-unknown", Assert.Throws<MacBootException>(() => Drives.Scan()).Problem.Code);
    }

    [Fact]
    public void A_drive_that_never_answers_does_not_hide_the_others()
    {
        var stick = _windows.PlugIn();
        var broken = _windows.PlugIn(3, "F:");
        using var end = new ManualResetEventSlim();
        broken.Distort = (_, answer) =>
        {
            end.Wait();
            return answer;
        };
        var drives = new ConnectedDrives(_windows) { Patience = TimeSpan.FromMilliseconds(300) };
        var found = drives.Scan();
        end.Set();
        var inUse = Drives.FindDisksInUse(Installer);
        Assert.Equal(DriveVerdict.Usable, DriveSafety.Judge(found.Single(drive => drive.DevicePath == stick.Path), inUse));
        Assert.Equal(DriveVerdict.Unknown, DriveSafety.Judge(found.Single(drive => drive.DevicePath == broken.Path), inUse));
    }

    [Fact]
    public void Only_the_very_drive_that_was_written_is_ejected()
    {
        var stick = _windows.PlugIn();
        Assert.True(Drives.Eject(stick.Identity));
        Assert.Equal(["eject disk 2"], _windows.History);
        Assert.False(Drives.Eject(stick.Identity with { Serial = "other" }));
        Assert.False(Drives.Eject(stick.Identity with { Size = 1 }));
        Assert.Equal(["eject disk 2"], _windows.History);

        // Then nobody knows which drive is which.
        _windows.ListingError = 1450;
        Assert.False(Drives.Eject(stick.Identity));
        Assert.Equal(["eject disk 2"], _windows.History);
    }

    [Fact]
    public async Task A_drive_is_not_ejected_while_macboot_itself_looks_at_it()
    {
        // Windows refuses to eject a drive that somebody has open.
        var stick = _windows.PlugIn();
        using var looking = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        _windows.Volumes[^1].BeforeAnswer = () =>
        {
            if (!looking.IsSet)
            {
                looking.Set();
                goOn.Wait(TimeSpan.FromSeconds(5));
            }
        };
        var drives = Drives;
        var scan = Task.Run(drives.Scan, TestContext.Current.CancellationToken);
        Assert.True(looking.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        var eject = Task.Run(() => drives.Eject(stick.Identity), TestContext.Current.CancellationToken);
        await Task.WhenAny(eject, Task.Delay(200, TestContext.Current.CancellationToken));
        Assert.Empty(_windows.History);
        goOn.Set();
        await scan;
        Assert.True(await eject);
        Assert.Equal(["eject disk 2"], _windows.History);
    }

    private DriveVerdict Judge(FakeDisk disk) =>
        DriveSafety.Judge(Drives.Scan().Single(drive => drive.DevicePath == disk.Path), Drives.FindDisksInUse(Installer));
}
