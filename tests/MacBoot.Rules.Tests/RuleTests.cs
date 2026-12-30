using System.Text.RegularExpressions;
using System.Xml.Linq;
using MacBoot.Core;
using MacBoot.Core.Drives;

namespace MacBoot.Rules.Tests;

/// <summary>
/// The rules in CLAUDE.md that are marked [test]. Each test names its rule. Many are also tested in depth next to the
/// code; these look at the whole app, so that new code can't get around them.
/// </summary>
public class RuleTests
{
    [Fact]
    public void Rule_1_1_The_only_tool_that_erases_without_asking_takes_nothing_but_virtual_sticks()
    {
        // Holding a drive is the first step of erasing it.
        var tool = Assert.Single(Source.Tools, file => Regex.IsMatch(file.Statements, @"\.Hold\(|\bWorkerClient\b|\bInstallerJob\b")).Statements;
        Assert.StartsWith(".Hold(Find(serial), ", Assert.Single(Regex.Matches(tool, @"\.Hold\(.*")).Value, StringComparison.Ordinal);
        Assert.Contains("""is { Vendor: "QEMU", Product: "QEMU HARDDISK", Identity: { } found }""", tool, StringComparison.Ordinal);
    }

    [Fact]
    public void Rule_1_2_Only_removable_USB_drives_that_nothing_important_is_on_can_be_erased()
    {
        var usable = AllDrives().Where(drive => DriveSafety.Judge(drive.Facts, drive.InUse) == DriveVerdict.Usable).ToList();
        Assert.NotEmpty(usable);
        Assert.All(usable, drive => Assert.True(drive.Facts is { IsUsb: true, IsRemovable: true, IsWritable: true } && drive.InUse?.Contains(drive.Facts.Number!.Value) == false));
    }

    [Fact]
    public void Rule_1_3_A_drive_with_an_unknown_fact_is_never_usable() =>
        Assert.All(AllDrives().Where(drive => DriveSafety.Judge(drive.Facts, drive.InUse) == DriveVerdict.Usable), drive =>
            Assert.All(typeof(DriveFacts).GetProperties(), property => Assert.NotNull(property.GetValue(drive.Facts))));

    [Fact]
    public void Rule_1_4_A_drive_is_its_device_path_serial_model_and_size() =>
        Assert.Equal(["DevicePath", "Model", "Serial", "Size"], typeof(DriveIdentity).GetProperties().Select(property => property.Name).Order());

    [Fact]
    public void Rule_1_5_Only_the_class_that_checks_the_confirmed_drive_again_can_open_one_for_writing()
    {
        string[] allowed = ["HeldDrive.cs", "IDiskApi.cs", "Win32DiskApi.cs"];
        Source.Forbid(Source.Code, @"DeviceAccess\.ReadWrite\w*", "Drives are opened for writing in HeldDrive only.", allowed);
        Source.Forbid(Source.Code, @"new UsbDrive\(", "Only HeldDrive hands out drives.", "HeldDrive.cs");
        Source.Forbid(Source.Code, @"\bnew HeldDrive\b|new\(_api, this", "Only ConnectedDrives.Hold makes these.", "ConnectedDrives.cs");
        Source.Forbid(Source.Code, @"\bOpenForErasing\b", "Only the job for a drive that the user confirmed opens it for writing.", "HeldDrive.cs", "InstallerJob.cs");
    }

    [Fact]
    public void Rule_1_7_Raw_device_access_lives_in_Storage_only() => Source.Forbid(
        Source.App.Where(file => !file.Name.EndsWith(".json", StringComparison.Ordinal)),
        @"PhysicalDrive|\\\\\.\\|GLOBALROOT|DllImport|LibraryImport|PInvoke|DeviceIoControl|CsWin32|FSCTL_|IOCTL_",
        "Everything that talks to a device belongs in MacBoot.Storage.", "src/MacBoot.Storage/");

    [Fact]
    public void Rule_1_9_No_other_program_is_ever_run()
    {
        // The one exception starts MacBoot itself again, with administrator rights.
        Source.Forbid(Source.Code, @"\bProcess\.Start\b|ProcessStartInfo|ShellExecute|CreateProcess", "MacBoot starts nothing but itself.", "WorkerClient.cs");
        Assert.Contains("new ProcessStartInfo(Environment.ProcessPath!)", Source.Code.Single(file => file.Name == "WorkerClient.cs").Text, StringComparison.Ordinal);
        Source.Forbid(Source.Code, @"(?i)""[^""\n]*\b(diskpart|cmd\.exe|powershell|pwsh|format\.com|wsl|dd\.exe|mountvol)\b", "No disk tools, no shells.");
        Source.Forbid(Source.Code, @"Assembly\.Load|AssemblyLoadContext|NativeLibrary\.Load|CSharpScript", "Nothing is loaded or run that didn't ship with MacBoot.");
    }

    [Fact]
    public void Rule_2_1_Nothing_is_faked()
    {
        Source.Forbid(Source.Code, @"Task\.Delay|Thread\.Sleep", "Waiting must not imitate work.");
        Source.Forbid(Source.App, @"(?i)\b(mock|fake|dummy|stub|simulat\w*|placeholder data|todo|fixme|hack|lorem)\b", "No pretend parts and no unfinished ones.");
        Source.Forbid(Source.Code, "NotImplementedException", "What doesn't work yet isn't in the app.");
        Source.Forbid(Source.Code, @"new Random\(|Random\.Shared", "Numbers shown to the user are measured.");
    }

    [Fact]
    public void Rule_3_8_Every_error_says_what_happened_why_and_what_to_do() =>
        Assert.All(typeof(Problem).GetProperties().Where(property => property.Name != "EqualityContract"), property => Assert.Contains(property.Name, new[] { "Code", "What", "Why", "Fix" }));

    [Fact]
    public void Rule_4_1_Each_project_uses_only_what_it_may()
    {
        var allowed = new Dictionary<string, string[]>
        {
            ["Core"] = [],
            ["Filesystems"] = ["Core"],
            ["Packages"] = ["Core", "Filesystems"],
            ["Storage"] = ["Core"],
            ["Verification"] = ["Core", "Filesystems"],
            ["Installer"] = ["Core", "Filesystems", "Packages", "Storage", "Verification"],
        };
        foreach (var project in Source.App.Where(file => file.Name.EndsWith(".csproj", StringComparison.Ordinal)))
        {
            var name = project.Name["MacBoot.".Length..^".csproj".Length];
            Assert.True(allowed.TryGetValue(name, out var may), $"{name} is new. Add it to this list with the projects it may use.");
            foreach (var reference in XDocument.Parse(project.Text).Descendants("ProjectReference").Select(element => element.Attribute("Include")!.Value))
            {
                // Spelled out in full, so that a reference to a test project or anything else outside "src" fails too.
                Assert.Contains(reference, may!.Select(other => $"../MacBoot.{other}/MacBoot.{other}.csproj"));
            }
        }

        // Only the project that talks to Windows may use a package, and that one leaves nothing behind in the app.
        Source.Forbid(Source.App.Where(file => file.Name.EndsWith(".csproj", StringComparison.Ordinal)), "<PackageReference[^>]*>", "The engine needs no packages.", "MacBoot.Storage.csproj");
    }

    [Fact]
    public void Rule_4_4_No_file_is_loaded_whole() => Source.Forbid(Source.Code,
        @"File\.ReadAll\w+|File\.ReadLines|\.ReadToEnd\w*\(|\.CopyTo\w*\(new MemoryStream", "Files are streamed, and every size is checked before memory is reserved.");

    [Fact]
    public void Rule_4_5_XML_is_only_read_by_the_safe_reader() => Source.Forbid(Source.Code,
        @"XmlReader\.Create|XmlDocument|X(Document|Element)\.(Load|Parse)|XmlTextReader|XmlSerializer|DtdProcessing|XmlResolver|BinaryFormatter", "Use SafeXml.", "SafeXml.cs");

    [Fact]
    public void Rule_4_6_No_error_disappears()
    {
        foreach (var file in Source.Code)
        {
            // A handler that does nothing has to say why, in a comment or in the log.
            Assert.DoesNotMatch(@"catch\s*(\([^)]*\))?\s*(when\s*\(.*?\))?\s*\{\s*\}", file.Text);
        }

        Source.Forbid(Source.Code, @"\.ContinueWith\(_ => \{ \}\)(?!, TaskScheduler)|async void (?!On)", "Errors in the background need somewhere to go.");
    }

    [Fact]
    public void Rule_4_7_Only_the_worker_asks_for_administrator_rights()
    {
        Source.Forbid(Source.App, "runas|requireAdministrator|highestAvailable", "The window runs without administrator rights.", "WorkerClient.cs");
        Assert.Contains("InstallerRequest.Receive(window)", Source.Code.Single(file => file.Name == "Worker.cs").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Rule_5_1_The_app_knows_no_server_but_Apples()
    {
        // XML names look like addresses but are never opened. This one is part of every property list Apple writes.
        const string PropertyListName = "http://www.apple.com/DTDs/PropertyList-1.0.dtd";
        foreach (var file in Source.Code)
        {
            foreach (Match address in Regex.Matches(file.Statements, @"(?i)\b(https?|ftp|wss?)://[^\s""<>]+"))
            {
                Assert.True(address.Value == PropertyListName || Regex.IsMatch(address.Value, @"^https://([a-z0-9-]+\.)*apple\.com(/|$)"), $"{file.Path}: {address.Value}");
            }
        }

        Source.Forbid(Source.Code, @"HttpClient|WebClient|HttpWebRequest|TcpClient|Socket\(", "The network is used by the catalog and the downloader only.",
            "src/MacBoot.Catalog/", "src/MacBoot.Downloader/");
        Source.Forbid(Source.Code, @"ServerCertificateCustomValidation|DangerousAccept|RemoteCertificateValidation", "Certificates are always checked.");
    }

    [Fact]
    public void Rule_5_3_Download_addresses_come_from_Apples_catalog() =>
        Source.Forbid(Source.App, @"swcdn\.apple\.com|https://\S+\.(pkg|dmg)", "Addresses of packages change. Read them from the catalog.");

    [Fact]
    public void Rule_5_5_Notes_for_the_log_name_no_serial_numbers_or_paths() =>
        Source.Forbid(Source.Code, @"Log\.Write\([^;]*\b(Serial|DevicePath|Identity|path|Path|FullName|error\.Message|error\})[^;]*;", "Logs hold no serial numbers, device paths or folders.");

    [Fact]
    public void Rule_6_1_Every_dependency_is_listed_with_its_licence()
    {
        var packages = XDocument.Parse(Source.ReadFile("Directory.Packages.props")).Descendants("PackageVersion").Select(package => package.Attribute("Include")!.Value).ToList();
        var notices = Source.ReadFile("THIRD-PARTY-NOTICES.md");
        Assert.NotEmpty(packages);
        Assert.All(packages, package => Assert.Matches($@"(?m)^\|\s*{Regex.Escape(package)}\s*\|[^|]+\|\s*(MIT|Apache-2\.0|BSD-[23]-Clause)\s*\|", notices));
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", Source.ReadFile("LICENSE"), StringComparison.Ordinal);
        Assert.Contains("GPL-3.0-or-later", Source.ReadFile("Directory.Build.props"), StringComparison.Ordinal);
    }

    [Fact]
    public void Every_rule_marked_with_test_has_one()
    {
        var section = 0;
        var marked = new List<string>();
        foreach (var line in Source.ReadFile("CLAUDE.md").Split('\n'))
        {
            if (Regex.Match(line, @"^## (\d+)\.") is { Success: true } heading)
            {
                section = int.Parse(heading.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (Regex.Match(line, @"^(\d+)\. .*\*\*\[test\]\*\*") is { Success: true } rule)
            {
                marked.Add($"Rule_{section}_{rule.Groups[1].Value}_");
            }
        }

        // The rules about the window get their tests together with the window.
        var waiting = Source.Views.Any() ? [] : new[] { "Rule_1_6_", "Rule_3_2_", "Rule_3_3_", "Rule_3_4_" };
        var tested = typeof(RuleTests).Assembly.GetTypes().SelectMany(type => type.GetMethods()).Select(method => method.Name).ToList();
        Assert.True(marked.Count > 20);
        Assert.All(marked.Except(waiting), rule => Assert.Contains(tested, name => name.StartsWith(rule, StringComparison.Ordinal)));
    }

    /// <summary>Every combination of yes, no and unknown.</summary>
    private static IEnumerable<(DriveFacts Facts, IReadOnlySet<uint>? InUse)> AllDrives()
    {
        bool?[] answers = [true, false, null];
        return from usb in answers
               from removable in answers
               from writable in answers
               from number in new uint?[] { 0, 2, null }
               from serial in new[] { "4C53", string.Empty, null }
               from size in new long?[] { 32_000_000_000, 0, null }
               from volumes in new IReadOnlyList<DriveVolume>?[] { [], null }
               from changes in new uint?[] { 0, null }
               from inUse in new IReadOnlySet<uint>?[] { new HashSet<uint> { 0 }, new HashSet<uint> { 0, 2 }, null }
               select (new DriveFacts("path")
               {
                   IsUsb = usb,
                   IsRemovable = removable,
                   IsWritable = writable,
                   Number = number,
                   Serial = serial,
                   Size = size,
                   SectorSize = 512,
                   Vendor = "SanDisk",
                   Product = "Ultra",
                   Volumes = volumes,
                   MediaChanges = changes,
               }, inUse);
    }
}
