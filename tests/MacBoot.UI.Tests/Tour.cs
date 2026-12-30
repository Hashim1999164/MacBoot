using Avalonia.Controls;
using Avalonia.Threading;
using MacBoot.Core;
using MacBoot.Installer;

namespace MacBoot.UI.Tests;

/// <summary>Everything MacBoot can show, one after the other.</summary>
internal static class Tour
{
    /// <param name="look">Called at every stop, with its name and the window in front.</param>
    /// <param name="size">The size of the main window, or null for the usual one.</param>
    public static async Task RunAsync(Action<string, Window> look, (double Width, double Height)? size = null)
    {
        using (var screen = new Screen())
        {
            if (size is { } wanted)
            {
                (screen.Window.Width, screen.Window.Height) = wanted;
            }

            await screen.ShowAsync();
            look("nothing", screen.Window);
            var backup = screen.Windows.PlugIn(3, "F:", 2_000_000_000_000);
            (backup.Vendor, backup.Product, backup.Removable) = ("Seagate", "Expansion Desk with a long name", false);
            var small = screen.Windows.PlugIn(4, "G:", 200 << 20);
            (small.Vendor, small.Product) = ("Generic", "Flash Disk");
            screen.Windows.Volumes[^1].Format = null;
            var stick = screen.Windows.PlugIn();
            await screen.Choose.RefreshAsync();
            var box = Screen.Everything(screen.Window).OfType<DriveBox>().Single();
            box.IsDropDownOpen = true;
            await Screen.Until(() => true);
            look("list", screen.Window);
            box.IsDropDownOpen = false;
            screen.Choose.Drive = screen.Choose.Drives[0];
            await screen.Choose.ReadInstallerAsync(@"C:\missing.pkg");
            look("not an installer", screen.Window);
            await screen.Choose.ReadInstallerAsync(Screen.Installer);
            look("too small", screen.Window);
            screen.Choose.Drive = screen.Choose.Drives.Single(drive => drive.Identity == stick.Identity);
            look("ready", screen.Window);
            screen.Click("Create Installer");
            await Screen.Until(() => screen.Question is not null);
            look("erase question", screen.Question!);
            screen.Click("Erase and Continue");
            await Screen.Until(() => screen.Worker.Jobs == 1);
            look("permission", screen.Window);
            screen.Worker.Report(BuildStage.WritingFiles, 8_400_000_000, 13_100_000_000);
            await Screen.Until(() => screen.Working.Percent == "64%");
            look("writing", screen.Window);
            screen.Worker.StopsAtOnce = false;
            screen.Click("Cancel operation");
            await Screen.Until(() => screen.Question is not null);
            look("stop question", screen.Question!);
            screen.Click("Stop");
            await Screen.Until(() => screen.Working.IsCancelling);
            look("cancelling", screen.Window);
            screen.Worker.Stop();
            await Screen.Until(() => screen.Model.Page is ResultModel);
            look("cancelled", screen.Window);
        }

        using (var screen = new Screen())
        {
            if (size is { } wanted)
            {
                (screen.Window.Width, screen.Window.Height) = wanted;
            }

            await screen.StartAsync();
            screen.Worker.Finish();
            await Screen.Until(() => screen.Model.Page is ResultModel);
            look("finished", screen.Window);
            screen.Windows.ListingError = 1450;
            await screen.Result.EjectAsync();
            look("not ejected", screen.Window);
            screen.Windows.ListingError = null;
            await screen.Result.EjectAsync();
            look("ejected", screen.Window);
            await screen.Model.StartOverAsync();
            screen.Choose.Drive = screen.Choose.Drives[0];
            Dispatcher.UIThread.RunJobs();
            screen.Click("Create Installer");
            await Screen.Until(() => screen.Question is not null);
            screen.Click("Erase and Continue");
            await Screen.Until(() => screen.Worker.Jobs == 2);
            screen.Worker.Report(BuildStage.WritingFiles, 1, 10);
            screen.Worker.Fail(new MacBootException(Problems.DriveBlocked, new System.ComponentModel.Win32Exception(5)));
            await Screen.Until(() => screen.Model.Page is ResultModel);
            look("failed", screen.Window);
        }
    }
}
