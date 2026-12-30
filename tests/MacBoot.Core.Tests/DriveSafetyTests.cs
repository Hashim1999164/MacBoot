using MacBoot.Core.Drives;

namespace MacBoot.Core.Tests;

public class DriveSafetyTests
{
    private static readonly IReadOnlySet<uint> WindowsDisk = new HashSet<uint> { 0 };

    private static readonly DriveFacts Good = new(@"\\?\usbstor#disk&ven_sandisk&prod_ultra#4C53")
    {
        Number = 2,
        Vendor = "SanDisk",
        Product = "Ultra USB 3.0",
        Serial = "4C530001",
        Size = 32_000_000_000,
        SectorSize = 512,
        IsUsb = true,
        IsRemovable = true,
        IsWritable = true,
        MediaChanges = 0,
        Volumes = [new DriveVolume(@"\\?\Volume{1}", "E:", "PHOTOS", "FAT32")],
    };

    [Fact]
    public void A_removable_USB_drive_with_nothing_important_on_it_is_usable() =>
        Assert.Equal(DriveVerdict.Usable, DriveSafety.Judge(Good, WindowsDisk));

    [Fact]
    public void Every_fact_that_is_missing_makes_a_drive_unusable()
    {
        DriveFacts[] missing =
        [
            Good with { Number = null }, Good with { Vendor = null }, Good with { Product = null }, Good with { Serial = null }, Good with { Size = null },
            Good with { SectorSize = null }, Good with { IsUsb = null }, Good with { IsRemovable = null }, Good with { IsWritable = null }, Good with { Volumes = null },
            Good with { MediaChanges = null },
        ];
        Assert.All(missing, drive => Assert.Equal(DriveVerdict.Unknown, DriveSafety.Judge(drive, WindowsDisk)));

        // One case for each property that can be missing. A new one has to be added here too.
        Assert.Equal(typeof(DriveFacts).GetProperties().Count(property => property.CanWrite && property.Name != nameof(DriveFacts.DevicePath)), missing.Length);
    }

    [Fact]
    public void Without_knowing_where_Windows_is_no_drive_is_usable() =>
        Assert.Equal(DriveVerdict.Unknown, DriveSafety.Judge(Good, disksInUse: null));

    [Fact]
    public void Internal_disks_and_external_hard_drives_are_never_usable()
    {
        Assert.Equal(DriveVerdict.NotUsb, DriveSafety.Judge(Good with { IsUsb = false }, WindowsDisk));
        Assert.Equal(DriveVerdict.NotRemovable, DriveSafety.Judge(Good with { IsRemovable = false }, WindowsDisk));
    }

    [Fact]
    public void A_drive_that_holds_Windows_MacBoot_or_the_installer_is_never_usable() =>
        Assert.Equal(DriveVerdict.InUse, DriveSafety.Judge(Good, new HashSet<uint> { 0, 2 }));

    [Theory]
    [InlineData(0L, 512)]
    [InlineData(-1L, 512)]
    [InlineData(32_000_000_000L, 0)]
    [InlineData(32_000_000_000L, 520)]
    public void Impossible_sizes_make_a_drive_unusable(long size, int sectorSize) =>
        Assert.Equal(DriveVerdict.Unknown, DriveSafety.Judge(Good with { Size = size, SectorSize = sectorSize }, WindowsDisk));

    [Fact]
    public void A_write_protected_drive_is_recognised() =>
        Assert.Equal(DriveVerdict.WriteProtected, DriveSafety.Judge(Good with { IsWritable = false }, WindowsDisk));

    [Fact]
    public void Nothing_but_a_perfect_drive_is_usable()
    {
        // Every combination of answers to the yes-or-no questions. Exactly one of the 27 may be erased.
        bool?[] answers = [true, false, null];
        var usable = from usb in answers from removable in answers from writable in answers
                     where DriveSafety.Judge(Good with { IsUsb = usb, IsRemovable = removable, IsWritable = writable }, WindowsDisk) == DriveVerdict.Usable
                     select (usb, removable, writable);
        Assert.Equal([(true, true, true)], usable);
    }

    [Fact]
    public void Two_drives_are_the_same_only_when_path_serial_model_and_size_all_match()
    {
        Assert.Equal(Good.Identity, (Good with { Number = 7, Volumes = [] }).Identity);
        DriveFacts[] others = [Good with { Serial = "other" }, Good with { Product = "Ultra Fit" }, Good with { Vendor = "HP" }, Good with { Size = 32_000_000_512 }];
        Assert.All(others, other => Assert.NotEqual(Good.Identity, other.Identity));
        Assert.NotEqual(Good.Identity, new DriveFacts(@"\\?\usbstor#other") { Vendor = "SanDisk", Product = "Ultra USB 3.0", Serial = "4C530001", Size = 32_000_000_000 }.Identity);
    }

    [Theory]
    [InlineData("SanDisk ", " Ultra ", "SanDisk Ultra")]
    [InlineData("", "USB DISK", "USB DISK")]
    [InlineData("", "", "")]
    public void The_model_is_made_of_whatever_the_drive_says(string vendor, string product, string model) =>
        Assert.Equal(model, (Good with { Vendor = vendor, Product = product }).Model);

    [Fact]
    public void Only_names_and_formats_tell_whether_the_volumes_are_still_the_same()
    {
        DriveVolume photos = new("1", "E:", "PHOTOS", "FAT32"), backup = new("2", "F:", "Backup", "NTFS"), unknown = new("3", null, null, null);
        Assert.Equal(" (), Backup (NTFS), PHOTOS (FAT32)", (Good with { Volumes = [photos, unknown, backup] }).VolumeNames);
        Assert.Equal(" (), Backup (NTFS), PHOTOS (FAT32)", (Good with { Volumes = [backup with { Letter = "G:" }, photos with { Id = "4" }, unknown] }).VolumeNames);
        IReadOnlyList<DriveVolume>?[] others = [null, [], [unknown], [backup], [photos, photos], [photos with { Label = "photos" }], [photos with { FileSystem = "exFAT" }]];
        Assert.All(others, volumes => Assert.NotEqual("PHOTOS (FAT32)", (Good with { Volumes = volumes }).VolumeNames));
    }
}
