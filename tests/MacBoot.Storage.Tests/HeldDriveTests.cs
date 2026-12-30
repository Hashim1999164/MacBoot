using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.TestKit;

namespace MacBoot.Storage.Tests;

public class HeldDriveTests
{
    private const string Installer = @"C:\InstallAssistant.pkg";
    private readonly FakeWindows _windows = new();

    [Fact]
    public void The_drive_is_locked_before_the_first_write_and_let_go_after_the_last()
    {
        var stick = _windows.PlugIn();
        _windows.Volumes.Add(new FakeVolume("F:", stick));
        using (var hold = Hold(stick.Identity))
        using (var drive = hold.OpenForErasing(default))
        {
            drive.Write(0, new byte[512]);
            drive.Flush();
        }

        Assert.Equal(
            ["open disk 2 alone", "lock E:", "dismount E:", "lock F:", "dismount F:", "write to disk 2", "look at disk 2 again", "unlock E:", "unlock F:", "close disk 2"],
            _windows.History);
    }

    [Fact]
    public void A_drive_that_differs_in_anything_from_the_confirmed_one_is_never_opened()
    {
        var stick = _windows.PlugIn();
        DriveIdentity[] others =
        [
            stick.Identity with { Serial = "4C530003" }, stick.Identity with { Serial = string.Empty }, stick.Identity with { Model = "SanDisk Ultra Fit" },
            stick.Identity with { Size = 32_000_000_512 },
        ];
        Assert.All(others, other => Assert.Equal("drive-changed", Refusal(() => Hold(other))));
        Assert.Equal("drive-gone", Refusal(() => Hold(stick.Identity with { DevicePath = @"\\?\usbstor#other" })));
        Assert.Empty(_windows.History);
    }

    [Fact]
    public void Drives_that_may_not_be_erased_are_refused_even_if_someone_confirmed_them()
    {
        // The window never offers these. This is what stops anything that gets around the window.
        var system = _windows.Disks[0];
        Assert.Equal("drive-not-allowed", Refusal(() => Hold(system.Identity)));

        var hardDrive = _windows.PlugIn(3, "F:");
        hardDrive.Removable = false;
        Assert.Equal("drive-not-allowed", Refusal(() => Hold(hardDrive.Identity)));

        var stick = _windows.PlugIn();
        _windows.Files[Installer] = _windows.Volumes.Single(volume => volume.Letter == "E:");
        Assert.Equal("drive-not-allowed", Refusal(() => Hold(stick.Identity)));

        _windows.Files.Remove(Installer);
        Assert.Equal("file-unreadable", Refusal(() => Hold(stick.Identity)));
        Assert.Empty(_windows.History);
    }

    [Fact]
    public void A_drive_that_became_important_while_the_installer_was_checked_is_refused()
    {
        var stick = _windows.PlugIn();
        using var hold = Hold(stick.Identity);
        _windows.StartupDisk = _windows.Volumes.Single(volume => volume.Letter == "E:");
        Assert.Equal("drive-not-allowed", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(_windows.History);
    }

    public static TheoryData<string, bool> Moments => new()
    {
        { "open disk 2 alone", true }, { "open disk 2 alone", false }, { "lock E:", true }, { "lock E:", false }, { "dismount E:", true }, { "write to disk 2", true },
    };

    [Theory]
    [MemberData(nameof(Moments))]
    public void A_drive_swapped_for_another_is_never_written_to(string moment, bool identicalTwin)
    {
        // The twin has the same name, serial number, size, device path and disk number. Only Windows knows it's another
        // drive, because the handle that was opened first has stopped working.
        var stick = _windows.PlugIn();
        var other = new FakeDisk(2);
        if (!identicalTwin)
        {
            other.Serial = "different";
        }

        _windows.Before = step =>
        {
            if (step == moment)
            {
                _windows.Before = null;
                _windows.Unplug(stick);
                _windows.Disks.Add(other);
                _windows.Volumes.Add(new FakeVolume("E:", other));
            }
        };

        using var hold = Hold(stick.Identity);
        var refusal = Refusal(() =>
        {
            using var drive = hold.OpenForErasing(default);
            drive.Write(0, new byte[512]);
        });
        Assert.Contains(refusal, new[] { "drive-changed", "drive-gone" });
        Assert.Empty(stick.Contents.Writes);
        Assert.Empty(other.Contents.Writes);
        Assert.All(_windows.Volumes, volume => Assert.Null(volume.LockedBy));
        if (moment == "open disk 2 alone")
        {
            // Locking makes other programs lose their files on a drive, so the other one is left alone completely.
            Assert.DoesNotContain("lock E:", _windows.History);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_drive_swapped_while_the_installer_is_checked_is_noticed(bool identicalTwin)
    {
        var stick = _windows.PlugIn();
        using var hold = Hold(stick.Identity);
        _windows.Unplug(stick);
        var other = _windows.PlugIn();
        if (!identicalTwin)
        {
            other.Serial = "different";
        }

        // The other drive isn't even opened.
        Assert.Equal("drive-changed", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(_windows.History);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("open disk 2 alone")]
    [InlineData("lock E:")]
    [InlineData("dismount E:")]
    public void A_card_swapped_in_a_card_reader_is_never_written_to(string? moment)
    {
        // Path, name and serial number belong to the reader. It stays connected, and the other card is just as large.
        var reader = _windows.PlugIn();
        using var hold = Hold(reader.Identity);
        if (moment is null)
        {
            reader.SwapCard();
        }

        _windows.Before = step =>
        {
            if (step == moment)
            {
                reader.SwapCard();
            }
        };
        Assert.Equal("drive-changed", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(reader.Contents.Writes);
        Assert.All(_windows.Volumes, volume => Assert.Null(volume.LockedBy));
    }

    [Fact]
    public void A_card_swapped_while_MacBoot_looks_at_it_is_noticed()
    {
        // The size may be that of the first card or of the second one. Either way, the count has to be older than the size.
        var reader = _windows.PlugIn();
        reader.Distort = (code, answer) =>
        {
            if (code == 0x700A0)
            {
                reader.Distort = null;
                reader.SwapCard();
            }

            return answer;
        };
        using var hold = Hold(reader.Identity);
        Assert.Equal("drive-changed", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(reader.Contents.Writes);
    }

    [Fact]
    public void A_card_shows_its_own_name_once_the_drive_was_opened_and_closed()
    {
        // The swap came before MacBoot took hold of the reader, and it was too quick for Windows. The count can't tell then.
        var reader = _windows.PlugIn();
        var volume = _windows.Volumes.Single(volume => volume.Letter == "E:");
        (volume.Remembered, volume.MayBeRead) = (("EMPTY", "exFAT"), false);
        using var hold = Hold(reader.Identity);
        Assert.Equal("EMPTY (exFAT)", hold.Facts.VolumeNames);
        hold.RequireVolumes("EMPTY (exFAT)");
        hold.OpenForErasing(default).Dispose();
        Assert.Equal("drive-changed", Refusal(() => hold.RequireVolumes("EMPTY (exFAT)")));
        hold.RequireVolumes("PHOTOS (FAT32)");
        Assert.Empty(reader.Contents.Writes);
    }

    [Fact]
    public void A_card_swapped_while_the_first_one_is_written_stays_as_it_is()
    {
        var reader = _windows.PlugIn();
        using var hold = Hold(reader.Identity);
        using var drive = hold.OpenForErasing(default);
        drive.Write(0, new byte[512]);
        reader.SwapCard();
        Assert.Equal("drive-gone", Refusal(() => drive.Write(512, new byte[512])));
        Assert.Empty(reader.Contents.Writes);
    }

    [Fact]
    public void A_file_that_stays_open_on_the_drive_stops_everything()
    {
        var stick = _windows.PlugIn();
        _windows.Volumes.Add(new FakeVolume("F:", stick) { BusyFor = int.MaxValue });
        using var hold = Hold(stick.Identity);
        Assert.Equal("drive-busy", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(stick.Contents.Writes);
        Assert.DoesNotContain("dismount F:", _windows.History);
        Assert.Contains("unlock E:", _windows.History);
        Assert.Equal("close disk 2", _windows.History[^1]);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(32)]
    public void A_drive_that_nobody_may_write_to_is_not_called_busy(int error)
    {
        // Open files don't keep anybody from opening a volume, only from locking it. So searching for them wouldn't help.
        var stick = _windows.PlugIn();
        _windows.Volumes.Single(volume => volume.Letter == "E:").WriteError = error;
        using var hold = Hold(stick.Identity);
        Assert.Equal("drive-blocked", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(stick.Contents.Writes);
        Assert.Equal("close disk 2", _windows.History[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_drive_protected_by_BitLocker_is_refused_while_everything_is_still_on_it(bool isUnlocked)
    {
        // Seen on Windows 11. Without the password, it refuses the first write already. With it, the first GB was gone when
        // Windows refused to overwrite what BitLocker needs for itself.
        var stick = _windows.PlugIn();
        var volume = _windows.Volumes.Single(volume => volume.Letter == "E:");
        (volume.IsEncrypted, volume.ReadError) = (true, isUnlocked ? null : unchecked((int)0x80310000));
        using var hold = Hold(stick.Identity);
        Assert.Equal("drive-encrypted", Refusal(() => hold.OpenForErasing(default)));
        Assert.Empty(stick.Contents.Writes);
        Assert.Equal(["open disk 2 alone", "lock E:", "unlock E:", "close disk 2"], _windows.History);
    }

    [Fact]
    public void A_place_that_cannot_be_read_any_more_does_not_make_a_drive_encrypted()
    {
        // Flash memory often works again once it's written. If it doesn't, writing or reading back fails.
        var stick = _windows.PlugIn();
        _windows.Volumes.Single(volume => volume.Letter == "E:").ReadError = 23;
        using var hold = Hold(stick.Identity);
        using var drive = hold.OpenForErasing(default);
        drive.Write(0, new byte[512]);
        Assert.Single(stick.Contents.Writes);
    }

    [Fact]
    public void A_program_that_lets_go_after_a_moment_is_waited_for()
    {
        var stick = _windows.PlugIn();
        _windows.Volumes.Single(volume => volume.Letter == "E:").BusyFor = 3;
        stick.OpenFailures = (3, 5);
        using var hold = Hold(stick.Identity, patience: 5000);
        using var drive = hold.OpenForErasing(default);
        drive.Write(0, new byte[512]);
        Assert.Single(stick.Contents.Writes);
    }

    [Fact]
    public void Waiting_can_be_cancelled()
    {
        var stick = _windows.PlugIn();
        _windows.Volumes.Single(volume => volume.Letter == "E:").BusyFor = int.MaxValue;
        using var hold = Hold(stick.Identity, patience: 60_000);
        using var cancel = new CancellationTokenSource(100);
        Assert.ThrowsAny<OperationCanceledException>(() => hold.OpenForErasing(cancel.Token));
        Assert.Equal("close disk 2", _windows.History[^1]);
        Assert.Empty(stick.Contents.Writes);
    }

    [Fact]
    public void A_volume_that_turns_up_late_is_locked_too()
    {
        var stick = _windows.PlugIn();
        _windows.Before = step =>
        {
            if (step == "dismount E:")
            {
                _windows.Volumes.Add(new FakeVolume("G:", stick));
            }
        };
        using var hold = Hold(stick.Identity);
        using var drive = hold.OpenForErasing(default);
        Assert.Contains("lock G:", _windows.History);
        drive.Write(0, new byte[512]);
    }

    [Theory]
    [InlineData(5, null, null)]
    [InlineData(21, null, null)]
    [InlineData(1112, null, null)]
    [InlineData(null, 1117, 1117)]
    [InlineData(null, 1, 5)]
    [InlineData(null, 5, 1)]
    public void A_volume_that_does_not_say_where_it_is_stops_everything(int? open, int? extents, int? number)
    {
        // It could be on this very drive, with a file open that somebody still needs.
        var stick = _windows.PlugIn();
        var volume = new FakeVolume("X:", stick) { OpenError = open };
        if (extents is not null && number is not null)
        {
            (volume.Refusals[0x560000], volume.Refusals[0x2D1080]) = (extents.Value, number.Value);
        }

        _windows.Volumes.Add(volume);
        using var hold = Hold(stick.Identity);
        Assert.Equal("drives-unknown", Refusal(() => hold.OpenForErasing(default)));
        Assert.Equal(["open disk 2 alone", "close disk 2"], _windows.History);
    }

    [Fact]
    public void A_volume_that_never_answers_stops_everything()
    {
        var stick = _windows.PlugIn();
        using var end = new ManualResetEventSlim();
        _windows.Volumes.Add(new FakeVolume("X:", stick) { BeforeAnswer = end.Wait });
        using var hold = new ConnectedDrives(_windows) { Patience = TimeSpan.FromMilliseconds(200) }.Hold(stick.Identity, Installer);
        var refusal = Refusal(() => hold.OpenForErasing(default));
        end.Set();
        Assert.Equal("drives-unknown", refusal);
        Assert.Equal(["open disk 2 alone", "close disk 2"], _windows.History);
    }

    [Fact]
    public void Volumes_that_cannot_be_on_the_drive_do_not_matter()
    {
        // A DVD drive, whose numbers have nothing to do with those of disks. A RAM disk, to which neither question means
        // anything. And a volume that was there a moment ago.
        var stick = _windows.PlugIn();
        _windows.Volumes.Add(new FakeVolume("D:", new FakeDisk(2)) { DeviceType = 2 });
        _windows.Volumes.Add(new FakeVolume("R:") { Refusals = { [0x560000] = 1, [0x2D1080] = 1 } });
        _windows.Volumes.Add(new FakeVolume("G:") { OpenError = 2 });
        using var hold = Hold(stick.Identity);
        using var drive = hold.OpenForErasing(default);
        drive.Write(0, new byte[512]);
        Assert.Equal(["lock E:"], _windows.History.Where(step => step.StartsWith("lock", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_service_that_shares_the_drive_does_not_stop_the_writing()
    {
        var stick = _windows.PlugIn();
        stick.SharedByOthers = true;
        using var hold = Hold(stick.Identity);
        using var drive = hold.OpenForErasing(default);
        drive.Write(0, new byte[512]);
        Assert.Equal(["open disk 2 alone", "open disk 2"], _windows.History.Take(2));
    }

    [Theory]
    [InlineData(5, "drive-blocked")]
    [InlineData(32, "drive-blocked")]
    [InlineData(19, "drive-write-protected")]
    [InlineData(1167, "drive-gone")]
    [InlineData(1117, "drive-blocked")]
    public void A_drive_that_cannot_be_opened_is_explained(int error, string code)
    {
        var stick = _windows.PlugIn();
        stick.OpenFailures = (int.MaxValue, error);
        using var hold = Hold(stick.Identity);
        Assert.Equal(code, Refusal(() => hold.OpenForErasing(default)));
    }

    [Fact]
    public void Unplugging_while_writing_is_explained_and_closes_everything()
    {
        var stick = _windows.PlugIn();
        using (var hold = Hold(stick.Identity))
        using (var drive = hold.OpenForErasing(default))
        {
            drive.Write(0, new byte[512]);
            _windows.Disks.Remove(stick);
            Assert.Equal("drive-gone", Refusal(() => drive.Write(512, new byte[512])));
            Assert.Equal("drive-gone", Refusal(() => drive.ReadBytes(0, 10)));
            Assert.Equal("drive-gone", Refusal(drive.Flush));
        }

        Assert.Equal(["unlock E:", "close disk 2"], _windows.History.TakeLast(2));
    }

    [Theory]
    [InlineData(512)]
    [InlineData(4096)]
    public void Any_part_can_be_read_although_Windows_reads_whole_sectors(int sectorSize)
    {
        var stick = _windows.PlugIn(size: 2 << 20, sectorSize: sectorSize);
        using var hold = Hold(stick.Identity);
        using var drive = hold.OpenForErasing(default);
        var data = TestData.Bytes(1 << 20);
        drive.Write(0, data);
        var random = new Random(1);
        for (var round = 0; round < 500; round++)
        {
            var offset = random.Next(data.Length + 1);
            var length = random.Next(Math.Min(20_000, data.Length - offset) + 1);
            Assert.Equal(data[offset..(offset + length)], drive.ReadBytes(offset, length));
        }
    }

    [Fact]
    public void A_drive_that_changed_its_mind_about_being_removable_is_refused_at_the_last_moment()
    {
        // The answers that count are the ones given through the handle that will be written to.
        var stick = _windows.PlugIn();
        _windows.Before = step => stick.Removable = step != "open disk 2 alone";
        using var hold = Hold(stick.Identity);
        Assert.Equal("drive-not-allowed", Refusal(() => hold.OpenForErasing(default)));
        Assert.Equal(["open disk 2 alone", "close disk 2"], _windows.History);
    }

    [Fact]
    public void A_disk_that_answers_with_another_number_than_it_was_opened_by_is_refused()
    {
        var stick = _windows.PlugIn();
        using var hold = Hold(stick.Identity);
        _windows.Before = step => stick.Distort = (code, answer) =>
        {
            if (step == "open disk 2 alone" && code == 0x2D1080)
            {
                answer[4] = 3;
                stick.Distort = null;
            }

            return answer;
        };
        Assert.Equal("drive-changed", Refusal(() => hold.OpenForErasing(default)));
        Assert.Equal(["open disk 2 alone", "close disk 2"], _windows.History);
    }

    private static string Refusal(Action action) => Assert.Throws<MacBootException>(action).Problem.Code;

    private HeldDrive Hold(DriveIdentity identity, int patience = 0)
    {
        var hold = new ConnectedDrives(_windows).Hold(identity, Installer);
        hold.Patience = TimeSpan.FromMilliseconds(patience);
        return hold;
    }
}
