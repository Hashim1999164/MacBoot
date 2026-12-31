using System.ComponentModel;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Threading;
using MacBoot.Core;
using MacBoot.Downloader;
using MacBoot.Installer;
using MacBoot.Packages;
using MacBoot.Storage;

namespace MacBoot.UI;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            Console.Error.WriteLine("MacBoot runs on Windows 10 and 11.");
            return 2;
        }

        // MacBoot has two sides. The window has no special rights. When a drive has to be written, it starts this program a
        // second time with administrator rights, and that one never loads anything that belongs to the window.
        return args is [Worker.Argument, .. var rest] ? Worker.Run(rest) : OpenWindow(args);
    }

    [SupportedOSPlatform("windows10.0")]
    private static int OpenWindow(string[] args)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacBoot", "logs");
        using var log = LogFile.Start(folder);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorNotes.Log((Exception)e.ExceptionObject);

        var connected = new ConnectedDrives();
        using var server = new AppleServer();
        var model = new MainModel(connected, MacInstallerPackage.Open, WorkerClient.RunAsync,
            new Downloads(cancel => AppleCatalog.ReadAsync(server, cancel), InstallerDownload.Existing, DownloadAsync));
        IDisposable? watch = null;
        Exception? shown = null;
        try
        {
            return AppBuilder.Configure(() => new App(() =>
                {
                    Dispatcher.UIThread.UnhandledException += OnUnhandledException;
                    var window = new MainWindow(model, log?.File);
                    watch = Watch(connected, window.DrivesChanged);
                    return window;
                }))
                .UseWin32()
                .UseSkia()
                .UseHarfBuzz()

                // Without the graphics card. A window this small doesn't need it, and drivers are the usual reason why a
                // program shows nothing at all.
                .With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software], CompositionMode = [Win32CompositionMode.RedirectionSurface], OverlayPopups = true })
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception error) when (error.GetBaseException() is DllNotFoundException)
        {
            // Explorer can start a program that's still inside a ZIP file, and then it takes out nothing but the program.
            ErrorNotes.Log(error);
            StartupMessage.Show("MacBoot can't open its window, because one of its files is missing.\n\nIf you started it from a ZIP file, extract all files first. Otherwise, download MacBoot again.");
            return 1;
        }
        finally
        {
            watch?.Dispose();
        }

        async Task<string> DownloadAsync(MacInstaller installer, string folder, IProgress<DownloadProgress> progress, CancellationToken cancel)
        {
            using var awake = SleepGuard.Begin();
            return await new InstallerDownload(server).RunAsync(installer, folder, progress, cancel);
        }

        async void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            // Two parts of the window may have waited for what failed, and then the same error comes twice. If there's another
            // one, MacBoot is broken in a way that a message can't help with, and Windows closes it.
            e.Handled = shown is null || shown == e.Exception;
            if (shown is null)
            {
                shown = e.Exception;
                await model.ShowUnexpectedAsync(shown);
            }
        }
    }

    /// <summary>MacBoot also looks for drives when its window comes to the front or the list is opened, so it works without this, too.</summary>
    private static IDisposable? Watch(ConnectedDrives connected, Action changed)
    {
        try
        {
            return connected.Watch(changed);
        }
        catch (Win32Exception error)
        {
            Log.Write($"Windows won't tell when a drive comes or goes: Windows error {error.NativeErrorCode}");
            return null;
        }
    }
}
