using Avalonia.Headless.XUnit;
using MacBoot.Core;
using MacBoot.Installer;
using MacBoot.TestKit;

namespace MacBoot.UI.Tests;

/// <summary>From the click on "Create Installer" to the last page.</summary>
public class CreateTests
{
    [AvaloniaFact]
    public async Task The_question_names_the_drive_and_nothing_happens_without_a_yes()
    {
        using var screen = new Screen();
        await screen.GetReadyAsync();
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        var text = Screen.TextIn(screen.Question!);
        Assert.Contains("Erase USB drive?\nSanDisk Ultra USB 3.0\n32.0 GB · Removable · PHOTOS (E:), FAT32 · Disk 2\nAll files on this drive will be permanently deleted.", text, StringComparison.Ordinal);
        Assert.Contains("macOS Test 12.7.4", text, StringComparison.Ordinal);
        Assert.Equal("Waiting for your answer", screen.Choose.Status);
        screen.Click("Cancel");
        await Screen.Until(() => screen.Choose.Busy is null);
        Assert.Null(screen.Question);
        Assert.Same(screen.Choose, screen.Model.Page);
        Assert.True(screen.Choose.CanCreate);
        Assert.Equal(0, screen.Worker.Jobs);
        Assert.Empty(screen.Windows.History);
    }

    [AvaloniaFact]
    public async Task The_worker_gets_the_drive_and_the_file_that_the_user_confirmed()
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        Assert.Equal(stick.Identity, screen.Worker.Drive?.Identity);
        Assert.Equal(Screen.Installer, screen.Worker.Installer);
        Assert.Equal("Waiting for permission. When Windows asks, choose Yes.", screen.Working.Detail);
        Assert.True(screen.Working.IsIndeterminate);
    }

    [AvaloniaTheory]
    [InlineData(true, "drive-changed")]
    [InlineData(false, "drive-gone")]
    public async Task A_drive_that_was_swapped_since_it_was_chosen_is_not_even_asked_about(bool isReplaced, string code)
    {
        using var screen = new Screen();
        var stick = await screen.GetReadyAsync();
        screen.Windows.Unplug(stick);
        if (isReplaced)
        {
            screen.Windows.PlugIn(size: 64_000_000_000);
        }

        screen.Click("Create Installer");
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.Null(screen.Question);
        Assert.Contains($"Error code: {code}", string.Join('\n', screen.Result.Notes), StringComparison.Ordinal);
        Assert.Equal("Nothing was erased.", screen.Result.Notes[0]);
        Assert.Equal(0, screen.Worker.Jobs);
    }

    [AvaloniaFact]
    public async Task The_question_goes_away_when_the_drive_is_unplugged()
    {
        using var screen = new Screen();
        var stick = await screen.GetReadyAsync();
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        screen.Windows.Unplug(stick);
        await screen.Model.LookForDrivesAsync();
        await Screen.Until(() => screen.Question is null);
        Assert.Equal(Problems.DriveGone.What, screen.Result.Title);
        Assert.Equal(0, screen.Worker.Jobs);
    }

    [AvaloniaFact]
    public async Task A_drive_that_is_unplugged_while_the_installer_is_checked_ends_the_job_at_once()
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        screen.Worker.Report(BuildStage.CheckingInstaller, 1, 10);
        await screen.Model.LookForDrivesAsync();
        Assert.False(screen.Worker.WasToldToStop);
        screen.Windows.Unplug(stick);
        await screen.Model.LookForDrivesAsync();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Worker.WasToldToStop);
        Assert.Equal(Problems.DriveGone.What, screen.Result.Title);
        Assert.Equal("Nothing was erased.", screen.Result.Notes[0]);
    }

    [AvaloniaFact]
    public async Task Once_erasing_has_begun_the_worker_decides_what_an_unplugged_drive_means()
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        screen.Worker.Report(BuildStage.WritingFiles, 1, 10);
        screen.Windows.Unplug(stick);
        await screen.Model.LookForDrivesAsync();
        Assert.False(screen.Worker.WasToldToStop);
        screen.Worker.Fail(new MacBootException(Problems.DriveGone));
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.Equal("The USB drive isn't finished, and its old files may be gone.", screen.Result.Notes[0]);
    }

    [AvaloniaTheory]
    [InlineData(BuildStage.CheckingInstaller)]
    [InlineData(BuildStage.WritingFiles)]
    public async Task A_drive_that_was_unplugged_during_the_job_has_to_be_chosen_again(BuildStage stage)
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        screen.Worker.Report(stage, 1, 10);
        screen.Windows.Unplug(stick);
        await screen.Model.LookForDrivesAsync();
        if (stage != BuildStage.CheckingInstaller)
        {
            screen.Worker.Fail(new MacBootException(Problems.DriveGone));
        }

        await Screen.Until(() => screen.Model.Page is ResultModel);

        // Nothing tells this one from the first, but it may be another one of the same kind.
        screen.Windows.PlugIn();
        await screen.Model.LookForDrivesAsync();
        screen.Click("Back");
        await Screen.Until(() => screen.Choose.Drives.Count == 1);
        Assert.Null(screen.Choose.Drive);
    }

    [AvaloniaFact]
    public async Task A_drive_that_was_unplugged_after_the_job_has_to_be_chosen_again()
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        screen.Worker.Fail(new MacBootException(Problems.PermissionDenied));
        await Screen.Until(() => screen.Model.Page is ResultModel);
        await screen.Model.LookForDrivesAsync();
        Assert.NotNull(screen.Choose.Drive);
        screen.Windows.Unplug(stick);
        await screen.Model.LookForDrivesAsync();
        screen.Windows.PlugIn();
        await screen.Model.LookForDrivesAsync();
        screen.Click("Back");
        await Screen.Until(() => screen.Choose.Drives.Count == 1);
        Assert.Null(screen.Choose.Drive);
    }

    [AvaloniaFact]
    public async Task Every_number_comes_from_the_worker_and_is_never_too_high()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.CheckingInstaller);
        await Screen.Until(() => screen.Working.Steps[0].IsRunning);
        Assert.Equal(("Checking the installer", string.Empty, string.Empty, true), (screen.Working.Detail, screen.Working.Amount, screen.Working.Percent, screen.Working.IsIndeterminate));
        screen.Worker.Report(BuildStage.WritingFiles, 12_999_999_999, 13_000_000_000);
        await Screen.Until(() => screen.Working.Steps[2].IsRunning);
        Assert.Equal(("Writing installer files", "13.0 GB of 13.0 GB", "99%", false), (screen.Working.Detail, screen.Working.Amount, screen.Working.Percent, screen.Working.IsIndeterminate));
        Assert.Equal(["Installer checked", "USB drive prepared", "Writing installer files", "Checking the USB drive"], screen.Working.Steps.Select(step => step.Text));
        Assert.Equal([true, true, false, false], screen.Working.Steps.Select(step => step.IsDone));
        screen.Worker.Report(BuildStage.VerifyingDrive, 29, 100);
        await Screen.Until(() => screen.Working.Steps[3].IsRunning);
        Assert.Equal("29%", screen.Working.Percent);
    }

    [AvaloniaFact]
    public async Task Success_is_only_shown_when_the_worker_says_so_and_the_next_drive_has_to_be_chosen()
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        screen.Worker.Report(BuildStage.VerifyingDrive, 100, 100);
        await Screen.Until(() => screen.Working.Percent == "100%");
        Assert.IsType<WorkingModel>(screen.Model.Page);
        screen.Worker.Finish();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Result.IsFinished);
        Assert.Contains(screen.Result.Notes, note => note.Contains("not whether a Mac starts from them", StringComparison.Ordinal));
        screen.Click("Eject USB");
        await Screen.Until(() => screen.Result.Ejected == "You can unplug the USB drive now.");
        Assert.Equal([$"eject disk {stick.Number}"], screen.Windows.History);
        Assert.False(screen.Result.CanEject);
        screen.Click("Create Another");
        await Screen.Until(() => screen.Model.Page == screen.Choose);
        Assert.Null(screen.Choose.Drive);
        Assert.NotNull(screen.Choose.Installer);
    }

    [AvaloniaTheory]
    [InlineData(Screen.Installer, true)]
    [InlineData(Screen.AppleSiliconInstaller, false)]
    public async Task The_last_page_says_how_to_start_each_kind_of_Mac_that_the_drive_is_for(string installer, bool intel)
    {
        using var screen = new Screen();
        await screen.StartAsync(installer);
        screen.Worker.Finish();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Result.IsFinished);
        var text = Screen.TextIn(screen.Window);
        Assert.Contains("hold the power button", text, StringComparison.Ordinal);
        Assert.Equal(intel, text.Contains("hold the Option (Alt) key", StringComparison.Ordinal));
        Assert.Contains("not whether a Mac starts from them", text, StringComparison.Ordinal);
        Assert.Equal(installer != Screen.AppleSiliconInstaller, text.Contains("Nobody has tested that with this version yet", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_finished_drive_that_was_unplugged_cannot_be_ejected_any_more()
    {
        using var screen = new Screen();
        var stick = await screen.StartAsync();
        screen.Worker.Finish();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        await screen.Model.LookForDrivesAsync();
        Assert.True(screen.Result.CanEject);
        screen.Windows.ListingError = 1450;
        await screen.Model.LookForDrivesAsync();
        Assert.True(screen.Result.CanEject);
        await screen.Result.EjectAsync();
        Assert.StartsWith("Windows didn't eject the drive.", screen.Result.Ejected, StringComparison.Ordinal);
        Assert.True(screen.Result.CanEject);
        screen.Windows.ListingError = null;
        screen.Windows.Unplug(stick);
        await screen.Model.LookForDrivesAsync();
        Assert.Equal((false, "The USB drive isn't connected any more."), (screen.Result.CanEject, screen.Result.Ejected));
    }

    [AvaloniaTheory]
    [InlineData(BuildStage.CheckingInstaller, "Nothing was erased.")]
    [InlineData(BuildStage.PreparingDrive, "The USB drive isn't finished, and its old files may be gone.")]
    public async Task A_problem_says_what_why_and_what_to_do_and_whether_anything_was_erased(BuildStage stage, string erased)
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Worker.Report(stage);
        screen.Worker.Fail(new MacBootException(Problems.DriveBusy, new System.ComponentModel.Win32Exception(5)));
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Result.IsProblem);
        Assert.Equal(Problems.DriveBusy.What, screen.Result.Title);
        Assert.Equal([Problems.DriveBusy.Why, Problems.DriveBusy.Fix], screen.Result.Text);
        Assert.Equal([erased, "Error code: drive-busy, Windows error 5"], screen.Result.Notes);

        // Everything is still chosen, so trying again takes one click.
        screen.Click("Back");
        await Screen.Until(() => screen.Choose.CanCreate);
        Assert.Same(screen.Choose, screen.Model.Page);
    }

    [AvaloniaFact]
    public async Task Cancelling_during_the_check_needs_no_question()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.CheckingInstaller, 1, 10);
        await Screen.Until(() => screen.Working.Percent == "10%");
        screen.Click("Cancel operation");
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Worker.WasToldToStop);
        Assert.True(screen.Result.IsCancelled);
        Assert.Equal(["Nothing was erased."], screen.Result.Text);
    }

    [AvaloniaFact]
    public async Task Cancelling_after_erasing_has_begun_is_asked_about_first()
    {
        using var screen = new Screen();
        screen.Worker.StopsAtOnce = false;
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.WritingFiles, 1, 10);
        await Screen.Until(() => screen.Working.Percent == "10%");
        screen.Click("Cancel operation");
        await Screen.Until(() => screen.Question is not null);
        screen.Click("Keep Going");
        await Screen.Until(() => screen.Question is null);
        Assert.False(screen.Worker.WasToldToStop);
        screen.Click("Cancel operation");
        await Screen.Until(() => screen.Question is not null);
        screen.Click("Stop");
        await Screen.Until(() => screen.Worker.WasToldToStop);
        Assert.Equal((true, "Cancelling", string.Empty), (screen.Working.IsCancelling, screen.Working.Detail, screen.Working.Percent));

        // What the worker reports until it stops doesn't bring the numbers back.
        screen.Worker.Report(BuildStage.WritingFiles, 2, 10);
        await Task.Delay(50);
        Assert.Equal("Cancelling", screen.Working.Detail);
        screen.Worker.Stop();
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Result.IsCancelled);
        Assert.StartsWith("The USB drive was erased", screen.Result.Text[0], StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task A_question_about_stopping_goes_away_when_the_job_ends()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.VerifyingDrive, 99, 100);
        await Screen.Until(() => screen.Working.Percent == "99%");
        screen.Click("Cancel operation");
        await Screen.Until(() => screen.Question is not null);
        screen.Worker.Finish();
        await Screen.Until(() => screen.Question is null);
        Assert.True(screen.Result.IsFinished);
    }

    [AvaloniaFact]
    public async Task A_mistake_in_the_window_stops_the_job_and_is_shown()
    {
        using var screen = new Screen();
        await screen.StartAsync();
        screen.Worker.Report(BuildStage.WritingFiles, 1, 10);
        await screen.Model.ShowUnexpectedAsync(new InvalidOperationException("Something in the window."));
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Worker.WasToldToStop);
        Assert.True(screen.Result.IsProblem);
        Assert.Equal(Problems.Unexpected.What, screen.Result.Title);
        Assert.Equal("The USB drive isn't finished, and its old files may be gone.", screen.Result.Notes[0]);
    }

    [AvaloniaFact]
    public async Task A_click_on_create_ends_in_a_drive_that_passes_verification()
    {
        using var screen = new Screen(usesRealWorker: true);

        // The worker only takes full paths, and those look different on the system that runs this test.
        var installer = Path.GetFullPath("InstallAssistant.pkg");
        screen.AddFile(installer, Screen.Package.Value);
        var stick = await screen.GetReadyAsync(installer, size: 1L << 30);
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        Assert.Empty(stick.Contents.Writes);
        screen.Click("Erase and Continue");
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.True(screen.Result.IsFinished, screen.Result.Title + string.Join(' ', screen.Result.Notes));

        // Checked from outside, against a package that's opened afresh.
        using var package = SyntheticInstaller.Open(Screen.Package.Value);
        var builder = new InstallerBuilder(package);
        builder.Prepare(default);
        builder.Verify(stick.Contents, default);
    }

    [AvaloniaFact]
    public async Task A_damaged_installer_ends_in_an_explanation_and_an_untouched_drive()
    {
        using var screen = new Screen(usesRealWorker: true);
        var installer = Path.GetFullPath("Damaged.pkg");
        byte[] damaged = [.. Screen.Package.Value];
        damaged[damaged.Length / 2] ^= 1;
        screen.AddFile(installer, damaged);
        var stick = await screen.GetReadyAsync(installer, size: 1L << 30);
        screen.Click("Create Installer");
        await Screen.Until(() => screen.Question is not null);
        screen.Click("Erase and Continue");
        await Screen.Until(() => screen.Model.Page is ResultModel);
        Assert.Equal(Problems.DamagedPackage.What, screen.Result.Title);
        Assert.Equal("Nothing was erased.", screen.Result.Notes[0]);
        Assert.Empty(stick.Contents.Writes);
    }
}
