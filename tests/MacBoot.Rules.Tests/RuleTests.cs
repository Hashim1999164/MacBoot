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
    public void Rule_1_6_Only_the_user_chooses_a_drive()
    {
        // Apart from the list that the user opens, the window may forget the chosen drive or find the same one again.
        string[] allowed = ["null", "chosen is null ? null : usable.Find(chosen.IsSameAs)"];
        var choices = Source.Window.SelectMany(file => Regex.Matches(file.Statements, @"\bDrive = ([^;=][^;]*);")).Select(match => match.Groups[1].Value).ToList();
        Assert.NotEmpty(choices);
        Assert.All(choices, choice => Assert.Contains(choice, allowed));
        Assert.Equal("""SelectedItem="{Binding Drive}""", Assert.Single(Source.Window.SelectMany(file => Regex.Matches(file.Statements, @"Selected(Item|Index|Value|Items)\b[^>\s]*\s?\w*}?"))).Value);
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
        Source.Forbid(Source.Code, @"Launch\w*Async|\bLauncher\b", "Windows only ever opens MacBoot's own log for the user.", "MainWindow.axaml.cs");
        Assert.Equal("Launcher.LaunchFileInfoAsync(_log)", Assert.Single(Regex.Matches(Source.Code.Single(file => file.Name == "MainWindow.axaml.cs").Statements, @"Launcher\b[^;{]*?\)")).Value);
        Source.Forbid(Source.Code, @"Assembly\.Load|AssemblyLoadContext|NativeLibrary\.Load|CSharpScript", "Nothing is loaded or run that didn't ship with MacBoot.");
    }

    [Fact]
    public void Rule_2_1_Nothing_is_faked()
    {
        Source.Forbid(Source.Code, @"Task\.Delay|Thread\.Sleep", "Waiting must not imitate work.", "AppleServer.cs");

        // The one real reason to wait: after a failed connection, before the next try.
        Assert.Equal("Task.Delay(_pauses[attempt], cancel)", Assert.Single(Regex.Matches(Source.Code.Single(file => file.Name == "AppleServer.cs").Statements, @"Task\.Delay[^;]*?\)|Thread\.Sleep[^;]*")).Value);
        Source.Forbid(Source.App, @"(?i)\b(mock|fake|dummy|stub|simulat\w*|placeholder data|todo|fixme|hack|lorem)\b", "No pretend parts and no unfinished ones.");
        Source.Forbid(Source.Code, "NotImplementedException", "What doesn't work yet isn't in the app.");
        Source.Forbid(Source.Code, @"new Random\(|Random\.Shared", "Numbers shown to the user are measured.");
    }

    [Fact]
    public void Rule_3_2_Colours_come_from_the_palette_which_matches_the_spec()
    {
        const string Palette = "Palette.axaml";
        Source.Forbid(Source.Window, @"#[0-9A-Fa-f]{3,8}\b|\bColors?\.|\bBrushes\.|\bnew \w*Brush\b", "Colours belong in the palette.", Palette);
        Source.Forbid(Source.Views,
            @"\b(Background|Foreground|BorderBrush|Fill|Stroke|Color)=""(?!\{|Transparent"")[^""]*""|Property=""[\w.]*(Background|Foreground|BorderBrush|Fill|Stroke)"" Value=""(?!\{|Transparent"")[^""]*""",
            "Colours have names from the palette.", Palette);
        var spec = Source.ReadFile("docs/SPEC.md");
        var palette = Colours(XDocument.Parse(Source.Views.Single(file => file.Name == Palette).Text));
        foreach (var name in new[] { "Background", "Surface", "Border", "Text", "Accent" })
        {
            var row = Regex.Match(spec, $@"\| {name} \| `(#\w{{6}})` \| `(#\w{{6}})` \|");
            Assert.Equal((row.Groups[1].Value, row.Groups[2].Value), (palette[("Light", name)], palette[("Dark", name)]));
        }

        foreach (var ((theme, name), colour) in palette)
        {
            // Greys, one accent colour with its shades, and red for errors and for what destroys something.
            var (hue, strength) = HueOf(colour);
            var (accent, _) = HueOf(palette[(theme == "Dark" ? "Dark" : "Light", "Accent")]);
            var mayBeRed = name == "Error" || name.StartsWith("Danger", StringComparison.Ordinal);
            Assert.True(strength <= 20 || (mayBeRed ? hue is > 345 or < 15 : Math.Abs(hue - accent) < 3), $"{theme} {name} is {colour}, with the hue {hue:0}.");
        }

        Source.Forbid(Source.Views, @"\{\w+ (Danger\w*|OnDanger)\}", "Red buttons are described in one place.", "Controls.axaml");
        Assert.Equal("""Classes="danger" Content="{Binding Yes}" Click="OnYes""", Assert.Single(Source.Views.SelectMany(file => Regex.Matches(file.Statements, @"Classes=""[^""]*danger[^>]*(?="")"))).Value);
    }

    [Fact]
    public void Rule_3_3_Nothing_decorative()
    {
        Source.Forbid(Source.Window, @"(?i)\w*Gradient\w*|\w*Shadow\w*|\bBlur\w*|\w*Acrylic\w*|\bMica\b|TransparencyLevel\w*|\bEffect=|\bGlow\w*|(Visual|Image)Brush|<Image\b", "No gradients, shadows, blur, glass or pictures.");
        Assert.All(Numbers("CornerRadius"), radius => Assert.InRange(radius, 0, 8));
        Assert.All(Source.Window, file => Assert.DoesNotMatch(@"[\u2600-\u27BF\u2B00-\u2BFF\uFE0F]|[\uD83C-\uD83E][\uDC00-\uDFFF]", file.Text));
    }

    [Fact]
    public void Rule_3_4_Text_is_Segoe_UI_between_12_and_20()
    {
        var fonts = Source.Views.SelectMany(file => Regex.Matches(file.Statements, @"FontFamily""?[= ](?:Value=)?""([^""]*)""")).Select(match => match.Groups[1].Value).ToList();
        Assert.NotEmpty(fonts);
        Assert.All(fonts, font => Assert.Equal("Segoe UI", font));
        Assert.NotEmpty(Numbers("FontSize"));
        Assert.All(Numbers("FontSize"), size => Assert.InRange(size, 12, 20));
        Source.Forbid(Source.Window.Where(file => file.Path.EndsWith(".cs", StringComparison.Ordinal)), "FontFamily|FontSize", "Fonts belong in the theme.");
    }

    [Fact]
    public void Rule_3_5_Every_icon_is_one_of_Lucides_files()
    {
        var drawings = Directory.GetFiles(Path.Combine(Source.Root, "assets/icons"), "*.svg").Select(file => "Icon." + string.Concat(Path.GetFileNameWithoutExtension(file).Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..])));
        var icons = Regex.Matches(Source.Views.Single(file => file.Name == "Icons.axaml").Text, @"x:Key=""(Icon\.\w+)""").Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(drawings.Order(StringComparer.Ordinal), icons.Order(StringComparer.Ordinal));
        Assert.All(Source.Views.SelectMany(file => Regex.Matches(file.Statements, @"\{StaticResource (Icon\.\w+)\}")), use => Assert.Contains(use.Groups[1].Value, icons));
        Source.Forbid(Source.Window, @"Data=""(?!\{)[^""]*""|Geometry\.Parse|<PathIcon\b", "Icons come from Icons.axaml.");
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
            ["Downloader"] = ["Core", "Packages"],
            ["Storage"] = ["Core"],
            ["Verification"] = ["Core", "Filesystems"],
            ["Installer"] = ["Core", "Filesystems", "Packages", "Storage", "Verification"],
            ["UI"] = ["Core", "Downloader", "Installer", "Packages", "Storage"],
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

        // Only two projects may use packages: the one that talks to Windows, whose package leaves nothing behind in the app, and
        // the window, which is made with Avalonia.
        Source.Forbid(Source.App.Where(file => file.Name.EndsWith(".csproj", StringComparison.Ordinal)), "<PackageReference[^>]*>", "The engine needs no packages.", "MacBoot.Storage.csproj", "MacBoot.UI.csproj");
        Source.Forbid(Source.Window, @"<PackageReference Include=""(?!Avalonia[.""])[^>]*>", "The window needs nothing but Avalonia.");
        Source.Forbid(Source.Window, @"\bFileStream\b|\bFile\.(Open|Create|Write|Append|Delete|Move|Copy)\w*|\bRandomAccess\b|\busing MacBoot\.(Filesystems|Verification)\b|\bBuilder\.(Prepare|Write|Verify)\b",
            "The window reads and writes nothing itself, except its log.", "LogFile.cs");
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
        Assert.Contains("""level="asInvoker""", Source.App.Single(file => file.Name == "app.manifest").Text, StringComparison.Ordinal);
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

        // The same goes for these, which are at the top of every file of the window.
        string[] names = ["https://github.com/avaloniaui", "http://schemas.microsoft.com/winfx/2006/xaml"];
        Assert.All(Source.Views.SelectMany(file => Regex.Matches(file.Statements, @"(?i)\b(https?|ftp|wss?)://[^\s""<>]+")), address => Assert.Contains(address.Value, names));
        Source.Forbid(Source.Code, @"HttpClient|WebClient|HttpWebRequest|TcpClient|Socket\(", "The network is used by the class that asks nobody but Apple.",
            "AppleServer.cs");
        Source.Forbid(Source.Code, @"ServerCertificateCustomValidation|DangerousAccept|RemoteCertificateValidation", "Certificates are always checked.");
    }

    [Fact]
    public void Rule_5_3_Download_addresses_come_from_Apples_catalog() =>
        Source.Forbid(Source.App, @"swcdn\.apple\.com|https://\S+\.(pkg|dmg)", "Addresses of packages change. Read them from the catalog.");

    [Fact]
    public void Rule_5_4_Building_MacBoot_tells_nobody() =>
        Assert.Contains("""<Target Name="AvaloniaStats" />""", Source.ReadFile("Directory.Build.targets"), StringComparison.Ordinal);

    [Fact]
    public void Rule_5_5_Notes_for_the_log_name_no_serial_numbers_or_paths() =>
        Source.Forbid(Source.Code, @"Log\.Write\([^;]*\b(Serial|DevicePath|Identity|path|Path|FullName|error\.Message|error\})[^;]*;", "Logs hold no serial numbers, device paths or folders.");

    [Fact]
    public void Rule_6_1_Every_dependency_is_listed_with_its_licence()
    {
        // What those packages bring along is checked in ReleaseTests, where it's known.
        var packages = XDocument.Parse(Source.ReadFile("Directory.Packages.props")).Descendants("PackageVersion").ToList();
        var notices = Source.ReadFile("THIRD-PARTY-NOTICES.md");
        Assert.NotEmpty(packages);
        Assert.All(packages, package => Assert.Matches(
            $@"(?m)^\| {Regex.Escape(package.Attribute("Include")!.Value)} \| {Regex.Escape(package.Attribute("Version")!.Value)} \| (MIT|Apache-2\.0|BSD-[23]-Clause) \|", notices));
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", Source.ReadFile("LICENSE"), StringComparison.Ordinal);
        Assert.Contains("GPL-3.0-or-later", Source.ReadFile("Directory.Build.props"), StringComparison.Ordinal);

        // Whoever gets the program also gets its licences.
        var program = Source.App.Single(file => file.Name == "MacBoot.UI.csproj").Text;
        Assert.All(new[] { "LICENSE", "ADDITIONAL-PERMISSION.md", "THIRD-PARTY-NOTICES.md", "assets/icons/LICENSE" },
            file => Assert.Matches($@"Include=""\.\./\.\./{Regex.Escape(file)}"" Link=""[\w./-]+\.txt"" CopyToPublishDirectory", program));
    }

    [Fact]
    public void The_troubleshooting_guide_explains_every_message()
    {
        var guide = Source.ReadFile("docs/TROUBLESHOOTING.md");
        var messages = Regex.Matches(Source.ReadFile("src/MacBoot.Core/Problems.cs"), @"new\(""[a-z-]+"",\s*""([^""]+)""").Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(typeof(Problems).GetMembers().Count(member => member is System.Reflection.PropertyInfo || member is System.Reflection.MethodInfo { IsSpecialName: false, IsStatic: true }), messages.Count);
        Assert.All(messages, message => Assert.Contains($"\"{message}\"", guide, StringComparison.Ordinal));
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

        var tested = typeof(RuleTests).Assembly.GetTypes().SelectMany(type => type.GetMethods()).Select(method => method.Name).ToList();
        Assert.True(marked.Count > 20);
        Assert.All(marked, rule => Assert.Contains(tested, name => name.StartsWith(rule, StringComparison.Ordinal)));
    }

    /// <summary>Every number that the window sets a property to.</summary>
    private static List<double> Numbers(string property) =>
        [.. from file in Source.Views
            from Match match in Regex.Matches(file.Statements, $@"{property}""?[= ](?:Value=)?""([\d., ]+)""")
            from number in match.Groups[1].Value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
            select double.Parse(number, System.Globalization.CultureInfo.InvariantCulture)];

    /// <summary>The colours by theme and name. The theme is empty for those that are the same in both.</summary>
    private static Dictionary<(string Theme, string Name), string> Colours(XDocument palette)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return palette.Descendants().Where(element => element.Name.LocalName == "SolidColorBrush").ToDictionary(
            brush => (brush.Parent!.Attribute(x + "Key")?.Value ?? string.Empty, brush.Attribute(x + "Key")!.Value),
            brush => brush.Attribute("Color")!.Value);
    }

    /// <summary>The place of a colour on the colour wheel in degrees, and how far it is from grey, from 0 to 255.</summary>
    private static (double Hue, int Strength) HueOf(string colour)
    {
        var (r, g, b) = (Convert.ToInt32(colour[1..3], 16), Convert.ToInt32(colour[3..5], 16), Convert.ToInt32(colour[5..7], 16));
        var (max, strength) = (Math.Max(r, Math.Max(g, b)), Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)));
        var sixth = strength == 0 ? 0 : max == r ? (double)(g - b) / strength : max == g ? 2 + ((double)(b - r) / strength) : 4 + ((double)(r - g) / strength);
        return ((60 * sixth) + 360 is var hue && hue >= 360 ? hue - 360 : hue, strength);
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
