using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.Installer;
using MacBoot.Lab;
using MacBoot.Storage;

// Developer tool for tests in a virtual machine. It does what MacBoot's window does with a drive, without a window. Nobody
// is asked to confirm the drive here, so it refuses all except the virtual ones of QEMU. A real drive never has that name.
if (!OperatingSystem.IsWindowsVersionAtLeast(10))
{
    Console.Error.WriteLine("This tool runs on Windows, in a virtual machine.");
    return 2;
}

var watch = Stopwatch.StartNew();
if (args is [Worker.Argument, .. var rest])
{
    return Worker.Run(rest);
}

Log.Written += Say;
try
{
    switch (args)
    {
        case ["write", var installer, var serial]:
            return await WriteAsync(installer, serial, Timeout.InfiniteTimeSpan);
        case ["write", var installer, var serial, var seconds]:
            return await WriteAsync(installer, serial, Seconds(seconds));
        case ["eject", var serial]:
            Say(new ConnectedDrives().Eject(Find(serial)) ? "Windows ejected it." : "Windows didn't eject it.");
            return 0;
        case ["watch", var seconds]:
            using (new ConnectedDrives().Watch(() => Say("A drive may have come or gone.")))
            {
                Say("Watching.");
                await Task.Delay(Seconds(seconds));
            }

            return 0;
        default:
            Console.WriteLine("""
                write <InstallAssistant.pkg> <serial number> [seconds]   erase a virtual stick and fill it, or cancel after a while
                eject <serial number>                                    ask Windows to eject a virtual stick
                watch <seconds>                                          say when a drive comes or goes
                """);
            return 2;
    }
}
catch (OperationCanceledException)
{
    Say("Cancelled.");
    return 3;
}
catch (MacBootException error)
{
    Say($"[{error.Problem.Code}] {error.Problem.What} {error.Problem.Why} {error.Problem.Fix}\n{error.InnerException}");
    return 1;
}

[SupportedOSPlatform("windows10.0")]
async Task<int> WriteAsync(string installer, string serial, TimeSpan cancelAfter)
{
    using var drive = new ConnectedDrives().Hold(Find(serial), installer);
    var volumes = drive.Facts.Volumes!.Select(volume => $"{volume.Letter ?? "no letter"} \"{volume.Label}\" ({volume.FileSystem ?? "no format"})");
    Say($"Holding {drive.Facts.Model}, {ByteSize.Format(drive.Identity.Size)}: {string.Join(", ", volumes)}");
    using var cancel = new CancellationTokenSource(cancelAfter);
    await WorkerClient.RunAsync(drive, installer, new ConsoleProgress(watch), cancel.Token);
    Say("Finished. Everything was written and read back.");
    return 0;
}

[SupportedOSPlatform("windows10.0")]
static DriveIdentity Find(string serial) =>
    new ConnectedDrives().Scan().SingleOrDefault(drive => drive.Serial == serial) is { Vendor: "QEMU", Product: "QEMU HARDDISK", Identity: { } found }
        ? found
        : throw new MacBootException(Problems.DriveGone);

static TimeSpan Seconds(string text) => TimeSpan.FromSeconds(double.Parse(text, CultureInfo.InvariantCulture));

void Say(string line) => Console.WriteLine($"[{watch.Elapsed.TotalSeconds:F1} s] {line}");
