using MacBoot.Core;
using MacBoot.Core.Drives;
using MacBoot.Storage;

namespace MacBoot.UI;

/// <summary>The last page: a finished installer, a problem, or that the user cancelled.</summary>
internal sealed class ResultModel : Observable
{
    private readonly ConnectedDrives? _connected;
    private readonly DriveIdentity? _drive;

    private ResultModel(string title, IReadOnlyList<string> text, IReadOnlyList<string>? notes = null) => (Title, Text, Notes) = (title, text, notes ?? []);

    private ResultModel(string title, IReadOnlyList<string> text, IReadOnlyList<string> notes, ConnectedDrives connected, DriveIdentity drive)
        : this(title, text, notes) => (_connected, _drive, CanEject) = (connected, drive, true);

    public string Title { get; }

    public IReadOnlyList<string> Text { get; }

    /// <summary>What's good to know, in smaller letters.</summary>
    public IReadOnlyList<string> Notes { get; }

    public bool IsFinished => _drive is not null;

    public bool IsProblem { get; private init; }

    public bool IsCancelled => !IsFinished && !IsProblem;

    /// <summary>The words on the button that leads back to the first page.</summary>
    public string Back => IsFinished ? "Create Another" : "Back";

    public bool CanEject { get; private set => Set(ref field, value); }

    /// <summary>How ejecting went. Null before that.</summary>
    public string? Ejected { get; private set => Set(ref field, value); }

    /// <summary>Only for a drive that was written, read back and found correct.</summary>
    public static ResultModel Finished(InstallerChoice installer, DriveChoice drive, ConnectedDrives connected) => new(
        "Installer created",
        [$"{installer.Name} was written to {drive.Name}. MacBoot read everything back, and it's correct.", "You can now safely eject the USB drive."],
        [
            "To use it, plug it into an Intel Mac, turn the Mac on and hold the Option (Alt) key.",
            "MacBoot can check the files, but not whether a Mac starts from them. Nobody has tested that with this version yet.",
            "File Explorer doesn't show the drive any more. That's normal, because Windows can't read drives made for a Mac.",
        ],
        connected,
        drive.Identity);

    public static ResultModel Failed(MacBootException error, bool hasBegunErasing) => new(
        error.Problem.What,
        [error.Problem.Why, error.Problem.Fix],
        [hasBegunErasing ? "The USB drive isn't finished, and its old files may be gone." : "Nothing was erased.", $"Error code: {ErrorNotes.Code(error)}"])
    {
        IsProblem = true,
    };

    public static ResultModel Cancelled(bool hasBegunErasing) => new("Cancelled", hasBegunErasing
        ? ["The USB drive was erased, and the installer on it isn't finished.", "Create the installer again, or format the drive in Windows to use it for files."]
        : ["Nothing was erased."]);

    public async Task EjectAsync()
    {
        (CanEject, Ejected) = (false, "Ejecting");
        var done = await Task.Run(() => _connected!.Eject(_drive!));
        (CanEject, Ejected) = done
            ? (false, "You can unplug the USB drive now.")
            : (true, "Windows didn't eject the drive. Close other programs that may be using it and try again, or shut down the PC before you unplug it.");
    }

    /// <summary>Called when a drive may have come or gone.</summary>
    public async Task LookForDriveAsync()
    {
        if (CanEject && !await Task.Run(IsConnected) && CanEject)
        {
            (CanEject, Ejected) = (false, "The USB drive isn't connected any more.");
        }
    }

    private bool IsConnected()
    {
        try
        {
            return _connected!.Scan().Any(found => found.Identity == _drive);
        }
        catch (MacBootException error)
        {
            // Nobody knows. Then the button stays, and Windows says what it thinks of ejecting.
            ErrorNotes.Log(error);
            return true;
        }
    }
}
