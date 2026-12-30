using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MacBoot.Installer;

namespace MacBoot.UI.Tests;

/// <summary>The window itself: the keyboard, the mouse, dropping files, closing.</summary>
public class WindowTests
{
    [AvaloniaFact]
    public async Task Everything_works_with_the_keyboard_alone()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn();
        screen.Windows.PlugIn(3, "F:", 64_000_000_000);
        await screen.ShowAsync();
        await screen.Choose.ReadInstallerAsync(Screen.Installer);
        Dispatcher.UIThread.RunJobs();
        TabTo(screen, "USB device");
        screen.Press(PhysicalKey.F4);
        screen.Press(PhysicalKey.ArrowDown);
        screen.Press(PhysicalKey.Escape);
        Assert.Null(screen.Choose.Drive);
        Assert.Equal("USB device", screen.Focused);
        Assert.Null(Screen.MissingFrame(screen.Window));
        screen.Press(PhysicalKey.ArrowDown);
        await Screen.Until(() => screen.Choose.Drives.Count == 2);
        screen.Press(PhysicalKey.ArrowDown);
        screen.Press(PhysicalKey.ArrowDown);
        Assert.Null(screen.Choose.Drive);
        screen.Press(PhysicalKey.Enter);
        Assert.Equal(64_000_000_000, screen.Choose.Drive?.Identity.Size);
        Assert.Equal("USB device", screen.Focused);
        Assert.Null(Screen.MissingFrame(screen.Window));
        TabTo(screen, "Create Installer");
        screen.Press(PhysicalKey.Enter);
        await Screen.Until(() => screen.Question is not null);

        // Whoever goes on pressing Enter must not erase anything.
        Assert.Equal("Cancel", screen.Focused);
        Assert.Null(Screen.MissingFrame(screen.Question!));
        screen.Press(PhysicalKey.Enter);
        await Screen.Until(() => screen.Question is null && screen.Choose.Busy is null);
        Assert.Equal(0, screen.Worker.Jobs);

        // The question is gone, and the keyboard is where it was before.
        Assert.Equal("Create Installer", screen.Focused);
        Assert.Null(Screen.MissingFrame(screen.Window));
        screen.Press(PhysicalKey.Space);
        await Screen.Until(() => screen.Question is not null);
        screen.Press(PhysicalKey.Escape);
        await Screen.Until(() => screen.Question is null && screen.Choose.Busy is null);
        Assert.Equal(0, screen.Worker.Jobs);
        Assert.Equal("Create Installer", screen.Focused);
        screen.Press(PhysicalKey.Enter);
        await Screen.Until(() => screen.Question is not null);
        TabTo(screen, "Erase and Continue");
        screen.Press(PhysicalKey.Enter);
        await Screen.Until(() => screen.Worker.Jobs == 1);
        TabTo(screen, "Cancel operation");
        screen.Press(PhysicalKey.Enter);
        await Screen.Until(() => screen.Model.Page is ResultModel);
        TabTo(screen, "Back");
        screen.Press(PhysicalKey.Enter);
        await Screen.Until(() => screen.Model.Page == screen.Choose);
    }

    /// <summary>It reads out what gets the focus, the name of a window that opens, and texts marked as live when they change.</summary>
    [AvaloniaFact]
    public async Task A_screen_reader_says_what_happens_and_not_more()
    {
        using var screen = new Screen();
        await screen.GetReadyAsync();
        Assert.Equal("1. USB device", screen.Focused);
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        Assert.Equal("Erase USB drive? SanDisk Ultra USB 3.0, 32.0 GB · Removable · PHOTOS (E:), FAT32 · Disk 2. All files on this drive will be permanently deleted.", Screen.NameOf(screen.Question!));
        screen.Click("Erase and Continue");
        await Screen.Until(() => screen.Worker.Jobs == 1 && screen.Focused is not null);
        Assert.Equal("Creating macOS installer", screen.Focused);

        var heard = new List<object?>();
        foreach (var text in Screen.Everything(screen.Window).OfType<TextBlock>().Where(text => AutomationProperties.GetLiveSetting(text) != AutomationLiveSetting.Off))
        {
            ControlAutomationPeer.CreatePeerForElement(text).PropertyChanged += (_, change) =>
            {
                if (change.Property == AutomationElementIdentifiers.NameProperty)
                {
                    heard.Add(change.NewValue);
                }
            };
        }

        for (var done = 0; done < 200; done++)
        {
            screen.Worker.Report(done < 100 ? BuildStage.CheckingInstaller : BuildStage.WritingFiles, done % 100, 100);
        }

        await Screen.Until(() => screen.Working.HasBegunErasing && screen.Working.Percent == "99%");
        Assert.Equal(["Checking the installer", "Writing installer files"], heard);
        screen.Worker.Finish();
        await Screen.Until(() => screen.Model.Page is ResultModel && screen.Focused is not null);
        Assert.Equal("Installer created", screen.Focused);
        screen.Click("Create Another");
        await Screen.Until(() => screen.Model.Page == screen.Choose && screen.Focused is not null);
        Assert.Equal("1. USB device", screen.Focused);
    }

    /// <summary>For example when somebody chooses 200 % for a small screen while MacBoot is open.</summary>
    [AvaloniaFact]
    public async Task Everything_stays_within_reach_when_the_screen_gets_smaller()
    {
        using var screen = new Screen();
        await screen.GetReadyAsync();
        screen.Window.FitInto(new Size(512, 288));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Size(512, 288), screen.Window.ClientSize);
        AssertInside(screen.Window, "Create Installer");
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        screen.Window.FitInto(new Size(400, 200));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Size(400, 200), screen.Question!.ClientSize);
        AssertInside(screen.Question, "Cancel");
        AssertInside(screen.Question, "Erase and Continue");
        screen.Press(PhysicalKey.Escape);
        await Screen.Until(() => screen.Question is null);

        // With more room, the usual limits count again. The window only gets bigger if the user makes it bigger.
        screen.Window.FitInto(new Size(1920, 1032));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new Size(480, 500), screen.Window.ClientSize);

        static void AssertInside(Window window, string name)
        {
            var button = Screen.Everything(window).OfType<Button>().Single(button => Screen.NameOf(button) == name);
            var box = new Rect(button.TranslatePoint(default, window)!.Value, button.Bounds.Size);
            Assert.True(new Rect(window.ClientSize).Contains(box), $"{name} is at {box} in a window of {window.ClientSize}");
        }
    }

    [AvaloniaFact]
    public async Task Page_Up_and_Page_Down_scroll_wherever_the_focus_is()
    {
        var scrolled = new HashSet<string>();
        await Tour.RunAsync((stop, window) =>
        {
            ((window as MainWindow) ?? (MainWindow)window.Owner!).FitInto(new Size(480, 230));
            Dispatcher.UIThread.RunJobs();
            var page = Screen.Everything(window).OfType<ScrollViewer>().First();
            if (stop == "list" || page.Extent.Height <= page.Viewport.Height)
            {
                // The keys belong to the open list, or there's nothing to scroll.
                return;
            }

            var chosen = ((window.Owner ?? window).DataContext as MainModel)?.Choose.Drive;
            var end = page.Extent.Height - page.Viewport.Height;
            var seen = new HashSet<object>();
            while (seen.Add(window.FocusManager!.GetFocusedElement() ?? window))
            {
                Press(window, PhysicalKey.PageUp, times: 20);
                Assert.True(page.Offset.Y == 0, $"{stop}: Page Up stops at {page.Offset.Y}, with the focus on {window.FocusManager.GetFocusedElement()}");
                Press(window, PhysicalKey.PageDown, times: 20);
                Assert.True(Math.Abs(page.Offset.Y - end) < 1, $"{stop}: Page Down stops at {page.Offset.Y} of {end}, with the focus on {window.FocusManager.GetFocusedElement()}");
                Press(window, PhysicalKey.Tab);
            }

            Assert.Equal(chosen, ((window.Owner ?? window).DataContext as MainModel)?.Choose.Drive);
            scrolled.Add(stop);
        });

        // All of them but the open list and the short question about stopping.
        Assert.Equal(13, scrolled.Count);

        static void Press(Window window, PhysicalKey key, int times = 1)
        {
            for (; times > 0; times--)
            {
                window.KeyPressQwerty(key, RawInputModifiers.None);
                window.KeyReleaseQwerty(key, RawInputModifiers.None);
            }

            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task The_chosen_drive_only_changes_while_the_list_is_open()
    {
        using var screen = new Screen();
        screen.Windows.PlugIn();
        screen.Windows.PlugIn(3, "F:").Product = "Extreme";
        await screen.ShowAsync();
        screen.Choose.Drive = screen.Choose.Drives[0];
        TabTo(screen, "USB device");
        var box = Screen.Everything(screen.Window).OfType<DriveBox>().Single();
        var middle = box.TranslatePoint(new Point(200, 20), screen.Window)!.Value;
        foreach (var key in new[] { PhysicalKey.ArrowDown, PhysicalKey.ArrowUp, PhysicalKey.Home, PhysicalKey.End, PhysicalKey.PageDown, PhysicalKey.S, PhysicalKey.E })
        {
            screen.Press(key);
            Assert.Same(screen.Choose.Drives[0], screen.Choose.Drive);
            box.IsDropDownOpen = false;
        }

        screen.Window.KeyTextInput("SanDisk Extreme");
        screen.Window.MouseWheel(middle, new Vector(0, -1));
        Dispatcher.UIThread.RunJobs();
        Assert.Same(screen.Choose.Drives[0], screen.Choose.Drive);
    }

    [AvaloniaFact]
    public async Task The_list_shows_what_is_connected_when_it_is_opened()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        screen.Click("USB device");
        Assert.Contains("No USB drive found", Screen.TextIn(screen.Window), StringComparison.Ordinal);
        screen.Click("USB device");
        screen.Windows.PlugIn();
        screen.Click("USB device");
        await Screen.Until(() => screen.Choose.Drives.Count == 1);
        Assert.Contains("SanDisk Ultra USB 3.0\n32.0 GB · Removable · PHOTOS (E:), FAT32 · Disk 2", Screen.TextIn(screen.Window), StringComparison.Ordinal);
        Assert.Null(screen.Choose.Drive);
    }

    [AvaloniaFact]
    public async Task The_window_notices_by_itself_when_a_drive_comes_or_goes()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        using var watch = screen.Connected.Watch(screen.Window.DrivesChanged);
        var stick = screen.Windows.PlugIn();
        await Task.Run(screen.Windows.Watchers.Single());
        await Screen.Until(() => screen.Choose.Drives.Count == 1);
        screen.Windows.Unplug(stick);
        await Task.Run(screen.Windows.Watchers.Single());
        await Screen.Until(() => screen.Choose.Drives.Count == 0);
    }

    [AvaloniaFact]
    public async Task An_installer_can_be_dropped_on_the_window()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        var (first, second) = (screen.CreateFile("InstallAssistant.pkg"), screen.CreateFile("Second.pkg"));
        Assert.Equal(DragDropEffects.None, await DropAsync(screen, first, second));
        Assert.False(screen.Choose.IsReading);
        Assert.Equal(DragDropEffects.Copy, await DropAsync(screen, first));
        await Screen.Until(() => screen.Choose.Installer is not null);
        Assert.Equal(first, screen.Choose.Installer?.Path);
    }

    [AvaloniaFact]
    public async Task Nothing_can_be_dropped_while_an_installer_is_created()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        var other = screen.CreateFile("Other.pkg");
        Assert.Equal(DragDropEffects.None, await DropAsync(screen, other));
        screen.Worker.Finish();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.Equal(DragDropEffects.None, await DropAsync(screen, other));
        Assert.Equal(Screen.Installer, screen.Choose.Installer?.Path);
    }

    [AvaloniaFact]
    public async Task Closing_the_window_during_the_check_stops_the_job_first()
    {
        using var screen = new Screen();
        screen.Worker.StopsAtOnce = false;
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.CheckingInstaller, 1, 10);
        screen.Window.Close();
        await Screen.Until(() => screen.Worker.WasToldToStop);
        Assert.True(screen.Window.IsVisible);
        screen.Worker.Stop();
        await Screen.Until(() => !screen.Window.IsVisible);
    }

    [AvaloniaFact]
    public async Task Closing_the_window_after_erasing_has_begun_is_asked_about_first()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.WritingFiles, 1, 10);
        screen.Window.Close();
        await Screen.Until(() => screen.Question is not null);

        // It can still be closed from the taskbar, but that doesn't ask twice.
        screen.Window.Close();
        Assert.Single(screen.Window.OwnedWindows);
        screen.Click("Keep Going");
        await Screen.Until(() => screen.Question is null);
        Assert.True(screen.Window.IsVisible);
        Assert.False(screen.Worker.WasToldToStop);
        screen.Window.Close();
        await Screen.Until(() => screen.Question is not null);
        screen.Click("Stop");
        await Screen.Until(() => !screen.Window.IsVisible);
        Assert.True(screen.Worker.WasToldToStop);
    }

    [AvaloniaFact]
    public async Task Cancelling_does_not_close_the_window()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Click("Cancel operation");
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Window.IsVisible);
    }

    [AvaloniaFact]
    public async Task What_does_not_work_yet_is_disabled_and_says_so()
    {
        using var screen = new Screen();
        await screen.ShowAsync();
        var download = Screen.Everything(screen.Window).OfType<Button>().Single(button => Screen.NameOf(button) == "Download from Apple");
        Assert.False(download.IsEffectivelyEnabled);
        Assert.Contains("MacBoot can't download installers yet.", Screen.TextIn(screen.Window), StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_log_is_only_offered_when_there_is_one(bool hasLog)
    {
        using var screen = new Screen(hasLog);
        await screen.StartAsync();
        Assert.Equal(hasLog, Screen.Everything(screen.Window).OfType<Button>().Any(button => Screen.NameOf(button) == "View logs"));
        screen.Worker.Finish();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.Equal(hasLog, Screen.Everything(screen.Window).OfType<Button>().Single(button => Screen.NameOf(button) == "View Logs").IsEffectivelyEnabled);
    }

    private static void TabTo(Screen screen, string name)
    {
        var passed = new List<string?>();
        while (screen.Focused != name)
        {
            Assert.True(passed.Count < 20, $"\"{name}\" can't be reached. Tab leads to: {string.Join(", ", passed)}");
            screen.Press(PhysicalKey.Tab);
            passed.Add(screen.Focused);
        }
    }

    /// <summary>Drags files over the window and lets go. Returns what the mouse pointer says on the way: "copy" or "not here".</summary>
    private static async Task<DragDropEffects> DropAsync(Screen screen, params string[] paths)
    {
        using var data = new DataTransfer();
        foreach (var path in paths)
        {
            data.Add(DataTransferItem.CreateFile(await screen.Window.StorageProvider.TryGetFileFromPathAsync(path)));
        }

        var effects = DragDropEffects.Copy;
        void Remember(object? sender, DragEventArgs e) => effects = e.DragEffects;
        screen.Window.AddHandler(DragDrop.DragOverEvent, Remember, handledEventsToo: true);
        foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
        {
            screen.Window.DragDrop(new Point(200, 300), step, data, DragDropEffects.Copy);
        }

        screen.Window.RemoveHandler(DragDrop.DragOverEvent, Remember);
        Dispatcher.UIThread.RunJobs();
        return effects;
    }

    /// <summary>A file has to exist to be dropped. What the window reads is the installer in memory.</summary>}
}
