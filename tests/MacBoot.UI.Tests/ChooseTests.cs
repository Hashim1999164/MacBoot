using Avalonia.Headless.XUnit;
using MacBoot.TestKit;

namespace MacBoot.UI.Tests;

/// <summary>What the first page offers, and what it says.</summary>
public class ChooseTests
{
    [AvaloniaFact]
    public async Task No_drive_is_chosen_until_the_user_chooses_one()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn();
        await screen.ShowAsync();
        Assert.Single(screen.Choose.Drives);
        Assert.Null(screen.Choose.Drive);
        Assert.False(screen.Choose.CanCreate);
        Assert.Equal("Choose a USB drive", screen.Choose.DrivePrompt);
        await screen.Choose.ReadInstallerAsync(Screen.Installer);
        Assert.Null(screen.Choose.Drive);
        Assert.False(screen.Choose.CanCreate);
        Assert.Equal("Choose a USB drive", screen.Choose.Status);
    }

    [AvaloniaFact]
    public async Task A_drive_is_shown_with_what_tells_it_from_others()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn();
        await screen.ShowAsync();
        var drive = Assert.Single(screen.Choose.Drives);
        Assert.Equal("SanDisk Ultra USB 3.0", drive.Name);
        Assert.Equal("32.0 GB · Removable · PHOTOS (E:), FAT32 · Disk 2", drive.Details);
    }

    [AvaloniaFact]
    public async Task Drives_that_are_not_offered_are_explained_when_they_are_on_usb()
    {
        using var screen = new Screen();
        var backup = screen.Windows.PlugIn(3, "F:", 2_000_000_000_000);
        (backup.Vendor, backup.Product, backup.Removable) = ("Seagate", "Expansion", false);
        var locked = screen.Windows.PlugIn(4, "G:");
        (locked.Product, locked.WriteProtected) = ("Locked", true);

        // It answers "not ready". Many PCs have one or more of these built in.
        screen.Windows.PlugIn(5, "H:").Refusals[0x700A0] = 21;
        screen.Windows.Volumes[^1].ReadError = 21;
        await screen.ShowAsync();
        Assert.Empty(screen.Choose.Drives);
        Assert.Equal(
            "Seagate Expansion (2.0 TB) can't be used. External hard drives often hold backups.\nSanDisk Locked (32.0 GB) can't be used. It's write-protected.",
            screen.Choose.Refused);
        Assert.Contains(screen.Choose.Refused!, Screen.TextIn(screen.Window), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task The_drive_with_the_installer_on_it_is_not_offered()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn();
        await screen.ShowAsync();
        screen.Choose.Drive = screen.Choose.Drives.Single();
        const string OnStick = @"E:\InstallAssistant.pkg";
        screen.AddFile(OnStick, Screen.Package.Value);
        screen.Windows.Files[OnStick] = screen.Windows.Volumes[^1];
        await screen.Choose.ReadInstallerAsync(OnStick);
        Assert.Empty(screen.Choose.Drives);
        Assert.Null(screen.Choose.Drive);
        Assert.False(screen.Choose.CanCreate);
        Assert.Equal("SanDisk Ultra USB 3.0 (32.0 GB) can't be used. Windows, MacBoot or the installer is on it.", screen.Choose.Refused);
    }

    [AvaloniaFact]
    public async Task No_drive_is_offered_while_the_one_with_windows_is_unknown()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn();
        screen.Windows.StartupDisk = null;
        await screen.ShowAsync();
        Assert.Empty(screen.Choose.Drives);
        Assert.StartsWith("MacBoot can't tell which drive Windows runs from", screen.Choose.DriveHelp, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task When_windows_does_not_list_the_drives_the_window_says_so()
    {
        using var screen = new Screen();
        screen.Windows.ListingError = 1450;
        await screen.ShowAsync();
        Assert.Equal("No USB drive to choose", screen.Choose.DrivePrompt);
        Assert.StartsWith("Windows didn't tell MacBoot which drives are connected.", screen.Choose.DriveHelp, StringComparison.Ordinal);
        screen.Windows.ListingError = null;
        screen.Windows.PlugIn();
        await screen.Choose.RefreshAsync();
        Assert.Single(screen.Choose.Drives);
    }

    [AvaloniaFact]
    public async Task The_chosen_drive_stays_chosen_while_others_come_and_go()
    {
        using var screen = new Screen();
        var stick = await screen.GetReadyAsync();
        var other = screen.Windows.PlugIn(1, "F:");
        await screen.Choose.RefreshAsync();
        Assert.Equal(2, screen.Choose.Drives.Count);
        Assert.Equal(stick.Identity, screen.Choose.Drive?.Identity);
        screen.Windows.Unplug(other);
        await screen.Choose.RefreshAsync();
        Assert.Equal(stick.Identity, screen.Choose.Drive?.Identity);
        Assert.True(screen.Choose.CanCreate);
        screen.Windows.Unplug(stick);
        await screen.Choose.RefreshAsync();
        Assert.Null(screen.Choose.Drive);
        Assert.False(screen.Choose.CanCreate);
    }

    [AvaloniaFact]
    public async Task A_drive_that_was_unplugged_is_not_replaced_by_another_one()
    {
        using var screen = new Screen();
        var stick = await screen.GetReadyAsync();
        screen.Windows.Unplug(stick);
        screen.Windows.PlugIn(2).Serial = "ANOTHER";
        await screen.Choose.RefreshAsync();
        Assert.Single(screen.Choose.Drives);
        Assert.Null(screen.Choose.Drive);
    }

    [AvaloniaFact]
    public async Task Another_card_in_the_same_reader_has_to_be_chosen_again()
    {
        using var screen = new Screen();
        var reader = await screen.GetReadyAsync();
        reader.SwapCard();
        await screen.Choose.RefreshAsync();
        Assert.Single(screen.Choose.Drives);
        Assert.Null(screen.Choose.Drive);
    }

    [AvaloniaFact]
    public async Task The_list_is_read_again_when_something_changes_while_it_is_being_read()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        using var goOn = new ManualResetEventSlim();
        var isReading = false;
        screen.Windows.BeforeVolumeOf = _ =>
        {
            Volatile.Write(ref isReading, true);
            goOn.Wait(TimeSpan.FromSeconds(10));
        };
        var first = screen.Choose.RefreshAsync();
        await Screen.Until(() => Volatile.Read(ref isReading));
        screen.Windows.PlugIn();
        var second = screen.Choose.RefreshAsync();
        goOn.Set();
        await Task.WhenAll(first, second);
        Assert.Single(screen.Choose.Drives);
    }

    [AvaloniaFact]
    public async Task An_installer_is_shown_with_its_version_and_what_it_needs()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        await screen.Choose.ReadInstallerAsync(Screen.Installer);
        Assert.Equal("macOS Test 12.7.4", screen.Choose.Installer?.Name);
        Assert.Matches(@"^Build 21H1123 · \d+\.\d MB · Needs a USB drive that holds \d+\.\d MB$", screen.Choose.InstallerHelp);
        var text = Screen.TextIn(screen.Window);
        Assert.Contains(Screen.Installer, text, StringComparison.Ordinal);
        Assert.Contains("Experimental", text, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData(Screen.Installer, "macOS Test 12.7.4", "For Intel Macs and Macs with Apple silicon", "no drive with this version of macOS has been tested")]
    [InlineData(Screen.AppleSiliconInstaller, "macOS Test 27.3.1", "For Macs with Apple silicon, not for Intel Macs", null)]
    [InlineData(Screen.UnknownInstaller, "macOS Test", "For Macs with Apple silicon, not for Intel Macs", "this macOS is newer than MacBoot")]
    public async Task The_window_says_which_Macs_an_installer_is_for(string installer, string name, string macs, string? caution)
    {
        using var screen = new Screen();
        await screen.GetReadyAsync(installer);
        Assert.Equal(name, screen.Choose.Installer?.Name);
        var text = Screen.TextIn(screen.Window);
        Assert.Contains(macs, text, StringComparison.Ordinal);
        Assert.Contains(caution ?? string.Empty, text, StringComparison.Ordinal);

        // A Mac has started from a drive with macOS 27, so there's nothing to warn about.
        Assert.Equal(caution is not null, text.Contains("Experimental", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_file_that_is_no_installer_is_explained()
    {
        using var screen = new Screen();
        await screen.GetReadyAsync();
        screen.AddFile(@"C:\notes.pkg", TestData.Bytes(5000));
        await screen.Choose.ReadInstallerAsync(@"C:\notes.pkg");
        Assert.Null(screen.Choose.Installer);
        Assert.Equal("not-a-package", screen.Choose.InstallerProblem?.Code);
        Assert.False(screen.Choose.CanCreate);
        var text = Screen.TextIn(screen.Window);
        Assert.All([screen.Choose.InstallerProblem!.What, screen.Choose.InstallerProblem.Why, screen.Choose.InstallerProblem.Fix], part => Assert.Contains(part, text, StringComparison.Ordinal));

        // The next try starts afresh.
        await screen.Choose.ReadInstallerAsync(Screen.Installer);
        Assert.Null(screen.Choose.InstallerProblem);
        Assert.True(screen.Choose.CanCreate);
    }

    [AvaloniaFact]
    public async Task Only_the_last_file_counts_when_somebody_changes_their_mind()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        var slow = screen.Choose.ReadInstallerAsync(@"C:\missing.pkg");
        Assert.Equal("Reading the file", screen.Choose.Status);
        await Task.WhenAll(slow, screen.Choose.ReadInstallerAsync(Screen.Installer));
        Assert.NotNull(screen.Choose.Installer);
        Assert.Null(screen.Choose.InstallerProblem);
        Assert.False(screen.Choose.IsReading);
    }

    [AvaloniaFact]
    public async Task An_installer_that_disappears_does_not_take_the_drives_with_it()
    {
        using var screen = new Screen();
        await screen.GetReadyAsync();
        screen.Windows.Files.Remove(Screen.Installer);
        await screen.Choose.RefreshAsync();
        Assert.Null(screen.Choose.Installer);
        Assert.Equal("file-unreadable", screen.Choose.InstallerProblem?.Code);
        Assert.NotNull(screen.Choose.Drive);
        Assert.False(screen.Choose.CanCreate);
    }

    [AvaloniaFact]
    public async Task A_drive_that_is_too_small_is_refused_before_any_question()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn(size: 100 << 20);
        await screen.ShowAsync();
        screen.Choose.Drive = screen.Choose.Drives.Single();
        await screen.Choose.ReadInstallerAsync(Screen.Installer);
        Assert.False(screen.Choose.CanCreate);
        Assert.StartsWith("The USB drive is too small.", screen.Choose.Status, StringComparison.Ordinal);
    }
}
