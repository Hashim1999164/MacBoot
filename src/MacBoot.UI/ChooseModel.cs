using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.Packages;
using MacBoot.Storage;

namespace MacBoot.UI;

/// <summary>The first page: which drive, which installer, and whether the two fit together.</summary>
internal sealed class ChooseModel : Observable
{
    private readonly ConnectedDrives _connected;
    private readonly Func<string, MacInstallerPackage> _open;
    private Task _looking = Task.CompletedTask;
    private bool _lookAgain;
    private int _reads;
    private string _help = string.Empty;

    public ChooseModel(ConnectedDrives connected, Func<string, MacInstallerPackage> open)
    {
        (_connected, _open) = (connected, open);
        Judge();
    }

    /// <summary>The drives that may be erased.</summary>
    public IReadOnlyList<DriveChoice> Drives { get; private set => Set(ref field, value); } = [];

    /// <summary>The drive the user picked. MacBoot never picks one, not even when there's only one.</summary>
    public DriveChoice? Drive
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Judge();
            }
        }
    }

    /// <summary>What the box says while no drive is chosen.</summary>
    public string DrivePrompt { get; private set => Set(ref field, value); } = "Looking for USB drives";

    public string DriveHelp { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>USB drives that were found but aren't offered, and why. Null when there are none.</summary>
    public string? Refused { get; private set => Set(ref field, value); }

    /// <summary>The installer the user picked, once MacBoot knows which version of macOS is in it.</summary>
    public InstallerChoice? Installer
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Judge();
            }
        }
    }

    /// <summary>About the chosen file, or how to choose one. Null when there's a problem to show instead.</summary>
    public string? InstallerHelp { get; private set => Set(ref field, value); }

    /// <summary>What's wrong with the file the user picked.</summary>
    public Problem? InstallerProblem
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Judge();
            }
        }
    }

    public bool IsReading
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Judge();
            }
        }
    }

    /// <summary>
    /// What MacBoot is doing from the click on "Create Installer" until the question whether to erase the drive has been
    /// answered. Null at any other time, and then the user can change everything here.
    /// </summary>
    public string? Busy
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Judge();
            }
        }
    }

    public bool CanCreate { get; private set => Set(ref field, value); }

    /// <summary>What's still missing, or "Ready".</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>
    /// Reads the list of drives again. That takes a moment, longer when a drive doesn't answer, so it happens in the
    /// background. When something changes meanwhile, it starts once more.
    /// </summary>
    public Task RefreshAsync()
    {
        _lookAgain = true;
        return _looking.IsCompleted ? _looking = LookAsync() : _looking;
    }

    public async Task ReadInstallerAsync(string path)
    {
        var read = ++_reads;
        (Installer, InstallerProblem, IsReading) = (null, null, true);
        InstallerChoice? found = null;
        Problem? problem = null;
        try
        {
            found = await Task.Run(() => InstallerChoice.Read(path, _open));
        }
        catch (MacBootException error)
        {
            ErrorNotes.Log(error);
            problem = error.Problem;
        }

        // The user may have picked another file by now.
        if (read == _reads)
        {
            (Installer, InstallerProblem, IsReading) = (found, problem, false);

            // The drive with the installer on it must not be offered.
            await RefreshAsync();
        }
    }

    private async Task LookAsync()
    {
        while (_lookAgain)
        {
            _lookAgain = false;
            var installer = Installer?.Path;
            var found = await Task.Run(() => Look(installer));
            if (found.InstallerProblem is not null && installer == Installer?.Path)
            {
                (Installer, InstallerProblem) = (null, found.InstallerProblem);
            }

            Show(found);
        }
    }

    private Findings Look(string? installer)
    {
        IReadOnlyList<DriveFacts> drives;
        try
        {
            drives = _connected.Scan();
        }
        catch (MacBootException error)
        {
            ErrorNotes.Log(error);
            return new Findings([], null, null, error.Problem);
        }

        try
        {
            return new Findings(drives, _connected.FindDisksInUse(installer), null, null);
        }
        catch (MacBootException error)
        {
            // It's the file that can't be found. The drives are still there.
            ErrorNotes.Log(error);
            return new Findings(drives, _connected.FindDisksInUse(null), error.Problem, null);
        }
    }

    private void Show(Findings found)
    {
        var judged = found.Drives.Select(drive => (Drive: drive, Verdict: DriveSafety.Judge(drive, found.InUse))).ToList();
        var usable = judged.Where(item => item.Verdict == DriveVerdict.Usable).Select(item => DriveChoice.From(item.Drive)).ToList();
        if (!usable.SequenceEqual(Drives))
        {
            var chosen = Drive;
            Drives = usable;
            Drive = chosen is null ? null : usable.Find(chosen.IsSameAs);
        }

        var refused = judged.Where(item => item.Drive.IsUsb == true).Select(item => WhyNot(item.Drive, item.Verdict)).OfType<string>().ToList();
        (DrivePrompt, var help) = (usable.Count > 0, found.Problem, found.InUse) switch
        {
            (_, { } problem, _) => ("No USB drive to choose", $"{problem.What} {problem.Fix}"),
            (_, _, null) => ("No USB drive to choose", "MacBoot can't tell which drive Windows runs from, so it doesn't offer any. Restart the PC and try again."),
            (true, _, _) => ("Choose a USB drive", "Everything on the drive you choose will be erased."),
            _ => ("No USB drive found", "Plug in a USB drive. 32 GB is enough for every version of macOS."),
        };
        (_help, Refused) = (help, refused.Count > 0 && found.InUse is not null ? string.Join('\n', refused) : null);
        Judge();
    }

    /// <summary>Only about USB drives, because nobody expects to see the others here.</summary>
    private static string? WhyNot(DriveFacts drive, DriveVerdict verdict)
    {
        // A card reader without a card is a drive without a size. PCs often have several of them.
        if (drive.Size is not > 0)
        {
            return null;
        }

        var name = $"{DriveChoice.NameOf(drive)} ({ByteSize.Format(drive.Size.Value)})";
        return verdict switch
        {
            DriveVerdict.NotRemovable => $"{name} can't be used. External hard drives often hold backups.",
            DriveVerdict.InUse => $"{name} can't be used. Windows, MacBoot or the installer is on it.",
            DriveVerdict.WriteProtected => $"{name} can't be used. It's write-protected.",
            DriveVerdict.Unknown => $"{name} can't be used. It doesn't answer properly. Unplug it and plug it back in.",
            _ => null,
        };
    }

    private void Judge()
    {
        DriveHelp = Drive?.About ?? _help;
        InstallerHelp = this switch
        {
            { IsReading: true } => "Reading the file",
            { Installer: { } installer } => installer.Details,
            { InstallerProblem: not null } => null,
            _ => "Choose Apple's InstallAssistant.pkg, or drop it on this window.",
        };
        (CanCreate, Status) = this switch
        {
            { Busy: { } busy } => (false, busy),
            { IsReading: true } => (false, "Reading the file"),
            { Drive: null, Installer: null } => (false, "Choose a USB drive and a macOS installer"),
            { Drive: null } => (false, "Choose a USB drive"),
            { Installer: null } => (false, "Choose a macOS installer"),
            _ when Drive.Identity.Size < Installer.RequiredSize => (false, TooSmall(Problems.DriveTooSmall(Installer.RequiredSize, Drive.Identity.Size))),
            _ => (true, "Ready"),
        };

        static string TooSmall(Problem problem) => $"{problem.What} {problem.Why}";
    }

    /// <param name="InUse">The disks that must not be erased. Null when they couldn't be found out.</param>
    /// <param name="InstallerProblem">Set when the installer has disappeared.</param>
    private sealed record Findings(IReadOnlyList<DriveFacts> Drives, IReadOnlySet<uint>? InUse, Problem? InstallerProblem, Problem? Problem);
}
