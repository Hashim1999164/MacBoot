using MacBoot.Core;
using MacBoot.Downloader;
using MacBoot.Installer;
using MacBoot.Packages;
using MacBoot.Storage;

namespace MacBoot.UI;

/// <summary>Does the job. In the app, that's <see cref="WorkerClient.RunAsync(HeldDrive, string, IProgress{BuildProgress}, CancellationToken)"/>.</summary>
internal delegate Task CreateInstaller(HeldDrive drive, string installer, IProgress<BuildProgress> progress, CancellationToken cancel);

/// <summary>What the main window shows: one page after the other. Everything here runs on the window's thread, and whatever takes time doesn't.</summary>
internal sealed class MainModel : Observable
{
    private readonly ConnectedDrives _connected;
    private readonly CreateInstaller _create;
    private readonly Downloads _downloads;
    private HeldDrive? _held;

    /// <summary>Set when it was MacBoot itself that stopped the job.</summary>
    private MacBootException? _reason;

    public MainModel(ConnectedDrives connected, Func<string, MacInstallerPackage> open, CreateInstaller create, Downloads downloads)
    {
        (_connected, _create, _downloads) = (connected, create, downloads);
        Page = Choose = new ChooseModel(connected, open);
        Catalog = new CatalogModel(downloads);
    }

    public ChooseModel Choose { get; }

    public CatalogModel Catalog { get; }

    /// <summary>A <see cref="ChooseModel"/>, <see cref="CatalogModel"/>, <see cref="DownloadModel"/>, <see cref="WorkingModel"/> or <see cref="ResultModel"/>.</summary>
    public Observable Page { get; private set => Set(ref field, value); }

    /// <summary>
    /// Everything between the click on "Create Installer" and the last page. MacBoot takes hold of the drive before it asks,
    /// and keeps it until the end. So what the user confirms is what gets erased, or it stops.
    /// </summary>
    /// <param name="confirm">Shows the user this drive and asks whether to erase it.</param>
    public async Task CreateAsync(Func<DriveChoice, InstallerChoice, Task<bool>> confirm)
    {
        if (Choose is not { CanCreate: true, Drive: { } chosen, Installer: { } installer })
        {
            return;
        }

        using var working = new WorkingModel();
        _reason = null;
        try
        {
            Choose.Busy = "Checking the USB drive";
            DriveChoice drive;
            using (_held = await Task.Run(() => _connected.Hold(chosen.Identity, installer.Path)))
            {
                // This shows what MacBoot has read since it took hold, not what was in the list.
                drive = DriveChoice.From(_held.Facts);
                Choose.Busy = "Waiting for your answer";
                if (!await confirm(drive, installer))
                {
                    return;
                }

                Log.Write($"Creating {installer.Name} ({installer.Build}) on {drive.NameAndSize}");
                Page = working;
                await _create(_held, installer.Path, working, working.Cancelled);
            }

            // Only now, because Windows may refuse to eject a drive that MacBoot still holds. The next installer goes on
            // another drive, so nobody should find this one chosen when they come back to the first page.
            Log.Write("Finished. Everything was read back.");
            Choose.Drive = null;
            Page = ResultModel.Finished(installer, drive, _connected);
        }
        catch (OperationCanceledException)
        {
            Log.Write(working.HasBegunErasing ? "Cancelled after erasing had begun." : "Cancelled. Nothing was erased.");
            Page = _reason is { } reason ? ResultModel.Failed(reason, working.HasBegunErasing) : ResultModel.Cancelled(working.HasBegunErasing);
        }
        catch (Exception error)
        {
            var problem = error as MacBootException ?? new MacBootException(Problems.Unexpected, error);
            ErrorNotes.Log(problem);
            Page = ResultModel.Failed(problem, working.HasBegunErasing);
        }
        finally
        {
            (_held, Choose.Busy) = (null, null);
        }
    }

    /// <summary>Shows what Apple offers. This is the first time that MacBoot uses the internet, because the user asked for it.</summary>
    public async Task OpenCatalogAsync()
    {
        Page = Catalog;
        await Catalog.LoadAsync();
    }

    public async Task DownloadAsync(MacInstaller installer)
    {
        if (Page == Catalog && Catalog.Folder is { } folder)
        {
            var download = new DownloadModel(_downloads, installer, folder);
            Page = download;
            await ContinueDownloadAsync(download);
        }
    }

    /// <summary>Once the file is complete, it's chosen on the first page, as if the user had picked it.</summary>
    public async Task ContinueDownloadAsync(DownloadModel download)
    {
        if (await download.RunAsync() is { } path && Page == download)
        {
            Page = Choose;
            await Choose.ReadInstallerAsync(path);
        }
    }

    /// <summary>Goes back to the list. What was downloaded stays in the folder.</summary>
    public async Task LeaveDownloadAsync()
    {
        if (Page is DownloadModel download)
        {
            await download.PauseAsync();
            if (Page == download)
            {
                await OpenCatalogAsync();
            }
        }
    }

    public async Task StartOverAsync()
    {
        Page = Choose;
        await Choose.RefreshAsync();
    }

    /// <summary>For mistakes in MacBoot itself, wherever they happen. A job that's running is stopped first.</summary>
    public async Task ShowUnexpectedAsync(Exception error)
    {
        var problem = new MacBootException(Problems.Unexpected, error);
        ErrorNotes.Log(problem);
        await StopAsync(problem);
    }

    /// <summary>Called when a drive may have come or gone.</summary>
    public async Task LookForDrivesAsync()
    {
        if (_held is { } held)
        {
            if (await Task.Run(() => IsThere(held)))
            {
                return;
            }

            // What's plugged in after this may be another drive of the same kind, so the user has to choose again.
            Choose.Drive = null;

            // Nobody should confirm something, or wait for it, that can't happen any more. The worker would notice only once
            // the installer is checked, and that takes minutes. After that, it notices at once by itself.
            if (_held == held && Page is not WorkingModel { HasBegunErasing: true })
            {
                await StopAsync(new MacBootException(Problems.DriveGone));
            }
        }
        else if (Page is ResultModel { IsFinished: true } result)
        {
            await result.LookForDriveAsync();
        }
        else
        {
            // Also while the first page isn't shown, because a drive that's unplugged now has to be chosen again later.
            await Choose.RefreshAsync();
        }
    }

    private async Task StopAsync(MacBootException reason)
    {
        if (Page is WorkingModel working)
        {
            _reason = reason;
            await working.CancelAsync();
        }
        else
        {
            if (Page is DownloadModel download)
            {
                await download.PauseAsync();
            }

            Page = ResultModel.Failed(reason, hasBegunErasing: false);
        }
    }

    private static bool IsThere(HeldDrive held)
    {
        try
        {
            held.RequireSame();
            return true;
        }
        catch (MacBootException)
        {
            return false;
        }
        catch (ObjectDisposedException)
        {
            // The job has just ended by itself.
            return true;
        }
    }
}
