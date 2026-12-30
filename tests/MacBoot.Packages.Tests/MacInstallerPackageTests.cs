using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MacBoot.Core;
using MacBoot.TestKit;

namespace MacBoot.Packages.Tests;

public class MacInstallerPackageTests
{
    private static readonly byte[] Good = new SyntheticInstaller().Build();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_good_package_is_identified(bool gzip)
    {
        using var package = SyntheticInstaller.Open(new SyntheticInstaller { GzipPayload = gzip }.Build());
        Assert.Equal(("macOS Test", "Install macOS Test.app", "11.7.11", "20G1443"), (package.Name, package.AppName, package.Version, package.Build));
        using var app = package.OpenApp();
        var paths = new List<string?>();
        while (app.Next() is { } entry)
        {
            paths.Add(MacInstallerPackage.PathOnDrive(entry));
        }

        Assert.Equal(11, paths.Count);
        Assert.Equal([null, null, "Install macOS Test.app"], paths[..3]);
    }

    [Fact]
    public void A_package_without_anything_for_Intel_Macs_is_identified_too()
    {
        using var package = SyntheticInstaller.Open(SyntheticInstaller.ForAppleSilicon().Build());
        Assert.Equal(("macOS Test", "27.3.1", "26C91"), (package.Name, package.Version, package.Build));
    }

    [Theory]
    [InlineData("./Applications/Install macOS 27 Golden Gate.app", "macOS 27 Golden Gate")]
    [InlineData("./Applications/macOS 31.app", "macOS 31")]
    public void The_name_comes_from_the_app_whatever_Apple_calls_it(string path, string name)
    {
        using var package = SyntheticInstaller.Open(new SyntheticInstaller { BundlePath = path }.Build());
        Assert.Equal((name, path["./Applications/".Length..]), (package.Name, package.AppName));
    }

    public static TheoryData<string> Changes { get; } = new("another file system", "another index", "another kind of archive", "an archive for each kind of Mac");

    [Theory]
    [MemberData(nameof(Changes))]
    public void A_macOS_that_is_newer_than_MacBoot_may_look_different_inside(string change)
    {
        // Nothing in there is needed for a drive. The build comes from the package's own version number then.
        using var package = SyntheticInstaller.Open(Changed(change, "30.1.234").Build());
        Assert.Equal(("macOS Test", null, "30B234", "30.1.234", null), (package.Name, package.Version, package.Build, package.PackageVersion, package.Assets));
        package.Check(null, default);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void The_same_in_a_macOS_that_MacBoot_knows_means_that_the_file_is_damaged(string change)
    {
        Assert.Equal("damaged-package", Refusal(Changed(change, "26.2.91").Build()).Code);
        Assert.Equal("damaged-package", Refusal(Changed(change, "strange").Build()).Code);
    }

    [Fact]
    public void A_newer_macOS_that_still_looks_the_same_inside_is_read_like_any_other()
    {
        var installer = SyntheticInstaller.ForAppleSilicon();
        (installer.PackageVersion, installer.Version, installer.BuildNumber) = ("30.1.234", "31.1", "30B234");
        using var package = SyntheticInstaller.Open(installer.Build());
        Assert.Equal(("31.1", "30B234"), (package.Version, package.Build));
        Assert.NotNull(package.Assets);
    }

    [Fact]
    public void Damage_in_a_newer_macOS_is_found_before_anything_is_written()
    {
        var damaged = Changed("another index", "30.1.234").Build();
        damaged[damaged.Length / 2] ^= 1;
        using var package = SyntheticInstaller.Open(damaged);
        Assert.Equal("damaged-package", Assert.Throws<MacBootException>(() => package.Check(null, default)).Problem.Code);
    }

    [Theory]
    [InlineData("<creation-time>2026-01-17T03:15:50</creation-time>", "2026-01-17T03:15:50")]
    [InlineData("<creation-time>2026-01-17T03:15:50Z</creation-time>", "2026-01-17T03:15:50")]
    [InlineData("<creation-time>yesterday</creation-time>", "2001-01-01T00:00:00")]
    [InlineData("<creation-time></creation-time>", "2001-01-01T00:00:00")]
    [InlineData("", "2001-01-01T00:00:00")]
    public void The_date_of_the_package_is_read_and_a_strange_one_does_no_harm(string written, string expected)
    {
        using var package = SyntheticInstaller.Open(new SyntheticInstaller { CreationTime = written }.Build());
        Assert.Equal(expected, package.Created.UtcDateTime.ToString("s", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Checking_a_good_package_reads_all_of_it_and_returns_its_hash()
    {
        using var package = SyntheticInstaller.Open(Good);
        var progress = new List<long>();
        Assert.Equal(SHA256.HashData(Good), package.Check(new Recorder(progress), default));
        Assert.Equal(Good.Length, progress[^1]);
    }

    [Fact]
    public void Damage_anywhere_in_the_package_is_found()
    {
        var random = new Random(3);
        for (var round = 0; round < 60; round++)
        {
            var damaged = (byte[])Good.Clone();
            var at = random.Next(damaged.Length);
            damaged[at] ^= 0x10;
            var error = Assert.Throws<MacBootException>(() =>
            {
                using var package = SyntheticInstaller.Open(damaged);
                package.Check(null, default);
            });
            Assert.True(error.Problem.Code is "damaged-package" or "untrusted-package" or "not-a-package", $"byte {at}: {error.Problem.Code}");
        }
    }

    [Fact]
    public void An_image_that_somebody_added_behind_the_signed_package_is_refused()
    {
        // Not one signed byte is changed, so the signature and every checksum still match. But the end of the file is new,
        // and that's what says where the disk image is.
        var added = new SyntheticInstaller { Signer = new TestSigner("Nobody", "Nobody") };
        added.Assets["AssetData/boot/Firmware/System/Library/CoreServices/bootbase.efi"] = "MZ, and not from Apple"u8.ToArray();
        var tail = added.Build();
        Assert.Equal("untrusted-package", Refusal(tail).Code);
        foreach (var field in new[] { 24, 216 })
        {
            var position = tail.AsSpan(tail.Length - 512 + field);
            BinaryPrimitives.WriteUInt64BigEndian(position, BinaryPrimitives.ReadUInt64BigEndian(position) + (ulong)Good.Length);
        }

        Assert.Equal("damaged-package", Refusal([.. Good, .. tail]).Code);
    }

    [Fact]
    public void The_unsigned_end_of_the_file_has_to_agree_with_the_signed_description()
    {
        var changed = (byte[])Good.Clone();
        for (var at = changed.Length - 512; at < changed.Length; at++)
        {
            changed[at] ^= 1;
            Assert.Equal("damaged-package", Refusal(changed).Code);
            changed[at] ^= 1;
        }

        Assert.Equal("damaged-package", Refusal(Good[..^512]).Code);
    }

    [Fact]
    public void A_download_that_stopped_early_is_called_incomplete()
    {
        var error = Refusal(Good[..^1_500_000]);
        Assert.Equal("incomplete-package", error.Code);
        Assert.Contains("1.5 MB", error.Why, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[] { (byte)'P', (byte)'K', 3, 4, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 })]
    public void Other_files_are_not_packages(byte[] contents) => Assert.Equal("not-a-package", Refusal(contents).Code);

    [Fact]
    public void Other_packages_are_not_installers() =>
        Assert.Equal("not-an-installer", Refusal(new SyntheticInstaller { Identifier = "com.example.app", HasImage = false }.Build()).Code);

    [Fact]
    public void Installers_from_before_macOS_11_are_recognised_as_too_old() =>
        Assert.Equal("old-installer", Refusal(new SyntheticInstaller { HasImage = false }.Build()).Code);

    [Fact]
    public void A_newer_macOS_in_another_kind_of_disk_image_is_called_unknown_and_not_damaged()
    {
        // Without Apple's description behind it, the whole package isn't a disk image, and downloading it again won't help.
        var package = new SyntheticInstaller { PackageVersion = "30.1.234" }.Build();
        Assert.Equal("unknown-installer", Refusal(package[..^1024]).Code);
    }

    [Fact]
    public void A_newer_installer_without_the_disk_image_is_not_called_old() =>
        Assert.Equal("unknown-installer", Refusal(new SyntheticInstaller { HasImage = false, PackageVersion = "30.0.100" }.Build()).Code);

    [Fact]
    public void Only_the_trusted_certificate_counts()
    {
        // The test package is signed correctly, but not by Apple, so the real app must refuse it.
        var error = Assert.Throws<MacBootException>(() => MacInstallerPackage.Open(new BytesSource(Good)));
        Assert.Equal("untrusted-package", error.Problem.Code);
    }

    [Theory]
    [InlineData("Developer ID Certification Authority", "Software Update", true)]
    [InlineData("Apple Software Update Certification Authority", "Someone Else", true)]
    [InlineData("Apple Software Update Certification Authority", "Software Update", false)]
    public void Other_signers_under_the_same_root_are_refused(string authority, string signer, bool mayIssue)
    {
        var other = new TestSigner(authority, signer, mayIssue);
        var package = new SyntheticInstaller { Signer = other }.Build();
        var error = Assert.Throws<MacBootException>(() => MacInstallerPackage.Open(new BytesSource(package), other.Trust));
        Assert.Equal("untrusted-package", error.Problem.Code);
    }

    [Fact]
    public void A_renamed_app_folder_is_not_trusted_to_be_an_installer() =>
        Assert.Equal("unknown-installer", Refusal(new SyntheticInstaller { BundlePath = "./Applications/../../Windows/Install macOS.app" }.Build()).Code);

    [Fact]
    public void Hostile_XML_is_refused()
    {
        const string Bomb = """
            <?xml version="1.0"?><!DOCTYPE lolz [<!ENTITY a "aaaaaaaaaa"><!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;"><!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;">]>
            <pkg-info identifier="com.apple.pkg.InstallAssistant.&c;"/>
            """;
        Assert.Equal("damaged-package", Refusal(new SyntheticInstaller { PackageInfo = Bomb }.Build()).Code);
        Assert.Throws<InvalidDataException>(() => PropertyList.Read(Encoding.UTF8.GetBytes(Bomb.Replace("<pkg-info identifier=\"com.apple.pkg.InstallAssistant.&c;\"/>", "<plist><string>&c;</string></plist>", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_deeply_nested_description_is_refused_right_away()
    {
        var nested = string.Concat(Enumerable.Repeat("<a>", 100_000)) + string.Concat(Enumerable.Repeat("</a>", 100_000));
        var package = new SyntheticInstaller { PackageInfo = $"<pkg-info identifier=\"com.apple.pkg.InstallAssistant.x\">{nested}</pkg-info>" }.Build();
        var watch = Stopwatch.StartNew();
        Assert.Equal("damaged-package", Refusal(package).Code);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 2);
    }

    [Theory]
    [InlineData("./Applications/../evil")]
    [InlineData("/etc/passwd")]
    [InlineData("./Applications//evil")]
    public void Paths_that_climb_out_are_refused(string path)
    {
        var installer = new SyntheticInstaller();
        installer.Payload.Add((path, 0x81A4, [1]));
        using var package = SyntheticInstaller.Open(installer.Build());
        using var app = package.OpenApp();
        Assert.Throws<InvalidDataException>(() =>
        {
            while (app.Next() is not null)
            {
            }
        });
    }

    [Fact]
    public void Devices_in_a_payload_are_refused()
    {
        var installer = new SyntheticInstaller();
        installer.Payload.Add(("./Applications/disk", 0x61A4, []));
        using var package = SyntheticInstaller.Open(installer.Build());
        using var app = package.OpenApp();
        Assert.Throws<InvalidDataException>(() =>
        {
            while (app.Next() is not null)
            {
            }
        });
    }

    [Fact]
    public void Checking_can_be_cancelled()
    {
        using var package = SyntheticInstaller.Open(Good);
        Assert.Throws<OperationCanceledException>(() => package.Check(null, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Random_damage_never_crashes_identification()
    {
        // Whatever happens has to be a problem that can be shown to a person. Half of the rounds hit the package's own
        // table of contents, where the reader has the most to misunderstand.
        Parallel.For(0, 300, round =>
        {
            var random = new Random(round);
            var damaged = (byte[])Good.Clone();
            for (var hits = random.Next(1, 20); hits > 0; hits--)
            {
                damaged[random.Next(round % 2 == 0 ? 6000 : damaged.Length)] = (byte)random.Next(256);
            }

            try
            {
                SyntheticInstaller.Open(damaged).Dispose();
            }
            catch (MacBootException)
            {
                // Explained to the user, which is the point.
            }
        });
    }

    private static SyntheticInstaller Changed(string change, string packageVersion)
    {
        var installer = SyntheticInstaller.ForAppleSilicon();
        installer.PackageVersion = packageVersion;
        _ = change switch
        {
            "another file system" => (object)(installer.PartitionType = Guid.NewGuid()),
            "another index" => installer.IndexName = "com_apple_MobileAsset_Something",
            "another kind of archive" => installer.ArchiveNames = ["0123456789abcdef0123456789abcdef01234567.aar"],
            "an archive for each kind of Mac" => installer.ArchiveNames = ["one.zip", "two.zip"],
            _ => throw new ArgumentException("This change is missing.", nameof(change)),
        };
        return installer;
    }

    private static Problem Refusal(byte[] package) => Assert.Throws<MacBootException>(() => SyntheticInstaller.Open(package)).Problem;

    private sealed class Recorder(List<long> values) : IProgress<long>
    {
        public void Report(long value) => values.Add(value);
    }
}
