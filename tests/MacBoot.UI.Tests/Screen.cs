using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MacBoot.Core;
using MacBoot.Downloader;
using MacBoot.Installer;
using MacBoot.Packages;
using MacBoot.Storage;
using MacBoot.TestKit;
using MacBoot.UI.Tests;

[assembly: AvaloniaTestApplication(typeof(Screen))]

namespace MacBoot.UI.Tests;

/// <summary>
/// MacBoot's real window on a screen that exists only in memory. The Windows under it and the files are made up. The engine
/// is the real one, up to the point where the worker would start.
/// Everything is drawn as in the app, except that Segoe UI only exists on Windows.
/// </summary>
internal sealed class Screen : IDisposable
{
    public const string Installer = @"C:\Users\Sam\Downloads\InstallAssistant.pkg";
    public const string AppleSiliconInstaller = @"C:\Users\Sam\Downloads\macOS 27.pkg";
    public const string UnknownInstaller = @"C:\Users\Sam\Downloads\From the future.pkg";
    public static readonly Lazy<byte[]> Package = new(() => new SyntheticInstaller(wrapped: true) { Version = "12.7.4", BuildNumber = "21H1123" }.Build());
    private static readonly Lazy<byte[]> AppleSiliconPackage = new(() =>
    {
        // With macOS 27, Apple began to write the number into the name of the app.
        var installer = SyntheticInstaller.ForAppleSilicon();
        const string Before = "./Applications/Install macOS Test.app", After = "./Applications/Install macOS 27 Test.app";
        (installer.BundlePath, installer.Payload) = (After, [.. installer.Payload.Select(entry => (entry.Path.Replace(Before, After, StringComparison.Ordinal), entry.Mode, entry.Data))]);
        return installer.Build();
    });
    private static readonly Lazy<byte[]> UnknownPackage = new(() =>
    {
        var installer = SyntheticInstaller.ForAppleSilicon();
        (installer.PackageVersion, installer.IndexName) = ("30.1.234", "com_apple_MobileAsset_Something");
        return installer.Build();
    });

    public Screen(bool hasLog = true, bool usesRealWorker = false)
    {
        Connected = new ConnectedDrives(Windows);
        Server = new AppleServer(Apple, [TimeSpan.Zero]);
        Model = new MainModel(Connected, Open, usesRealWorker ? RunRealWorkerAsync : Worker.RunAsync,
            new Downloads(cancel => AppleCatalog.ReadAsync(Server, cancel), InstallerDownload.Existing, DownloadAsync));
        Window = new MainWindow(Model, hasLog ? new FileInfo("MacBoot.txt") : null);
        AddFile(Installer, Package.Value);
        AddFile(AppleSiliconInstaller, AppleSiliconPackage.Value);
        AddFile(UnknownInstaller, UnknownPackage.Value);
    }

    public FakeWindows Windows { get; } = new();

    public ConnectedDrives Connected { get; }

    public FakeWorker Worker { get; } = new();

    /// <summary>Apple's servers. They have nothing until a test adds something.</summary>
    public FakeApple Apple { get; } = new();

    public MainModel Model { get; }

    public ChooseModel Choose => Model.Choose;

    public WorkingModel Working => Assert.IsType<WorkingModel>(Model.Page);

    public ResultModel Result => Assert.IsType<ResultModel>(Model.Page);

    public MainWindow Window { get; }

    /// <summary>The question that's open, if there is one.</summary>
    public QuestionWindow? Question => Window.OwnedWindows.OfType<QuestionWindow>().SingleOrDefault();

    /// <summary>The window that gets what's typed.</summary>
    public Window Front => (Window?)Question ?? Window;

    /// <summary>What a screen reader says about the control that has the focus.</summary>
    public string? Focused => Front.FocusManager?.GetFocusedElement() is Control control ? NameOf(control) : null;

    private AppleServer Server { get; }

    private Dictionary<string, byte[]> Files { get; } = [];

    private string? Folder { get; set; }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure(() => new App())
        .UseSkia()
        .UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, OverlayPopups = true });

    public static string? NameOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

    /// <summary>Everything in a window that can be seen.</summary>
    public static IEnumerable<Visual> Everything(Window window) => window.GetVisualDescendants().Where(visual => visual.IsEffectivelyVisible);

    /// <summary>Every piece of text in a window.</summary>
    public static string TextIn(Window window) => string.Join('\n', Everything(window).OfType<TextBlock>().Select(text => text.Text));

    /// <summary>
    /// Null if the control that has the focus has a frame around it. Otherwise, says what's there instead. It looks at one
    /// point in the middle of each side, so many pixels outside the control.
    /// </summary>
    public static string? MissingFrame(Window window, int outside = 2)
    {
        var control = (Control)window.FocusManager!.GetFocusedElement()!;
        var box = new Rect(control.TranslatePoint(default, window)!.Value, control.Bounds.Size).Inflate(outside);
        var expected = ((ISolidColorBrush)window.FindResource(window.ActualThemeVariant, "Text")!).Color;
        using var picture = window.CaptureRenderedFrame()!.Lock();
        foreach (var (side, point) in new[] { ("left", new Point(box.Left, box.Center.Y)), ("right", new Point(box.Right - 1, box.Center.Y)), ("top", new Point(box.Center.X, box.Top)), ("bottom", new Point(box.Center.X, box.Bottom - 1)) })
        {
            var parts = new byte[4];
            Marshal.Copy(picture.Address + ((int)point.Y * picture.RowBytes) + ((int)point.X * 4), parts, 0, 4);
            var pixel = picture.Format == Avalonia.Platform.PixelFormat.Rgba8888 ? Color.FromRgb(parts[0], parts[1], parts[2]) : Color.FromRgb(parts[2], parts[1], parts[0]);
            if (pixel != expected)
            {
                return $"\"{NameOf(control)}\" has no frame on the {side}, but {pixel} at {point}";
            }
        }

        return null;
    }

    /// <summary>Waits for what happens in the background.</summary>
    public static async Task Until(Func<bool> condition)
    {
        for (var watch = Stopwatch.StartNew(); !condition(); await Task.Delay(5))
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "This didn't happen in time.");
        }

        // What has been changed gets its place in the window now.
        Dispatcher.UIThread.RunJobs();
    }

    public void AddFile(string path, byte[] contents) => (Files[path], Windows.Files[path]) = (contents, Windows.Files[@"C:\Windows"]);

    /// <summary>A file that really exists, because that's all that can be dropped on a window. MacBoot reads an installer from it.</summary>
    public string CreateFile(string name)
    {
        var path = Path.Combine(Folder ??= Directory.CreateTempSubdirectory("MacBoot").FullName, name);
        File.WriteAllText(path, "This is only here to be dropped.");
        AddFile(path, Package.Value);
        return path;
    }

    public async Task ShowAsync()
    {
        Window.Show();
        await Choose.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Plugs in a stick and chooses it and the installer, as the user would.</summary>
    public async Task<FakeDisk> GetReadyAsync(string installer = Installer, long size = 32_000_000_000)
    {
        var stick = Windows.PlugIn(size: size);
        await ShowAsync();
        Choose.Drive = Choose.Drives.Single();
        await Choose.ReadInstallerAsync(installer);
        Assert.True(Choose.CanCreate, Choose.Status);
        Dispatcher.UIThread.RunJobs();
        return stick;
    }

    /// <summary>Presses "Create Installer" and says yes. The worker has its job when this returns.</summary>
    public async Task<FakeDisk> StartAsync(string installer = Installer)
    {
        var stick = await GetReadyAsync(installer);
        Click("Create Installer");
        await Until(() => Question is not null);
        Click("Erase and Continue");
        await Until(() => Worker.Jobs == 1);
        return stick;
    }

    /// <summary>Clicks in the middle of a control. It's found by what a screen reader calls it, and scrolled to if necessary.</summary>
    public void Click(string name)
    {
        var control = Everything(Front).OfType<Control>().First(control => control.Focusable && NameOf(control) == name);
        control.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        ClickAt(control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Front)!.Value);
    }

    public void ClickAt(Point point)
    {
        var window = Front;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    public void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        // A question closes when the key goes down. The window behind it hears how it comes up again.
        Front.KeyPressQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
        Front.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose()
    {
        // Nothing may keep the window open: not a question, and not a job.
        Question?.Close(false);
        if (Model.Page is WorkingModel)
        {
            Worker.Finish();
            Dispatcher.UIThread.RunJobs();
        }

        Window.Close();
        Server.Dispose();
        if (Folder is not null)
        {
            Directory.Delete(Folder, recursive: true);
        }
    }

    /// <summary>A real folder for downloads.</summary>
    public string UseFolder() => Model.Catalog.Folder = Folder ??= Directory.CreateTempSubdirectory("MacBoot").FullName;

    /// <summary>The real download, from servers that are made up. What arrives can then be chosen like any other file.</summary>
    private async Task<string> DownloadAsync(MacInstaller installer, string folder, IProgress<DownloadProgress> progress, CancellationToken cancel)
    {
        var path = await new InstallerDownload(Server).RunAsync(installer, folder, progress, cancel);
        AddFile(path, await File.ReadAllBytesAsync(path, cancel));
        return path;
    }

    private MacInstallerPackage Open(string path) =>
        Files.TryGetValue(path, out var contents) ? SyntheticInstaller.Open(contents) : throw new MacBootException(Problems.FileUnreadable);

    /// <summary>The real worker, with everything it says passing through the real protocol. Only the other process is missing.</summary>
    private async Task RunRealWorkerAsync(HeldDrive drive, string installer, IProgress<BuildProgress> progress, CancellationToken cancel)
    {
        var (window, worker) = Duplex.CreatePair();
        await using (window)
        await using (worker)
        {
            var job = Task.Run(() => MacBoot.Installer.Worker.Serve(worker, new InstallerJob(Connected, Open).Run), CancellationToken.None);
            try
            {
                await Task.Run(() => WorkerClient.FollowAsync(window, new InstallerRequest(installer, drive.Identity, drive.Facts.VolumeNames), drive.RequireSame, progress, cancel), CancellationToken.None);
            }
            finally
            {
                await job;
            }
        }
    }
}
